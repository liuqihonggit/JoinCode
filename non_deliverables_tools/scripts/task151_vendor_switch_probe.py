#!/usr/bin/env python3
"""TASK151 真机探针：验证 `/vendor` 切换能把**后续回合**的请求换成目标供应商的协议实现。

为什么需要它：单元测试只能证明「切换服务把 Protocol/Endpoint/Definition 写进了共享 ProviderConfig」
与「路由层按指纹重建内层」两半各自成立，拼不出「进程里切供应商后下一轮请求真的换了协议路径」。
本脚本起一个同时说两种协议的服务端，记录每个 POST 的路径与关键请求头，
再驱动 jcc 跑两个回合，中间插一条 `/vendor anthropic`，最后比对协议事实：

  切换前 → POST …/chat/completions（OpenAI 协议实现）
  切换后 → POST …/messages       （Anthropic 协议实现，带 x-api-key / anthropic-version）

修复前的事实正好相反：`/vendor` 只改 Vendor + ModelId，协议实现不变，
第二个回合仍然是 chat/completions —— 于是新供应商的模型名被按旧协议发出去。

用法：
  python task151_vendor_switch_probe.py                 # 跑切换场景并断言
  python task151_vendor_switch_probe.py --server-only   # 只起服务端（手工调试）
  python task151_vendor_switch_probe.py --keep-log      # 保留 jcc stderr（排查用）

退出码：0 = 断言全过；1 = 断言失败；2 = 环境/启动错误。
"""

from __future__ import annotations

import argparse
import json
import os
import socket
import subprocess
import sys
import tempfile
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
JCC = REPO_ROOT / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"

TARGET_VENDOR = "anthropic"


class RequestLog:
    """服务端观测到的请求事实 —— 每条记 (路径, 是否有 x-api-key, 是否有 anthropic-version)。"""

    def __init__(self) -> None:
        self.lock = threading.Lock()
        self.requests: list[dict] = []

    def record(self, path: str, headers) -> None:
        with self.lock:
            self.requests.append(
                {
                    "path": path,
                    "api_key_header": headers.get("x-api-key") is not None,
                    "anthropic_version": headers.get("anthropic-version"),
                }
            )

    def snapshot(self) -> list[dict]:
        with self.lock:
            return list(self.requests)


def openai_chunk(content: str, finish: str | None = None) -> bytes:
    payload = {
        "id": "chatcmpl-task151",
        "object": "chat.completion.chunk",
        "created": int(time.time()),
        "model": "probe-model",
        "choices": [{"index": 0, "delta": ({"content": content} if content else {}), "finish_reason": finish}],
    }
    return f"data: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")


