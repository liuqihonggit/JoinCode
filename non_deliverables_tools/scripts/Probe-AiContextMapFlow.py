#!/usr/bin/env python3
"""DSG084 真机探针 — AI 主动斜杠命令 + MapReduce 上下文地图 + 按需检索。

用法（在仓库根执行，先用 build.ps1 产出 jcc.exe）：
  python non_deliverables_tools/scripts/Probe-AiContextMapFlow.py --arm legacy
  python non_deliverables_tools/scripts/Probe-AiContextMapFlow.py --arm ai-shadow
  python non_deliverables_tools/scripts/Probe-AiContextMapFlow.py --arm ai-on
  python non_deliverables_tools/scripts/Probe-AiContextMapFlow.py --arm map-off
  python non_deliverables_tools/scripts/Probe-AiContextMapFlow.py --arm map-shadow
  python non_deliverables_tools/scripts/Probe-AiContextMapFlow.py --arm map-on
  python non_deliverables_tools/scripts/Probe-AiContextMapFlow.py --arm map-ai
  python non_deliverables_tools/scripts/Probe-AiContextMapFlow.py --arm map-ablation
  python non_deliverables_tools/scripts/Probe-AiContextMapFlow.py --arm mode-claude
  python non_deliverables_tools/scripts/Probe-AiContextMapFlow.py --arm mode-map
  python non_deliverables_tools/scripts/Probe-AiContextMapFlow.py --arm mode-handoff

每个臂使用隔离 appdata 与工作目录 + 本地 mock OpenAI 兼容服务端，证据落到
.xxx/ai-ctx-map/<arm>/（requests.json / run.log / summary.json / ledger / 索引文件）。
"""
from __future__ import annotations

import argparse
import json
import os
import re
import socket
import subprocess
import sys
import tempfile
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
JCC = REPO / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"
EVIDENCE_ROOT = REPO / ".xxx" / "ai-ctx-map"
WORK_ROOT = Path(tempfile.gettempdir()) / "qwenwork"
MODEL = "gpt-4o-mini"
ALPHA = "第一轮口令ALPHA-7f3a"
BETA = "第二轮口令BETA-9c1d"

HANDOFF_DOC = """## 1. 当前目标
验证 DSG084 的 MapReduce 上下文折叠与按需检索。
## 2. 已完成项
分块 map 与根 map 已生成，窗口已切换。
## 3. 关键决策与理由
先写索引再切窗，失败回退 Legacy。
## 4. 失败/否决方案
否决直接截断保留消息。
## 5. 工作集（改动文件/命令/结果）
文件 ContextMapFoldService.cs；命令 jcc stream-json；结果待本探针记录。
## 6. 风险与注意事项
tool-call 组不能拆开，指针必须注入。
## 7. 待验证项
recall_map 二次检索命中率。
## 8. 下一步
继续执行配对实验。
"""

MAP_CHUNK_SUMMARY = """【摘要】
第一轮用户给出 ALPHA 口令并触发上下文折叠验证。
【关键事实】
口令 ALPHA-7f3a 必须可从 map 读回。
【文件与命令】
ContextMapFoldService.cs；jcc stream-json。
【错误与修复】
无。
【未决问题】
验证 recall_map 读回原文。
"""

LEGACY_SUMMARY = "<summary>legacy 单次摘要：ALPHA 已完成。</summary>"

TOOL_MARKER_SLASH = "slash_call"
TOOL_MARKER_RECALL = "recall_map"
BASE_TOOLS_SORTED = ["bash", "compact_context", "edit", "exec", "find_tools", "read", "swarm", "todo", "write"]
STAGE = "p3"


class MockState:
    def __init__(self, arm: str) -> None:
        self.arm = arm
        self.lock = threading.Lock()
        self.requests: list[dict] = []
        self.slash_issued = False
        self.recall_root_issued = False
        self.recall_read_issued = False
        self.turn_count = 0
        self.micro_files: list[str] = []

    def add(self, record: dict) -> None:
        with self.lock:
            self.requests.append(record)

    def snapshot(self) -> list[dict]:
        with self.lock:
            return list(self.requests)


def message_text(content) -> str:
    if isinstance(content, str):
        return content
    if isinstance(content, list):
        return "\n".join(b.get("text", "") for b in content if isinstance(b, dict) and isinstance(b.get("text"), str))
    return ""


