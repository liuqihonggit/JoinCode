#!/usr/bin/env python3
"""DSG078 感知推荐/决策/执行/实验真机验收（本地 SSE mock + 真实 jcc.exe）。

用法:
  python non_deliverables_tools/scripts/Verify-PerceptionDecisionFlow.py
  python non_deliverables_tools/scripts/Verify-PerceptionDecisionFlow.py --workdir .xxx/e2e/perception-flow-<ts>

流程（隔离 JCC_APP_DATA_FOLDER，不触碰真实会话）:
  1. 在临时目录建一个双分支重叠文件的 git fixture，触发真实 git_worktree_overlap 冲突；
  2. 用 OpenAI 兼容 SSE mock 驱动真实 jcc -p，逐场景验证:
     - chosen  : 模型收到结构化推荐卡并填 PERCEPTION_DECISION → chosen + 工具执行 succeeded；
     - ignored : 模型选择 ignore → ignored + not-executed；
     - invalid : 非法选项 → invalid，不产生 chosen；
     - silent  : 模型不决策 → 收尾 no-decision + not-executed；
     - off     : 推荐开关关闭 → 不注入推荐卡、不产生决策台账；
     - ab      : 开启实验开关，真实 jcc 多会话分流 → assignment/exposure/decision 台账与
                 `jcc perception report --experiment conflict_option_order` 同时出现 A/B 变体。
全部证据（日志、请求、台账、报表）保留在 workdir，不删除任何文件。
"""

from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_JCC = REPO_ROOT / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"
REC_ID_RE = re.compile(r"推荐ID:\s*([A-Za-z0-9_\-]+)")
DECISION_PREFIX = "PERCEPTION_DECISION:"


class _State:
    def __init__(self) -> None:
        self.scenario = "chosen"
        self.requests: list[dict] = []
        self.rec_ids: list[str] = []
        self.lock = threading.Lock()

    def reset(self, scenario: str) -> None:
        with self.lock:
            self.scenario = scenario
            self.requests = []
            self.rec_ids = []

    def next(self, body: dict) -> tuple[int, str]:
        rec_id = _find_rec_id(body)
        with self.lock:
            idx = len(self.requests)
            self.requests.append(body)
            self.rec_ids.append(rec_id)
        return idx, rec_id


STATE = _State()


def _find_rec_id(body: dict) -> str:
    for message in reversed(body.get("messages", []) or []):
        if not isinstance(message, dict):
            continue
        content = message.get("content") or ""
        if not isinstance(content, str):
            content = json.dumps(content, ensure_ascii=False)
        matches = REC_ID_RE.findall(content)
        if matches:
            return matches[-1]
    return ""


def _sse_chunk(payload: dict) -> bytes:
    return f"data: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")


def _build_stream(content: str, tool: dict | None) -> bytes:
    chunks: list[bytes] = []
    for index in range(0, len(content), 7):
        part = content[index:index + 7]
        chunks.append(_sse_chunk({"id": "chatcmpl-e2e", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {"role": "assistant", "content": part}, "finish_reason": None}]}))
    if tool:
        chunks.append(_sse_chunk({"id": "chatcmpl-e2e", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {"tool_calls": [{"index": 0, "id": tool["id"], "type": "function", "function": {"name": tool["name"], "arguments": ""}}]}, "finish_reason": None}]}))
        chunks.append(_sse_chunk({"id": "chatcmpl-e2e", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {"tool_calls": [{"index": 0, "function": {"arguments": tool["arguments"]}}]}, "finish_reason": None}]}))
        finish = "tool_calls"
    else:
        finish = "stop"
    chunks.append(_sse_chunk({"id": "chatcmpl-e2e", "object": "chat.completion.chunk", "choices": [{"index": 0, "delta": {}, "finish_reason": finish}]}))
    chunks.append(b"data: [DONE]\n\n")
    return b"".join(chunks)


def _read_tool(fixture: Path) -> dict:
    return {"id": "call_read_conflict", "name": "read", "arguments": json.dumps({"file_path": "shared.cs"}, ensure_ascii=False)}


