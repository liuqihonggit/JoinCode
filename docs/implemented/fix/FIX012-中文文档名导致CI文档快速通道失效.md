# FIX012 — 中文文档名导致 CI 文档快速通道失效

> 状态：implemented · 日期：2026-12-19 · 关联：ci.yml detect job

## 1. 结论先行

`ci.yml` 的 `detect` job 已有 docs-only 快速通道（纯文档 PR 跳过 build/unit/integration/e2e），但**中文文件名的文档 PR 全部误判为"代码改动"，跑了全量 CI**。根因是 Git `core.quotePath` 默认值差异：本地为 `false`，CI 未设置为 `true`，中文路径被转义成八进制引号串，导致 `.md` 后缀正则匹配失败。

用户诉求「提交文档时通过 CI 闸门直接合并、不要跑编译」——机制本就存在，本修复让它真正生效。

## 2. 根因（静态可证，无需复现等待）

CI 日志（PR #1104，run `50489994752`，detect job `155790325633`）：

```text
BASE="7475c3f19..."
HEAD="2aa617aa3..."
FILES=$(git diff --name-only "$BASE" "$HEAD")
NON_DOCS=$(echo "$FILES" | grep -vE '\.(md|txt)$|^\.xxx/|^LICENSE$' || true)
→ 📋 代码改动，跑全量 CI
```

但 PR 实际只改了一个文件：`docs/implemented/task/TASK301-CI第二段缺口评估-main合并后二次验证.md`。

本地复现（同一对 commit）：

```text
$ git config --get core.quotePath
false                              # 本地显式关掉过
$ git -c core.quotePath=true diff --name-only 7475c3f19 2aa617aa3
"docs/implemented/task/TASK301-CI\347\254\254\344\272\214...二次验证.md"
$ 同上 | grep -vE '\.(md|txt)$|...'
"docs/...\347...md"                # 未被过滤 → NON_DOCS 非空 → 误判
```

转义后路径以 `md"` 结尾而非 `md`，`\.(md|txt)$` 匹配不到；`^\.xxx/` 也因行首多引号而失效。GitHub Actions runner 没有 `core.quotePath=false`，故本地一直正常、CI 一直误判。

## 3. 修复

1. `.github/workflows/ci.yml` detect job：`git diff --name-only` 改为 `git -c core.quotePath=false diff --name-only`，让 FILES 始终是原始 UTF-8 路径；`ARCH_DOCS` / `CONTRACT` 的 grep 共用同一 FILES，一并受益。
2. `non_deliverables_tools/scripts/Check-TaskDocStatus.py`：`git()` helper 统一加 `-c core.quotePath=false`，避免任务文档门禁在中文路径上同样漏检（其 `changed_task_docs` 用 `p.startswith("docs/proposed/task/")` 过滤，引号会让前缀判断失败）。

不改 detect 的判定语义（`.md`/`.txt`/`.xxx/`/LICENSE 仍为文档），不改 job 依赖形状，不改分支保护。

## 4. 验收（真实输出）

### 4.1 本地静态验证（合并前）

```text
$ git -c core.quotePath=false diff --name-only 7475c3f19 2aa617aa3 | grep -vE '\.(md|txt)$|^\.xxx/|^LICENSE$'
(空 = 中文文档被正确识别为纯文档，不再误判)

$ python non_deliverables_tools/scripts/Check-TaskDocStatus.py --scope changed --base HEAD --head HEAD
TASKDOC SCOPE PASS - 本次无任务文档改动

$ python -c "import yaml; ..."
ci.yml YAML OK, jobs: 7
```

### 4.2 真机验证第一轮：快速通道生效，但 auto-merge 被卡（PR #1107）

FIX012 合并后，以本文档更新作为**纯中文文档 PR**（#1107）验证：

```text
$ jcc gh pr checks 1107
汇总: 2 通过, 0 失败, 0 警告, 0 进行中, 5 跳过
detect          pass
task-doc-gate   pass
architecture    skipping
build           skipping
e2e             skipping
integration     skipping
unit-tests      skipping
```

