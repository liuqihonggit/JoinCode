#!/usr/bin/env python3
"""DSG082 P3 指标汇总：读取上下文交接台账与任务实验记录，按 §6.2/§6.3 出汇总与判据。

用法:
  python non_deliverables_tools/scripts/Summarize-ContextHandoffExperiment.py \
      --ledger .xxx/ctx-handoff-p1/final-p2c/B/ledger.jsonl .xxx/ctx-handoff-p1/final-p3-d/D/ledger.jsonl \
      --tasks .xxx/logs/context-handoff/tasks.jsonl

台账输入（系统自动写出的 ledger.jsonl，可选多个文件或目录）：
  每行 JSON，字段 arm(A/B/C/D) / mode / checkpointTokens / checkpointFieldsComplete /
  archiveId / switchResult / fallbackReason / elapsedMs。

任务输入（tasks.jsonl，可选；每任务每臂一行，按 taskId 配对）：
  {"runId":"...","arm":"A|B|C|D","commit":"...","model":"...","taskId":"T01",
   "passed":true,"repeatedToolCalls":2,"totalTokens":120000,"wallClockSec":340.5,
   "recallCalls":0,"recallHits":0}
  判据只用 tasks.jsonl；未提供或每臂不足 30 个长任务时结论为「数据不足」，不得替代真实实验。
"""
from __future__ import annotations

import argparse
import json
import math
import statistics
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
ARMS = ("A", "B", "C", "D")


def percentile(values: list[float], p: float) -> float:
    if not values:
        return 0.0
    ordered = sorted(values)
    idx = min(len(ordered) - 1, max(0, math.ceil(p * len(ordered)) - 1))
    return ordered[idx]


def load_jsonl(paths: list[Path]) -> list[dict]:
    rows: list[dict] = []
    for path in paths:
        if path.is_dir():
            files = sorted(path.rglob("*.jsonl"))
        elif path.exists():
            files = [path]
        else:
            print(f"[warn] 跳过不存在的输入: {path}", file=sys.stderr)
            continue
        for file in files:
            for lineno, line in enumerate(file.read_text(encoding="utf-8", errors="replace").splitlines(), 1):
                line = line.strip()
                if not line:
                    continue
                try:
                    obj = json.loads(line)
                except json.JSONDecodeError as ex:
                    print(f"[warn] {file}:{lineno} 非 JSON，已跳过: {ex}", file=sys.stderr)
                    continue
                if isinstance(obj, dict):
                    rows.append(obj)
    return rows


def summarize_ledger(rows: list[dict]) -> list[str]:
    lines = ["## 交接台账汇总", "", "| 臂 | 条数 | 字段完整率 | 切窗/影子成功率 | 回退率 | checkpoint tokens 均值 | 耗时 p50/p95 ms |",
             "|---|---|---|---|---|---|---|"]
    for arm in ARMS:
        items = [r for r in rows if str(r.get("arm", "")).upper() == arm]
        if not items:
            lines.append(f"| {arm} | 0 | - | - | - | - | - |")
            continue
        complete = sum(1 for r in items if r.get("checkpointFieldsComplete") == 8) / len(items)
        ok_states = {"window_switched", "shadow_recorded"}
        ok = sum(1 for r in items if r.get("switchResult") in ok_states) / len(items)
        fallback = sum(1 for r in items if r.get("switchResult") == "fallback_legacy") / len(items)
        tokens = [float(r.get("checkpointTokens") or 0) for r in items]
        elapsed = [float(r.get("elapsedMs") or 0) for r in items]
        lines.append(
            f"| {arm} | {len(items)} | {complete:.0%} | {ok:.0%} | {fallback:.0%} | "
            f"{statistics.mean(tokens):.0f} | {percentile(elapsed, 0.50):.0f}/{percentile(elapsed, 0.95):.0f} |")
    lines.append("")
    return lines


def p95(values: list[float]) -> float:
    return percentile(values, 0.95)


