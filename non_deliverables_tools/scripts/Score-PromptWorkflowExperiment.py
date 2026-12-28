#!/usr/bin/env python3
"""DSG083 提示词工作流倒置实验评分汇总：读取盲评 scores.jsonl，输出指标表与预设判据结论。

scores.jsonl 每任务每臂一行（由评审者按 transcript 与任务验收清单盲评填写）：
  {"taskId":"P01","arm":"A","passed":true,
   "acceptancePlanFirst":true,"evidenceComplete":true,"missedVerification":false,
   "screenshotRequired":false,"screenshotProvided":false,
   "humanInteractionSteps":1,"humanFollowups":0,"staticGateFirstPass":true,
   "totalTokens":12000,"turns":6,"wallClockSec":180.5}

判据（DSG083 §4）：
  - 每臂样本数不足 min-per-arm → 数据不足，不得出采纳结论；
  - H1/H4：C−A 一次交付通过率 ≥ 10pp、C 漏验率 ≤ A、C token 增幅 ≤ 20%；
  - B−A / C−B 仅报告差异，用于顺序/总纲归因，不在样本不足时下结论。

用法:
  python non_deliverables_tools/scripts/Score-PromptWorkflowExperiment.py --scores .xxx/logs/prompt-workflow/scores.jsonl
  python non_deliverables_tools/scripts/Score-PromptWorkflowExperiment.py --self-test
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

ARMS = ("A", "B", "C")


def load_scores(paths: list[Path]) -> list[dict]:
    rows: list[dict] = []
    for path in paths:
        if not path.exists():
            print(f"[warn] 跳过不存在的评分文件: {path}", file=sys.stderr)
            continue
        for lineno, raw in enumerate(path.read_text(encoding="utf-8", errors="replace").splitlines(), 1):
            line = raw.strip()
            if not line or line.startswith("#"):
                continue
            try:
                row = json.loads(line)
            except json.JSONDecodeError as ex:
                print(f"[warn] {path}:{lineno} 非 JSON，已跳过: {ex}", file=sys.stderr)
                continue
            if isinstance(row, dict):
                rows.append(row)
    return rows


def pct(part: int, total: int) -> float | None:
    return part / total if total else None


def mean(values: list[float]) -> float | None:
    return sum(values) / len(values) if values else None


def fmt_pct(v: float | None) -> str:
    return "-" if v is None else f"{v:.1%}"


def fmt_int(v: float | None) -> str:
    return "-" if v is None else f"{v:.1f}"


def fmt_delta_pct(v: float | None) -> str:
    return "-" if v is None else f"{v * 100:+.1f}pp"


def arm_rows(rows: list[dict], arm: str) -> list[dict]:
    return [r for r in rows if str(r.get("arm", "")).upper() == arm]


def metric_rate(items: list[dict], key: str) -> float | None:
    if not items:
        return None
    return sum(1 for r in items if r.get(key) is True) / len(items)


def mean_field(items: list[dict], key: str) -> float | None:
    values = [float(r[key]) for r in items if key in r and r[key] is not None]
    return mean(values)


def paired_delta(rows: list[dict], arm_x: str, arm_y: str, key: str = "passed") -> tuple[int, float | None]:
    xs = {r["taskId"]: r.get(key) for r in arm_rows(rows, arm_x) if "taskId" in r}
    ys = {r["taskId"]: r.get(key) for r in arm_rows(rows, arm_y) if "taskId" in r}
    shared = sorted(set(xs) & set(ys))
    if not shared:
        return 0, None
    deltas = [float(bool(xs[t])) - float(bool(ys[t])) for t in shared]
    return len(shared), mean(deltas)


def summarize(rows: list[dict], min_per_arm: int) -> list[str]:
    lines = ["## 各臂指标", "", "| 臂 | n | 一次交付通过率 | 首动前验收方式 | 证据完整率 | 漏验率 | 界面截图率 | 人类交互步骤率 | 静态闸门首跑通过率 | 平均 token | 平均回合 | 平均耗时(s) |",
             "|---|---|---|---|---|---|---|---|---|---|---|---|"]
    for arm in ARMS:
        items = arm_rows(rows, arm)
        n = len(items)
        if n == 0:
            lines.append(f"| {arm} | 0 | - | - | - | - | - | - | - | - | - | - |")
            continue
        passed = pct(sum(1 for r in items if r.get("passed") is True), n)
        plan_first = metric_rate(items, "acceptancePlanFirst")
        evidence = metric_rate(items, "evidenceComplete")
        missed = metric_rate(items, "missedVerification")
        ui_items = [r for r in items if r.get("screenshotRequired") is True]
        screenshot = pct(sum(1 for r in ui_items if r.get("screenshotProvided") is True), len(ui_items)) if ui_items else None
        human_steps = pct(sum(1 for r in items if (r.get("humanInteractionSteps") or 0) > 0), n)
        gate = metric_rate(items, "staticGateFirstPass")
        tokens = mean_field(items, "totalTokens")
        turns = mean_field(items, "turns")
        wall = mean_field(items, "wallClockSec")
        lines.append(
            f"| {arm} | {n} | {fmt_pct(passed)} | {fmt_pct(plan_first)} | {fmt_pct(evidence)} | "
            f"{fmt_pct(missed)} | {fmt_pct(screenshot)} | {fmt_pct(human_steps)} | {fmt_pct(gate)} | "
            f"{fmt_int(tokens)} | {fmt_int(turns)} | {fmt_int(wall)} |"
        )

    lines += ["", "## 配对差异（仅共享 taskId）", ""]
    for left, right in (("B", "A"), ("C", "A"), ("C", "B")):
        n, delta = paired_delta(rows, left, right, "passed")
        lines.append(f"- {left}−{right} 一次交付通过率差（配对 n={n}）：{fmt_delta_pct(delta)}")

    counts = {arm: len(arm_rows(rows, arm)) for arm in ARMS}
    lines += ["", "## 预设结论", ""]
    if any(count < min_per_arm for count in counts.values()):
        lines.append(
            "- 结论：数据不足（需要 A/B/C 各 ≥ "
            f"{min_per_arm} 个配对任务；当前 A={counts['A']} B={counts['B']} C={counts['C']}）。"
            "不得用未达样本门槛或合成数据替代真实实验结论。"
        )
        return lines

    c_items, a_items = arm_rows(rows, "C"), arm_rows(rows, "A")
    n_ca, delta_ca = paired_delta(rows, "C", "A", "passed")
    c_missed = metric_rate(c_items, "missedVerification") or 0.0
    a_missed = metric_rate(a_items, "missedVerification") or 0.0
    c_tokens, a_tokens = mean_field(c_items, "totalTokens"), mean_field(a_items, "totalTokens")
    cost_rise = (c_tokens - a_tokens) / a_tokens if c_tokens is not None and a_tokens else None
    token_ok = cost_rise is None or cost_rise <= 0.20
    lines.append(f"- C−A 配对通过率差：{fmt_delta_pct(delta_ca)}（H1 阈值 ≥ +10.0pp，n={n_ca}）")
    lines.append(f"- C 漏验率 {fmt_pct(c_missed)} vs A {fmt_pct(a_missed)}（要求 C ≤ A）")
    lines.append(f"- C token 增幅：{'-' if cost_rise is None else f'{cost_rise:+.1%}'}（H4 阈值 ≤ +20%）")
    if (delta_ca is not None and delta_ca >= 0.10 and c_missed <= a_missed and token_ok):
        lines.append("- 结论：支持 H1/H4（C 相对 A 达到预设判据；仍需按 DSG083 做 AAB/ABBA 复跑并人工复核暴露记录）。")
    elif delta_ca is not None and delta_ca > 0:
        lines.append("- 结论：保留双轨（有正向趋势但未达预设阈值或护栏未过，不宣称采纳）。")
    else:
        lines.append("- 结论：保留双轨（未满足 DSG083 §4 判据）。")
    return lines


def self_test() -> int:
    def row(arm: str, task: str, passed: bool, missed: bool = False, tokens: int = 100) -> dict:
        return {
            "arm": arm, "taskId": task, "passed": passed,
            "acceptancePlanFirst": passed, "evidenceComplete": passed,
            "missedVerification": missed, "staticGateFirstPass": True,
            "totalTokens": tokens, "turns": 5, "wallClockSec": 60.0,
        }

    small = [row(arm, f"T{i:02d}", True) for arm in ARMS for i in range(5)]
    small_out = "\n".join(summarize(small, 30))
    assert "数据不足" in small_out, small_out

    big = []
    for i in range(30):
        big.append(row("A", f"T{i:02d}", i < 15))
        big.append(row("B", f"T{i:02d}", i < 21))
        big.append(row("C", f"T{i:02d}", i < 27, tokens=110))
    big_out = "\n".join(summarize(big, 30))
    assert "支持 H1/H4" in big_out, big_out

    guarded = []
    for i in range(30):
        guarded.append(row("A", f"T{i:02d}", i < 15))
        guarded.append(row("B", f"T{i:02d}", i < 21))
        guarded.append(row("C", f"T{i:02d}", i < 27, tokens=200))
    guarded_out = "\n".join(summarize(guarded, 30))
    assert "保留双轨" in guarded_out and "支持 H1/H4" not in guarded_out, guarded_out
    print("[SELF-TEST] Score-PromptWorkflowExperiment OK（样本门槛/正向判据/成本护栏）")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="DSG083 提示词工作流倒置实验评分汇总")
    parser.add_argument("--scores", nargs="*", type=Path, help="盲评 scores.jsonl（可多个）")
    parser.add_argument("--min-per-arm", type=int, default=30, help="每臂最少任务数（默认 30）")
    parser.add_argument("--out", type=Path, help="可选：写入 Markdown 汇总文件")
    parser.add_argument("--self-test", action="store_true", help="仅运行内置判据自测")
    args = parser.parse_args()
    if args.self_test:
        return self_test()
    if not args.scores:
        parser.error("需要 --scores 或 --self-test")
    rows = load_scores(args.scores)
    lines = ["# DSG083 提示词工作流倒置实验汇总", ""] + summarize(rows, args.min_per_arm)
    text = "\n".join(lines)
    print(text)
    if args.out:
        args.out.parent.mkdir(parents=True, exist_ok=True)
        args.out.write_text(text + "\n", encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())