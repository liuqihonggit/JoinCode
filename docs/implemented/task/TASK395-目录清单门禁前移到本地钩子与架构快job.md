# TASK395 — 目录清单门禁前移到本地钩子与架构快 job

- 状态：已完成
- 日期：2026-12-31
- 对应条例：ADR 0176；ADR 0213；ADR 0233；TASK391

## 1. 问题边界

PR #1202 的 `unit-tests / Module order (CLI)` job 串行执行 24 个门禁。TASK391 归档 `mcp_server.yml` 与 `McpToolSyncBridge` 后，两处轻量门禁先后在 CI 才被触发：

- `Verify-ServiceClassification.py` 基线回落（前一个门禁，已由 `4f4aaedf8` 修复）；
- `Sync-CatalogDocs.py --check` 报 `resources/prompts/README.md` 清单过期（后一个门禁，已由 `2e13b9feb` 修复）。

后者在本地 `pre-commit` 钩子中不存在，也不在 `ci-architecture.yml` 的快速 job 里，只能等 6 分钟 Windows 重 job 末端暴露，且前一个门禁失败时会掩盖后一个。

## 2. 改动

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 本地钩子 | `non_deliverables_tools/git-hooks/pre-commit` 的生成物块新增 `Sync-CatalogDocs.py --check`；触发路径增加 `resources/prompts/`、`resources/dtot/`；失败提示补充清单重生成命令 | 暂存区触及相关输入时钩子拦截过期清单；`Install-GitHooks.ps1` 重装后生效 | 已完成 |
| P2 架构快 job | `.github/workflows/ci-architecture.yml` 的 `Verify static contract gates` 步骤追加 `Sync-CatalogDocs.py --check` | PR 早期约 3s 内暴露清单过期，不再依赖 Module order 重 job | 已完成 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `pre-commit` 生成物块增加目录清单校验与 prompts/dtot 触发路径 | 本地 `git commit` | 是 | 是（二值：过期清单被拦 exit=1；恢复后通过 exit=0） |
| `ci-architecture.yml` 静态契约步骤追加清单校验 | PR `architecture / gate` | 是 | 是（本地逐条执行步骤内命令全部 exit=0；YAML 解析通过） |

## 4. 已执行验证（2026-12-31）

- 本地 `python non_deliverables_tools/scripts/Sync-CatalogDocs.py --check`：`[CATALOG] OK 清单与 yml 一致`，exit=0。
- 钩子重装：`Install-GitHooks.ps1` 覆盖到共享 hooks 目录（旧钩子按脚本规则备份到 `.xxx/`）。
- 钩子二值真机：
  - 关闭侧（注入过期清单：改动 `resources/prompts/README.md` 后 `git add` 并执行钩子）：命中 `[pre-commit] 生成物门禁失败`，exit=1；
  - 开启侧（`git checkout` 恢复后重跑钩子）：全部门禁通过，exit=0。
- 真实提交走钩子通过（本任务提交即由重装后的 `pre-commit` 校验）。
- 门禁：`Verify-DocMetadata.py`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py` 通过；`ci-architecture.yml` 步骤中的静态契约命令全部复跑 exit=0。

<!-- 🤖 Auto Decision: 同一条清单门禁同时挂到本地 pre-commit 与 ci-architecture 快 job，而不是只补 CI / 原因: 本地提交时即拦截最省反馈环，架构快 job 兜住绕过钩子的提交，避免再过 6 分钟才在 Module order 重 job 末端暴露 / 替代方案: 只加 ci-unit-tests 前置步骤（本地仍无门控，问题会重演）/ 验证: 二值钩子拦截 + 本地命令复跑 + 重装后真实提交通过 -->
