#!/usr/bin/env python3
"""ADR 0266 真机探针 — 工具暴露可组合门控（on_error / within_time_window）追加式公告二值验证。

用法（在仓库根执行，先构建 jcc.exe）：
  python non_deliverables_tools/scripts/Probe-ToolExposureGate.py --arm gate-off
  python non_deliverables_tools/scripts/Probe-ToolExposureGate.py --arm gate-on
  python non_deliverables_tools/scripts/Probe-ToolExposureGate.py --arm onerror-off
  python non_deliverables_tools/scripts/Probe-ToolExposureGate.py --arm window-on
  python non_deliverables_tools/scripts/Probe-ToolExposureGate.py --arm window-off

每个臂使用隔离 appdata / 工作目录 + 本地 mock OpenAI 兼容服务端：
  第 1 回合让模型调用 read 读不存在的文件 → 触发一次工具失败；
  第 2 回合立刻再请求（窗口内）→ 观察聊天记录里是否追加了 <tool-exposure> 公告；
  window-* 臂在第 3 回合前等待超过窗口秒数（JCC_PARAM_TOOL_EXPOSURE_GATE_WINDOW_SECONDS=5）。

核心断言（追加模式 / 前缀稳定）：所有臂、所有请求的 tools 字段恒为 4 个基础工具；
报错工具绝不进 tools 字段，只以 user 消息追加进聊天记录（append-only，下一回合仍在历史里）。
证据落到 .xxx/tool-exposure-gate/<arm>/（requests.json / run.log / summary.json）。
"""
from __future__ import annotations

import argparse
import json
import os
import re
import socket
import subprocess
import sys
import tempfile
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
JCC = REPO / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"
EVIDENCE_ROOT = REPO / ".xxx" / "tool-exposure-gate"
WORK_ROOT = Path(tempfile.gettempdir()) / "qwenwork"
MODEL = "gpt-4o-mini"
BASE_TOOLS = ["read", "write", "edit", "bash", "exec", "todo", "compact_context", "swarm", "find_tools"]
GATED_TOOLS = ["diagnose_error", "fix_shell_error", "fix_file_error", "fix_merge_conflict"]
EXPOSURE_OPEN_TAG = "<tool-exposure>"
WINDOW_SECONDS = 5
# 开机预检会把平台可执行名写进提示词（Windows 带 .exe，macOS/Linux 无后缀），正则两者都接。
SYSTEM_COUNT_RE = re.compile(r"system（jcc-tool-system(?:\.exe)?，(\d+) 个）")

ARM_FLAGS: dict[str, dict[str, str]] = {
    "gate-off": {"JCC_TOOL_EXPOSURE_GATE": "0"},
    "gate-on": {"JCC_TOOL_EXPOSURE_GATE": "1"},
    "onerror-off": {"JCC_TOOL_EXPOSURE_GATE": "1", "JCC_TOOL_EXPOSURE_GATE_ON_ERROR": "0"},
    "window-on": {
        "JCC_TOOL_EXPOSURE_GATE": "1",
        "JCC_TOOL_EXPOSURE_GATE_TIME_WINDOW": "1",
        "JCC_PARAM_TOOL_EXPOSURE_GATE_WINDOW_SECONDS": str(WINDOW_SECONDS),
    },
    "window-off": {
        "JCC_TOOL_EXPOSURE_GATE": "1",
        "JCC_TOOL_EXPOSURE_GATE_TIME_WINDOW": "0",
        "JCC_PARAM_TOOL_EXPOSURE_GATE_WINDOW_SECONDS": str(WINDOW_SECONDS),
    },
}


class MockState:
    def __init__(self, arm: str) -> None:
        self.arm = arm
        self.lock = threading.Lock()
        self.requests: list[dict] = []
        self.error_issued = False
        self.phase = "turn1"

    def add(self, record: dict) -> None:
        with self.lock:
            self.requests.append(record)

    def snapshot(self) -> list[dict]:
        with self.lock:
            return list(self.requests)


def message_text(content) -> str:
    if isinstance(content, str):
        return content
    if isinstance(content, list):
        return "\n".join(b.get("text", "") for b in content if isinstance(b, dict) and isinstance(b.get("text"), str))
    return ""


def sse(payload: dict) -> bytes:
    return f"data: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")


