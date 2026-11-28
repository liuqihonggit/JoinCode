#!/usr/bin/env python3
"""TASK150 真机探针：验证 SDK control_request/set_model 能否让**后续回合真的换模型**。

为什么需要它：单元测试只能证明「SetPrimaryModel 写回了 WorkflowConfig.Provider.ModelId」
与「CreateRequest 每轮读它」两半各自成立，拼不出「进程里换模型后下一轮请求体真的变了」。
本脚本起一个 OpenAI 兼容 SSE 服务端，把**每个请求体的 model 字段**记下来，
再驱动 jcc 跑两个回合，中间插一条 set_model，最后比对服务端观测到的模型序列。

用法：
  python task150_set_model_probe.py                # 跑 set_model 场景并断言
  python task150_set_model_probe.py --server-only  # 只起服务端（手工调试）
  python task150_set_model_probe.py --keep-log     # 保留 jcc stderr（排查用）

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

# 两个 id 都必须在 ~/.jcc/providers_llm/openai/models.json 里注册（否则请求期 GRD016）
START_MODEL = "gpt-4o-mini"
SWITCH_MODEL = "gpt-4o"
# 快速模式场景：主模型必须与快速模型不同，否则「换没换」看不出来
FAST_PRIMARY_MODEL = "gpt-4o"
FAST_MODEL = "gpt-4o-mini"
UNREGISTERED_MODEL = "gpt-9-typo"


class RequestLog:
    """服务端观测到的请求事实 —— 每次 chat/completions 记一条 model。"""

    def __init__(self) -> None:
        self.lock = threading.Lock()
        self.models: list[str | None] = []
        self.started = threading.Event()

    def mark_started(self) -> None:
        self.started.set()

    def record(self, model: str | None) -> None:
        with self.lock:
            self.models.append(model)

    def snapshot(self) -> list[str | None]:
        with self.lock:
            return list(self.models)


def build_chunk(content: str, finish: str | None = None, usage: dict | None = None) -> bytes:
    payload = {
        "id": "chatcmpl-task146",
        "object": "chat.completion.chunk",
        "created": int(time.time()),
        "model": START_MODEL,
        "choices": [{"index": 0, "delta": ({"content": content} if content else {}), "finish_reason": finish}],
    }
    if usage is not None:
        payload["usage"] = usage
    return f"data: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")


def make_handler(log: RequestLog):
    class Handler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, fmt, *args):
            pass

        def do_GET(self):  # noqa: N802 - BaseHTTPRequestHandler 约定
            if self.path.rstrip("/").endswith("/models"):
                body = json.dumps(
                    {"object": "list", "data": [{"id": START_MODEL, "object": "model", "created": 0, "owned_by": "probe"}]}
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
            log.mark_started()
            log.record(request_model)

            self.send_response(200)
            self.send_header("Content-Type", "text/event-stream")
            self.send_header("Cache-Control", "no-cache")
            self.send_header("Connection", "close")
            self.end_headers()
            usage = {
                "prompt_tokens": 10,
                "completion_tokens": 1,
                "total_tokens": 11,
                "prompt_cache_hit_tokens": 0,
                "prompt_cache_miss_tokens": 0,
            }
            try:
                self.wfile.write(build_chunk("ok"))
                self.wfile.flush()
                self.wfile.write(build_chunk("", finish="stop", usage=usage))
                self.wfile.write(b"data: [DONE]\n\n")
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
            "JCC_ENDPOINT": f"http://127.0.0.1:{port}",
            "JCC_SKIP_MODEL_FETCH": "1",
            "OPENAI_API_KEY": "sk-task146-probe",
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


def control_responses(events: list[dict]) -> list[dict]:
    return [
        e["message"]["response"]
        for e in events
        if e["type"] == "control_response" and isinstance(e["message"].get("response"), dict)
    ]


def run_probe(port: int) -> tuple[list[dict], list[str | None], int]:
    return _run(port, scenario="control")


def run_slash_probe(port: int) -> tuple[list[dict], list[str | None], int]:
    """slash 入口证据：`/model` 走的是命令链（不经 control_request）。"""
    return _run(port, scenario="slash")


def run_fast_probe(port: int) -> tuple[list[dict], list[str | None], int]:
    """快速模式证据（TASK152）：`/fast on` 之后请求模型必须真的换成快速模型。

    修复前的实测是「配置写了、请求没变」—— 非交互路径没有 ChatOptionsFactory，
    执行设置到不了请求层（TASK150 §6.2）。
    """
    return _run(port, scenario="fast")


def _run(port: int, scenario: str) -> tuple[list[dict], list[str | None], int]:
    primary_model = FAST_PRIMARY_MODEL if scenario == "fast" else START_MODEL
    cmd = [
        str(JCC),
        "--input-format",
        "stream-json",
        "--output-format",
        "stream-json",
        "--model",
        primary_model,
    ]
    # stderr 必须落文件：jcc 的日志足以写满管道缓冲，把进程卡死在写 stderr 上（TASK148 踩过）。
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

    def write_line(obj: dict) -> float:
        proc.stdin.write((json.dumps(obj, ensure_ascii=False) + "\n").encode("utf-8"))
        proc.stdin.flush()
        return time.monotonic()

    # 读循环要等初始化管道跑完才启动；早于它就绪写进 stdin 的行会被吞掉。
    # 用未实现 subtype 探测：收到 control_response 即代表控制面就绪（TASK148 的教训）。
    rounds = 0
    deadline = time.monotonic() + 150
    while time.monotonic() < deadline and not has_type(events, "control_response"):
        if proc.poll() is not None:
            break
        rounds += 1
        write_line(
            {"type": "control_request", "request_id": f"probe-{rounds}", "request": {"subtype": "__probe__"}}
        )
        wait_until(events, lambda e: has_type(e, "control_response"), 1.5)
    if not has_type(events, "control_response"):
        print(f"[probe] 控制面就绪探测超时（{rounds} 轮）", file=sys.stderr)
        proc.kill()
        err_file.close()
        return events, [], -1
    print(f"[probe] 控制面就绪（探测 {rounds} 轮）")

    def turn_count() -> int:
        return sum(1 for e in events if e["type"] == "result")

    def send_turn(text: str, timeout: float = 90) -> bool:
        before = turn_count()
        write_line({"type": "user", "message": {"role": "user", "content": text}})
        return wait_until(events, lambda e: sum(1 for x in e if x["type"] == "result") > before, timeout)

    def send_set_model(request_id: str, model: str | None) -> None:
        before = len(control_responses(events))
        request: dict = {"subtype": "set_model"}
        if model is not None:
            request["model"] = model
        write_line({"type": "control_request", "request_id": request_id, "request": request})
        wait_until(events, lambda e: len(control_responses(e)) > before, 20)

    def send_command(text: str, settle: float = 4.0) -> None:
        """发一条斜杠命令。命令不一定产生 result 消息，只能等一小段时间让它落地。"""
        before = turn_count()
        write_line({"type": "user", "message": {"role": "user", "content": text}})
        wait_until(events, lambda e: sum(1 for x in e if x["type"] == "result") > before, settle)

    if scenario == "fast":
        if not send_turn("第一轮：快速模式关闭时回答一行"):
            print("[probe] 第一轮超时", file=sys.stderr)
        send_command("/fast on")
        if not send_turn("第二轮：/fast on 之后回答一行"):
            print("[probe] 第二轮超时", file=sys.stderr)
        send_command("/fast off")
        if not send_turn("第三轮：/fast off 之后回答一行"):
            print("[probe] 第三轮超时", file=sys.stderr)
    elif scenario == "slash":
        # 只验 /model：它走 IFastModeService 写回，能被请求层看到。
        # /fast 不在此列 —— 真机打点显示这条路径的 ChatOptions 不是 ChatOptionsFactory 产出的，
        # 开关改了也到不了请求（台账 §6.2 记为独立缺口，不在这里假装验过）。
        if not send_turn("第一轮：用启动模型回答一行"):
            print("[probe] 第一轮超时", file=sys.stderr)
        send_command("/model " + SWITCH_MODEL)
        if not send_turn("第二轮：/model 之后回答一行"):
            print("[probe] 第二轮超时", file=sys.stderr)
        send_command("/fast off")
        if not send_turn("第三轮：/fast off 之后回答一行"):
            print("[probe] 第三轮超时", file=sys.stderr)
    else:
        if not send_turn("第一轮：用启动模型回答一行"):
            print("[probe] 第一轮超时", file=sys.stderr)
        send_set_model("m-1", SWITCH_MODEL)
        if not send_turn("第二轮：换模型后回答一行"):
            print("[probe] 第二轮超时", file=sys.stderr)
        send_set_model("m-2", UNREGISTERED_MODEL)
        if not send_turn("第三轮：拒绝未注册模型后回答一行"):
            print("[probe] 第三轮超时", file=sys.stderr)
        # 缺 model 等价于 default（基准 print.ts: request.model ?? 'default'）
        send_set_model("m-3", None)
        if not send_turn("第四轮：回默认模型后回答一行"):
            print("[probe] 第四轮超时", file=sys.stderr)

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
    return events, [], exit_code


def summarize(events: list[dict]) -> None:
    for event in events:
        if event["type"] == "stderr":
            for line in event["raw"].splitlines():
                if "[INPUT]" in line or "control" in line:
                    print(f"  [stderr] {line}")
        elif event["type"] == "non-json":
            print(f"  [non-json] {event['raw'][:120]}")
        else:
            message = event["message"]
            kind = message.get("type")
            if kind == "control_response":
                body = message.get("response", {})
                print(
                    f"  [control_response] {body.get('subtype')} id={body.get('request_id')} "
                    f"response={body.get('response')} error={body.get('error')}"
                )
            elif kind == "result":
                text = (message.get("result") or "").replace("\n", " ")[:80]
                print(f"  [result] is_error={message.get('is_error')} subtype={message.get('subtype')} text={text}")


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--scenario", choices=["control", "slash", "fast"], default="control",
                        help="control=SDK control_request/set_model；slash=/model 命令链；fast=快速模式到不到请求")
    parser.add_argument("--server-only", action="store_true", help="只起服务端")
    parser.add_argument("--port", type=int, default=0)
    parser.add_argument("--keep-log", action="store_true", help="打印完整 stderr")
    args = parser.parse_args()

    if not JCC.exists():
        print(f"[probe] 找不到 jcc：{JCC}", file=sys.stderr)
        return 2

    port = args.port or pick_free_port()
    log = RequestLog()
    server = ThreadingHTTPServer(("127.0.0.1", port), make_handler(log))
    server.daemon_threads = True
    threading.Thread(target=server.serve_forever, daemon=True).start()
    print(f"[probe] 服务端 http://127.0.0.1:{port}")

    if args.server_only:
        try:
            while True:
                time.sleep(1)
        except KeyboardInterrupt:
            return 0

    runners = {"slash": run_slash_probe, "fast": run_fast_probe}
    events, _, exit_code = runners.get(args.scenario, run_probe)(port)
    server.shutdown()
    models = log.snapshot()

    print("\n[probe] 时间线")
    summarize(events)
    print(f"\n[probe] 服务端观测到的请求模型序列：{models}")
    if args.keep_log:
        for event in events:
            if event["type"] == "stderr":
                print(event["raw"])

    check_builders = {"slash": slash_checks, "fast": fast_checks}
    checks = check_builders.get(args.scenario, control_checks)(models, events, exit_code)

    print("\n[probe] 断言")
    failed = 0
    for name, ok, detail in checks:
        print(f"  {'PASS' if ok else 'FAIL'}  {name}  ({detail})")
        if not ok:
            failed += 1

    print(f"\n[probe] {'全部通过' if failed == 0 else f'{failed} 条失败'}")
    return 0 if failed == 0 else 1


def fast_checks(models, events, exit_code) -> list[tuple[str, bool, str]]:
    def at(index: int) -> str | None:
        return models[index] if len(models) > index else None

    first, fast, back = at(0), at(1), at(2)
    return [
        ("第一轮用启动模型", first == FAST_PRIMARY_MODEL, f"models[0]={first}"),
        (
            "/fast on 之后请求模型换成快速模型（判决性：开关到得了请求）",
            fast == FAST_MODEL,
            f"models[1]={fast} 期望 {FAST_MODEL}",
        ),
        ("/fast off 之后回到主模型", back == FAST_PRIMARY_MODEL, f"models[2]={back}"),
        ("进程正常退出", exit_code == 0, f"exit={exit_code}"),
    ]


def control_checks(models, events, exit_code) -> list[tuple[str, bool, str]]:
    responses = control_responses(events)
    switch_ack = next((r for r in responses if r.get("request_id") == "m-1"), {})
    reject_ack = next((r for r in responses if r.get("request_id") == "m-2"), {})
    default_ack = next((r for r in responses if r.get("request_id") == "m-3"), {})
    default_model = (default_ack.get("response") or {}).get("model")

    return [
        (
            "第一轮请求用启动模型",
            len(models) >= 1 and models[0] == START_MODEL,
            f"models[0]={models[0] if models else None}",
        ),
        (
            "set_model 回 success 且带实际生效模型",
            switch_ack.get("subtype") == "success" and (switch_ack.get("response") or {}).get("model") == SWITCH_MODEL,
            f"response={switch_ack.get('response')}",
        ),
        (
            "第二轮请求用新模型（判决性：运行时切换对后续回合生效）",
            len(models) >= 2 and models[1] == SWITCH_MODEL,
            f"models[1]={models[1] if len(models) > 1 else None}",
        ),
        (
            "未注册模型回 error 且提示注册方法",
            reject_ack.get("subtype") == "error" and "models.json" in (reject_ack.get("error") or ""),
            f"error={(reject_ack.get('error') or '')[:80]}",
        ),
        (
            "拒绝不半生效：第三轮仍是上一轮的模型",
            len(models) >= 3 and models[2] == SWITCH_MODEL,
            f"models[2]={models[2] if len(models) > 2 else None}",
        ),
        (
            "缺 model 等价 default：回 success 且第四轮用的就是它",
            default_ack.get("subtype") == "success"
            and bool(default_model)
            and len(models) >= 4
            and models[3] == default_model,
            f"response={default_ack.get('response')} models[3]={models[3] if len(models) > 3 else None}",
        ),
        ("进程正常退出", exit_code == 0, f"exit={exit_code}"),
    ]


def slash_checks(models, events, exit_code) -> list[tuple[str, bool, str]]:
    return [
        (
            "第一轮请求用启动模型",
            len(models) >= 1 and models[0] == START_MODEL,
            f"models[0]={models[0] if models else None}",
        ),
        (
            "/model 命令影响后续回合（slash 链路，不经 control_request）",
            len(models) >= 2 and models[1] == SWITCH_MODEL,
            f"models[1]={models[1] if len(models) > 1 else None}",
        ),
        (
            "证据不越界：/fast 由 --scenario fast 单独验证",
            True,
            "快速模式判据在 fast 场景（TASK152），本场景只证 /model 链路",
        ),
        ("进程正常退出", exit_code == 0, f"exit={exit_code}"),
    ]


if __name__ == "__main__":
    sys.exit(main())
