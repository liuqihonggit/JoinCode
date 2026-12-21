# TASK336-显式流程状态机深化与开关收口

> 关联：[DSG076](../../proposed/design/DSG076-显式流程状态机与ReAct行为接线.md) / [ADR 0240](../adr/architecture/0240-react-action-perception-and-protocol-filter.md) / [ADR 0238](../adr/architecture/0238-llm-filled-intent-perception-vs-machine-perception.md) / [TASK334](TASK334-显式流程感知与状态机落地.md)

## 任务清单

- [x] 1. 先落文档：ADR 0240 / DSG076 / TASK336（编号顺延自 ADR 0239、DSG075、TASK335）
- [x] 2. ReAct 行为接线：`ObserveModelOutput` 只到 `Ready`；工具调用开始/完成、直接回复驱动 `Ready→Acting` 与 `ActionSucceeded`；收尾未观察行为不伪造 `Acting`
- [x] 3. 用户可见输出剥离 `SITUATION_INTENT:`：流式按行过滤器 + Complete/非流式剥离，原始文本仍送感知解析
- [x] 4. `BrainParts.ResolvePreprocessChainAsync` 按 `IFeatureFlagService` 实际值统计 `enabled-when` 节点，服务缺失 fail-closed
- [x] 5. 低层开关字面量收口：`JccFeatureFlag` 下沉 Shared，`FeatureFlagCatalog.GetBool(JccFeatureFlag)` 重载，生产 `GetBool("字面量")` 清零 + 门禁
- [x] 6. `SituationPerceptionSource.EventBudget` 改为运行期读取 `PerceptionSession.MaxEventChars`
- [x] 7. 跨电脑切换可重复 E2E 脚本 `Verify-SituationHostSwitch.py`（隔离 AppData、改 meta host、`-r` 恢复、断言日志/回写）
- [x] 8. 单测 + 全仓编译 + 门禁 + 真机/MockServer 证据，更新四列验收表与验收记录

## 实现要点