def text_sse(text: str) -> bytes:
    base = {"id": "chatcmpl-adr0266", "object": "chat.completion.chunk", "created": int(time.time()), "model": MODEL}
    return b"".join([
        sse({**base, "choices": [{"index": 0, "delta": {"content": text}, "finish_reason": None}]}),
        sse({**base, "choices": [{"index": 0, "delta": {}, "finish_reason": "stop"}]}),
        sse({**base, "choices": [], "usage": {"prompt_tokens": 100, "completion_tokens": 1, "total_tokens": 101}}),
        b"data: [DONE]\n\n",
    ])


def tool_call_sse(call_id: str, name: str, arguments: dict) -> bytes:
    base = {"id": "chatcmpl-adr0266", "object": "chat.completion.chunk", "created": int(time.time()), "model": MODEL}
    arg_json = json.dumps(arguments, ensure_ascii=False)
    return b"".join([
        sse({**base, "choices": [{"index": 0, "delta": {"role": "assistant", "content": None, "tool_calls": [
            {"index": 0, "id": call_id, "type": "function", "function": {"name": name, "arguments": arg_json}}]},
            "finish_reason": None}]}),
        sse({**base, "choices": [{"index": 0, "delta": {}, "finish_reason": "tool_calls"}]}),
        sse({**base, "choices": [], "usage": {"prompt_tokens": 100, "completion_tokens": 1, "total_tokens": 101}}),
        b"data: [DONE]\n\n",
    ])


def make_handler(state: MockState, missing_path: str):
    class Handler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, fmt, *args):
            pass

        def do_GET(self):  # noqa: N802
            body = json.dumps({"object": "list", "data": []}).encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def do_POST(self):  # noqa: N802
            length = int(self.headers.get("Content-Length") or 0)
            raw = self.rfile.read(length) if length else b"{}"
            try:
                body = json.loads(raw)
            except json.JSONDecodeError:
                body = {}
            if not isinstance(body, dict):
                body = {}
            msgs = [m for m in body.get("messages") or [] if isinstance(m, dict)]
            tools = body.get("tools") or []
            tool_names = [t.get("function", {}).get("name") for t in tools if isinstance(t, dict)]
            system_text = "\n".join(message_text(m.get("content")) for m in msgs if m.get("role") == "system")
            match = SYSTEM_COUNT_RE.search(system_text)
            has_tool_msg = any(m.get("role") == "tool" for m in msgs)
            exposure_messages = [
                {"role": m.get("role"), "text": message_text(m.get("content"))}
                for m in msgs
                if EXPOSURE_OPEN_TAG in message_text(m.get("content"))
            ]
            if not isinstance(exposure_messages, list):
                exposure_messages = []
            with state.lock:
                phase = state.phase
                issue_error = not state.error_issued and not has_tool_msg
                if issue_error:
                    state.error_issued = True
            state.add({
                "phase": phase,
                "tools": tool_names,
                "has_gated_in_tools": any(name in GATED_TOOLS for name in tool_names),
                "system_group_count": int(match.group(1)) if match else None,
                "has_tool_msg": has_tool_msg,
                "roles": [m.get("role") for m in msgs],
                "exposure_count": len(exposure_messages),
                "exposure_texts": [item["text"] for item in exposure_messages],
                "exposure_roles": [item["role"] for item in exposure_messages],
            })

            if issue_error:
                payload = tool_call_sse("call_read_missing", "read", {"file_path": missing_path})
            else:
                payload = text_sse("ok")

            self.send_response(200)
            self.send_header("Content-Type", "text/event-stream")
            self.send_header("Cache-Control", "no-cache")
            self.send_header("Connection", "close")
            self.send_header("Content-Length", str(len(payload)))
            self.end_headers()
            try:
                self.wfile.write(payload)
                self.wfile.flush()
            except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                pass

    return Handler


def pick_free_port() -> int:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.bind(("127.0.0.1", 0))
        return int(sock.getsockname()[1])


def write_settings(appdata: Path, port: int) -> None:
    settings = {
        "vendor": {"openai": {"provider": "openai", "protocol": "openai-compatible", "model": MODEL,
                             "endpoint": f"http://127.0.0.1:{port}", "apiKeyEnvVar": "OPENAI_API_KEY",
                             "models": [], "modelsEndpoint": "models"}},
        "current": {"profile": "openai"}, "autoFetchModels": False, "autoDreamEnabled": False, "autoMemoryEnabled": False,
    }
    appdata.mkdir(parents=True, exist_ok=True)
    (appdata / "settings.json").write_text(json.dumps(settings, ensure_ascii=False, indent=2), encoding="utf-8")


