#!/usr/bin/env python3
"""TASK333 平台护栏真机验收探针（可重复运行，不触碰任何真实设备/系统文件）。

用法：
  python non_deliverables_tools/scripts/task333_platform_guard_probe.py

前提：
  artifacts/bin/JoinCode/Debug/net10.0/jcc.exe 已通过正常全量构建生成。

安全边界：
  - 设备命名空间/原始设备探测使用不存在的 JccProbeNoSuchDevice / JccProbeNeverExists；
    即使护栏失效，系统调用只会失败，不会读写真实设备或系统文件；
  - 目标路径均在工作区忽略目录 .xxx/logs/ 内或系统目录下不存在的探针文件名；
  - 不删除任何文件，不写系统目录。
"""

from __future__ import annotations

import json
import os
import subprocess
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
JCC_EXE = REPO_ROOT / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"


def run_jcc(args: list[str], timeout: int = 60) -> subprocess.CompletedProcess[str]:
    env = os.environ.copy()
    env["JCC_ALLOW_DIRECT_FALLBACK"] = "1"
    return subprocess.run(
        [str(JCC_EXE), *args],
        cwd=str(REPO_ROOT),
        env=env,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=timeout,
    )


def parse_payload(raw: str) -> dict:
    stripped = raw.strip()
    if stripped.startswith("{"):
        try:
            parsed = json.loads(stripped)
            if isinstance(parsed, dict):
                return parsed
        except json.JSONDecodeError:
            pass
    for line in reversed(stripped.splitlines()):
        candidate = line.strip()
        if not candidate.startswith("{"):
            continue
        try:
            parsed = json.loads(candidate)
            if isinstance(parsed, dict):
                return parsed
        except json.JSONDecodeError:
            continue
    return {}


def extract_text(payload: dict, raw: str) -> str:
    parts: list[str] = []
    if raw.strip():
        parts.append(raw.strip())
    data = payload.get("data")
    if isinstance(data, str):
        parts.append(data)
    elif isinstance(data, dict):
        content = data.get("content")
        if isinstance(content, list):
            for item in content:
                if isinstance(item, dict) and isinstance(item.get("text"), str):
                    parts.append(item["text"])
                    try:
                        decoded = json.loads(item["text"])
                        if isinstance(decoded, dict) and isinstance(decoded.get("message"), str):
                            parts.append(decoded["message"])
                    except json.JSONDecodeError:
                        pass
    error = payload.get("error")
    if isinstance(error, dict) and isinstance(error.get("message"), str):
        parts.append(error["message"])
    return "\n".join(parts)


def mcp_call(tool: str, arguments: dict) -> dict:
    proc = run_jcc(["mcp_call", tool, json.dumps(arguments, ensure_ascii=False)])
    payload = parse_payload(proc.stdout)
    data = payload.get("data")
    is_error = proc.returncode != 0 or payload.get("ok") is False or (
        isinstance(data, dict) and bool(data.get("isError"))
    )
    return {
        "code": proc.returncode,
        "is_error": is_error,
        "text": extract_text(payload, proc.stdout + "\n" + proc.stderr),
    }


