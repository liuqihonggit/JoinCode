"""TASK175 独立 Mock LLM 端点 — 给真机 TUI 喂确定性的丰富回复，验证渲染与可点击元素。

为什么需要它：真机验收要「工具结果处于活动状态」才能测 hover / ctrl+o 展开，
真实 LLM 时序不可控；本端点用 MOCK_SLOW 人为制造活动窗口，并提供固定工具往返。

用法: python mock_llm.py <port> [scenario]
scenario: rich（默认，Markdown 全家桶 + 一次工具调用往返）| plain | diff（read → edit，产出 structuredPatch）
环境变量：MOCK_SLOW=秒数（工具结果后停顿，供键鼠操作）；JCC_TUI_WORK=产物目录（默认工程根/.xxx/tui）。
所有请求落到 <JCC_TUI_WORK>/mock-requests.jsonl（不含 authorization 头）。
退出码：正常为长驻服务；被停止时由调用方记录清理结果（详见 TASK175 文档）。
"""
import json
import os
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

def _find_repo() -> Path:
    """从脚本位置向上找含 .git 的工程根。
    不能写死 parents[N]：本脚本已从 .xxx/tools/ 提升到 non_deliverables_tools/scripts/tui_acceptance/，
    层级变了，写死就会把工程根算到 non_deliverables_tools/，日志目录不存在 → 每个请求抛异常 →
    被 handle_error 静默吞掉 → 客户端只看到 "Empty reply from server"（真机表现为「查询执行失败」）。"""
    p = Path(__file__).resolve()
    for candidate in (p.parent, *p.parents):
        if (candidate / ".git").exists():
            return candidate
    return p.parents[3]


_repo = Path(os.environ.get("JCC_REPO", str(_find_repo())))
_work = Path(os.environ.get("JCC_TUI_WORK", str(_repo / ".xxx" / "tui")))
LOG = _work / "mock-requests.jsonl"
# 产物目录启动即校验：缺目录会让每个请求都抛异常（最坏的失败模式 — 表现为产品报错），这里直接建好
_work.mkdir(parents=True, exist_ok=True)
ERROR_LOG = _work / "mock-errors.log"
PORT = int(sys.argv[1])
SCENARIO = sys.argv[2] if len(sys.argv) > 2 else "rich"

RICH_MD = """收到，下面是一份**自检回复**，覆盖常见排版：

## 要点
- 第一项：`inline code` 与 *斜体*
- 第二项：[项目文档](https://github.com/) 链接
- 第三项：普通文本

| 列 A | 列 B |
|------|------|
| 1    | x    |
| 2    | y    |

```python
def hello():
    print("hi")
```

> 引用块：工具调用结果见上方折叠区。

完成。
"""


def chunks(text, size=12):
    for i in range(0, len(text), size):
        yield text[i:i + size]


def sse(*objs):
    return "".join(f"data: {json.dumps(o, ensure_ascii=False)}\n\n" for o in objs).encode("utf-8")


def ck(delta, finish=None):
    return {"id": "mock", "object": "chat.completion.chunk", "created": 0, "model": "mock-chat",
            "choices": [{"index": 0, "delta": delta, "finish_reason": finish}]}


def called_count(messages, name):
    """历史上模型已调用过几次名为 name 的工具。
    用工具名而不是轮次数判定进度：diff 场景要先 read（写前读校验）再 edit，
    轮次取决于引擎是否把 read 结果合并下发，按名字数才稳。"""
    return sum(1 for m in messages if m.get("role") == "assistant"
               for c in (m.get("tool_calls") or []) if c.get("function", {}).get("name") == name)


def gate_count(messages):
    """历史上模型已调用过几次 round_gate。"""
    return called_count(messages, "round_gate")


def gate_call(cid, args):
    return [sse(ck({"tool_calls": [{"index": 0, "id": cid, "type": "function",
                                    "function": {"name": "round_gate", "arguments": ""}}]})),
            sse(ck({"tool_calls": [{"index": 0, "function": {"arguments": json.dumps(args, ensure_ascii=False)}}]})),
            sse(ck({}, "tool_calls"))]


