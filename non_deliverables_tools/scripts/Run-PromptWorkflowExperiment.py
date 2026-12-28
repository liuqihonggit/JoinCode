#!/usr/bin/env python3
"""DSG083 提示词工作流倒置实验运行器：按臂切换环境变量，在隔离工作区逐任务调用 jcc。

设计约束：
  - 臂只通过进程环境变量切换（A 默认 / B 纯顺序 / C 完整），不修改提示词正文或配置。
  - 每个任务在每个臂使用独立 git clone 工作区，避免前一次运行改动污染下一次。
  - 仅采集原始轨迹与 [PROMPT-PLAN] 诊断行；通过/评分由 Score-PromptWorkflowExperiment.py 读取盲评结果。

用法:
  python non_deliverables_tools/scripts/Run-PromptWorkflowExperiment.py --dry-run
  python non_deliverables_tools/scripts/Run-PromptWorkflowExperiment.py --arms A,B,C --smoke-only
  python non_deliverables_tools/scripts/Run-PromptWorkflowExperiment.py --arms A,B,C \
      --out .xxx/logs/prompt-workflow/main

注意：真实运行需要可用的模型凭据；`--dry-run` 不调用模型也不创建工作区。
"""
from __future__ import annotations

import argparse
import json
import os
import random
import re
import shutil
import subprocess
import sys
import tempfile
import time
from datetime import datetime, timezone
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
DEFAULT_JCC = REPO / "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe"
DEFAULT_TASKS = REPO / "non_deliverables_tools/experiments/prompt_workflow/tasks.jsonl"
FLAG_ENV_KEYS = (
    "JCC_PROMPT_WORKFLOW_INVERTED",
    "JCC_PROMPT_WORKFLOW_INVERTED_ORDER",
    "JCC_PROMPT_WORKFLOW_INVERTED_CONTENT",
)
ARM_ENVS: dict[str, dict[str, str]] = {
    "A": {},
    "B": {
        "JCC_PROMPT_WORKFLOW_INVERTED": "1",
        "JCC_PROMPT_WORKFLOW_INVERTED_ORDER": "1",
        "JCC_PROMPT_WORKFLOW_INVERTED_CONTENT": "0",
    },
    "C": {
        "JCC_PROMPT_WORKFLOW_INVERTED": "1",
        "JCC_PROMPT_WORKFLOW_INVERTED_ORDER": "1",
        "JCC_PROMPT_WORKFLOW_INVERTED_CONTENT": "1",
    },
}
PLAN_RE = re.compile(r"\[PROMPT-PLAN\][^\r\n]*?plan=([A-Za-z0-9_]+)[^\r\n]*?orderHash=([0-9a-fA-F]+)")


def load_tasks(path: Path) -> list[dict]:
    tasks: list[dict] = []
    seen: set[str] = set()
    for lineno, raw in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        try:
            row = json.loads(line)
        except json.JSONDecodeError as ex:
            raise SystemExit(f"[TASKS] {path}:{lineno} 非 JSON: {ex}")
        if not isinstance(row, dict) or not row.get("id") or not row.get("prompt"):
            raise SystemExit(f"[TASKS] {path}:{lineno} 缺少 id 或 prompt")
        if row["id"] in seen:
            raise SystemExit(f"[TASKS] {path}:{lineno} 重复任务 id: {row['id']}")
        seen.add(row["id"])
        row.setdefault("category", "uncategorized")
        row.setdefault("requiresUi", False)
        row.setdefault("acceptance", [])
        tasks.append(row)
    if not tasks:
        raise SystemExit(f"[TASKS] 任务文件为空: {path}")
    return tasks


