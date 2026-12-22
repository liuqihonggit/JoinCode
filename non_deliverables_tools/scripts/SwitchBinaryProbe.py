#!/usr/bin/env python3
"""二值真机验收采集器 — 对同一命令分别在开关关/开两态执行并输出差异（JCC-A 条例第十三条、第二十五条）。

用法:
  python non_deliverables_tools/scripts/SwitchBinaryProbe.py --flag Perception -- python -c "import os; print(os.environ.get('JCC_PERCEPTION'))"
  python non_deliverables_tools/scripts/SwitchBinaryProbe.py --env JCC_PERCEPTION --evidence out.json -- <命令...>
  python non_deliverables_tools/scripts/SwitchBinaryProbe.py --flag Perception --require-diff -- <命令...>

行为:
  - --flag 从 resources/config/feature_flags/*.yaml 的 flags 段解析对应环境变量名；--env 直接指定。
  - 先关（0）后开（1），同一输入各真机执行一次，原样捕获 stdout/stderr 与退出码。
  - 打印两态摘要与 unified diff；--evidence 写 JSON 证据（flag/env/command/两态结果/差异）。
  - 退出码 0 表示两态都执行完成且满足 --require-diff（如指定）；超时或开关不存在返回非 0。
"""
from __future__ import annotations

import argparse
import datetime as dt
import difflib
import json
import os
import pathlib
import re
import subprocess
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
FLAGS_DIR = REPO / "resources/config/feature_flags"


def find_flag_env(flag_key: str) -> str | None:
    """在 resources/config/feature_flags/*.yaml 的 flags 段按 key 查 env。"""
    for path in sorted(FLAGS_DIR.glob("*.yaml")):
        in_flags = False
        current: str | None = None
        for raw in path.read_text(encoding="utf-8").splitlines():
            stripped = raw.strip()
            if not stripped or stripped.startswith("#"):
                continue
            if not raw.startswith((" ", "\t")):
                in_flags = stripped == "flags:"
                current = None
                continue
            if not in_flags:
                continue
            m = re.match(r"^\s+-\s+key:\s*(.+?)\s*$", raw)
            if m:
                current = m.group(1).strip().strip('"\'')
                continue
            if current == flag_key:
                m = re.match(r"^\s+env:\s*(.+?)\s*$", raw)
                if m:
                    return m.group(1).strip().strip('"\'')
    return None


def run_once(command: list[str], env_name: str, env_value: str, timeout: int) -> dict:
    env = os.environ.copy()
    env[env_name] = env_value
    try:
        proc = subprocess.run(
            command,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            env=env,
            timeout=timeout,
        )
        return {
            "exit_code": proc.returncode,
            "stdout": proc.stdout,
            "stderr": proc.stderr,
            "timed_out": False,
        }
    except subprocess.TimeoutExpired as exc:
        stdout = exc.stdout.decode("utf-8", errors="replace") if isinstance(exc.stdout, bytes) else (exc.stdout or "")
        stderr = exc.stderr.decode("utf-8", errors="replace") if isinstance(exc.stderr, bytes) else (exc.stderr or "")
        return {"exit_code": None, "stdout": stdout, "stderr": stderr, "timed_out": True}


def unified_diff(old: str, new: str, label: str) -> str:
    return "".join(
        difflib.unified_diff(
            old.splitlines(keepends=True),
            new.splitlines(keepends=True),
            fromfile=f"{label}:off",
            tofile=f"{label}:on",
        )
    )


def main() -> int:
    parser = argparse.ArgumentParser(description="二值真机验收采集器（开关关→开两态执行与差异）")
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--flag", help="JccFeatureFlag key（从 feature_flags/*.yaml 查 env）")
    group.add_argument("--env", help="直接指定开关环境变量名（例如 JCC_PERCEPTION）")
    parser.add_argument("--evidence", help="可选：写入 JSON 证据文件路径")
    parser.add_argument("--timeout", type=int, default=120, help="单次命令超时秒数（默认 120）")
    parser.add_argument("--require-diff", action="store_true", help="两态输出完全一致时返回退出码 1")
    parser.add_argument("command", nargs=argparse.REMAINDER, help="-- 后的真实命令")
    args = parser.parse_args()

    command = list(args.command)
    if command and command[0] == "--":
        command = command[1:]
    if not command:
        parser.error("缺少真实命令：请在 -- 后给出要执行的命令")

    if args.flag:
        env_name = find_flag_env(args.flag)
        if not env_name:
            print(f"[FAIL] 未在 {FLAGS_DIR.relative_to(REPO)} 的 flags 段找到开关: {args.flag}", file=sys.stderr)
            return 2
        flag_label = args.flag
    else:
        env_name = args.env
        flag_label = args.env

    off = run_once(command, env_name, "0", args.timeout)
    on = run_once(command, env_name, "1", args.timeout)

    identical = (
        off["exit_code"] == on["exit_code"]
        and off["stdout"] == on["stdout"]
        and off["stderr"] == on["stderr"]
    )
    diff = unified_diff(off["stdout"], on["stdout"], "stdout") + unified_diff(off["stderr"], on["stderr"], "stderr")

    print(f"[PROBE] flag={flag_label} env={env_name} command={' '.join(command)}")
    print(f"[OFF] exit={off['exit_code']} timed_out={off['timed_out']} stdout={len(off['stdout'])}B stderr={len(off['stderr'])}B")
    print(f"[ON ] exit={on['exit_code']} timed_out={on['timed_out']} stdout={len(on['stdout'])}B stderr={len(on['stderr'])}B")
    if diff:
        print("--- diff (off -> on) ---")
        print(diff, end="")
    else:
        print("--- diff (off -> on): 两态输出完全一致 ---")

    evidence = {
        "timestamp": dt.datetime.now(dt.timezone.utc).isoformat(),
        "flag": flag_label,
        "env": env_name,
        "command": command,
        "off": off,
        "on": on,
        "identical": identical,
        "diff": diff,
    }
    if args.evidence:
        out = pathlib.Path(args.evidence)
        out.parent.mkdir(parents=True, exist_ok=True)
        out.write_text(json.dumps(evidence, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(f"[EVIDENCE] {out}")

    if off["timed_out"] or on["timed_out"]:
        return 1
    if args.require_diff and identical:
        print("[FAIL] --require-diff 要求两态输出存在差异，但实际完全一致", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
