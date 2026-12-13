"""Read-only Codex thread queries for remote Linux hosts (Python 3.8 stdlib)."""
import json
import re
import subprocess
import uuid


class _Server:
    def __init__(self):
        try:
            self.p = subprocess.Popen(
                ["codex", "app-server", "--listen", "stdio://"],
                stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                stderr=subprocess.DEVNULL, universal_newlines=True,
                encoding="utf-8", bufsize=1)
        except Exception:
            raise ValueError("无法启动远程 Codex 服务。")
        self.seq = 0

    def call(self, method, params):
        self.seq += 1
        ident = self.seq
        try:
            self.p.stdin.write(json.dumps({"id": ident, "method": method,
                                           "params": params}, ensure_ascii=False) + "\n")
            self.p.stdin.flush()
            while True:
                line = self.p.stdout.readline()
                if not line:
                    raise ValueError("远程 Codex 服务已断开。")
                try:
                    msg = json.loads(line)
                except Exception:
                    continue
                if msg.get("id") != ident:
                    continue
                if "error" in msg:
                    raise ValueError("远程 Codex 查询失败。")
                return msg.get("result") or {}
        except ValueError:
            raise
        except Exception:
            raise ValueError("远程 Codex 查询失败。")

    def init(self):
        self.call("initialize", {"clientInfo": {"name": "shiju_remote",
                                                  "title": "Shiju", "version": "1.6.0"}})
        self.p.stdin.write('{"method":"initialized"}\n')
        self.p.stdin.flush()

    def close(self):
        try:
            if self.p.stdin:
                self.p.stdin.close()
            self.p.wait(timeout=0.35)
        except Exception:
            try:
                self.p.kill()
                self.p.wait()
            except Exception:
                pass


def _text(obj, key):
    v = obj.get(key, "") if isinstance(obj, dict) else ""
    return v if isinstance(v, str) else ""


def _items(obj):
    v = obj.get("data", []) if isinstance(obj, dict) else []
    return v if isinstance(v, list) else []


def _norm(s):
    return "".join(c for c in s if not c.isspace() and c not in "*_~#>[]`\u200b")


def _quote_ranges(text, quote):
    key = _norm(quote)
    if not key:
        return
    normalized, mapping = [], []
    for i, c in enumerate(text):
        if not c.isspace() and c not in "*_~#>[]`\u200b":
            normalized.append(c)
            mapping.append(i)
    hay = "".join(normalized)
    at = 0
    while True:
        at = hay.find(key, at)
        if at < 0:
            break
        start = mapping[at]
        end = mapping[at + len(key) - 1] + 1
        yield start, end - start
        at += len(key)


def _utf16_len(text):
    return len(text.encode("utf-16-le")) // 2


def _positions(text, quote):
    for start, _ in _quote_ranges(text, quote):
        yield start


