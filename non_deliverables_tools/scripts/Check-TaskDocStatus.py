#!/usr/bin/env python3
"""
任务文档状态门禁 (TASK103 防遗漏 · 机器可读状态单一真相源)

背景：
  TASK078 的 proposed 文档标着「⏳ 待实施」，但代码早在 PR #527/#529 就完成了。
  根因不是"忘了打勾"，而是状态用自由文本写成十几种样子，机器无法判定真伪，
  提示会被忽略。本脚本把状态变成结构化 frontmatter，并做**双向校验**：

    正向：文档声称 implemented → 必须有真实合并的 PR 证据（防虚标）
    反向：git log 有 `feat: TASKxxx ... (#N)` 合并提交 → 文档不能标未完成（防滞后 TASK078）
    内部：status=implemented 但步骤表仍有 ⏳ → FAIL（自相矛盾）

棘轮策略（避免 141 份存量文档一次性全红而被绕过）：
  - 全仓模式(--scope all)：只有**带 TASK-STATUS 块**的文档才做严格校验；
    无块文档只 WARN（存量宽容，不会红一片）。
  - 改动模式(--scope changed)：本次 PR **改动过**的任务文档必须带合规状态块
    （新增即纳入门禁，存量动一次就补一次，棘轮只进不退）。
  - CI 独立 job 无条件运行：pure-doc PR 也跑，堵住 ci.yml detect 的 non-docs=false 绕过口。

用法：
  python3 Check-TaskDocStatus.py --scope all
  python3 Check-TaskDocStatus.py --scope changed --base origin/main --head HEAD
  python3 Check-TaskDocStatus.py --scope all --json

输出：
  TASKDOC <RULE> PASS|FAIL|WARN <file> <detail>   机读行（与验收 CASE 风格一致）
  末尾汇总；FAIL 存在时 exit 1。
"""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from pathlib import Path
from typing import NamedTuple

TASK_DIR = Path("docs/proposed/task")
TASK_DIR_GIT = "docs/proposed/task"  # git 路径必须用正斜杠

# 状态归一化：各种中文/英文写法 → 完成类 / 未完成类 / 其他
DONE_WORDS = ("implemented", "completed", "done", "已实现", "已完成", "已实施", "已闭合", "已裁决", "全部闭合")
UNDONE_WORDS = ("proposed", "in_progress", "in-progress", "待实施", "待办", "未开始", "调研中", "实施中")

STATUS_RE = re.compile(
    r"<!--\s*TASK-STATUS\s*\n"
    r"\s*status:\s*([^\n]+)\n"
    r"\s*evidence:\s*([^\n]*)\n"
    r"(?:\s*partial:\s*true\n)?"
    r"\s*updated:\s*([^\n]+)\n"
    r"\s*-->",
    re.IGNORECASE,
)
PR_RE = re.compile(r"PR#?(\d+)", re.IGNORECASE)
# 完成语义：标题以 feat/fix 开头、且 TASK 号出现在**冒号后前 24 字符内**，行尾是 (#N) 合并标记。
# 限制窗口避免抓到标题后半段引用的其它 TASK 号（如 "fix: TASK078 ... 关联 TASK528" 误判成 TASK528）。
DONE_COMMIT_RE = re.compile(r"^(feat|fix)(?:\([^)]*\))?:\s*.{0,24}?TASK(\d{3})", re.IGNORECASE)
MERGE_TAIL_RE = re.compile(r"\(#(\d+)\)$")
# 只认表格行内的 ⏳（| ... | ⏳ | ... |），说明文字里提到「⏳ 是过期标记」不算未完成
STEP_PENDING_RE = re.compile(r"^\s*\|.*?\|\s*⏳\s*\|", re.MULTILINE)


class Result(NamedTuple):
    rule: str
    level: str  # PASS | FAIL | WARN
    file: str
    detail: str


def git(*args: str, repo: str = ".") -> str:
    # 用 git -C 而非 os.chdir：这样 git 路径参数始终相对仓库根，
    # 即使 --repo 指向仓库内子目录（验收变异测试场景）也能正确解析路径规格。
    try:
        # core.quotePath 显式关掉：runner 默认 true 会把中文路径转义成 "...\347...md"，
        # 使 changed_task_docs 的 .md 后缀与 docs/proposed/task/ 前缀判断失效（FIX012）。
        p = subprocess.run(["git", "-C", repo, "-c", "core.quotePath=false", *args],
                           capture_output=True, text=True, encoding="utf-8", errors="replace")
        return p.stdout if p.returncode == 0 else ""
    except FileNotFoundError:
        return ""


