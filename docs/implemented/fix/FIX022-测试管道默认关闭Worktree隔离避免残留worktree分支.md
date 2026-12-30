# FIX022. 测试管道默认关闭 Worktree 隔离避免残留 worktree 分支

- 状态：completed
- 日期：2026-12-31
- 关联：`TestPipelineRegistration.cs`、`TranscriptPersistIntegrationTests.cs`、`ChatServiceTests.cs`、`ForkSpawnMiddleware.cs`、`AgentWorktreeManager.cs`

## 现象

测试与本地开发后，宿主仓库（w1/w2）不断累积 `worktree-20261230-*-net100-*-parent-N-sub-NN` 分支与 `.jcc/worktrees/` 目录。表现为：

- 分支名由「日期-时间-项目名-当前分支-parent-序号-sub-序号」构成，项目名是测试输出目录 `net10.0` 去点后的 `net100`；
- 运行 `TranscriptPersistIntegrationTests.SendMessageAsync_PersistsTranscriptDelta` 单条用例即新增 2 个 `worktree-*` 分支；`SecondTurn_AppendsWithoutDuplication` 新增 4 个；
- `ChatServiceTests` 三个发送消息用例同样各新增 2 个。

## 根因

测试宿主（`TranscriptPersistIntegrationTests.CreateServiceProvider`、`ChatServiceTests.CreateServiceProviderAsync`）直接构造默认 `WorkflowConfig`（`EnableWorktreeIsolation` 默认 `true`），并调用 `AddAiWorkflowServices + AddTestPipelines`，进程 cwd 位于真实仓库的 `artifacts/bin/Sync.Integration.Tests/Debug/net10.0`。

每轮对话结束后 `QueryLoopMiddleware.RunPostTurnCallbacksAsync` 触发采样后回调，其中 `ExtractMemoriesCallback` 与 `PromptSuggestionCallback` 无条件 `IForkSubAgentManager.ForkAsync`。`ForkSpawnMiddleware.ApplyWorktreeIsolationAsync` 读取全局 `IsWorktreeIsolationEnabled=true`，为子代理执行真实 `git worktree add -B worktree-{agentId}`。Worktree 自动回收只识别 `agent-*` / `wf-*` / `bridge-*` / `job-*`，不识别 `*-parent-*-sub-*`，分支与目录由此长期残留。

## 修复

`TestPipelineRegistration.AddTestPipelines` 在注册管道前把已注册的 `WorkflowConfig` 单例替换为 `EnableWorktreeIsolation = false` 的副本，所有测试宿主统一生效；生产注册路径（`AddWorkflowServices` / `AddAiWorkflowServices`）不受影响。

## 验收（真实输出）

- 修复前复现：单条 `TranscriptPersistIntegrationTests.SendMessageAsync_PersistsTranscriptDelta` 运行后 `git branch --list 'worktree-*'` 新增 2 条（`worktree-20261230-1902-net100-w2-parent-2-sub-01/02`）。
- 修复后单测：
```
dotnet test test/mock/sync.integration.tests/Sync.Integration.Tests.csproj --filter "FullyQualifiedName~TranscriptPersistIntegrationTests|FullyQualifiedName~ChatServiceTests"
已通过! - 失败:     0，通过:     7，已跳过:     0，总计:     7
branches_after=0
```
- 修复后全量：
```
dotnet test test/mock/sync.integration.tests/Sync.Integration.Tests.csproj
已通过! - 失败:     0，通过:    23，已跳过:     0，总计:    23
branches_after=0

dotnet test test/integration/integration.tests/Integration.Tests.csproj
已通过! - 失败:     0，通过:   524，已跳过:     1，总计:   525
branches_after=0
```
- 测试后 `.jcc/settings.local.yml` 保持 `{}`，`git worktree list` 仅剩 JoinCode/main、w1、w2、w3、w4。

### 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|---|
| 常规测试不再真实创建 git worktree | `TestPipelineRegistration.DisableWorktreeIsolation` | `AddTestPipelines` 全部测试宿主 | 是 | 是：Sync.Integration.Tests 23/23、Integration.Tests 524/525 通过，`worktree-*` 分支 0 条 |
| 生产 Worktree 隔离开关不受影响 | 仅改测试管道注册，生产 `AddWorkflowServices` 未改 | `WorkflowConfig.EnableWorktreeIsolation` 默认仍为 `true` | 是 | 是：改动范围仅 `TestPipelineRegistration.cs` |