def tool_call(cid, name, args):
    """通用工具调用分块：先声明 name（arguments 为空），再补 arguments，最后收尾。"""
    return [sse(ck({"tool_calls": [{"index": 0, "id": cid, "type": "function",
                                    "function": {"name": name, "arguments": ""}}]})),
            sse(ck({"tool_calls": [{"index": 0, "function": {"arguments": json.dumps(args, ensure_ascii=False)}}]})),
            sse(ck({}, "tool_calls"))]


DIFF_MD = """读到了 `notes.txt`，现在做一处替换：

- 把首行改写为 diff 探针行
- 保留其余内容作为上下文行
"""

DIFF_DONE = """已修改 `notes.txt`，上方补丁块里的绿行是新增、红行是删除。

完成。
"""

# diff 场景的编辑参数：old_string 必须与夹具首行完全一致（WriteBeforeRead 已由上一轮 read 满足）。
# new_string 故意只改一行 + 增一行，让 patch 同时含「删除行 / 新增行 / 上下文行」三种 kind。
DIFF_OLD = "hello from notes"
DIFF_NEW = "hello from DIFF patch\nadded by mock edit"

# parity 场景：与「claude code 参考画面」逐字一致（文案、工具序列、编辑内容），
# 只为把两边的排版放在同一输入下比较 —— 内容不同则色块/换行差异无从归因。
PARITY_READ = """读到了 `notes.txt`，先看一眼结构：

- 首行是待办标记
- 其余是元信息

唯一标记 unique-body-token（验收用：这段正文在整页里只应出现一次）。

接下来改一行。
"""

PARITY_DONE = """已修改 `notes.txt`，上方补丁块里绿色是新增、红色是删除。

完成。
"""

PARITY_OLD = "TODO: wire retry budget"
PARITY_NEW = "TODO: wire retry budget (DONE)\nadded by mock edit"


