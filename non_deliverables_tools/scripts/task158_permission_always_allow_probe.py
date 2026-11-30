#!/usr/bin/env python3
"""TASK158 真机探针：权限确认「始终允许」是否只放行当前命令作用域。

为什么需要它：单测能证明各组件各自成立，但拼不出「CLI 真进程里按 a（始终允许）后，
settings.json 只写前缀规则，且同会话另一条命令仍会弹确认」这条完整链路。

做法：
1. 用 pywinpty 起真实 jcc 交互 REPL（PTY 下 Console.IsInputRedirected=false，确认门才可用）；
2. 本地 mock OpenAI SSE 服务：第一次用户消息 → Bash(echo task158) 工具调用，
   工具结果回来后 → 文本；第二次用户消息 → Bash(echo other) 工具调用；
3. 在真实确认对话框按 a（始终允许），检查 settings.json：
   - 必须有 "Bash(echo task158:*)"；
   - 不得有裸 "Bash" 工具级规则；
4. 再发第二条命令：修复后必须再次弹确认（前缀规则只命中 echo task158），按 n 拒绝。

退出码：0 = 断言全过；1 = 断言失败；2 = 环境/启动错误。
"""

from __future__ import annotations

import json
import os
import re
import socket
import sys
import tempfile
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

from winpty import PtyProcess

REPO_ROOT = Path(__file__).resolve().parents[2]
JCC = REPO_ROOT / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"
MODEL = "gpt-4o-mini"
FIRST_COMMAND = "echo task158"
SECOND_COMMAND = "echo other"
EXPECTED_RULE = f"Bash({FIRST_COMMAND}:*)"

ANSI_RE = re.compile(r"\x1b\[[0-9;?]*[A-Za-z]|\x1b\][^\x07]*\x07|\r")


class ProbeState:
    """服务端观测到的请求与工具调用轮次。"""

    def __init__(self) -> None:
        self.lock = threading.Lock()
        self.requests: list[dict] = []
        self.tool_turns = 0
        self.phase = ""
        self.marker = "TASK158-FIRST-DONE"

    def record(self, body: dict) -> None:
        with self.lock:
            self.requests.append(body)


def sse_chunk(delta: dict, finish: str | None = None, usage: dict | None = None) -> bytes:
    payload = {
        "id": "chatcmpl-task158",
        "object": "chat.completion.chunk",
        "created": int(time.time()),
        "model": MODEL,
        "choices": [{"index": 0, "delta": delta, "finish_reason": finish}],
    }
    if usage is not None:
        payload["usage"] = usage
    return f"data: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")


def text_response(text: str) -> bytes:
    usage = {"prompt_tokens": 10, "completion_tokens": 1, "total_tokens": 11}
    return sse_chunk({"content": text}) + sse_chunk({}, finish="stop", usage=usage) + b"data: [DONE]\n\n"

def tool_call_response(call_id: str, command: str) -> bytes:
    return function_call_response(call_id, "Bash", {"command": command})


def function_call_response(call_id: str, name: str, arguments_obj: dict) -> bytes:
    arguments = json.dumps(arguments_obj, ensure_ascii=False)
    first = sse_chunk(
        {
            "role": "assistant",
            "content": "",
            "tool_calls": [
                {
                    "index": 0,
                    "id": call_id,
                    "type": "function",
                    "function": {"name": name, "arguments": ""},
                }
            ],
        }
    )
    second = sse_chunk(
        {
            "tool_calls": [
                {
                    "index": 0,
                    "function": {"arguments": arguments},
                }
            ]
        }
    )
    finish = sse_chunk({}, finish="tool_calls")
    return first + second + finish + b"data: [DONE]\n\n"


def advance_after_tool(state: ProbeState) -> bytes:
    """工具结果回来后推进回合闸门：自验 pass → 完成 → 文本收尾。"""
    with state.lock:
        phase = state.phase
        if phase in ("bash1", "bash2"):
            state.phase = "gate3"
            marker = "TASK158-FIRST-DONE" if phase == "bash1" else "TASK158-SECOND-DONE"
            state.marker = marker
            call = ("call_task158_gate3_" + phase, {
                "choice": 3,
                "verdict": "pass",
                "note": "TASK158 permission probe",
                "evidence": f"{FIRST_COMMAND if phase == 'bash1' else SECOND_COMMAND} executed",
            })
        elif phase == "gate3":
            state.phase = "gate5"
            call = ("call_task158_gate5_" + state.marker, {"choice": 5, "note": "probe round complete"})
        elif phase == "gate5":
            state.phase = "done"
            return text_response(state.marker)
        else:
            return text_response("TASK158-PROBE-UNEXPECTED-PHASE")
    return function_call_response(call[0], "round_gate", call[1])


