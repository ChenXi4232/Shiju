# Loaded through SSH stdin. No listener, installation, credential files or background service.
import contextlib
import fcntl
import json
import os
import re
from pathlib import Path
import sys
import tempfile

os.umask(0o077)
_catalog = ".shiju/projects.json"
_mappings = ".shiju/mappings.json"
_turn = re.compile(r"\.shiju/turn-[0-9a-f]{32}\.json")
_root = None
_sandbox = None

def _require(ok, message="资料库路径无效。"):
    if not ok:
        raise ValueError(message)

def _plain(part):
    return (isinstance(part, str) and part not in ("", ".", "..")
            and not any(c in part for c in "/\\\0\n\r"))

def _path(rel):
    parts = rel.split("/")
    _require(len(parts) == 2 and all(_plain(p) for p in parts))
    _require(rel in (_catalog, _mappings) or _turn.fullmatch(rel)
             or (parts[0] != ".shiju" and parts[1].endswith(".md")))
    dest = _root / rel
    _require(not dest.parent.is_symlink() and not dest.is_symlink(), "已拒绝通过符号链接写入资料库。")
    return dest

def _version(path):
    try:
        s = path.stat()
        _require(path.is_file(), "资料库文件类型异常。")
        return "%s.%s.%s" % (s.st_ino, s.st_mtime_ns, s.st_size)
    except FileNotFoundError:
        return ""