def plan_for(messages, stream):
    """返回 (content_type, [分块负载列表])。"""
    has_tool_result = any(m.get("role") == "tool" for m in messages)
    gates = gate_count(messages)
    reads = called_count(messages, "read")
    edits = called_count(messages, "edit")
    slow = float(os.environ.get("MOCK_SLOW", "0"))

    if SCENARIO == "parity":
        # 三趟与参考实现一致：read → edit → 正文；正文那轮必须同轮调 round_gate，
        # 否则 jcc 的收尾闸门会拦下（「你还没有调用 round_gate」×6）。
        if reads == 0:
            text = "我先读一下 notes.txt，再改一行。"
        elif edits == 0:
            text = PARITY_READ
        elif gates == 0:
            text = PARITY_DONE
        else:
            text = ""
    elif SCENARIO == "diff":
        # 三趟：read（满足写前读）→ edit（产 structuredPatch）→ 正文收尾
        if edits == 0 and reads == 0:
            text = "我先读一下 notes.txt，再改一行。"
        elif edits == 0:
            text = DIFF_MD
        else:
            text = DIFF_DONE
    elif SCENARIO == "plain":
        text = "你好，这是 plain 场景的回复。"
    elif has_tool_result and gates == 0:
        text = RICH_MD
    elif has_tool_result:
        text = ""  # 闸门轮次只做选择，不重复正文
    else:
        text = "我先读一下 README 再回答。"
    parts = [sse(ck({"role": "assistant", "content": ""}))]
    if slow and has_tool_result:
        time.sleep(slow)  # 让工具调用块停留在活动状态，供键鼠交互测试
    parts += [sse(ck({"content": c})) for c in chunks(text)]
    if SCENARIO == "parity":
        if reads == 0:
            parts += tool_call("call_parity_read_1", "read", {"file_path": "notes.txt"})
        elif edits == 0:
            parts += tool_call("call_parity_edit_1", "edit",
                               {"file_path": "notes.txt", "old_string": PARITY_OLD, "new_string": PARITY_NEW})
        elif gates == 0:
            parts += gate_call("call_parity_gate_1",
                               {"choice": 3, "verdict": "pass", "evidence": "notes.txt 已读取并修改，正文与补丁一致"})
        elif gates == 1:
            parts += gate_call("call_parity_gate_2", {"choice": 5, "evidence": "notes.txt 已读取并修改，正文与补丁一致"})
        else:
            parts.append(sse(ck({}, "stop")))
    elif SCENARIO == "diff":
        if reads == 0:
            parts += tool_call("call_diff_read_1", "read", {"file_path": "notes.txt"})
        elif edits == 0:
            parts += tool_call("call_diff_edit_1", "edit",
                               {"file_path": "notes.txt", "old_string": DIFF_OLD, "new_string": DIFF_NEW})
        else:
            parts.append(sse(ck({}, "stop")))
    elif SCENARIO == "rich" and not has_tool_result:
        parts.append(sse(ck({"tool_calls": [{"index": 0, "id": "call_read_1", "type": "function",
                                              "function": {"name": "read", "arguments": ""}}]})))
        args = json.dumps({"file_path": "notes.txt"})
        parts.append(sse(ck({"tool_calls": [{"index": 0, "function": {"arguments": args}}]})))
        parts.append(sse(ck({}, "tool_calls")))
    elif SCENARIO == "rich" and gates == 0:
        parts += gate_call("call_gate_1", {"choice": 3, "verdict": "pass", "evidence": "notes.txt 已读取，回复内容与其一致"})
    elif SCENARIO == "rich" and gates == 1:
        parts += gate_call("call_gate_2", {"choice": 5, "evidence": "notes.txt 已读取，回复内容与其一致"})
    else:
        parts.append(sse(ck({}, "stop")))
    # 流式收尾的 usage 块（OpenAI 协议：include_usage 时最后一个 chunk choices 为空、带 usage）。
    # 不带 usage 时引擎的用量/费用统计为空，TUI 常驻区费用行与 token 警告都不会出现 — 验收看不到真实形态。
    completion_tokens = max(1, len(text) // 4)
    parts.append(sse({"id": "mock", "object": "chat.completion.chunk", "created": 0, "model": "mock-chat",
                      "choices": [],
                      "usage": {"prompt_tokens": 1200, "completion_tokens": completion_tokens,
                                "total_tokens": 1200 + completion_tokens}}))
    parts.append(b"data: [DONE]\n\n")
    return "text/event-stream", parts


class H(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *_):
        pass

    def do_GET(self):
        self.handle_req()

    def do_POST(self):
        self.handle_req()

    def handle_req(self):
        body = self.rfile.read(int(self.headers.get("Content-Length") or 0)) if self.headers.get("Content-Length") else b""
        req = {"t": time.time(), "method": self.command, "path": self.path, "body": body.decode("utf-8", "replace")}
        if self.path.endswith("/models"):
            data, ctype = b'{"object":"list","data":[{"id":"mock-chat","object":"model"}]}', "application/json"
            parts = None
        else:
            ctype, parts = plan_for(json.loads(body or b"{}").get("messages", []), True)
        with threading.Lock():
            pass
        with open(LOG, "a", encoding="utf-8") as f:
            f.write(json.dumps(req, ensure_ascii=False) + "\n")
        try:
            if parts is None:
                self.send_response(200)
                self.send_header("Content-Type", ctype)
                self.send_header("Content-Length", str(len(data)))
                self.end_headers()
                self.wfile.write(data)
                return
            self.send_response(200)
            self.send_header("Content-Type", ctype)
            self.send_header("Transfer-Encoding", "chunked")
            self.end_headers()
            for p in parts:
                self.wfile.write(f"{len(p):X}\r\n".encode() + p + b"\r\n")
                self.wfile.flush()
                time.sleep(0.05)
            self.wfile.write(b"0\r\n\r\n")
            self.wfile.flush()
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError, OSError):
            pass


class Quiet(ThreadingHTTPServer):
    """不向 stderr 打访问日志，但**异常必须留痕**。
    此前 handle_error 完全静默：请求处理抛异常时客户端只看到 "Empty reply from server"，
    夹具故障被误读成产品故障（真机表现为 TUI 报「查询执行失败」）。现在异常写
    <work>/mock-errors.log + stderr，一眼能分清是夹具还是产品。"""

    def handle_error(self, request, client_address):
        import traceback

        text = traceback.format_exc()
        print(f"[MOCK][ERROR] {client_address}\n{text}", file=sys.stderr, flush=True)
        try:
            with open(ERROR_LOG, "a", encoding="utf-8") as f:
                f.write(f"[{time.strftime('%Y-%m-%d %H:%M:%S')}] {client_address}\n{text}\n")
        except OSError:
            pass


srv = Quiet(("127.0.0.1", PORT), H)
print(f"[MOCK] listening 127.0.0.1:{PORT} scenario={SCENARIO} log={LOG}", flush=True)
srv.serve_forever()
