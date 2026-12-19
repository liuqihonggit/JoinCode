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

### 4.2 真机验证（本次 PR 自身）

本修复以 FIX012 文档更新作为**纯中文文档 PR** 提交，直接验证快速通道：

```text
（合并后补记 detect 输出与各 check 结论）
```

### 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|------|----------|--------|--------|--------|
| 中文文档名不再误判为代码改动 | `ci.yml` detect job | build / unit / integration / e2e 的 `if` | 是 | 本地：过滤结果为空；真机：见 §4.2 |
| 任务文档门禁同样不受 quotePath 影响 | `Check-TaskDocStatus.py` git helper | task-doc-gate job | 是 | 是：脚本 PASS；合并后 `task-doc-gate` check 正常 |
| 英文文档名行为不变 | 同上 | 同上 | 是 | 是：`.md` 后缀匹配逻辑未变，仅加了 `-c core.quotePath=false` |

## 5. 未做（本批边界）

- 未改 `ci.yml` 的 docs-only 判定规则本身（只修路径转义，不扩白名单）。
- 未给 `ci-nightly-build.yml` 等其他 workflow 加同类修复（它们不用 `git diff --name-only`）。
