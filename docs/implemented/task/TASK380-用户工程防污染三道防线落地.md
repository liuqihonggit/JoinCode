# TASK380 — 用户工程防污染三道防线落地

<!-- TASK-STATUS
status: completed
evidence: P1/P2/P3 全部实现、单测通过并完成真机二值验收（关 -> 开 + 总开关关闭）；P1 .jcc 本地排除提交 9806b7e6f，P2 AI 署名守卫提交 611385a61；P3 hooksPath 收敛 `.xxx/footprint-p3/`；全仓构建 240 项目 0 错
updated: 2026-12-28
-->

- 状态：已完成
- 关联：[ADR 0258](../adr/architecture/0258-user-project-footprint-guard.md) · [ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md) · [ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md)

## 1. 范围与批次

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 项目足迹守卫 | 项目本地 `.jcc/` 幂等写入 git common dir 的 `info/exclude`；会话启动、`/init`、`/commit`、worktree 合并四处接入；父子开关 `ProjectFootprintGitExclude` | 真机关→开同一仓库：关态 `?? .jcc/` 且 `git add -A` 会暂存；开态 `info/exclude` 含 `/.jcc/` 且 `git status` 干净 | 已实现，真机二值通过 |
| P2 AI 署名守卫 | `CommitAttributionGuard` 检查器 + `git_commit` 中间件 + `/commit` 拒绝 + PR 标题/正文剥离；子开关 `ProjectFootprintAttributionGuard` | 关态含 `Co-Authored-By: Claude` 的 commit 放行；开态被拒绝并提示重写，PR 正文署名行被剥离 | 已实现，真机二值通过 |
| P3 worktree hooksPath 收敛 | `WorktreeConfigMiddleware` 开启开关时不写 `core.hooksPath`；子开关 `ProjectFootprintWorktreeHooks` | 关态写共享 `.git/config`；开态无 git config 写入调用 | 已实现，真机二值通过 |

## 2. P1 实现落点

| 编号 | 改动 | 落点 | 已实现 | 已验收 |
|---|---|---|---|---|
| F01 | 开关登记（总开关 `ProjectFootprintGuard` + 子开关 `ProjectFootprintGitExclude`，parent 分级） | `resources/config/feature_flags/flags.yaml` / `JccFeatureFlag.cs` / `JccFeatureFlags.cs` | 是 | 是（`Verify-FeatureFlagCatalog.py`：80 开关 / 多级 58；真机三组环境变量对比） |
| F02 | 项目足迹排除守卫（纯 IFileSystem 解析 `.git`/`gitdir`/`commondir`，幂等追加 `info/exclude`，fail-soft） | `modules/abstractions/abstractions_utils/guard/ProjectGitExcludeGuard.cs` | 是 | 是（`ProjectGitExcludeGuardTests`：通过 6 / 总计 6） |
| F03 | 会话启动接入（CLI + 引擎共用会话入口） | `EngineSessionFactory.cs` / `SessionInitStep.cs` | 是 | 是（真机 `-p` 启动触发 `info/exclude` 写入；启动诊断 `[FOOTPRINT]`） |
| F04 | `/init`、`/commit`、worktree 合并 `git add -A` 前二次守卫 | `InitCommand.cs` / `CommitCommand.cs` / `WorktreeMergeService.cs` | 是 | 是（全仓构建通过；代码路径守卫经 F02 共用单测覆盖） |

## 3. 验收记录

### 3.1 P1 全仓构建与单测

```
[build] 模式=Fast 项目=240 配置=Debug
[build] 通过：240 个项目，用时 00:19.98
已通过! - 失败: 0，通过: 6，已跳过: 0，总计: 6，持续时间: 263 ms - JoinCode.Guard.Security.Tests.dll (net10.0)
```

门禁（P1 相关）：

```
[OK] 开关目录通过：80 开关（多级 58 / 单级存量基线 22）/ 6 阈值 / 1206 参数 / 99 TUI 参数（分域 16 文件）
[OK] 文书三要素门禁通过（236+2 份登记，ADR 目录地图 232 个）
[OK] JCC-A 条例门禁通过
[OK] 参考页与源码一致
```

### 3.2 P1 真机二值（关 → 开，同一输入；证据 `.xxx/footprint-p1/`）

探针：`.xxx/footprint-p1/run_p1_probe.py` 为每个场景新建隔离临时 git 仓库（含 `README.md` 首提交与模拟自动记忆 `.jcc/memory/MEMORY.md`）+ 隔离 `JCC_APP_DATA_FOLDER` + 本地 OpenAI 兼容 mock 服务端（`jcc.exe -p "回复ok" --model gpt-4o-mini`，每场景模型请求 1 次，退出码 0）。