def _build_turn(scenario: str, index: int, rec_id: str, fixture: Path) -> tuple[str, dict | None]:
    tool = _read_tool(fixture)
    if scenario == "off":
        return "普通回复，未启用推荐协议。", None
    if scenario == "silent":
        return ("收到环境信息，先直接处理。", None) if index == 0 else ("已完成。", None)
    choices = {
        "chosen": "inspect_diff",
        "ignored": "ignore",
        "invalid": "delete_everything",
        "ab": "continue_guarded",
        "host": "inspect_diff",
    }
    if index == 0:
        choice = choices.get(scenario, "inspect_diff")
        return f"我会先核对工作区冲突。\n{DECISION_PREFIX} rec={rec_id}; choice={choice}; note=e2e", tool
    return "已核对并继续处理。", None


class _ChatHandler(BaseHTTPRequestHandler):
    fixture: Path

    def do_POST(self) -> None:  # noqa: N802
        length = int(self.headers.get("Content-Length", "0") or "0")
        raw = self.rfile.read(length) if length > 0 else b"{}"
        try:
            body = json.loads(raw.decode("utf-8", errors="replace"))
        except json.JSONDecodeError:
            body = {"_raw": raw.decode("utf-8", errors="replace")}
        index, rec_id = STATE.next(body)
        with STATE.lock:
            scenario = STATE.scenario
        content, tool = _build_turn(scenario, index, rec_id, self.fixture)
        stream = _build_stream(content, tool)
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