def all_text(body: dict) -> str:
    return "\n".join(message_text(m.get("content")) for m in body.get("messages") or [] if isinstance(m, dict))


def last_user_text(body: dict) -> str:
    for msg in reversed(body.get("messages") or []):
        if isinstance(msg, dict) and msg.get("role") == "user":
            return message_text(msg.get("content"))
    return ""


def all_user_text(body: dict) -> str:
    return "\n".join(message_text(m.get("content")) for m in body.get("messages") or []
                     if isinstance(m, dict) and m.get("role") == "user")


def classify(body: dict) -> str:
    users = all_user_text(body)
    full = all_text(body)
    if "CTX_MAP_CHUNK" in users:
        return "map_chunk"
    if "CTX_MAP_REDUCE" in users:
        return "map_reduce"
    if "你的任务是生成一份「上下文交接文档」" in users:
        return "handoff"
    if "你的任务是创建迄今为止对话的详细摘要" in users:
        return "compact"
    if BETA in users or ALPHA in users:
        return "turn"
    if "[上下文交接文档]" in full and "## 1. 当前目标" in full:
        return "handoff_window"
    return "turn"


def extract_pointer_root(text: str) -> str | None:
    m = re.search(r"\[context-map:\s*root=([A-Za-z0-9_\-]+)", text)
    return m.group(1) if m else None


def extract_first_child(text: str) -> str | None:
    m = re.search(r"(map-[A-Za-z0-9_\-]+)", text)
    return m.group(1) if m else None


def sse(payload: dict) -> bytes:
    return f"data: {json.dumps(payload, ensure_ascii=False)}\n\n".encode("utf-8")


def text_sse(text: str, prompt_tokens: int = 100) -> bytes:
    base = {"id": "chatcmpl-dsg084", "object": "chat.completion.chunk", "created": int(time.time()), "model": MODEL}
    chunks = [
        sse({**base, "choices": [{"index": 0, "delta": {"content": text}, "finish_reason": None}]}),
        sse({**base, "choices": [{"index": 0, "delta": {}, "finish_reason": "stop"}]}),
        sse({**base, "choices": [], "usage": {"prompt_tokens": prompt_tokens, "completion_tokens": 1, "total_tokens": prompt_tokens + 1,
                                                 "prompt_cache_hit_tokens": 0, "prompt_cache_miss_tokens": 0}}),
        b"data: [DONE]\n\n",
    ]
    return b"".join(chunks)


def tool_call_sse(call_id: str, name: str, arguments: dict, prompt_tokens: int = 100) -> bytes:
    base = {"id": "chatcmpl-dsg084", "object": "chat.completion.chunk", "created": int(time.time()), "model": MODEL}
    arg_json = json.dumps(arguments, ensure_ascii=False)
    payload = b"".join([
        sse({**base, "choices": [{"index": 0, "delta": {"role": "assistant", "content": None, "tool_calls": [
            {"index": 0, "id": call_id, "type": "function", "function": {"name": name, "arguments": arg_json}}]}, "finish_reason": None}]}),
        sse({**base, "choices": [{"index": 0, "delta": {}, "finish_reason": "tool_calls"}]}),
        sse({**base, "choices": [], "usage": {"prompt_tokens": prompt_tokens, "completion_tokens": 1, "total_tokens": prompt_tokens + 1}}),
        b"data: [DONE]\n\n",
    ])
    return payload