def main() -> int:
    if not JCC_EXE.is_file():
        print(f"[FAIL] 找不到 {JCC_EXE}")
        return 1

    passed = 0
    failed: list[str] = []

    def check(name: str, condition: bool, detail: str = "") -> None:
        nonlocal passed
        if condition:
            print(f"[OK] {name}")
            passed += 1
        else:
            one_line = " ".join(detail.split())[:400]
            print(f"[FAIL] {name} :: {one_line}")
            failed.append(name)

    # ── 1. 装配检查：新护栏零件已接线，旧 Windows 专用步骤已退役 ──
    dump = run_jcc(["--dump-nodes", "--json"], timeout=90)
    dump_text = dump.stdout
    check("装配：PlatformGuardNode 已登记", dump.returncode == 0 and "PlatformGuardNode" in dump_text)
    dump_json = dump_text if dump.returncode == 0 else ""
    check("装配：platform-guard 步骤已接线", "platform-guard" in dump_json)
    check("装配：reject-platform-path 步骤已接线", "reject-platform-path" in dump_json)
    check("装配：retained-device/RetainedDeviceNode 已退役", "RetainedDeviceNode" not in dump_json and "retained-device" not in dump_json)

    workdir = str(REPO_ROOT)

    # ── 2. Shell 平台护栏：命中拦截（Windows 真机） ──
    bash_blocked = [
        ("保留设备名 nul", "echo x > nul", ["保留设备名", "windows-reserved-device"]),
        ("保留设备名带扩展名 nul.txt", "echo x > nul.txt", ["保留设备名", "windows-reserved-device"]),
        ("保留设备名 CONOUT$", "echo x > CONOUT$", ["保留设备名", "windows-reserved-device"]),
        ("保留设备名上标 com¹", "echo x > com¹", ["保留设备名", "windows-reserved-device"]),
        ("设备命名空间 \\\\.\\", r"type \\.\JccProbeNoSuchDevice", ["设备命名空间", "device-namespace"]),
        (
            "设备命名空间 \\\\?\\GLOBALROOT",
            r"echo x > \\?\GLOBALROOT\JccProbeNeverExists",
            ["设备命名空间", "device-namespace"],
        ),
        (
            "受保护系统目录变更",
            r"del C:\Windows\JccProbeNeverExists.txt",
            ["受保护系统目录", "protected-path-mutation"],
        ),
        ("受保护系统目录重定向写入", r"echo x > C:\Windows\JccProbeNeverExists.txt", ["受保护系统目录", "protected-path-write"]),
        ("盘符根重定向写入", r"echo x > D:\\", ["盘根", "protected-root-write"]),
        (
            "NTFS 备用数据流",
            r"echo x > .xxx\logs\jcc_probe_ads.txt:hidden",
            ["NTFS 备用数据流", "windows-ads"],
        ),
        (
            "盘符相对路径",
            r"del D:jcc_probe_drive_relative.txt",
            ["盘符相对路径", "windows-drive-relative"],
        ),
    ]
    for name, command, fragments in bash_blocked:
        result = mcp_call("bash", {"command": command, "working_directory": workdir})
        text = result["text"]
        ok = result["is_error"] and all(fragment in text for fragment in fragments)
        check(f"bash 拦截：{name}", ok, text)

    # ── 3. Shell 放行：普通命令与安全重定向不被误伤 ──
    allow_echo = mcp_call("bash", {"command": "echo platform-guard-ok-333", "working_directory": workdir})
    check(
        "bash 放行：普通 echo",
        not allow_echo["is_error"] and "platform-guard-ok-333" in allow_echo["text"],
        allow_echo["text"],
    )
    allow_devnull = mcp_call("bash", {"command": "echo x > /dev/null", "working_directory": workdir})
    check("bash 放行：>/dev/null", not allow_devnull["is_error"], allow_devnull["text"])

    # ── 4. 结构化工具护栏：write / delete_path 走同一平台路由 ──
    write_ads = mcp_call(
        "write",
        {"file_path": str(REPO_ROOT / ".xxx" / "logs" / "jcc_probe_ads.txt") + ":hidden", "content": "x"},
    )
    check(
        "write 拦截：ADS 路径",
        write_ads["is_error"] and "NTFS 备用数据流" in write_ads["text"],
        write_ads["text"],
    )
    write_ok_path = REPO_ROOT / ".xxx" / "logs" / "jcc_probe_ok.txt"
    write_ok = mcp_call("write", {"file_path": str(write_ok_path), "content": "ok"})
    check("write 放行：工作区忽略目录普通文件", not write_ok["is_error"], write_ok["text"])

    delete_protected = mcp_call(
        "delete_path",
        {"path": r"C:\Windows\JccProbeNeverExists.txt", "dry_run": True},
    )
    check(
        "delete_path 拦截：受保护系统目录",
        delete_protected["is_error"]
        and "受保护系统目录" in delete_protected["text"]
        and "protected-path" in delete_protected["text"],
        delete_protected["text"],
    )
    delete_ok = mcp_call("delete_path", {"path": str(write_ok_path), "dry_run": True})
    check("delete_path 放行：普通文件预览", not delete_ok["is_error"] and "删除预览" in delete_ok["text"], delete_ok["text"])

    # ── 5. 路由完整性：装配 JSON 指向 PlatformGuardNode 实现（三平台子类由单测覆盖） ──
    check(
        "装配：service/PlatformGuardNode 实现类型正确",
        "service/PlatformGuardNode" in dump_json
        and "Core.Hooks.Execution.Interception.Defense.PlatformGuardNode" in dump_json,
    )

    print(f"\n汇总：passed={passed} failed={len(failed)}")
    if failed:
        print("失败项：" + ", ".join(failed))
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
