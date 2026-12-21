# DSG076-显式流程状态机与 ReAct 行为接线

> 状态：proposed（2026-12-22 计划实施，验收见 TASK336）
> 关联：[ADR 0240](../../implemented/adr/architecture/0240-react-action-perception-and-protocol-filter.md) / [ADR 0238](../../implemented/adr/architecture/0238-llm-filled-intent-perception-vs-machine-perception.md) / [DSG075](DSG075-显式流程感知与状态机设计.md)

## 1. 问题

1. `SITUATION_INTENT:` 只是文本协议；`ObserveModelOutput` 解析到 `relevant=yes; precondition=ready` 后立刻 `TryStartAction()`，实际工具还没调用就进入 `Acting`，行为状态机没有接上 ReAct 工具生命周期。
2. 同一协议行随流式 `PublishOutput` 与 `PublishCompletion` 泄漏到用户可见回复。
3. `BrainParts.ResolvePreprocessChainAsync` 统计 `enabled-when` 节点时只计 `EnabledWhenFeatureFlag == null`，带开关的节点永远不计入 `declared`，重建日志与真实链路不一致。
4. 低层（Shared / Tools 等）直接 `FeatureFlagCatalog.GetBool("字面量")`，模型/开关名字符串散落，改名时无法编译期发现。
5. `SituationPerceptionSource.EventBudget` 是 `static readonly`，运行期调整 `PerceptionSession.MaxEventChars` 不生效。
6. 跨电脑切换验收依赖人工改写 `meta.json` 并手工核对日志，不可重复执行。

## 2. 目标行为

### 2.1 意图行为状态机（LLM 语义 + 主机行为观察）

| 阶段 | 驱动者 | 条件 | 状态变化 |
|---|---|---|---|
| 报告 | LLM | 输出合法 `SITUATION_INTENT:` | `AwaitingReport → CheckingPreconditions → Ready / Blocked / Skipped` |
| 行为开始 | 主机观察 | `Ready` 且观察到工具调用开始，或观察到无工具调用的直接回复 | `Ready → Acting` |
| 行为记录 | 主机观察 | 每次工具调用开始计数；工具失败累计失败数；直接回复视为一次成功行为 | 不改状态，只记行为结果 |
| 收尾 | 主机 | 查询结束且处于 `Acting` | `Acting → CleaningUp → Reviewing → Completed / Failed` |
| 未观察行为 | 主机 | 收尾仍为 `Ready` | `Ready → Ignored`（`action-not-observed`，不伪造 `Acting`） |
| 未填写/不相关/阻塞 | LLM | 收尾仍为 `AwaitingReport` / `Skipped` / `Blocked` | 如实保持终态，不跑清理/审核 |

审核通过条件增加：行为成功（无失败工具调用；直接回复为成功）且原有探测/锚点/切换提醒条件满足。
直接回复观察挂在 `ResponseWithoutToolCalls` 分支起点，早于收尾必达复查（其内部 `FlushForEnd` 会驱动状态机 finalize），避免直接回复被误记为 `action-not-observed`。

### 2.2 协议行剥离

- 流式输出使用按行缓冲过滤器：当前行一旦不可能是 `SITUATION_INTENT` 协议行（首个非空白字符不匹配协议前缀路径）立即原样输出，不给普通文本增加等待延迟。
- 命中合法协议行的行不进入用户可见输出，但原始内容仍交给 `PerceptionSession.ObserveModelOutput` 解析。
- 非流式/Complete chunk 同样剥离协议行，保证 CLI/NDJSON/TUI 输出一致。

### 2.3 预处理链计数

`ResolvePreprocessChainAsync` 接收 `IFeatureFlagService`：无 `enabled-when` 的节点按 `RequiredCapabilitiesSatisfied` 计数；带 `enabled-when` 的节点按服务实际启用值计数并执行；服务缺失时按 fail-closed 排除。

### 2.4 开关强类型消费

- `JccFeatureFlag` 枚举移至 Shared 层（命名空间不变），`FeatureFlagCatalog` 增加 `GetBool(JccFeatureFlag)` 重载。
- 生产代码禁止 `FeatureFlagCatalog.GetBool("字面量")`；可引用 Configuration 的层继续用 `JccFeatureFlags.*Enabled`，低层用枚举重载。
- 数值参数（`DeletionMaxFiles` 等）不是开关，不混入布尔枚举。

### 2.5 运行期预算与可重复验证

- `EventBudget` 每次采集/分片时从目录读取并按 `[120, 560]` 夹取。
- 新增 `non_deliverables_tools/scripts/Verify-SituationHostSwitch.py`：用独立 `JCC_APP_DATA_FOLDER` 建会话→改 `meta.json` 的 `environmentHost` 模拟换电脑→`jcc -r <sid> -p` 恢复同一会话→断言日志 `env=Switched`、`changed=host` 与锚点回写。

## 3. 验收计划

- 单元：`SituationPerceptionTests`、`SituationPerceptionSourceTests`、`PerceptionSessionTests`、`ChatPreprocessorProfileRebuildTests`、`FeatureFlagCatalog` 相关测试。
- 门禁：`Verify-FeatureFlagCatalog.py`、`Verify-ConstClassification.py`、`Verify-EnvCatalog.py`、编号门禁、新增开关字面量门禁。
- 真机：MockServer 跑通「填写协议→工具调用→`Acting→Completed`」「不填写→`Ignored`」「直接回复→`Acting→Completed`」且用户输出无 `SITUATION_INTENT:`；跨电脑切换脚本原样输出。