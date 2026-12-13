#!/usr/bin/env python3
"""仓库行尾门禁 — 索引中的文本文件必须存 LF。

背景：Git 索引若存入 CRLF 文本 blob，而 `.gitattributes` 的 `text` 规则会在比较时
把工作区 CRLF 归一化为 LF，导致每个分支 checkout 后永远显示 modified（`git checkout --`
也删不掉）。历史上 `modules/generators/README.md` / `modules/tools/gh/GhHost.cs` 已踩过。

规则：
- `git ls-files --eol` 中索引为 `i/crlf` 或 `i/mixed`；
- 且该文件属性含 `text`（非二进制 `-text`）；
即失败。修复用 `git add --renormalize -- <file>`。
"""

from __future__ import annotations

import argparse
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
EOL_LINE = re.compile(r"^i/(\S+)\s+w/(\S+)\s+attr/(.*?)\s*\t(.+)$")


def main() -> int:
    parser = argparse.ArgumentParser(description="仓库行尾门禁：索引中的文本文件必须存 LF")
    parser.add_argument("--staged", action="store_true", help="只检查暂存区（pre-commit 用）")
    args = parser.parse_args()

    command = ["git", "-C", str(ROOT), "ls-files", "--eol"]
    outputs = []
    if args.staged:
        staged = subprocess.run(
            ["git", "-C", str(ROOT), "diff", "--cached", "--name-only", "--diff-filter=ACMR"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            check=False,
        )
        paths = [line for line in staged.stdout.splitlines() if line.strip()]
        if not paths:
            print("[OK] 暂存区没有文件")
            return 0
        # 路径必须分块传参: 大改动（数百文件）塞进一条命令会触发
        # Windows CreateProcess 的命令行长度上限, 门禁反而把自己弄崩。
        chunk_size = 100
        for start in range(0, len(paths), chunk_size):
            chunk = paths[start:start + chunk_size]
            proc = subprocess.run(
                [*command, "--", *chunk],
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
                check=False,
            )
            if proc.returncode != 0:
                print(f"[SKIP] 无法读取 git 索引行尾: {proc.stderr.strip()}")
                return 0
            outputs.append(proc.stdout)
        combined = "".join(outputs)
    else:
        proc = subprocess.run(
            command,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            check=False,
        )
        if proc.returncode != 0:
            print(f"[SKIP] 无法读取 git 索引行尾: {proc.stderr.strip()}")
            return 0
        combined = proc.stdout

    offenders: list[tuple[str, str]] = []
    for line in combined.splitlines():
        match = EOL_LINE.match(line)
        if not match:
            continue
        index_eol, attrs, path = match.group(1), match.group(3).strip(), match.group(4)
        if index_eol not in ("crlf", "mixed"):
            continue
        # `attr/-text` 是二进制文件，不参与行尾规范化。
        if "text" not in attrs or attrs.startswith("-text"):
            continue
        offenders.append((path, index_eol))

    if not offenders:
        print("[OK] 索引中的文本文件全部为 LF")
        return 0

    print(f"[FAIL] 索引里有 {len(offenders)} 个文本文件存成了 CRLF/混合行尾（仓库规范：索引统一 LF）：")
    for path, eol in offenders[:50]:
        print(f"  i/{eol:<5} {path}")
    if len(offenders) > 50:
        print(f"  ... 其余 {len(offenders) - 50} 个")
    print()
    print("修复：")
    print("  git add --renormalize -- <上面列出的文件>")
    print("  git commit -m \"chore: 规范化行尾\"")
    print("预防：")
    print("  pwsh non_deliverables_tools/scripts/Install-GitHooks.ps1")
    return 1


if __name__ == "__main__":
    sys.exit(main())