#!/usr/bin/env python3
"""TASK153 真机探针：TUI 入口（打字）里的 `/model` 与 `/vendor` 是否影响后续回合。

为什么需要它：control_request 与 -p 两条入口已有进程级证据，但 TUI 走的是另一条链路
（ConPTY 键入 → REPL 命令分派 → 同一份 WorkflowConfig）。「调用同一个方法」不算证据。

做法：mock 服务端记录每个请求的 model 与协议路径；用 ConPTY 起 TUI，键入一条消息、
一条斜杠命令、再键入一条消息，最后比对服务端观测到的序列。

用法：
  python task153_tui_entry_probe.py                  # /model 场景
  python task153_tui_entry_probe.py --scenario vendor # /vendor 场景（协议路径变化）
  python task153_tui_entry_probe.py --keep-screen     # 打印最终屏幕（排查用）

依赖：pywinpty、pyte（pip install pywinpty pyte）。
退出码：0 = 断言全过；1 = 断言失败；2 = 环境/启动错误。
"""

from __future__ import annotations

import argparse
import json
import os
import socket
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
JCC = REPO_ROOT / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"

START_MODEL = "gpt-4o-mini"
SWITCH_MODEL = "gpt-4o"
TARGET_VENDOR = "anthropic"


class RequestLog:
    """服务端观测事实 —— 每条请求记 model 与协议路径。"""

    def __init__(self) -> None:
        self.lock = threading.Lock()
        self.requests: list[dict] = []

    def record(self, path: str, model: str | None, api_key_header: bool) -> None:
        with self.lock:
            self.requests.append({"path": path, "model": model, "x_api_key": api_key_header})

    def snapshot(self) -> list[dict]:
        with self.lock:
            return list(self.requests)


def openai_chunk(content: str, finish: str | None = None) -> bytes:
    payload = {
        "id": "chatcmpl-task153",
        "object": "chat.completion.chunk",
        "created": int(time.time()),
        "model": START_MODEL,
        "choices": [{"index": 0, "delta": ({"content": content} if content else {}), "finish_reason": finish}],
    }
    return f"data: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")


def anthropic_sse() -> bytes:
    events = [
        (
            "message_start",
            {
                "type": "message_start",
                "message": {
                    "id": "msg_task153",
                    "type": "message",
                    "role": "assistant",
                    "model": "probe-model",
                    "content": [],
                    "stop_reason": None,
                    "stop_sequence": None,
                    "usage": {"input_tokens": 10, "output_tokens": 1},
                },
            },
        ),
        ("content_block_start", {"type": "content_block_start", "index": 0, "content_block": {"type": "text", "text": ""}}),
        ("content_block_delta", {"type": "content_block_delta", "index": 0, "delta": {"type": "text_delta", "text": "ok"}}),
        ("content_block_stop", {"type": "content_block_stop", "index": 0}),
        (
            "message_delta",
            {"type": "message_delta", "delta": {"stop_reason": "end_turn", "stop_sequence": None}, "usage": {"output_tokens": 1}},
        ),
        ("message_stop", {"type": "message_stop"}),
    ]
    out = bytearray()
    for name, payload in events:
        out += f"event: {name}\ndata: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")
    return bytes(out)


def make_handler(log: RequestLog):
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
                model = json.loads(raw.decode("utf-8", errors="replace")).get("model")
            except (json.JSONDecodeError, AttributeError):
                model = None

            path = self.path.split("?")[0].rstrip("/")
            log.record(self.path, model, self.headers.get("x-api-key") is not None)

            if path.endswith("/messages"):
                body = anthropic_sse()
            elif path.endswith("/chat/completions"):
                body = openai_chunk("ok") + openai_chunk("", finish="stop") + b"data: [DONE]\n\n"
            else:
                self.send_response(404)
                self.send_header("Content-Length", "0")
                self.end_headers()
                return

            self.send_response(200)
            self.send_header("Content-Type", "text/event-stream")
            self.send_header("Cache-Control", "no-cache")
            self.send_header("Connection", "close")
            self.end_headers()
            try:
                self.wfile.write(body)
                self.wfile.flush()
            except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                pass

    return Handler


def pick_free_port() -> int:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.bind(("127.0.0.1", 0))
        return int(sock.getsockname()[1])


def tui_env(port: int) -> dict[str, str]:
    env = os.environ.copy()
    env.update(
        {
            "JCC_ALLOW_DIRECT_FALLBACK": "1",
            "JCC_VENDOR": "openai",
            "JCC_ENDPOINT": f"http://127.0.0.1:{port}",
            "JCC_SKIP_MODEL_FETCH": "1",
            "OPENAI_API_KEY": "sk-task153-probe",
            "ANTHROPIC_API_KEY": "sk-ant-task153-probe",
            "JCC_NO_MOUSE_TRACKING": "1",
            # 交互式主代理默认开轮次闸门（auto），要求模型收尾前调 round_gate 工具；
            # 桩服务端不会调工具，于是每轮重试 6 次后强制结束，第二句话就再也没机会发。
            "JCC_ROUND_GATE": "off",
        }
    )
    return env


