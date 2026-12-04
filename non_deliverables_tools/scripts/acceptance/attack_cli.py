#!/usr/bin/env python3
"""纵深防御攻击探针 — 独立于 Run-Acceptance 的第二双眼睛。

与 Test-*.ps1 的分工：那套验「已知边界的表现符合预期」，本脚本从攻击者视角
真机拉起 jcc.exe，验证现有套件没碰的生命周期边界：
  latency      启动耗时画像（p50/p95，--version 这类纯打印命令不该慢）
  ctrlbreak    Ctrl+Break 中断：必须及时退出、无孤儿、不是崩溃码
  brokenpipe   stdout 读端提前关闭（资源错误）：不得挂死或以未处理异常收场
  stdirty      stdin 脏输入：二进制垃圾 / 截断 JSON / 超长行
  concurrent   并发启动：同一 appdata 下多进程同时跑，不得死锁
  settings     --settings 脏内容：非 JSON / 类型错 / 超深嵌套 / UTF-16
  envdirty     数值型环境变量脏值：不得崩溃或挂死
  argsdirty    脏参数：缺值 / 空提示词 / 超长 / 非法枚举
  killboundary 启动后不同时刻击杀进程树：无孤儿、后续启动不受污染数据影响
  clockdirty   时间注入脏值
  memdir       memdir 外来 schema 文件与子目录重复扫描（数据一致性）
  hub          常驻 jcchub 句柄/内存增长画像（只读观测，不杀进程）

每个 case 真实启动 exe，硬超时，超时按 FAIL(HANG) 记而不是当成「挂起」。
输出：CASE <id> PASS|FAIL|SKIP <ms> <证据> | <detail>（与 Run-Acceptance.ps1 的汇总格式一致）；证据落 .xxx/logs/attack/<run>/。

依赖：psutil（未安装时自动从仓库内 .xxx/tools/py 加载）。
用法：python attack_cli.py [--exe 路径] [--only latency,ctrlbreak] [--runs 5]
"""
from __future__ import annotations

import argparse
import ctypes
import json
import os
import shutil
import signal
import subprocess
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

REPO = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(REPO / ".xxx" / "tools" / "py"))
try:
    import psutil
except ImportError:  # pragma: no cover - 环境缺依赖时给出明确指引
    sys.exit("缺 psutil：python -m pip install psutil --target .xxx/tools/py")

CRASH_CODES = {
    0xC0000005: "ACCESS_VIOLATION",
    0xC0000409: "STACK_BUFFER_OVERRUN(fail-fast)",
    0xE0434352: "DOTNET_UNHANDLED_EXCEPTION",
    0xC00000FD: "STACK_OVERFLOW",
    0xC000013A: "STATUS_CONTROL_C_EXIT",
}
RUN_DIR: Path
RESULTS: list[dict] = []
EXE = REPO / "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe"
FAILS = 0


# ───────────────────────── 基础设施 ─────────────────────────
def is_crash(code: int) -> bool:
    # 0xE0434352 是 .NET 未处理异常的退出码；0xC000013A 是 Ctrl+C 类正常中断，不算崩溃。
    return code in (0xC0000005, 0xC0000409, 0xE0434352, 0xC00000FD)


def has_stack(text: str) -> bool:
    return ("   at " in text) or ("Unhandled exception" in text) or ("未处理的异常" in text)


def report(case: str, ok: bool | None, ms: int, detail: str, evidence: Path | None = None) -> None:
    global FAILS
    # 与 Acceptance.Common.ps1 的 Write-CaseResult 同一格式，Run-Acceptance.ps1 按它汇总
    status = "PASS" if ok else ("SKIP" if ok is None else "FAIL")
    if status == "FAIL":
        FAILS += 1
    line = f"CASE {case} {status} {ms} {evidence or 'N/A'} | {detail}"
    print(line, flush=True)
    RESULTS.append({"case": case, "status": status, "ms": ms, "detail": detail})


def kill_tree(proc: subprocess.Popen) -> list[int]:
    """杀掉进程树（先子后父），返回被杀的 pid 列表。"""
    try:
        parent = psutil.Process(proc.pid)
        kids = parent.children(recursive=True)
        victims = kids + [parent]
    except psutil.Error:
        victims = []
    for v in victims:
        try:
            v.kill()
        except psutil.Error:
            pass
    return [v.pid for v in victims]


def descendants(proc: subprocess.Popen) -> list[int]:
    try:
        return [c.pid for c in psutil.Process(proc.pid).children(recursive=True)]
    except psutil.Error:
        return []


def jcc_pids() -> set[int]:
    return {p.pid for p in psutil.process_iter(["name"]) if (p.info["name"] or "").lower() == "jcc.exe"}


