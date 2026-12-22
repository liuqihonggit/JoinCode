# TASK346 — 子代理 worktree 自动回收与启动残留清扫

- 状态：已完成（构建 0 错 0 警；12 项新增单测通过；开关 ON/OFF 真机二值验收通过）
- 日期：2026-12-23
- 关联：TASK343（Computer Use 补齐）、ADR 0213（开关目录与层级门禁）

## 背景

`w2` 验收运行期间（00:35–01:01）留下 38 个 `worktree-agent-*` 分支与 `.jcc/worktrees/agent-*` 目录。排查结论：

1. 残留来自验收宿主进程里 goal 子代理的 worktree（`agent` 工具 `isolation=worktree`），不是全部工具遍历，也不是桌面验收产生。
2. 根因在生命周期：`WorktreeLifecycleGuard.DisposeAsync` 明确不自动删除，只有显式 `worktree_remove` 或进程内 `AgentServiceImpl.DisposeAsync` 的会话表循环会清理；长驻会话、后台队友、被强杀进程都会泄漏。
3. 兜底也太弱：`HousekeepingService.RunAllCleanupAsync` 只在启动 10 分钟后的后台家政里跑一次；`CleanupStaleWorktreesAsync` 用 `FindGitRootAsync(cwd)` 会把 linked worktree 解析回主仓、默认阈值 30 天、无远程时 `--not --remotes` 恒判"未推送"，等于永不回收。

## 改动

- **任务结束即回收**：`AgentServiceImpl.RunAgentStreamAsync` / `SpawnAgentAsync`（同步）/ `RunBackgroundAgentAsync`（后台）在 `finally` 中调用 `CleanupWorktreeIfNeededAsync`（`OnTaskComplete` 语义：无未提交变更且相对基线无独有提交才删，有变更/有提交保留）；`RunAgentStreamAsync` 主体抽出 `PrepareStreamingAgent` 以满足 JCC9504。
- **启动清扫残留**：`SessionInitStep.RunHousekeepingAsync` 在清理旧会话文件后调用 `housekeeping.CleanupStaleWorktreesAsync(ct)`，异常只记诊断不阻断启动。
- **重写 `AgentWorktreeService.CleanupStaleWorktreesAsync`**：
  - 工作区根优先 `GitWorkspaceResolver.FindGitWorkspaceDir`（当前目录是 linked worktree 时保持自身，不回到主仓）；
  - 未传 `options` 时为自动模式：宽限期取参数 `AgentWorktreeService.AutoReclaimGraceMs`（默认 300000 ms，取代 30 天 `StaleTimeout`）；工作区 HEAD 不可得则安全放弃（不删）；
  - 自动模式额外校验 `git rev-list --count HEAD --not <工作区 HEAD> == 0`，有独有提交即保留；
  - 删除成功后 `git branch -D worktree-<目录名>`，末尾 `worktree prune`；显式传 `options` 的旧路径（临时命名 + 阈值 + 未提交 + 未推送）语义不变。
- **开关**（`flags.yaml` / `JccFeatureFlag` / `JccFeatureFlags`）：总开关 `WorktreeAutoReclaim`（`JCC_WORKTREE_AUTO_RECLAIM`，默认 true，fail_safe true）；子开关 `WorktreeReclaimOnComplete`（`JCC_WORKTREE_RECLAIM_ON_COMPLETE`）与 `WorktreeReclaimOnStartup`（`JCC_WORKTREE_RECLAIM_ON_STARTUP`）；参数 `JCC_PARAM_AGENT_WORKTREE_SERVICE_AUTO_RECLAIM_GRACE_MS` 登记在 `params-llm.yaml`。
- **配套**：新增 `scripts/Clean-AgentWorktrees.py`（默认 dry-run，`--apply` 才删，支持 `--repo` / `--older-than-minutes`）；`AGENTS.md` E2E 隔离行补充验收目录放仓库外与清理脚本/开关说明；`InMemoryFileOperationService` 支持目录时间戳读写（供单测使用）。

