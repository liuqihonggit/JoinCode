# ADR 0240-ReAct行为感知观察点与协议行剥离

> 根因：把 LLM 文本当作行为本身，会让「AI 说要动手」直接伪造 Acting→Completed，状态机无法反映真实工具调用是否发生/成功。- 协议行是内部控制面，泄漏到用户回复会污染 CLI/GUI/自动化消费。- enabled-when 计数失真会让链路重建/诊断报告与真实注册表不一致。- 字符串开关名无法在编译期发现拼写或改名，低层又因程序集依赖无法引用 Configuration 门面，枚举下沉可同时解决唯一标记与依赖方向。- 静态缓存预算让运行期覆盖参数无效，且跨电脑验证靠手工步骤不可复现。
> 触发条件：涉及「ReAct行为感知观察点与协议行剥离」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：已采纳（2026-12-22）
- 关联：[ADR 0238](0238-llm-filled-intent-perception-vs-machine-perception.md) / [DSG076](../../../proposed/design/DSG076-显式流程状态机与ReAct行为接线.md) / [TASK336](../../task/TASK336-显式流程状态机深化与开关收口.md)

## 决策

1. **LLM 报告只解锁 `Ready`，`Acting` 必须由主机观察真实行为触发**：`ObserveModelOutput` 只推进到 `Ready/Blocked/Skipped`；工具调用开始或无工具调用的直接回复才触发 `Ready → Acting`。收尾仍为 `Ready` 时记 `Ignored`（`action-not-observed`），禁止主机代填行为。
2. **行为观察点走感知源接口**：`IPerceptionSource` 增加 `ObserveToolCallStarted/ObserveToolCallCompleted/ObserveDirectResponse`（默认空实现接口分离），`PerceptionSession` 转发；`QueryEngine` 在工具批次开始/每个工具结果、`ResponseWithoutToolCalls` 分支起点（早于收尾必达复查的 `FlushForEnd`）接线；`SituationPerceptionSource` 记录行为计数与失败数，收尾 `FinishAction(succeeded)`，审核要求 `ActionSucceeded`。
3. **控制协议行不进入用户可见输出**：流式输出按行拦截 `SITUATION_INTENT:` 合法协议行，普通文本零延迟直通；Complete chunk 与非流式内容同样剥离；原始模型文本仍交给感知解析。
4. **`enabled-when` 计数按真实开关值**：`ResolvePreprocessChainAsync` 注入 `IFeatureFlagService`，带 `enabled-when` 且启用才计入 `declared` 并注册；服务缺失按 fail-closed 排除，并补单测覆盖 on/off/缺失。
5. **开关使用唯一强类型标记**：`JccFeatureFlag` 枚举下沉到 Shared（命名空间不变），`FeatureFlagCatalog.GetBool(JccFeatureFlag)` 为低层唯一布尔入口；可引用 Configuration 的层用 `JccFeatureFlags.*Enabled`；生产代码禁止 `FeatureFlagCatalog.GetBool("字面量")`，由门禁脚本守住。数值参数不纳入布尔枚举。
6. **事件预算运行期读取**：`SituationPerceptionSource` 的字符预算每次采集/分片按 `PerceptionSession.MaxEventChars - 20` 读取并夹取，不缓存为 `static readonly`。
7. **跨电脑切换可重复验证**：提供隔离 `JCC_APP_DATA_FOLDER` 的脚本，改写会话 `meta.json` 的 `environmentHost` 后 `-r` 恢复同一会话，断言 `Switched`/`changed=host` 日志与锚点回写。

## 原因

- 把 LLM 文本当作行为本身，会让「AI 说要动手」直接伪造 `Acting→Completed`，状态机无法反映真实工具调用是否发生/成功。
- 协议行是内部控制面，泄漏到用户回复会污染 CLI/GUI/自动化消费。
- `enabled-when` 计数失真会让链路重建/诊断报告与真实注册表不一致。
- 字符串开关名无法在编译期发现拼写或改名，低层又因程序集依赖无法引用 Configuration 门面，枚举下沉可同时解决唯一标记与依赖方向。
- 静态缓存预算让运行期覆盖参数无效，且跨电脑验证靠手工步骤不可复现。

## 替代方案

- 让 LLM 输出工具调用作为意图报告：仍会被模型忽略且需要改工具 schema，保留文本协议 + 主机行为观察更小侵入。
- 给 Shared 复制一份开关字符串常量：仍是第二真相，改名不同步；否决。
- 全链路无缓冲等待完整回复再过滤：普通文本延迟不可接受；采用按行前缀判定，仅潜在协议行缓冲。

## 影响

- `IntentPerceptionMachine` 增加 `ActionNotObserved` 事件与 `Ready → Ignored` 转换；`SituationSession.FinalizeAtEnd` 不再在 `Ready` 自动 `TryStartAction`，并接收行为是否成功。
- `QueryEngine` 工具执行与无工具分支需转发观察事件；流式输出过滤器新增于 `QueryEngine.Iteration.cs`。
- `JccFeatureFlag` 文件迁移到 `abstractions_primitives_shared/shared/`，`FeatureFlagCatalog` 新增枚举重载；低层 `GetBool("字面量")` 全部替换。
- `BrainParts` 两处预处理链解析传入 `IFeatureFlagService`。
