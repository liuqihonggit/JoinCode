#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""CI 耗时采集与汇总。

数据来源：GitHub Actions REST API（经由 `jcc gh api` 通道，复用其鉴权）。
采集 run / job / step 三级真实起止时间，输出：
  - 各 workflow 的端到端墙钟、队列等待、job 内耗时
  - 各 job 的中位数 / p90 / 样本数
  - 最慢的 step（占比、是否重复出现在多个 job）
  - 同一 run 内 job 的串行/并行关系

用法:
  python scripts/verification/ci-timing/ci_timing_report.py --runs 20
"""

from __future__ import annotations

import argparse
import json
import os
import statistics
import subprocess
import sys
from datetime import datetime
from pathlib import Path
from typing import Any

REPO = "liuqihonggit/JoinCode"


def resolve_jcc() -> str:
    """解析 jcc 可执行文件。

    bash 包装脚本会把调用转发到 jcc.d/<分支>/jcc.exe；Python 的 CreateProcess
    不会解析 bash 脚本，因此这里按包装器同样的优先级自行定位。
    """
    candidates: list[Path] = []
    env_exe = os.environ.get("JCC_EXE")
    if env_exe:
        candidates.append(Path(env_exe))
    root = Path(os.environ.get("JCC_DIR", Path.home() / "bin" / "jcc.d"))
    branch = os.environ.get("JCC_BRANCH")
    if branch:
        candidates.append(root / branch / "jcc.exe")
    candidates += [root / "dev" / "jcc.exe", root / "main" / "jcc.exe"]
    candidates += sorted(root.glob("*/jcc.exe"))
    for candidate in candidates:
        if candidate.is_file():
            return str(candidate)
    raise RuntimeError(f"找不到 jcc.exe（已查 {root}/{{dev,main,*/}}/jcc.exe）")


JCC = resolve_jcc()


def gh_api(path: str) -> dict[str, Any]:
    """调用 jcc gh api，返回解析后的 JSON。"""
    proc = subprocess.run(
        [JCC, "gh", "api", path],
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    if proc.returncode != 0:
        raise RuntimeError(f"gh api 失败: {path}\n{proc.stderr[:500]}")
    out = proc.stdout.strip()
    start = out.find("{")
    if start < 0:
        raise RuntimeError(f"gh api 未返回 JSON: {path}\n{out[:300]}")
    return json.loads(out[start:])


def parse_ts(value: str | None) -> datetime | None:
    if not value:
        return None
    return datetime.fromisoformat(value.replace("Z", "+00:00"))


def secs(begin: datetime | None, end: datetime | None) -> float | None:
    if begin is None or end is None:
        return None
    return max((end - begin).total_seconds(), 0.0)


def fmt(value: float | None) -> str:
    if value is None:
        return "-"
    if value < 90:
        return f"{value:.0f}s"
    return f"{value / 60:.1f}m"


def summarize(values: list[float]) -> dict[str, float | int]:
    if not values:
        return {"n": 0}
    ordered = sorted(values)
    idx = min(len(ordered) - 1, int(round(0.9 * (len(ordered) - 1))))
    return {
        "n": len(values),
        "median": statistics.median(ordered),
        "p90": ordered[idx],
        "min": ordered[0],
        "max": ordered[-1],
        "total": sum(ordered),
    }


def collect(run_limit: int) -> dict[str, Any]:
    runs_payload = gh_api(
        f"repos/{REPO}/actions/runs?per_page={run_limit}&exclude_pull_requests=false"
    )
    runs = runs_payload.get("workflow_runs", [])
    sys.stderr.write(f"采集 {len(runs)} 个 run 的 job/step 明细...\n")

    collected: list[dict[str, Any]] = []
    for i, run in enumerate(runs, 1):
        run_id = run["id"]
        jobs_payload = gh_api(f"repos/{REPO}/actions/runs/{run_id}/jobs?per_page=100")
        jobs = []
        for job in jobs_payload.get("jobs", []):
            started = parse_ts(job.get("started_at"))
            completed = parse_ts(job.get("completed_at"))
            steps = []
            for step in job.get("steps") or []:
                s0 = parse_ts(step.get("started_at"))
                s1 = parse_ts(step.get("completed_at"))
                steps.append(
                    {
                        "number": step.get("number"),
                        "name": step.get("name"),
                        "conclusion": step.get("conclusion"),
                        "duration": secs(s0, s1),
                    }
                )
            jobs.append(
                {
                    "name": job.get("name"),
                    "conclusion": job.get("conclusion"),
                    "started_at": job.get("started_at"),
                    "completed_at": job.get("completed_at"),
                    "duration": secs(started, completed),
                    "queue_delay": secs(parse_ts(run.get("run_started_at")), started),
                    "runner": job.get("runner_name"),
                    "steps": steps,
                }
            )

        collected.append(
            {
                "id": run_id,
                "workflow": run.get("name"),
                "path": run.get("path"),
                "event": run.get("event"),
                "run_number": run.get("run_number"),
                "attempt": run.get("run_attempt"),
                "conclusion": run.get("conclusion"),
                "created_at": run.get("created_at"),
                "run_started_at": run.get("run_started_at"),
                "updated_at": run.get("updated_at"),
                "wall_clock": secs(parse_ts(run.get("run_started_at")), parse_ts(run.get("updated_at"))),
                "jobs": jobs,
            }
        )
        sys.stderr.write(f"  [{i}/{len(runs)}] run #{run.get('run_number')} {run.get('name')}\n")

    return {"collected_at": datetime.now().isoformat(), "runs": collected}


def report(data: dict[str, Any]) -> str:
    runs = data["runs"]
    lines: list[str] = []
    add = lines.append

    add("# CI 耗时实测报告")
    add("")
    add(f"- 采集时间：{data['collected_at'][:19]}")
    add(f"- 样本：GitHub Actions 最近 {len(runs)} 次 run")
    add("")

    # ---- 1. 每个 run 的端到端 ----
    add("## 1. 端到端墙钟（run 级）")
    add("")
    add("| run | workflow | 事件 | 结论 | attempt | 墙钟 | 最慢 job | 该 job 耗时 |")
    add("|---|---|---|---|---|---|---|---|")
    for run in runs:
        jobs = [j for j in run["jobs"] if j.get("duration")]
        slowest = max(jobs, key=lambda j: j["duration"]) if jobs else None
        add(
            f"| #{run['run_number']} | {run['workflow']} | {run['event']} | {run['conclusion']} | "
            f"{run['attempt']} | {fmt(run['wall_clock'])} | "
            f"{(slowest or {}).get('name', '-')} | {fmt((slowest or {}).get('duration'))} |"
        )
    add("")

    # ---- 2. workflow 级汇总 ----
    add("## 2. workflow 级汇总")
    add("")
    add("| workflow | run 数 | 墙钟中位 | 墙钟 p90 | 最长 | 累计 |")
    add("|---|---|---|---|---|---|")
    by_wf: dict[str, list[float]] = {}
    for run in runs:
        if run["wall_clock"] is not None:
            by_wf.setdefault(run["workflow"], []).append(run["wall_clock"])
    for name, values in sorted(by_wf.items(), key=lambda kv: -statistics.median(kv[1])):
        s = summarize(values)
        add(
            f"| {name} | {s['n']} | {fmt(s['median'])} | {fmt(s['p90'])} | "
            f"{fmt(s['max'])} | {fmt(s['total'])} |"
        )
    add("")

    # ---- 3. job 级汇总 ----
    add("## 3. job 级汇总（按中位耗时降序）")
    add("")
    add("| job | 样本 | 耗时中位 | p90 | 最长 | 队列等待中位 | 主要 runner |")
    add("|---|---|---|---|---|---|---|")
    by_job: dict[str, list[dict[str, Any]]] = {}
    for run in runs:
        for job in run["jobs"]:
            if job.get("duration") is not None:
                by_job.setdefault(job["name"], []).append(job)
    for name, jobs in sorted(
        by_job.items(),
        key=lambda kv: -statistics.median([j["duration"] for j in kv[1]]),
    ):
        durations = [j["duration"] for j in jobs]
        s = summarize(durations)
        queues = [j["queue_delay"] for j in jobs if j.get("queue_delay") is not None]
        runners = {j.get("runner") for j in jobs if j.get("runner")}
        add(
            f"| {name} | {s['n']} | {fmt(s['median'])} | {fmt(s['p90'])} | {fmt(s['max'])} | "
            f"{fmt(statistics.median(queues)) if queues else '-'} | "
            f"{', '.join(sorted(runners)) or '-'} |"
        )
    add("")

    # ---- 4. step 热点 ----
    add("## 4. step 热点（最慢 25 个，按单次最长）")
    add("")
    add("| job | step | 单次最长 | 出现次数 | 累计 |")
    add("|---|---|---|---|---|")
    by_step: dict[tuple[str, str], list[float]] = {}
    for run in runs:
        for job in run["jobs"]:
            for step in job.get("steps") or []:
                if step.get("duration") is not None:
                    key = (job["name"], step["name"])
                    by_step.setdefault(key, []).append(step["duration"])
    ranked = sorted(by_step.items(), key=lambda kv: -max(kv[1]))[:25]
    for (job_name, step_name), values in ranked:
        add(
            f"| {job_name} | {step_name} | {fmt(max(values))} | {len(values)} | {fmt(sum(values))} |"
        )
    add("")

    # ---- 5. 同一 run 内 job 并行度 ----
    add("## 5. 并行度：每个 run 里 job 的实际重叠情况")
    add("")
    add("| run | job 数 | 各 job 耗时合计(串行上界) | 实际墙钟 | 并行收益 | 最晚开始 job |")
    add("|---|---|---|---|---|---|")
    for run in runs:
        jobs = [j for j in run["jobs"] if j.get("started_at") and j.get("completed_at")]
        if not jobs or run["wall_clock"] is None:
            continue
        serial = sum(j["duration"] for j in jobs)
        latest = max(jobs, key=lambda j: j["started_at"])
        add(
            f"| #{run['run_number']} | {len(jobs)} | {fmt(serial)} | {fmt(run['wall_clock'])} | "
            f"{fmt(serial - run['wall_clock'])} | {latest['name']} ({latest['started_at'][11:19]}) |"
        )
    add("")

    return "\n".join(lines)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--runs", type=int, default=15)
    parser.add_argument("--json", default=None, help="原始数据输出路径")
    parser.add_argument("--md", default=None, help="Markdown 报告输出路径")
    args = parser.parse_args()

    data = collect(args.runs)
    text = report(data)
    if args.json:
        with open(args.json, "w", encoding="utf-8") as fh:
            json.dump(data, fh, ensure_ascii=False, indent=2)
    if args.md:
        with open(args.md, "w", encoding="utf-8") as fh:
            fh.write(text)
    print(text)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
