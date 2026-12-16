# TASK287 真实用户走查第四十一批 — Worktree 跨进程会话恢复与创建噪音收口

- 起点：`w2 = 824de3a4d`（TASK286 / PR #1059 已合并）。
- 方式：真实 `jcc.exe -p` 在 Git worktree 目录（`D:\project\w2` 本身挂载于主仓库 `D:\project\JoinCode`）隔离 `JCC_APP_DATA_FOLDER` 下走查 `/worktree` 全链路，再以新进程复验创建、列表、状态、移除。
- 遵循 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：真实路径复现，错误与状态必须可信。

## 1. 问题与判定

| # | 路径 | 修复前现象 | 判定 |
|---|------|------------|------|
| 1 | `/worktree create <id>` | 创建成功后先冒出一行 `warn: 源配置文件不存在,跳过: …/.jcc/settings.local.yml`，把可选的配置文件当警告吓用户 | P1 噪音，修 |
| 2 | 新进程 `/worktree status <id>`、`/worktree remove <id>` | 创建成功的 worktree 在 `/worktree list` 可见，但 status/remove 全部报「未找到智能体 'demo' 的 worktree」；根因：会话记录只在内存 + 反查路径错误地解析到主仓库根（`D:\project\JoinCode`）而不是当前工作区根（`D:\project\w2`） | P0 创建后无法管理，修 |
| 3 | `/worktree list` | 已有会话不显示「智能体 / 分支 / 创建时间」；根因：git worktree 清单是正斜杠，会话记录是平台分隔符，按原串做 ToLookup 匹配失败 | P1 状态不可见，修 |
| 4 | `/worktree remove` 清理持久化活跃会话 | 移除成功后 `.jcc/settings.local.yml` 仍残留 `activeWorktreeSession`；清理时同样误用主仓库根 | P1 状态残留，修 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| 可选配置文件缺失按 Warning 打给用户 | `WorktreeConfigMiddleware` 缺失源配置文件降为 `LogDebug`（仍保留其他复制异常 Warning） | 真机 `/worktree create probe287` 输出无 `warn:` 行 |
| 内存会话表重启即空，反查用 `FindGitRootAsync` 被解析到主仓库根 | `AgentWorktreeService` 新增 `DiscoverSession`（`GetSessionAsync` 未命中时按当前工作区根反查 `.jcc/worktrees/<id>`）、`AppendDiscoveredSessions` 补扫列表；工作区根统一用 `GitWorkspaceResolver.FindGitWorkspaceDir`；`ClearActiveWorktreeSessionAsync` 同口径 | 真机创建后新进程 `/worktree status` 返回完整状态、`/worktree remove --force` 成功且 `activeWorktreeSession` 被清除 |
| 路径分隔符差异导致会话匹配失败 | `WorktreeCommand.ListWorktreesAsync` 改为 `NormalizeSeparators` 后逐项匹配会话 | `WorktreeCommandTest.Execute_List_SeparatorDifferenceStillShowsSessionMetadata`；`WorktreeCommandTest` 4/4 |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 会话磁盘反查 + 列表补扫 | `AgentWorktreeService.GetSessionAsync` / `GetAllSessionsAsync` | 是 | 是：真实 CLI 创建 `demo` 后，新进程 `/worktree status demo` 输出 Worktree/分支/原始目录/创建时间/未提交更改/未推送提交 |
| 工作区根口径统一 | `DiscoverSession`、`AppendDiscoveredSessions`、`ClearActiveWorktreeSessionAsync` | 是 | 是：真实 CLI `/worktree remove demo --force` 输出 `成功移除 worktree (强制)`，worktree 列表降为 5 项；随后 `/worktree create probe287` → `/worktree remove probe287 --force` 后 `.jcc/settings.local.yml` 被清空为 `{}`（无 `activeWorktreeSession` 残留） |
| 列表路径归一匹配 | `WorktreeCommand.ListWorktreesAsync` | 是 | 是：真实 CLI `/worktree list` 在正斜杠路径下显示 `智能体: demo`、`分支: worktree-demo`、`创建时间: 2026-12-16 13:25:36` |
| 创建噪音降级 | `WorktreeConfigMiddleware.CopyConfigFilesAsync` | 是 | 是：真实 CLI `/worktree create probe287` 从标题直接开始，无 `warn:` 前缀行；随后 `/worktree remove probe287 --force` 清理成功，settings 清空为 `{}`（探针产生的空设置文件已归档） |

## 4. 统一验证

- 编译：`JoinCode.csproj` 0 警告 0 错误。
- 测试：Composition.Tests **1534/1534**、Agents.Tests Worktree 过滤 **105/105** 通过。
- 真机路径：`/worktree create`、`/worktree list`、`/worktree status`（新进程）、`/worktree remove --force`（新进程）全部通过；创建出的探针 worktree、分支与 settings 残留已清理归档。
- 门禁：`Verify-TaskNumbering.py`（280 份任务文档）、`Verify-NoLockPrimitives.py`（28 文件 / 64 处存量，零新增）、`Verify-ConstClassification.py`、`Verify-FeatureFlagCatalog.py`、`Verify-ExplicitOrder.py`、`Verify-SlashCommandPolicies.py`、`Gen-UserReferenceDocs.py --check`、`git diff --check` 全部通过。

## 5. 残余

1. 真实外部模型 API Key 仍不可用；本批不涉及模型对话链路。