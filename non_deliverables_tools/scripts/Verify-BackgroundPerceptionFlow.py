#!/usr/bin/env python3
"""DSG078 §9 万物皆后台感知真机验收（本地 SSE mock + 真实 jcc.exe）。

验证：
  1. 感知工厂日志出现 background provider 且显式 wired digest=True；
  2. mock 模型发起真实后台任务（powershell 慢命令）→ 下一轮模型请求收到
     background.tasks_active 推荐卡（background_inspect/wait/continue）或带查看入口的后台句柄；
  3. 模型回填 PERCEPTION_DECISION 并调用 tool_task_list → 台账记录 evaluation/delivered/decision/execution；
  4. JCC_BACKGROUND_PERCEPTION=0 时工厂不装配 background provider，不注入后台推荐卡/台账。

用法:
  python non_deliverables_tools/scripts/Verify-BackgroundPerceptionFlow.py --workdir .xxx/e2e/background-flow-<ts>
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
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_JCC = REPO_ROOT / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"
BG_REC_RE = re.compile(r"推荐ID:\s*(rec-bg-active-[0-9a-f]+)")
DECISION_PREFIX = "PERCEPTION_DECISION:"


class _State:
    def __init__(self) -> None:
        self.scenario = "on"
        self.endpoint = ""
        self.requests: list[dict] = []
        self.lock = threading.Lock()

    def reset(self, scenario: str) -> None:
        with self.lock:
            self.scenario = scenario
            self.requests = []


STATE = _State()


def _find_bg_rec_id(body: dict) -> str:
    for message in reversed(body.get("messages", []) or []):
        if not isinstance(message, dict):
            continue
        content = message.get("content") or ""
        if not isinstance(content, str):
            content = json.dumps(content, ensure_ascii=False)
        matches = BG_REC_RE.findall(content)
        if matches:
            return matches[-1]
    return ""


def _sse_chunk(payload: dict) -> bytes:
    return f"data: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")


def _build_stream(content: str, tool: dict | None) -> bytes:
    chunks: list[bytes] = []
    for index in range(0, len(content), 7):
        part = content[index:index + 7]
        chunks.append(_sse_chunk({"id": "chatcmpl-bg", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {"role": "assistant", "content": part}, "finish_reason": None}]}))
    if tool:
        chunks.append(_sse_chunk({"id": "chatcmpl-bg", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {"tool_calls": [{"index": 0, "id": tool["id"], "type": "function", "function": {"name": tool["name"], "arguments": ""}}]}, "finish_reason": None}]}))
        chunks.append(_sse_chunk({"id": "chatcmpl-bg", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {"tool_calls": [{"index": 0, "function": {"arguments": tool["arguments"]}}]}, "finish_reason": None}]}))
        finish = "tool_calls"
    else:
        finish = "stop"
    chunks.append(_sse_chunk({"id": "chatcmpl-bg", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {}, "finish_reason": finish}]}))
    chunks.append(b"data: [DONE]\n\n")
    return b"".join(chunks)


def _build_turn(scenario: str, index: int, body: dict) -> tuple[str, dict | None]:
    if index == 0:
        slow_url = f"{STATE.endpoint}/slow"
        return "先启动一个后台任务。", {
            "id": "call_bg_slow",
            "name": "web_to_markdown",
            "arguments": json.dumps({"url": slow_url, "max_length": 1000}, ensure_ascii=False),
        }
    if scenario == "off":
        return "后台任务已启动，本次关闭后台感知验证。", None
    rec_id = _find_bg_rec_id(body)
    if index == 1 and rec_id:
        return (
            f"收到后台任务推荐，选择主动查看。\n{DECISION_PREFIX} rec={rec_id}; choice=background_inspect; note=e2e",
            {"id": "call_bg_list", "name": "tool_task_list", "arguments": "{}"},
        )
    return "已查看后台任务，继续处理。", None


class _ChatHandler(BaseHTTPRequestHandler):
    def do_POST(self) -> None:  # noqa: N802
        length = int(self.headers.get("Content-Length", "0") or "0")
        raw = self.rfile.read(length) if length > 0 else b"{}"
        try:
            body = json.loads(raw.decode("utf-8", errors="replace"))
        except json.JSONDecodeError:
            body = {"_raw": raw.decode("utf-8", errors="replace")}
        with STATE.lock:
            scenario = STATE.scenario
            index = len(STATE.requests)
            STATE.requests.append(body)
        content, tool = _build_turn(scenario, index, body)
        stream = _build_stream(content, tool)
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream; charset=utf-8")
        self.send_header("Cache-Control", "no-cache")
        self.send_header("Content-Length", str(len(stream)))
        self.end_headers()
        self.wfile.write(stream)

    def do_GET(self) -> None:  # noqa: N802
        if self.path.startswith("/slow"):
            time.sleep(20)
            body = b"slow background fetch result"
            self.send_response(200)
            self.send_header("Content-Type", "text/plain; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)
            return
        body = b'{"object":"list","data":[]}'
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, format: str, *args: object) -> None:  # noqa: A002
        return


def _git(cwd: Path, *args: str) -> None:
    proc = subprocess.run(["git", *args], cwd=str(cwd), stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8", errors="replace")
    if proc.returncode != 0:
        raise RuntimeError(f"git {' '.join(args)} failed: {proc.stderr}")


def _create_fixture(root: Path) -> Path:
    fixture = root / "fixture-bg"
    fixture.mkdir(parents=True, exist_ok=True)
    _git(fixture, "init", "-b", "main")
    _git(fixture, "config", "user.email", "e2e@example.com")
    _git(fixture, "config", "user.name", "e2e")
    (fixture / "AGENTS.md").write_text("# e2e background fixture\n只读验收，不做额外修改。\n", encoding="utf-8")
    (fixture / "README.md").write_text("# background perception e2e\n", encoding="utf-8")
    _git(fixture, "add", ".")
    _git(fixture, "commit", "-m", "base")
    return fixture


def _base_env(app_data: Path, endpoint: str) -> dict[str, str]:
    env = os.environ.copy()
    for key in ("JCC_MODEL_ID", "JCC_MODEL", "JCC_PROVIDER", "JCC_BACKGROUND_PERCEPTION", "JCC_PERCEPTION_RECOMMENDATIONS"):
        env.pop(key, None)
    env.update({
        "JCC_APP_DATA_FOLDER": str(app_data),
        "JCC_ENDPOINT": endpoint,
        "JCC_VENDOR": "deepseek",
        "JCC_DEBUGLOG": "1",
        "JCC_DTOT": "0",
        "DEEPSEEK_API_KEY": "background-e2e-key",
        "OPENAI_API_KEY": "background-e2e-key",
        "JCC_PERCEPTION": "1",
        "JCC_PERCEPTION_RECOMMENDATIONS": "1",
        "JCC_PERCEPTION_LEDGER": "1",
        "JCC_PARAM_RUNTIME_EVENTS_BOOTSTRAP_PROBE_TIMEOUT_MS": "15000",
    })
    return env


def _run_jcc(jcc: Path, args: list[str], env: dict[str, str], cwd: Path, log_path: Path, timeout: int) -> tuple[int, str]:
    started = time.time()
    proc = subprocess.run([str(jcc), *args], cwd=str(cwd), env=env, stdin=subprocess.DEVNULL,
                          stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True,
                          encoding="utf-8", errors="replace", timeout=timeout)
    output = proc.stdout or ""
    log_path.write_text(f"# elapsed={time.time() - started:.2f}s exit={proc.returncode}\n{output}", encoding="utf-8")
    return proc.returncode, output


def _all_messages_text(requests: list[dict]) -> str:
    parts: list[str] = []
    for request in requests:
        for message in request.get("messages", []) or []:
            if isinstance(message, dict):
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


def main() -> int:
    parser = argparse.ArgumentParser(description="DSG078 §9 万物皆后台感知真机验收")
    parser.add_argument("--jcc", default=str(DEFAULT_JCC), help="jcc.exe 绝对路径")
    parser.add_argument("--workdir", default="", help="证据目录（默认 .xxx/e2e/background-flow-<ts>）")
    parser.add_argument("--timeout", type=int, default=180, help="单次 jcc 超时秒数")
    args = parser.parse_args()

    jcc = Path(args.jcc).resolve()
    if not jcc.exists():
        print(f"[FAIL] 找不到 jcc: {jcc}")
        return 1
    workdir = Path(args.workdir).resolve() if args.workdir else REPO_ROOT / ".xxx" / "e2e" / f"background-flow-{time.strftime('%Y%m%d-%H%M%S')}"
    workdir.mkdir(parents=True, exist_ok=True)
    fixture = _create_fixture(workdir)
    print(f"[INFO] workdir={workdir}")
    print(f"[INFO] fixture={fixture}")

    server = ThreadingHTTPServer(("127.0.0.1", 0), _ChatHandler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    endpoint = f"http://127.0.0.1:{server.server_address[1]}"
    STATE.endpoint = endpoint
    print(f"[INFO] mock endpoint={endpoint}")
    failures: list[str] = []

    def check(name: str, condition: bool, detail: str = "") -> None:
        print(f"[{'OK' if condition else 'FAIL'}] {name}" + ("" if condition else f" :: {detail}"))
        if not condition:
            failures.append(name)

    try:
        # --- 开启后台感知 ---
        STATE.reset("on")
        app_data = workdir / "appdata-on"
        env = _base_env(app_data, endpoint)
        code, out = _run_jcc(jcc, ["-p", "验收后台任务感知"], env, fixture, workdir / "background-on.log", args.timeout)
        requests = list(STATE.requests)
        (workdir / "background-on.requests.jsonl").write_text("\n".join(json.dumps(r, ensure_ascii=False) for r in requests), encoding="utf-8")
        entries = _ledger_entries(app_data)
        (workdir / "background-on.ledger.json").write_text(json.dumps(entries, ensure_ascii=False, indent=2), encoding="utf-8")
        message_text = _all_messages_text(requests)
        print(f"[INFO] on: exit={code} requests={len(requests)} ledger_entries={len(entries)}")
        check("on: 感知工厂日志含 background provider", "providers=[" in out and "background" in out.split("providers=[", 1)[-1].split("]", 1)[0], out[-1000:])
        check("on: 工厂显式装配 background 且 digest=True", "[PERCEPTION] background wired digest=True" in out, out[-1000:])
        check("on: 后台源仅由 background provider 独占（di-sources 过滤）", "di-sources skipped=1 background source(s) owned by background provider" in out, out[-1200:])
        check("on: 模型收到 background.tasks_active 推荐卡与选项",
              "background.tasks_active" in message_text and "rec-bg-active-" in message_text
              and "background_inspect" in message_text and "background_wait" in message_text
              and "background_continue" in message_text, message_text[-1200:])
        check("on: 推荐卡带主动查看入口", "主动查看入口" in message_text or "查看：" in message_text, message_text[-1200:])
        check("on: 用户可见输出不含 PERCEPTION_DECISION 协议行", DECISION_PREFIX not in out, out[-500:])
        check("on: 台账记录 background.tasks_active 评估 met",
              any(e.get("type") == "evaluation" and e.get("ruleId") == "background.tasks_active" and e.get("status") == "met" for e in entries),
              json.dumps(entries, ensure_ascii=False)[:1600])
        check("on: 台账记录推荐投递/选择 background_inspect/执行 succeeded",
              any(e.get("type") == "delivered" and str(e.get("recommendationId", "")).startswith("rec-bg-active-") and e.get("delivered") is True for e in entries)
              and any(e.get("type") == "decision" and e.get("optionId") == "background_inspect" and e.get("status") == "chosen" for e in entries)
              and any(e.get("type") == "execution" and e.get("optionId") == "background_inspect" and e.get("status") == "succeeded" for e in entries),
              json.dumps(entries, ensure_ascii=False)[:2000])

        # --- 关闭后台感知 ---
        STATE.reset("off")
        off_data = workdir / "appdata-off"
        off_env = _base_env(off_data, endpoint)
        off_env["JCC_BACKGROUND_PERCEPTION"] = "0"
        code_off, out_off = _run_jcc(jcc, ["-p", "验收后台感知关闭"], off_env, fixture, workdir / "background-off.log", args.timeout)
        off_requests = list(STATE.requests)
        (workdir / "background-off.requests.jsonl").write_text("\n".join(json.dumps(r, ensure_ascii=False) for r in off_requests), encoding="utf-8")
        off_entries = _ledger_entries(off_data)
        (workdir / "background-off.ledger.json").write_text(json.dumps(off_entries, ensure_ascii=False, indent=2), encoding="utf-8")
        off_text = _all_messages_text(off_requests)
        print(f"[INFO] off: exit={code_off} requests={len(off_requests)} ledger_entries={len(off_entries)}")
        providers_segment = out_off.split("providers=[", 1)[-1].split("]", 1)[0] if "providers=[" in out_off else ""
        check("off: 工厂 provider 列表不含 background", "providers=[" in out_off and "background" not in providers_segment, out_off[-1000:])
        check("off: 不注入 background.tasks_active 推荐卡", "rec-bg-active-" not in off_text and "background.tasks_active" not in off_text, off_text[-1000:])
        check("off: 不写 background 规则台账", not any(str(e.get("ruleId", "")).startswith("background.") for e in off_entries), json.dumps(off_entries, ensure_ascii=False)[:1200])
    finally:
        server.shutdown()
        server.server_close()

    if failures:
        print(f"[FAIL] 后台任务感知真机验收失败 {len(failures)} 项: {failures}")
        return 1
    print("[OK] 后台任务感知（主动查看 + 被动投影）真机验收通过")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())