- `IPerceptionSource.cs` 新增 `IActionPerceptionSource`（`ObserveToolCallStarted` / `ObserveToolCallCompleted` / `ObserveDirectResponse`）；`PerceptionSession` 异常隔离转发；`SituationPerceptionSource` 实现并记录工具调用数/失败数。
- `SituationMachines`：`IntentPerceptionEvent.ActionNotObserved`、`Ready → Ignored`、`ActionNote`；`SituationSession.FinalizeAtEnd(switchAlertDelivered, actionSucceeded = true)` 不再在 `Ready` 代填 `Acting`，审核要求 `ActionSucceeded`（失败 `review=action-failed`）。
- `QueryEngine`：工具批次启动/结果观察 `ObserveToolCallStarted/Completed`；无工具调用的直接回复观察放在 `ResponseWithoutToolCalls` 之后、收尾必达复查（`CollectMustDeliverAsync` 内会 `FlushForEnd`）之前。
- 新增 `SituationIntentProtocolFilter`：流式按行缓冲，首字符不匹配协议前缀立即直通，独立成行 `SITUATION_INTENT:`/`SITUATION_INTENT：` 整行丢弃；`QueryEngine.Iteration` 流尾 `Flush`、`PublishCompletion` 非流式 `Strip`。
- `JccFeatureFlag` 从 Configuration 移至 `abstractions_primitives_shared/shared/JccFeatureFlag.cs`（命名空间不变）；`FeatureFlagCatalog.GetBool(JccFeatureFlag)` 为低层唯一布尔入口；`JccFeatureFlags.IsEnabled` 委托该重载；`Verify-FeatureFlagCatalog.py` 改用枚举/门面双文件并禁止生产 `GetBool("字面量")`。
- `BrainParts` 两处 `ResolvePreprocessChainAsync` 注入 `sp.GetService<IFeatureFlagService>()`，带 `enabled-when` 节点仅在实际启用且能力满足时计入 `declared`，服务缺失 fail-closed。
- `SituationPerceptionSource.EventBudget` 改为属性每次读取 `FeatureFlagCatalog.GetInt("PerceptionSession.MaxEventChars") - 20` 并夹取 `[120,560]`。
- 新增 `Verify-SituationHostSwitch.py` 与 `Verify-SituationReactFlow.py` 两个隔离 AppData 的真机验收脚本；`docs/reference/gates.md` 重新生成纳入两脚本。

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 行为观察接口 + `IntentPerceptionMachine` 行为状态/备注 + `SituationSession.FinalizeAtEnd` 不伪造 Acting/审核看 `ActionSucceeded` | `PerceptionSession`、`SituationPerceptionSource`、`QueryEngine.ProcessNoToolCallsAsync` / `ExecuteToolCallsForIterationAsync` | 是 | 是：单测 `SituationPerceptionSourceTests` 10/10、`Infra.Utils.Tests` 4/4；真机 `Verify-SituationReactFlow.py` 4 场景全过 |
| 协议行流式/完成过滤器 | `QueryEngine.Iteration`（`HandleStreamContent`、流尾 Flush）、`QueryEngine.PublishCompletion` | 是 | 是：单测跨分片/误删边界用例；真机 3 个带协议场景 stdout 无 `SITUATION_INTENT:` |
| `ResolvePreprocessChainAsync` 按 `IFeatureFlagService` 真相计数 `enabled-when` | `CreateDeferredChatPreprocessor`、`RebuildPreprocessAsync` | 是 | 是：`ChatPreprocessorProfileRebuildTests` 4/4（开/关/缺服务/缺工厂） |
| `JccFeatureFlag` 下沉 Shared + 强类型 `GetBool(JccFeatureFlag)` + 字面量门禁 | 12 个生产文件 13 处 `GetBool("字面量")` 全部替换；`Verify-FeatureFlagCatalog.py` | 是 | 是：全仓 239 项目构建通过；`Abs.Core.Tests` FeatureFlag 28/28；门禁通过（27 开关） |
| `EventBudget` 运行期读取 | `SituationPerceptionSource.CollectAsync`/`Clip`/`AddNotify` | 是 | 是：单测同一进程内 420→400、180→160 动态生效 |
| 跨电脑切换 E2E 脚本 | `jcc -r` 恢复会话、`meta.json` 锚点回写、`JCC_DEBUGLOG` | 是 | 是：`Verify-SituationHostSwitch.py` 8 项断言全过（`env=Switched ... changed=host`） |

## 验收记录（原样输出）

### 全仓构建

```text
[build] 模式=Full 项目=239 配置=Debug
[build] 通过：239 个项目，用时 01:22.66
```

### 单测

```text
JoinCode.Brain.Other.Tests：已通过! - 失败: 0，通过: 787，已跳过: 0（SituationPerceptionSourceTests 10/10、PerceptionSessionTests 8/8）
JoinCode.Infra.Utils.Tests：已通过! - 失败: 0，通过: 602，已跳过: 0；SituationPerceptionTests 4/4
JoinCode.Composition.Tests（ChatPreprocessorProfileRebuildTests）：已通过! - 失败: 0，通过: 4
JoinCode.Abs.Core.Tests（FeatureFlag 过滤）：已通过! - 失败: 0，通过: 28
```

补充：`Infra.Utils.Tests` 第二次全量运行出现一次 `DebugLogBufferTest.GetRecent_CountExceedsBuffer_ReturnsAllAvailable` 失败，单独复跑 1/1 通过（既有全局缓冲并发偶发，首次全量 602/602 通过）。`Composition.Tests` 全量运行 1753/1754，唯一失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 与本改动无交集（输出受本机 `~/.jcc` 配置/凭据状态影响），目标用例 4/4 通过。

### 门禁