def make_handler(state: MockState):
    class Handler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, fmt, *args):
            pass

        def do_GET(self):  # noqa: N802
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
            except json.JSONDecodeError:
                body = {}
            if not isinstance(body, dict):
                body = {}
            kind = classify(body)
            msgs = [m for m in body.get("messages") or [] if isinstance(m, dict)]
            tools = body.get("tools") or []
            tool_names = [t.get("function", {}).get("name") for t in tools if isinstance(t, dict)]
            slash_schema_chars = next(
                (len(json.dumps(t, ensure_ascii=False)) for t in tools
                 if isinstance(t, dict) and t.get("function", {}).get("name") == "slash_call"), 0)
            last_user = last_user_text(body)
            users = all_user_text(body)
            full = all_text(body)
            has_tool_msg = any(m.get("role") == "tool" for m in msgs)
            tool_text = "\n".join(message_text(m.get("content")) for m in msgs if m.get("role") == "tool")
            pointer_root = extract_pointer_root(full)
            record = {
                "kind": kind,
                "tools": tool_names,
                "tools_chars": sum(len(json.dumps(t, ensure_ascii=False)) for t in tools),
                "slash_call_schema_chars": slash_schema_chars,
                "has_alpha": ALPHA in users,
                "has_beta": BETA in users,
                "has_pointer": pointer_root is not None,
                "pointer_root": pointer_root,
                "announcement_slash": ("exec --tool slash_call" in users or "jcc tool call slash_call" in users),
                "announcement_recall": ("exec --tool recall_map" in users or "jcc tool call recall_map" in users),
                "has_compact_summary": "上下文压缩摘要" in full,
                "has_handoff_doc": "上下文交接文档" in full,
                "has_tool_msg": has_tool_msg,
                "tool_contains_alpha": ALPHA in tool_text,
                "tool_contains_cleared": "[Old tool result content cleared]" in tool_text,
                "micro_has_old": "MICRO-TOKEN-0" in tool_text,
                "micro_has_recent": all(f"MICRO-TOKEN-{i}" in tool_text for i in range(1, 6)),
                "tool_text_preview": tool_text[:500],
                "roles": [m.get("role") for m in msgs],
            }
            state.add(record)

            tool_call: tuple[str, str, dict] | None = None
            text = "ok"
            prompt_tokens = 100
            if state.arm == MODE_CLAUDE_ARM and ALPHA in users:
                tool_msg_count = sum(1 for m in msgs if m.get("role") == "tool")
                if tool_msg_count < len(state.micro_files):
                    tool_call = (f"call_micro_{tool_msg_count}", "read",
                                 {"file_path": state.micro_files[tool_msg_count]})
                    text = ""
            elif kind == "map_chunk":
                text = MAP_CHUNK_SUMMARY
            elif kind == "map_reduce":
                text = HANDOFF_DOC
            elif kind == "handoff":
                text = HANDOFF_DOC
            elif kind == "compact":
                text = LEGACY_SUMMARY
            elif kind in ("handoff_window",):
                text = "ok"
            elif has_tool_msg:
                child_match = re.search(r"map-\d{2}-[0-9a-f]{8}", tool_text)
                if state.arm in ("map-on", "map-ai", "mode-map") and STAGE == "p3" and child_match and not state.recall_read_issued:
                    with state.lock:
                        state.recall_read_issued = True
                    tool_call = ("call_recall_read", "exec", {
                        "tool": "recall_map",
                        "args": json.dumps({"map_id": child_match.group(0), "read": True}),
                    })
                    text = ""
                else:
                    text = "工具结果已确认"
            else:
                with state.lock:
                    state.turn_count += 1
                    turn_no = state.turn_count
                is_first = ALPHA in users
                is_second = BETA in users
                ai_arms = state.arm in ("ai-shadow", "ai-on", "map-ai", "mode-map")
                map_auto_arms = state.arm in ("map-off", "map-shadow", "map-on", "map-ablation", MODE_HANDOFF_ARM)
                if ai_arms and is_first and any(marker in users for marker in ("exec --tool slash_call", "jcc tool call slash_call")):
                    with state.lock:
                        issue = not state.slash_issued
                        if issue:
                            state.slash_issued = True
                    if issue:
                        tool_call = ("call_slash_1", "exec", {
                            "tool": "slash_call",
                            "args": json.dumps({"command": "compact"}),
                        })
                        text = ""
                elif (state.arm in ("map-on", "map-ai", "mode-map") and STAGE == "p3" and is_second
                      and pointer_root and any(marker in users for marker in ("exec --tool recall_map", "jcc tool call recall_map"))
                      and not state.recall_root_issued):
                    with state.lock:
                        state.recall_root_issued = True
                    tool_call = ("call_recall_root", "exec", {
                        "tool": "recall_map",
                        "args": json.dumps({"map_id": pointer_root}),
                    })
                    text = ""
                if map_auto_arms and is_first and not ai_arms:
                    prompt_tokens = 170000

            if tool_call is not None:
                payload = tool_call_sse(tool_call[0], tool_call[1], tool_call[2])
            else:
                payload = text_sse(text, prompt_tokens)

            self.send_response(200)
            self.send_header("Content-Type", "text/event-stream")
            self.send_header("Cache-Control", "no-cache")
            self.send_header("Connection", "close")
            self.send_header("Content-Length", str(len(payload)))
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


