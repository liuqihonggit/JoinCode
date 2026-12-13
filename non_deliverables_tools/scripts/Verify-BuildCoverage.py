#!/usr/bin/env python3
"""构建覆盖门禁（ADR 0210）。

为什么需要：NoWarn 归零之后，「项目能不能编译」变成唯一的验证手段。一个不在任何
.slnx 里的工程永远不会被编译，于是它身上的豁免删除、代码退化都不会被发现 ——
2026-12-13 的「全量 0 警告」就是这样假绿的：本地只构建 build/sln/JoinCode.slnx
（226 个工程），仓库实际有 274 个，漏掉的 48 个里 NativeGui.Core 带着 6 个
CS8604 与 60 个分析器错误进了 PR，直到 CI 的独立 GUI job 才炸。

校验四件事，任何一条不满足即失败：

  1. 每个 csproj 必须至少属于一个 .slnx，或在 NO_BUILD_COVERAGE 白名单里。
  2. 白名单每条必须写理由（行尾注释），且路径必须存在（防僵尸）。
  3. 白名单条目不得同时出现在任何 .slnx 里（那是冗余声明，会掩盖真实归属）。
  4. .slnx 引用的工程必须存在于磁盘（防路径漂移后静默失效）。
"""

from __future__ import annotations

import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SKIP_DIRS = {".git", ".xxx", "obj", "bin", "artifacts", ".vs", "node_modules", ".nuget", ".arts"}

PROJECT_RE = re.compile(r'Path="([^"]+\.csproj)"')

# 不参与任何解决方案的工程：本地手动运行的一次性探针、基准。
# 它们没有 CI 消费者，进 slnx 只会让每次全量构建多付一份编译时间。
# 代价是它们不受构建验证保护 —— 改动这些工程时必须手动 dotnet build 一次。
NO_BUILD_COVERAGE = {
    "non_deliverables_tools/config_source_probe/ConfigSourceProbe.csproj": "一次性探针：验证配置源优先级，结论已落地，留作复现手段",
    "non_deliverables_tools/gui_session_probe/GuiSessionProbe.csproj": "一次性探针：WebView2 会话保活验证，无测试消费",
    "non_deliverables_tools/webview_host_spike/WebViewHostSpike.csproj": "技术选型 spike：WebView2 宿主可行性，已定稿不参与 CI",
    "test/aot/aot_pithosdb_probe/aot-pithosdb-probe.csproj": "AOT 可行性探针：验证 PithosDB 在 NativeAOT 下可用，手动运行",
    "test/benchmarks/persistence.benchmarks/Persistence.Benchmarks.csproj": "基准：只在需要基线时手动跑，进 CI 会引入秒级抖动",
    "test/mock/mock_ai_responder/MockAiResponder.csproj": "Mock AI 应答器：手动联调工具，CI 用的是 MockServer 系列",
}


def rel(path: str) -> str:
    return os.path.relpath(path, ROOT).replace("\\", "/")


def walk_files(suffix: str):
    for dirpath, dirnames, filenames in os.walk(ROOT):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
        for name in filenames:
            if name.endswith(suffix):
                yield os.path.join(dirpath, name)


def load_solutions() -> tuple[dict[str, set[str]], list[str]]:
    """返回 (每个 slnx 的项目集合, 幽灵条目错误)。"""
    per_slnx: dict[str, set[str]] = {}
    ghosts: list[str] = []
    for path in sorted(walk_files(".slnx")):
        text = open(path, "r", encoding="utf-8-sig", errors="replace").read()
        base = os.path.dirname(path)
        projects = set()
        for match in PROJECT_RE.finditer(text):
            full = os.path.normpath(os.path.join(base, match.group(1).replace("\\", "/")))
            relpath = rel(full)
            projects.add(relpath)
            if not os.path.exists(full):
                line = text[: match.start()].count("\n") + 1
                ghosts.append(f"{rel(path)}:{line} 引用的工程不存在 → {match.group(1)}")
        per_slnx[rel(path)] = projects
    return per_slnx, ghosts


def main() -> int:
    errors: list[str] = []

    per_slnx, ghosts = load_solutions()
    errors.extend(ghosts)

    covered: set[str] = set()
    for projects in per_slnx.values():
        covered |= projects

    actual = {rel(p) for p in walk_files(".csproj")}

    # 1) 未覆盖的工程必须显式登记
    uncovered = sorted(actual - covered)
    for path in uncovered:
        if path in NO_BUILD_COVERAGE:
            continue
        errors.append(
            f"{path} 不在任何 .slnx 中，也不在 NO_BUILD_COVERAGE 白名单里\n"
            f"    → 它永远不会被编译，代码问题与豁免删除都不会被发现\n"
            f"    → 加进对应层级的 .slnx（首选），或写进本脚本的 NO_BUILD_COVERAGE 并说明理由"
        )

    # 2) 白名单：理由 + 存在性 + 不冗余
    for path, reason in NO_BUILD_COVERAGE.items():
        if not reason.strip():
            errors.append(f"NO_BUILD_COVERAGE 的 {path} 缺少理由注释")
        if not os.path.exists(os.path.join(ROOT, path)):
            errors.append(f"NO_BUILD_COVERAGE 的 {path} 是僵尸条目 —— 工程已不存在，删掉这一行")
        if path in covered:
            owners = [name for name, projects in per_slnx.items() if path in projects]
            errors.append(
                f"NO_BUILD_COVERAGE 的 {path} 同时属于 {'、'.join(owners)} —— 冗余声明，删掉白名单这一行"
            )

    if errors:
        print(f"[FAIL] 构建覆盖门禁：{len(errors)} 处违规\n")
        for err in errors:
            print(f"  {err}\n")
        return 1

    print(
        f"[OK] 构建覆盖门禁通过：{len(actual)} 个工程，"
        f"{len(per_slnx)} 个 .slnx 覆盖 {len(covered & actual)} 个，"
        f"白名单 {len(NO_BUILD_COVERAGE)} 个（均有理由、路径有效、无冗余）"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