@contextlib.contextmanager
def _lock():
    _require(_root is not None, "请重新连接资料库。")
    fd = os.open(str(_root / ".shiju" / "write.lock"),
                 os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    try:
        fcntl.flock(fd, fcntl.LOCK_EX)
        yield
    finally:
        os.close(fd)

def _put(path, content):
    path.parent.mkdir(exist_ok=True, mode=0o700)
    temp = None
    try:
        with tempfile.NamedTemporaryFile(dir=str(path.parent), delete=False) as f:
            temp = f.name
            f.write(content)
            f.flush()
            os.fsync(f.fileno())
        os.replace(temp, path)
    finally:
        if temp and os.path.isfile(temp):
            os.unlink(temp)

def _turn_files():
    for path in _root.joinpath(".shiju").glob("turn-*.json"):
        rel = ".shiju/" + path.name
        if _turn.fullmatch(rel):
            yield rel

def _open(req):
    global _root, _sandbox
    if req["op"] == "testOpen":
        _sandbox = tempfile.TemporaryDirectory(prefix="shiju-smoke-")
        _root = Path(_sandbox.name)
    else:
        requested = req["root"].strip()
        _require(requested.startswith("~/") or requested.startswith("/"), "目录请使用 ~/ 开头的路径或 Linux 绝对路径。")
        _require(".." not in Path(requested).parts and "\0" not in requested)
        _root = Path(requested).expanduser()
        _require(_root not in (Path("/"), Path.home()) and not _root.is_symlink())
    if not req.get("create", False):
        _require(_path(_catalog).is_file(), "未找到已有资料库，请检查服务器与路径。")
    _root.mkdir(parents=True, exist_ok=True, mode=0o700)
    catalog = _path(_catalog)
    _require(catalog.is_file() or all(p.name == ".shiju" for p in _root.iterdir()),
             "请选择空目录或已有的拾句资料库。")
    catalog.parent.mkdir(mode=0o700, exist_ok=True)
    with _lock():
        if not catalog.exists():
            _require(req.get("create", False), "未找到已有资料库，请检查服务器与路径。")
            _put(catalog, json.dumps([{"Id":"inbox","Name":"收件箱","Folder":"收件箱"}],
                                      ensure_ascii=False, separators=(",",":")).encode("utf8"))
        mapping = _path(_mappings)
        if not mapping.exists():
            _put(mapping, b"{}")
        entries = {}
        def add(rel):
            path = _path(rel)
            entries[rel] = dict(text=path.read_text(encoding="utf-8-sig"), version=_version(path))
        add(_catalog)
        add(_mappings)
        for rel in _turn_files():
            add(rel)
        folders = [p["Folder"] for p in json.loads(entries[_catalog]["text"])] + ["回收站"]
        for folder in set(folders):
            _require(_plain(folder) and folder != ".shiju")
            directory = _root / folder
            _require(not directory.is_symlink())
            if directory.is_dir():
                for file in directory.glob("*.md"):
                    add(folder + "/" + file.name)
        return {"files":entries,"storageKey":"%s:%s:%s" % (os.uname().nodename, _root.stat().st_dev, _root.stat().st_ino),"scratch":str(_root) if _sandbox is not None else ""}

def _assert_snapshot(req):
    expected = req.get("expected", {})
    _require(_catalog in expected and _mappings in expected)
    folders = {p["Folder"] for p in json.loads(_path(_catalog).read_text(encoding="utf-8-sig"))} | {"回收站"}
    for folder in folders:
        _require(_plain(folder) and folder != ".shiju")
        directory = _root / folder
        _require(not directory.is_symlink())
        if directory.is_dir():
            for file in directory.glob("*.md"):
                _require(folder + "/" + file.name in expected, "预览后有新增摘录，请刷新后重新预览。")
    for rel in _turn_files():
        _require(rel in expected, "预览后有新增上下文，请刷新后重新预览。")
    for name, version in expected.items():
        _require(_version(_path(name)) == version, "预览后资料库有变动，请刷新后重新预览。")

def _commit(req):
    changes = req["changes"]
    _require(0 < len(changes) <= (10000 if req["op"] == "transfer" else 16), "本批次文件过多，请缩小范围。")
    with _lock():
        if req["op"] == "transfer":
            _assert_snapshot(req)
        for rel, version in req.get("turns", {}).items():
            _require(_turn.fullmatch(rel) and version and _version(_path(rel)) == version,
                     "共享上下文已变化，请重新打开资料库后再试。")
        before, written = {}, []
        for rel, change in changes.items():
            path = _path(rel)
            version = _version(path)
            _require(version == change["version"], "另一台设备已修改资料。请保留输入并刷新远程库后再试。")
            before[path] = path.read_bytes() if version else None
            _require(change["text"] is not None or (rel.endswith(".md") and version))
            if _turn.fullmatch(rel):
                contents = json.loads(change["text"])
                _require(isinstance(contents, dict) and contents.get("Version") == 1,
                         "共享上下文格式无效。")
                if version:
                    previous = json.loads(before[path].decode("utf-8-sig"))
                    _require(all(contents.get(k) == previous.get(k)
                                 for k in ("Version", "Origin", "ThreadId", "TurnId"))
                             and (previous.get("Question") == contents.get("Question") or
                                  previous.get("Question") == "" and isinstance(contents.get("Question"), str))
                             and contents["Fragments"][:len(previous["Fragments"])] == previous["Fragments"],
                             "不允许覆盖已有的共享上下文。")
            if rel.endswith(".md"):
                for contents in (change["text"], before[path].decode("utf8") if version else None):
                    _require(contents is None or contents.lstrip("\ufeff").replace("\r\n","\n").startswith(("---\nshiju: 1\n", "---\nshiju: 2\n", "---\nshiju: 3\n")),
                             "拒绝改动不属于拾句的文件。")
        try:
            # Place new files first so a move never starts by removing the original.
            for rel in sorted(changes, key=lambda r: (changes[r]["text"] is None, not _turn.fullmatch(r))):
                path = _path(rel)
                value = changes[rel]["text"]
                if value is None:
                    path.unlink()
                else:
                    _put(path, value.encode("utf8"))
                written.append(path)
            return {"versions":{rel:_version(_path(rel)) for rel in changes}}
        except Exception:
            for path in reversed(written):
                if before[path] is None:
                    path.unlink()
                else:
                    _put(path, before[path])
            raise

def _serve():
    for line in sys.stdin.buffer:
        try:
            req = json.loads(line.decode("utf8"))
            op = req["op"]
            if op in ("open", "testOpen"):
                value = _open(req)
            elif op == "check":
                with _lock():
                    _assert_snapshot(req)
                value = {"ok": True}
            elif op in ("commit", "transfer"):
                value = _commit(req)
            elif op in ("probe","recent","locate"):
                value = source_request(req)
            else:
                raise ValueError("未知的拾句请求。")
            response = {"result":value}
        except PermissionError:
            response = {"error":"服务器目录无读写权限，请选择自己的 Linux 目录。"}
        except ValueError as e:
            response = {"error":str(e)[:200]}
        except Exception as e:
            response = {"error":"远程操作失败（" + type(e).__name__ + "），请检查路径、空间和 Codex 版本。"}
        print("SHIJU1 " + json.dumps(response, ensure_ascii=True, separators=(",",":")), flush=True)

try:
    _serve()
finally:
    if _sandbox is not None:
        _sandbox.cleanup()
