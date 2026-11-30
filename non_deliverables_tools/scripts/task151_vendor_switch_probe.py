#!/usr/bin/env python3
"""TASK151 真机探针：`/vendor` 切换在运行期真正生效的证据收集器。

为什么需要它：单元测试只能证明「切换服务把 Protocol/Endpoint/Definition 写进了共享 ProviderConfig」
与「路由层按指纹重建内层」两半各自成立，拼不出「进程里切供应商后下一轮请求真的换了协议路径」。
本脚本起一个同时说两种协议的服务端，记录每个 POST 的路径、关键请求头与请求体里与「模型/推理力度」
相关的字段，再驱动 jcc 跑回合，中间插斜杠命令，最后比对服务端看到的事实。

五个场景（--scenario）：

  switch      openai → anthropic：路径由 chat/completions 变 /messages 且带 x-api-key（TASK151 判据 1）
  roundtrip   openai → anthropic → openai：第三条请求回到 chat/completions（判据 2，回切）
  effort      settings 里 effortLevel=max，切到 anthropic：请求体 thinking.budget_tokens 由 64000 降到 32000
              （max 与 high 的差别只在这里可观测 —— OpenAI 侧 EffortToReasoningEffort(Max) 也映射成 "high"）
  protocol    /vendor jev（协议 jev 未在 profile 声明）：切换被拒，后续请求仍是 openai 的模型
  endpoint    两个服务端，openai 与 anthropic 在 settings.json 里各配一个端点，且不设 JCC_ENDPOINT：
              切换后请求必须落到**新供应商配置的那个**端点（TASK157 判据；修复前会被定义默认值 null 覆盖，
              请求退回协议内置的官方地址）

修复前的事实正好相反：`/vendor` 只改 Vendor + ModelId，协议实现不变，第二个回合仍然是
chat/completions —— 于是新供应商的模型名被按旧协议发出去。

用法：
  python task151_vendor_switch_probe.py                     # switch 场景
  python task151_vendor_switch_probe.py --scenario roundtrip
  python task151_vendor_switch_probe.py --keep-log           # 保留 jcc stderr（排查用）

退出码：0 = 断言全过；1 = 断言失败；2 = 环境/启动错误。
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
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
BACK_VENDOR = "openai"
UNDECLARED_VENDOR = "jev"
# effort 场景要两轮同协议才可比：起点 anthropic，切到「同为 anthropic 协议」的 deepseek。
# 切回 openai 不行 —— OpenAI 侧 EffortToReasoningEffort(Max) 本身就是 "high"，降级看不出来。
EFFORT_START_VENDOR = "anthropic"
EFFORT_TARGET_VENDOR = "deepseek"
START_MODEL = "gpt-4o-mini"
BUDGET_MAX = 64000
BUDGET_HIGH = 32000

# 裁掉 jev 声明 — 现实里 base.yaml 把 jev 也声明了，
# 「供应商注册了、协议却没声明」只能靠 profile 的 excludes 复现。
# 用 excludes 而不是改文本：这是 profile 的正式能力，也顺带锁住「根 profile 的 excludes 生效」
# 这条修复（此前 ResolveSelf 会静默丢掉它，见 TASK151 §8.5）。
PROBE_PROFILE_SUFFIX = """

# 探针追加：把 jev 从 llm-providers 声明里摘掉，制造「切到未声明协议」的场景。
excludes:
  - "llm-providers:jev"