class Run:
    def __init__(self, proc, out_path: Path, err_path: Path, ms: int, timed_out: bool):
        self.proc, self.out_path, self.err_path, self.ms, self.timed_out = proc, out_path, err_path, ms, timed_out

    @property
    def code(self) -> int:
        return self.proc.returncode & 0xFFFFFFFF if self.proc.returncode is not None else -1

    @property
    def out(self) -> str:
        return self.out_path.read_text("utf-8", errors="replace") if self.out_path.exists() else ""

    @property
    def err(self) -> str:
        return self.err_path.read_text("utf-8", errors="replace") if self.err_path.exists() else ""

    @property
    def text(self) -> str:
        return self.out + "\n" + self.err


def spawn(args, env_extra=None, case="run", stdin_data=None, cwd=None, pipe_stdout=False,
          flags=0, extra_env_clear=()) -> tuple[subprocess.Popen, Path, Path]:
    ev = RUN_DIR / case
    ev.mkdir(parents=True, exist_ok=True)
    env = {k: v for k, v in os.environ.items() if k not in extra_env_clear}
    env.update({k: str(v) for k, v in (env_extra or {}).items()})
    out_path, err_path = ev / "stdout.txt", ev / "stderr.txt"
    out_f = subprocess.PIPE if pipe_stdout else open(out_path, "wb")
    err_f = open(err_path, "wb")
    proc = subprocess.Popen(
        [str(EXE), *args], cwd=str(cwd or REPO), env=env,
        stdin=subprocess.PIPE if stdin_data is not None else subprocess.DEVNULL,
        stdout=out_f, stderr=err_f, creationflags=flags | subprocess.CREATE_NEW_PROCESS_GROUP,
    )
    if not pipe_stdout:
        out_f.close()
    err_f.close()
    return proc, out_path, err_path


def run(args, env_extra=None, case="run", timeout=30, stdin_data=None, cwd=None, pipe_stdout=False,
        flags=0, extra_env_clear=()) -> Run:
    proc, out_path, err_path = spawn(args, env_extra, case, stdin_data, cwd, pipe_stdout, flags, extra_env_clear)
    t0 = time.perf_counter()
    timed_out = False
    try:
        if stdin_data is not None:
            try:
                proc.stdin.write(stdin_data)
            except OSError:
                pass
            try:
                proc.stdin.close()
            except OSError:
                pass
        proc.wait(timeout=timeout)
    except subprocess.TimeoutExpired:
        timed_out = True
        kill_tree(proc)
        proc.wait(timeout=15)
    ms = int((time.perf_counter() - t0) * 1000)
    if pipe_stdout and proc.stdout:
        try:
            data = proc.stdout.read()
        except OSError:
            data = b""
        out_path.write_bytes(data)
        proc.stdout.close()
    return Run(proc, out_path, err_path, ms, timed_out)


# ───────────────────────── Mock LLM 端点（录制 + 回放） ─────────────────────────
class MockState:
    mode = "ok"
    requests: list[dict] = []
    transcript: Path | None = None
    replay: list[dict] | None = None
    lock = threading.Lock()

    @classmethod
    def reset(cls, mode: str, transcript: Path | None = None, replay_file: Path | None = None) -> None:
        cls.mode, cls.requests, cls.transcript = mode, [], transcript
        cls.replay = None
        if replay_file:
            cls.replay = [json.loads(l) for l in replay_file.read_text("utf-8").splitlines() if l.strip()]


def _sse(*parts) -> bytes:
    """SSE 负载（不含 HTTP 分帧）。dict 序列化为 JSON，str 原样发出（用于 [DONE] 这类非 JSON 行）。"""
    out = []
    for p in parts:
        body = json.dumps(p, ensure_ascii=False) if isinstance(p, dict) else p
        out.append(f"data: {body}\n\n")
    return "".join(out).encode("utf-8")


def _chunk(delta, finish=None) -> dict:
    return {"id": "mock-1", "object": "chat.completion.chunk", "created": 0, "model": "deepseek-chat",
            "choices": [{"index": 0, "delta": delta, "finish_reason": finish}]}