def load_done_commits(repo: str = ".") -> dict[str, list[tuple[str, str]]]:
    """TASK 号 → [(PR号, commit标题)]，只取完成语义 + 合并尾标的提交。"""
    out = git("log", "--format=%s", repo=repo)
    result: dict[str, list[tuple[str, str]]] = {}
    for line in out.splitlines():
        m = DONE_COMMIT_RE.match(line)
        tail = MERGE_TAIL_RE.search(line)
        if not m or not tail:
            continue
        result.setdefault(m.group(2), []).append((tail.group(1), line))
    return result


def merged_pr_numbers(repo: str = ".") -> set[str]:
    """所有以 (#N) 结尾的 squash 合并 PR 号（精确匹配，避免正文引用误报）。"""
    out = git("log", "--format=%s", repo=repo)
    return {m.group(1) for line in out.splitlines() if (m := MERGE_TAIL_RE.search(line))}


def classify_status(status: str) -> str:
    s = status.strip().lower()
    if any(w in s for w in DONE_WORDS):
        return "done"
    if any(w in s for w in UNDONE_WORDS):
        return "undone"
    return "unknown"


def changed_task_docs(base: str, head: str, repo: str = ".") -> list[Path]:
    # WORKTREE 模式：本地验收用（未提交的改动也算"本次改动"）
    if base.upper() == "WORKTREE":
        out = git("diff", "--name-only", "--", TASK_DIR_GIT, repo=repo)
    else:
        out = git("diff", "--name-only", f"{base}...{head}", "--", TASK_DIR_GIT, repo=repo)
    return [Path(p) for p in out.splitlines() if p.endswith(".md") and p.startswith("docs/proposed/task/")]


def check_doc(path: Path, done_commits: dict, merged_prs: set, changed: bool, results: list[Result]) -> None:
    text = path.read_text(encoding="utf-8", errors="replace")
    fname = path.name
    sm = STATUS_RE.search(text)

    if not sm:
        if changed:
            results.append(Result("R0-BLOCK-MISSING", "FAIL", fname,
                                  "本次改动的任务文档缺少 TASK-STATUS 块（棘轮：改动即纳入门禁）"))
        else:
            results.append(Result("R0-BLOCK-ABSENT", "WARN", fname, "无状态块（存量宽容，改动后强制）"))
        return

    raw_status, raw_evidence, updated = sm.group(1).strip(), sm.group(2).strip(), sm.group(3).strip()
    kind = classify_status(raw_status)
    evidence_prs = PR_RE.findall(raw_evidence)
    details = f"status={raw_status} evidence={raw_evidence or '(none)'} updated={updated}"

    # R1 状态可分类
    if kind == "unknown":
        results.append(Result("R1-STATUS-UNKNOWN", "FAIL", fname,
                              f"状态无法归类为完成/未完成：{raw_status}"))
        return
    results.append(Result("R1-STATUS-OK", "PASS", fname, details))

    # R2 证据 PR 必须真实合并（防虚标）
    bogus = [pr for pr in evidence_prs if pr not in merged_prs]
    if bogus:
        results.append(Result("R2-EVIDENCE-FAKE", "FAIL", fname,
                              f"声明的 PR 未在 git log 精确合并：{','.join('#' + b for b in bogus)}"))
    else:
        results.append(Result("R2-EVIDENCE-OK", "PASS", fname,
                              f"证据 PR 均已合并：{','.join(evidence_prs) or '(none)'}"))

    # R3 内部一致：done 不应残留 ⏳（除非明确豁免标记）
    after_block = text[sm.end():]
    pending_steps = len(STEP_PENDING_RE.findall(after_block))
    exempt = "TASK-STATUS-EXEMPT-PENDING" in text
    if kind == "done" and pending_steps > 0 and not exempt:
        results.append(Result("R3-PENDING-CONFLICT", "FAIL", fname,
                              f"status=完成但正文仍有 {pending_steps} 处 ⏳（TASK078 原病；"
                              f"如确为过期标记请回填 ✅，或用 TASK-STATUS-EXEMPT-PENDING 注明理由）"))
    else:
        results.append(Result("R3-CONSISTENT", "PASS", fname, f"⏳={pending_steps} exempt={exempt}"))

    # R4 正向：done 应有证据
    if kind == "done" and not evidence_prs:
        results.append(Result("R4-DONE-NO-EVIDENCE", "FAIL", fname, "status=完成但未声明任何 PR 证据"))
    else:
        results.append(Result("R4-EVIDENCE-PRESENT", "PASS", fname, ""))

    # R5 反向：undone 但 git log 有完成提交（TASK078 类滞后）
    tm = re.match(r"TASK(\d{3})", fname)
    if kind == "undone" and tm:
        commits = done_commits.get(tm.group(1), [])
        if commits:
            prs = sorted({p for p, _ in commits})
            evidence_set = set(evidence_prs)
            unrecorded = [p for p in prs if p not in evidence_set]
            if unrecorded:
                results.append(Result("R5-STALE-UNDONE", "FAIL", fname,
                                      f"git log 有完成提交 PR#{','.join(unrecorded)} 但文档标未完成；"
                                      f"最新：{commits[0][1][:70]}"))
            elif kind == "undone" and "partial:true" not in text.replace(" ", ""):
                # 标未完成却已声明完成 PR 证据 → 自相矛盾（TASK078 类滞后的另一种形态）。
                # 合法例外：显式 partial: true 表示"任务整体未完，但部分子项已合并 PR"。
                results.append(Result("R5-UNDONE-HAS-DONE-EVIDENCE", "FAIL", fname,
                                      f"文档标未完成，却声明了已合并的完成证据 PR#{','.join(prs)}；"
                                      f"应把 status 改为 implemented（或移除误填的证据）"))
            else:
                results.append(Result("R5-EVIDENCE-ACK", "PASS", fname, "完成 PR 已在证据中声明"))
        else:
            results.append(Result("R5-NO-DONE-COMMIT", "PASS", fname, ""))
    else:
        results.append(Result("R5-NOT-APPLICABLE", "PASS", fname, ""))

    # R6 updated 必填
    if not updated:
        results.append(Result("R6-UPDATED-MISSING", "FAIL", fname, "updated 字段为空"))
    else:
        results.append(Result("R6-UPDATED-OK", "PASS", fname, updated))


