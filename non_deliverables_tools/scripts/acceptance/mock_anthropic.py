"""Anthropic Messages 协议的本地替身 —— 让 Claude Code 在无凭据机器上渲染固定内容，供排版对比。

为什么需要它：本机 claude 未登录（Not logged in），jcc 的 hub 供应商也缺 key。
「渲染对比」比的是终端排版而不是模型能力，喂同一份确定性响应即可，且可复现。

场景（与 mock_llm.py 的 parity 场景逐字一致）：
    Read notes.txt → Edit（一行改、一行增）→ 正文收尾

踩过的坑：tool_use 的 id 必须**全局唯一**。写成 toolu_mock_<index> 时，第二轮的 Edit 与第一轮的
Read 撞 id，claude 会判定这一轮不可用并原地重试（表现为同一条 Read 被反复执行、每秒数十次请求，
且历史里只留下 Read）。加时间戳后恢复正常。

用法: python mock_anthropic.py <port> [log.jsonl]
"""
import json
import sys
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 18310
LOG = sys.argv[2] if len(sys.argv) > 2 else f"mock-anthropic-{PORT}.jsonl"

MD_READ = """读到了 `notes.txt`，先看一眼结构：

- 首行是待办标记
- 其余是元信息

接下来改一行。
"""

MD_EDIT = """已修改 `notes.txt`，上方补丁块里绿色是新增、红色是删除。

完成。
"""

OLD = "TODO: wire retry budget"
NEW = "TODO: wire retry budget (DONE)\nadded by mock edit"


def sse(event, obj):
    return f"event: {event}\ndata: {json.dumps(obj, ensure_ascii=False)}\n\n".encode()


def plan(req):
    """只看**最后一次**工具调用决定回什么，避免「编辑一次后又编辑」的自激循环。"""
    calls = [b.get("name", "").lower()
             for m in req.get("messages", []) if isinstance(m.get("content"), list)
             for b in m["content"] if isinstance(b, dict) and b.get("type") == "tool_use"]
    last = calls[-1] if calls else None

    if last == "edit":
        return [("text", MD_EDIT)], "end_turn"
    if last == "read":
        return [("text", MD_READ),
                ("tool_use", ("Edit", {"file_path": "notes.txt", "old_string": OLD, "new_string": NEW}))], "tool_use"
    return [("text", "我先读一下 notes.txt，再改一行。"),
            ("tool_use", ("Read", {"file_path": "notes.txt"}))], "tool_use"


class H(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *_):
        pass

    def do_GET(self):
        self.reply_json({"data": []})

    def do_POST(self):
        n = int(self.headers.get("Content-Length") or 0)
        req = json.loads(self.rfile.read(n) or b"{}") if n else {}
        with open(LOG, "a", encoding="utf-8") as f:
            f.write(json.dumps({"t": time.time(), "path": self.path, "model": req.get("model"),
                                "tools": [b.get("name") for m in req.get("messages", [])
                                          if isinstance(m.get("content"), list)
                                          for b in m["content"] if isinstance(b, dict) and b.get("type") == "tool_use"]},
                               ensure_ascii=False) + "\n")

        if "count_tokens" in self.path:
            self.reply_json({"input_tokens": 137})
            return

        seq, stop = plan(req)
        parts = [sse("message_start", {"type": "message_start", "message": {
            "id": "msg_mock_1", "type": "message", "role": "assistant",
            "model": req.get("model", "claude-sonnet-4-5"), "content": [],
            "stop_reason": None, "stop_sequence": None,
            "usage": {"input_tokens": 137, "output_tokens": 1}}})]

        idx = 0
        for kind, payload in seq:
            if kind == "text":
                parts.append(sse("content_block_start", {"type": "content_block_start", "index": idx,
                                                        "content_block": {"type": "text", "text": ""}}))
                for i in range(0, len(payload), 14):
                    parts.append(sse("content_block_delta", {"type": "content_block_delta", "index": idx,
                                                             "delta": {"type": "text_delta",
                                                                       "text": payload[i:i + 14]}}))
            else:
                name, args = payload
                cid = f"toolu_mock_{int(time.time() * 1000)}_{idx}"
                parts.append(sse("content_block_start", {"type": "content_block_start", "index": idx,
                                                        "content_block": {"type": "tool_use", "id": cid,
                                                                          "name": name, "input": {}}}))
                parts.append(sse("content_block_delta", {"type": "content_block_delta", "index": idx,
                                                         "delta": {"type": "input_json_delta",
                                                                   "partial_json": json.dumps(args, ensure_ascii=False)}}))
            parts.append(sse("content_block_stop", {"type": "content_block_stop", "index": idx}))
            idx += 1

        parts.append(sse("message_delta", {"type": "message_delta",
                                           "delta": {"stop_reason": stop, "stop_sequence": None},
                                           "usage": {"output_tokens": 48}}))
        parts.append(sse("message_stop", {"type": "message_stop"}))

        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.send_header("Cache-Control", "no-cache")
        self.send_header("Transfer-Encoding", "chunked")
        self.end_headers()
        try:
            for p in parts:
                self.wfile.write(f"{len(p):X}\r\n".encode() + p + b"\r\n")
                self.wfile.flush()
                time.sleep(0.02)
            self.wfile.write(b"0\r\n\r\n")
            self.wfile.flush()
        except (BrokenPipeError, ConnectionResetError, OSError):
            pass

    def reply_json(self, obj):
        data = json.dumps(obj).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)


print(f"[MOCK-ANTHROPIC] listening 127.0.0.1:{PORT} log={LOG}", flush=True)
ThreadingHTTPServer(("127.0.0.1", PORT), H).serve_forever()