def _git(cwd: Path, *args: str) -> None:
    proc = subprocess.run(["git", *args], cwd=str(cwd), stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8", errors="replace")
    if proc.returncode != 0:
        raise RuntimeError(f"git {' '.join(args)} failed: {proc.stderr}")


def _create_fixture(root: Path) -> Path:
    fixture = root / "fixture-repo"
    fixture.mkdir(parents=True, exist_ok=True)
    _git(fixture, "init", "-b", "main")
    _git(fixture, "config", "user.email", "e2e@example.com")
    _git(fixture, "config", "user.name", "e2e")
    (fixture / "shared.cs").write_text("// base\nvar shared = 0;\n", encoding="utf-8")
    (fixture / "AGENTS.md").write_text("# e2e fixture\n只读检查并继续。\n", encoding="utf-8")
    _git(fixture, "add", ".")
    _git(fixture, "commit", "-m", "base")
    _git(fixture, "checkout", "-b", "feature/overlap")
    (fixture / "shared.cs").write_text("// feature branch\nvar shared = 2;\n", encoding="utf-8")
    _git(fixture, "commit", "-am", "feature change")
    _git(fixture, "checkout", "main")
    (fixture / "shared.cs").write_text("// main branch\nvar shared = 1;\n", encoding="utf-8")
    _git(fixture, "commit", "-am", "main change")
    return fixture


def _base_env(app_data: Path, endpoint: str) -> dict[str, str]:
    env = os.environ.copy()
    for key in ("JCC_MODEL_ID", "JCC_MODEL", "JCC_PROVIDER", "JCC_PERCEPTION_DAEMON"):
        env.pop(key, None)
    env.update({
        "JCC_APP_DATA_FOLDER": str(app_data),
        "JCC_ENDPOINT": endpoint,
        "JCC_VENDOR": "deepseek",
        "JCC_DEBUGLOG": "1",
        "JCC_DTOT": "0",
        "DEEPSEEK_API_KEY": "perception-e2e-key",
        "OPENAI_API_KEY": "perception-e2e-key",
        "JCC_PERCEPTION": "1",
        "JCC_PERCEPTION_LEDGER": "1",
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


def _write_evidence(path: Path, data: object) -> None:
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")


def main() -> int:
    parser = argparse.ArgumentParser(description="DSG078 感知推荐/决策/执行/实验真机验收")
    parser.add_argument("--jcc", default=str(DEFAULT_JCC), help="jcc.exe 绝对路径")
    parser.add_argument("--workdir", default="", help="证据目录（默认 .xxx/e2e/perception-flow-<ts>）")
    parser.add_argument("--timeout", type=int, default=180, help="单次 jcc 超时秒数")
    parser.add_argument("--ab-sessions", type=int, default=12, help="A/B 真机验证最多运行的独立会话数")
    args = parser.parse_args()

    jcc = Path(args.jcc).resolve()
    if not jcc.exists():
        print(f"[FAIL] 找不到 jcc: {jcc}")
        return 1
    workdir = Path(args.workdir).resolve() if args.workdir else REPO_ROOT / ".xxx" / "e2e" / f"perception-flow-{time.strftime('%Y%m%d-%H%M%S')}"
    workdir.mkdir(parents=True, exist_ok=True)
    fixture = _create_fixture(workdir)
    print(f"[INFO] workdir={workdir}")
    print(f"[INFO] fixture={fixture}")

    _ChatHandler.fixture = fixture
    server = ThreadingHTTPServer(("127.0.0.1", 0), _ChatHandler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    endpoint = f"http://127.0.0.1:{server.server_address[1]}"
    print(f"[INFO] mock endpoint={endpoint}")
    failures: list[str] = []

    def check(name: str, condition: bool, detail: str = "") -> None:
        print(f"[{'OK' if condition else 'FAIL'}] {name}" + ("" if condition else f" :: {detail}"))
        if not condition:
            failures.append(name)

    try:
        # --- 基础决策场景 ---
        for scenario in ("chosen", "ignored", "invalid", "silent", "off"):
            STATE.reset(scenario)
            app_data = workdir / f"appdata-{scenario}"
            env = _base_env(app_data, endpoint)
            env["JCC_PERCEPTION_RECOMMENDATIONS"] = "0" if scenario == "off" else "1"
            env["JCC_PERCEPTION_EXPERIMENTS"] = "0"
            code, out = _run_jcc(jcc, ["-p", f"验收感知场景 {scenario}"], env, fixture, workdir / f"{scenario}.log", args.timeout)
            requests = list(STATE.requests)
            (workdir / f"{scenario}.requests.jsonl").write_text("\n".join(json.dumps(r, ensure_ascii=False) for r in requests), encoding="utf-8")
            entries = _ledger_entries(app_data)
            _write_evidence(workdir / f"{scenario}.ledger.json", entries)
            message_text = _all_messages_text(requests)
            has_card = "推荐ID: rec-conflict-" in message_text and "可选项:" in message_text and "continue_guarded" in message_text
            print(f"[INFO] {scenario}: exit={code} requests={len(requests)} ledger_entries={len(entries)}")
            if scenario != "off":
                check(f"{scenario}: 模型请求含结构化推荐卡与完整选项", has_card,
                      message_text[-800:])
                check(f"{scenario}: 用户可见输出不含 PERCEPTION_DECISION 协议行", DECISION_PREFIX not in out, out[-500:])
            else:
                check("off: 推荐开关关闭不注入推荐卡", not has_card, message_text[-500:])
                check("off: 不产生决策/投递推荐台账", not any(e.get("type") in ("decision", "delivered", "assignment") for e in entries),
                      json.dumps(entries, ensure_ascii=False)[:800])
                check("off: 冲突事件仍以普通文本投递", "git_worktree_overlap" in message_text or "bootstrap_conflict" in message_text, message_text[-800:])

            if scenario == "chosen":
                check("chosen: 台账记录合法的 chosen 决策", any(e.get("type") == "decision" and e.get("status") == "chosen" and e.get("optionId") == "inspect_diff" for e in entries), json.dumps(entries, ensure_ascii=False)[:1200])
                check("chosen: 台账观察到工具执行 succeeded", any(e.get("type") == "execution" and e.get("status") == "succeeded" and e.get("optionId") == "inspect_diff" for e in entries), json.dumps(entries, ensure_ascii=False)[:1200])
                check("chosen: 台账记录评估与投递", any(e.get("type") == "evaluation" and e.get("ruleId") == "git_worktree_overlap" for e in entries) and any(e.get("type") == "delivered" and e.get("delivered") is True for e in entries), json.dumps(entries, ensure_ascii=False)[:1200])
            elif scenario == "ignored":
                check("ignored: 台账记录 ignored 且不执行", any(e.get("type") == "decision" and e.get("status") == "ignored" for e in entries) and any(e.get("type") == "execution" and e.get("status") == "not-executed" and e.get("reasonCode") == "ignored" for e in entries), json.dumps(entries, ensure_ascii=False)[:1200])
            elif scenario == "invalid":
                check("invalid: 非法选项记为 invalid/invalid-option", any(e.get("type") == "decision" and e.get("status") == "invalid" and e.get("reasonCode") == "invalid-option" for e in entries), json.dumps(entries, ensure_ascii=False)[:1200])
                check("invalid: 不产生 chosen 决策", not any(e.get("type") == "decision" and e.get("status") == "chosen" for e in entries), json.dumps(entries, ensure_ascii=False)[:1200])
            elif scenario == "silent":
                check("silent: 收尾记录 no-decision", any(e.get("type") == "decision" and e.get("status") == "no-decision" for e in entries), json.dumps(entries, ensure_ascii=False)[:1200])
                check("silent: 未决策对应 not-executed/no-decision", any(e.get("type") == "execution" and e.get("status") == "not-executed" and e.get("reasonCode") == "no-decision" for e in entries), json.dumps(entries, ensure_ascii=False)[:1200])

        # --- A/B 实验真机分流与报表 ---
        ab_app_data = workdir / "appdata-ab"
        ab_ledger_root = ab_app_data / "perception" / "ledger"
        seen_variants: set[str] = set()
        ab_runs = 0
        for index in range(max(2, args.ab_sessions)):
            if seen_variants >= {"A", "B"}:
                break
            STATE.reset("ab")
            ab_fixture = workdir / f"fixture-ab-{index}-{int(time.time() * 1000)}"
            shutil.copytree(fixture, ab_fixture)
            env = _base_env(ab_app_data, endpoint)
            env["JCC_PERCEPTION_RECOMMENDATIONS"] = "1"
            env["JCC_PERCEPTION_EXPERIMENTS"] = "1"
            code, out = _run_jcc(jcc, ["-p", f"验收感知 A/B 场景 {index}"], env, ab_fixture, workdir / f"ab-{index}.log", args.timeout)
            requests = list(STATE.requests)
            (workdir / f"ab-{index}.requests.jsonl").write_text("\n".join(json.dumps(r, ensure_ascii=False) for r in requests), encoding="utf-8")
            entries = _ledger_entries(ab_app_data)
            seen_variants = {str(e.get("variant")) for e in entries if e.get("type") == "assignment" and e.get("experimentId") == "conflict_option_order" and e.get("variant")}
            ab_runs += 1
            check(f"ab-{index}: 模型收到实验推荐卡且输出不泄漏协议行",
                  "推荐ID: rec-conflict-" in _all_messages_text(requests) and DECISION_PREFIX not in out, f"exit={code}")
            check(f"ab-{index}: 台账记录 assignment/exposure/chosen/execution",
                  any(e.get("type") == "assignment" and e.get("experimentId") == "conflict_option_order" for e in entries)
                  and any(e.get("type") == "exposure" and e.get("status") == "exposed" for e in entries)
                  and any(e.get("type") == "decision" and e.get("status") == "chosen" and e.get("optionId") == "continue_guarded" for e in entries)
                  and any(e.get("type") == "execution" and e.get("status") == "succeeded" for e in entries),
                  json.dumps(entries[-12:], ensure_ascii=False))
        ab_entries = _ledger_entries(ab_app_data)
        _write_evidence(workdir / "ab.ledger.json", ab_entries)
        check("ab: 真实 jcc 多次会话同时覆盖 A/B 两个变体", seen_variants >= {"A", "B"}, f"seen={sorted(seen_variants)} runs={ab_runs}")
        if ab_ledger_root.exists():
            report_text = subprocess.run(
                [str(jcc), "perception", "report", "--experiment", "conflict_option_order", "--ledger-dir", str(ab_ledger_root), "--format", "text"],
                cwd=str(REPO_ROOT), stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, encoding="utf-8", errors="replace", timeout=60)
            report_json = subprocess.run(
                [str(jcc), "perception", "report", "--experiment", "conflict_option_order", "--ledger-dir", str(ab_ledger_root), "--format", "json"],
                cwd=str(REPO_ROOT), stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, encoding="utf-8", errors="replace", timeout=60)
            (workdir / "perception-report.txt").write_text(report_text.stdout or "", encoding="utf-8")
            (workdir / "perception-report.json").write_text(report_json.stdout or "", encoding="utf-8")
            report_out = report_text.stdout or ""
            check("ab: jcc perception report 成功输出 A/B 报表", report_text.returncode == 0 and "变体 A" in report_out and "变体 B" in report_out and "选择=" in report_out, report_out[-1000:])
            check("ab: jcc perception report --format json 输出实验指标", report_json.returncode == 0 and '"experimentId":"conflict_option_order"' in (report_json.stdout or ""), (report_json.stdout or "")[-800:])
        else:
            check("ab: 生成感知台账目录", False, f"missing {ab_ledger_root}")

        # --- 跨电脑同会话：host 切换后仍继续同一会话感知 ---
        host_app_data = workdir / "appdata-host"
        host_env = _base_env(host_app_data, endpoint)
        host_env["JCC_PERCEPTION_RECOMMENDATIONS"] = "1"
        host_env["JCC_PERCEPTION_EXPERIMENTS"] = "1"
        STATE.reset("host")
        code1, out1 = _run_jcc(jcc, ["-p", "首次检查当前电脑环境"], host_env, fixture, workdir / "host-first.log", args.timeout)
        sessions = sorted((host_app_data / "sessions").glob("*/meta.json"), key=lambda p: p.stat().st_mtime) if (host_app_data / "sessions").exists() else []
        check("host: 首次运行创建会话 meta.json", len(sessions) >= 1, str(sessions))
        if sessions:
            meta_path = sessions[-1]
            meta = json.loads(meta_path.read_text(encoding="utf-8"))
            session_id = str(meta.get("id") or meta_path.parent.name)
            meta["environmentHost"] = "OLD-PC|Microsoft Windows 10.0.19045|X64|e2e"
            meta_path.write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding="utf-8")
            STATE.reset("host")
            code2, out2 = _run_jcc(jcc, ["-r", session_id, "-p", "继续刚才的会话并核对环境"], host_env, fixture, workdir / "host-resume.log", args.timeout)
            host_entries = _ledger_entries(host_app_data)
            _write_evidence(workdir / "host.ledger.json", host_entries)
            query_files = {e["_file"].replace("\\", "/").split("/")[0] for e in host_entries if e.get("_file")}
            variants = {e.get("variant") for e in host_entries if e.get("type") == "assignment" and e.get("experimentId") == "conflict_option_order"}
            check("host: 恢复同一会话命中 env=Switched", "env=Switched" in out2 and f"restored {session_id}" in out2, out2[-1000:])
            check("host: 跨查询沿用同一会话台账目录", len(query_files) == 1 and next(iter(query_files)) == session_id, f"session={session_id} files={query_files}")
            check("host: 同会话保持同一实验变体", len(variants) == 1, f"variants={variants}")
        else:
            check("host: 首次运行日志含会话恢复线索", False, out1[-500:])
    finally:
        server.shutdown()
        server.server_close()

    if failures:
        print(f"[FAIL] 感知推荐/决策/执行/实验真机验收失败 {len(failures)} 项: {failures}")
        return 1
    print("[OK] 感知推荐/决策/执行/实验真机验收通过")
    return 0


if __name__ == "__main__":
    sys.exit(main())