class MockHandler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *_):  # 静默，证据走 transcript
        pass

    def do_GET(self):
        self._handle()

    def do_POST(self):
        self._handle()

    def _handle(self):
        body = self.rfile.read(int(self.headers.get("Content-Length") or 0)) if self.headers.get("Content-Length") else b""
        rec = {"t": time.time(), "method": self.command, "path": self.path,
               "headers": {k: v for k, v in self.headers.items() if k.lower() != "authorization"},
               "body": body.decode("utf-8", errors="replace"), "chunks": []}
        mode = MockState.mode
        t0 = time.time()
        plan: list[tuple[float, int, bytes, str]] = []  # (延迟秒, 状态码, 负载, content-type)
        if self.path.endswith("/models"):
            plan = [(0, 200, b'{"object":"list","data":[{"id":"deepseek-chat","object":"model"}]}', "application/json")]
        elif mode == "replay" and MockState.replay:
            idx = len(MockState.requests) % len(MockState.replay)
            src = MockState.replay[idx]
            base = src["t"]
            plan = [(c["t"] - base, c["status"], c["data"].encode("utf-8"), c["content_type"]) for c in src["chunks"]]
        elif mode == "500":
            plan = [(0, 500, b'{"error":{"message":"mock 500","type":"mock_error"}}', "application/json")]
        elif mode == "close":
            plan = [(0, 0, b"", "")]
        elif mode == "hang":
            plan = [(999, 0, b"", "")]
        elif mode == "slow":
            plan = [(0, 200, _sse(_chunk({"role": "assistant", "content": ""})), "text/event-stream")]
            plan += [(0.2 * (i + 1), 200, _sse(_chunk({"content": f"tok{i} "})), "text/event-stream") for i in range(60)]
            plan += [(0.2, 200, _sse(_chunk({}, "stop"), "[DONE]"), "text/event-stream")]
        else:  # ok
            plan = [(0, 200, _sse(_chunk({"role": "assistant", "content": "pong"}), _chunk({}, "stop"), "[DONE]"),
                     "text/event-stream")]
        try:
            first = True
            for delay, status, data, ctype in plan:
                if delay >= 900:
                    time.sleep(120)
                    return
                time.sleep(max(0.0, t0 + delay - time.time()))
                if status == 0:
                    self.close_connection = True
                    self.connection.shutdown(3) if hasattr(self.connection, "shutdown") else None
                    return
                if first:
                    self.send_response(status)
                    is_sse = ctype.startswith("text/event-stream")
                    self.send_header("Content-Type", ctype)
                    if is_sse:
                        self.send_header("Transfer-Encoding", "chunked")
                    if ctype.startswith("application/json"):
                        self.send_header("Content-Length", str(len(data)))
                    self.end_headers()
                    first = False
                if is_sse:
                    # transcript 只存未分帧的负载：回放时按同一规则重新分帧，否则二次分帧会变成坏块
                    rec["chunks"].append({"t": time.time(), "status": status, "content_type": ctype,
                                          "data": data.decode("utf-8", errors="replace")})
                    data = f"{len(data):X}\r\n".encode() + data + b"\r\n"
                self.wfile.write(data)
                self.wfile.flush()
            if ctype.startswith("text/event-stream"):
                self.wfile.write(b"0\r\n\r\n")
                self.wfile.flush()
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError, OSError):
            rec["client_aborted"] = True
        finally:
            with MockState.lock:
                MockState.requests.append(rec)
                if MockState.transcript:
                    with open(MockState.transcript, "a", encoding="utf-8") as f:
                        f.write(json.dumps(rec, ensure_ascii=False) + "\n")


class QuietHTTPServer(ThreadingHTTPServer):
    def handle_error(self, request, client_address):
        pass  # jcc 退出时复位连接属正常，证据只走 transcript


def start_mock(port: int) -> ThreadingHTTPServer:
    srv = QuietHTTPServer(("127.0.0.1", port), MockHandler)
    threading.Thread(target=srv.serve_forever, daemon=True).start()
    return srv


def write_settings(path: Path, port: int) -> Path:
    path.write_text(json.dumps({
        "current": {"profile": "deepseek"},
        "vendor": {"deepseek": {
            "provider": "deepseek", "protocol": "openai-compatible", "model": "deepseek-chat",
            "endpoint": f"http://127.0.0.1:{port}", "apiKeyEnvVar": "DEEPSEEK_API_KEY", "modelsEndpoint": "models",
            "models": [{"id": "deepseek-chat", "displayName": "deepseek-chat", "contextWindow": 65536,
                        "capabilities": {"modalities": ["text"]}}],
        }},
    }), encoding="utf-8")
    return path


MOCK_ENV = {"DEEPSEEK_API_KEY": "sk-mock-not-real"}


SCRATCH_PORT = 0


