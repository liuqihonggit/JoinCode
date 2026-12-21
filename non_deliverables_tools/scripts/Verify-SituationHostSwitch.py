#!/usr/bin/env python3
"""TASK336 跨电脑切换可重复真机验收脚本（DSG076 / ADR 0240）。

用法：
  python non_deliverables_tools/scripts/Verify-SituationHostSwitch.py
  python non_deliverables_tools/scripts/Verify-SituationHostSwitch.py --jcc <jcc.exe> --workdir <dir>

流程（全部在隔离的 JCC_APP_DATA_FOLDER 中执行，不触碰用户真实会话）：
  1. 启动一个本地 HTTP 401 端点（只让查询走到感知注入后快速返回，不需要真实上游凭据）；
  2. 首次运行 jcc -p 创建会话，读取其 sessions/<id>/meta.json 的 environmentHost；
  3. 把 meta.json 的 environmentHost 改写为 OLD-PC（模拟上一台电脑）；
  4. 运行 jcc -r <session-id> -p 恢复同一会话，断言日志出现 env=Switched / changed=host；
  5. 断言 meta.json 的 environmentHost 回写为当前主机（不再以 OLD-PC 开头）。
不删除任何文件；证据保留在 workdir。
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_JCC = REPO_ROOT / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"


class _UnauthorizedHandler(BaseHTTPRequestHandler):
    def do_POST(self) -> None:  # noqa: N802 - BaseHTTPRequestHandler 约定
        length = int(self.headers.get("Content-Length", "0") or "0")
        if length > 0:
            self.rfile.read(length)
        body = json.dumps({"error": {"message": "e2e mock unauthorized", "type": "authentication_error"}}).encode("utf-8")
        self.send_response(401)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self) -> None:  # noqa: N802
        self.send_response(401)
        self.end_headers()

    def log_message(self, format: str, *args: object) -> None:  # noqa: A002
        return


def _start_unauthorized_server() -> tuple[ThreadingHTTPServer, str]:
    server = ThreadingHTTPServer(("127.0.0.1", 0), _UnauthorizedHandler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    return server, f"http://127.0.0.1:{server.server_address[1]}"


def _run_jcc(jcc: Path, args: list[str], env: dict[str, str], cwd: Path, log_path: Path, timeout: int) -> tuple[int, str]:
    started = time.time()
    proc = subprocess.run(
        [str(jcc), *args],
        cwd=str(cwd),
        env=env,
        stdin=subprocess.DEVNULL,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=timeout,
    )
    output = proc.stdout or ""
    log_path.write_text(f"# elapsed={time.time() - started:.2f}s exit={proc.returncode}\n{output}", encoding="utf-8")
    return proc.returncode, output


def _find_sessions(app_data: Path) -> list[Path]:
    sessions_dir = app_data / "sessions"
    if not sessions_dir.exists():
        return []
    return sorted(sessions_dir.glob("*/meta.json"), key=lambda p: p.stat().st_mtime)


def _read_json(path: Path) -> dict:
    return json.loads(path.read_text(encoding="utf-8"))


def _print_log_hits(label: str, output: str, patterns: list[str]) -> None:
    print(f"[LOG] {label} 关键行:")
    for line in output.splitlines():
        if any(pattern in line for pattern in patterns):
            print(f"  {line}")


def main() -> int:
    parser = argparse.ArgumentParser(description="跨电脑切换真机验收（隔离 AppData）")
    parser.add_argument("--jcc", default=str(DEFAULT_JCC), help="jcc.exe 绝对路径")
    parser.add_argument("--workdir", default="", help="证据目录（默认 .xxx/e2e/situation-host-switch-<ts>）")
    parser.add_argument("--timeout", type=int, default=180, help="单次 jcc 超时秒数")
    args = parser.parse_args()

    jcc = Path(args.jcc).resolve()
    if not jcc.exists():
        print(f"[FAIL] 找不到 jcc: {jcc}")
        return 1

    workdir = Path(args.workdir).resolve() if args.workdir else REPO_ROOT / ".xxx" / "e2e" / f"situation-host-switch-{time.strftime('%Y%m%d-%H%M%S')}"
    workdir.mkdir(parents=True, exist_ok=True)
    app_data = workdir / "appdata"
    app_data.mkdir(parents=True, exist_ok=True)

    server, endpoint = _start_unauthorized_server()
    env = os.environ.copy()
    for key in ("JCC_MODEL_ID", "JCC_MODEL", "JCC_PROVIDER"):
        env.pop(key, None)
    env.update({
        "JCC_APP_DATA_FOLDER": str(app_data),
        "JCC_ENDPOINT": endpoint,
        "JCC_VENDOR": "deepseek",
        "JCC_DEBUGLOG": "1",
        "JCC_DTOT": "0",
        "DEEPSEEK_API_KEY": "e2e-mock-key",
        "OPENAI_API_KEY": "e2e-mock-key",
    })
    failures: list[str] = []

    def check(name: str, condition: bool, detail: str = "") -> None:
        if condition:
            print(f"[OK] {name}")
        else:
            print(f"[FAIL] {name} :: {detail}")
            failures.append(name)

    try:
        print(f"[INFO] workdir={workdir}")
        print(f"[INFO] mock endpoint={endpoint}")
        code1, out1 = _run_jcc(jcc, ["-p", "检查当前电脑环境并继续会话"], env, REPO_ROOT, workdir / "first-run.log", args.timeout)
        print(f"[INFO] first run exit={code1}")
        sessions = _find_sessions(app_data)
        check("首次运行在隔离 AppData 创建会话 meta.json", len(sessions) >= 1, f"sessions={sessions}")
        if not sessions:
            _print_log_hits("first-run", out1, ["PERCEPTION-SITUATION", "PERCEPTION]", "ERROR", "错误"])
            return 1

        meta_path = sessions[-1]
        meta = _read_json(meta_path)
        session_id = str(meta.get("id") or meta_path.parent.name)
        original_host = str(meta.get("environmentHost") or "")
        check("首次运行写入 environmentHost 锚点", bool(original_host), json.dumps(meta, ensure_ascii=False))
        if not original_host:
            return 1

        old_host = "OLD-PC|Microsoft Windows 10.0.19045|X64|tester"
        meta["environmentHost"] = old_host
        meta_path.write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"[INFO] session={session_id} meta={meta_path}")
        print(f"[INFO] simulated previous host={old_host}")

        code2, out2 = _run_jcc(jcc, ["-r", session_id, "-p", "继续刚才的会话并核对环境"], env, REPO_ROOT, workdir / "resume-run.log", args.timeout)
        print(f"[INFO] resume run exit={code2}")
        _print_log_hits("resume-run", out2, ["PERCEPTION-SITUATION", "PERCEPTION-ENV", "PERCEPTION]"])

        check("恢复同一会话命中会话恢复步骤", f"restored {session_id}" in out2, "日志缺少 SessionResume restored")
        check("恢复后探测为 Switched 且 changed=host", "env=Switched" in out2 and "changed=host" in out2, "日志缺少 env=Switched/changed=host")
        check("恢复后感知会话完成装配", "[PERCEPTION-SITUATION] wired" in out2, "日志缺少 wired")

        resumed = _read_json(meta_path)
        resumed_host = str(resumed.get("environmentHost") or "")
        print(f"[INFO] meta after resume: host={resumed_host}")
        check("锚点回写当前主机（不再保留 OLD-PC）", bool(resumed_host) and not resumed_host.startswith("OLD-PC"), resumed_host)
        check("锚点回写为首次运行识别出的当前主机", resumed_host == original_host, f"expected={original_host} actual={resumed_host}")
        check("同一会话 meta.json 未被替换为其他会话", str(resumed.get("id") or meta_path.parent.name) == session_id, json.dumps(resumed, ensure_ascii=False))
    finally:
        server.shutdown()
        server.server_close()

    if failures:
        print(f"[FAIL] 跨电脑切换验收失败 {len(failures)} 项: {failures}")
        return 1
    print("[OK] 跨电脑切换可重复 E2E 验收通过")
    return 0


if __name__ == "__main__":
    sys.exit(main())