def arm_order(tasks: list[dict], arms: list[str], seed: int) -> dict[str, list[tuple[int, dict]]]:
    base = list(tasks)
    random.Random(seed).shuffle(base)
    out: dict[str, list[tuple[int, dict]]] = {}
    for arm_index, arm in enumerate(arms):
        offset = (arm_index * max(1, len(base) // max(1, len(arms)))) % max(1, len(base))
        ordered = base[offset:] + base[:offset]
        out[arm] = list(enumerate(ordered))
    return out


def build_env(arm: str) -> dict[str, str]:
    env = os.environ.copy()
    for key in FLAG_ENV_KEYS:
        env.pop(key, None)
    env.update(ARM_ENVS[arm])
    env["JCC_ALLOW_DIRECT_FALLBACK"] = "1"
    env["JCC_DEBUGLOG"] = "1"
    return env


def clone_workspace(base_repo: Path, commit: str, target: Path) -> None:
    subprocess.run(
        ["git", "clone", "--quiet", "--shared", "--no-checkout", str(base_repo), str(target)],
        check=True,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.PIPE,
    )
    subprocess.run(
        ["git", "-C", str(target), "checkout", "--quiet", commit],
        check=True,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.PIPE,
    )


def terminate_process(proc: subprocess.Popen[str]) -> None:
    if proc.poll() is not None:
        return
    if os.name == "nt":
        subprocess.run(
            ["taskkill", "/PID", str(proc.pid), "/T", "/F"],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            timeout=10,
            check=False,
        )
    else:
        proc.kill()


def run_task(
    jcc: Path,
    task: dict,
    arm: str,
    run_id: str,
    out_dir: Path,
    run_dir: Path,
    base_repo: Path,
    commit: str,
    timeout_sec: int,
    keep_workspaces: bool,
) -> dict:
    workspace = run_dir / "workspace"
    clone_workspace(base_repo, commit, workspace)
    cmd = [str(jcc), "-p", task["prompt"], "--trust", "--permission-mode", "auto"]
    env = build_env(arm)
    started_at = datetime.now(timezone.utc).isoformat()
    start = time.monotonic()
    timed_out = False
    proc = subprocess.Popen(
        cmd,
        cwd=str(workspace),
        env=env,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    try:
        output, _ = proc.communicate(timeout=timeout_sec)
        exit_code = proc.returncode
    except subprocess.TimeoutExpired:
        timed_out = True
        terminate_process(proc)
        output, _ = proc.communicate()
        exit_code = 124
    elapsed = round(time.monotonic() - start, 2)
    transcript = run_dir / "transcript.txt"
    transcript.write_text(output or "", encoding="utf-8")
    match = PLAN_RE.search(output or "")
    expected_plan = "default" if arm == "A" else "acceptance_first"
    actual_plan = match.group(1) if match else ""
    row = {
        "runId": run_id,
        "arm": arm,
        "taskId": task["id"],
        "category": task.get("category", ""),
        "requiresUi": bool(task.get("requiresUi", False)),
        "startedAt": started_at,
        "elapsedSec": elapsed,
        "exitCode": exit_code,
        "timedOut": timed_out,
        "plan": actual_plan,
        "orderHash": match.group(2) if match else "",
        "planMatchedArm": actual_plan == expected_plan if match else None,
        "transcript": str(transcript.relative_to(out_dir)),
    }
    if not keep_workspaces:
        shutil.rmtree(workspace, ignore_errors=True)
    return row


def main() -> int:
    parser = argparse.ArgumentParser(description="DSG083 提示词工作流倒置实验运行器")
    parser.add_argument("--jcc", type=Path, default=DEFAULT_JCC)
    parser.add_argument("--tasks", type=Path, default=DEFAULT_TASKS)
    parser.add_argument("--arms", default="A,B,C", help="逗号分隔臂列表，支持 A/B/C（默认 A,B,C）")
    parser.add_argument("--limit", type=int, default=0, help="只取前 N 个任务（烟测调试用）")
    parser.add_argument("--smoke-only", action="store_true", help="只跑 tasks.jsonl 中 smoke=true 的 5 个任务")
    parser.add_argument("--out", type=Path, help="输出目录（默认 .xxx/logs/prompt-workflow/run-<时间>）")
    parser.add_argument("--timeout", type=int, default=900, help="单任务超时秒数（默认 900）")
    parser.add_argument("--seed", type=int, default=20261228, help="任务呈现顺序随机种子")
    parser.add_argument("--commit", default="HEAD", help="隔离工作区检出的提交（默认 HEAD）")
    parser.add_argument("--keep-workspaces", action="store_true", help="保留每个任务的临时工作区副本")
    parser.add_argument("--dry-run", action="store_true", help="只输出计划，不克隆工作区也不调用 jcc")
    args = parser.parse_args()

    arms = [a.strip().upper() for a in args.arms.split(",") if a.strip()]
    unknown = [a for a in arms if a not in ARM_ENVS]
    if unknown:
        raise SystemExit(f"[ARMS] 未知臂: {unknown}；可选 {sorted(ARM_ENVS)}")
    if not args.dry_run and not args.jcc.is_file():
        raise SystemExit(f"[JCC] 找不到 jcc: {args.jcc}")

    tasks = load_tasks(args.tasks)
    if args.smoke_only:
        tasks = [t for t in tasks if t.get("smoke")]
    if args.limit > 0:
        tasks = tasks[: args.limit]
    if not tasks:
        raise SystemExit("[TASKS] 过滤后没有可运行任务")

    stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    out_dir = args.out or (REPO / f".xxx/logs/prompt-workflow/run-{stamp}")
    out_dir = out_dir.resolve()
    out_dir.mkdir(parents=True, exist_ok=True)
    base_repo = REPO
    commit = args.commit
    if not args.dry_run and commit == "HEAD":
        commit = subprocess.run(
            ["git", "-C", str(base_repo), "rev-parse", "HEAD"],
            check=True, capture_output=True, text=True, encoding="utf-8",
        ).stdout.strip()

    orders = arm_order(tasks, arms, args.seed)
    manifest_path = out_dir / "runs.jsonl"
    planned = 0
    rows: list[dict] = []
    with manifest_path.open("w", encoding="utf-8") as manifest:
        for arm in arms:
            for order_index, task in orders[arm]:
                planned += 1
                run_id = f"{stamp}-{arm}-{task['id']}-{order_index:02d}"
                if args.dry_run:
                    row = {
                        "runId": run_id,
                        "arm": arm,
                        "taskId": task["id"],
                        "category": task.get("category", ""),
                        "requiresUi": bool(task.get("requiresUi", False)),
                        "orderIndex": order_index,
                        "env": {k: ARM_ENVS[arm].get(k, "<unset>") for k in FLAG_ENV_KEYS},
                        "status": "planned",
                    }
                    manifest.write(json.dumps(row, ensure_ascii=False) + "\n")
                    continue
                run_dir = out_dir / "runs" / run_id
                run_dir.mkdir(parents=True, exist_ok=True)
                try:
                    row = run_task(
                        args.jcc, task, arm, run_id, out_dir, run_dir,
                        base_repo, commit, args.timeout, args.keep_workspaces,
                    )
                except Exception as ex:  # 单任务失败不终止整组实验，保留错误现场
                    row = {
                        "runId": run_id,
                        "arm": arm,
                        "taskId": task["id"],
                        "category": task.get("category", ""),
                        "requiresUi": bool(task.get("requiresUi", False)),
                        "status": "error",
                        "error": f"{type(ex).__name__}: {ex}",
                    }
                row["orderIndex"] = order_index
                row["prompt"] = task["prompt"]
                row["acceptance"] = task.get("acceptance", [])
                manifest.write(json.dumps(row, ensure_ascii=False) + "\n")
                manifest.flush()
                rows.append(row)

    if args.dry_run:
        print(f"[DRY-RUN] 计划 {planned} 次运行（任务 {len(tasks)} × 臂 {len(arms)}），清单: {manifest_path}")
        for arm in arms:
            env_text = ", ".join(f"{k}={ARM_ENVS[arm].get(k, '<unset>')}" for k in FLAG_ENV_KEYS)
            print(f"  臂 {arm}: {env_text}")
        return 0

    print(f"[RUN] 完成 {len(rows)} 次运行，清单: {manifest_path}")
    timed_out = sum(1 for r in rows if r.get("timedOut"))
    errors = sum(1 for r in rows if r.get("status") == "error" or (r.get("exitCode") not in (0, None)))
    mismatched = sum(1 for r in rows if r.get("planMatchedArm") is False)
    missing_plan = sum(1 for r in rows if r.get("planMatchedArm") is None and r.get("status") != "error")
    print(f"[RUN] 超时 {timed_out}，非零退出/错误 {errors}，plan 与臂不符 {mismatched}，未见 [PROMPT-PLAN] {missing_plan}；原始轨迹见 {out_dir / 'runs'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())