def paired_delta(tasks: list[dict], arm_x: str, arm_y: str, field: str) -> tuple[int, float, float, float]:
    """返回 (配对数, x-y 均值, 95%CI 下界, 95%CI 上界)。"""
    xs = {r["taskId"]: r for r in tasks if str(r.get("arm", "")).upper() == arm_x}
    ys = {r["taskId"]: r for r in tasks if str(r.get("arm", "")).upper() == arm_y}
    diffs = []
    for tid in sorted(set(xs) & set(ys)):
        if field in xs[tid] and field in ys[tid]:
            diffs.append(float(xs[tid][field]) - float(ys[tid][field]))
    n = len(diffs)
    if n == 0:
        return 0, 0.0, 0.0, 0.0
    mean = statistics.mean(diffs)
    if n == 1:
        return n, mean, mean, mean
    sd = statistics.stdev(diffs)
    half = 1.96 * sd / math.sqrt(n)
    return n, mean, mean - half, mean + half


def mean_of(tasks: list[dict], arm: str, field: str) -> float | None:
    vals = [float(r[field]) for r in tasks if str(r.get("arm", "")).upper() == arm and field in r]
    return statistics.mean(vals) if vals else None


def summarize_tasks(ledger: list[dict], tasks: list[dict], min_per_arm: int) -> list[str]:
    lines = ["## 任务实验结果与 §6.3 判据", "", "| 臂 | 任务数 | 通过率 | 平均重复工具调用 | 平均 token | p95 时延 s | recall 调用/命中 |",
             "|---|---|---|---|---|---|---|"]
    for arm in ARMS:
        items = [r for r in tasks if str(r.get("arm", "")).upper() == arm]
        if not items:
            lines.append(f"| {arm} | 0 | - | - | - | - | - |")
            continue
        passed = [1.0 if r.get("passed") else 0.0 for r in items]
        rep = mean_of(items, arm, "repeatedToolCalls")
        tok = mean_of(items, arm, "totalTokens")
        wall = [float(r["wallClockSec"]) for r in items if "wallClockSec" in r]
        calls = sum(float(r.get("recallCalls") or 0) for r in items)
        hits = sum(float(r.get("recallHits") or 0) for r in items)
        lines.append(
            f"| {arm} | {len(items)} | {statistics.mean(passed):.1%} | "
            f"{'-' if rep is None else f'{rep:.1f}'} | {'-' if tok is None else f'{tok:.0f}'} | "
            f"{'-' if not wall else f'{p95(wall):.1f}'} | {calls:.0f}/{hits:.0f} |")
    lines.append("")
    if not tasks:
        lines.extend(["结论：数据不足（未提供 tasks.jsonl，30 任务实验未执行）。", ""])
        return lines
    counts = {arm: sum(1 for r in tasks if str(r.get("arm", "")).upper() == arm) for arm in ARMS}
    insufficient = [f"{arm}={counts[arm]}" for arm in ARMS if counts[arm] < min_per_arm]
    if insufficient:
        lines.append(f"样本门槛：每臂至少 {min_per_arm} 个长任务；当前不足：{', '.join(insufficient)}。")
        lines.append("结论：数据不足（未达样本门槛，不得出采纳/保留结论）。")
        lines.append("")
        return lines

    c_items = [r for r in tasks if str(r.get("arm", "")).upper() == "C"]
    complete_ratio = sum(1 for r in c_items if r.get("checkpointFieldsComplete") == 8) / len(c_items) if c_items else 0.0
    lines.append(f"- C 臂文档字段完整率：{complete_ratio:.0%}（放量门槛 ≥ 90%）")

    b_ledger = [r for r in ledger if str(r.get("arm", "")).upper() == "B"]
    fallback_rate = (sum(1 for r in b_ledger if r.get("switchResult") == "fallback_legacy") / len(b_ledger)) if b_ledger else 0.0
    lines.append(f"- B 臂切窗失败回退率（台账，n={len(b_ledger)}）：{fallback_rate:.1%}（红线 > 5%；无台账时按 0 计，需人工复核）")

    n, delta, lo, hi = paired_delta(tasks, "B", "A", "passed")
    lines.append(f"- B−A 验收通过率差（配对 n={n}）：{delta * 100:+.1f} 个百分点，95% CI [{lo * 100:+.1f}, {hi * 100:+.1f}]")
    rep_a, rep_b = mean_of(tasks, "A", "repeatedToolCalls"), mean_of(tasks, "B", "repeatedToolCalls")
    rep_drop = (rep_a - rep_b) / rep_a if rep_a and rep_b is not None else None
    tok_a, tok_b = mean_of(tasks, "A", "totalTokens"), mean_of(tasks, "B", "totalTokens")
    tok_rise = (tok_b - tok_a) / tok_a if tok_a and tok_b is not None else None
    wall_a = [float(r["wallClockSec"]) for r in tasks if str(r.get("arm", "")).upper() == "A" and "wallClockSec" in r]
    wall_b = [float(r["wallClockSec"]) for r in tasks if str(r.get("arm", "")).upper() == "B" and "wallClockSec" in r]
    wall_rise = (p95(wall_b) - p95(wall_a)) / p95(wall_a) if wall_a and wall_b and p95(wall_a) > 0 else None
    lines.append(f"- B 重复工具调用下降：{'-' if rep_drop is None else f'{rep_drop:.1%}'}；token 上升：{'-' if tok_rise is None else f'{tok_rise:.1%}'}；p95 时延上升：{'-' if wall_rise is None else f'{wall_rise:.1%}'}")

    n_bd, attr_delta, attr_lo, attr_hi = paired_delta(tasks, "B", "D", "passed")
    lines.append(f"- B−D 通过率差（档案检索贡献，n={n_bd}）：{attr_delta * 100:+.1f} 个百分点，95% CI [{attr_lo * 100:+.1f}, {attr_hi * 100:+.1f}]")

    above_ten = delta >= 0.10
    non_inferior = lo > 0
    rep_ok = rep_drop is not None and rep_drop >= 0.30
    guard_ok = tok_rise is not None and wall_rise is not None and tok_rise <= 0.10 and wall_rise <= 0.20
    if not b_ledger:
        verdict = "数据不足（缺少 B 臂台账，无法核验切窗回退率与暴露记录）"
    elif complete_ratio < 0.90:
        verdict = "暂缓：C 臂字段完整率未达 90%，不允许进入 B 放量"
    elif fallback_rate > 0.05:
        verdict = "保留双轨：B 臂切窗失败回退率 > 5%"
    elif (above_ten or (non_inferior and rep_ok)) and guard_ok:
        verdict = "采纳 Handoff（满足 §6.3 判据，仍需人工复核实验暴露记录）"
    else:
        verdict = "保留双轨（未满足 §6.3 采纳判据）"
    lines.append(f"结论：{verdict}。")
    lines.append("")
    return lines