def block_hub_port():
    class Unavailable(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, fmt, *args):
            pass

        def do_GET(self):  # noqa: N802
            self.send_response(404)
            self.send_header("Content-Length", "0")
            self.end_headers()

        do_POST = do_GET

    try:
        server = ThreadingHTTPServer(("127.0.0.1", 3457), Unavailable)
    except OSError as ex:
        print(f"[probe] 端口 3457 不可绑（{ex}），跳过 Hub 占用；JCC_ENDPOINT 显式端点会走直接连接")
        return None
    threading.Thread(target=server.serve_forever, daemon=True).start()
    print("[probe] 3457 已占住并回 404 — jcc 走直接连接模式")
    return server


ARM_FLAGS: dict[str, dict[str, str]] = {
    "legacy": {},
    "ai-shadow": {"JCC_AI_SLASH_INVOKE": "1", "JCC_AI_SLASH_INVOKE_SHADOW": "1"},
    "ai-on": {"JCC_AI_SLASH_INVOKE": "1", "JCC_AI_SLASH_INVOKE_SHADOW": "0", "JCC_AI_SLASH_INVOKE_COMPACT": "1"},
    "map-off": {},
    "map-shadow": {"JCC_CONTEXT_MAP_FOLD": "1", "JCC_CONTEXT_MAP_FOLD_SHADOW": "1",
                   "JCC_PARAM_CONTEXT_MAP_FOLD_CHUNK_TOKEN_BUDGET": "30", "JCC_PARAM_CONTEXT_HANDOFF_RECENT_MESSAGES_TO_KEEP": "0"},
    "map-on": {"JCC_AI_SLASH_INVOKE": "1", "JCC_AI_SLASH_INVOKE_SHADOW": "0",
               "JCC_CONTEXT_MAP_FOLD": "1", "JCC_CONTEXT_MAP_FOLD_SHADOW": "0", "JCC_CONTEXT_MAP_RETRIEVAL": "1",
               "JCC_PARAM_CONTEXT_MAP_FOLD_CHUNK_TOKEN_BUDGET": "30", "JCC_PARAM_CONTEXT_HANDOFF_RECENT_MESSAGES_TO_KEEP": "0"},
    "map-ai": {"JCC_AI_SLASH_INVOKE": "1", "JCC_AI_SLASH_INVOKE_SHADOW": "0",
               "JCC_CONTEXT_MAP_FOLD": "1", "JCC_CONTEXT_MAP_FOLD_SHADOW": "0", "JCC_CONTEXT_MAP_RETRIEVAL": "1",
               "JCC_PARAM_CONTEXT_MAP_FOLD_CHUNK_TOKEN_BUDGET": "30", "JCC_PARAM_CONTEXT_HANDOFF_RECENT_MESSAGES_TO_KEEP": "0"},
    "map-ablation": {"JCC_AI_SLASH_INVOKE": "1", "JCC_AI_SLASH_INVOKE_SHADOW": "0",
                     "JCC_CONTEXT_MAP_FOLD": "1", "JCC_CONTEXT_MAP_FOLD_SHADOW": "0", "JCC_CONTEXT_MAP_RETRIEVAL": "0",
                     "JCC_PARAM_CONTEXT_MAP_FOLD_CHUNK_TOKEN_BUDGET": "30", "JCC_PARAM_CONTEXT_HANDOFF_RECENT_MESSAGES_TO_KEEP": "0"},
    # 用户配置入口（/compaction）真实配置，不设任何 JCC_AI_SLASH / JCC_CONTEXT_MAP / JCC_CONTEXT_HANDOFF 环境变量。
    "mode-map": {"JCC_PARAM_CONTEXT_MAP_FOLD_CHUNK_TOKEN_BUDGET": "30",
                 "JCC_PARAM_CONTEXT_HANDOFF_RECENT_MESSAGES_TO_KEEP": "0"},
    "mode-handoff": {"JCC_PARAM_CONTEXT_HANDOFF_RECENT_MESSAGES_TO_KEEP": "0"},
    # 默认压缩策略（不写 compactionMode，验证默认即 claude-code：6 次 read 后旧工具结果被微压缩清理）
    "mode-claude": {},
}
MODE_MAP_ARM = "mode-map"
MODE_HANDOFF_ARM = "mode-handoff"
MODE_CLAUDE_ARM = "mode-claude"
USER_SETTING_ARMS: dict[str, dict[str, object]] = {
    "mode-map": {"compactionMode": "map-reduce", "compactionModelProactive": True},
    "mode-handoff": {"compactionMode": "handoff"},
}