def has_all_gated(text: str) -> bool:
    return all(name in text for name in GATED_TOOLS)


def evaluate(arm: str, reqs: list[dict]) -> dict[str, bool]:
    first = reqs[0] if reqs else {}
    first_tools = sorted(first.get("tools") or [])
    all_tools_are_base = all(sorted(r.get("tools") or []) == sorted(BASE_TOOLS) for r in reqs)
    any_exposure = any(r.get("exposure_count", 0) > 0 for r in reqs)
    turn1_followup = [r for r in reqs if r.get("phase") == "turn1" and r.get("has_tool_msg")]
    turn1_announced = any(
        r.get("exposure_count", 0) > 0 and any(has_all_gated(t) for t in r.get("exposure_texts", []))
        for r in turn1_followup
    )
    turn2 = [r for r in reqs if r.get("phase") == "turn2"]
    turn2_persisted = any(
        r.get("exposure_count", 0) >= 1 and any(has_all_gated(t) for t in r.get("exposure_texts", []))
        for r in turn2
    )
    turn3 = [r for r in reqs if r.get("phase") == "turn3"]

    checks: dict[str, bool] = {
        "first_request_is_static_base": first_tools == sorted(BASE_TOOLS),
        "tools_field_never_changes": all_tools_are_base,
        "gated_tools_never_in_tools_field": all(not r.get("has_gated_in_tools") for r in reqs),
    }
    if arm == "gate-off":
        checks["cli_dir_lists_all_79"] = first.get("system_group_count") == 79
        checks["never_announced"] = not any_exposure
    elif arm == "gate-on":
        checks["cli_dir_hides_gated_75"] = first.get("system_group_count") == 75
        checks["announced_after_error_in_history"] = turn1_announced
        checks["announcement_is_user_message"] = all(
            role == "user"
            for r in reqs
            for role, text in zip(r.get("exposure_roles", []), r.get("exposure_texts", []))
            if EXPOSURE_OPEN_TAG in text
        ) if any_exposure else False
        checks["announcement_persisted_next_turn"] = turn2_persisted
        checks["announcement_inlines_params"] = any(
            "参数: --errorMessage string 必填 失败的错误信息" in text
            and "--workingDirectory string 可选 工作目录路径" in text
            for r in reqs
            for text in r.get("exposure_texts", [])
        )
    elif arm == "onerror-off":
        checks["cli_dir_hides_gated_75"] = first.get("system_group_count") == 75
        checks["never_announced"] = not any_exposure
    elif arm == "window-on":
        checks["announcement_states_expiry"] = any(
            "有效期至" in text
            for r in reqs
            for text in r.get("exposure_texts", [])
        )
        checks["announced_within_window"] = turn1_announced
        checks["no_new_announcement_after_expiry"] = len(turn3) > 0 and all(
            r.get("exposure_count", 0) == 1 for r in turn3
        )
        checks["announcement_inlines_params"] = any(
            "参数: --errorMessage string 必填 失败的错误信息" in text
            for r in reqs
            for text in r.get("exposure_texts", [])
        )
    elif arm == "window-off":
        checks["announcement_says_no_validity"] = any(
            "不设有效期" in text
            for r in reqs
            for text in r.get("exposure_texts", [])
        )
        checks["announced_within_window"] = turn1_announced
        checks["single_announcement_per_trigger"] = len(turn3) > 0 and all(
            r.get("exposure_count", 0) == 1 for r in turn3
        )
        checks["announcement_inlines_params"] = any(
            "参数: --errorMessage string 必填 失败的错误信息" in text
            for r in reqs
            for text in r.get("exposure_texts", [])
        )
    return checks


