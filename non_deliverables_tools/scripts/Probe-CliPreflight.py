#!/usr/bin/env python3
"""ADR 0266 小批真机探针 — 开机预检 + 提示词动态捕获当前平台 CLI 清单（二值验证）。

用法（仓库根执行，先构建 jcc.exe）：
  python non_deliverables_tools/scripts/Probe-CliPreflight.py --arm off
  python non_deliverables_tools/scripts/Probe-CliPreflight.py --arm on
  python non_deliverables_tools/scripts/Probe-CliPreflight.py --arm prompt-off
  python non_deliverables_tools/scripts/Probe-CliPreflight.py --arm resolution-off

每个臂用隔离 appdata/工作目录 + 本地 mock OpenAI 兼容服务端跑一回合，抓系统提示词与
JCC_DEBUGLOG 的 [CLI-PREFLIGHT] 行，验证：
  off            总开关关：日志 enabled=false，提示词走旧版静态目录（Windows 为无后缀基名）
  on             总开关开：日志 enabled=true prompt=True exeResolution=True，提示词展示平台可执行名
  prompt-off     提示词目录子开关关：日志 prompt=False，提示词回退静态目录
  resolution-off 命令解析子开关关：日志 exeResolution=False
证据落到 .xxx/cli-preflight/<arm>/（request.json / run.log / summary.json）。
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
EVIDENCE_ROOT = REPO / ".xxx" / "cli-preflight"
WORK_ROOT = Path(tempfile.gettempdir()) / "qwenwork"
MODEL = "gpt-4o-mini"
PLATFORM_EXE = "jcc-tool-system.exe" if os.name == "nt" else "jcc-tool-system"
LEGACY_EXE = "jcc-tool-system"
SYSTEM_GROUP_RE = re.compile(r"system（(jcc-tool-system(?:\.exe)?)，(\d+) 个）")
PREFLIGHT_RE = re.compile(r"\[CLI-PREFLIGHT\] ([^\r\n]+)")

ARM_FLAGS: dict[str, dict[str, str]] = {
    "off": {"JCC_CLI_PREFLIGHT": "0"},
    "on": {"JCC_CLI_PREFLIGHT": "1"},
    "prompt-off": {"JCC_CLI_PREFLIGHT": "1", "JCC_CLI_PREFLIGHT_PROMPT_CATALOG": "0"},
    "resolution-off": {"JCC_CLI_PREFLIGHT": "1", "JCC_CLI_PREFLIGHT_EXE_RESOLUTION": "0"},
}


def message_text(content) -> str:
    if isinstance(content, str):
        return content
    if isinstance(content, list):
        return "\n".join(b.get("text", "") for b in content if isinstance(b, dict) and isinstance(b.get("text"), str))
    return ""


def sse(payload: dict) -> bytes:
    return f"data: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")


def text_sse(text: str) -> bytes:
    base = {"id": "chatcmpl-adr0266-preflight", "object": "chat.completion.chunk", "created": int(time.time()), "model": MODEL}
    return b"".join([
        sse({**base, "choices": [{"index": 0, "delta": {"content": text}, "finish_reason": None}]}),
        sse({**base, "choices": [{"index": 0, "delta": {}, "finish_reason": "stop"}]}),
        sse({**base, "choices": [], "usage": {"prompt_tokens": 100, "completion_tokens": 1, "total_tokens": 101}}),
        b"data: [DONE]\n\n",
    ])


class Capture:
    def __init__(self) -> None:
        self.lock = threading.Lock()
        self.requests: list[dict] = []

    def add(self, record: dict) -> None:
        with self.lock:
            self.requests.append(record)

    def snapshot(self) -> list[dict]:
        with self.lock:
            return list(self.requests)


def make_handler(capture: Capture):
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
            system_text = "\n".join(message_text(m.get("content")) for m in msgs if m.get("role") == "system")
            match = SYSTEM_GROUP_RE.search(system_text)
            capture.add({
                "system_text": system_text,
                "system_group_exe": match.group(1) if match else None,
                "system_group_count": int(match.group(2)) if match else None,
            })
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


def evaluate(arm: str, reqs: list[dict], combined: str) -> dict[str, bool]:
    first = reqs[0] if reqs else {}
    preflight = PREFLIGHT_RE.search(combined)
    line = preflight.group(1) if preflight else ""
    exe = first.get("system_group_exe")
    checks: dict[str, bool] = {
        "system_prompt_has_cli_catalog": first.get("system_group_count") == 75,
        "preflight_log_present": bool(line),
    }
    if arm == "off":
        checks["master_switch_logged_off"] = "enabled=false" in line
        checks["prompt_uses_legacy_base_name"] = exe == LEGACY_EXE
    elif arm == "on":
        checks["master_switch_logged_on"] = "enabled=true" in line
        checks["prompt_and_resolution_logged_on"] = "prompt=True" in line and "exeResolution=True" in line
        checks["prompt_uses_platform_exe_name"] = exe == PLATFORM_EXE
        checks["preflight_found_groups"] = "available=" in line and "missing=0" in line and "conclusive=True" in line
    elif arm == "prompt-off":
        checks["prompt_child_logged_off"] = "prompt=False" in line
        checks["prompt_falls_back_to_legacy_base_name"] = exe == LEGACY_EXE
    elif arm == "resolution-off":
        checks["resolution_child_logged_off"] = "exeResolution=False" in line
    return checks


def run_arm(arm: str) -> dict:
    evidence = EVIDENCE_ROOT / arm
    evidence.mkdir(parents=True, exist_ok=True)
    workdir = WORK_ROOT / f"cli-preflight-{arm}-{int(time.time())}"
    workdir.mkdir(parents=True, exist_ok=True)
    appdata = workdir / "appdata"
    capture = Capture()
    port = pick_free_port()
    write_settings(appdata, port)
    server = ThreadingHTTPServer(("127.0.0.1", port), make_handler(capture))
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

    payload = json.dumps({"type": "user", "message": {"role": "user", "content": "汇报当前可用工具"}}, ensure_ascii=False) + "\n"
    proc.stdin.write(payload.encode("utf-8"))
    proc.stdin.flush()
    end = time.monotonic() + 90.0
    while time.monotonic() < end:
        with lock:
            if result_count >= 1:
                break
        time.sleep(0.1)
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
    reqs = capture.snapshot()
    public_reqs = [{k: v for k, v in req.items() if k != "system_text"} for req in reqs]
    (evidence / "request.json").write_text(json.dumps(public_reqs, ensure_ascii=False, indent=2), encoding="utf-8")

    checks = evaluate(arm, reqs, combined)
    summary = {"arm": arm, "checks": checks, "passed": all(checks.values()), "request_count": len(reqs)}
    (evidence / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps(summary, ensure_ascii=False))
    for req in public_reqs:
        print(f"  system_group_exe={req['system_group_exe']} system_group_count={req['system_group_count']}")
    return summary


def main() -> int:
    parser = argparse.ArgumentParser(description="ADR 0266 开机预检真机探针")
    parser.add_argument("--arm", required=True, choices=sorted(ARM_FLAGS))
    args = parser.parse_args()
    if not JCC.is_file():
        print(f"[probe] 找不到 jcc.exe: {JCC}", file=sys.stderr)
        return 2
    summary = run_arm(args.arm)
    return 0 if summary["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())