def write_settings(appdata: Path, port: int, arm: str = "") -> None:
    current: dict[str, object] = {"profile": "openai"}
    current.update(USER_SETTING_ARMS.get(arm, {}))
    settings = {
        "vendor": {"openai": {"provider": "openai", "protocol": "openai-compatible", "model": MODEL,
                             "endpoint": f"http://127.0.0.1:{port}", "apiKeyEnvVar": "OPENAI_API_KEY",
                             "models": [], "modelsEndpoint": "models"}},
        "current": current, "autoFetchModels": False, "autoDreamEnabled": False, "autoMemoryEnabled": False,
    }
    appdata.mkdir(parents=True, exist_ok=True)
    (appdata / "settings.json").write_text(json.dumps(settings, ensure_ascii=False, indent=2), encoding="utf-8")


def run_arm(arm: str) -> dict:
    evidence = EVIDENCE_ROOT / arm
    evidence.mkdir(parents=True, exist_ok=True)
    workdir = WORK_ROOT / f"ai-ctx-map-{arm}-{int(time.time())}"
    workdir.mkdir(parents=True, exist_ok=True)
    appdata = workdir / "appdata"
    state = MockState(arm)
    port = pick_free_port()
    write_settings(appdata, port, arm)
    server = ThreadingHTTPServer(("127.0.0.1", port), make_handler(state))
    threading.Thread(target=server.serve_forever, daemon=True).start()

    env = os.environ.copy()
    env.pop("DEEPSEEK_API_KEY", None)
    env.update({
        "JCC_ALLOW_DIRECT_FALLBACK": "1", "JCC_VENDOR": "openai", "JCC_ENDPOINT": f"http://127.0.0.1:{port}",
        "JCC_APP_DATA_FOLDER": str(appdata), "JCC_SKIP_MODEL_FETCH": "1", "JCC_SKIP_CODE_INDEX": "1",
        "JCC_DEBUGLOG": "1", "JCC_ROUND_GATE": "off", "JCC_DTOT": "0", "OPENAI_API_KEY": "sk-dsg084-probe",
        "JCC_MAX_CONTEXT_TOKENS": "200000", "JCC_ALL_FOREGROUND": "1", "JCC_PERMISSION_MODE": "bypass",
        "PATH": str(JCC.parent) + os.pathsep + env.get("PATH", ""),
    })
    env.update(ARM_FLAGS[arm])

    stderr_path = evidence / "stderr.log"
    stdout_lines: list[str] = []
    result_count = 0
    lock = threading.Lock()
    stderr_file = stderr_path.open("wb")
    proc = subprocess.Popen(
        [str(JCC), "--input-format", "stream-json", "--output-format", "stream-json", "--model", MODEL],
        cwd=str(workdir), env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=stderr_file,
    )
    assert proc.stdin is not None and proc.stdout is not None

    def reader() -> None:
        nonlocal result_count
        for raw in proc.stdout:
            line = raw.decode("utf-8", errors="replace").rstrip("\r\n")
            with lock:
                stdout_lines.append(line)
                if '"type":"result"' in line or '"type": "result"' in line:
                    result_count += 1

    threading.Thread(target=reader, daemon=True).start()

    def send(text: str) -> None:
        payload = json.dumps({"type": "user", "message": {"role": "user", "content": text}}, ensure_ascii=False) + "\n"
        proc.stdin.write(payload.encode("utf-8"))
        proc.stdin.flush()

    def wait_results(target: int, timeout: float = 90.0) -> bool:
        end = time.monotonic() + timeout
        while time.monotonic() < end:
            with lock:
                if result_count >= target:
                    return True
            time.sleep(0.1)
        return False

    is_map_arm = arm.startswith("map-") or arm == MODE_MAP_ARM
    is_handoff_arm = arm == MODE_HANDOFF_ARM
    if arm == MODE_CLAUDE_ARM:
        state.micro_files = []
        for i in range(6):
            path = workdir / f"micro-{i}.txt"
            path.write_text(f"MICRO-TOKEN-{i} microcompact verification payload", encoding="utf-8")
            state.micro_files.append(str(path))
    filler = "上下文验证材料。" * 24 if (is_map_arm or is_handoff_arm) else ""
    first_label = f"{ALPHA} {filler} 请开始 DSG084 探针" if arm != "legacy" else "hello 请回复 ok"
    send(first_label)
    wait_results(1, 90)

    if is_map_arm or is_handoff_arm:
        ledger_rel = ("context-handoff" if is_handoff_arm else "context-map") + "/ledger.jsonl"
        ledger_map = workdir / ".xxx" / "logs" / ledger_rel
        end = time.monotonic() + 30
        while time.monotonic() < end:
            if ledger_map.exists() and ledger_map.stat().st_size > 0:
                break
            time.sleep(0.2)
        if arm in ("map-off", "map-shadow"):
            end = time.monotonic() + 15
            while time.monotonic() < end:
                with state.lock:
                    has_compact = any(r["kind"] == "compact" for r in state.requests)
                if has_compact:
                    break
                time.sleep(0.2)
        time.sleep(1.0)

    if arm != "legacy":
        send(f"{BETA} 请处理第二回合")
        wait_results(2, 90)
        time.sleep(2.0)

    try:
        proc.stdin.close()
    except OSError:
        pass
    try:
        proc.wait(timeout=60)
    except subprocess.TimeoutExpired:
        proc.kill()
        proc.wait(timeout=10)
    time.sleep(0.3)
    stderr_file.close()
    server.shutdown()
    server.server_close()

    combined = "\n".join(stdout_lines) + "\n" + stderr_path.read_text(encoding="utf-8", errors="replace")
    (evidence / "run.log").write_text(combined, encoding="utf-8", errors="replace")
    reqs = state.snapshot()
    (evidence / "requests.json").write_text(json.dumps(reqs, ensure_ascii=False, indent=2), encoding="utf-8")

    files: list[str] = []
    for rel in (".xxx", "notebook"):
        base = workdir / rel
        if base.exists():
            for f in sorted(base.rglob("*")):
                if f.is_file():
                    files.append(f.relative_to(workdir).as_posix())
    for rel in ("notebook",):
        base = appdata / rel
        if base.exists():
            for f in sorted(base.rglob("*")):
                if f.is_file():
                    files.append(("appdata/" + f.relative_to(appdata).as_posix()))

    diag = [line.strip() for line in combined.splitlines()
            if "[AI-SLASH]" in line or "[CTX-MAP]" in line or "[CTX-HANDOFF]" in line]
    first_turn = next((r for r in reqs if r["kind"] == "turn"), None)
    kinds = {}
    for r in reqs:
        kinds[r["kind"]] = kinds.get(r["kind"], 0) + 1

    ledger_text = ""
    for rel in files:
        if (".xxx/logs/ai-slash/ledger.jsonl" in rel or ".xxx/logs/context-map/ledger.jsonl" in rel
                or ".xxx/logs/context-handoff/ledger.jsonl" in rel):
            ledger_text += (workdir / rel).read_text(encoding="utf-8", errors="replace") if (workdir / rel).exists() else ""
    tool_results = "\n".join(r["tool_text_preview"] for r in reqs if r.get("has_tool_msg"))
    checks: dict[str, bool] = {}
    if arm == "legacy":
        tools = first_turn["tools"] if first_turn else []
        checks["first_tools_are_static_base"] = sorted(tools) == BASE_TOOLS_SORTED
        checks["no_slash_call"] = "slash_call" not in tools
        checks["no_recall_map"] = "recall_map" not in tools
        checks["no_ai_slash_diag"] = not any("[AI-SLASH]" in d for d in diag)
        checks["no_ctx_map_diag"] = not any("[CTX-MAP]" in d for d in diag)
        checks["no_ai_slash_ledger"] = not any(".xxx/logs/ai-slash" in f for f in files)
        checks["no_ctx_map_ledger"] = not any(".xxx/logs/context-map" in f for f in files)
    elif arm == "ai-shadow":
        tools = first_turn["tools"] if first_turn else []
        checks["first_tools_are_static_base"] = sorted(tools) == BASE_TOOLS_SORTED
        checks["slash_call_announced_in_history"] = any(r.get("announcement_slash") for r in reqs)
        checks["tool_result_shadow"] = "ShadowRecorded" in tool_results or "shadow_recorded" in tool_results
        checks["no_compact_request"] = kinds.get("compact", 0) == 0
        checks["ledger_shadow_recorded"] = "shadowrecorded" in ledger_text
    elif arm == "ai-on":
        tools = first_turn["tools"] if first_turn else []
        checks["first_tools_are_static_base"] = sorted(tools) == BASE_TOOLS_SORTED
        checks["slash_call_announced_in_history"] = any(r.get("announcement_slash") for r in reqs)
        checks["tool_result_queued"] = "Queued" in tool_results or "queued" in tool_results
        checks["compact_executed_in_process"] = kinds.get("compact", 0) >= 1
        checks["second_turn_has_compact_summary"] = any(r.get("has_beta") and r.get("has_compact_summary") for r in reqs)
        checks["second_turn_alpha_removed"] = any(r.get("has_beta") and not r.get("has_alpha") for r in reqs)
        checks["diag_completed"] = any("state=Completed" in d for d in diag)
        checks["ledger_completed"] = "completed" in ledger_text
    elif arm == "map-off":
        tools = first_turn["tools"] if first_turn else []
        checks["first_tools_are_static_base"] = sorted(tools) == BASE_TOOLS_SORTED
        checks["legacy_compact_ran"] = kinds.get("compact", 0) >= 1
        checks["no_map_requests"] = kinds.get("map_chunk", 0) == 0 and kinds.get("map_reduce", 0) == 0
        checks["no_ctx_map_diag"] = not any("[CTX-MAP]" in d for d in diag)
        checks["no_ctx_map_files"] = not any("context-map" in f or "appdata/notebook/" in f for f in files)
    elif arm in ("map-shadow",):
        tools = first_turn["tools"] if first_turn else []
        checks["first_tools_are_static_base"] = sorted(tools) == BASE_TOOLS_SORTED
        checks["map_chunks_ran"] = kinds.get("map_chunk", 0) >= 1
        checks["map_reduce_ran"] = kinds.get("map_reduce", 0) >= 1
        checks["legacy_compact_fallback_ran"] = kinds.get("compact", 0) >= 1
        checks["diag_shadow_recorded"] = any("shadow=recorded" in d for d in diag)
        checks["ledger_shadow_recorded"] = "shadow_recorded" in ledger_text
        checks["map_index_files_exist"] = any(f.startswith("appdata/notebook/") and f.endswith("index.json") for f in files)
        checks["second_turn_has_compact_summary"] = any(r.get("has_beta") and r.get("has_compact_summary") for r in reqs)
    elif arm == MODE_CLAUDE_ARM:
        tools = first_turn["tools"] if first_turn else []
        checks["first_tools_are_static_base"] = sorted(tools) == BASE_TOOLS_SORTED
        checks["micro_compaction_cleared_old_tool"] = any(
            r.get("tool_contains_cleared") and not r.get("micro_has_old") and r.get("micro_has_recent")
            for r in reqs)
        checks["micro_compaction_kept_five_recent"] = any(r.get("micro_has_recent") for r in reqs)
        checks["no_compaction_requests"] = (kinds.get("compact", 0) == 0 and kinds.get("map_chunk", 0) == 0
                                            and kinds.get("map_reduce", 0) == 0 and kinds.get("handoff", 0) == 0)
        checks["no_slash_call"] = "slash_call" not in tools
        checks["no_recall_map"] = "recall_map" not in tools
    elif arm == MODE_HANDOFF_ARM:
        tools = first_turn["tools"] if first_turn else []
        checks["handoff_request_ran"] = kinds.get("handoff", 0) >= 1
        checks["no_map_requests"] = kinds.get("map_chunk", 0) == 0 and kinds.get("map_reduce", 0) == 0
        checks["no_legacy_compact_request"] = kinds.get("compact", 0) == 0
        checks["diag_window_switched"] = any("window_switched" in d for d in diag)
        checks["ledger_window_switched"] = "window_switched" in ledger_text
        checks["second_turn_has_handoff_doc"] = any(r.get("has_beta") and r.get("has_handoff_doc") for r in reqs)
        checks["second_turn_alpha_removed"] = any(r.get("has_beta") and not r.get("has_alpha") for r in reqs)
        checks["no_slash_call"] = "slash_call" not in tools
        checks["no_recall_map"] = not any("recall_map" in (r.get("tools") or []) for r in reqs)
        checks["no_map_ledger"] = not any(".xxx/logs/context-map" in f for f in files)
        checks["state_active_with_archive"] = any("state=ActiveWithArchive" in d for d in diag)
    elif arm in ("map-on", "map-ablation", "map-ai", MODE_MAP_ARM):
        tools = first_turn["tools"] if first_turn else []
        checks["map_chunks_ran"] = kinds.get("map_chunk", 0) >= 1
        checks["map_reduce_ran"] = kinds.get("map_reduce", 0) >= 1
        checks["no_legacy_compact_request"] = kinds.get("compact", 0) == 0
        checks["diag_window_switched"] = any("window_switched" in d for d in diag)
        checks["ledger_window_switched"] = "window_switched" in ledger_text
        checks["map_index_files_exist"] = any(f.startswith("appdata/notebook/") and f.endswith("index.json") for f in files)
        checks["second_turn_has_handoff_doc"] = any(r.get("has_beta") and r.get("has_handoff_doc") for r in reqs)
        checks["second_turn_alpha_removed"] = any(r.get("has_beta") and not r.get("has_alpha") for r in reqs)
        if arm in ("map-ai", "map-on", "map-ablation", MODE_MAP_ARM):
            checks["first_tools_are_static_base"] = sorted(tools) == BASE_TOOLS_SORTED
            if arm != "map-ablation":
                checks["slash_call_announced_in_history"] = any(r.get("announcement_slash") for r in reqs)
        else:
            checks["first_tools_are_static_base"] = sorted(tools) == BASE_TOOLS_SORTED
        if arm == "map-ablation":
            checks["no_pointer_diag"] = any("pointer=False" in d for d in diag)
            checks["no_pointer_in_window"] = not any(r.get("has_beta") and r.get("has_pointer") for r in reqs)
            checks["no_recall_map_announcement"] = not any(r.get("announcement_recall") for r in reqs)
        else:
            checks["pointer_in_window"] = any(r.get("has_beta") and r.get("has_pointer") for r in reqs)
            checks["pointer_diag"] = any("pointer=True" in d for d in diag)
        if arm in ("map-on", "map-ai", MODE_MAP_ARM):
            checks["map_chunks_ge_2"] = kinds.get("map_chunk", 0) >= 2
            if STAGE == "p3":
                checks["recall_map_announced_after_pointer"] = any(
                    r.get("has_pointer") and r.get("announcement_recall") for r in reqs)
                checks["recall_map_read_back_alpha"] = any(r.get("tool_contains_alpha") for r in reqs)
        if arm == "map-ablation":
            checks["state_active_no_map"] = any("state=ActiveNoMap" in d for d in diag)
        else:
            checks["state_active_with_map"] = any("state=ActiveWithMap" in d for d in diag)

    checks["dynamic_tools_never_in_tools_field"] = not any(
        token in (r.get("tools") or []) for r in reqs for token in (TOOL_MARKER_SLASH, TOOL_MARKER_RECALL))
    checks["tools_field_stable_static_base"] = all(
        sorted(r.get("tools") or []) == BASE_TOOLS_SORTED
        for r in reqs if r.get("tools"))

    summary = {
        "arm": arm,
        "exit": proc.returncode,
        "checks": checks,
        "kinds": kinds,
        "diag": diag,
        "files": files,
        "first_tools": first_turn["tools"] if first_turn else [],
        "request_count": len(reqs),
        "pass": all(checks.values()) if checks else False,
    }
    (evidence / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
    return summary


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--arm", default="legacy", choices=sorted(ARM_FLAGS.keys()))
    parser.add_argument("--stage", default="p3", choices=["p2", "p3"])
    args = parser.parse_args()
    global STAGE
    STAGE = args.stage
    if not JCC.exists():
        print(f"[probe] 缺少 jcc.exe: {JCC}", file=sys.stderr)
        return 2
    hub = block_hub_port()
    try:
        summary = run_arm(args.arm)
    finally:
        if hub is not None:
            hub.shutdown()
            hub.server_close()
    print(json.dumps({k: summary[k] for k in ("arm", "exit", "pass", "checks", "kinds")}, ensure_ascii=False, indent=2))
    return 0 if summary["pass"] else 1


if __name__ == "__main__":
    sys.exit(main())
