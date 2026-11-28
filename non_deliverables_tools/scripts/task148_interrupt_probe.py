#!/usr/bin/env python3
"""TASK148 真机探针：验证 SDK control_request/interrupt 能否真正打断在途 HTTP 流。

为什么需要它：现有 DeepSeek.MockServer 一次把整段 SSE 写完（无延迟），
「打断在途查询」在那种服务端上必然瞬间结束，无法区分「被取消」与「正常跑完」。
本脚本起一个慢速 OpenAI 兼容 SSE 服务端（默认 30 个 chunk × 300ms ≈ 9s），
并记录服务端是否在发送完成前观察到客户端断开。

用法：
  python task148_interrupt_probe.py                # 跑 interrupt 场景并断言
  python task148_interrupt_probe.py --scenario single   # 只验证连通（不发 interrupt）
  python task148_interrupt_probe.py --server-only  # 只起慢速服务端（手工调试）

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

DEFAULT_CHUNKS = 30
DEFAULT_DELAY_MS = 300


class SlowStreamState:
    """服务端观测到的请求事实（供断言使用）。

    started 必须在**收到请求时**就置位：若等到流写完才记录，探针会误以为
    「此时请求才刚开始」，实际回合早已跑完，interrupt 必然打空（实测踩过）。
    """

    def __init__(self) -> None:
        self.lock = threading.Lock()
        self.requests: list[dict] = []
        self.started = threading.Event()

    def mark_started(self) -> None:
        self.started.set()

    def record(self, item: dict) -> None:
        with self.lock:
            self.requests.append(item)


def build_chunk(content: str, finish: str | None = None, usage: dict | None = None) -> bytes:
    payload = {
        "id": "chatcmpl-task144",
        "object": "chat.completion.chunk",
        "created": int(time.time()),
        "model": "mock-slow",
        "choices": [{"index": 0, "delta": ({"content": content} if content else {}), "finish_reason": finish}],
    }
    if usage is not None:
        payload["usage"] = usage
    return f"data: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")


def make_handler(state: SlowStreamState, chunks: int, delay_ms: float):
    class Handler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, fmt, *args):  # 静默默认访问日志，避免污染探针输出
            pass

        def do_GET(self):  # noqa: N802 - BaseHTTPRequestHandler 约定
            if self.path.rstrip("/").endswith("/models"):
                body = json.dumps(
                    {"object": "list", "data": [{"id": "mock-slow", "object": "model", "created": 0, "owned_by": "probe"}]}
                ).encode("utf-8")
                self.send_response(200)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)
                return
            self.send_response(404)
            self.send_header("Content-Length", "0")
            self.end_headers()

        def do_POST(self):  # noqa: N802
            if not self.path.rstrip("/").endswith("/chat/completions"):
                self.send_response(404)
                self.send_header("Content-Length", "0")
                self.end_headers()
                return

            length = int(self.headers.get("Content-Length") or 0)
            raw_body = self.rfile.read(length) if length else b"{}"
            try:
                request_model = json.loads(raw_body.decode("utf-8", errors="replace")).get("model")
            except (json.JSONDecodeError, AttributeError):
                request_model = None

            state.mark_started()
            started = time.monotonic()
            sent = 0
            aborted = False
            self.send_response(200)
            self.send_header("Content-Type", "text/event-stream")
            self.send_header("Cache-Control", "no-cache")
            self.send_header("Connection", "close")
            self.end_headers()

            try:
                self.wfile.write(build_chunk("", finish=None))
                self.wfile.flush()
                for index in range(chunks):
                    time.sleep(delay_ms / 1000.0)
                    self.wfile.write(build_chunk(f"chunk-{index} "))
                    self.wfile.flush()
                    sent += 1
                usage = {
                    "prompt_tokens": 10,
                    "completion_tokens": chunks,
                    "total_tokens": 10 + chunks,
                    "prompt_cache_hit_tokens": 0,
                    "prompt_cache_miss_tokens": 0,
                }
                self.wfile.write(build_chunk("", finish="stop", usage=usage))
                self.wfile.write(b"data: [DONE]\n\n")
                self.wfile.flush()
            except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                # 客户端在流结束前断开 —— 这正是「interrupt 打到 HTTP 层」的观测点。
                aborted = True
            finally:
                state.record(
                    {
                        "model": request_model,
                        "chunks_total": chunks,
                        "chunks_sent": sent,
                        "aborted": aborted,
                        "elapsed_ms": round((time.monotonic() - started) * 1000),
                    }
                )

    return Handler


def start_server(port: int, chunks: int, delay_ms: float) -> tuple[ThreadingHTTPServer, SlowStreamState, threading.Thread]:
    state = SlowStreamState()
    server = ThreadingHTTPServer(("127.0.0.1", port), make_handler(state, chunks, delay_ms))
    server.daemon_threads = True
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    return server, state, thread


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
            "JCC_ENDPOINT": f"http://127.0.0.1:{port}",
            "JCC_SKIP_MODEL_FETCH": "1",
            "OPENAI_API_KEY": "sk-task144-probe",
            "JCC_DEBUGLOG": "1",
        }
    )
    return env


def read_stdout(proc: subprocess.Popen, sink: list[dict], stop: threading.Event) -> None:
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
    stop.set()


def wait_until(events: list[dict], predicate, timeout: float) -> bool:
    """轮询事件列表直到 predicate 成立（读线程 append，GIL 下安全）。"""
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if predicate(events):
            return True
        time.sleep(0.05)
    return False


def has_type(events: list[dict], message_type: str) -> bool:
    return any(e["type"] == message_type for e in events)


def run_jcc(port: int, scenario: str, state: SlowStreamState) -> tuple[list[dict], int]:
    cmd = [
        str(JCC),
        "--input-format",
        "stream-json",
        "--output-format",
        "stream-json",
        "--model",
        "gpt-4o-mini",  # 必须是 ~/.jcc/providers_llm/openai/models.json 已注册的 id（GRD016）
    ]
    # stderr 必须落文件：JCC_DEBUGLOG=1 的日志量足以写满管道缓冲，把 jcc 卡死在写 stderr 上
    # （实测表现：读循环停止、控制行探测永不应答、进程挂住）。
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
    reader = threading.Thread(target=read_stdout, args=(proc, events, threading.Event()), daemon=True)
    reader.start()

    assert proc.stdin is not None

    def write_line(obj: dict) -> float:
        proc.stdin.write((json.dumps(obj, ensure_ascii=False) + "\n").encode("utf-8"))
        proc.stdin.flush()
        return time.monotonic()

    # 读循环要等初始化管道跑完才启动；早于它就绪写进 stdin 的行会被初始化阶段吞掉
    # （实测：init 事件后立刻写 user 行，进程永远收不到回合）。
    # 用控制行探测：未实现 subtype 会立刻回 error，收到应答即代表控制面已就绪。
    probe_rounds = 0
    ready_deadline = time.monotonic() + 150
    while time.monotonic() < ready_deadline and not has_type(events, "control_response"):
        if proc.poll() is not None:
            break
        probe_rounds += 1
        write_line(
            {"type": "control_request", "request_id": f"probe-{probe_rounds}", "request": {"subtype": "__probe__"}}
        )
        wait_until(events, lambda e: has_type(e, "control_response"), 1.5)

    if not has_type(events, "control_response"):
        print(f"[probe] 控制面就绪探测超时（{probe_rounds} 轮）", file=sys.stderr)
        proc.kill()
        return events, -1
    print(f"[probe] 控制面就绪（探测 {probe_rounds} 轮）")

    def turn_count() -> int:
        return sum(1 for e in events if e["type"] == "result")

    def send_turn(text: str, timeout: float = 90) -> bool:
        before = turn_count()
        write_line({"type": "user", "message": {"role": "user", "content": text}})
        return wait_until(events, lambda e: sum(1 for x in e if x["type"] == "result") > before, timeout)

    interrupted_at = 0.0
    if scenario == "model-switch":
        # 运行时切模型实验：先跑一轮，再用 /model 切，再跑一轮，比较两次请求体的 model 字段。
        for text in ["hi", "/model gpt-4o", "hi again"]:
            if not send_turn(text):
                print(f"[probe] 回合超时：{text}", file=sys.stderr)
                break
    else:
        write_line({"type": "user", "message": {"role": "user", "content": "请慢速回答"}})
        if scenario == "interrupt":
            # 以「服务端已收到 chat/completions 请求」为在途 HTTP 的确证，再等半秒让若干 chunk 发出。
            if not wait_until(events, lambda _e: state.started.is_set(), 60):
                print("[probe] 服务端未收到请求（60s）", file=sys.stderr)
                proc.kill()
                return events, -1
            time.sleep(0.5)
            interrupted_at = write_line(
                {"type": "control_request", "request_id": "i-1", "request": {"subtype": "interrupt"}}
            )

    got_result = wait_until(events, lambda e: has_type(e, "result"), 90)
    if not got_result:
        print("[probe] 等待 result 超时（90s）", file=sys.stderr)

    try:
        proc.stdin.close()
    except OSError:
        pass

    try:
        exit_code = proc.wait(timeout=30)
    except subprocess.TimeoutExpired:
        proc.kill()
        exit_code = -1

    reader.join(timeout=5)
    err_file.seek(0)
    stderr_text = err_file.read().decode("utf-8", errors="replace")
    err_file.close()
    if stderr_text:
        events.append({"t": time.monotonic(), "type": "stderr", "raw": stderr_text})
    events.append({"t": interrupted_at, "type": "interrupt_sent"})
    return events, exit_code


def summarize(events: list[dict]) -> None:
    base = next((e["t"] for e in events if e["type"] == "interrupt_sent"), 0.0)
    for event in events:
        offset = "" if not base else f"+{(event['t'] - base):6.2f}s "
        if event["type"] == "stderr":
            for line in event["raw"].splitlines():
                print(f"  [stderr] {line}")
        elif event["type"] == "non-json":
            print(f"  {offset}[non-json] {event['raw'][:120]}")
        elif event["type"] == "interrupt_sent":
            print(f"  {offset}[sent] control_request interrupt i-1")
        else:
            message = event["message"]
            extra = message.get("subtype") or ""
            if message.get("type") == "control_response":
                body = message.get("response", {})
                extra = f"{body.get('subtype')} {body.get('request_id')} {body.get('response', body.get('error', ''))}"
            elif message.get("type") == "result":
                extra = (
                    f"is_error={message.get('is_error')} subtype={message.get('subtype')} "
                    f"errors={message.get('errors')} result={message.get('result')}"
                )
            print(f"  {offset}[{message.get('type')}] {extra}")


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--scenario", choices=["interrupt", "single", "model-switch"], default="interrupt")
    parser.add_argument("--chunks", type=int, default=DEFAULT_CHUNKS)
    parser.add_argument("--delay-ms", type=float, default=DEFAULT_DELAY_MS)
    parser.add_argument("--server-only", action="store_true")
    parser.add_argument("--port", type=int, default=0, help="0 = 随机空闲端口")
    args = parser.parse_args()

    if not JCC.exists():
        print(f"找不到 jcc：{JCC}（先编译 CLI）", file=sys.stderr)
        return 2

    port = args.port or pick_free_port()
    server, state, _ = start_server(port, args.chunks, args.delay_ms)
    print(f"[probe] 慢速 SSE 服务端 127.0.0.1:{port}，{args.chunks} chunk × {args.delay_ms}ms")
    if args.server_only:
        try:
            while True:
                time.sleep(1)
        except KeyboardInterrupt:
            return 0

    try:
        events, exit_code = run_jcc(port, args.scenario, state)
    finally:
        server.shutdown()

    print(f"[probe] jcc exit={exit_code}")
    summarize(events)

    responses = [
        e["message"] for e in events if e["type"] == "control_response"
    ]
    results = [e["message"] for e in events if e["type"] == "result"]
    interrupt_responses = [
        m for m in responses if m.get("response", {}).get("request_id") == "i-1"
    ]
    print(f"[probe] control_response={len(responses)}（i-1={len(interrupt_responses)}） result={len(results)}")
    print(f"[probe] 服务端：{state.requests}")

    if args.scenario == "single":
        ok = exit_code == 0 and bool(results) and not results[0].get("is_error")
        print(f"[probe] 连通性：{'OK' if ok else 'FAIL'}")
        return 0 if ok else 1

    if args.scenario == "model-switch":
        models = [r.get("model") for r in state.requests]
        print(f"[probe] 请求 model 序列 = {models}")
        ok = len(models) >= 2 and models[0] != models[-1]
        print(
            f"[probe] 运行时切模型{'生效' if ok else '未生效'}"
            f"（期望：首轮 gpt-4o-mini → /model gpt-4o → 末轮 gpt-4o）"
        )
        return 0 if ok else 1

    interrupt_event = next((e for e in events if e["type"] == "interrupt_sent"), None)
    result_event = next((e for e in events if e["type"] == "result"), None)
    checks: list[tuple[str, bool, str]] = []
    checks.append(
        (
            "interrupt 有且只有一条 success 应答",
            len(interrupt_responses) == 1 and interrupt_responses[0]["response"]["subtype"] == "success",
            str(interrupt_responses),
        )
    )
    checks.append(("回合以 error_during_execution 结束", bool(results) and results[0].get("is_error") is True, str(results)))
    if interrupt_event and result_event:
        latency = result_event["t"] - interrupt_event["t"]
        checks.append((f"interrupt→result {latency:.2f}s < 3s", latency < 3.0, ""))
    else:
        checks.append(("interrupt 与 result 都在时间线里", False, ""))
    aborted = bool(state.requests) and state.requests[0]["aborted"]
    checks.append(("服务端在流结束前观察到断开", aborted, str(state.requests)))
    if state.requests:
        checks.append(("未发完全部 chunk", state.requests[0]["chunks_sent"] < state.requests[0]["chunks_total"], str(state.requests[0])))
    checks.append(("进程正常退出（非超时）", exit_code != -1, str(exit_code)))

    failed = 0
    for name, ok, detail in checks:
        print(f"[{'PASS' if ok else 'FAIL'}] {name}" + (f" — {detail}" if not ok and detail else ""))
        failed += 0 if ok else 1
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
