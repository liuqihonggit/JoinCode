#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""开发期高频反馈启动预算测量（ADR 0186）。

口径：进程创建 -> 断言完成 -> 进程退出。每轮新进程，取 p95 与预算比较。

两种调用模式：
  1. fastrunner 模式（默认）：exe + `--case <case>`，测单用例冷启动（ADR0186）。
  2. 裸参数模式（`--raw-args`）：exe + 用户给定参数原样传递，不带 `--case` 前缀。
     用于测任意 CLI 子命令的进程启动开销，如 NativeAOT 产物的 `jcc.exe --version`
     （ADR0132「AOT 启动收益待 CI 补测」）。
"""

from __future__ import annotations

import argparse
import json
import math
import subprocess
import sys
import time
from datetime import date
from pathlib import Path


def percentile(sorted_values: list[float], ratio: float) -> float:
    if not sorted_values:
        return 0.0
    index = max(0, math.ceil(ratio * len(sorted_values)) - 1)
    return sorted_values[index]


def load_baseline(path: Path, suite: str) -> dict | None:
    if not path.is_file():
        return None
    document = json.loads(path.read_text(encoding="utf-8"))
    suites = document.get("suites")
    if isinstance(suites, dict):
        entry = suites.get(suite)
        return entry if isinstance(entry, dict) else None
    return document if "p95_ms" in document else None


def save_baseline(path: Path, suite: str, payload: dict) -> None:
    document: dict = {"suites": {}}
    if path.is_file():
        existing = json.loads(path.read_text(encoding="utf-8"))
        if isinstance(existing.get("suites"), dict):
            document = existing
    document["suites"][suite] = payload
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def main() -> int:
    parser = argparse.ArgumentParser(description="测量 fastrunner 单用例冷启动 p95")
    parser.add_argument("--exe", required=True, help="被测可执行文件（fastrunner 或任意 CLI）")
    parser.add_argument("--case", help="用例匹配串（fastrunner 模式必填；--raw-args 模式下作为展示标签）")
    parser.add_argument("--raw-args", nargs=argparse.REMAINDER,
                        help="裸参数模式：其后所有参数原样传给 exe，不再注入 --case（用于测 jcc.exe --version 等）")
    parser.add_argument("--suite", default="default", help="基线中的 suite 名")
    parser.add_argument("--runs", type=int, default=20, help="冷启动轮数（默认 20）")
    parser.add_argument("--budget-ms", type=int, default=2000, help="p95 预算（默认 2000）")
    parser.add_argument("--timeout", type=float, default=5.0, help="单轮硬超时秒数（默认 5）")
    parser.add_argument("--baseline", type=Path, help="基线 JSON")
    parser.add_argument("--update-baseline", action="store_true", help="用本次结果覆盖基线中对应 suite")
    parser.add_argument("--json", action="store_true", help="仅输出 JSON")
    args = parser.parse_args()

    exe = Path(args.exe)
    if not exe.is_file():
        print(f"找不到可执行文件: {exe}", file=sys.stderr)
        return 2
    if args.runs < 1:
        print("--runs 必须为正整数", file=sys.stderr)
        return 2

    raw_mode = args.raw_args is not None
    if raw_mode:
        # 裸参数模式：允许 --raw-args 后为空（测无参启动），但要求有 --suite 或 --case 作展示标签。
        command = [str(exe), *args.raw_args]
        label = args.case or " ".join(args.raw_args) or "(no args)"
    else:
        if not args.case:
            print("fastrunner 模式必须提供 --case（或用 --raw-args 走裸参数模式）", file=sys.stderr)
            return 2
        command = [str(exe), "--case", args.case]
        label = args.case

    samples: list[float] = []
    for round_index in range(args.runs):
        started = time.perf_counter()
        try:
            completed = subprocess.run(
                command,
                capture_output=True,
                text=True,
                timeout=args.timeout,
            )
        except subprocess.TimeoutExpired:
            print(f"第 {round_index + 1} 轮超时（>{args.timeout}s），终止测量", file=sys.stderr)
            return 1
        elapsed_ms = (time.perf_counter() - started) * 1000.0
        if completed.returncode != 0:
            print(f"第 {round_index + 1} 轮退出码 {completed.returncode}", file=sys.stderr)
            print(completed.stdout, file=sys.stderr)
            print(completed.stderr, file=sys.stderr)
            return 1
        samples.append(elapsed_ms)

    ordered = sorted(samples)
    p50 = percentile(ordered, 0.50)
    p95 = percentile(ordered, 0.95)
    maximum = ordered[-1]
    budget_exceeded = p95 > args.budget_ms

    baseline_p95 = None
    delta = None
    regression = False
    if args.baseline:
        baseline = load_baseline(args.baseline, args.suite)
        if baseline is not None:
            baseline_p95 = baseline.get("p95_ms")
            if baseline_p95 is not None:
                delta = p95 - baseline_p95
                regression = baseline_p95 > 0 and delta > baseline_p95 * 0.2

    payload = {
        "suite": args.suite,
        "case": label,
        "mode": "raw-args" if raw_mode else "fastrunner",
        "exe": str(exe).replace("\\", "/"),
        "runs": args.runs,
        "p50_ms": round(p50, 1),
        "p95_ms": round(p95, 1),
        "max_ms": round(maximum, 1),
        "budget_ms": args.budget_ms,
        "baseline_p95_ms": baseline_p95,
        "delta_ms": None if delta is None else round(delta, 1),
        "regression_warning": regression,
        "passed": not budget_exceeded,
        "measured_at": date.today().isoformat(),
    }

    if args.update_baseline and args.baseline:
        save_baseline(args.baseline, args.suite, payload)

    if args.json:
        print(json.dumps(payload, ensure_ascii=False))
    else:
        print(
            f"suite={args.suite} runs={args.runs} p50={payload['p50_ms']}ms "
            f"p95={payload['p95_ms']}ms max={payload['max_ms']}ms "
            f"budget={args.budget_ms}ms result={'PASS' if payload['passed'] else 'FAIL'}"
        )
        if delta is not None:
            print(f"baseline_p95={baseline_p95}ms delta={payload['delta_ms']}ms")
        if regression:
            print("警告: p95 相对基线回退超过 20%，请在 PR 描述中解释", file=sys.stderr)

    return 0 if payload["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())