def main() -> int:
    ap = argparse.ArgumentParser(description="任务文档状态门禁")
    ap.add_argument("--scope", choices=("all", "changed"), default="all")
    ap.add_argument("--base", default="origin/main", help="changed 模式的基线 ref")
    ap.add_argument("--head", default="HEAD")
    ap.add_argument("--json", action="store_true", help="JSON 格式输出")
    ap.add_argument("--repo", default=".", help="仓库根目录")
    args = ap.parse_args()

    repo_root = Path(args.repo)
    if not (repo_root / TASK_DIR).is_dir():
        print(f"找不到 {TASK_DIR}", file=sys.stderr)
        return 2

    done_commits = load_done_commits(args.repo)
    merged_prs = merged_prs_cache = merged_pr_numbers(args.repo)

    changed_set: set[Path] = set()
    if args.scope == "changed":
        changed_set = set(changed_task_docs(args.base, args.head, args.repo))
        if not changed_set:
            print("TASKDOC SCOPE PASS - 本次无任务文档改动")
            return 0

    docs = sorted(changed_set) if args.scope == "changed" else sorted((repo_root / TASK_DIR).glob("*.md"))
    results: list[Result] = []
    for doc in docs:
        full_path = doc if doc.is_absolute() else repo_root / doc
        if not full_path.is_file():
            # git diff 可能列出已删除/重命名的文档；工作区不存在就跳过，不当 FAIL
            results.append(Result("R7-FILE-GONE", "WARN", doc.name, "diff 列出但工作区文件不存在（已删除/重命名）"))
            continue
        is_changed = (args.scope == "changed")  # changed 模式下 docs 全来自 changed_set
        check_doc(full_path, done_commits, merged_prs_cache, is_changed, results)

    if args.json:
        print(json.dumps([r._asdict() for r in results], ensure_ascii=False, indent=2))
    else:
        for r in results:
            print(f"TASKDOC {r.rule} {r.level} {r.file} {r.detail}")

    fails = [r for r in results if r.level == "FAIL"]
    warns = [r for r in results if r.level == "WARN"]
    print(f"TASKDOC SUMMARY docs={len(docs)} fail={len(fails)} warn={len(warns)} "
          f"pass={sum(1 for r in results if r.level == 'PASS')}")
    return 1 if fails else 0


if __name__ == "__main__":
    raise SystemExit(main())
