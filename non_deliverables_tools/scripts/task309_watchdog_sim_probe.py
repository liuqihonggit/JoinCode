#!/usr/bin/env python3
"""TASK309 watchdog 5-second real-machine simulation probe.

Starts a scripted OpenAI.MockServer, runs real jcc.exe with tiny watchdog
thresholds (suspect=1.5s escalate=3s, SessionToolMap tick=200ms), and asserts
that the watchdog escalates a slow bash task, queues a HardLimit notification,
and closes the escalation ticket when the user turn ends.

Prerequisites (built by normal repo build):
  artifacts/bin/JoinCode/Debug/net10.0/jcc.exe
  artifacts/bin/OpenAI.MockServer/Debug/net10.0/JoinCode.OpenAI.MockServer.exe
"""

from __future__ import annotations

import http.client
import json
import os
import re
import socket
import subprocess
import sys
import time
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
JCC_EXE = REPO_ROOT / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"
MOCK_EXE = (
    REPO_ROOT
    / "artifacts"
    / "bin"
    / "OpenAI.MockServer"
    / "Debug"
    / "net10.0"
    / "JoinCode.OpenAI.MockServer.exe"
)
WORK_DIR = REPO_ROOT / ".xxx" / "watchdog-sim-probe"
DUMP_DIR = REPO_ROOT / "tests" / "MockServers" / "MockServer.Core" / "dumps" / "OpenAI"

SETTINGS_YML = """vendor:
  openai:
    provider: openai
    protocol: openai-compatible
    model: gpt-4o
    endpoint: "http://127.0.0.1:{port}/v1"
    apiKeyEnvVar: OPENAI_API_KEY
    models:
      - id: gpt-4o
        canonicalId: ""
        displayName: gpt-4o
        contextWindow: 128000
        description: ""
        aliases: []
        capabilities:
          fastMode: true
          effort: false
          maxEffort: false
          thinkingMode: false
          modalities:
            - text
current:
  profile: openai
  fastMode: false
  autoMemoryEnabled: false
  autoDreamEnabled: false
  env: {{}}
  mcpServers: {{}}
  enabledPlugins: {{}}
  cleanupPeriodDays: 30
  availableModels: []
  blacklistedTools: []
  toolPenalties: {{}}
  customHyperedges: []
  modelHistory: []
autoFetchModels: false
"""

AUTH_YML = "openai: sk-mock-watchdog\n"


def build_mock_config(port: int) -> dict:
    return {
        "port": port,
        "models": ["gpt-4o"],
        "default_response": "看门狗模拟默认回复。",
        "scripted_turns": [
            {
                "text_response": "第一轮：启动慢任务 sleep 4。",
                "tool_calls": [
                    {
                        "tool_name": "bash",
                        "arguments": '{"command":"sleep 4","description":"watchdog sim slow task"}',
                        "tool_call_id": "call_wd_001",
                    }
                ],
            },
            {
                "text_response": "第二轮：读取 README 保持轮次推进。",
                "delay_ms": 1500,
                "tool_calls": [
                    {
                        "tool_name": "read",
                        "arguments": '{"file_path":"README.md"}',
                        "tool_call_id": "call_wd_002",
                    }
                ],
            },
            {
                "text_response": "第三轮：继续读取。",
                "delay_ms": 1500,
                "tool_calls": [
                    {
                        "tool_name": "read",
                        "arguments": '{"file_path":"README.md"}',
                        "tool_call_id": "call_wd_003",
                    }
                ],
            },
            {
                "text_response": "第四轮：继续读取。",
                "delay_ms": 1500,
                "tool_calls": [
                    {
                        "tool_name": "read",
                        "arguments": '{"file_path":"README.md"}',
                        "tool_call_id": "call_wd_004",
                    }
                ],
            },
            {
                "text_response": "看门狗 5 秒模拟收尾：已消费升级事件。",
                "delay_ms": 200,
            },
        ],
    }


def pick_port() -> int:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.bind(("127.0.0.1", 0))
        return int(sock.getsockname()[1])


def wait_ready(port: int, timeout_sec: float = 15.0) -> bool:
    deadline = time.monotonic() + timeout_sec
    while time.monotonic() < deadline:
        try:
            conn = http.client.HTTPConnection("127.0.0.1", port, timeout=1)
            conn.request("GET", "/")
            conn.getresponse().read()
            conn.close()
            return True
        except OSError:
            time.sleep(0.2)
    return False