def make_handler(state: ProbeState):
    class Handler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, fmt, *args):
            pass

        def do_GET(self):  # noqa: N802 - BaseHTTPRequestHandler 约定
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
            except (json.JSONDecodeError, UnicodeDecodeError):
                body = {}
            body = body if isinstance(body, dict) else {}
            state.record(body)

            path = self.path.split("?")[0].rstrip("/")
            payload: bytes
            if not path.endswith("/chat/completions"):
                self.send_response(404)
                self.send_header("Content-Length", "0")
                self.end_headers()
                return

            messages = body.get("messages") or []
            last = messages[-1] if messages and isinstance(messages[-1], dict) else {}
            last_role = last.get("role")
            last_text = str(last.get("content") or "")

            if last_role == "user":
                if "run task158 probe" in last_text:
                    with state.lock:
                        state.phase = "bash1"
                        state.tool_turns += 1
                    payload = tool_call_response("call_task158_bash1", FIRST_COMMAND)
                elif "run task158 second" in last_text:
                    with state.lock:
                        state.phase = "bash2"
                        state.tool_turns += 1
                    payload = tool_call_response("call_task158_bash2", SECOND_COMMAND)
                elif "收尾被拦截" in last_text:
                    payload = advance_after_tool(state)
                else:
                    payload = text_response("TASK158-PROBE-UNEXPECTED")
            else:
                payload = advance_after_tool(state)

            self.send_response(200)
            self.send_header("Content-Type", "text/event-stream")
            self.send_header("Cache-Control", "no-cache")
            self.send_header("Connection", "close")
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


def block_hub_port() -> ThreadingHTTPServer | None:
    """占住 3457 并回 404，逼 jcc 走 direct fallback（避免 Hub 空注册表）。"""

    class UnavailableHandler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, fmt, *args):
            pass

        def do_GET(self):  # noqa: N802
            self.send_response(404)
            self.send_header("Content-Length", "0")
            self.end_headers()

        do_POST = do_GET

    try:
        server = ThreadingHTTPServer(("127.0.0.1", 3457), UnavailableHandler)
    except OSError as ex:
        print(f"[probe] 端口 3457 被占用（{ex}）—— 先结束 jcchub.exe 再跑", file=sys.stderr)
        return None
    threading.Thread(target=server.serve_forever, daemon=True).start()
    print("[probe] 3457 已占住并回 404 — jcc 走 direct fallback")
    return server


def write_isolated_settings(config_dir: Path, endpoint: str) -> Path:
    config_dir.mkdir(parents=True, exist_ok=True)
    settings_path = config_dir / "settings.json"
    settings = {
        "vendor": {
            "openai": {
                "provider": "openai",
                "protocol": "openai-compatible",
                "model": MODEL,
                "endpoint": endpoint,
                "apiKeyEnvVar": "OPENAI_API_KEY",
                "models": [],
                "modelsEndpoint": "models",
            }
        },
        "current": {"profile": "openai"},
        "autoFetchModels": False,
    }
    settings_path.write_text(json.dumps(settings, ensure_ascii=False, indent=2), encoding="utf-8")
    return settings_path


def jcc_env(config_dir: Path, endpoint: str) -> dict[str, str]:
    env = os.environ.copy()
    env.update(
        {
            "JCC_ALLOW_DIRECT_FALLBACK": "1",
            "JCC_VENDOR": "openai",
            "JCC_APP_DATA_FOLDER": str(config_dir),
            "JCC_ENDPOINT": endpoint,
            "JCC_SKIP_MODEL_FETCH": "1",
            "JCC_PERMISSION_MODE": "default",
            "JCC_LOG_LEVEL": "Error",
            "OPENAI_API_KEY": "sk-task158-probe",
        }
    )
    return env


def strip_ansi(text: str) -> str:
    return ANSI_RE.sub("", text)


class Transcript:
    """后台读取 PTY 输出，供谓词轮询。"""

    def __init__(self, proc: PtyProcess) -> None:
        self.proc = proc
        self.lock = threading.Lock()
        self.buffer = ""
        self.closed = False
        self.thread = threading.Thread(target=self._read_loop, daemon=True)
        self.thread.start()

    def _read_loop(self) -> None:
        while True:
            try:
                chunk = self.proc.read()
            except EOFError:
                break
            except Exception:
                break
            if not chunk:
                break
            with self.lock:
                self.buffer += chunk
            if len(self.buffer) > 200_000:
                with self.lock:
                    self.buffer = self.buffer[-150_000:]

    def text(self) -> str:
        with self.lock:
            return strip_ansi(self.buffer)

    def wait_for(self, needle: str, timeout: float, start: int = 0) -> bool:
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            if needle in self.text()[start:]:
                return True
            time.sleep(0.05)
        return False

    def count(self, needle: str) -> int:
        return self.text().count(needle)

    def length(self) -> int:
        return len(self.text())


