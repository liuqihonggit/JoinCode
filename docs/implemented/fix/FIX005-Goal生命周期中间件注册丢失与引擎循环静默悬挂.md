# FIX005. Goal 生命周期中间件注册丢失 —— /goal 显示"运行中"但引擎循环不启动

> 📍 导航: [docs/README.md](../../README.md)（唯一入口）

- 状态：accepted（第一层已修复；第二层遗留，见 §5）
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

## 4. 验收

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

## 5. 遗留问题（第二层，未修复，需后续跟进）

循环已启动，但 agent 首轮在 **spawn / 执行前置阶段** 停滞 20~35s+，期间无 LLM 请求；会话退出时以
`ObjectDisposedException: 'IServiceProvider'` + 循环取消收尾。证据（2026-12-09 真机）：

- 时间线：`spawn-enter → ctx-actor-handle UpdateToolSpecsCmd` ≈ +9.6s；`spawn-initialized → AgentBase 首探针` ≈ +21s（直到 quit 才恢复）。
- 同进程 stderr：`ActorAskDeadlockException: Actor PluginManager Ask 超时(10000ms)`（dream / code-index 插件加载）。
- 线程池快照：`tp=9..14 / available=32764 pending=0` —— **排除线程池饥饿**。
- 多个 ≈10s 间隔符合 Actor `AskAwait` 10s 超时链特征；疑似某 Actor Consumer 被阻塞后级联超时。
- 与本次提示词改动、中间件注册修复均无关（发生在提示词送达 LLM 之前），属更底层基础设施问题。

排查建议：从 `PluginManager` / `ChatContextActor` / 输入转发队列的 Consumer 阻塞面入手；
`bridge_serve` 与 `-p` 均强制 `JCC_LOG_LEVEL=Error`，Warning 级 Ask 超时日志不可见 ——
排查时须临时放开日志级别或按 AGENTS §3.2-4 加 `Diag.WriteLine` 探针。

## 6. 给后续排查者的复现手册

1. 构建：`dotnet build modules/apps/cli/JoinCode.csproj`；MockServer：`artifacts/bin/OpenAI.MockServer/Debug/net10.0/JoinCode.OpenAI.MockServer.exe --port 9901 --config <script>`。
2. jcc 环境：`JCC_ENDPOINT=http://localhost:9901 OPENAI_API_KEY=sk-test-mock JCC_VENDOR=openai JCC_MODEL_ID=gpt-4o JCC_DEBUGLOG=1`。
3. 驱动：`jcc --trust bridge_serve` 后 NDJSON 提交 `{"type":"submit","text":"/goal 优化启动性能","seq":1}`；
   观测量 = `GET http://localhost:9901/__control__/requests` 请求数 + 再次提交 `/goal` 看轮数/Token。
4. 若请求数恒 0：先按 §2 核对 6 条中间件注册仍在（`ClockModuleRegistrationTests`），再按 §5 查 Actor 阻塞。

## 7. 提示落点

- `resources/composition/services/engine.yaml` — 注册契约与丢失后果（缺失 = 循环不启动）。
- `GoalEngine.Runtime.RunGoalLoopAsync` — 循环异常必须显式记录（防"运行中"静默悬挂）。
- E2E `/goal` 剧本注释（`ChatCommandConversationScripts.Phase2.cs`）— 该用例只断言横幅文本，**不验证循环启动**，改 `/goal` 必须补真机验证。