```text
[OK] ADR 编号门禁通过：235 个 ADR，历史重号 12 组（冻结基线 12 组）
[OK] 任务编号门禁通过：329 份任务文档，TASK152+ 编号唯一且标题一致；历史归档重号基线冻结 32 组
[OK] 开关目录通过：27 开关 / 6 阈值 / 1172 参数 / 97 TUI 参数（分域 16 文件）
[OK] 数值常量分类台账通过：332 项在册（compiletime=36 / local=12 / unreachable=3 / internal=281）
[OK] 环境变量词典通过：153 项（用户 109 / 诊断 22 / 内部 16 / 测试 6）
[OK] 组织层参考页最新：params.md / errors.md / gates.md / pipelines.md / modules.md
TOTAL_INVARIANTS 8 / ACTIVE 8 / PROBLEMS 0
```

### 真机：ReAct 行为状态机与协议剥离（`Verify-SituationReactFlow.py`）

```text
[OK] tool: llm-report 只推进到 Ready
[OK] tool: 工具开始触发 Acting
[OK] tool: 工具完成被观察且成功
[OK] tool: 收尾 Completed
[OK] tool: 协议行不泄漏到用户可见输出
[OK] tool: 第二轮跟进文本已返回
[OK] direct: llm-report 只推进到 Ready
[OK] direct: 最终直接回复触发 Acting
[OK] direct: 收尾 Completed
[OK] direct: 协议行不泄漏到用户可见输出
[OK] ignored: 未填写协议记为 Ignored
[OK] ignored: 不伪造清理/审核
[OK] ignored: 普通回复正常可见
[OK] tool-fail: 工具失败被观察
[OK] tool-fail: 审核失败 action-failed
[OK] tool-fail: 协议行不泄漏到用户可见输出
[OK] ReAct 行为状态机与协议剥离真机验收通过
```

证据日志（`.xxx/e2e/situation-react-20261222-034050/`）：

```text
tool:
[PERCEPTION-SITUATION] llm-report relevant=True precondition=True state=Ready intent=读取项目规范
[PERCEPTION-SITUATION] action-start tool=read calls=1 state=Acting
[PERCEPTION-SITUATION] action-complete tool=read ok=True calls=1 failures=0 state=Acting
[PERCEPTION-SITUATION] finalize state=Completed cleanup=transient-state-released review=flows-terminal;anchor-recorded

direct:
[PERCEPTION-SITUATION] llm-report relevant=True precondition=True state=Ready intent=直接回答
[PERCEPTION-SITUATION] direct-response started=True state=Acting
[PERCEPTION-SITUATION] finalize state=Completed cleanup=transient-state-released review=flows-terminal;anchor-recorded

tool-fail:
[PERCEPTION-SITUATION] action-start tool=not_a_real_tool_task336 calls=1 state=Acting
[PERCEPTION-SITUATION] action-complete tool=not_a_real_tool_task336 ok=False calls=1 failures=1 state=Acting
[PERCEPTION-SITUATION] finalize state=Failed cleanup=transient-state-released review=action-failed
```

### 真机：跨电脑切换可重复 E2E（`Verify-SituationHostSwitch.py`）

```text
[OK] 首次运行在隔离 AppData 创建会话 meta.json
[OK] 首次运行写入 environmentHost 锚点
[OK] 恢复同一会话命中会话恢复步骤
[OK] 恢复后探测为 Switched 且 changed=host
[OK] 恢复后感知会话完成装配
[OK] 锚点回写当前主机（不再保留 OLD-PC）
[OK] 锚点回写为首次运行识别出的当前主机
[OK] 同一会话 meta.json 未被替换为其他会话
[OK] 跨电脑切换可重复 E2E 验收通过
```

日志关键行（`.xxx/e2e/situation-host-switch-20261222-034123/resume-run.log`）：

```text
[PERCEPTION-SITUATION] wired intent=AwaitingReport env=Switched os=Ready project=Ready git=Ready changed=host
```

## 未验证路径与原因

- 真实上游 LLM 不参与本轮验收：协议填写/不填写、工具成功/失败均由本地 OpenAI SSE 端点脚本驱动（隔离 AppData、无需真实凭据）；`verify` 脚本已覆盖流程接线与输出剥离。
- GUI/TUI 路径未单独录制：本次输出过滤挂在 `QueryEngine` 的统一流式/Complete 发布点，CLI 真机已验证；TUI 复用同一发布链路但未启动交互界面逐帧验证。