`off`（`JCC_PROJECT_FOOTPRINT_GIT_EXCLUDE=0`）：

```
exclude_text 末尾: # *~
status_after: ?? .jcc/
staged_after_add_all: .jcc/memory/MEMORY.md
```

`on`（`JCC_PROJECT_FOOTPRINT_GIT_EXCLUDE=1`）：

```
exclude_text 末尾: /.jcc/
status_after: （空）
staged_after_add_all: （空）
```

`master-off`（`JCC_PROJECT_FOOTPRINT_GUARD=0` 且子开关=1，验证父级覆盖）：

```
exclude_text 末尾: # *~
status_after: ?? .jcc/
staged_after_add_all: .jcc/memory/MEMORY.md
```

探针结论：`P1_ACCEPTANCE: PASS`。
## 4. P2 实现落点

| 编号 | 改动 | 落点 | 已实现 | 已验收 |
|---|---|---|---|---|
| F05 | 开关登记：总开关 `ProjectFootprintGuard` 下新增子开关 `ProjectFootprintAttributionGuard` | `resources/config/feature_flags/flags.yaml` / `JccFeatureFlag.cs` / `JccFeatureFlags.cs` / `params-guard.yaml` | 是 | 是（`Verify-FeatureFlagCatalog.py`：81 开关 / 多级 59；真机三组环境变量对比） |
| F06 | AI 署名检查器（整行/行内模式、剥离、拒绝原因；正则超时参数化） | `modules/abstractions/abstractions_utils/guard/CommitAttributionGuard.cs` | 是 | 是（`CommitAttributionGuardTests`：通过 18 / 总计 18） |
| F07 | `git_commit` 署名守卫中间件 + 服务/数据驱动管道节点登记 | `GitCommitAttributionGuardMiddleware.cs` / `resources/composition/services/mcp.yaml` / `resources/composition/nodes/web.yaml` / `resources/profiles/base/web.yaml` | 是 | 是（`GitCommitAttributionGuardMiddlewareTest`：通过 5 / 总计 5；真机 `git_commit` 关→开二值） |
| F08 | `/commit` 命中即拒绝并提示重写 | `modules/composition/slash/hands/git/CommitCommand.cs` | 是 | 代码路径与 F06 共用检查器；单测覆盖检查器（无独立 `/commit` 测试桩） |
| F09 | `gh_pr_create` / `gh_pr_edit` 发送前剥离标题与正文署名行 | `modules/tools/gh/handlers/GitHubToolHandlers.PrLifecycle.cs` | 是 | 是（`GitHubToolHandlersPrAttributionGuardTests`：通过 3 / 总计 3，含开关关态放行与开态剥离） |
| F10 | 启动诊断输出署名守卫开关状态 | `modules/apps/cli/entry/startup/core/SessionInitStep.cs` | 是 | 是（真机 `[FOOTPRINT] ... attribution=True/False`） |

## 5. P2 验收记录

### 5.1 P2 全仓构建与单测

```
[build] 模式=Fast 项目=240 配置=Debug
[build] 通过：240 个项目，用时 01:43.47
已通过! - 失败: 0，通过: 18，已跳过: 0，总计: 18 - JoinCode.Guard.Security.Tests.dll (net10.0)
已通过! - 失败: 0，通过: 5，已跳过: 0，总计: 5 - JoinCode.McpToolDispatch.Tests.dll (net10.0)
已通过! - 失败: 0，通过: 3，已跳过: 0，总计: 3 - JoinCode.Gh.Tests.dll (net10.0)
```

### 5.2 P2 真机二值（关 → 开 + 总开关关闭，同一输入；证据 `.xxx/footprint-p2/`）

探针：`.xxx/footprint-p2/run_p2_probe.py` 为每个场景新建隔离临时 git 仓库（首提交 + 已暂存 `change.txt`）+ 隔离 `JCC_APP_DATA_FOLDER` + 本地 OpenAI 兼容 mock 服务端；mock 第一轮返回 `git_commit` 工具调用（message 为单行 `Claude-Session: 2f0777d0aaca`，含 `Co-Authored-By`/`Generated with` 的多行与符号样式由 F06 单测覆盖——`GitCommandRunner` 参数校验对换行与 `<` 的既有拒绝不在本任务范围），随后 `tool_task_wait` 等待后台任务终态，最后返回收尾文本；`jcc.exe -p "提交暂存区变更" --model gpt-4o-mini --permission-mode bypass`，`JCC_DEBUGLOG=1`。

`off`（`JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD=0`）：

```
off_requests=3 off_commit_count=2 off_head_has_marker=true off_deny_reason_in_requests=false
off_staged_after=（空）
[FOOTPRINT] master=True gitExclude=True attribution=False
```

