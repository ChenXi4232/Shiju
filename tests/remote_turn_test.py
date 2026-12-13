"""Offline exercise of the SSH reader with a fake app-server and no credentials."""
import importlib.util
from pathlib import Path

spec = importlib.util.spec_from_file_location("remote_source", Path(__file__).parents[1] / "src" / "remote_source.py")
source = importlib.util.module_from_spec(spec)
spec.loader.exec_module(source)


def run():
    quote = "实验甲"
    question = "长" * 2200 + "问题末尾"
    reply = "📝 实验甲" + "。对照" * 800 + " **实验** 甲。回复末尾"
    turn = {"id": "turn1", "status": "completed", "items": [
        {"type": "userMessage", "content": [{"type": "text", "text": question},
                                            {"type": "image", "url": "PRIVATE_IMAGE"}]},
        {"type": "agentMessage", "id": "progress", "phase": "commentary", "text": "我会核对。"},
        {"type": "reasoning", "text": "PRIVATE_REASONING"},
        {"type": "commandExecution", "text": "PRIVATE_OUTPUT"},
        {"type": "agentMessage", "id": "final", "phase": "final_answer", "text": reply},
    ]}

    class FakeServer:
        def init(self):
            pass

        def close(self):
            pass

        def call(self, method, args):
            if method == "thread/read":
                return {"thread": {"name": "fixture"}}
            assert method == "thread/turns/list"
            return {"data": [turn]}

    source._Server = FakeServer
    request = dict(op="locate", thread="04c03116-171a-49bf-9c47-c8d3c09e9ea4",
                   quote=quote, full=True, limit=1500)
    result = source.source_request(request)
    assert len(result["fullTurns"]) == 1
    saved = result["fullTurns"]["turn1"]
    assert saved["question"] == question and saved["answer"] == "我会核对。\n\n" + reply
    assert len(result["hits"]) == 2 and "PRIVATE_" not in str(result)
    encoded = saved["answer"].encode("utf-16-le")
    for i, hit in enumerate(result["hits"]):
        a = hit["start"] * 2
        text = encoded[a:a+hit["length"]*2].decode("utf-16-le")
        assert hit["occurrence"] == i and text == (quote if i == 0 else "实验** 甲")
    request.update(full=False, turn="turn1", item="final", occurrence=1)
    short = source.source_request(request)
    assert not short.get("fullTurns") and len(short["hits"]) == 1
    assert short["hits"][0]["occurrence"] == 1 and "回复末尾" in short["hits"][0]["nearby"]
    print("OK  Python SSH projection, fullTurns reuse, UTF-16, repeated selection and bounded request")


if __name__ == "__main__":
    run()