class TuiSession:
    """ConPTY 里的一只 TUI —— 只做三件事：读屏、键入、等条件成立。"""

    def __init__(self, port: int) -> None:
        import pyte
        import winpty

        self._screen = pyte.Screen(120, 40)
        self._stream = pyte.Stream(self._screen)
        self._raw = ""
        # 启动模型必须显式指定：TUI 会用 settings.json 里的 profile 模型，env 里的 JCC_MODEL 不生效，
        # 起点模型和快速模型撞在一起时「换没换」就看不出来了（TASK152 踩过同一坑）。
        self._proc = winpty.PtyProcess.spawn(
            [str(JCC), "--model", START_MODEL],
            dimensions=(40, 120),
            cwd=str(REPO_ROOT),
            env=tui_env(port),
        )
        self._reader = threading.Thread(target=self._pump, daemon=True)
        self._reader.start()

    def _pump(self) -> None:
        while True:
            try:
                chunk = self._proc.read(4096)
            except (EOFError, OSError):
                return
            if not chunk:
                time.sleep(0.05)
                continue
            self._raw += chunk
            self._stream.feed(chunk)

    @property
    def screen_text(self) -> str:
        return "\n".join(self._screen.display)

    def wait_for(self, predicate, timeout: float, poll: float = 0.1) -> bool:
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            if predicate():
                return True
            time.sleep(poll)
        return False

    def send(self, text: str) -> None:
        self._proc.write(text)

    def close(self) -> None:
        try:
            self._proc.terminate(force=True)
        except Exception:  # noqa: BLE001 - 收尾尽力而为
            pass


def run_scenario(port: int, log: RequestLog, scenario: str) -> tuple[bool, list[dict], str]:
    session = TuiSession(port)
    try:
        ready = session.wait_for(lambda: ">" in session.screen_text and "引擎启动中" not in session.screen_text, 90)
        if not ready:
            return False, log.snapshot(), session.screen_text

        def count() -> int:
            return len(log.snapshot())

        session.send("第一轮：切换前回答一行\r")
        if not session.wait_for(lambda: count() >= 1, 90):
            return False, log.snapshot(), session.screen_text

        if scenario == "vendor":
            session.send(f"/vendor {TARGET_VENDOR}\r")
        else:
            session.send(f"/model {SWITCH_MODEL}\r")
        # 命令本身不产生请求，只能等它落地（屏幕出现命令回显后再发下一轮）。
        session.wait_for(lambda: count() >= 1, 5)
        time.sleep(2.0)

        session.send("第二轮：切换后回答一行\r")
        if not session.wait_for(lambda: count() >= 2, 90):
            return False, log.snapshot(), session.screen_text

        return True, log.snapshot(), session.screen_text
    finally:
        session.close()


def main() -> int:
    try:
        import pyte  # noqa: F401
        import winpty  # noqa: F401
    except ImportError:
        print("[probe] 缺少依赖：pip install pywinpty pyte", file=sys.stderr)
        return 2

    parser = argparse.ArgumentParser()
    parser.add_argument("--scenario", choices=["model", "vendor"], default="model")
    parser.add_argument("--keep-screen", action="store_true", help="打印最终屏幕")
    args = parser.parse_args()

    if not JCC.exists():
        print(f"[probe] 找不到 {JCC}，先编译 CLI", file=sys.stderr)
        return 2

    port = pick_free_port()
    log = RequestLog()
    server = ThreadingHTTPServer(("127.0.0.1", port), make_handler(log))
    server.daemon_threads = True
    threading.Thread(target=server.serve_forever, daemon=True).start()
    print(f"[probe] 服务端就绪 http://127.0.0.1:{port}")

    try:
        ok, requests, screen = run_scenario(port, log, args.scenario)
    finally:
        server.shutdown()

    if args.keep_screen:
        print("=== 最终屏幕 ===")
        print(screen)

    print(f"[probe] 服务端观测：{requests}")
    checks: list[tuple[str, bool, str]] = []
    if args.scenario == "vendor":
        first = requests[0] if requests else {}
        switched = [r for r in requests[1:] if r["path"].split("?")[0].rstrip("/").endswith("/messages")]
        checks = [
            ("第一轮走 OpenAI 协议路径", "chat/completions" in (first.get("path") or ""), f"path={first.get('path')}"),
            ("/vendor 之后走 Anthropic 协议路径", bool(switched), f"messages 请求数={len(switched)}"),
            ("Anthropic 请求带 x-api-key", bool(switched) and switched[0]["x_api_key"], ""),
        ]
    else:
        first_model = requests[0]["model"] if requests else None
        last_model = requests[-1]["model"] if requests else None
        checks = [
            ("第一轮用启动模型", first_model == START_MODEL, f"first={first_model}"),
            (
                "TUI 里 /model 之后下一轮换模型（判决性）",
                last_model == SWITCH_MODEL,
                f"last={last_model} 期望 {SWITCH_MODEL}",
            ),
            (
                "两轮请求都打到同一服务端（排除起点就不对）",
                len(requests) > 1,
                f"请求数={len(requests)}",
            ),
        ]

    print("\n[probe] 断言")
    failed = 0
    for name, passed, detail in checks:
        print(f"  {'PASS' if passed else 'FAIL'}  {name}  ({detail})")
        if not passed:
            failed += 1

    if not ok:
        print("[probe] FAIL 会话未跑完（超时或进程提前退出）")
        failed += 1

    print(f"\n[probe] {'全部通过' if failed == 0 else f'{failed} 条失败'}")
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