def _slice(s, pos, maximum):
    if maximum <= 0:
        return ""
    if len(s) <= maximum:
        return s
    begin = min(max(0, pos - maximum // 3), len(s) - maximum)
    end = begin + maximum
    if begin < len(s) and 0xDC00 <= ord(s[begin]) <= 0xDFFF:
        begin += 1
    if end < len(s) and 0xDC00 <= ord(s[end]) <= 0xDFFF:
        end -= 1
    return s[begin:end]


def _message_text(item):
    content = item.get("content", [])
    if not isinstance(content, list):
        return ""
    raw = "\n".join(_text(x, "text") for x in content
                    if isinstance(x, dict) and _text(x, "type") == "text")
    if not raw.lstrip().startswith("# Response annotations:") and "<response-annotations>" not in raw:
        return raw.strip()
    body = re.split(r"(?m)^[ \t]*##[ \t]*My request[ \t]*:[ \t]*\r?$", raw, maxsplit=1)
    parts = [body[1].strip()] if len(body) > 1 else []
    block = re.search(r"<response-annotations>(.*?)</response-annotations>", raw, re.S)
    try:
        rows = json.loads(block.group(1)) if block else []
    except ValueError:
        rows = []
    for row in rows if isinstance(rows, list) else []:
        quote, note = _text(row, "text").strip(), _text(row, "annotation").strip()
        if quote or note:
            parts.append("用户批注：" + ("\n对应引文：「" + quote + "」" if quote else "")
                         + ("\n批注内容：" + note if note else ""))
    return "\n\n".join(parts).strip()


def _answer(raw):
    text = re.sub(r":codex-annotation\s*\{[^}]*\}", "", raw)
    return re.sub(r"\[([^\]\n]+)\]\(\s*<?(?:/|[A-Za-z]:[\\/]|file:|\\\\)[^)\n]*\)", r"\1", text).strip()


def _brief(raw, budget, compact=True):
    cleaned = re.sub(r"(?m)^[ \t]*\|.*\|[ \t]*\r?$", " ", _answer(raw))
    text = " ".join(cleaned.split()) if compact else _answer(raw).strip()
    if len(text) <= budget:
        return text
    head = (budget-1)*2//3
    return text[:head]+"…"+text[len(text)-(budget-1-head):]


def _read_turn(turn, hits, req, limit, rounds, full_turns):
    # Pages arrive newest first. Append this pair only to matches from *newer* turns.
    existing = len(hits)
    tid = _text(turn, "id")
    question = prior_question = final = ""
    user_parts, answer_parts = [], []
    for item in turn.get("items") or []:
        if not isinstance(item, dict):
            continue
        kind = _text(item, "type")
        if kind == "userMessage":
            part = _message_text(item)
            if part:
                user_parts.append(part)
        elif kind in ("agentMessage", "plan"):
            phase, raw = _text(item, "phase"), _text(item, "text")
            if raw and (kind == "plan" or phase in ("", "final_answer", "commentary")):
                answer_parts.append((_text(item, "id"), _answer(raw).strip(), item.get("completedAtMs") or item.get("startedAtMs")))
    full_question = "\n\n".join(user_parts)
    answer_parts = [part for part in answer_parts if part[1]]
    full_answer = "\n\n".join(part[1] for part in answer_parts)
    segment_offsets, offset = {}, 0
    for iid, text, _ in answer_parts:
        segment_offsets.setdefault(iid, offset)
        offset += _utf16_len(text) + 2
    for item in turn.get("items") or []:
        if not isinstance(item, dict):
            continue
        kind = _text(item, "type")
        if kind == "userMessage":
            question = _message_text(item)
            continue
        if kind not in ("agentMessage","plan"):
            continue
        raw = _text(item, "text")
        if not raw:
            continue
        phase = _text(item, "phase")
        if kind != "plan" and phase not in ("", "final_answer", "commentary"):
            continue
        if kind != "plan" and phase in ("", "final_answer"):
            final, prior_question = raw, question
        iid = _text(item, "id")
        if req.get("turn") and (tid != req["turn"] or iid != req.get("item")):
            continue
        if len(hits) >= 12:
            continue
        cleaned = _answer(raw).strip()
        occurrence = 0
        for pos, length in _quote_ranges(cleaned, req["quote"]):
            current_occurrence = occurrence
            occurrence += 1
            if req.get("turn") and current_occurrence != max(0, int(req.get("occurrence", 0))):
                continue
            q = _brief(question, limit//3, req.get("compact", True))
            tm = item.get("completedAtMs") or item.get("startedAtMs")
            hit = dict(turn=tid, item=iid, question=q,
                       nearby=_slice(cleaned,pos,limit-len(q)),
                       opening=cleaned[:min(560,limit//4)],
                       previous=[],replyMs=tm if type(tm) is int else None,
                       occurrence=current_occurrence)
            if req.get("full"):
                if tid not in full_turns:
                    full_turns[tid] = dict(question=full_question, answer=full_answer)
                hit.update(start=(segment_offsets.get(iid, -1) + _utf16_len(cleaned[:pos])) if iid in segment_offsets else -1,
                           length=_utf16_len(cleaned[pos:pos+length]))
            hits.append(hit)
            if len(hits) >= 12 or req.get("turn"):
                break
    if not existing or not rounds or not prior_question or not final or turn.get("status") in ("failed","interrupted","inProgress"):
        return
    budget = limit*2//5//rounds
    q = _brief(prior_question,budget//3,req.get("compact",True))
    previous = {"question":q,"answer":_brief(final,budget-len(q),req.get("compact",True))}
    for hit in hits[:existing]:
        if tid != hit["turn"] and len(hit["previous"]) < rounds:
            hit["previous"].append(previous)


def source_request(req):
    """Execute probe, recent, or locate; returns only the documented safe fields."""
    if not isinstance(req, dict):
        raise ValueError("请求格式无效。")
    op = req.get("op")
    if op not in ("probe", "recent", "locate"):
        raise ValueError("不支持的查询类型。")
    if op == "locate":
        thread = req.get("thread")
        quote = req.get("quote")
        try:
            uuid.UUID(str(thread))
        except Exception:
            raise ValueError("聊天标识无效。")
        if not isinstance(quote, str) or not quote.strip():
            raise ValueError("原句不能为空。")
        try:
            limit = max(1500, min(12000, int(req.get("limit", 4000))))
            pages = max(1, min(40, int(req.get("pages", 5))))
            rounds = max(0, min(10, int(req.get("rounds",0))))
            occurrence = max(0, min(10000, int(req.get("occurrence", 0))))
        except Exception:
            raise ValueError("查询范围无效。")

    server = _Server()
    try:
        server.init()
        if op in ("probe", "recent"):
            result = server.call("thread/list", {
                "limit": 1 if op == "probe" else 15,
                "sortKey": "updated_at", "sortDirection": "desc",
                "useStateDbOnly": True})
            data = _items(result)
            if op == "probe":
                return {"ok": True, "hasThreads": bool(data)}
            threads = []
            for t in data[:15]:
                if not isinstance(t, dict):
                    continue
                title = _text(t, "name") or "无标题"
                threads.append({"id": _text(t, "id"), "title": title,
                                "cwd": _text(t, "cwd")})
            return {"threads": threads}

        result = server.call("thread/read", {"threadId": str(thread), "includeTurns": False})
        t = result.get("thread", {}) if isinstance(result, dict) else {}
        if not isinstance(t, dict):
            t = {}
        title = _text(t, "name") or "Codex 对话"
        hits, cursor, full_turns = [], None, {}
        for _ in range(pages):
            page = server.call("thread/turns/list", {
                "threadId": str(thread), "cursor": cursor,
                "sortDirection": "desc", "limit": 8, "itemsView": "full"})
            for turn in _items(page):
                if not isinstance(turn, dict):
                    continue
                _read_turn(turn,hits,req,limit,rounds,full_turns)
            cursor = _text(page, "nextCursor")
            if not cursor or len(hits) >= 12 or (req.get("turn") and hits and len(hits[0]["previous"]) >= rounds):
                break
        return {"title": title, "cwd": _text(t, "cwd"), "more": bool(cursor), "hits": hits, "fullTurns": full_turns}
    finally:
        server.close()
