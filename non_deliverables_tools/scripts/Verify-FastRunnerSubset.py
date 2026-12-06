#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""校验 fastrunner 用例集是正式测试集的子集（ADR 0186）。

防止第二宿主悄悄少跑：fast 用例集必须全部能在正式 vstest 列表中找到。
"""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from pathlib import Path

TEST_LINE = re.compile(r"^\s{4}(\S+?)(?:\s*\(.*)?$")


def normalize(fully_qualified: str) -> str:
    parts = fully_qualified.split(".")
    return ".".join(parts[-2:]) if len(parts) >= 2 else fully_qualified


def runner_cases(exe: Path) -> set[str]:
    completed = subprocess.run(
        [str(exe), "--list", "--json"],
        capture_output=True,
        text=True,
        timeout=30,
    )
    if completed.returncode != 0:
        raise RuntimeError(f"runner --list 失败: {completed.stderr}")
    payload = json.loads(completed.stdout)
    return {normalize(name) for name in payload["cases"]}


def official_cases(test_dll: Path) -> set[str]:
    completed = subprocess.run(
        ["dotnet", "vstest", str(test_dll), "--ListTests"],
        capture_output=True,
        text=True,
        timeout=120,
    )
    if completed.returncode != 0:
        raise RuntimeError(f"vstest --ListTests 失败: {completed.stderr}")
    names: set[str] = set()
    for line in completed.stdout.splitlines():
        match = TEST_LINE.match(line)
        if match:
            names.add(normalize(match.group(1).split("(")[0]))
    return names


def main() -> int:
    parser = argparse.ArgumentParser(description="校验 fastrunner 用例集是正式测试集的子集")
    parser.add_argument("--exe", required=True, help="fastrunner 可执行文件")
    parser.add_argument("--test-dll", required=True, help="正式测试程序集")
    parser.add_argument("--json", action="store_true", help="仅输出 JSON")
    args = parser.parse_args()

    try:
        fast = runner_cases(Path(args.exe))
        official = official_cases(Path(args.test_dll))
    except (RuntimeError, subprocess.TimeoutExpired, json.JSONDecodeError) as error:
        print(f"门禁执行失败: {error}", file=sys.stderr)
        return 2

    missing = sorted(fast - official)
    payload = {
        "fast_cases": len(fast),
        "official_cases": len(official),
        "missing": missing,
        "passed": not missing and bool(fast),
    }

    if args.json:
        print(json.dumps(payload, ensure_ascii=False))
    else:
        print(
            f"fast={payload['fast_cases']} official={payload['official_cases']} "
            f"result={'PASS' if payload['passed'] else 'FAIL'}"
        )
        for name in missing:
            print(f"不在正式测试集: {name}")

    return 0 if payload["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())