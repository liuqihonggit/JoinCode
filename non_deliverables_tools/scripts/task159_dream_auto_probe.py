#!/usr/bin/env python3
"""TASK159 真机探针：回合结束自动触发 dream 的**进程级**证据（TASK126 §5.3 未做项）。

为什么需要它：TASK126 把「回合结束 → 自动整合」接上了，但当时本机没有任何供应商 key，
真实回合拿不到 LLM 响应就到不了 `OnCompleteHooks`，所以只留下了装配级证据（真实 DI 容器 +
真实钩子管理器，LLM 与 sessionScanner 换假体）。这条探针用假服务端补上那一段：
**真进程、真回合、真 stop hook、真触发器**，只把最外层 LLM 与磁盘上的会话换成可控数据。

四个阶段（一次跑完，A → D 是有向的，后一阶段的判据依赖前一阶段留下的事实）：

  A  0 个历史会话      → `skip: session-gate 0 < 2`（不烧钱的门确实在前面）
  B  造 3 个会话        → `fire sessions=… prior=0` 然后 `done task=…`，且服务端收到整合请求
  C  紧接着再跑一次     → `skip: time-gate 0.0h < 24h`
                        ← **判决性**：B 真的落了锁，否则这里会再 fire（= 每回合一次 LLM 调用）
  D  把锁改成 25 小时前 → 再次 `fire`（证明时间门是会重新打开的，不是永久关闭）

顺带验 TASK126 §5.6 的构造期竞态修复：全程不允许出现 `[DREAM-AUTO] hook disabled`
（那是「插件后台加载 vs 钩子构造期抓依赖」的旧症状）。

用法：
  python task159_dream_auto_probe.py                      # 四阶段全跑（推荐）
  python task159_dream_auto_probe.py --keep-config        # 保留隔离目录（排查用）
  python task159_dream_auto_probe.py --keep-log           # 打印每次回合的 [DREAM-AUTO] 行

前置：先结束 jcchub.exe（探针要占住 3457 把 jcc 逼进直接连接模式）。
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

START_MODEL = "gpt-4o-mini"
# 生产装配里 `AddDreamPluginServices` 写死 `WithMinSessions(2)`，MinHours 走默认 24。
MIN_SESSIONS = 2
MIN_HOURS = 24
# dream 整合请求的 system prompt 首行（ConsolidationPrompt.BuildPrompt）——
# 用它把「回合请求」与「整合请求」分开，否则「服务端收到 2 个请求」说明不了任何事。
DREAM_PROMPT_MARKER = "# Dream: Memory Consolidation"
LOCK_FILE = ".consolidate-lock"


class RequestLog:
    """服务端观测到的请求：路径、模型、以及「这条是普通回合还是 dream 整合」。"""

    def __init__(self) -> None:
        self.lock = threading.Lock()
        self.requests: list[dict] = []

    def record(self, path: str, body: dict) -> None:
        system = _system_text(body)
        with self.lock:
            self.requests.append(
                {
                    "path": path,
                    "model": body.get("model"),
                    "is_dream": DREAM_PROMPT_MARKER in system,
                    # 会话门把 sessionId 列表塞进 user prompt；留下指纹便于对账「整合了哪几个会话」。
                    "session_hint_count": system.count("transcript"),
                }
            )

    def snapshot(self) -> list[dict]:
        with self.lock:
            return list(self.requests)

    def dream_count(self) -> int:
        with self.lock:
            return sum(1 for item in self.requests if item["is_dream"])


def _system_text(body: dict) -> str:
    """把请求体里所有文本拼起来 — OpenAI 的 system 在 messages[0]，Anthropic 在顶层 system。"""
    parts: list[str] = []
    system = body.get("system")
    if isinstance(system, str):
        parts.append(system)
    elif isinstance(system, list):
        parts.extend(item.get("text", "") for item in system if isinstance(item, dict))
    for message in body.get("messages") or []:
        if isinstance(message, dict) and isinstance(message.get("content"), str):
            parts.append(message["content"])
        elif isinstance(message, dict) and isinstance(message.get("content"), list):
            parts.extend(
                block.get("text", "") for block in message["content"] if isinstance(block, dict)
            )
    return "\n".join(parts)


def openai_chunk(content: str, finish: str | None = None, usage: dict | None = None) -> bytes:
    payload = {
        "id": "chatcmpl-task159",
        "object": "chat.completion.chunk",
        "created": int(time.time()),
        "model": START_MODEL,
        "choices": [
            {"index": 0, "delta": ({"content": content} if content else {}), "finish_reason": finish}
        ],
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
                    "id": "msg_task159",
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
            if not isinstance(body, dict):
                body = {}
            log.record(self.path, body)

            path = self.path.split("?")[0].rstrip("/")
            if path.endswith("/messages"):
                payload = anthropic_sse()
                content_type = "text/event-stream"
            elif path.endswith("/chat/completions"):
                # 关键区分：回合走流式（SSE），dream 的整合走 IQueryService.GetApiMessageContentsAsync
                # —— 那是不带 stream 的聚合调用。两种都回 SSE 会让非流式客户端解析不动，
                # 表现为「请求发出去了但 30 秒没回」，把真问题（我们自己的排空）掩盖成网络超时。
                if body.get("stream") is True:
                    payload = openai_chunk("ok") + openai_chunk("", finish="stop", usage={
                        "prompt_tokens": 10,
                        "completion_tokens": 1,
                        "total_tokens": 11,
                        "prompt_cache_hit_tokens": 0,
                        "prompt_cache_miss_tokens": 0,
                    }) + b"data: [DONE]\n\n"
                    content_type = "text/event-stream"
                else:
                    payload = json.dumps(
                        {
                            "id": "chatcmpl-task159-dream",
                            "object": "chat.completion",
                            "created": int(time.time()),
                            "model": START_MODEL,
                            "choices": [
                                {
                                    "index": 0,
                                    "message": {"role": "assistant", "content": "integrated"},
                                    "finish_reason": "stop",
                                }
                            ],
                            "usage": {"prompt_tokens": 10, "completion_tokens": 1, "total_tokens": 11},
                        },
                        ensure_ascii=False,
                    ).encode("utf-8")
                    content_type = "application/json"
            else:
                self.send_response(404)
                self.send_header("Content-Length", "0")
                self.end_headers()
                return

            self.send_response(200)
            self.send_header("Content-Type", content_type)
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
    """占住 3457 并回 404 —— 让 jcc 判定 Hub 不可用、走直接连接（否则请求被 jcchub 接管，
    探针的服务端一个字节都收不到，会得到「dream 没触发」的假红）。"""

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
    print("[probe] 3457 已故意占住并回 404 — jcc 走直接连接模式")
    return server


def write_isolated_settings(config_dir: Path, port: int) -> None:
    """隔离配置（不碰用户真实 ~/.jcc）：只写一个 openai 供应商指本地服务端。

    不写 `autoDreamEnabled` / `autoMemoryEnabled` —— 它们默认 true（对齐基准），
    探针要验的是它们的下游门，而不是它们本身。
    """
    settings = {
        "vendor": {
            "openai": {
                "provider": "openai",
                "protocol": "openai-compatible",
                "model": START_MODEL,
                "endpoint": f"http://127.0.0.1:{port}",
                "apiKeyEnvVar": "OPENAI_API_KEY",
                "models": [],
                "modelsEndpoint": "models",
            }
        },
        "current": {"profile": "openai"},
        "autoFetchModels": False,
    }
    config_dir.mkdir(parents=True, exist_ok=True)
    (config_dir / "settings.json").write_text(
        json.dumps(settings, ensure_ascii=False, indent=2), encoding="utf-8"
    )


def seed_sessions(config_dir: Path, count: int) -> list[str]:
    """造 count 个历史会话。

    会话扫描按 `SessionsDirectory/<sessionId>/transcript.jsonl` 的 mtime 判定（TASK071 修过的布局），
    内容只要是一行合法 JSON 就够 —— 整合提示词只列 sessionId，不读正文。
    """
    sessions_dir = config_dir / "sessions"
    sessions_dir.mkdir(parents=True, exist_ok=True)
    ids: list[str] = []
    for index in range(count):
        session_id = f"probe-session-{index + 1:02d}"
        session_dir = sessions_dir / session_id
        session_dir.mkdir(parents=True, exist_ok=True)
        (session_dir / "transcript.jsonl").write_text(
            json.dumps({"type": "user", "text": f"历史会话 {session_id}"}, ensure_ascii=False) + "\n",
            encoding="utf-8",
        )
        ids.append(session_id)
    return ids


def jcc_env(port: int, config_dir: Path) -> dict[str, str]:
    env = os.environ.copy()
    env.update(
        {
            "JCC_ALLOW_DIRECT_FALLBACK": "1",
            "JCC_VENDOR": "openai",
            "JCC_ENDPOINT": f"http://127.0.0.1:{port}",
            "JCC_APP_DATA_FOLDER": str(config_dir),
            "JCC_SKIP_MODEL_FETCH": "1",
            "JCC_DEBUGLOG": "1",
            # 诊断行默认走异步 stderr；进程退出时最后几行有丢失风险，
            # 而本探针的全部判据都在 stderr 上 —— 改成 both 让 stdout 同步写一份。
            "JCC_DIAG_TARGET": "both",
            # 非交互单回合默认可能开轮次闸门（要模型调 round_gate 工具）；桩服务端不会调工具。
            "JCC_ROUND_GATE": "off",
            "OPENAI_API_KEY": "sk-task159-probe",
            "ANTHROPIC_API_KEY": "sk-ant-task159-probe",
        }
    )
    return env


def run_turn(port: int, config_dir: Path, prompt: str, name: str = "turn") -> tuple[int, str]:
    """跑一个真回合，返回（退出码，诊断行拼接）。整份输出同时落盘，排查时不用重跑。"""
    proc = subprocess.run(
        [str(JCC), "-p", prompt, "--model", START_MODEL],
        cwd=str(REPO_ROOT),
        env=jcc_env(port, config_dir),
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=180,
    )
    combined = (proc.stdout or "") + "\n" + (proc.stderr or "")
    (config_dir / f"{name}.log").write_text(combined, encoding="utf-8", errors="replace")
    return proc.returncode, combined


def dream_lines(output: str) -> list[str]:
    """取 [DREAM-AUTO] 行并按序去重。

    探针同时拼了 stdout 与 stderr（JCC_DIAG_TARGET=both 两路都写），同一行会出现两次；
    不去重会让「一次 fire」看起来像「两次 fire」，误导成「每回合双份 LLM」。
    """
    seen: list[str] = []
    for line in output.splitlines():
        if "[DREAM-AUTO]" not in line:
            continue
        text = line.strip()
        if text not in seen:
            seen.append(text)
    return seen


def read_lock(config_dir: Path) -> str:
    path = config_dir / "sessions" / LOCK_FILE
    return path.read_text(encoding="utf-8").strip() if path.exists() else ""


def age_lock(config_dir: Path, hours: int) -> None:
    """把锁体里的时间戳改成 hours 小时前 —— 阶段 D 用它证明时间门会重新打开。

    锁体是 `{pid}:{tsMs}`（TASK126 把 mtime 语义搬进了体内，因为 IFileSystem 没有 mtime setter）。
    """
    path = config_dir / "sessions" / LOCK_FILE
    body = read_lock(config_dir)
    pid = body.split(":", 1)[0] if ":" in body else "1"
    past = int((time.time() - hours * 3600) * 1000)
    path.write_text(f"{pid}:{past}", encoding="utf-8")


class Checks:
    def __init__(self) -> None:
        self.items: list[tuple[bool, str]] = []

    def check(self, ok: bool, label: str, detail: str = "") -> bool:
        self.items.append((ok, label))
        print(f"[probe] {'PASS' if ok else 'FAIL'} {label}" + (f" — {detail}" if detail else ""))
        return ok

    def summary(self) -> int:
        failed = [label for ok, label in self.items if not ok]
        print()
        if failed:
            print(f"[probe] {len(failed)} 项失败：")
            for label in failed:
                print(f"  - {label}")
            return 1
        print(f"[probe] 全部 {len(self.items)} 项通过")
        return 0


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--keep-config", action="store_true", help="保留隔离配置目录")
    parser.add_argument("--keep-log", action="store_true", help="打印每次回合的 [DREAM-AUTO] 行")
    args = parser.parse_args()

    if not JCC.exists():
        print(f"[probe] 找不到 {JCC}，先编译 CLI", file=sys.stderr)
        return 2

    port = pick_free_port()
    log = RequestLog()
    server = ThreadingHTTPServer(("127.0.0.1", port), make_handler(log))
    threading.Thread(target=server.serve_forever, daemon=True).start()
    print(f"[probe] 假服务端就绪 http://127.0.0.1:{port}")

    hub_stub = block_hub_port()
    if hub_stub is None:
        return 2

    config_dir = Path(tempfile.mkdtemp(prefix="task159-dream-"))
    write_isolated_settings(config_dir, port)
    print(f"[probe] 隔离配置目录 {config_dir}")

    checks = Checks()
    try:
        # ── 阶段 A：0 个历史会话 → 会话门拦住 ──────────────────────────
        print("\n=== A. 无历史会话（会话门） ===")
        code_a, out_a = run_turn(port, config_dir, "第一回合：没有历史会话", "A")
        lines_a = dream_lines(out_a)
        if args.keep_log:
            print("\n".join(lines_a))
        print(f"[probe] 退出码={code_a} 服务端收到 {len(log.snapshot())} 个请求")
        checks.check(
            any("session-gate" in line for line in lines_a),
            "无历史会话时被会话门拦住（不烧钱）",
            "; ".join(lines_a) or "没有任何 DREAM-AUTO 行",
        )
        checks.check(
            log.dream_count() == 0,
            "被拦住时服务端没收到任何整合请求",
            f"dream={log.dream_count()}",
        )
        checks.check(
            not any("hook disabled" in line for line in lines_a),
            "钩子没有卡在「dream 未注册」（TASK126 §5.6 竞态）",
        )

        # ── 阶段 B：造会话 → 真的触发并完成 ────────────────────────────
        print(f"\n=== B. 造 {MIN_SESSIONS + 1} 个历史会话（应触发） ===")
        session_ids = seed_sessions(config_dir, MIN_SESSIONS + 1)
        print(f"[probe] 历史会话 {session_ids}")
        before_b = log.dream_count()
        code_b, out_b = run_turn(port, config_dir, "第二回合：已有历史会话", "B")
        lines_b = dream_lines(out_b)
        if args.keep_log:
            print("\n".join(lines_b))
        print(f"[probe] 退出码={code_b} 服务端累计 {len(log.snapshot())} 个请求")
        checks.check(
            any(line.startswith("[DREAM-AUTO] fire") for line in lines_b),
            "历史会话足够时真的触发了整合",
            "; ".join(lines_b) or "没有任何 DREAM-AUTO 行",
        )
        fired = any(line.startswith("[DREAM-AUTO] fire") for line in lines_b)
        # 汇总行可能因进程退出而丢（fire-and-forget + 退出即终止），因此「done」单独判，
        # 并让「锁被写入」成为硬判据 —— 那才是「整合真的跑完」的可持久痕迹。
        done = any("[DREAM-AUTO] done" in line for line in lines_b)
        lock_body = read_lock(config_dir)
        checks.check(
            done and lock_body != "",
            "整合跑完并落了锁（可持久痕迹）",
            f"done={done} 锁体={lock_body or '<空>'}",
        )
        checks.check(
            log.dream_count() > before_b,
            "服务端真的收到了整合请求（system prompt 带 Dream 标记）",
            f"{before_b} → {log.dream_count()}",
        )

        # ── 阶段 C：紧接着再跑 → 时间门必须闭（判决性） ────────────────
        print("\n=== C. 紧接着再跑一回合（时间门必须闭） ===")
        if not fired or lock_body == "":
            print("[probe] 阶段 B 没留下锁，阶段 C 无法证明时间门 —— 直接判 FAIL")
            checks.check(False, "阶段 C：时间门在锁已写入后关住（判决性）", "前置未成立")
        else:
            before_c = log.dream_count()
            code_c, out_c = run_turn(port, config_dir, "第三回合：刚整合完", "C")
            lines_c = dream_lines(out_c)
            if args.keep_log:
                print("\n".join(lines_c))
            print(f"[probe] 退出码={code_c} 服务端累计 {len(log.snapshot())} 个请求")
            checks.check(
                any("time-gate" in line for line in lines_c),
                "时间门在锁已写入后关住（判决性：不是每回合都烧 LLM）",
                "; ".join(lines_c) or "没有任何 DREAM-AUTO 行",
            )
            checks.check(
                log.dream_count() == before_c,
                "时间门关住时没有再发整合请求",
                f"dream={before_c} → {log.dream_count()}",
            )

            # ── 阶段 D：把锁改老 → 时间门重新打开 ─────────────────────
            print(f"\n=== D. 把锁改成 {MIN_HOURS + 1} 小时前（应再次触发） ===")
            age_lock(config_dir, MIN_HOURS + 1)
            print(f"[probe] 锁体改为 {read_lock(config_dir)}")
            before_d = log.dream_count()
            code_d, out_d = run_turn(port, config_dir, "第四回合：很久没整合了", "D")
            lines_d = dream_lines(out_d)
            if args.keep_log:
                print("\n".join(lines_d))
            print(f"[probe] 退出码={code_d} 服务端累计 {len(log.snapshot())} 个请求")
            checks.check(
                any(line.startswith("[DREAM-AUTO] fire") for line in lines_d),
                "时间门过期后重新放行（不是永久关闭）",
                "; ".join(lines_d) or "没有任何 DREAM-AUTO 行",
            )
            checks.check(
                log.dream_count() > before_d,
                "重新放行时确实又发了整合请求",
                f"{before_d} → {log.dream_count()}",
            )

        # ── 全局：竞态症状不许出现 ────────────────────────────────────
        all_output = "\n".join([out_a, out_b])
        checks.check(
            "[DREAM-AUTO] hook disabled" not in all_output,
            "全程没有出现构造期竞态症状 hook disabled",
        )

        requests = log.snapshot()
        print(f"\n[probe] 服务端共收到 {len(requests)} 个请求（其中整合 {log.dream_count()} 个）")
        for index, item in enumerate(requests, 1):
            kind = "DREAM" if item["is_dream"] else "turn "
            print(f"  #{index} {kind} {item['path']} model={item['model']}")
    finally:
        time.sleep(0.2)
        server.shutdown()
        hub_stub.shutdown()
        if args.keep_config:
            print(f"[probe] 保留配置目录 {config_dir}")
        else:
            import shutil

            shutil.rmtree(config_dir, ignore_errors=True)

    return checks.summary()


if __name__ == "__main__":
    sys.exit(main())
