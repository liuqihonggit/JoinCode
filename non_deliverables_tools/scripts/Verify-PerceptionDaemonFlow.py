#!/usr/bin/env python3
"""ADR 0244 感知独立进程（jccperception）真机验收（本地 SSE mock + 真实 jcc.exe / jccperception.exe）。

同一输入按开关二值对比，并验证独立 PID、自动拉起、watch 达标注入与清理/降级：
  1. 准备：通过 CLI `jcc perception watch add` 自动拉起 daemon 并投递全局 watch；
     文件出现后 watch 从 armed → triggered；确认 daemon 独立于 CLI 进程后结束 daemon（状态已持久化）。
  2. off（JCC_PERCEPTION_DAEMON=0）：工厂 provider 列表不含 daemon、无 daemon wired、
     mock 请求不含 watch 达标事件、台账无 daemon.watches_active；查询进程不会拉起 daemon。
  3. on（JCC_PERCEPTION_DAEMON=1）：查询端自动拉起 jccperception.exe（日志 started pid）；
     daemon PID ≠ jcc PID 且健康校验 appDataHash 一致；mock 请求收到 <perception> 必达事件；
     台账记录 daemon.watches_active met / watch-triggered。
  4. parent-off（JCC_PERCEPTION=0，子开关保持 1）：不创建感知 Session、不拉起 daemon、不新增台账。
  5. degrade：JCC_PERCEPTION_DAEMON_URL 指向不可达端点时显式 [降级] 感知源 daemon，查询仍正常结束。
  6. 清理：watch remove 立即移除；短 TTL 到期自动清理；最后结束本轮隔离 daemon。

用法:
  python non_deliverables_tools/scripts/Verify-PerceptionDaemonFlow.py --workdir .xxx/e2e/perception-daemon-<ts>
"""

from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_JCC = REPO_ROOT / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"
DEFAULT_DAEMON = REPO_ROOT / "artifacts" / "bin" / "PerceptionDaemon" / "Debug" / "net10.0" / "jccperception.exe"
DECISION_PREFIX = "PERCEPTION_DECISION:"
WATCH_ID_RE = re.compile(r"watch-\d+")
DAEMON_PID_RE = re.compile(r"\[PERCEPTION-DAEMON\] (?:started|snapshot) pid=(\d+)")


class _State:
    def __init__(self) -> None:
        self.requests: list[dict] = []
        self.lock = threading.Lock()

    def reset(self) -> None:
        with self.lock:
            self.requests = []


STATE = _State()


def _sse_chunk(payload: dict) -> bytes:
    return f"data: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")


def _build_stream(content: str) -> bytes:
    chunks: list[bytes] = []
    for index in range(0, len(content), 7):
        part = content[index:index + 7]
        chunks.append(_sse_chunk({"id": "chatcmpl-pd", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {"role": "assistant", "content": part}, "finish_reason": None}]}))
    chunks.append(_sse_chunk({"id": "chatcmpl-pd", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {}, "finish_reason": "stop"}]}))
    chunks.append(b"data: [DONE]\n\n")
    return b"".join(chunks)


class _ChatHandler(BaseHTTPRequestHandler):
    def do_POST(self) -> None:  # noqa: N802
        length = int(self.headers.get("Content-Length", "0") or "0")
        raw = self.rfile.read(length) if length > 0 else b"{}"
        try:
            body = json.loads(raw.decode("utf-8", errors="replace"))
        except json.JSONDecodeError:
            body = {"_raw": raw.decode("utf-8", errors="replace")}
        with STATE.lock:
            STATE.requests.append(body)
        stream = _build_stream("已确认当前感知状态。")
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream; charset=utf-8")
        self.send_header("Cache-Control", "no-cache")
        self.send_header("Content-Length", str(len(stream)))
        self.end_headers()
        self.wfile.write(stream)

    def do_GET(self) -> None:  # noqa: N802
        body = b'{"object":"list","data":[]}'
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, format: str, *args: object) -> None:  # noqa: A002
        return


