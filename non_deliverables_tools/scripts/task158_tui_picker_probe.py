#!/usr/bin/env python3
"""TASK158 真机探针：TUI 选择器回调（`ModelPickerAssembly.ApplyModel` /
`VendorPickerAssembly.ApplyVendor`）在进程里到底有没有生效。

为什么需要它：这两个回调只有单测覆盖 —— 单测证明「调用后共享 ProviderConfig 变了」，
证明不了「用户在选择器里按回车之后，下一轮请求真的换了」。「调的是同一个方法」不算证据。

和 TASK156 的分工（别混）：
  - TASK156 验的是**斜杠命令**入口（`/vendor anthropic` 带参 → VendorCommand）；
  - 本探针验的是**选择器**入口（`/vendor` 无参 → CommandPickerEngine → 模态里 ↑↓ + 回车 → 回调）。
  两条链的终点都落在同一份 WorkflowConfig 上，但中间没有一行共用代码。

做法：ConPTY 起 TUI，键入一轮 → 打开选择器 → 用方向键把焦点挪到目标行 → 回车 → 再键入一轮；
比对三处独立事实：服务端看到的协议路径/模型、磁盘上 settings.json 的 current.profile/current.model、
以及屏幕上的选择器模态与焦点行。

用法：
  python task158_tui_picker_probe.py                   # 两个场景都跑
  python task158_tui_picker_probe.py --scenario model
  python task158_tui_picker_probe.py --scenario vendor
  python task158_tui_picker_probe.py --keep-screen     # 打印最终屏幕（排查用）

依赖：pywinpty、pyte（pip install pywinpty pyte）。
退出码：0 = 断言全过；1 = 断言失败；2 = 环境/启动错误。
"""

from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import socket
import sys
import tempfile
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
JCC = REPO_ROOT / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"

START_MODEL = "gpt-4o-mini"
NEXT_MODEL = "gpt-4o"            # openai 模型清单第二项 —— 焦点初始在起始模型，按一次 ↓ 就是它
TARGET_VENDOR = "anthropic"
SWITCHED_MODEL = "claude-sonnet-probe"

# 选择器行的渲染形态（MessageRenderer.RenderModelListRow）：焦点 "❯ N. 名称"，非焦点 "  N. 名称"。
ROW_RE = re.compile(r"^\s*([❯]?)\s*(\d+)\.\s+(\S.*?)\s*$")
DOWN = "\x1b[B"


class RequestLog:
    """服务端观测事实 —— 每条请求记协议路径、模型与认证头。"""

    def __init__(self) -> None:
        self.lock = threading.Lock()
        self.requests: list[dict] = []

    def record(self, path: str, model: str | None, api_key_header: bool) -> None:
        with self.lock:
            self.requests.append({"path": path, "model": model, "x_api_key": api_key_header})

    def snapshot(self) -> list[dict]:
        with self.lock:
            return list(self.requests)


def openai_chunk(content: str, finish: str | None = None, usage: dict | None = None) -> bytes:
    payload = {
        "id": "chatcmpl-task158",
        "object": "chat.completion.chunk",
        "created": int(time.time()),
        "model": START_MODEL,
        "choices": [{"index": 0, "delta": ({"content": content} if content else {}), "finish_reason": finish}],
    }
    if usage is not None:
        payload["usage"] = usage
    return f"data: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")