def run_arm(arm: str) -> dict:
    evidence = EVIDENCE_ROOT / arm
    evidence.mkdir(parents=True, exist_ok=True)
    workdir = WORK_ROOT / f"tool-exposure-{arm}-{int(time.time())}"
    workdir.mkdir(parents=True, exist_ok=True)
    appdata = workdir / "appdata"
    (workdir / "missing-input.txt").unlink(missing_ok=True)
    missing_path = str(workdir / "missing-input.txt")
    state = MockState(arm)
    port = pick_free_port()
    write_settings(appdata, port)
    server = ThreadingHTTPServer(("127.0.0.1", port), make_handler(state, missing_path))
    threading.Thread(target=server.serve_forever, daemon=True).start()

    env = os.environ.copy()
    env.pop("DEEPSEEK_API_KEY", None)
    env.update({
        "JCC_ALLOW_DIRECT_FALLBACK": "1", "JCC_VENDOR": "openai", "JCC_ENDPOINT": f"http://127.0.0.1:{port}",
        "JCC_APP_DATA_FOLDER": str(appdata), "JCC_SKIP_MODEL_FETCH": "1", "JCC_SKIP_CODE_INDEX": "1",
        "JCC_DEBUGLOG": "1", "JCC_ROUND_GATE": "off", "JCC_DTOT": "0", "OPENAI_API_KEY": "sk-adr0266-probe",
        "JCC_MAX_CONTEXT_TOKENS": "200000", "JCC_ALL_FOREGROUND": "1",
    })
    env.update(ARM_FLAGS[arm])

    stderr_path = evidence / "stderr.log"
    stdout_lines: list[str] = []
    result_count = 0
    lock = threading.Lock()
    stderr_file = stderr_path.open("wb")
    proc = subprocess.Popen(
        [str(JCC), "--input-format", "stream-json", "--output-format", "stream-json", "--model", MODEL],
        cwd=str(workdir), env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=stderr_file,
    )
    assert proc.stdin is not None and proc.stdout is not None

    def reader() -> None:
        nonlocal result_count
        for raw in proc.stdout:
            line = raw.decode("utf-8", errors="replace").rstrip("\r\n")
            with lock:
                stdout_lines.append(line)
                if '"type":"result"' in line or '"type": "result"' in line:
                    result_count += 1

    threading.Thread(target=reader, daemon=True).start()

    def send(text: str) -> None:
        payload = json.dumps({"type": "user", "message": {"role": "user", "content": text}}, ensure_ascii=False) + "\n"
        proc.stdin.write(payload.encode("utf-8"))
        proc.stdin.flush()

    def wait_results(target: int, timeout: float = 90.0) -> bool:
        end = time.monotonic() + timeout
        while time.monotonic() < end:
            with lock:
                if result_count >= target:
                    return True
            time.sleep(0.1)
        return False

    send("请读取 missing-input.txt 并汇报结果")
    wait_results(1)
    time.sleep(1.0)
    state.phase = "turn2"
    send("现在汇报当前可用工具")
    wait_results(2)
    if arm in ("window-on", "window-off"):
        time.sleep(WINDOW_SECONDS + 1.5)
        state.phase = "turn3"
        send("窗口过期后再汇报一次工具")
        wait_results(3)
    time.sleep(1.0)

    try:
        proc.stdin.close()
    except OSError:
        pass
    try:
        proc.wait(timeout=60)
    except subprocess.TimeoutExpired:
        proc.kill()
        proc.wait(timeout=10)
    time.sleep(0.3)
    stderr_file.close()
    server.shutdown()
    server.server_close()

    combined = "\n".join(stdout_lines) + "\n" + stderr_path.read_text(encoding="utf-8", errors="replace")
    (evidence / "run.log").write_text(combined, encoding="utf-8", errors="replace")
    reqs = state.snapshot()
    (evidence / "requests.json").write_text(json.dumps(reqs, ensure_ascii=False, indent=2), encoding="utf-8")

    checks = evaluate(arm, reqs)
    summary = {"arm": arm, "checks": checks, "passed": all(checks.values()),
               "request_count": len(reqs), "requests": reqs}
    (evidence / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps({k: summary[k] for k in ("arm", "passed", "checks", "request_count")}, ensure_ascii=False))
    for req in reqs:
        print(f"  phase={req['phase']} tools={req['tools']} system_group_count={req['system_group_count']} exposure_count={req['exposure_count']}")
    return summary


def main() -> int:
    parser = argparse.ArgumentParser(description="ADR 0266 工具暴露门控追加公告真机探针")
    parser.add_argument("--arm", required=True, choices=sorted(ARM_FLAGS))
    args = parser.parse_args()
    if not JCC.is_file():
        print(f"[probe] 找不到 jcc.exe: {JCC}", file=sys.stderr)
        return 2
    summary = run_arm(args.arm)
    return 0 if summary["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())