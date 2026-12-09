# FIX005. Goal 生命周期中间件注册丢失 —— /goal 显示"运行中"但引擎循环不启动

> 📍 导航: [docs/README.md](../../README.md)（唯一入口）

- 状态：fixed（三层根因全部修复并真机验收，见 §2/§5/§6）
- 日期：2026-12-09
- 关联：TASK105（Goal 权限模式中间件）、ADR 0180 / 0182（YAML 服务装配）、ADR 0077（MockServer 联合测试）

## 1. 复现

真实 jcc.exe + MockServer（ADR 0077），经 `bridge_serve` NDJSON 提交 `/goal 优化启动性能`：

```
状态: 运行中   轮数: 0   Token: 0   已用时间: 00:00:30
GET /__control__/requests → total_requests = 0（30s 窗口内无任何 LLM 请求）
```

横幅正常、状态"运行中"，但一个回合都没跑、一个请求都没发；`/goal` 二次查询依旧轮数 0。
`-p` 单发模式同样无请求，但该模式进程随命令即退，不作为判定依据。

## 2. 根因（第一层，已修复）

1. 服务装配迁入 YAML（commit `a3e9e7c56`，"删除 953 处 Register 特性"）删除了 6 个 Goal 生命周期中间件的
   `[Register(typeof(IGoalLifecycleMiddleware), ServiceLifetime.Singleton)]`，但
   `resources/composition/services/engine.yaml` 未补条目。
   迁移前 6 个类均有 `[Register]`，迁移后全仓 YAML 零匹配（已用 `git grep a3e9e7c56^` 与当前树对比确认）。
2. `PersistentGoalRegistry.CreateEngine()` 解析 `IEnumerable<IGoalLifecycleMiddleware>` 得到**空集合（非 null）**，
   `GoalEngine` 构造出**空生命周期管道**。
3. `StartViaPipelineAsync` 的 `ctx.ShouldStartEngineLoop` 只由 `GoalEngineControlMiddleware` 置位 →
   永远 `false` → `RunGoalLoopAsync` 从未启动。状态停在 Pursuing，轮数/Token 恒 0。
4. 连带 TASK105 D1 的 Goal 权限切换（`GoalPermissionModeMiddleware` → Unattended）同样从未生效。

## 3. 修复

| 改动 | 位置 |
|---|---|
| goal 场景补 6 条 `IGoalLifecycleMiddleware` 注册（顺序：StateValidation → EngineControl → HeartbeatControl → PermissionMode → StateTransition → CompletionSignal） | `resources/composition/services/engine.yaml` |
| 注册契约测试：断言 goal 场景注册全部 6 个中间件实现类型 | `test/unit/host.tests/engine/ClockModuleRegistrationTests.cs` |
| 引擎循环异常显式 `LogError`（循环 Task 无人 await，此前异常被静默吞掉，表现为"运行中"悬挂） | `modules/storage/clock/goal/core/goal_engine/GoalEngine.Runtime.cs` |

## 4. 验收（第一层）

- 编译：`Slash.csproj` / `JoinCode.csproj` 0 警告 0 错误。
- 单测：`ClockModuleRegistrationTests` 1 项通过；`GoalCommandTest` 35 项、`AskClarify` 23 项、`NativeTui ClarifyModeTests` 7 项通过；官方 E2E `/??`+`/goal` 2 项通过。
- 真机探针（临时 `[GOALDIAG]`，取证后已撤）：

```
[GOALDIAG] start-pipeline done shouldStart=True mode=Auto   ← 中间件已生效（PermissionMode 已执行）
[GOALDIAG] loop-enter                                        ← 引擎循环启动
[GOALDIAG] graph-ready start=agent                           ← Graph 调度启动
[GOALDIAG] agent-node node=agent hasAgentService=True        ← agent 节点派发
```

修复前 `ShouldStartEngineLoop` 恒 false（空管道）；修复后进入图调度 —— 第一层闭环。

## 5. 第二层根因与修复：首个 git 子进程继承父 stdin 管道，挂死直到用户下一次输入

第一层修复后循环能启动，但 agent 首轮 spawn 卡 20~60s 且无 LLM 请求。真机探针（`[GOALDIAG]`，
取证后已撤）定位到 `WorktreeGitInfoMiddleware → AgentWorktreeService → GitCommandRunner →
PhysicalProcessService` 的**第一个 git 子进程**：

```
[GOALDIAG] git-proc-begin 11:19:00.647 args=branch --show-current cwd=D:\project\w3
[GOALDIAG] git-proc-end   11:19:10.580 args=branch --show-current exit=0   ← 卡 9.93s
```

- 60 秒完全静默实验：`git branch --show-current` 卡了整整 59.94s，**直到驱动向 jcc stdin 写入
  下一行 NDJSON 后 7ms 才退出**；随后 `git rev-parse HEAD` 仅 30ms。
- 同窗口 `wmic`：git 进程存活、CPU 时间 0；线程全为 Wait（主线程 Executive、3 线程 WrQueue）——
  纯阻塞等待，非计算。
- 系统 shell / Python 嵌套管道实验均不复现（git 11~25ms）⇒ 与 jcc 特有环境相关。

**根因**：`ProcessStartInfoBuilder` 仅在 `ProcessOptions.StandardInput != null` 时设置
`RedirectStandardInput=true`；git 命令未设置 → 子进程**继承 jcc 的 stdin 句柄**。bridge/TUI 下
jcc 的 stdin 是永不 EOF 的用户输入管道（bridge 为 NDJSON 管道），git 拿到该可读句柄后阻塞等待
数据，直到管道上有新数据/进程退出。

