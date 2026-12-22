#!/usr/bin/env python3
"""DSG078 §9 万物皆后台感知真机验收（本地 SSE mock + 真实 jcc.exe）。

验证（同一输入按 关闭 → 开启 → 父开关关闭 三场景逐项打勾）：
  1. 关闭（JCC_BACKGROUND_PERCEPTION=0）：工厂仍创建 Session，但 provider 列表不含 background，
     无 background wired / 无推荐卡 / 无 background 规则台账；
  2. 开启（默认/显式开）：感知工厂日志出现 background provider 且显式 wired digest=True；
     mock 模型发起真实后台任务（powershell 慢命令）→ 下一轮请求收到
     background.tasks_active 推荐卡（background_inspect/wait/continue）或带查看入口的后台句柄；
     模型回填 PERCEPTION_DECISION 并调用 tool_task_list → 台账记录 evaluation/delivered/decision/execution；
  3. 父开关关闭（JCC_PERCEPTION=0，子开关 JCC_BACKGROUND_PERCEPTION=1 保持开启）：
     启动诊断 recommendations/ledger/experiments 全部级联为 False；不创建感知 Session、不注入、不写任何台账。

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
    if scenario != "on":
        return "后台任务已启动，本次关闭感知验证。", None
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
    for key in (
        "JCC_MODEL_ID", "JCC_MODEL", "JCC_PROVIDER",
        "JCC_PERCEPTION", "JCC_SITUATION_PERCEPTION", "JCC_BACKGROUND_PERCEPTION",
        "JCC_PERCEPTION_RECOMMENDATIONS", "JCC_PERCEPTION_LEDGER", "JCC_PERCEPTION_EXPERIMENTS",
        "JCC_ENVIRONMENT_INBOX", "JCC_LONG_TASK_PUMP", "JCC_TOOL_WATCHDOG", "JCC_PERCEPTION_DAEMON",
    ):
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
        "JCC_PERCEPTION_EXPERIMENTS": "1",
        "JCC_PERCEPTION_DAEMON": "0",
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

    prompt = "验收后台任务感知：请启动后台任务并汇报状态"

    def providers_segment(output: str) -> str:
        return output.split("providers=[", 1)[-1].split("]", 1)[0] if "providers=[" in output else ""

    def run_case(name: str, scenario: str, overrides: dict[str, str]) -> dict:
        STATE.reset(scenario)
        app_data = workdir / f"appdata-{name}"
        env = _base_env(app_data, endpoint)
        env.update(overrides)
        code, out = _run_jcc(jcc, ["-p", prompt], env, fixture, workdir / f"background-{name}.log", args.timeout)
        requests = list(STATE.requests)
        (workdir / f"background-{name}.requests.jsonl").write_text(
            "\n".join(json.dumps(r, ensure_ascii=False) for r in requests), encoding="utf-8")
        entries = _ledger_entries(app_data)
        (workdir / f"background-{name}.ledger.json").write_text(
            json.dumps(entries, ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"[INFO] {name}: exit={code} requests={len(requests)} ledger_entries={len(entries)}")
        return {
            "code": code,
            "out": out,
            "requests": requests,
            "entries": entries,
            "text": _all_messages_text(requests),
            "visible_text": _non_system_messages_text(requests),
            "app_data": app_data,
        }

    try:
        # --- 1) 关闭子开关（同一输入，先关）---
        off = run_case("off", "off", {"JCC_BACKGROUND_PERCEPTION": "0"})
        check("off: 进程正常结束", off["code"] == 0, off["out"][-1000:])
        check("off: 感知工厂仍创建 Session 但 provider 列表不含 background",
              "providers=[" in off["out"] and "background" not in providers_segment(off["out"]), off["out"][-1000:])
        check("off: 未装配 background 源", "[PERCEPTION] background wired" not in off["out"], off["out"][-1000:])
        check("off: 不注入 background.tasks_active 推荐卡",
              "rec-bg-active-" not in off["text"] and "background.tasks_active" not in off["text"], off["text"][-1000:])
        check("off: 不写 background 规则台账",
              not any(str(e.get("ruleId", "")).startswith("background.") for e in off["entries"]),
              json.dumps(off["entries"], ensure_ascii=False)[:1200])

        # --- 2) 开启（同一输入，再开）---
        on = run_case("on", "on", {})
        check("on: 进程正常结束", on["code"] == 0, on["out"][-1000:])
        check("on: 感知工厂日志含 background provider",
              "providers=[" in on["out"] and "background" in providers_segment(on["out"]), on["out"][-1000:])
        check("on: 工厂显式装配 background 且 digest=True",
              "[PERCEPTION] background wired digest=True" in on["out"], on["out"][-1000:])
        check("on: 后台源仅由 background provider 独占（di-sources 过滤）",
              "di-sources skipped=1 background source(s) owned by background provider" in on["out"], on["out"][-1200:])
        check("on: 模型收到 background.tasks_active 推荐卡与选项",
              "background.tasks_active" in on["text"] and "rec-bg-active-" in on["text"]
              and "background_inspect" in on["text"] and "background_wait" in on["text"]
              and "background_continue" in on["text"], on["text"][-1200:])
        check("on: 推荐卡带主动查看入口", "主动查看入口" in on["text"] or "查看：" in on["text"], on["text"][-1200:])
        check("on: 非系统消息收到 <perception> 片段", "<perception>" in on["visible_text"], on["visible_text"][-800:])
        check("on: 用户可见输出不含 PERCEPTION_DECISION 协议行", DECISION_PREFIX not in on["out"], on["out"][-500:])
        check("on: 台账记录 background.tasks_active 评估 met",
              any(e.get("type") == "evaluation" and e.get("ruleId") == "background.tasks_active" and e.get("status") == "met" for e in on["entries"]),
              json.dumps(on["entries"], ensure_ascii=False)[:1600])
        check("on: 台账记录推荐投递/选择 background_inspect/执行 succeeded",
              any(e.get("type") == "delivered" and str(e.get("recommendationId", "")).startswith("rec-bg-active-") and e.get("delivered") is True for e in on["entries"])
              and any(e.get("type") == "decision" and e.get("optionId") == "background_inspect" and e.get("status") == "chosen" for e in on["entries"])
              and any(e.get("type") == "execution" and e.get("optionId") == "background_inspect" and e.get("status") == "succeeded" for e in on["entries"]),
              json.dumps(on["entries"], ensure_ascii=False)[:2000])

        # --- 3) 父开关关闭（子开关保持开启，验证级联）---
        parent_off = run_case("parent-off", "parent-off",
                              {"JCC_PERCEPTION": "0", "JCC_BACKGROUND_PERCEPTION": "1"})
        check("parent-off: 进程正常结束", parent_off["code"] == 0, parent_off["out"][-1000:])
        check("parent-off: 总开关关闭日志存在",
              "[PERCEPTION] disabled by JCC_PERCEPTION" in parent_off["out"], parent_off["out"][-1000:])
        check("parent-off: 子开关保持 1 时启动诊断全部级联为 False",
              "recommendations=False ledger=False experiments=False" in parent_off["out"], parent_off["out"][-1200:])
        check("parent-off: 未创建感知 Session（无 provider 会话日志与 background wired）",
              "providers=[" not in parent_off["out"] and "[PERCEPTION] background wired" not in parent_off["out"],
              parent_off["out"][-1000:])
        check("parent-off: 非系统消息不含感知片段与后台推荐",
              "<perception>" not in parent_off["visible_text"]
              and "rec-bg-active-" not in parent_off["text"]
              and "background.tasks_active" not in parent_off["text"],
              parent_off["visible_text"][-800:])
        check("parent-off: 不写任何感知台账",
              not parent_off["entries"] and not (parent_off["app_data"] / "perception" / "ledger").exists(),
              json.dumps(parent_off["entries"], ensure_ascii=False)[:1200])
    finally:
        server.shutdown()
        server.server_close()

    if failures:
        print(f"[FAIL] 后台任务感知真机验收失败 {len(failures)} 项: {failures}")
        return 1
    print("[OK] 后台任务感知（主动查看 + 被动投影 + 子/父开关二值）真机验收通过")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())