def anthropic_sse() -> bytes:
    """Anthropic Messages 流 — 事件名 + data 双行，与官方 SSE 形状一致。"""
    events = [
        (
            "message_start",
            {
                "type": "message_start",
                "message": {
                    "id": "msg_task151",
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
            if length:
                self.rfile.read(length)
            log.record(self.path, self.headers)

            path = self.path.split("?")[0].rstrip("/")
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


def jcc_env(port: int) -> dict[str, str]:
    env = os.environ.copy()
    env.update(
        {
            "JCC_ALLOW_DIRECT_FALLBACK": "1",
            "JCC_VENDOR": "openai",
            # 端点钉在本地服务端：切换不该把它改回官方地址（这正是 ApplyEndpoint 的保留分支）。
            # 协议仍会跟着供应商换，因此两条路径的形状差异就是本探针的判据。
            "JCC_ENDPOINT": f"http://127.0.0.1:{port}",
            "JCC_SKIP_MODEL_FETCH": "1",
            "OPENAI_API_KEY": "sk-task151-probe",
            "ANTHROPIC_API_KEY": "sk-ant-task151-probe",
        }
    )
    return env


def read_stdout(proc: subprocess.Popen, sink: list[dict]) -> None:
    assert proc.stdout is not None
    for raw in proc.stdout:
        line = raw.decode("utf-8", errors="replace").strip()
        if not line:
            continue
        try:
            message = json.loads(line)
        except json.JSONDecodeError:
            sink.append({"t": time.monotonic(), "type": "non-json", "raw": line})
            continue
        sink.append({"t": time.monotonic(), "type": message.get("type"), "message": message})


def wait_until(events: list[dict], predicate, timeout: float) -> bool:
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if predicate(events):
            return True
        time.sleep(0.05)
    return False


def has_type(events: list[dict], message_type: str) -> bool:
    return any(e["type"] == message_type for e in events)


def turn_count(events: list[dict]) -> int:
    return sum(1 for e in events if e["type"] == "result")


def run_probe(port: int) -> tuple[list[dict], int]:
    cmd = [
        str(JCC),
        "--input-format",
        "stream-json",
        "--output-format",
        "stream-json",
        "--model",
        "gpt-4o-mini",
    ]
    # stderr 必须落文件：jcc 的日志足以写满管道缓冲，把进程卡死在写 stderr 上。
    err_file = tempfile.TemporaryFile(mode="w+b")
    proc = subprocess.Popen(
        cmd,
        cwd=str(REPO_ROOT),
        env=jcc_env(port),
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        stderr=err_file,
    )
    events: list[dict] = []
    threading.Thread(target=read_stdout, args=(proc, events), daemon=True).start()
    assert proc.stdin is not None

    def write_line(obj: dict) -> None:
        proc.stdin.write((json.dumps(obj, ensure_ascii=False) + "\n").encode("utf-8"))
        proc.stdin.flush()

    # 读循环要等初始化管道跑完才启动；用未实现 subtype 探测控制面就绪。
    rounds = 0
    deadline = time.monotonic() + 150
    while time.monotonic() < deadline and not has_type(events, "control_response"):
        if proc.poll() is not None:
            break
        rounds += 1
        write_line({"type": "control_request", "request_id": f"probe-{rounds}", "request": {"subtype": "__probe__"}})
        wait_until(events, has_type_control_response, 1.5)
    if not has_type(events, "control_response"):
        print(f"[probe] 控制面就绪探测超时（{rounds} 轮）", file=sys.stderr)
        proc.kill()
        err_file.close()
        return events, -1
    print(f"[probe] 控制面就绪（探测 {rounds} 轮）")

    def send_turn(text: str, timeout: float = 90) -> bool:
        before = turn_count(events)
        write_line({"type": "user", "message": {"role": "user", "content": text}})
        return wait_until(events, lambda e: turn_count(e) > before, timeout)

    def send_command(text: str, settle: float = 4.0) -> None:
        """斜杠命令不一定产生 result 消息，只等一小段时间让它落地。"""
        before = turn_count(events)
        write_line({"type": "user", "message": {"role": "user", "content": text}})
        wait_until(events, lambda e: turn_count(e) > before, settle)

    if not send_turn("第一轮：切换前回答一行"):
        print("[probe] 第一轮超时", file=sys.stderr)
    send_command(f"/vendor {TARGET_VENDOR}")
    if not send_turn("第二轮：切换供应商后回答一行"):
        print("[probe] 第二轮超时", file=sys.stderr)

    try:
        proc.stdin.close()
    except OSError:
        pass
    try:
        exit_code = proc.wait(timeout=30)
    except subprocess.TimeoutExpired:
        proc.kill()
        exit_code = -1

    err_file.seek(0)
    stderr_text = err_file.read().decode("utf-8", errors="replace")
    err_file.close()
    if stderr_text:
        events.append({"t": time.monotonic(), "type": "stderr", "raw": stderr_text})
    return events, exit_code


def has_type_control_response(events: list[dict]) -> bool:
    return has_type(events, "control_response")


def assert_protocol_switched(requests: list[dict]) -> bool:
    """判据：切换前只出现 chat/completions，切换后出现 /messages，且后者带 anthropic 头。"""
    if len(requests) < 2:
        print(f"[probe] FAIL 服务端只收到 {len(requests)} 个请求，无法判断切换是否生效")
        return False

    first = requests[0]
    print(f"[probe] 请求#1 path={first['path']}")
    if "chat/completions" not in first["path"]:
        print("[probe] FAIL 第一轮不是 OpenAI 协议路径 —— 起点就不对，后面无从比较")
        return False

    anthropic_requests = [r for r in requests[1:] if r["path"].split("?")[0].rstrip("/").endswith("/messages")]
    print(f"[probe] 切换后请求数={len(requests) - 1} 其中 messages 路径={len(anthropic_requests)}")
    for request in requests[1:]:
        print(f"  [probe] path={request['path']} x-api-key={request['api_key_header']} "
              f"anthropic-version={request['anthropic_version']}")

    if not anthropic_requests:
        print("[probe] FAIL 切换后仍是旧协议路径 —— /vendor 没有换掉协议实现")
        return False
    if not anthropic_requests[0]["api_key_header"]:
        print("[probe] FAIL Anthropic 请求缺少 x-api-key 头 —— 认证方式没跟着协议换")
        return False
    return True


def summarize(events: list[dict]) -> None:
    for event in events:
        if event["type"] == "stderr":
            for line in event["raw"].splitlines():
                if "供应商" in line or "PROVIDER-ROUTE" in line or "LLM-PROVIDER" in line:
                    print(f"  [stderr] {line}")
        elif event["type"] == "non-json":
            print(f"  [non-json] {event['raw'][:120]}")
        elif event["type"] == "result":
            payload = event["message"]
            print(f"  [result] subtype={payload.get('subtype')} is_error={payload.get('is_error')}")


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--server-only", action="store_true", help="只起服务端（手工调试）")
    parser.add_argument("--keep-log", action="store_true", help="保留 jcc stderr")
    args = parser.parse_args()

    if not JCC.exists():
        print(f"[probe] 找不到 {JCC}，先编译 CLI", file=sys.stderr)
        return 2

    port = pick_free_port()
    log = RequestLog()
    server = ThreadingHTTPServer(("127.0.0.1", port), make_handler(log))
    threading.Thread(target=server.serve_forever, daemon=True).start()
    print(f"[probe] 服务端就绪 http://127.0.0.1:{port}")

    if args.server_only:
        try:
            while True:
                time.sleep(1)
        except KeyboardInterrupt:
            return 0

    try:
        events, exit_code = run_probe(port)
    finally:
        time.sleep(0.3)
        server.shutdown()

    requests = log.snapshot()
    print(f"[probe] 进程退出码={exit_code}")
    summarize(events)

    passed = assert_protocol_switched(requests)
    if exit_code != 0:
        print(f"[probe] FAIL 进程未正常退出（{exit_code}）")
        passed = False

    if args.keep_log:
        for event in events:
            if event["type"] == "stderr":
                Path(tempfile.gettempdir(), "task151_jcc_stderr.log").write_text(event["raw"], encoding="utf-8")
                print(f"[probe] stderr 已写入 {tempfile.gettempdir()}/task151_jcc_stderr.log")

    print("[probe] PASS" if passed else "[probe] FAIL")
    return 0 if passed else 1


if __name__ == "__main__":
    sys.exit(main())