`on`（`JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD=1`）：

```
on_requests=3 on_commit_count=1 on_head_has_marker=false on_deny_reason_in_requests=true
on_staged_after=change.txt
[FOOTPRINT] master=True gitExclude=True attribution=True
```

`master-off`（`JCC_PROJECT_FOOTPRINT_GUARD=0` 且子开关=1，验证父级覆盖）：

```
master_off_commit_count=2 master_off_head_has_marker=true master_off_deny_reason_in_requests=false
[FOOTPRINT] master=False gitExclude=False attribution=False
```

探针结论：`P2_ACCEPTANCE: PASS`。开态第二次请求正文含 `AI 署名标记` 拒绝文案，`git log` 未增加提交且 `change.txt` 仍在暂存区。

门禁（P2 相关）：

```
[OK] 开关目录通过：81 开关（多级 59 / 单级存量基线 22）/ 6 阈值 / 1207 参数 / 99 TUI 参数（分域 16 文件）
[OK] 文书三要素门禁通过
[OK] JCC-A 条例门禁通过
[OK] 参考页与源码一致
```
## 6. P3 实现落点

| 编号 | 改动 | 落点 | 已实现 | 已验收 |
|---|---|---|---|---|
| F11 | 开关登记：总开关 `ProjectFootprintGuard` 下新增子开关 `ProjectFootprintWorktreeHooks` | `resources/config/feature_flags/flags.yaml` / `JccFeatureFlag.cs` / `JccFeatureFlags.cs` | 是 | 是（`Verify-FeatureFlagCatalog.py`：82 开关 / 多级 60；真机三组环境变量对比） |
| F12 | `WorktreeConfigMiddleware` 开启时跳过 `core.hooksPath` 读写；关闭时保留旧逻辑 | `modules/llm/agents_worktree_pipeline/WorktreeConfigMiddleware.cs` / `GlobalUsings.cs` | 是 | 是（`WorktreeConfigMiddlewareHooksPathTests`：通过 2 / 总计 2；真机 `slash_call worktree create` 关→开二值） |
| F13 | 启动诊断补充 `worktreeHooks` | `modules/apps/cli/entry/startup/core/SessionInitStep.cs` | 是 | 是（真机 `[FOOTPRINT]` 行；开态无 `git config core.hooksPath` 调用） |

## 7. P3 验收记录

### 7.1 P3 全仓构建与单测

```
[build] 模式=Fast 项目=240 配置=Debug
[build] 通过：240 个项目，用时 01:57.59
已通过! - 失败: 0，通过: 2，已跳过: 0，总计: 2，持续时间: 253 ms - JoinCode.Agents.Tests.dll (net10.0)
```

### 7.2 P3 真机二值（关 → 开 + 总开关关闭，同一输入；证据 `.xxx/footprint-p3/`）

探针：`.xxx/footprint-p3/run_p3_probe.py` 为每个场景新建隔离临时 git 仓库（首提交，含 `.husky/pre-commit`）+ 隔离 `JCC_APP_DATA_FOLDER`，执行 `jcc.exe slash_call worktree {"action":"create","options":"probe"}`，真实走 `AgentWorktreeService` 的 Worktree 创建中间件管道（诊断 `[ORDER] agent_tool_middlewares: ... WorktreeCreateMiddleware > WorktreeConfigMiddleware > WorktreeSessionSaveMiddleware`），随后用 `git config --local --get core.hooksPath` 读取仓库共享配置。

`off`（`JCC_PROJECT_FOOTPRINT_WORKTREE_HOOKS=0`）：

```
off_exit=0 off_worktree_exists=true off_config_has_core_hooks_path=true
core.hooksPath=D:\project\w1\.xxx\footprint-p3\off\repo\.husky
```

`on`（`JCC_PROJECT_FOOTPRINT_WORKTREE_HOOKS=1`）：

```
on_exit=0 on_worktree_exists=true on_config_has_core_hooks_path=false
git config --local --get core.hooksPath -> exit=1（未配置）
```

`master-off`（`JCC_PROJECT_FOOTPRINT_GUARD=0` 且子开关=1，验证父级覆盖）：

```
master_off_worktree_exists=true master_off_config_has_core_hooks_path=true
```

探针结论：`P3_ACCEPTANCE: PASS`。

门禁（P3 相关，最终运行见提交前记录）：

```
[OK] 开关目录通过：82 开关（多级 60 / 单级存量基线 22）/ 6 阈值 / 1207 参数 / 99 TUI 参数（分域 16 文件）
[OK] 文书三要素门禁通过
[OK] JCC-A 条例门禁通过
[OK] 参考页与源码一致
```