def main() -> int:
    if not JCC.exists():
        print(f"[probe] jcc 不存在：{JCC}，先跑 dotnet build", file=sys.stderr)
        return 2

    hub = block_hub_port()
    if hub is None:
        return 2

    port = pick_free_port()
    endpoint = f"http://127.0.0.1:{port}"
    state = ProbeState()
    server = ThreadingHTTPServer(("127.0.0.1", port), make_handler(state))
    threading.Thread(target=server.serve_forever, daemon=True).start()
    print(f"[probe] mock OpenAI 就绪 {endpoint}")

    config_dir = Path(tempfile.mkdtemp(prefix="task158-e2e-"))
    settings_path = write_isolated_settings(config_dir, endpoint)
    print(f"[probe] 隔离配置目录 {config_dir}")

    cmd = [str(JCC), "--model", MODEL]
    proc = PtyProcess.spawn(cmd, cwd=str(REPO_ROOT), env=jcc_env(config_dir, endpoint), dimensions=(40, 120))
    transcript = Transcript(proc)

    try:
        if not transcript.wait_for("> ", 120):
            print("[probe] jcc 未就绪（无提示符）", file=sys.stderr)
            print(transcript.text()[-2000:], file=sys.stderr)
            return 2

        # 首屏提示符出现在引擎初始化完成前，过早输入会被丢弃；等快捷键提示稳定后再发。
        transcript.wait_for("查看快捷键", 60)
        time.sleep(3)
        proc.write("run task158 probe\r")

        if not transcript.wait_for("Do you want to proceed?", 90):
            print("[probe] 第一条命令未弹权限确认", file=sys.stderr)
            print(transcript.text()[-3000:], file=sys.stderr)
            return 1
        first_dialog_count = transcript.count("Do you want to proceed?")

        print("[probe] 第一条命令弹确认 — 按 2（始终允许本工具本次作用域）")
        proc.write("2")

        if not transcript.wait_for("TASK158-FIRST-DONE", 60):
            print("[probe] 第一条命令后未收到 mock 完成标记", file=sys.stderr)
            print(transcript.text()[-3000:], file=sys.stderr)
            return 1

        if transcript.count("Do you want to proceed?") != first_dialog_count:
            print("[probe] FAIL 始终允许后同一命令仍再次弹确认（规则未即时生效）", file=sys.stderr)
            print(transcript.text()[-3000:], file=sys.stderr)
            return 1

        deadline = time.monotonic() + 10
        while time.monotonic() < deadline:
            if settings_path.exists():
                data = json.loads(settings_path.read_text(encoding="utf-8"))
                allow = (data.get("current", {}).get("permissions", {}) or {}).get("allow", []) or []
                if any(entry.casefold() == EXPECTED_RULE.casefold() for entry in allow):
                    break
            time.sleep(0.1)
        data = json.loads(settings_path.read_text(encoding="utf-8"))
        allow = (data.get("current", {}).get("permissions", {}) or {}).get("allow", []) or []
        print(f"[probe] settings allow = {allow}")

        if not any(entry.casefold() == EXPECTED_RULE.casefold() for entry in allow):
            print(f"[probe] FAIL settings 未写入作用域规则 {EXPECTED_RULE!r}", file=sys.stderr)
            return 1
        if any(entry.casefold() == "bash" for entry in allow):
            print("[probe] FAIL settings 出现裸 Bash 工具级规则（会放行所有命令）", file=sys.stderr)
            return 1

        second_start = transcript.length()
        second_dialog_count = transcript.count("Do you want to proceed?")
        proc.write("run task158 second\r")

        deadline = time.monotonic() + 25
        while time.monotonic() < deadline:
            if transcript.count("Do you want to proceed?") > second_dialog_count:
                break
            time.sleep(0.05)
        else:
            print("[probe] FAIL 第二条命令未弹确认 — 前缀规则退化为整工具放行", file=sys.stderr)
            print(transcript.text()[-3000:], file=sys.stderr)
            return 1

        print("[probe] 第二条命令再次弹确认 — 按 3 拒绝")
        proc.write("3")

        if not transcript.wait_for("TASK158-SECOND-DONE", 30, second_start):
            print("[probe] 第二条命令后未收到 mock 完成标记", file=sys.stderr)
            print(transcript.text()[-3000:], file=sys.stderr)
            return 1

        print("[probe] PASS settings 只写前缀规则，且另一条命令仍需确认")
        return 0
    finally:
        try:
            (REPO_ROOT / "artifacts" / "task158-probe-transcript.txt").write_text(transcript.text(), encoding="utf-8")
            summary = [
                {
                    "last_role": (req.get("messages") or [{}])[-1].get("role") if req.get("messages") else None,
                    "roles": [m.get("role") for m in req.get("messages") or [] if isinstance(m, dict)],
                    "last_content": str((req.get("messages") or [{}])[-1].get("content"))[:120] if req.get("messages") else None,
                }
                for req in state.requests
            ]
            (REPO_ROOT / "artifacts" / "task158-probe-requests.json").write_text(
                json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
        except Exception:
            pass
        try:
            proc.terminate()
        except Exception:
            pass
        server.shutdown()
        hub.shutdown()


if __name__ == "__main__":
    sys.exit(main())