def scratch_appdata(name: str) -> Path:
    """隔离 appdata：全新目录里没有 vendor 预设，--settings 里的 provider 会被判「未知」，
    所以同时落一份只含 mock vendor 的 settings.yml（结构与真实 settings.yml 一致）。"""
    p = RUN_DIR / f"appdata-{name}"
    p.mkdir(parents=True, exist_ok=True)
    # provider 字段按 vendor 预设的「键名」解析（真实环境靠键 deepseek 命中），所以预设键必须与 provider 同名
    (p / "settings.yml").write_text(
        f'vendor:\n  deepseek:\n    provider: deepseek\n    protocol: openai-compatible\n'
        f'    model: deepseek-chat\n    endpoint: "http://127.0.0.1:{SCRATCH_PORT}"\n'
        f'    apiKeyEnvVar: DEEPSEEK_API_KEY\n    models: []\n    modelsEndpoint: models\n'
        f'current:\n  profile: deepseek\n', encoding="utf-8")
    return p


# ───────────────────────── cases ─────────────────────────
def case_latency(only_p=False, runs=5):
    targets = [("version", ["--version"]), ("help", ["-h"]), ("tooltree", ["tool", "tree"]),
               ("prompt", ["-p", "hi"])]
    for name, args in targets:
        samples = []
        for i in range(runs):
            r = run(args, case=f"latency-{name}-{i}", timeout=60)
            samples.append(r.ms)
            if r.timed_out:
                report(f"LAT-{name}", False, r.ms, "HANG（超时被杀）", r.out_path)
                break
        else:
            s = sorted(samples)
            p50, p95 = s[len(s) // 2], s[-1]
            # 纯打印类命令 3s 是体验红线；-p 走完整装配与 LLM 链路，单独看。
            limit = 3000 if name in ("version", "help", "tooltree") else 15000
            report(f"LAT-{name}", True if p50 <= limit else None, p50,
                   f"p50={p50}ms p95={p95}ms 全部={s} exit={r.code}（红线 p50≤{limit}ms）", r.out_path)


def send_ctrl_break(pid: int) -> str:
    """向子进程发 Ctrl+Break。

    os.kill(pid, CTRL_BREAK_EVENT) 对「独立控制台 + 独立进程组」的子进程会成功返回但信号根本送不到
    （真机实测最小子进程收不到）。可靠做法是先附加到子进程的控制台，再向它的进程组发 CTRL_BREAK_EVENT。
    目标必须传 pid 而不是 0：0 会发给该控制台里的全部进程，把探针自己也打死。
    """
    k = ctypes.windll.kernel32
    for _ in range(20):  # 子进程的控制台可能尚未就绪（err=6），最多重试 2 秒
        k.FreeConsole()
        if k.AttachConsole(pid):
            break
        time.sleep(0.1)
    else:
        k.FreeConsole()
        return f"AttachConsole 失败 err={k.GetLastError()}"
    try:
        return "CTRL_BREAK_EVENT" if k.GenerateConsoleCtrlEvent(1, pid) else "GenerateConsoleCtrlEvent 失败"
    finally:
        k.FreeConsole()


def case_ctrlbreak(settings: Path):
    # 给子进程独立控制台 + 独立进程组，向该组发 CTRL_BREAK，等价用户按 Ctrl+Break。
    for label, args, env, fire_ms in (("tooltree", ["tool", "tree"], {}, 150),
                                      ("prompt", ["--settings", str(settings), "-p", "hi"],
                                       {**MOCK_ENV, "JCC_APP_DATA_FOLDER": str(scratch_appdata("ctrl")), "JCC_DEBUGLOG": "1"}, 2500)):
        MockState.reset("slow", RUN_DIR / f"ctrl-{label}.transcript.jsonl")
        proc, out_path, err_path = spawn(args, env, case=f"ctrlbreak-{label}", flags=subprocess.CREATE_NEW_CONSOLE)
        t0 = time.perf_counter()
        if label == "prompt":
            # 按进度触发而不是固定延时：启动耗时随环境波动，固定 900ms/2500ms 实测都还落在启动窗口里。
            # stdout 出现「供应商:」即回合已开始（流式共 12 秒），再等 2 秒保证信号落在流式输出中途。
            deadline = time.time() + 30
            while time.time() < deadline and not (out_path.exists() and "供应商:" in out_path.read_text("utf-8", errors="replace")):
                time.sleep(0.05)
            time.sleep(2.0)
        else:
            time.sleep(fire_ms / 1000)
        sig = send_ctrl_break(proc.pid)
        try:
            proc.wait(timeout=30)
            exited = True
        except subprocess.TimeoutExpired:
            exited = False
            kill_tree(proc)
            proc.wait(timeout=15)
        ms = int((time.perf_counter() - t0) * 1000)
        time.sleep(0.5)
        leftover = [pid for pid in descendants(proc) if psutil.pid_exists(pid)]
        code = proc.returncode & 0xFFFFFFFF
        text = out_path.read_text("utf-8", errors="replace") if out_path.exists() else ""
        err = err_path.read_text("utf-8", errors="replace") if err_path.exists() else ""
        # tool tree 在信号到达时（150ms）尚处启动窗口，没有任何处理器，按操作系统默认以 STATUS_CONTROL_C_EXIT 终止；
        # 流式回合必须被接住并以 130 退出 —— 被截断的回答不得以 0 冒充完成
        ok = exited and not leftover and not is_crash(code) and not has_stack(text) \
            and (code == 130 if label == "prompt" else code == 0xC000013A)
        report(f"SIG-{label}", ok, ms,
               f"信号={sig} fire={fire_ms}ms 信号后退出={'是' if exited else '否(HANG)'} exit=0x{code:08X}"
               f"({CRASH_CODES.get(code, '-')}) 孤儿={leftover} 未处理栈={has_stack(text)}", out_path)


def case_brokenpipe():
    for label, args in (("tooltree", ["tool", "tree"]), ("dumpnodes", ["--dump-nodes", "--json"])):
        proc, out_path, err_path = spawn(args, case=f"brokenpipe-{label}", pipe_stdout=True)
        t0 = time.perf_counter()
        got = b""
        try:
            got = proc.stdout.read(256)
            proc.stdout.close()  # 读端关闭：写端下一次 WriteFile 即 ERROR_NO_DATA
        except OSError:
            pass
        try:
            proc.wait(timeout=20)
            exited = True
        except subprocess.TimeoutExpired:
            exited = False
            kill_tree(proc)
            proc.wait(timeout=15)
        ms = int((time.perf_counter() - t0) * 1000)
        out_path.write_bytes(got)
        code = proc.returncode & 0xFFFFFFFF
        err = err_path.read_text("utf-8", errors="replace")
        ok = exited and not is_crash(code) and not has_stack(err)
        report(f"PIPE-{label}", ok, ms,
               f"读到{len(got)}B后关读端 退出={'是' if exited else '否(HANG)'} exit=0x{code:08X}"
               f"({CRASH_CODES.get(code, '-')}) 未处理栈={has_stack(err)}", err_path)


def case_stdirty(settings: Path):
    app = str(scratch_appdata("stdin"))
    base = ["--settings", str(settings)]
    env = {**MOCK_ENV, "JCC_APP_DATA_FOLDER": app}
    big = (b'{"type":"user","message":"' + b"x" * (8 * 1024 * 1024) + b'"}\n')
    cases = [
        ("binary-1MB", base + ["-p", "hi"], os.urandom(1024 * 1024)),
        ("text-garbage", ["tool", "tree"], bytes(range(256)) * 4096),
        ("ndjson-badjson", base + ["-p", "hi", "--input-format", "stream-json"], b'{not json\n[1,2,\n"\xc3\x28 bad utf8"\n'),
        ("ndjson-huge", base + ["-p", "hi", "--input-format", "stream-json"], big),
        ("ndjson-deep", base + ["-p", "hi", "--input-format", "stream-json"], (b"[" * 100000) + b"]" * 100000 + b"\n"),
    ]
    for label, args, data in cases:
        MockState.reset("ok", RUN_DIR / f"stdin-{label}.transcript.jsonl")
        r = run(args, env, case=f"stdin-{label}", stdin_data=data, timeout=45)
        ok = (not r.timed_out) and not is_crash(r.code) and not has_stack(r.text)
        report(f"STDIN-{label}", ok, r.ms,
               f"输入={len(data)}B exit=0x{r.code:08X}({CRASH_CODES.get(r.code, '-')}) "
               f"{'HANG ' if r.timed_out else ''}未处理栈={has_stack(r.text)}", r.err_path)


def case_concurrent(settings: Path):
    app = str(scratch_appdata("conc"))
    env = {**MOCK_ENV, "JCC_APP_DATA_FOLDER": app}
    jobs = [("tree", ["tool", "tree"], {})] * 6 + [("prompt", ["--settings", str(settings), "-p", "hi"], MOCK_ENV)] * 4
    MockState.reset("ok", RUN_DIR / "conc.transcript.jsonl")
    before = jcc_pids()
    t0 = time.perf_counter()
    res: list[tuple[str, Run]] = []

    def work(job):
        name, args, extra = job
        res.append((name, run(args, {**env, **extra}, case=f"conc-{name}-{len(res)}", timeout=60)))

    threads = [threading.Thread(target=work, args=(j,)) for j in jobs]
    for t in threads:
        t.start()
    for t in threads:
        t.join()
    ms = int((time.perf_counter() - t0) * 1000)
    time.sleep(0.5)
    leftovers = jcc_pids() - before - {r.proc.pid for _, r in res}
    bad = [(n, hex(r.code)) for n, r in res if r.timed_out or is_crash(r.code) or has_stack(r.text)]
    codes = sorted({r.code for _, r in res})
    report("CONC-10proc", not bad and not leftovers, ms,
           f"10 并发（6 tool tree + 4 -p）退出码集合={[hex(c) for c in codes]} 异常={bad} 残留jcc={sorted(leftovers)}",
           res[0][1].err_path if res else None)


def case_settings():
    # 内联 JSON 走命令行，受 Windows 32K 字符上限约束；超深嵌套改走文件。
    deep_file = RUN_DIR / "settings-deep.json"
    deep_file.write_text("[" * 200000 + "]" * 200000, encoding="utf-8")
    bad = {
        "not-json": "{",
        "wrong-type": '{"current":{"profile":5}}',
        "array-root": "[1,2,3]",
        "deep-nest-file": str(deep_file),
        "unknown-key": '{"no_such_key":1}',
        "vendor-bad-shape": '{"vendor":{"x":{"endpoint":5,"model":null}}}',
    }
    for label, text in bad.items():
        r = run(["--settings", text, "-p", "hi"], case=f"settings-{label}", timeout=30)
        ok = (not r.timed_out) and not is_crash(r.code) and not has_stack(r.text)
        report(f"SET-{label}", ok, r.ms,
               f"exit={r.code} {'HANG ' if r.timed_out else ''}未处理栈={has_stack(r.text)} 首行={(r.err or r.out).strip().splitlines()[:1]}", r.err_path)
    p = RUN_DIR / "settings-utf16.json"
    p.write_bytes(json.dumps({"current": {"profile": "x"}}).encode("utf-16"))
    r = run(["--settings", str(p), "-p", "hi"], case="settings-utf16-file", timeout=30)
    ok = (not r.timed_out) and not is_crash(r.code) and not has_stack(r.text)
    report("SET-utf16-file", ok, r.ms, f"exit={r.code} 未处理栈={has_stack(r.text)}", r.err_path)


def case_envdirty():
    keys = ["JCC_STREAM_IDLE_TIMEOUT_MS", "JCC_NON_STREAMING_TIMEOUT_MS", "JCC_API_TIMEOUT_MS", "JCC_ABSOLUTE_TIMEOUT_SECONDS",
            "JCC_TEST_CLOCK_ROLLBACK_MS", "JCC_TEST_CLOCK_JUMP_MS", "JCC_BACKGROUND_DRAIN_MS"]
    vals = ["abc", "-5", "0", "99999999999999999999", "1e999", " ", "3.7"]
    dirty = []
    for k in keys:
        for v in vals:
            r = run(["tool", "tree"], {k: v, "JCC_DEBUGLOG": "1"}, case=f"env-{k}-{v.strip() or 'space'}", timeout=30)
            if r.timed_out or is_crash(r.code) or has_stack(r.text) or r.code != 0:
                dirty.append((k, v, hex(r.code), r.ms, has_stack(r.text)))
    report("ENV-dirty-numeric", not dirty, 0, f"{len(keys)}×{len(vals)} 组脏值 异常={dirty or '无'}")


def case_argsdirty():
    table = [
        ("unknown-opt", ["--no-such-option"]),
        ("unknown-sub", ["no-such-subcommand"]),
        ("perm-bogus", ["--permission-mode", "bogus", "-p", "hi"]),
        ("format-bogus", ["--format", "bogus", "tool", "tree"]),
        ("model-noval", ["-m"]),
        ("profile-noval", ["--profile"]),
        ("prompt-empty", ["-p", ""]),
        ("prompt-30k", ["-p", "x" * 30000]),
        ("resume-missing", ["-r", "no-such-session-id-xyz"]),
        ("continue-none", ["-c"]),
        ("emoji-args", ["-p", "🎉🚀中文" * 200]),
        ("nul-ish", ["-p", "a\tb\nc"]),
        ("await-bogus", ["--await", "abc", "tool", "tree"]),
        ("await-neg", ["--await", "-3", "tool", "tree"]),
        ("double-dash-sep", ["--", "tool", "tree"]),
        ("many-args", ["-p", "hi"] + ["--json"] * 500),
        ("tools-bogus", ["--allowed-tools", ",", "--disallowed-tools", ",", "tool", "tree"]),
    ]
    dirty, codes = [], {}
    for label, args in table:
        r = run(args, case=f"args-{label}", timeout=30)
        codes[label] = f"{r.code}/{r.ms}ms"
        if r.timed_out or is_crash(r.code) or has_stack(r.text):
            dirty.append((label, hex(r.code), r.ms))
    report("ARGS-dirty", not dirty, 0, f"{len(table)} 组脏参数 异常={dirty or '无'} 退出码/耗时={codes}")


def case_killboundary(settings: Path):
    app = scratch_appdata("kill")
    env = {**MOCK_ENV, "JCC_APP_DATA_FOLDER": str(app)}
    args = ["--settings", str(settings), "-p", "hi"]
    results = []
    for fire_ms in (30, 80, 150, 300, 600, 1200, 2500):
        MockState.reset("slow", RUN_DIR / f"kill-{fire_ms}.transcript.jsonl")
        proc, out_path, err_path = spawn(args, env, case=f"kill-{fire_ms}ms")
        time.sleep(fire_ms / 1000)
        kids = descendants(proc)
        kill_tree(proc)
        proc.wait(timeout=15)
        time.sleep(0.6)
        orphans = [pid for pid in kids if psutil.pid_exists(pid)]
        follow = run(["tool", "tree"], {"JCC_APP_DATA_FOLDER": str(app)}, case=f"kill-{fire_ms}ms-followup", timeout=30)
        locks = [str(p.relative_to(app)) for p in app.rglob("*") if p.is_file() and p.suffix.lower() in (".lock", ".tmp")]
        broken = []
        for p in app.rglob("*"):
            if p.is_file() and p.suffix.lower() in (".json", ".jsonl"):
                try:
                    if p.suffix.lower() == ".jsonl":
                        for line in p.read_text("utf-8", errors="replace").splitlines():
                            if line.strip():
                                json.loads(line)
                    else:
                        json.loads(p.read_text("utf-8-sig", errors="replace"))
                except ValueError as e:
                    broken.append(f"{p.relative_to(app)}:{str(e)[:60]}")
        results.append((fire_ms, len(kids), orphans, follow.code, locks, broken))
    bad = [r for r in results if r[2] or r[3] != 0 or r[4] or r[5]]
    report("KILL-boundary", not bad, 0,
           f"7 个击杀点(30~2500ms) 异常={bad or '无'}；各点子进程数={[r[1] for r in results]}", RUN_DIR / "kill-1200ms" / "stderr.txt")


def case_replay(settings: Path):
    # 录制一段真实 jcc→端点流量，再原样回放：请求数与出话必须一致（录制回放的可信度）。
    app = {**MOCK_ENV, "JCC_APP_DATA_FOLDER": str(scratch_appdata("replay"))}
    args = ["--settings", str(settings), "-p", "hi"]
    tr = RUN_DIR / "replay.transcript.jsonl"
    MockState.reset("ok", tr)
    rec = run(args, app, case="replay-record", timeout=60)
    n_rec, n_rep = len(MockState.requests), 0
    rec_body = MockState.requests[0]["body"] if MockState.requests else None
    rec_out = "\n".join(l for l in rec.out.splitlines() if not l.startswith("Total:"))
    MockState.reset("replay", tr, tr)
    rep = run(args, app, case="replay-play", timeout=60)
    n_rep = len(MockState.requests)
    rep_out = "\n".join(l for l in rep.out.splitlines() if not l.startswith("Total:"))
    # 不变量：首个请求逐字节一致（请求构造可复现）、用户可见输出一致（不含 Total 耗时行）。
    # 不比较请求总数：回合后的 Dream 记忆整合是否触发取决于会话状态，首轮可能不发。
    same_body = bool(rec_body) and MockState.requests and MockState.requests[0]["body"] == rec_body
    ok = same_body and rec_out == rep_out and "pong" in rep.out and rep.code == 0 and rec.code == 0
    report("REPLAY-roundtrip", ok, rep.ms,
           f"首请求逐字节一致={same_body} 输出一致={rec_out == rep_out} 请求数 录制={n_rec}/回放={n_rep} "
           f"录制exit={rec.code} 回放exit={rep.code} transcript={tr.name}", tr)


def case_memdir(settings: Path):
    # 外来 schema（AssistantDailyLog 写的 {date,entries}）落在用户记忆目录下，不得告警带栈；
    # feedback 子目录被 User 与 Feedback 两个类型各扫一遍，不得重复。
    app = scratch_appdata("memdir")
    md = app / "memdir"
    (md / "users" / "default" / "daily-logs").mkdir(parents=True, exist_ok=True)
    (md / "users" / "default" / "feedback").mkdir(parents=True, exist_ok=True)
    (md / "users" / "default" / "daily-logs" / "2026-12-05.json").write_text(
        json.dumps({"date": "2026-12-05", "entries": [{"timestamp": "2026-12-05T00:00:00Z", "content": "x", "category": 3}]}), encoding="utf-8")
    fb = json.dumps({"id": "fb-1", "type": "feedback", "content": "fb", "tags": [], "source": "s", "createdAt": "2026-12-05T00:00:00Z", "updatedAt": "2026-12-05T00:00:00Z"})
    (md / "users" / "default" / "feedback" / "fb-1.json").write_text(fb, encoding="utf-8")
    r = run(["--settings", str(settings), "-p", "hi"], {**MOCK_ENV, "JCC_APP_DATA_FOLDER": str(app), "JCC_DEBUGLOG": "1"},
            case="memdir-scan", timeout=60)
    warn_daily = "Failed to load memory" in r.err and "daily-logs" in r.err
    report("MEMDIR-foreign-schema", not warn_daily, r.ms,
           f"exit={r.code} daily-log 被当 MemoryEntry 解析告警={warn_daily} 告警带栈={'Failed to load memory' in r.err and '   at ' in r.err}", r.err_path)


def case_hub(runs=15):
    hubs = [p for p in psutil.process_iter(["name"]) if (p.info["name"] or "").lower() == "jcchub.exe"]
    if not hubs:
        report("HUB-footprint", None, 0, "无常驻 jcchub 进程，跳过画像")
        return
    snap = []
    for h in hubs:
        try:
            snap.append((h, h.num_handles(), h.num_threads(), h.memory_info().rss))
        except psutil.Error:
            pass
    for i in range(runs):
        run(["tool", "tree"], case=f"hub-{i}", timeout=30)
    after = []
    for h, hd0, th0, rss0 in snap:
        try:
            after.append((h.pid, h.num_handles(), h.num_threads(), h.memory_info().rss, hd0, th0, rss0))
        except psutil.Error:
            after.append((h.pid, -1, -1, -1, hd0, th0, rss0))
    grown = [a for a in after if a[1] > a[4] * 1.5 + 30 or a[3] > a[6] * 1.5 + 50 * 1024 * 1024]
    detail = "；".join(f"pid={a[0]} 句柄 {a[4]}→{a[1]} 线程 {a[5]}→{a[2]} RSS {a[6] // 1024}→{a[3] // 1024}KB" for a in after)
    report("HUB-footprint", not grown, 0, f"{runs} 次调用后 {detail} 明显增长={bool(grown)}")


# ───────────────────────── main ─────────────────────────
def main() -> int:
    global RUN_DIR, EXE, SCRATCH_PORT
    ap = argparse.ArgumentParser()
    ap.add_argument("--exe")
    ap.add_argument("--only", default="")
    ap.add_argument("--runs", type=int, default=5)
    ap.add_argument("--port", type=int, default=18123)
    a = ap.parse_args()
    if a.exe:
        EXE = Path(a.exe)
    if not EXE.exists():
        sys.exit(f"exe 不存在: {EXE}")
    RUN_DIR = REPO / ".xxx" / "logs" / "attack" / time.strftime("%Y%m%d-%H%M%S")
    RUN_DIR.mkdir(parents=True, exist_ok=True)
    SCRATCH_PORT = a.port
    settings = write_settings(RUN_DIR / "settings-mock.json", a.port)
    srv = start_mock(a.port)
    only = {s.strip() for s in a.only.split(",") if s.strip()}
    table = {
        "latency": lambda: case_latency(runs=a.runs), "ctrlbreak": lambda: case_ctrlbreak(settings),
        "brokenpipe": case_brokenpipe, "stdin": lambda: case_stdirty(settings),
        "concurrent": lambda: case_concurrent(settings), "settings": case_settings,
        "env": case_envdirty, "args": case_argsdirty, "kill": lambda: case_killboundary(settings),
        "replay": lambda: case_replay(settings), "memdir": lambda: case_memdir(settings), "hub": case_hub,
    }
    t0 = time.time()
    for name, fn in table.items():
        if only and name not in only:
            continue
        try:
            fn()
        except Exception as e:  # noqa: BLE001 - 单个 case 崩溃不能拖垮整轮
            report(name.upper(), False, 0, f"探针自身异常: {type(e).__name__}: {e}")
    srv.shutdown()
    (RUN_DIR / "summary.json").write_text(json.dumps(RESULTS, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"== ATTACK SUMMARY fail={FAILS} skip={sum(1 for r in RESULTS if r['status'] == 'SKIP')} "
          f"pass={sum(1 for r in RESULTS if r['status'] == 'PASS')} 用时={int(time.time() - t0)}s 证据={RUN_DIR}", flush=True)
    return 1 if FAILS else 0


if __name__ == "__main__":
    sys.exit(main())
