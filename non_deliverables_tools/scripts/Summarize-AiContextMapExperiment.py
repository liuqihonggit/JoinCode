#!/usr/bin/env python3
"""DSG084 P4 指标汇总：读取 AI 斜杠/上下文地图台账与任务实验记录，按 §7.3 判据出汇总与结论。

用法:
  python non_deliverables_tools/scripts/Summarize-AiContextMapExperiment.py \
      --slash-ledger .xxx/logs/ai-slash/ledger.jsonl \
      --map-ledger .xxx/logs/context-map/ledger.jsonl \
      --tasks .xxx/logs/ai-context-map/tasks.jsonl
  python non_deliverables_tools/scripts/Summarize-AiContextMapExperiment.py --selftest

台账输入（系统自动写出的 ledger.jsonl，可选多个文件或目录）：
  slash ledger 每行含 arm(A/B/C/D 或 Legacy/Shadow/MapFold/MapFoldNoRetrieval) /
  command / state / elapsedMs / reason。
  map ledger 每行含 arm / trigger / state / chunkCount / rootMapId / pointerInjected /
  fallbackReason / elapsedMs。

任务输入（tasks.jsonl，每任务每臂一行，跨臂同 taskId 配对）：
  {"runId":"...","arm":"A|B|C|D","commit":"...","model":"...","taskId":"T01",
   "longTask":true,"passed":true,
   "userReexplainCount":1,"repeatedFileReadCount":2,"repeatedFailedCommandCount":1,
   "aiCompactRequests":1,"aiCompactSwitches":1,"turnInterruptions":0,"pairingErrors":0,
   "compactionTokens":14000,"compactionElapsedMs":900,"compactionFallbacks":0,
   "firstTurnToolDescChars":4200,"slashSchemaChars":450,"slashCommandsInFirstTurn":0,
   "recallCalls":3,"recallHits":3,"recallReturnTokensMax":3200,
   "indexWriteFailed":false,"pointerInjectionFailed":false}
  判据只用 tasks.jsonl；未提供或每臂不足 30 个长任务时结论为「数据不足」，不得替代真实实验。
  真实 30 任务实验缺模型凭据时必须记录阻塞，不得用合成数据伪造结论。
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
ARM_ALIASES = {
    "A": "A", "LEGACY": "A",
    "B": "B", "SHADOW": "B",
    "C": "C", "MAPFOLD": "C",
    "D": "D", "MAPFOLDNORETRIEVAL": "D",
}
FORGETTING_FIELDS = ("userReexplainCount", "repeatedFileReadCount", "repeatedFailedCommandCount")
REQUIRED_TASK_FIELDS = (
    "passed", *FORGETTING_FIELDS,
    "aiCompactRequests", "aiCompactSwitches", "turnInterruptions", "pairingErrors",
    "compactionTokens", "compactionElapsedMs",
    "firstTurnToolDescChars", "slashSchemaChars", "slashCommandsInFirstTurn",
    "recallCalls", "recallHits", "recallReturnTokensMax",
)


def normalize_arm(value: object) -> str:
    text = str(value or "").strip()
    if text.upper() in ARMS:
        return text.upper()
    return ARM_ALIASES.get(text.replace(" ", "").upper(), text.upper() or "?")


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


def summarize_slash_ledger(rows: list[dict]) -> list[str]:
    lines = ["## 斜杠调用台账汇总", "", "| 臂 | 条数 | completed | 影子记录 | 拒绝/回退 | 平均耗时 ms |",
             "|---|---|---|---|---|---|"]
    for arm in ARMS:
        items = [r for r in rows if normalize_arm(r.get("arm")) == arm]
        if not items:
            lines.append(f"| {arm} | 0 | - | - | - | - |")
            continue
        completed = sum(1 for r in items if str(r.get("state", "")).lower() == "completed")
        shadow = sum(1 for r in items if str(r.get("state", "")).lower() in {"shadowrecorded", "shadow_recorded"})
        rejected = sum(1 for r in items if str(r.get("state", "")).lower() in {"rejected", "fallback_legacy"})
        elapsed = [float(r.get("elapsedMs") or 0) for r in items]
        lines.append(f"| {arm} | {len(items)} | {completed} | {shadow} | {rejected} | {statistics.mean(elapsed):.0f} |")
    lines.append("")
    return lines


def summarize_map_ledger(rows: list[dict]) -> list[str]:
    lines = ["## 上下文地图台账汇总", "", "| 臂 | 条数 | 切窗 | 影子 | 回退 | 指针注入率 | 平均 chunks | 耗时 p50/p95 ms |",
             "|---|---|---|---|---|---|---|---|"]
    for arm in ARMS:
        items = [r for r in rows if normalize_arm(r.get("arm")) == arm]
        if not items:
            lines.append(f"| {arm} | 0 | - | - | - | - | - | - |")
            continue
        switched = sum(1 for r in items if r.get("state") == "window_switched")
        shadow = sum(1 for r in items if r.get("state") == "shadow_recorded")
        fallback = sum(1 for r in items if r.get("state") == "fallback_legacy")
        pointer = sum(1 for r in items if r.get("pointerInjected") is True) / len(items)
        chunks = [float(r.get("chunkCount") or 0) for r in items]
        elapsed = [float(r.get("elapsedMs") or 0) for r in items]
        lines.append(
            f"| {arm} | {len(items)} | {switched} | {shadow} | {fallback} | {pointer:.0%} | "
            f"{statistics.mean(chunks):.1f} | {percentile(elapsed, 0.50):.0f}/{percentile(elapsed, 0.95):.0f} |")
    lines.append("")
    return lines


def paired_delta(tasks: list[dict], arm_x: str, arm_y: str, field: str) -> tuple[int, float, float, float]:
    """返回 (配对数, x-y 均值, 95%CI 下界, 95%CI 上界)。"""
    xs = {str(r["taskId"]): r for r in tasks if normalize_arm(r.get("arm")) == arm_x}
    ys = {str(r["taskId"]): r for r in tasks if normalize_arm(r.get("arm")) == arm_y}
    diffs = []
    for tid in sorted(set(xs) & set(ys)):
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
    vals = [float(r[field]) for r in tasks if normalize_arm(r.get("arm")) == arm]
    return statistics.mean(vals) if vals else None


def forgetting_total(row: dict) -> float:
    return sum(float(row[field]) for field in FORGETTING_FIELDS)


def missing_fields(tasks: list[dict]) -> list[str]:
    missing: set[str] = set()
    for row in tasks:
        for field in REQUIRED_TASK_FIELDS:
            if field not in row or row[field] is None:
                missing.add(field)
    return sorted(missing)


def analyze(tasks: list[dict], min_per_arm: int = 30) -> dict:
    """按 §7.3 判据计算验收结果；缺数据/缺字段一律不得判采纳。"""
    counts = {arm: sum(1 for r in tasks if normalize_arm(r.get("arm")) == arm) for arm in ARMS}
    result: dict = {
        "counts": counts,
        "checks": {},
        "metrics": {},
        "criteria": {},
        "verdict": "",
    }
    if not tasks:
        result["verdict"] = "数据不足（未提供 tasks.jsonl，四臂 30 任务实验未执行）"
        return result
    insufficient = [f"{arm}={counts[arm]}" for arm in ARMS if counts[arm] < min_per_arm]
    if insufficient:
        result["verdict"] = f"数据不足（每臂至少 {min_per_arm} 个长任务；当前不足：{', '.join(insufficient)}）"
        return result
    missing = missing_fields(tasks)
    if missing:
        result["checks"]["required_fields"] = False
        result["verdict"] = f"数据不足（任务记录缺字段：{', '.join(missing)}；不得判采纳）"
        return result
    result["checks"]["required_fields"] = True

    c_items = [r for r in tasks if normalize_arm(r.get("arm")) == "C"]
    d_items = [r for r in tasks if normalize_arm(r.get("arm")) == "D"]

    # H1：C 的 AI 主动压缩成功切窗率 ≥ 95%，回合中断/配对错误 = 0。
    requests = sum(float(r["aiCompactRequests"]) for r in c_items)
    switches = sum(float(r["aiCompactSwitches"]) for r in c_items)
    success_rate = switches / requests if requests > 0 else 0.0
    interruptions = sum(float(r["turnInterruptions"]) for r in c_items)
    pairing_errors = sum(float(r["pairingErrors"]) for r in c_items)
    h1 = requests > 0 and success_rate >= 0.95 and interruptions == 0 and pairing_errors == 0
    result["criteria"]["H1"] = h1
    result["metrics"].update({
        "cCompactRequests": requests, "cCompactSwitches": switches,
        "cSwitchSuccessRate": success_rate, "cTurnInterruptions": interruptions, "cPairingErrors": pairing_errors,
    })

    # H2：C 相对 A 的三项遗忘合计下降 ≥ 30%，验收通过率非劣（配对差 ≥ 0 且 95%CI 不跨 0）。
    n_ca, delta_ca, lo_ca, hi_ca = paired_delta(tasks, "C", "A", "passed")
    forget_a = statistics.mean(forgetting_total(r) for r in tasks if normalize_arm(r.get("arm")) == "A")
    forget_c = statistics.mean(forgetting_total(r) for r in c_items)
    forget_drop = (forget_a - forget_c) / forget_a if forget_a > 0 else None
    pass_non_inferior = n_ca > 0 and delta_ca >= 0 and lo_ca > 0
    h2 = forget_drop is not None and forget_drop >= 0.30 and pass_non_inferior
    result["criteria"]["H2"] = h2
    result["metrics"].update({
        "cMinusAPassPairs": n_ca, "cMinusAPassDelta": delta_ca, "cMinusAPassCiLow": lo_ca, "cMinusAPassCiHigh": hi_ca,
        "forgetA": forget_a, "forgetC": forget_c, "forgetDropCA": forget_drop,
    })

    # H3：C 首轮工具描述相对 A 的最大配对增幅 ≤ 600 字符；slash schema ≤ 600；97 命令零逐条出现。
    a_by_id = {str(r["taskId"]): r for r in tasks if normalize_arm(r.get("arm")) == "A"}
    desc_diffs = [float(r["firstTurnToolDescChars"]) - float(a_by_id[str(r["taskId"])]["firstTurnToolDescChars"])
                  for r in c_items if str(r["taskId"]) in a_by_id]
    desc_delta_max = max(desc_diffs) if desc_diffs else None
    schema_max = max(float(r["slashSchemaChars"]) for r in c_items)
    leaked = sum(float(r["slashCommandsInFirstTurn"]) for r in c_items)
    h3 = desc_delta_max is not None and desc_delta_max <= 600 and schema_max <= 600 and leaked == 0
    result["criteria"]["H3"] = h3
    result["metrics"].update({
        "firstTurnDescDeltaMax": desc_delta_max, "slashSchemaCharsMax": schema_max,
        "slashCommandsInFirstTurn": leaked,
    })

    # H4：压缩阶段 token ≤ A 单次摘要 1.5x；recall 返回 ≤ 4K token；命中率 ≥ 70%；p95 耗时增幅 ≤ 20%。
    comp_tokens_a = mean_of(tasks, "A", "compactionTokens") or 0.0
    comp_tokens_c = mean_of(c_items, "C", "compactionTokens") or 0.0
    token_ratio = comp_tokens_c / comp_tokens_a if comp_tokens_a > 0 else None
    elapsed_a = [float(r["compactionElapsedMs"]) for r in tasks if normalize_arm(r.get("arm")) == "A"]
    elapsed_c = [float(r["compactionElapsedMs"]) for r in c_items]
    p95_a = percentile(elapsed_a, 0.95)
    p95_c = percentile(elapsed_c, 0.95)
    p95_rise = (p95_c - p95_a) / p95_a if p95_a > 0 else None
    recall_calls = sum(float(r["recallCalls"]) for r in c_items)
    recall_hits = sum(float(r["recallHits"]) for r in c_items)
    hit_rate = recall_hits / recall_calls if recall_calls > 0 and recall_hits <= recall_calls else None
    recall_max = max(float(r["recallReturnTokensMax"]) for r in c_items)
    h4 = (token_ratio is not None and token_ratio <= 1.5
          and p95_rise is not None and p95_rise <= 0.20
          and hit_rate is not None and hit_rate >= 0.70
          and recall_max <= 4000)
    result["criteria"]["H4"] = h4
    result["metrics"].update({
        "compactionTokenRatioCvsA": token_ratio,
        "compactionElapsedP95A": p95_a, "compactionElapsedP95C": p95_c, "compactionElapsedP95Rise": p95_rise,
        "recallCalls": recall_calls, "recallHits": recall_hits, "recallHitRate": hit_rate,
        "recallReturnTokensMax": recall_max,
    })

    # 归因：C 相对 D 的遗忘下降须复现 ≥ 30%，且 C 验收通过率不低于 D（配对差 ≥ 0 且 CI 下界 ≥ 0）。
    n_cd, delta_cd, lo_cd, hi_cd = paired_delta(tasks, "C", "D", "passed")
    forget_d = statistics.mean(forgetting_total(r) for r in d_items) if d_items else 0.0
    forget_drop_cd = (forget_d - forget_c) / forget_d if forget_d > 0 else None
    attribution = (forget_drop_cd is not None and forget_drop_cd >= 0.30
                   and n_cd > 0 and delta_cd >= 0 and lo_cd >= 0)
    result["criteria"]["attribution"] = attribution
    result["metrics"].update({
        "forgetD": forget_d, "forgetDropCD": forget_drop_cd,
        "cMinusDPassPairs": n_cd, "cMinusDPassDelta": delta_cd, "cMinusDPassCiLow": lo_cd, "cMinusDPassCiHigh": hi_cd,
    })

    # 保留双轨红线：回退率 > 5% 或索引/指针写入失败率 > 1%。
    fallbacks = sum(float(r.get("compactionFallbacks") or 0) for r in c_items)
    fallback_rate = fallbacks / requests if requests > 0 else None
    structure_failures = sum(1 for r in c_items
                             if r.get("indexWriteFailed") is True or r.get("pointerInjectionFailed") is True)
    structure_failure_rate = structure_failures / len(c_items)
    result["metrics"].update({
        "compactionFallbackRate": fallback_rate,
        "indexOrPointerFailureRate": structure_failure_rate,
    })

    reasons: list[str] = []
    if fallback_rate is not None and fallback_rate > 0.05:
        reasons.append(f"回退率 {fallback_rate:.1%} > 5%")
    if structure_failure_rate > 0.01:
        reasons.append(f"索引/指针写入失败率 {structure_failure_rate:.1%} > 1%")
    if not h1:
        reasons.append("H1 未达（AI 主动压缩成功切窗率 <95% 或存在回合中断/配对错误）")
    if not h2:
        reasons.append("H2 未达（遗忘指标下降 <30% 或验收通过率非劣未成立）")
    if not h3:
        reasons.append("H3 未达（首轮工具描述增幅 >600 字符 / slash schema >600 / 97 命令泄漏）")
    if not h4:
        reasons.append("H4 未达（压缩 token >1.5x / recall 返回 >4K / 命中率 <70% / p95 耗时增幅 >20%）")
    if not attribution:
        reasons.append("C vs D 未复现检索贡献（遗忘下降 <30% 或通过率低于 D）")
    if not reasons:
        result["verdict"] = "采纳（H1-H4 全部成立且 C vs D 复现检索贡献；仍需人工复核实验暴露记录）"
    elif fallback_rate is not None and fallback_rate > 0.05 or structure_failure_rate > 0.01:
        result["verdict"] = "保留双轨（触发红线：" + "；".join(reasons) + "）"
    else:
        result["verdict"] = "保留双轨（未达 §7.3 判据：" + "；".join(reasons) + "）"
    return result


def summarize_tasks(tasks: list[dict], min_per_arm: int) -> tuple[list[str], dict]:
    analysis = analyze(tasks, min_per_arm)
    lines = ["## 任务实验结果与 §7.3 判据", "",
             "| 臂 | 任务数 | 通过率 | 平均遗忘合计 | 平均压缩 token | p95 压缩耗时 ms | recall 调用/命中 |",
             "|---|---|---|---|---|---|---|"]
    for arm in ARMS:
        items = [r for r in tasks if normalize_arm(r.get("arm")) == arm]
        if not items:
            lines.append(f"| {arm} | 0 | - | - | - | - | - |")
            continue
        passed = sum(1 for r in items if r.get("passed")) / len(items)
        forget = statistics.mean(forgetting_total(r) for r in items) if all(
            all(f in r for f in FORGETTING_FIELDS) for r in items) else None
        tokens = statistics.mean(float(r["compactionTokens"]) for r in items) if all("compactionTokens" in r for r in items) else None
        elapsed = [float(r["compactionElapsedMs"]) for r in items if "compactionElapsedMs" in r]
        calls = sum(float(r.get("recallCalls") or 0) for r in items)
        hits = sum(float(r.get("recallHits") or 0) for r in items)
        lines.append(
            f"| {arm} | {len(items)} | {passed:.1%} | {'-' if forget is None else f'{forget:.1f}'} | "
            f"{'-' if tokens is None else f'{tokens:.0f}'} | {'-' if not elapsed else f'{percentile(elapsed, 0.95):.0f}'} | "
            f"{calls:.0f}/{hits:.0f} |")
    lines.append("")
    metrics = analysis.get("metrics") or {}
    if metrics:
        lines.append("### 判据计算")
        lines.append(f"- H1：C 主动压缩成功切窗率 {metrics['cSwitchSuccessRate']:.1%}（请求 {metrics['cCompactRequests']:.0f} / 切窗 {metrics['cCompactSwitches']:.0f}），"
                     f"回合中断 {metrics['cTurnInterruptions']:.0f}；配对错误 {metrics['cPairingErrors']:.0f}")
        drop_ca = metrics["forgetDropCA"]
        lines.append(f"- H2：C−A 遗忘合计下降 {'-' if drop_ca is None else f'{drop_ca:.1%}'}（A={metrics['forgetA']:.1f}，C={metrics['forgetC']:.1f}）；"
                     f"通过率差 {metrics['cMinusAPassDelta'] * 100:+.1f} 个百分点，95% CI [{metrics['cMinusAPassCiLow'] * 100:+.1f}, {metrics['cMinusAPassCiHigh'] * 100:+.1f}]（配对 n={metrics['cMinusAPassPairs']}）")
        desc_max = metrics["firstTurnDescDeltaMax"]
        lines.append(f"- H3：首轮工具描述最大配对增幅 {'-' if desc_max is None else f'{desc_max:.0f}'} 字符（上限 600）；"
                     f"slash schema 最大 {metrics['slashSchemaCharsMax']:.0f} 字符；97 命令泄漏 {metrics['slashCommandsInFirstTurn']:.0f} 次")
        ratio = metrics["compactionTokenRatioCvsA"]
        rise = metrics["compactionElapsedP95Rise"]
        rate = metrics["recallHitRate"]
        lines.append(f"- H4：压缩 token 比 C/A {'-' if ratio is None else f'{ratio:.2f}x'}（上限 1.5x）；p95 耗时增幅 "
                     f"{'-' if rise is None else f'{rise:.1%}'}（上限 20%）；recall 命中率 {'-' if rate is None else f'{rate:.1%}'}（下限 70%）；"
                     f"单次返回最大 {metrics['recallReturnTokensMax']:.0f} token（上限 4000）")
        drop_cd = metrics["forgetDropCD"]
        lines.append(f"- 归因：C−D 遗忘合计下降 {'-' if drop_cd is None else f'{drop_cd:.1%}'}（D={metrics['forgetD']:.1f}）；"
                     f"通过率差 {metrics['cMinusDPassDelta'] * 100:+.1f} 个百分点，95% CI [{metrics['cMinusDPassCiLow'] * 100:+.1f}, {metrics['cMinusDPassCiHigh'] * 100:+.1f}]（配对 n={metrics['cMinusDPassPairs']}）")
        fb = metrics["compactionFallbackRate"]
        lines.append(f"- 红线：回退率 {'-' if fb is None else f'{fb:.1%}'}（红线 >5%）；索引/指针写入失败率 {metrics['indexOrPointerFailureRate']:.1%}（红线 >1%）")
        lines.append("")
    lines.append(f"结论：{analysis['verdict']}。")
    lines.append("")
    return lines, analysis


def selftest() -> int:
    def make_tasks() -> list[dict]:
        tasks: list[dict] = []
        for i in range(30):
            tid = f"T{i + 1:02d}"
            tasks.append({
                "runId": f"run-A-{tid}", "arm": "A", "commit": "abc", "model": "mock", "taskId": tid,
                "longTask": True, "passed": i < 24,
                "userReexplainCount": 4, "repeatedFileReadCount": 6, "repeatedFailedCommandCount": 5,
                "aiCompactRequests": 1, "aiCompactSwitches": 0, "turnInterruptions": 0, "pairingErrors": 0,
                "compactionTokens": 12000, "compactionElapsedMs": 1000, "compactionFallbacks": 0,
                "firstTurnToolDescChars": 3500, "slashSchemaChars": 0, "slashCommandsInFirstTurn": 0,
                "recallCalls": 0, "recallHits": 0, "recallReturnTokensMax": 0,
                "indexWriteFailed": False, "pointerInjectionFailed": False,
            })
            tasks.append({
                "runId": f"run-B-{tid}", "arm": "B", "commit": "abc", "model": "mock", "taskId": tid,
                "longTask": True, "passed": i < 24,
                "userReexplainCount": 4, "repeatedFileReadCount": 6, "repeatedFailedCommandCount": 5,
                "aiCompactRequests": 1, "aiCompactSwitches": 0, "turnInterruptions": 0, "pairingErrors": 0,
                "compactionTokens": 12000, "compactionElapsedMs": 1000, "compactionFallbacks": 0,
                "firstTurnToolDescChars": 3950, "slashSchemaChars": 450, "slashCommandsInFirstTurn": 0,
                "recallCalls": 0, "recallHits": 0, "recallReturnTokensMax": 0,
                "indexWriteFailed": False, "pointerInjectionFailed": False,
            })
            tasks.append({
                "runId": f"run-C-{tid}", "arm": "C", "commit": "abc", "model": "mock", "taskId": tid,
                "longTask": True, "passed": True,
                "userReexplainCount": 2, "repeatedFileReadCount": 2, "repeatedFailedCommandCount": 2,
                "aiCompactRequests": 1, "aiCompactSwitches": 1, "turnInterruptions": 0, "pairingErrors": 0,
                "compactionTokens": 14000, "compactionElapsedMs": 1040, "compactionFallbacks": 0,
                "firstTurnToolDescChars": 3950, "slashSchemaChars": 450, "slashCommandsInFirstTurn": 0,
                "recallCalls": 2, "recallHits": 2, "recallReturnTokensMax": 1500,
                "indexWriteFailed": False, "pointerInjectionFailed": False,
            })
            tasks.append({
                "runId": f"run-D-{tid}", "arm": "D", "commit": "abc", "model": "mock", "taskId": tid,
                "longTask": True, "passed": i < 24,
                "userReexplainCount": 4, "repeatedFileReadCount": 6, "repeatedFailedCommandCount": 5,
                "aiCompactRequests": 1, "aiCompactSwitches": 1, "turnInterruptions": 0, "pairingErrors": 0,
                "compactionTokens": 14000, "compactionElapsedMs": 1040, "compactionFallbacks": 0,
                "firstTurnToolDescChars": 3950, "slashSchemaChars": 450, "slashCommandsInFirstTurn": 0,
                "recallCalls": 0, "recallHits": 0, "recallReturnTokensMax": 0,
                "indexWriteFailed": False, "pointerInjectionFailed": False,
            })
        return tasks

    def mutate(tasks: list[dict], arm: str, **updates) -> None:
        for row in tasks:
            if row["arm"] == arm:
                row.update(updates)

    base = make_tasks()
    good = analyze(base)
    assert good["verdict"].startswith("采纳"), good
    assert all(good["criteria"].values()), good["criteria"]

    empty = analyze([])
    assert empty["verdict"].startswith("数据不足"), empty
    short = analyze([r for r in base if not (r["taskId"] == "T30")])
    assert short["verdict"].startswith("数据不足"), short

    missing = [dict(r) for r in base]
    for r in missing:
        if r["arm"] == "C" and r["taskId"] == "T01":
            del r["recallHits"]
    miss = analyze(missing)
    assert miss["verdict"].startswith("数据不足") and "recallHits" in miss["verdict"], miss

    h1 = make_tasks()
    mutate(h1, "C", aiCompactSwitches=0)
    for r in h1:
        if r["arm"] == "C" and int(r["taskId"][1:]) <= 28:  # 28/30 = 93.3% < 95%
            r["aiCompactSwitches"] = 1
    res_h1 = analyze(h1)
    assert res_h1["verdict"].startswith("保留双轨") and not res_h1["criteria"]["H1"], res_h1

    h2 = make_tasks()
    mutate(h2, "C", userReexplainCount=3, repeatedFileReadCount=3, repeatedFailedCommandCount=4)  # 10/15 -> 33%? drop 33% passes; use 11
    mutate(h2, "C", userReexplainCount=3, repeatedFileReadCount=4, repeatedFailedCommandCount=4)  # 11/15 -> 26.7%
    res_h2 = analyze(h2)
    assert res_h2["verdict"].startswith("保留双轨") and not res_h2["criteria"]["H2"], res_h2

    h2p = make_tasks()
    for r in h2p:
        if r["arm"] == "C" and int(r["taskId"][1:]) <= 5:
            r["passed"] = False
    res_h2p = analyze(h2p)
    assert not res_h2p["verdict"].startswith("采纳"), res_h2p

    h3 = make_tasks()
    for r in h3:
        if r["arm"] == "C" and r["taskId"] == "T01":
            r["firstTurnToolDescChars"] = 4200
    res_h3 = analyze(h3)
    assert res_h3["verdict"].startswith("保留双轨") and not res_h3["criteria"]["H3"], res_h3

    leak = make_tasks()
    for r in leak:
        if r["arm"] == "C" and r["taskId"] == "T01":
            r["slashCommandsInFirstTurn"] = 97
    assert not analyze(leak)["criteria"]["H3"]

    h4 = make_tasks()
    mutate(h4, "C", compactionTokens=19000)  # 1.58x A
    assert not analyze(h4)["criteria"]["H4"] and analyze(h4)["verdict"].startswith("保留双轨")

    hit = make_tasks()
    mutate(hit, "C", recallCalls=10, recallHits=6)
    assert not analyze(hit)["criteria"]["H4"]

    ret = make_tasks()
    for r in ret:
        if r["arm"] == "C" and r["taskId"] == "T01":
            r["recallReturnTokensMax"] = 4001
    assert not analyze(ret)["criteria"]["H4"]

    elapsed = make_tasks()
    mutate(elapsed, "C", compactionElapsedMs=1300)
    assert not analyze(elapsed)["criteria"]["H4"]

    attr = make_tasks()
    mutate(attr, "D", userReexplainCount=2, repeatedFileReadCount=2, repeatedFailedCommandCount=2)
    res_attr = analyze(attr)
    assert res_attr["verdict"].startswith("保留双轨") and not res_attr["criteria"]["attribution"], res_attr

    fb = make_tasks()
    for r in fb:
        if r["arm"] == "C" and r["taskId"] in {"T01", "T02"}:
            r["compactionFallbacks"] = 1
    res_fb = analyze(fb)
    assert res_fb["verdict"].startswith("保留双轨") and res_fb["metrics"]["compactionFallbackRate"] > 0.05, res_fb

    idx = make_tasks()
    for r in idx:
        if r["arm"] == "C" and r["taskId"] == "T01":
            r["indexWriteFailed"] = True
    res_idx = analyze(idx)
    assert res_idx["verdict"].startswith("保留双轨") and res_idx["metrics"]["indexOrPointerFailureRate"] > 0.01, res_idx

    # 台账别名归一：Legacy/Shadow/MapFold/MapFoldNoRetrieval 映射到 A/B/C/D。
    assert [normalize_arm(x) for x in ("Legacy", "Shadow", "MapFold", "MapFoldNoRetrieval")] == ["A", "B", "C", "D"]

    print("[OK] Summarize-AiContextMapExperiment selftest: 18 项断言通过"
          "（好数据/样本不足/缺字段/H1-H4/归因/回退与索引红线/异常数据不误判）")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="DSG084 AI 斜杠与上下文地图实验指标汇总")
    parser.add_argument("--slash-ledger", nargs="*", type=Path, default=[], help="AI 斜杠台账 jsonl 文件或目录")
    parser.add_argument("--map-ledger", nargs="*", type=Path, default=[], help="上下文地图台账 jsonl 文件或目录")
    parser.add_argument("--tasks", type=Path, help="任务实验结果 jsonl（可选）")
    parser.add_argument("--min-per-arm", type=int, default=30, help="每臂最少任务数（默认 30）")
    parser.add_argument("--json-out", type=Path, help="可选：把汇总与判据计算写入 JSON")
    parser.add_argument("--selftest", action="store_true", help="运行合成数据判据自测")
    args = parser.parse_args()
    if args.selftest:
        return selftest()

    slash_paths = args.slash_ledger or [REPO / ".xxx/logs/ai-slash/ledger.jsonl"]
    map_paths = args.map_ledger or [REPO / ".xxx/logs/context-map/ledger.jsonl"]
    slash = load_jsonl(slash_paths)
    map_rows = load_jsonl(map_paths)
    tasks = load_jsonl([args.tasks]) if args.tasks else []
    lines = ["# DSG084 AI 斜杠与上下文地图实验汇总", ""]
    lines += summarize_slash_ledger(slash)
    lines += summarize_map_ledger(map_rows)
    task_lines, analysis = summarize_tasks(tasks, args.min_per_arm)
    lines += task_lines
    print("\n".join(lines))
    if args.json_out:
        args.json_out.parent.mkdir(parents=True, exist_ok=True)
        args.json_out.write_text(json.dumps(
            {"slashLedgerCount": len(slash), "mapLedgerCount": len(map_rows),
             "taskCount": len(tasks), "analysis": analysis, "markdown": "\n".join(lines)},
            ensure_ascii=False, indent=2), encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())