快速通道**生效**（15 秒完成，未跑编译），但 `gh pr view 1107` 显示 `mergeable_state=blocked`，auto-merge 一直不合并。

**根因（第二层坑）**：job 级 `if` 跳过时，GitHub 生成的 check name 是 `build` / `unit-tests` 等 **job id**，而分支保护的 required contexts 是 `build / Build` / `unit-tests / Unit - cognition` 等 **reusable workflow 的完整名**。该 commit 上只有 7 个 check runs（5 个 job id + detect + task-doc-gate），30 个 required contexts 大面积缺失 → blocked。

### 4.3 修复第二层：job 照常运行、跳过内部步骤

- `ci.yml`：5 个 job 去掉 job 级 `if`，改为 `with: docs_only: ${{ needs.detect.outputs.non-docs != 'true' }}`（architecture 额外考虑 `architecture-docs`）。
- 5 个子工作流：新增 `on.workflow_call.inputs.docs_only`（string，默认 `'false'`），每个步骤加 `if: ${{ inputs.docs_only != 'true' }}`；已有 `if` 的步骤合并为 `&& (原条件)`。
- 效果：job 与 check name 保持不变（`build / Build` 等），结论 success；内部重步骤（checkout/setup/build/test）全部跳过，仍达成"不跑编译"。

本地验证：5 个子工作流 inputs 唯一、101/101 步骤全部打标、ci.yml 5 个 job 均传 `docs_only` 且无 job 级 `if`。

### 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|------|----------|--------|--------|--------|
| 中文文档名不再误判为代码改动 | `ci.yml` detect job | docs_only 传参 | 是 | 是：PR #1107 detect 输出纯文档、5 job 跳过重步骤 |
| 文档 PR 不被 required checks 卡住 | 子工作流 docs_only 输入 | 5 个 `workflow_call` | 是 | 是：run `50492744654` 30 个 job（29 success + 1 skipped）、check 名完整、耗时 35 秒（对比全量 7 分钟） |

### 4.4 最终复验（纯中文文档 PR）

修复后以纯中文文档改动提 PR，run `50492744654` 关键输出：

```text
$ jcc gh run list --branch w2 --limit 2
✓  50492744654  CI/CD  w2  pull_request  35s     ← 纯文档 PR
✓  50491942601  CI/CD  w2  pull_request  7m22s   ← 修复前的全量 CI

$ jcc gh api .../actions/runs/50492744654/jobs | python 汇总
jobs: 30 Counter({'success': 29, 'skipped': 1})
  build / Build                  success     ← check 名完整（不是退化的 "build"）
  unit-tests / Unit - cognition  success
  architecture / gate            success
  ...（其余 26 个 success，仅 Contract Compile 依赖链 skipped）
```

**覆盖路径**：① 15~35 秒完成、未跑编译/测试（“不跑编译”诉求达成）；② check name 保持 `ci.yml` 的 5 个 job id 与 required contexts 对齐，auto-merge 不再被 blocked。

**注意**：PR #1109 在验证过程中因误 force-push 触发 GitHub 自动关闭（`head_ref_force_pushed`），CI 与 check 名证据仍有效；最终合并由后续纯文档 PR 完成。
| 任务文档门禁不受 quotePath 影响 | `Check-TaskDocStatus.py` git helper | task-doc-gate job | 是 | 是：脚本 PASS；PR #1107 task-doc-gate pass |
| 英文文档名行为不变 | 同上 | 同上 | 是 | 是：`.md` 后缀匹配逻辑未变；docs_only 默认 false |

## 5. 未做（本批边界）

- 未改 `ci.yml` 的 docs-only 判定规则本身（只修路径转义，不扩白名单）。
- 未给 `ci-nightly-build.yml` 等其他 workflow 加同类修复（它们不用 `git diff --name-only`）。