def _fnv1a(value: str) -> int:
    normalized = value.strip().rstrip("\\/").replace("\\", "/").lower()
    h = 2166136261
    for ch in normalized:
        h ^= ord(ch)
        h = (h * 16777619) & 0xFFFFFFFF
    return h


def _appdata_hash(app_data: Path) -> str:
    return f"{_fnv1a(str(app_data)):08x}"


def _daemon_port(app_data: Path) -> int:
    return 43000 + (_fnv1a(str(app_data)) % 4000)


def _http_get(url: str, timeout: float = 1.0) -> tuple[int, str]:
    try:
        with urllib.request.urlopen(url, timeout=timeout) as response:
            return response.status, response.read().decode("utf-8", errors="replace")
    except Exception as ex:  # noqa: BLE001
        return 0, f"{type(ex).__name__}: {ex}"


def _health(app_data: Path) -> dict | None:
    status, body = _http_get(f"http://localhost:{_daemon_port(app_data)}/health")
    if status != 200:
        return None
    try:
        data = json.loads(body)
    except json.JSONDecodeError:
        return None
    if data.get("status") != "ok" or data.get("appDataHash") != _appdata_hash(app_data):
        return None
    return data


def _kill_pid(pid: int) -> None:
    subprocess.run(["taskkill", "/PID", str(pid), "/F"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False)
    deadline = time.time() + 3.0
    while time.time() < deadline:
        if _health_for_pid_gone(pid):
            return
        time.sleep(0.1)


def _health_for_pid_gone(pid: int) -> bool:
    # 仅用于等待 taskkill 生效；不依赖 appdata 端口。
    out = subprocess.run(["tasklist", "/FI", f"PID eq {pid}", "/NH"], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True, encoding="utf-8", errors="replace")
    return str(pid) not in (out.stdout or "")


def _base_env(app_data: Path, endpoint: str) -> dict[str, str]:
    env = os.environ.copy()
    for key in (
        "JCC_MODEL_ID", "JCC_MODEL", "JCC_PROVIDER",
        "JCC_PERCEPTION", "JCC_SITUATION_PERCEPTION", "JCC_BACKGROUND_PERCEPTION",
        "JCC_PERCEPTION_RECOMMENDATIONS", "JCC_PERCEPTION_LEDGER", "JCC_PERCEPTION_EXPERIMENTS",
        "JCC_ENVIRONMENT_INBOX", "JCC_LONG_TASK_PUMP", "JCC_TOOL_WATCHDOG", "JCC_PERCEPTION_DAEMON",
        "JCC_PERCEPTION_DAEMON_URL",
    ):
        env.pop(key, None)
    env.update({
        "JCC_APP_DATA_FOLDER": str(app_data),
        "JCC_ENDPOINT": endpoint,
        "JCC_VENDOR": "deepseek",
        "JCC_DEBUGLOG": "1",
        "JCC_DTOT": "0",
        "DEEPSEEK_API_KEY": "daemon-e2e-key",
        "OPENAI_API_KEY": "daemon-e2e-key",
        "JCC_PERCEPTION": "1",
        "JCC_PERCEPTION_RECOMMENDATIONS": "1",
        "JCC_PERCEPTION_LEDGER": "1",
        "JCC_PERCEPTION_EXPERIMENTS": "1",
        "JCC_PARAM_RUNTIME_EVENTS_BOOTSTRAP_PROBE_TIMEOUT_MS": "15000",
    })
    return env


def _parse_json_output(output: str) -> dict:
    for line in reversed((output or "").splitlines()):
        line = line.strip()
        if not line.startswith("{"):
            continue
        try:
            data = json.loads(line)
            if isinstance(data, dict):
                return data
        except json.JSONDecodeError:
            continue
    return {}


def _run_cli(jcc: Path, args: list[str], env: dict[str, str], cwd: Path, timeout: int) -> tuple[int, str]:
    proc = subprocess.run([str(jcc), *args], cwd=str(cwd), env=env, stdin=subprocess.DEVNULL,
                          stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True,
                          encoding="utf-8", errors="replace", timeout=timeout)
    return proc.returncode, proc.stdout or ""


def _run_jcc(jcc: Path, prompt: str, env: dict[str, str], cwd: Path, log_path: Path, timeout: int) -> dict:
    STATE.reset()
    started = time.time()
    proc = subprocess.Popen([str(jcc), "-p", prompt], cwd=str(cwd), env=env, stdin=subprocess.DEVNULL,
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True,
                            encoding="utf-8", errors="replace")
    try:
        out, _ = proc.communicate(timeout=timeout)
    except subprocess.TimeoutExpired:
        proc.kill()
        out, _ = proc.communicate()
    log_path.write_text(f"# elapsed={time.time() - started:.2f}s exit={proc.returncode} pid={proc.pid}\n{out or ''}", encoding="utf-8")
    with STATE.lock:
        requests = list(STATE.requests)
    return {"code": proc.returncode, "pid": proc.pid, "out": out or "", "requests": requests,
            "visible_text": _non_system_messages_text(requests), "all_text": _all_messages_text(requests)}


def _all_messages_text(requests: list[dict]) -> str:
    parts: list[str] = []
    for request in requests:
        for message in request.get("messages", []) or []:
            if isinstance(message, dict):
                content = message.get("content") or ""
                parts.append(content if isinstance(content, str) else json.dumps(content, ensure_ascii=False))
    return "\n".join(parts)


def _non_system_messages_text(requests: list[dict]) -> str:
    parts: list[str] = []
    for request in requests:
        for message in request.get("messages", []) or []:
            if not isinstance(message, dict) or message.get("role") == "system":
                continue
            content = message.get("content") or ""
            parts.append(content if isinstance(content, str) else json.dumps(content, ensure_ascii=False))
    return "\n".join(parts)


def _ledger_entries(app_data: Path) -> list[dict]:
    root = app_data / "perception" / "ledger"
    entries: list[dict] = []
    if not root.exists():
        return entries
    for file in sorted(root.rglob("*.jsonl")):
        for line in file.read_text(encoding="utf-8", errors="replace").splitlines():
            line = line.strip()
            if not line:
                continue
            try:
                item = json.loads(line)
                if isinstance(item, dict):
                    item["_file"] = str(file.relative_to(root))
                    entries.append(item)
            except json.JSONDecodeError:
                continue
    return entries


def _providers_segment(output: str) -> str:
    return output.split("providers=[", 1)[-1].split("]", 1)[0] if "providers=[" in output else ""


def _wait_watch_status(jcc: Path, env: dict[str, str], cwd: Path, workdir: Path, watch_id: str, target_status: str, timeout: float = 8.0) -> dict | None:
    deadline = time.time() + timeout
    last: dict | None = None
    while time.time() < deadline:
        code, out = _run_cli(jcc, ["perception", "watch", "list", "--session", "*"], env, cwd, 20)
        if code == 0:
            data = _parse_json_output(out)
            watches = data.get("watches") or []
            last = next((w for w in watches if w.get("watchId") == watch_id), None)
            if last and last.get("status") == target_status:
                return last
        time.sleep(0.2)
    (workdir / "wait-last-list.json").write_text(json.dumps(last, ensure_ascii=False, indent=2), encoding="utf-8")
    return last


def main() -> int:
    parser = argparse.ArgumentParser(description="ADR 0244 感知独立进程真机验收")
    parser.add_argument("--jcc", default=str(DEFAULT_JCC), help="jcc.exe 绝对路径")
    parser.add_argument("--daemon", default="", help="jccperception.exe 绝对路径（默认取 jcc 同目录或 artifacts）")
    parser.add_argument("--workdir", default="", help="证据目录（默认 .xxx/e2e/perception-daemon-<ts>）")
    parser.add_argument("--timeout", type=int, default=120, help="单次 jcc 超时秒数")
    args = parser.parse_args()

    jcc = Path(args.jcc).resolve()
    daemon = Path(args.daemon).resolve() if args.daemon else (jcc.parent / "jccperception.exe" if os.name == "nt" else jcc.parent / "jccperception")
    if not jcc.exists():
        print(f"[FAIL] 找不到 jcc: {jcc}")
        return 1
    if not daemon.exists():
        print(f"[FAIL] 找不到 jccperception: {daemon}")
        return 1
    workdir = Path(args.workdir).resolve() if args.workdir else REPO_ROOT / ".xxx" / "e2e" / f"perception-daemon-{time.strftime('%Y%m%d-%H%M%S')}"
    workdir.mkdir(parents=True, exist_ok=True)
    app_data = workdir / "appdata"
    app_data.mkdir(parents=True, exist_ok=True)
    flag = workdir / "done.flag"
    flag.write_text("ready\n", encoding="utf-8")
    print(f"[INFO] workdir={workdir}")
    print(f"[INFO] jcc={jcc}")
    print(f"[INFO] daemon={daemon}")
    daemon_port = _daemon_port(app_data)
    daemon_hash = _appdata_hash(app_data)
    print(f"[INFO] appdata_hash={daemon_hash} daemon_port={daemon_port}")

    server = ThreadingHTTPServer(("127.0.0.1", 0), _ChatHandler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    endpoint = f"http://127.0.0.1:{server.server_address[1]}"
    print(f"[INFO] mock endpoint={endpoint}")
    failures: list[str] = []

    def check(name: str, condition: bool, detail: str = "") -> None:
        print(f"[{'OK' if condition else 'FAIL'}] {name}" + ("" if condition else f" :: {detail}"))
        if not condition:
            failures.append(name)

    prompt = "验收感知独立进程：请汇报你观察到的状态"
    daemon_pid: int | None = None
    watch_id = ""
    try:
        # --- 1) CLI 自动拉起 + 投递全局 watch + armed → triggered ---
        cli_env = _base_env(app_data, endpoint)
        code, status_out = _run_cli(jcc, ["perception", "daemon", "status"], cli_env, workdir, 30)
        (workdir / "cli-daemon-status.json").write_text(status_out, encoding="utf-8")
        health1 = _health(app_data)
        check("prep: CLI 自动拉起 daemon 且健康返回 appDataHash 一致",
              code == 0 and health1 is not None and health1.get("appDataHash") == daemon_hash, status_out[-800:])
        code, add_out = _run_cli(jcc, ["perception", "watch", "add", "--kind", "file_exists", "--target", str(flag),
                                       "--subject", "等待 e2e 标记出现", "--session", "*", "--interval-ms", "500", "--ttl-ms", "60000"],
                                 cli_env, workdir, 30)
        (workdir / "cli-watch-add.json").write_text(add_out, encoding="utf-8")
        watch_id = (_parse_json_output(add_out).get("watch") or {}).get("watchId", "")
        check("prep: watch add 成功返回 watchId/armed",
              code == 0 and bool(watch_id) and _parse_json_output(add_out).get("watch", {}).get("status") == "armed", add_out[-800:])
        armed = None
        if watch_id:
            armed = _wait_watch_status(jcc, cli_env, workdir, workdir, watch_id, "armed", 2.0)
        triggered = _wait_watch_status(jcc, cli_env, workdir, workdir, watch_id, "triggered", 6.0) if watch_id else None
        (workdir / "cli-watch-triggered.json").write_text(json.dumps(triggered, ensure_ascii=False, indent=2), encoding="utf-8")
        check("prep: watch 先武装后达标（armed → triggered，记录 triggeredSeq）",
              armed is not None and triggered is not None and triggered.get("status") == "triggered"
              and int(triggered.get("triggeredSeq", 0)) >= 1,
              json.dumps({"armed": armed, "triggered": triggered}, ensure_ascii=False)[:1200])
        health_before = _health(app_data)
        daemon_pid = int(health_before["pid"]) if health_before else None
        check("prep: daemon 为独立进程（PID 与 CLI 不同且健康响应含 PID）",
              health_before is not None and daemon_pid is not None and daemon_pid > 0,
              json.dumps(health_before, ensure_ascii=False))
        # 结束 daemon，保留持久化状态，验证查询端可自动拉起并恢复 triggered watch。
        if daemon_pid:
            _kill_pid(daemon_pid)
            daemon_pid = None
        check("prep: 结束 daemon 后端口不可达（状态已落盘）", _health(app_data) is None, f"port={daemon_port}")

        # --- 2) off 二值（同一输入，JCC_PERCEPTION_DAEMON=0）---
        off_env = _base_env(app_data, endpoint)
        off_env["JCC_PERCEPTION_DAEMON"] = "0"
        off = _run_jcc(jcc, prompt, off_env, workdir, workdir / "daemon-off.log", args.timeout)
        (workdir / "daemon-off.requests.jsonl").write_text("\n".join(json.dumps(r, ensure_ascii=False) for r in off["requests"]), encoding="utf-8")
        off_ledger = _ledger_entries(app_data)
        (workdir / "daemon-off.ledger.json").write_text(json.dumps(off_ledger, ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"[INFO] off: exit={off['code']} requests={len(off['requests'])} ledger={len(off_ledger)}")
        check("off: 进程正常结束", off["code"] == 0, off["out"][-1000:])
        check("off: provider 列表不含 daemon 且无 daemon wired 日志",
              "providers=[" in off["out"] and "daemon" not in _providers_segment(off["out"])
              and "[PERCEPTION] daemon wired" not in off["out"], off["out"][-1200:])
        check("off: 请求不含 watch 达标事件/主题",
              watch_id and watch_id not in off["all_text"] and "等待 e2e 标记出现" not in off["all_text"]
              and "感知任务已达标" not in off["all_text"], off["all_text"][-1000:])
        check("off: 台账无 daemon.watches_active 规则",
              not any(e.get("ruleId") == "daemon.watches_active" for e in off_ledger),
              json.dumps(off_ledger, ensure_ascii=False)[:1200])
        check("off: 未拉起 daemon 进程（隔离 appdata 端口不可达）", _health(app_data) is None, f"port={daemon_port}")

        # --- 3) on 二值（同一输入，JCC_PERCEPTION_DAEMON=1）---
        on_env = _base_env(app_data, endpoint)
        on_env["JCC_PERCEPTION_DAEMON"] = "1"
        ledger_before_on = len(_ledger_entries(app_data))
        on = _run_jcc(jcc, prompt, on_env, workdir, workdir / "daemon-on.log", args.timeout)
        (workdir / "daemon-on.requests.jsonl").write_text("\n".join(json.dumps(r, ensure_ascii=False) for r in on["requests"]), encoding="utf-8")
        on_ledger = _ledger_entries(app_data)
        (workdir / "daemon-on.ledger.json").write_text(json.dumps(on_ledger, ensure_ascii=False, indent=2), encoding="utf-8")
        health_on = _health(app_data)
        started_match = re.search(r"\[PERCEPTION-DAEMON\] started pid=(\d+)", on["out"])
        snapshot_match = re.search(r"\[PERCEPTION-DAEMON\] snapshot pid=(\d+) handles=(\d+) events=(\d+)", on["out"])
        print(f"[INFO] on: exit={on['code']} jcc_pid={on['pid']} requests={len(on['requests'])} ledger={len(on_ledger)}")
        check("on: 进程正常结束", on["code"] == 0, on["out"][-1000:])
        check("on: provider 列表含 daemon 且日志 daemon wired available=True",
              "providers=[" in on["out"] and "daemon" in _providers_segment(on["out"])
              and "[PERCEPTION] daemon wired" in on["out"] and "available=True" in on["out"], on["out"][-1400:])
        check("on: 查询端自动拉起 jccperception（started pid 日志）",
              started_match is not None and health_on is not None
              and int(started_match.group(1)) == int(health_on.get("pid", -1)), on["out"][-1400:])
        check("on: daemon 独立进程 PID ≠ jcc PID",
              health_on is not None and int(health_on.get("pid", -1)) > 0 and int(health_on["pid"]) != on["pid"],
              json.dumps({"jcc_pid": on["pid"], "daemon": health_on}, ensure_ascii=False))
        check("on: 快照读取到 1 个 watch 句柄与 1 个达标事件",
              snapshot_match is not None and int(snapshot_match.group(2)) >= 1 and int(snapshot_match.group(3)) >= 1,
              on["out"][-1400:])
        check("on: mock 请求包含 <perception> 必达事件与 watch 标记",
              "<perception>" in on["visible_text"] and f"perception-watch:{watch_id}" in on["all_text"]
              and "等待 e2e 标记出现" in on["all_text"] and "感知任务已达标" in on["all_text"],
              on["all_text"][-1400:])
        check("on: 台账记录 daemon.watches_active 评估 met/watch-triggered",
              any(e.get("type") == "evaluation" and e.get("ruleId") == "daemon.watches_active"
                  and e.get("status") == "met" and e.get("reasonCode") == "watch-triggered"
                  for e in on_ledger[ledger_before_on:]),
              json.dumps(on_ledger, ensure_ascii=False)[:1800])
        check("on: 对同一输入与 off 产生开关差异（off 无注入，on 注入）",
              ("感知任务已达标" in on["all_text"]) and ("感知任务已达标" not in off["all_text"]),
              "on/off requests should differ on daemon watch event")
        evidence = {
            "jcc_pid": on["pid"],
            "daemon_pid": health_on.get("pid") if health_on else None,
            "daemon_health": health_on,
            "watch_id": watch_id,
            "appdata_hash": daemon_hash,
            "daemon_port": daemon_port,
        }
        (workdir / "independent-process-evidence.json").write_text(json.dumps(evidence, ensure_ascii=False, indent=2), encoding="utf-8")
        daemon_pid = int(health_on["pid"]) if health_on else None

        # --- 4) parent-off（JCC_PERCEPTION=0，子开关保持 1）---
        if daemon_pid:
            _kill_pid(daemon_pid)
            daemon_pid = None
        ledger_before_parent = len(_ledger_entries(app_data))
        parent_env = _base_env(app_data, endpoint)
        parent_env["JCC_PERCEPTION"] = "0"
        parent_env["JCC_PERCEPTION_DAEMON"] = "1"
        parent_off = _run_jcc(jcc, prompt, parent_env, workdir, workdir / "daemon-parent-off.log", args.timeout)
        parent_ledger = _ledger_entries(app_data)
        print(f"[INFO] parent-off: exit={parent_off['code']} requests={len(parent_off['requests'])}")
        check("parent-off: 进程正常结束且总开关关闭日志存在",
              parent_off["code"] == 0 and "[PERCEPTION] disabled by JCC_PERCEPTION" in parent_off["out"], parent_off["out"][-1000:])
        check("parent-off: 未创建感知 Session、无 daemon wired 日志",
              "providers=[" not in parent_off["out"] and "[PERCEPTION] daemon wired" not in parent_off["out"],
              parent_off["out"][-1000:])
        check("parent-off: 不拉起 daemon、请求不含 watch 事件、台账不新增",
              _health(app_data) is None and watch_id not in parent_off["all_text"]
              and len(parent_ledger) == ledger_before_parent,
              json.dumps({"port": daemon_port, "ledger_before": ledger_before_parent, "ledger_after": len(parent_ledger)}, ensure_ascii=False))

        # --- 5) degrade（显式不可达端点，慢源降级不阻塞查询）---
        degrade_env = _base_env(app_data, endpoint)
        degrade_env["JCC_PERCEPTION_DAEMON"] = "1"
        degrade_env["JCC_PERCEPTION_DAEMON_URL"] = "http://localhost:9"
        degrade = _run_jcc(jcc, prompt, degrade_env, workdir, workdir / "daemon-degrade.log", args.timeout)
        (workdir / "daemon-degrade.requests.jsonl").write_text("\n".join(json.dumps(r, ensure_ascii=False) for r in degrade["requests"]), encoding="utf-8")
        print(f"[INFO] degrade: exit={degrade['code']} requests={len(degrade['requests'])}")
        check("degrade: 不可达端点不阻塞查询（exit=0，模型请求照常完成）",
              degrade["code"] == 0 and len(degrade["requests"]) >= 1, degrade["out"][-1000:])
        check("degrade: provider 仍装配但源显式 [降级] 感知源 daemon",
              "[PERCEPTION] daemon wired endpoint=http://localhost:9 available=True detail=env-override" in degrade["out"]
              and "[降级] 感知源 daemon" in degrade["visible_text"],
              json.dumps({"log": degrade["out"][-1000:], "visible": degrade["visible_text"][-800:]}, ensure_ascii=False))

        # --- 6) 清理：watch remove + TTL 到期自动清理 ---
        cli_env2 = _base_env(app_data, endpoint)
        code, rm_out = _run_cli(jcc, ["perception", "watch", "remove", "--id", watch_id], cli_env2, workdir, 30)
        (workdir / "cli-watch-remove.json").write_text(rm_out, encoding="utf-8")
        check("cleanup: watch remove 返回 removed=true", code == 0 and _parse_json_output(rm_out).get("removed") is True, rm_out[-800:])
        health_after_remove = _health(app_data)
        daemon_pid = int(health_after_remove["pid"]) if health_after_remove else daemon_pid
        code, list_out = _run_cli(jcc, ["perception", "watch", "list", "--session", "*"], cli_env2, workdir, 30)
        check("cleanup: 移除后 watch 列表为空", code == 0 and _parse_json_output(list_out).get("watches") == [], list_out[-800:])

        missing = workdir / "never-appears.flag"
        code, ttl_add = _run_cli(jcc, ["perception", "watch", "add", "--kind", "file_exists", "--target", str(missing),
                                       "--subject", "TTL 过期清理", "--session", "*", "--interval-ms", "500", "--ttl-ms", "600"],
                                 cli_env2, workdir, 30)
        (workdir / "cli-watch-ttl-add.json").write_text(ttl_add, encoding="utf-8")
        ttl_id = (_parse_json_output(ttl_add).get("watch") or {}).get("watchId", "")
        time.sleep(1.4)
        code, list_after_ttl = _run_cli(jcc, ["perception", "watch", "list", "--session", "*"], cli_env2, workdir, 30)
        (workdir / "cli-watch-ttl-list.json").write_text(list_after_ttl, encoding="utf-8")
        remaining = _parse_json_output(list_after_ttl).get("watches") or []
        check("cleanup: 短 TTL watch 到期自动清理（列表不再包含）",
              code == 0 and bool(ttl_id) and not any(w.get("watchId") == ttl_id for w in remaining),
              json.dumps({"ttl_add": ttl_add[-500:], "list": list_after_ttl[-800:]}, ensure_ascii=False))
    finally:
        server.shutdown()
        server.server_close()
        health_final = _health(app_data)
        final_pid = int(health_final["pid"]) if health_final else daemon_pid
        if final_pid:
            _kill_pid(final_pid)

    if failures:
        print(f"[FAIL] 感知独立进程真机验收失败 {len(failures)} 项: {failures}")
        return 1
    print("[OK] 感知独立进程（自动拉起/独立 PID/二值开关/必达注入/降级/清理）真机验收通过")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