"""


class RequestLog:
    """服务端观测到的请求事实 —— 路径、认证头、以及请求体里与模型/推理力度相关的字段。"""

    def __init__(self) -> None:
        self.lock = threading.Lock()
        self.requests: list[dict] = []

    def record(self, path: str, headers, body: dict) -> None:
        thinking = body.get("thinking") if isinstance(body.get("thinking"), dict) else {}
        with self.lock:
            self.requests.append(
                {
                    "path": path,
                    "api_key_header": headers.get("x-api-key") is not None,
                    "anthropic_version": headers.get("anthropic-version"),
                    "model": body.get("model"),
                    "reasoning_effort": body.get("reasoning_effort"),
                    "budget_tokens": thinking.get("budget_tokens"),
                }
            )

    def snapshot(self) -> list[dict]:
        with self.lock:
            return list(self.requests)


def openai_chunk(content: str, finish: str | None = None, usage: dict | None = None) -> bytes:
    payload = {
        "id": "chatcmpl-task151",
        "object": "chat.completion.chunk",
        "created": int(time.time()),
        "model": "probe-model",
        "choices": [{"index": 0, "delta": ({"content": content} if content else {}), "finish_reason": finish}],
    }
    if usage is not None:
        payload["usage"] = usage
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
            raw = self.rfile.read(length) if length else b"{}"
            try:
                body = json.loads(raw)
            except (json.JSONDecodeError, UnicodeDecodeError):
                body = {}
            log.record(self.path, self.headers, body if isinstance(body, dict) else {})

            path = self.path.split("?")[0].rstrip("/")
            if path.endswith("/messages"):
                payload = anthropic_sse()
            elif path.endswith("/chat/completions"):
                usage = {
                    "prompt_tokens": 10,
                    "completion_tokens": 1,
                    "total_tokens": 11,
                    "prompt_cache_hit_tokens": 0,
                    "prompt_cache_miss_tokens": 0,
                }
                payload = openai_chunk("ok") + openai_chunk("", finish="stop", usage=usage) + b"data: [DONE]\n\n"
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


def block_hub_port() -> ThreadingHTTPServer | None:
    """占住 3457 并让 /health 回 404 —— 把 jcc 逼进直接连接模式。

    为什么 endpoint 场景必须这样：要验的是「切换跟随 settings.json 里配置的端点」，
    而 `JCC_ENDPOINT` 是最高优先级（一设就永远赢，切换逻辑根本不被走到）；
    Hub 模式下又没有供应商切换（注册表是空的，`/vendor anthropic` 直接回「未知供应商」）。
    两条路都堵死，只剩「Hub 不可用 + JCC_ALLOW_DIRECT_FALLBACK=1」这一条真实存在的部署形态
    （精简部署 / 没装 jcchub 的环境），用它跑直接连接模式。
    """
    class UnavailableHandler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, fmt, *args):
            pass

        def do_GET(self):  # noqa: N802 - BaseHTTPRequestHandler 约定
            # /health 不是 2xx 就够了：jcc 的 Hub 探测和「是否已在运行」都只认 IsSuccessStatusCode。
            self.send_response(404)
            self.send_header("Content-Length", "0")
            self.end_headers()

        do_POST = do_GET

    try:
        server = ThreadingHTTPServer(("127.0.0.1", 3457), UnavailableHandler)
    except OSError as ex:
        print(f"[probe] 端口 3457 被占用（{ex}）—— 先结束 jcchub.exe 再跑 endpoint 场景", file=sys.stderr)
        return None

    threading.Thread(target=server.serve_forever, daemon=True).start()
    print("[probe] 3457 已故意占住并回 404 — jcc 会判定 Hub 不可用，走直接连接模式")
    return server


def write_isolated_settings(config_dir: Path, endpoints: dict[str, int], effort_level: str | None, start_vendor: str) -> None:
    """隔离配置目录 — 不碰用户真实的 ~/.jcc。

    两件事必须做到：
    1. vendor 节点写全（注册表从 settings.json 的 vendor 段构建，缺了会变成「未知供应商」）；
    2. 需要停在 max 的场景直接写 effortLevel —— `/effort max` 会先校验模型能力、
       而本仓没有任何模型声明 maxEffort，命令路径必然降级，写不出「起点是 max」的前置条件。

    endpoints 是「供应商 → 端口」：单服务端场景全部指向同一个端口；endpoint 场景下
    openai 与 anthropic 各指一个独立服务端 —— 只有两个端点不同，才能证明切换后请求去了**新配置的**端点。
    """
    def endpoint_of(vendor: str) -> str:
        return f"http://127.0.0.1:{endpoints[vendor]}"

    settings: dict = {
        "vendor": {
            "openai": {
                "provider": "openai",
                "protocol": "openai-compatible",
                "model": START_MODEL,
                "endpoint": endpoint_of("openai"),
                "apiKeyEnvVar": "OPENAI_API_KEY",
                "models": [],
                "modelsEndpoint": "models",
            },
            "anthropic": {
                "provider": "anthropic",
                "protocol": "anthropic",
                "model": "claude-sonnet-probe",
                "endpoint": endpoint_of("anthropic"),
                "apiKeyEnvVar": "ANTHROPIC_API_KEY",
                "models": [],
                "modelsEndpoint": "models",
            },
            "deepseek": {
                "provider": "deepseek",
                "protocol": "anthropic",
                "model": "deepseek-probe-model",
                "endpoint": endpoint_of("deepseek"),
                "apiKeyEnvVar": "DEEPSEEK_API_KEY",
                "models": [],
                "modelsEndpoint": "models",
            },
            "jev": {
                "provider": "jev",
                "protocol": "jev",
                "model": "jev-probe-model",
                "endpoint": endpoint_of("jev"),
                "apiKeyEnvVar": "JEV_API_KEY",
                "models": [],
                "modelsEndpoint": "models",
            },
        },
        # effortLevel 与 profile 都在 current 段（CurrentSettings），写顶层读不到 ——
        # 这正是本探针第一版「起点 max」抓不到的原因。
        "current": {"profile": start_vendor, **({"effortLevel": effort_level} if effort_level else {})},
        "autoFetchModels": False,
    }
    config_dir.mkdir(parents=True, exist_ok=True)
    (config_dir / "settings.json").write_text(json.dumps(settings, ensure_ascii=False, indent=2), encoding="utf-8")


def write_protocol_profile(config_dir: Path) -> None:
    """裁掉 jev 声明的 profile overlay（TASK151 §8.2 的进程级前置条件）。

    为什么要自己造一个 profile：base.yaml 把 jev 也声明了，现实里不会出现「供应商注册了、
    协议却没声明」的默认组合。`excludes` 是 profile 的正式能力，用它把 jev 摘掉，
    就能在没有源码改动的前提下复现「切到未声明协议」这条路。
    """
    # 覆盖内嵌 base（默认装配用的就是它）：外部同名文件整体替换内嵌版本，
    # 所以要把原文件读出来再补一条 excludes，不能只写增量。
    profile_dir = config_dir / "profiles"
    profile_dir.mkdir(parents=True, exist_ok=True)
    source = REPO_ROOT / "resources" / "profiles" / "base.yaml"
    text = source.read_text(encoding="utf-8").rstrip()
    (profile_dir / "base.yaml").write_text(text + PROBE_PROFILE_SUFFIX, encoding="utf-8")


def jcc_env(endpoints: dict[str, int], config_dir: Path, scenario: str) -> dict[str, str]:
    env = os.environ.copy()
    env.update(
        {
            "JCC_ALLOW_DIRECT_FALLBACK": "1",
            "JCC_VENDOR": EFFORT_START_VENDOR if scenario == "effort" else "openai",
            "JCC_APP_DATA_FOLDER": str(config_dir),
            "JCC_SKIP_MODEL_FETCH": "1",
            # protocol 场景用裁剪后的 profile 目录（去掉 jev 声明），其余场景用默认。
            **({"JCC_PROFILE_DIR": str(config_dir / "profiles")} if scenario == "protocol" else {}),
            "OPENAI_API_KEY": "sk-task151-probe",
            "ANTHROPIC_API_KEY": "sk-ant-task151-probe",
            "JEV_API_KEY": "sk-jev-task151-probe",
            "DEEPSEEK_API_KEY": "sk-deepseek-task151-probe",
        }
    )
    if scenario != "endpoint":
        # 端点钉在本地服务端：切换不该把它改回官方地址（这正是 ApplyEndpoint 的保留分支）。
        # 协议仍会跟着供应商换，因此两条路径的形状差异就是本探针的判据。
        # endpoint 场景故意不设 —— 那里要验的正是「配置里的端点」本身（TASK157），
        # 环境变量一设就永远赢，切换逻辑不再被走到。
        env["JCC_ENDPOINT"] = f"http://127.0.0.1:{endpoints['openai']}"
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


def run_probe(endpoints: dict[str, int], scenario: str, config_dir: Path) -> tuple[list[dict], int]:
    cmd = [
        str(JCC),
        "--input-format",
        "stream-json",
        "--output-format",
        "stream-json",
        "--model",
        START_MODEL,
    ]

    # stderr 必须落文件：jcc 的日志足以写满管道缓冲，把进程卡死在写 stderr 上。
    err_file = tempfile.TemporaryFile(mode="w+b")
    proc = subprocess.Popen(
        cmd,
        cwd=str(REPO_ROOT),
        env=jcc_env(endpoints, config_dir, scenario),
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

    def send_command(text: str, settle: float = 5.0) -> None:
        """斜杠命令不一定产生 result 消息，只等一小段时间让它落地。"""
        before = turn_count(events)
        write_line({"type": "user", "message": {"role": "user", "content": text}})
        wait_until(events, lambda e: turn_count(e) > before, settle)

    if scenario == "protocol":
        # 只有这一条不切到 anthropic：要验的是「未声明协议被拒」，切成功了反而验不到。
        if not send_turn("第一轮：切换前回答一行"):
            print("[probe] 第一轮超时", file=sys.stderr)
        send_command(f"/vendor {UNDECLARED_VENDOR}")
        if not send_turn("第二轮：被拒之后回答一行"):
            print("[probe] 第二轮超时", file=sys.stderr)
    else:
        if not send_turn("第一轮：切换前回答一行"):
            print("[probe] 第一轮超时", file=sys.stderr)
        target = EFFORT_TARGET_VENDOR if scenario == "effort" else TARGET_VENDOR
        send_command(f"/vendor {target}")
        if not send_turn("第二轮：切换供应商后回答一行"):
            print("[probe] 第二轮超时", file=sys.stderr)
        if scenario == "roundtrip":
            send_command(f"/vendor {BACK_VENDOR}")
            if not send_turn("第三轮：切回原供应商后回答一行"):
                print("[probe] 第三轮超时", file=sys.stderr)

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


def head_request(requests: list[dict], index: int) -> dict | None:
    return requests[index] if len(requests) > index else None


def describe(requests: list[dict]) -> None:
    for i, request in enumerate(requests, start=1):
        print(
            f"  [probe] #{i} path={request['path']} model={request['model']} "
            f"reasoning_effort={request['reasoning_effort']} budget_tokens={request['budget_tokens']} "
            f"x-api-key={request['api_key_header']}"
        )


def check_switch(requests: list[dict]) -> list[tuple[str, bool, str]]:
    first, second = head_request(requests, 0), head_request(requests, 1)
    return [
        ("第一轮走 OpenAI 协议路径", bool(first) and "chat/completions" in first["path"], f"#1={first and first['path']}"),
        (
            "切换后协议实现换成 Anthropic（判决性）",
            bool(second) and second["path"].split("?")[0].rstrip("/").endswith("/messages"),
            f"#2={second and second['path']}",
        ),
        ("Anthropic 请求带 x-api-key", bool(second) and second["api_key_header"], f"#2 x-api-key={second and second['api_key_header']}"),
    ]


def check_roundtrip(requests: list[dict]) -> list[tuple[str, bool, str]]:
    def shape(request: dict | None) -> str:
        if not request:
            return "(缺失)"
        return "anthropic" if request["path"].split("?")[0].rstrip("/").endswith("/messages") else "openai"

    first, second, third = head_request(requests, 0), head_request(requests, 1), head_request(requests, 2)
    return [
        ("第一轮 openai", shape(first) == "openai", shape(first)),
        ("切到 anthropic 后协议变了", shape(second) == "anthropic", shape(second)),
        ("切回 openai 后协议回到原样（判决性：回切不是单向）", shape(third) == "openai", shape(third)),
        ("取到三条协议各异的请求", len(requests) >= 3, f"请求数={len(requests)}"),
    ]


def check_effort(requests: list[dict]) -> list[tuple[str, bool, str]]:
    first, second = head_request(requests, 0), head_request(requests, 1)
    return [
        ("起点 effort=max（Anthropic 侧预算 64000 是 max 的展开值）", bool(first) and first["budget_tokens"] == BUDGET_MAX,
         f"#1 budget_tokens={first and first['budget_tokens']}"),
        (
            "切到不支持 max 的供应商后降为 high（判决性：64000 → 32000）",
            bool(second) and second["budget_tokens"] == BUDGET_HIGH,
            f"#2 budget_tokens={second and second['budget_tokens']}",
        ),
        ("降级没把模型换掉", bool(second) and second["model"] is not None, f"#2 model={second and second['model']}"),
    ]


def check_protocol(requests: list[dict], events: list[dict], start_model: str) -> list[tuple[str, bool, str]]:
    first, second = head_request(requests, 0), head_request(requests, 1)
    rejected = any(
        "LLM-PROVIDER-DISABLED" in (event.get("raw") or "") or "未在 profile" in (event.get("raw") or "")
        for event in events
    )
    return [
        ("第一轮 openai 正常", bool(first) and "chat/completions" in first["path"], f"#1={first and first['path']}"),
        (
            "未声明协议被切换期拒绝（判决性：模型没变）",
            bool(second) and second["model"] == start_model,
            f"#2 model={second and second['model']} 期望 {start_model}",
        ),
        ("拒绝原因出现在进程输出里", rejected, f"命中={rejected}"),
    ]


def check_endpoint(
    openai_log: RequestLog, anthropic_log: RequestLog, events: list[dict], target_endpoint: str
) -> list[tuple[str, bool, str]]:
    """TASK157 判据：切换后请求打到**新供应商在配置里配的**端点。

    修复前的事实相反：`ApplyEndpoint` 只写 `definition.DefaultEndpoint`（Anthropic/OpenAI 都是 null），
    于是配置端点被清空，请求退回协议内置的官方地址 —— 第二个服务端一个请求都收不到。
    """
    start, after = openai_log.snapshot(), anthropic_log.snapshot()
    first, second = head_request(start, 0), head_request(after, 0)
    announced = any(target_endpoint in (event.get("raw") or "") for event in events)
    return [
        ("切换前请求打到 openai 配置的端点（A）", bool(first) and "chat/completions" in first["path"], f"A#1={first and first['path']}"),
        (
            "切换后请求打到 anthropic 配置的端点（B，判决性）",
            bool(second) and second["path"].split("?")[0].rstrip("/").endswith("/messages"),
            f"B#1={second and second['path']}",
        ),
        ("原端点切换后没再收到请求", len(start) == 1, f"A 请求数={len(start)}"),
        ("/vendor 输出里写了实际生效端点", announced, f"输出含 {target_endpoint}={announced}"),
    ]


def summarize(events: list[dict]) -> None:
    for event in events:
        if event["type"] == "stderr":
            for line in event["raw"].splitlines():
                if "供应商" in line or "PROVIDER-ROUTE" in line or "LLM-PROVIDER" in line:
                    print(f"  [stderr] {line}")
        elif event["type"] == "non-json":
            print(f"  [non-json] {event['raw'][:160]}")
        elif event["type"] == "result":
            payload = event["message"]
            print(f"  [result] subtype={payload.get('subtype')} is_error={payload.get('is_error')}")


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument(
        "--scenario",
        choices=["switch", "roundtrip", "effort", "protocol", "endpoint"],
        default="switch",
        help="switch=协议跟随；roundtrip=回切；effort=max 降级；protocol=未声明协议拒绝；endpoint=端点按配置跟随",
    )
    parser.add_argument("--server-only", action="store_true", help="只起服务端（手工调试）")
    parser.add_argument("--keep-log", action="store_true", help="保留 jcc stderr")
    parser.add_argument("--keep-config", action="store_true", help="保留临时配置目录（排查用）")
    args = parser.parse_args()

    if not JCC.exists():
        print(f"[probe] 找不到 {JCC}，先编译 CLI", file=sys.stderr)
        return 2

    logs: dict[str, RequestLog] = {}
    servers: list[ThreadingHTTPServer] = []
    hub_blocker: ThreadingHTTPServer | None = None
    if args.scenario == "endpoint":
        hub_blocker = block_hub_port()
        if hub_blocker is None:
            return 2
        # 两个独立服务端：配置里 openai / anthropic 各指一个，切换前后必须换边。
        # 同端口下「请求打到哪」看不出来，只能靠协议形状间接推断 —— 那是 weak evidence。
        endpoints = {"openai": pick_free_port(), "anthropic": pick_free_port()}
        for vendor in ("openai", "anthropic"):
            port = endpoints[vendor]
            logs[vendor] = RequestLog()
            server = ThreadingHTTPServer(("127.0.0.1", port), make_handler(logs[vendor]))
            threading.Thread(target=server.serve_forever, daemon=True).start()
            servers.append(server)
            print(f"[probe] 服务端({vendor})就绪 http://127.0.0.1:{port}")
        # deepseek / jev 复用 anthropic 那台，免得多开端口。
        endpoints["deepseek"] = endpoints["anthropic"]
        endpoints["jev"] = endpoints["anthropic"]
    else:
        port = pick_free_port()
        logs["single"] = RequestLog()
        server = ThreadingHTTPServer(("127.0.0.1", port), make_handler(logs["single"]))
        threading.Thread(target=server.serve_forever, daemon=True).start()
        servers.append(server)
        print(f"[probe] 服务端就绪 http://127.0.0.1:{port}")
        endpoints = {vendor: port for vendor in ("openai", "anthropic", "deepseek", "jev")}

    config_dir = Path(tempfile.mkdtemp(prefix=f"task151-{args.scenario}-"))
    write_isolated_settings(
        config_dir,
        endpoints,
        "max" if args.scenario == "effort" else None,
        EFFORT_START_VENDOR if args.scenario == "effort" else "openai",
    )
    print(f"[probe] 隔离配置目录 {config_dir}")

    if args.scenario == "protocol":
        write_protocol_profile(config_dir)

    if args.server_only:
        try:
            while True:
                time.sleep(1)
        except KeyboardInterrupt:
            return 0

    try:
        events, exit_code = run_probe(endpoints, args.scenario, config_dir)
    finally:
        time.sleep(0.3)
        for server in servers:
            server.shutdown()
        if hub_blocker is not None:
            hub_blocker.shutdown()

    if args.scenario == "endpoint":
        requests = logs["openai"].snapshot() + logs["anthropic"].snapshot()
        print(f"[probe] A(openai) 收到 {len(logs['openai'].snapshot())} 个请求，B(anthropic) 收到 {len(logs['anthropic'].snapshot())} 个请求")
    else:
        requests = logs["single"].snapshot()
    print(f"[probe] 进程退出码={exit_code} 服务端共收到 {len(requests)} 个请求")
    describe(requests)
    summarize(events)

    if args.scenario == "roundtrip":
        checks = check_roundtrip(requests)
    elif args.scenario == "effort":
        checks = check_effort(requests)
    elif args.scenario == "protocol":
        checks = check_protocol(requests, events, START_MODEL)
    elif args.scenario == "endpoint":
        checks = check_endpoint(logs["openai"], logs["anthropic"], events, f"127.0.0.1:{endpoints['anthropic']}")
    else:
        checks = check_switch(requests)
    checks.append(("进程正常退出", exit_code == 0, f"exit={exit_code}"))

    passed = True
    for name, ok, detail in checks:
        print(f"[probe] {'PASS' if ok else 'FAIL'} {name} — {detail}")
        passed = passed and ok

    if args.keep_log:
        for event in events:
            if event["type"] == "stderr":
                Path(tempfile.gettempdir(), "task151_jcc_stderr.log").write_text(event["raw"], encoding="utf-8")
                print(f"[probe] stderr 已写入 {tempfile.gettempdir()}/task151_jcc_stderr.log")

    if not args.keep_config:
        shutil.rmtree(config_dir, ignore_errors=True)

    print("[probe] PASS" if passed else "[probe] FAIL")
    return 0 if passed else 1


if __name__ == "__main__":
    sys.exit(main())