def normalize_dump_text(raw: str) -> str:
    def repl(match: re.Match[str]) -> str:
        return chr(int(match.group(1), 16))

    text = re.sub(r"\\u([0-9a-fA-F]{4})", repl, raw)
    return text.replace('\\"', '"').replace("\\n", "\n")


def main() -> int:
    if not JCC_EXE.exists():
        print(f"[SKIP] missing {JCC_EXE}; build JoinCode first", file=sys.stderr)
        return 2
    if not MOCK_EXE.exists():
        print(f"[SKIP] missing {MOCK_EXE}; build OpenAI.MockServer first", file=sys.stderr)
        return 2

    WORK_DIR.mkdir(parents=True, exist_ok=True)
    appdata = WORK_DIR / "appdata"
    appdata.mkdir(parents=True, exist_ok=True)

    port = pick_port()
    mock_config_path = WORK_DIR / "mockserver.json"
    mock_config_path.write_text(
        json.dumps(build_mock_config(port), ensure_ascii=False, indent=2),
        encoding="utf-8",
        newline="\n",
    )
    (appdata / "settings.yml").write_text(
        SETTINGS_YML.format(port=port), encoding="utf-8", newline="\n"
    )
    (appdata / "auth.yml").write_text(AUTH_YML, encoding="utf-8", newline="\n")

    mock_log_path = WORK_DIR / "mockserver.log"
    mock_log = mock_log_path.open("w", encoding="utf-8")
    mock_proc = subprocess.Popen(
        [
            str(MOCK_EXE),
            "--config",
            str(mock_config_path),
            "--port",
            str(port),
            "--no-open-browser",
        ],
        cwd=str(REPO_ROOT),
        stdout=mock_log,
        stderr=subprocess.STDOUT,
    )
    run_log_path = WORK_DIR / "run.log"
    try:
        if not wait_ready(port):
            print(f"[FAIL] MockServer did not become ready on port {port}", file=sys.stderr)
            return 1

        before_dumps = {p.name for p in DUMP_DIR.glob("*.txt")} if DUMP_DIR.exists() else set()

        env = os.environ.copy()
        env.pop("DEEPSEEK_API_KEY", None)
        env.update(
            {
                "JCC_APP_DATA_FOLDER": str(appdata),
                "JCC_ENDPOINT": f"http://127.0.0.1:{port}",
                "OPENAI_API_KEY": "sk-mock-watchdog",
                "JCC_VENDOR": "openai",
                "JCC_MODEL_ID": "gpt-4o",
                "JCC_PERMISSION_MODE": "bypass",
                "JCC_DEBUGLOG": "1",
                "JCC_DTOT": "0",
                "JCC_PARAM_SESSION_TOOL_MAP_DURATION_MS": "200",
                "JCC_PARAM_PERCEPTION_SESSION_WATCHDOG_SUSPECT_MS": "1500",
                "JCC_PARAM_PERCEPTION_SESSION_WATCHDOG_ESCALATE_MS": "3000",
                "JCC_PARAM_PERCEPTION_SESSION_WATCHDOG_MONITOR_INTERVAL_MS": "200",
            }
        )

        started = time.monotonic()
        proc = subprocess.run(
            [str(JCC_EXE), "--trust", "--no-confirm", "-p", "看门狗 5 秒模拟测试"],
            cwd=str(REPO_ROOT),
            env=env,
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            timeout=90,
            encoding="utf-8",
            errors="replace",
        )
        elapsed = time.monotonic() - started
        stdout = proc.stdout or ""
        run_log_path.write_text(stdout, encoding="utf-8", newline="\n")

        time.sleep(0.5)
        after_dumps = {p.name for p in DUMP_DIR.glob("*.txt")} if DUMP_DIR.exists() else set()
        new_dump_text = ""
        for name in sorted(after_dumps - before_dumps):
            raw = (DUMP_DIR / name).read_text(encoding="utf-8", errors="replace")
            new_dump_text += normalize_dump_text(raw) + "\n"

        failures: list[str] = []
        passed: list[str] = []

        def check(name: str, ok: bool, detail: str = "") -> None:
            if ok:
                passed.append(name)
                print(f"[PASS] {name}")
            else:
                failures.append(f"{name}{(': ' + detail) if detail else ''}")
                print(f"[FAIL] {name}{(': ' + detail) if detail else ''}")

        check("jcc exit code 0", proc.returncode == 0, f"exit={proc.returncode}")
        check("run elapsed <= 25s", elapsed <= 25.0, f"elapsed={elapsed:.2f}s")
        check(
            "SessionToolMap monitoring started",
            "[SESSION-TOOLMAP] monitoring started" in stdout,
        )
        check(
            "watchdog wired flags",
            re.search(
                r"\[PERCEPTION\] tool-task-watchdog wired suspect=\S+ escalate=\S+.*lockProbe=True.*networkProbe=True.*recovery=True",
                stdout,
            )
            is not None,
        )
        check(
            "resident watchdog monitor loop started",
            "[WATCHDOG] monitor hosted service started" in stdout
            and re.search(r"\[WATCHDOG\] monitor loop started interval=\S+ms", stdout) is not None
            and "mode=resident" in stdout,
        )
        check(
            "watchdog proactive suspect and escalate paths evaluated",
            re.search(r"\[WATCHDOG\] wake suspect (task=\S+ session=\S+ outcome=\S+|skipped task=\S+ reason=\S+)", stdout) is not None
            and re.search(r"\[WATCHDOG\] wake escalated (task=\S+ session=\S+ outcome=\S+|skipped task=\S+ reason=\S+)", stdout) is not None,
        )
        inject_count = len(re.findall(r"\[PERCEPTION\] inject .*events=1", stdout))
        check("suspect + escalated injected (>=2 events)", inject_count >= 2, f"count={inject_count}")

        escalated_match = re.search(
            r"\[WATCHDOG\] escalated task=(\S+) ticket=(\S+) action=Cancel elapsed=(\S+) recovery=(\S+)",
            stdout,
        )
        task_id = escalated_match.group(1) if escalated_match else ""
        ticket = escalated_match.group(2) if escalated_match else ""
        check("watchdog escalated action=Cancel", escalated_match is not None)
        check(
            "escalation ticket id matches task",
            bool(task_id) and ticket == f"escalation:{task_id}",
            f"task={task_id} ticket={ticket}",
        )
        check(
            "HardLimit notification enqueued",
            bool(task_id)
            and re.search(
                rf"\[NOTIFY-QUEUE\] enqueue .*kind=HardLimit key=watchdog:{re.escape(task_id)}",
                stdout,
            )
            is not None,
        )
        check(
            "escalation ticket closed on turn end",
            bool(task_id)
            and re.search(
                rf"\[WATCHDOG\] escalation closed task={re.escape(task_id)} status=Completed confirmed=completed state=Closed",
                stdout,
            )
            is not None,
        )

        check("mock dump contains Diagnosing observation", "健康态 Diagnosing" in new_dump_text)
        check("mock dump contains Escalated prompt", "健康态 Escalated" in new_dump_text)
        check(
            "mock dump contains probe evidence",
            "证据" in new_dump_text
            and "agent-mailbox=" in new_dump_text
            and "lock=idle waits=0" in new_dump_text
            and "network=idle attempts=0" in new_dump_text,
        )
        check(
            "mock dump contains escalation ticket notice",
            "升级票据 escalation:tooltask-" in new_dump_text
            and "AwaitingConfir" in new_dump_text,
        )

        print(f"[INFO] elapsed={elapsed:.2f}s new_dumps={len(after_dumps - before_dumps)}")
        print(f"[INFO] run log: {run_log_path}")
        if failures:
            print("[FAIL] failed checks: " + "; ".join(failures), file=sys.stderr)
            tail = "\n".join(stdout.splitlines()[-30:])
            print("--- jcc output tail ---\n" + tail, file=sys.stderr)
            return 1
        print(f"[DONE] watchdog 5s simulation passed ({len(passed)} checks)")
        return 0
    finally:
        mock_proc.terminate()
        try:
            mock_proc.wait(timeout=5)
        except subprocess.TimeoutExpired:
            mock_proc.kill()
        mock_log.close()


if __name__ == "__main__":
    raise SystemExit(main())