**修复**：一次性 git/gh 命令强制空 stdin（EOF），切断继承。
`GitCommandRunner.ExecuteAsync` / `DetectStaleConflictMarkersAsync` / `GitHubCommandRunner.ExecuteAsync`
均加 `StandardInput = string.Empty`（= RedirectStandardInput + 写入 0 字节 + 立即关闭）。

**验收（真机，MockServer 9901）**：

```
git-proc-end 11:23:35.048 args=branch --show-current exit=0   ← 30ms（修复前 30.8s）
MOCK-REQUESTS-AFTER-30S: 1 first-at(s): 4.1                   ← 首个 LLM 请求 4.1s 内发出
```

守卫测试：`GitCommandRunnerTests.ExecuteAsync_OneShotCommand_UsesEmptyStdinEof` 与
`DetectStaleConflictMarkersAsync_UsesEmptyStdinEof`（Moq 捕获 ProcessOptions 断言空 stdin）。

## 6. 第三层根因与修复：引擎循环的 CTS 链接 turn token

`StartViaPipelineAsync` / `StartDirectAsync` 用 `CancellationTokenSource.CreateLinkedTokenSource(
cancellationToken)` 创建 `EngineCts` —— 其中 `cancellationToken` 是**当前对话回合**的 token。
回合收尾/用户 interrupt 会取消它 → goal 自主循环随单个回合陪葬。与 Resume 路径（独立
`new CancellationTokenSource()`）语义不一致。

**修复**：两处改为独立 `new CancellationTokenSource()`；引擎生命周期仅由 Pause/Clear/
MarkCompleted/MarkUnmet 与容器 Dispose 显式管理。

## 7. 端到端验收（三层修复后）

同一驱动（`/goal 优化启动性能` + 90s 静默观察 + 二次 `/goal` 状态查询）：

```
loop-enter → agent 节点 4s 完成(tokens=136) → reviewer 节点 4s 完成(tokens=36) → loop-exit status=Achieved
状态: 已完成   轮数: 2   Token: 169   已用时间: 00:00:07
MockServer /__control__/requests：agent + reviewer 各 1 个 LLM 请求
```

## 8. 遗留问题（未修复，已知行为，非死锁）

- **goal 会话退出比普通会话慢 ~3s（已定位，设计内行为，非缺陷）**：quit 窗口 dotnet-dump 抓栈
  （2026-12-09）显示挂点链为
  `AsyncHostWrapper.DisposeAsync → Host.DisposeAsync → AgentServiceImpl.DisposeAsync →
  AgentWorktreeManager.CleanupWorktreeAsync → WorktreeLifecycleGuard.ReleaseCoreAsync →
  GitCommandRunner → git 子进程 WaitForExitAsync`——
  goal agent spawn 产生的 worktree 在宿主退出时由 `AgentServiceImpl.DisposeAsync`
  （AgentServiceImpl.Messaging.cs 遍历全部 worktree sessions）执行 `git worktree remove` 清理，
  ~3s 即 git 删目录+更新元数据的真实成本（普通会话无 worktree，0.2s 退出）。
  另注：多个残留 worktree 时该循环串行清理，耗时线性叠加；若未来并发 agent 会话退出明显变慢，
  可将该 foreach 改为并行清理（worktree 之间相互独立）。
- ~~goal 会话内可见 `ActorAskDeadlockException: Actor PluginManager Ask 超时(10000ms)`
  （dream / code-index 插件加载）~~ —— 已由 [FIX006](FIX006-插件加载续体内联劫持插件管理器消费线程.md) 修复
  （根因是 Reply 裸 TCS 续体内联劫持消费线程，普通会话同样触发，与 goal 无关）。

## 9. 给后续排查者的复现手册

1. 构建：`dotnet build modules/apps/cli/JoinCode.csproj`；MockServer：`dotnet run --project test/mock/open_ai.mock_server -- --port 9901 --config <json>`（Replay 脚本在 `scripted_turns`，用尽后走 `default_response`）。
2. jcc 环境：`JCC_ENDPOINT=http://localhost:9901 OPENAI_API_KEY=sk-test-mock JCC_VENDOR=openai JCC_MODEL_ID=gpt-4o JCC_DEBUGLOG=1 JCC_DTOT=0`。
3. 驱动：`jcc --trust bridge_serve` 后 NDJSON 提交 `{"type":"submit","text":"/goal 优化启动性能","seq":1}`；
   观测量 = `GET http://localhost:9901/__control__/requests` 请求数 + 再次提交 `/goal` 看轮数/Token。
4. 若请求数恒 0：按 §2 核对 6 条中间件注册（`ClockModuleRegistrationTests`）→ §5 验证 git 子进程是否秒回
   （`git branch --show-current` 若在 jcc 内卡住即回归）→ §6 核对 EngineCts 是否再次链接 turn token。
5. bridge_serve 强制 `JCC_LOG_LEVEL=Error`，Warning/Info 不可见 —— 排查时按 AGENTS §3.2-4 加
   `Diag.WriteLine` 探针（`JCC_DEBUGLOG=1` 时可见），取证后撤除。

## 10. 提示落点

- `resources/composition/services/engine.yaml` — 注册契约与丢失后果（缺失 = 循环不启动）。
- `GoalEngine.Runtime.RunGoalLoopAsync` — 循环异常必须显式记录（防"运行中"静默悬挂）。
- `GitCommandRunner` / `GitHubCommandRunner` — 一次性命令必须空 stdin EOF（继承父 stdin 管道会等数据挂死）。
- `GoalEngine.Commands` 的 EngineCts 创建点 — 禁止链接 turn token（单轮取消不得杀死自主循环）。
- E2E `/goal` 剧本注释（`ChatCommandConversationScripts.Phase2.cs`）— 该用例只断言横幅文本，**不验证循环启动**，改 `/goal` 必须补真机验证。
