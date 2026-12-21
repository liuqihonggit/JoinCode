#!/usr/bin/env python3
"""TASK336 ReAct 行为状态机与协议剥离真机验收（DSG076 / ADR 0240）。

用法：
  python non_deliverables_tools/scripts/Verify-SituationReactFlow.py
  python non_deliverables_tools/scripts/Verify-SituationReactFlow.py --jcc <jcc.exe> --workdir <dir>

使用本地 OpenAI 兼容 SSE 端点驱动真实 jcc 进程，隔离 JCC_APP_DATA_FOLDER：
  1. tool       : 同轮返回协议行 + 工具调用 → Ready → Acting → Completed，且协议行不上屏；
  2. direct     : 仅返回协议行 + 文本 → Ready → Acting(直接回复) → Completed，且协议行不上屏；
  3. ignored    : 文本不填协议 → AwaitingReport → Ignored（不伪造清理/审核）；
  4. tool-fail  : 协议行 + 失败工具 → Acting → Failed(review=action-failed)。
不删除任何文件；证据保留在 workdir。
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_JCC = REPO_ROOT / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"
PROTOCOL_PREFIX = "SITUATION_INTENT:"

SCENARIOS: dict[str, list[dict]] = {
    "tool": [
        {
            "content": "先读项目规范。\nSITUATION_INTENT: relevant=yes; precondition=ready; intent=读取项目规范; note=mock\n",
            "tool": {"id": "call_read_ok", "name": "read", "arguments": json.dumps({"file_path": str(REPO_ROOT / "AGENTS.md")}, ensure_ascii=False)},
        },
        {"content": "已读取规范并继续。"},
    ],
    "direct": [
        {"content": "直接回答，不调用工具。\nSITUATION_INTENT: relevant=yes; precondition=ready; intent=直接回答; note=mock"},
    ],
    "ignored": [
        {"content": "普通文本回答，不填写任何协议。"},
    ],
    "tool-fail": [
        {
            "content": "SITUATION_INTENT: relevant=yes; precondition=ready; intent=失败工具; note=mock\n",
            "tool": {"id": "call_read_fail", "name": "not_a_real_tool_task336", "arguments": "{}"},
        },
        {"content": "工具失败后的收尾回复。"},
    ],
}


class _ScenarioState:
    def __init__(self) -> None:
        self.scenario = "tool"
        self.turns: list[dict] = []
        self.turn_index = 0
        self.requests: list[dict] = []
        self.lock = threading.Lock()

    def reset(self, scenario: str) -> None:
        with self.lock:
            self.scenario = scenario
            self.turns = SCENARIOS[scenario]
            self.turn_index = 0
            self.requests = []

    def next_turn(self, body: dict) -> tuple[int, dict]:
        with self.lock:
            self.requests.append(body)
            idx = self.turn_index
            self.turn_index += 1
            turns = self.turns
        return idx, turns[min(idx, len(turns) - 1)]


STATE = _ScenarioState()


def _sse_chunk(payload: dict) -> bytes:
    return f"data: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")


def _text_deltas(content: str, size: int = 7) -> list[str]:
    return [content[i:i + size] for i in range(0, len(content), size)] or [""]


def _build_stream(turn: dict) -> bytes:
    chunks: list[bytes] = []
    content = str(turn.get("content") or "")
    for part in _text_deltas(content):
        chunks.append(_sse_chunk({"id": "chatcmpl-e2e", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {"role": "assistant", "content": part}, "finish_reason": None}]}))
    tool = turn.get("tool")
    if tool:
        chunks.append(_sse_chunk({"id": "chatcmpl-e2e", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {"tool_calls": [{"index": 0, "id": tool["id"], "type": "function", "function": {"name": tool["name"], "arguments": ""}}]}, "finish_reason": None}]}))
        chunks.append(_sse_chunk({"id": "chatcmpl-e2e", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {"tool_calls": [{"index": 0, "function": {"arguments": tool["arguments"]}}]}, "finish_reason": None}]}))
        finish = "tool_calls"
    else:
        finish = "stop"
    chunks.append(_sse_chunk({"id": "chatcmpl-e2e", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {}, "finish_reason": finish}]}))
    chunks.append(b"data: [DONE]\n\n")
    return b"".join(chunks)


class _ChatHandler(BaseHTTPRequestHandler):
    def do_POST(self) -> None:  # noqa: N802
        length = int(self.headers.get("Content-Length", "0") or "0")
        raw = self.rfile.read(length) if length > 0 else b"{}"
        try:
            body = json.loads(raw.decode("utf-8", errors="replace"))
        except json.JSONDecodeError:
            body = {"_raw": raw.decode("utf-8", errors="replace")}
        _, turn = STATE.next_turn(body)
        stream = _build_stream(turn)
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream; charset=utf-8")
        self.send_header("Cache-Control", "no-cache")
        self.send_header("Content-Length", str(len(stream)))
        self.end_headers()
        self.wfile.write(stream)

    def do_GET(self) -> None:  # noqa: N802
        body = b'{"object":"list","data":[]}'
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, format: str, *args: object) -> None:  # noqa: A002
        return


def _run_scenario(name: str, jcc: Path, endpoint: str, workdir: Path, timeout: int) -> tuple[int, str, list[dict]]:
    STATE.reset(name)
    app_data = workdir / f"appdata-{name}"
    app_data.mkdir(parents=True, exist_ok=True)
    env = os.environ.copy()
    for key in ("JCC_MODEL_ID", "JCC_MODEL", "JCC_PROVIDER"):
        env.pop(key, None)
    env.update({
        "JCC_APP_DATA_FOLDER": str(app_data),
        "JCC_ENDPOINT": endpoint,
        "JCC_VENDOR": "deepseek",
        "JCC_DEBUGLOG": "1",
        "JCC_DTOT": "0",
        "DEEPSEEK_API_KEY": "react-e2e-key",
        "OPENAI_API_KEY": "react-e2e-key",
    })
    started = time.time()
    proc = subprocess.run(
        [str(jcc), "-p", f"验收场景 {name}"],
        cwd=str(REPO_ROOT), env=env, stdin=subprocess.DEVNULL,
        stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
        text=True, encoding="utf-8", errors="replace", timeout=timeout,
    )
    output = proc.stdout or ""
    (workdir / f"{name}.log").write_text(f"# elapsed={time.time() - started:.2f}s exit={proc.returncode}\n{output}", encoding="utf-8")
    with STATE.lock:
        requests = list(STATE.requests)
    (workdir / f"{name}.requests.jsonl").write_text("\n".join(json.dumps(r, ensure_ascii=False) for r in requests), encoding="utf-8")
    return proc.returncode, output, requests


def _has_protocol_line_leak(output: str, requests: list[dict]) -> bool:
    if PROTOCOL_PREFIX in output:
        return True
    # 模型请求本身含协议说明属于正常注入；只看请求里 assistant 输出是否已经把协议行当作回复。
    for request in requests:
        for message in request.get("messages", []) or []:
            if isinstance(message, dict) and message.get("role") == "assistant" and PROTOCOL_PREFIX in str(message.get("content") or ""):
                # 历史里保留原始协议行是允许的（内部上下文），用户可见输出以 stdout 为准。
                continue
    return False


def main() -> int:
    parser = argparse.ArgumentParser(description="ReAct 行为状态机与协议剥离真机验收")
    parser.add_argument("--jcc", default=str(DEFAULT_JCC), help="jcc.exe 绝对路径")
    parser.add_argument("--workdir", default="", help="证据目录（默认 .xxx/e2e/situation-react-<ts>）")
    parser.add_argument("--timeout", type=int, default=180, help="单次 jcc 超时秒数")
    args = parser.parse_args()

    jcc = Path(args.jcc).resolve()
    if not jcc.exists():
        print(f"[FAIL] 找不到 jcc: {jcc}")
        return 1
    workdir = Path(args.workdir).resolve() if args.workdir else REPO_ROOT / ".xxx" / "e2e" / f"situation-react-{time.strftime('%Y%m%d-%H%M%S')}"
    workdir.mkdir(parents=True, exist_ok=True)

    server = ThreadingHTTPServer(("127.0.0.1", 0), _ChatHandler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    endpoint = f"http://127.0.0.1:{server.server_address[1]}"
    failures: list[str] = []

    def check(name: str, condition: bool, detail: str = "") -> None:
        if condition:
            print(f"[OK] {name}")
        else:
            print(f"[FAIL] {name} :: {detail}")
            failures.append(name)

    try:
        print(f"[INFO] workdir={workdir}")
        print(f"[INFO] mock endpoint={endpoint}")

        code, out, reqs = _run_scenario("tool", jcc, endpoint, workdir, args.timeout)
        check("tool: llm-report 只推进到 Ready", "llm-report relevant=True precondition=True state=Ready" in out, f"exit={code}")
        check("tool: 工具开始触发 Acting", "action-start tool=read calls=1 state=Acting" in out)
        check("tool: 工具完成被观察且成功", "action-complete tool=read ok=True" in out)
        check("tool: 收尾 Completed", "finalize state=Completed" in out and "review=flows-terminal;anchor-recorded" in out)
        check("tool: 协议行不泄漏到用户可见输出", not _has_protocol_line_leak(out, reqs), "stdout 含 SITUATION_INTENT:")
        check("tool: 第二轮跟进文本已返回", "已读取规范并继续" in out, "用户输出缺少最终文本")

        code, out, reqs = _run_scenario("direct", jcc, endpoint, workdir, args.timeout)
        check("direct: llm-report 只推进到 Ready", "llm-report relevant=True precondition=True state=Ready" in out, f"exit={code}")
        check("direct: 最终直接回复触发 Acting", "direct-response started=True state=Acting" in out)
        check("direct: 收尾 Completed", "finalize state=Completed" in out)
        check("direct: 协议行不泄漏到用户可见输出", not _has_protocol_line_leak(out, reqs), "stdout 含 SITUATION_INTENT:")

        code, out, reqs = _run_scenario("ignored", jcc, endpoint, workdir, args.timeout)
        check("ignored: 未填写协议记为 Ignored", "finalize state=Ignored cleanup= review=" in out, f"exit={code}")
        check("ignored: 不伪造清理/审核", "cleanup=not-run review=not-run reason=model-unreported" in out or "finalize state=Ignored cleanup= review=" in out)
        check("ignored: 普通回复正常可见", "普通文本回答，不填写任何协议。" in out)

        code, out, reqs = _run_scenario("tool-fail", jcc, endpoint, workdir, args.timeout)
        check("tool-fail: 工具失败被观察", "action-complete tool=not_a_real_tool_task336 ok=False" in out and "failures=1" in out, f"exit={code}")
        check("tool-fail: 审核失败 action-failed", "finalize state=Failed" in out and "review=action-failed" in out)
        check("tool-fail: 协议行不泄漏到用户可见输出", not _has_protocol_line_leak(out, reqs), "stdout 含 SITUATION_INTENT:")
    finally:
        server.shutdown()
        server.server_close()

    if failures:
        print(f"[FAIL] ReAct 流程真机验收失败 {len(failures)} 项: {failures}")
        return 1
    print("[OK] ReAct 行为状态机与协议剥离真机验收通过")
    return 0


if __name__ == "__main__":
    sys.exit(main())