def anthropic_sse() -> bytes:
    events = [
        (
            "message_start",
            {
                "type": "message_start",
                "message": {
                    "id": "msg_task158",
                    "type": "message",
                    "role": "assistant",
                    "model": SWITCHED_MODEL,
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
                body = json.loads(raw)
            except (json.JSONDecodeError, UnicodeDecodeError):
                body = {}
            log.record(self.path, body.get("model") if isinstance(body, dict) else None, self.headers.get("x-api-key") is not None)

            path = self.path.split("?")[0].rstrip("/")
            if path.endswith("/messages"):
                payload = anthropic_sse()
            elif path.endswith("/chat/completions"):
                payload = openai_chunk("ok") + openai_chunk("", finish="stop", usage={
                    "prompt_tokens": 10, "completion_tokens": 1, "total_tokens": 11,
                    "prompt_cache_hit_tokens": 0, "prompt_cache_miss_tokens": 0,
                }) + b"data: [DONE]\n\n"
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
                self.wfile.write(payload)
                self.wfile.flush()
            except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                pass

    return Handler


def pick_free_port() -> int:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.bind(("127.0.0.1", 0))
        return int(sock.getsockname()[1])


def write_isolated_settings(config_dir: Path, port: int) -> None:
    """隔离配置目录 —— 不碰用户真实的 ~/.jcc。

    models 显式写三条且 displayName 用 A/B/C：选择器清单按目录序展示，焦点初始落在当前模型，
    按一次 ↓ 的落点是确定的 —— 不写死这份清单，模型场景就会依赖内置目录，落点随时会漂。
    """
    endpoint = f"http://127.0.0.1:{port}"

    def model(model_id: str, name: str) -> dict:
        return {"id": model_id, "canonicalId": model_id, "displayName": name, "contextWindow": 262144}

    settings = {
        "vendor": {
            "openai": {
                "provider": "openai",
                "protocol": "openai-compatible",
                "model": START_MODEL,
                "endpoint": endpoint,
                "apiKeyEnvVar": "OPENAI_API_KEY",
                "models": [
                    model(START_MODEL, "MODEL-A"),
                    model(NEXT_MODEL, "MODEL-B"),
                    model("gpt-4.1-mini", "MODEL-C"),
                ],
                "modelsEndpoint": "models",
            },
            TARGET_VENDOR: {
                "provider": TARGET_VENDOR,
                "protocol": "anthropic",
                "model": SWITCHED_MODEL,
                "endpoint": endpoint,
                "apiKeyEnvVar": "ANTHROPIC_API_KEY",
                "models": [model(SWITCHED_MODEL, "CLAUDE-A")],
                "modelsEndpoint": "models",
            },
        },
        "current": {"profile": "openai"},
        "autoFetchModels": False,
    }
    config_dir.mkdir(parents=True, exist_ok=True)
    (config_dir / "settings.json").write_text(json.dumps(settings, ensure_ascii=False, indent=2), encoding="utf-8")


def read_settings(config_dir: Path) -> dict:
    path = config_dir / "settings.json"
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError):
        return {}


def tui_env(port: int, config_dir: Path) -> dict[str, str]:
    env = os.environ.copy()
    env.update(
        {
            "JCC_ALLOW_DIRECT_FALLBACK": "1",
            "JCC_VENDOR": "openai",
            "JCC_ENDPOINT": f"http://127.0.0.1:{port}",
            "JCC_APP_DATA_FOLDER": str(config_dir),
            "JCC_SKIP_MODEL_FETCH": "1",
            "JCC_NO_MOUSE_TRACKING": "1",
            # 交互式主代理默认开轮次闸门（auto），桩服务端不会调 round_gate 工具，
            # 于是每轮重试 6 次后强制结束，第二句话就再没机会发（TASK156 踩过）。
            "JCC_ROUND_GATE": "off",
            "OPENAI_API_KEY": "sk-task158-probe",
            "ANTHROPIC_API_KEY": "sk-ant-task158-probe",
        }
    )
    return env


def picker_rows(screen_text: str) -> list[dict]:
    """从屏幕文本里抽出选择器行 —— 只认渲染契约（"❯ N. 名称" / "  N. 名称"）。"""
    rows: list[dict] = []
    for line in screen_text.splitlines():
        match = ROW_RE.match(line)
        if match:
            rows.append({"focused": match.group(1) == "❯", "index": int(match.group(2)) - 1, "text": match.group(3)})
    return rows


class TuiSession:
    """ConPTY 里的一只 TUI —— 读屏、键入、等条件成立。"""

    def __init__(self, port: int, config_dir: Path) -> None:
        import pyte
        import winpty

        self._screen = pyte.Screen(120, 40)
        self._stream = pyte.Stream(self._screen)
        # 起点模型必须显式指定：TUI 用 settings.json 的 profile 模型，env 里的 JCC_MODEL 不生效。
        self._proc = winpty.PtyProcess.spawn(
            [str(JCC), "--model", START_MODEL],
            dimensions=(40, 120),
            cwd=str(REPO_ROOT),
            env=tui_env(port, config_dir),
        )
        threading.Thread(target=self._pump, daemon=True).start()

    def _pump(self) -> None:
        while True:
            try:
                chunk = self._proc.read(4096)
            except (EOFError, OSError):
                return
            if not chunk:
                time.sleep(0.05)
                continue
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

    def key(self, text: str, settle: float = 0.2) -> None:
        self._proc.write(text)
        time.sleep(settle)

    def close(self) -> None:
        try:
            self._proc.terminate(force=True)
        except Exception:  # noqa: BLE001 - 收尾尽力而为
            pass


def focus_target(session: TuiSession, title: str, predicate, max_steps: int = 25) -> dict | None:
    """在已打开的选择器里把焦点挪到目标行 —— 每一步都用屏幕复核，不靠「按几次↓」的假设。"""
    for _ in range(max_steps):
        rows = picker_rows(session.screen_text)
        focused = next((row for row in rows if row["focused"]), None)
        if focused is not None and predicate(focused):
            return focused
        if focused is None and not rows:
            return None
        session.key(DOWN)
    return None


def run_scenario(port: int, config_dir: Path, log: RequestLog, scenario: str) -> tuple[bool, list[dict], str, dict]:
    """一轮 → 打开选择器 → 方向键 + 回车 → 再一轮。返回 (跑完, 请求快照, 最终屏幕, 选择器焦点行)。"""
    session = TuiSession(port, config_dir)
    focused_row: dict = {}
    try:
        if not session.wait_for(lambda: ">" in session.screen_text and "引擎启动中" not in session.screen_text, 120):
            return False, log.snapshot(), session.screen_text, focused_row

        def count() -> int:
            return len(log.snapshot())

        session.send("第一轮：切换前回答一行\r")
        if not session.wait_for(lambda: count() >= 1, 120):
            return False, log.snapshot(), session.screen_text, focused_row

        # 关键差异：这里只打 "/vendor"（无参）。带参走的是 VendorCommand，本探针要验的是选择器回调。
        title = "Select 供应商" if scenario == "vendor" else "Select 模型"
        session.send(f"/{'vendor' if scenario == 'vendor' else 'model'}\r")
        if not session.wait_for(lambda: title in session.screen_text, 20):
            return False, log.snapshot(), session.screen_text, focused_row

        if scenario == "vendor":
            predicate = lambda row: TARGET_VENDOR in row["text"].lower()  # noqa: E731 - 局部谓词
        else:
            predicate = lambda row: row["text"].startswith("MODEL-B")    # noqa: E731 - 局部谓词
        row = focus_target(session, title, predicate)
        if row is None:
            return False, log.snapshot(), session.screen_text, focused_row
        focused_row = row

        session.key("\r", settle=1.5)
        # 模态收尾 = 回调跑完（CompleteModelPicker 先移除对话框再回调）；等它消失再发下一轮。
        if not session.wait_for(lambda: title not in session.screen_text, 20):
            return False, log.snapshot(), session.screen_text, focused_row
        time.sleep(1.5)

        session.send("第二轮：选择器确认后回答一行\r")
        if not session.wait_for(lambda: count() >= 2, 120):
            return False, log.snapshot(), session.screen_text, focused_row

        return True, log.snapshot(), session.screen_text, focused_row
    finally:
        session.close()


def check_vendor(requests: list[dict], settings: dict, focused_row: dict) -> list[tuple[str, bool, str]]:
    first = requests[0] if requests else {}
    after = [r for r in requests[1:]]
    second = after[0] if after else {}
    return [
        ("选择器里焦点落在了目标供应商行", bool(focused_row) and TARGET_VENDOR in focused_row.get("text", "").lower(),
         f"focus={focused_row.get('text')}"),
        ("第一轮走 OpenAI 协议路径", "chat/completions" in (first.get("path") or ""), f"#1={first.get('path')}"),
        (
            "选择器确认后协议实现换成 Anthropic（判决性）",
            (second.get("path") or "").split("?")[0].rstrip("/").endswith("/messages"),
            f"#2={second.get('path')}",
        ),
        ("Anthropic 请求带 x-api-key", bool(second.get("x_api_key")), ""),
        ("默认模型跟随新供应商", second.get("model") == SWITCHED_MODEL, f"#2 model={second.get('model')} 期望 {SWITCHED_MODEL}"),
        (
            "profile 已持久化到 settings.json（回调的另一半）",
            (settings.get("current") or {}).get("profile") == TARGET_VENDOR,
            f"current.profile={(settings.get('current') or {}).get('profile')}",
        ),
    ]


def check_model(requests: list[dict], settings: dict, focused_row: dict) -> list[tuple[str, bool, str]]:
    first = requests[0] if requests else {}
    second = requests[1] if len(requests) > 1 else {}
    # key "model" 落盘在 vendor.{当前供应商}.model（ConfigKeyRegistry.Path 带 ProfilePlaceholder），
    # 不在 current.model —— 读错位置就会得到「磁盘没写」的假红（本轮就踩过一次）。
    profile = (settings.get("current") or {}).get("profile") or "openai"
    persisted = ((settings.get("vendor") or {}).get(profile) or {}).get("model")
    return [
        ("选择器里焦点落在了下一项（MODEL-B）", bool(focused_row) and focused_row.get("text", "").startswith("MODEL-B"),
         f"focus={focused_row.get('text')}"),
        ("第一轮用启动模型", first.get("model") == START_MODEL, f"#1 model={first.get('model')}"),
        (
            "选择器确认后下一轮换模型（判决性）",
            second.get("model") == NEXT_MODEL,
            f"#2 model={second.get('model')} 期望 {NEXT_MODEL}",
        ),
        (
            "磁盘上的 current.model 与请求里的一致（回调写回的唯一可查凭据）",
            persisted == second.get("model"),
            f"vendor.{profile}.model={persisted} 请求={second.get('model')}",
        ),
        ("协议没被模型切换改动（同供应商）", "chat/completions" in (second.get("path") or ""), f"#2={second.get('path')}"),
    ]


def main() -> int:
    try:
        import pyte  # noqa: F401
        import winpty  # noqa: F401
    except ImportError:
        print("[probe] 缺少依赖：pip install pywinpty pyte", file=sys.stderr)
        return 2

    parser = argparse.ArgumentParser()
    parser.add_argument("--scenario", choices=["model", "vendor", "both"], default="both")
    parser.add_argument("--keep-screen", action="store_true", help="打印最终屏幕")
    parser.add_argument("--keep-config", action="store_true", help="保留临时配置目录")
    args = parser.parse_args()

    if not JCC.exists():
        print(f"[probe] 找不到 {JCC}，先编译 CLI", file=sys.stderr)
        return 2

    scenarios = ["model", "vendor"] if args.scenario == "both" else [args.scenario]
    failed = 0
    for scenario in scenarios:
        print(f"\n===== 场景 {scenario} =====")
        port = pick_free_port()
        log = RequestLog()
        server = ThreadingHTTPServer(("127.0.0.1", port), make_handler(log))
        server.daemon_threads = True
        threading.Thread(target=server.serve_forever, daemon=True).start()

        config_dir = Path(tempfile.mkdtemp(prefix=f"task158-{scenario}-"))
        write_isolated_settings(config_dir, port)
        print(f"[probe] 服务端 http://127.0.0.1:{port}，配置目录 {config_dir}")

        try:
            ok, requests, screen, focused_row = run_scenario(port, config_dir, log, scenario)
        finally:
            server.shutdown()
            time.sleep(0.3)

        settings = read_settings(config_dir)
        if args.keep_screen:
            print("=== 最终屏幕 ===")
            print(screen)

        print(f"[probe] 服务端观测：{requests}")
        print(f"[probe] 磁盘 current：{settings.get('current')}")
        print(f"[probe] 选择器焦点行：{focused_row}")

        checks = check_vendor(requests, settings, focused_row) if scenario == "vendor" \
            else check_model(requests, settings, focused_row)
        print("\n[probe] 断言")
        for name, passed, detail in checks:
            print(f"  {'PASS' if passed else 'FAIL'}  {name}  ({detail})")
            if not passed:
                failed += 1

        if not ok:
            print("[probe] FAIL 会话未跑完（超时、选择器没打开或进程提前退出）")
            failed += 1

        if not args.keep_config:
            shutil.rmtree(config_dir, ignore_errors=True)

    print(f"\n[probe] {'全部通过' if failed == 0 else f'{failed} 条失败'}")
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