def default_ledger_paths() -> list[Path]:
    return [REPO / ".xxx/logs/context-handoff/ledger.jsonl"]


def main() -> int:
    parser = argparse.ArgumentParser(description="DSG082 上下文交接实验指标汇总")
    parser.add_argument("--ledger", nargs="*", type=Path, help="台账 jsonl 文件或目录（默认仓库 .xxx/logs/context-handoff/ledger.jsonl）")
    parser.add_argument("--tasks", type=Path, help="任务实验结果 jsonl（可选）")
    parser.add_argument("--min-per-arm", type=int, default=30, help="每臂最少任务数（默认 30）")
    parser.add_argument("--json-out", type=Path, help="可选：把汇总与原始输入计数写入 JSON")
    args = parser.parse_args()

    ledger_paths = args.ledger if args.ledger else default_ledger_paths()
    ledger = load_jsonl(ledger_paths)
    tasks = load_jsonl([args.tasks]) if args.tasks else []
    lines = ["# DSG082 上下文交接实验汇总", ""]
    lines += summarize_ledger(ledger)
    lines += summarize_tasks(ledger, tasks, args.min_per_arm)
    print("\n".join(lines))
    if args.json_out:
        args.json_out.parent.mkdir(parents=True, exist_ok=True)
        args.json_out.write_text(json.dumps(
            {"ledgerCount": len(ledger), "taskCount": len(tasks), "markdown": "\n".join(lines)},
            ensure_ascii=False, indent=2), encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())