## 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 任务自然结束回收无变更 worktree | `RunAgentStreamAsync` / `SpawnAgentAsync` / `RunBackgroundAgentAsync` | ✅ | ✅ 真机 ON（`startup=true complete=true grace=60000`）：子代理 `agent-514ae128` 完成后，同会话 `ls .jcc/worktrees` 无该目录、`git branch --list 'worktree-*'` 为空（`.xxx/wt-accept/case-on.txt`）；OFF 时同会话仍列出 `agent-76fda300` 与分支（`case-off.txt`） |
| 启动清扫残留 worktree | `SessionInitStep.RunHousekeepingAsync` → `IHousekeepingService.CleanupStaleWorktreesAsync` | ✅ | ✅ 真机 ON：启动前播种 2 小时前的 `agent-deadbeef`，运行后 worktree/分支均消失（`case-on.txt` before/after）；OFF：启动后仍保留（`case-off.txt` after） |
| 自动模式宽限期参数 | `FeatureFlagCatalog.GetTimeSpan("AgentWorktreeService.AutoReclaimGraceMs")` | ✅ | ✅ 真机：`grace=86400000` 时 2 小时前的 `agent-deadbeef` 启动不清扫仍保留，新子代理 worktree 仍随完成回收（`case-grace.txt`） |
| 有未提交变更/独有提交保留 | `AgentWorktreeService` 自动模式校验 | ✅ | ✅ 单测：`AutoMode_SkipsWorktreeWithUncommittedChanges` / `AutoMode_SkipsWorktreeWithOwnCommits` / `AutoMode_WhenBaselineHeadUnavailable_DoesNotDeleteAnything` |
| linked worktree 工作区解析 | `GitWorkspaceResolver.FindGitWorkspaceDir` + `CleanupEntriesAsync` | ✅ | ✅ 单测：`AutoMode_UsesLinkedWorktreeAsWorkspaceRoot`（`worktree remove` 均在 linked 工作区根执行） |
| 开关层级二值 | `WorktreeAutoReclaim` → `WorktreeReclaimOnComplete` / `WorktreeReclaimOnStartup` | ✅ | ✅ 真机 ON/OFF 二值对比同上；单测 `StartupFlagOff_FallsBackToLegacyThreshold_AndKeepsWorktree`、`ParentFlagOff_DisablesStartupSweep`、`RunAgentStream_SkipsReclaim_WhenFlagOff` |
| 清理脚本 | `scripts/Clean-AgentWorktrees.py` | ✅ | ✅ 夹具仓库实测：dry-run 输出 `[PLAN] worktree remove / branch -D` 且不改动；`--apply` 删除 `agent-deadbeef` 与 `worktree-agent-deadbeef`，`git worktree list` 仅剩主工作区 |

## 真机记录

环境：`jcc.exe -p "请让子代理检查README" --trust --bypass`，夹具仓库 `.xxx/wt-accept/repo`（主分支 `main`，预播种 2 小时前的 `agent-deadbeef`），mock 端点 `http://127.0.0.1:18849`。

```text
# ON：JCC_WORKTREE_RECLAIM_ON_STARTUP=true JCC_WORKTREE_RECLAIM_ON_COMPLETE=true JCC_WORKTREE_AUTO_RECLAIM=true
before: worktree list -> repo + .jcc/worktrees/agent-deadbeef [worktree-agent-deadbeef]
[Tool] agent({... "isolation": "worktree", "runInBackground": false ...}) -> Agent ID: agent-514ae128
[Tool] bash("ls -1 .jcc/worktrees; echo BRANCH_LIST; git branch --list 'worktree-*'")
  BRANCH_LIST            # 目录列表为空：deadbeef 被启动清扫，新 worktree 随完成回收
after: worktree list -> repo 仅主工作区；git branch -> * main

# OFF：JCC_WORKTREE_AUTO_RECLAIM=false JCC_WORKTREE_RECLAIM_ON_STARTUP=false JCC_WORKTREE_RECLAIM_ON_COMPLETE=false
before: 同上（agent-deadbeef）
worktreePath: ...\.jcc\worktrees\agent-76fda300
[Tool] bash 输出：
  agent-76fda300
  agent-deadbeef
  BRANCH_LIST
  + worktree-agent-76fda300
  + worktree-agent-deadbeef
after: worktree list -> repo+agent-deadbeef；ls .jcc/worktrees -> agent-deadbeef

# GRACE：同上但 JCC_PARAM_AGENT_WORKTREE_SERVICE_AUTO_RECLAIM_GRACE_MS=86400000
[Tool] bash 输出：
  agent-deadbeef        # 2 小时 < 24 小时宽限，启动不清扫；新 agent-b811d673 已随完成回收
  BRANCH_LIST
  + worktree-agent-deadbeef
after: worktree list -> repo+agent-deadbeef
```

## 验证汇总

- 构建：`dotnet build build/sln/JoinCode.slnx -m:1 --no-restore` → 0 警告 0 错误。
- 单测：`WorktreeStaleCleanupTests`（9）+ `WorktreeReclaimOnCompleteTests`（3），12 通过 0 失败。
- 清理脚本：dry-run / `--apply` 均在夹具仓库真机验证。

## 局限

- 任务结束回收仍是 `OnTaskComplete` 语义：子代理有未提交更改或独有提交时保留 worktree 与分支，需人工合并/删除。
- 启动清扫只处理 `.jcc/worktrees` 下临时命名的目录，且只清理工作区自身；被回收时目录修改时间超过宽限期或子进程已退出。
- 进程被强杀时任务结束回收不会执行，依赖下次启动清扫或清理脚本兜底。
