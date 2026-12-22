# ADR 0238-LLM 填写意图感知与机器感知分离

> 根因：机器探测只能回答客观事实，无法替模型判断当前用户任务是否与流程感知相关；把意图机自动推到 Acting/Completed 只是生命周期骨架，不是行为状态机。- 模型可以忽略提示词协议，系统必须诚实地把未填写记为 Ignored，而不是假装完成清理与审核。- 将 LLM 语义与主机观察拆开，才能在诊断中区分“模型没听”“模型判定不相关”“前置阻塞”“模型遵从并完成”。
> 触发条件：涉及「LLM 填写意图感知与机器感知分离」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：已采纳（2026-12-21）
- 关联：[ADR 0237](0237-explicit-flow-perception-and-unique-model-marker.md) / [DSG075](../../../proposed/design/DSG075-显式流程感知与状态机设计.md)

## 决策

1. **机器感知与 LLM 感知两个数据面分离**：OS/项目/Git/会话环境由主机确定性探测驱动，在查询首步投影为 `流程[os]`、`流程[project]`、`流程[git]`、`流程[session:environment]` 等机器事实；人类意图语义（任务相关性、意图摘要、前置条件判断）只能由 LLM 填写。
2. **主机不得代填 LLM 语义**：`SituationSession.FromProbeResult` 只把 `IntentPerceptionMachine` 推进到 `AwaitingReport`，不再自动调用 `ObserveIntent`/`CompletePreconditions`/`TryStartAction`。首步投影向模型暴露单行填写协议：
   `SITUATION_INTENT: relevant=yes|no; precondition=ready|blocked; intent=...; note=...`
3. **真实行为状态机接受“AI 可听可不听”**：`PerceptionSession.ObserveModelOutput` 把本轮模型输出转发给实现 `ILlmOutputPerceptionSource` 的感知源；`SituationPerceptionSource` 解析填写行并驱动状态机：
   - 未填写/解析失败：保持 `AwaitingReport`；收尾记 `Ignored`，不伪造清理或审核。
   - LLM 判定不相关：`Skipped`，不进入行为。
   - LLM 报告相关且前置阻塞：`Blocked`，收尾保留阻塞原因。
   - LLM 报告相关且前置满足：`Ready`；主机观察到模型输出后进入 `Acting`，收尾经 `CleaningUp → Reviewing → Completed/Failed`。
4. **协议解析拒绝回显的说明文本**：只接受 `relevant=yes|no` 的单一取值；`relevant=yes|no`、`relevant=maybe` 等非法值不改变状态。

## 原因

- 机器探测只能回答客观事实，无法替模型判断当前用户任务是否与流程感知相关；把意图机自动推到 `Acting/Completed` 只是生命周期骨架，不是行为状态机。
- 模型可以忽略提示词协议，系统必须诚实地把未填写记为 `Ignored`，而不是假装完成清理与审核。
- 将 LLM 语义与主机观察拆开，才能在诊断中区分“模型没听”“模型判定不相关”“前置阻塞”“模型遵从并完成”。

## 替代方案

- 新增 MCP 工具让模型调用：需要同步工具清单/权限/节点组，成本高且同样可被忽略；当前先用输出协议承载，保留未来替换为工具填写的接口 `ILlmOutputPerceptionSource`。
- 主机从用户输入自动推断意图：违反“LLM 填写”边界，且无法处理模型自身对任务相关性的判断，已否决。

## 影响

- `IntentPerceptionState` 新增 `AwaitingReport`、`Skipped`、`Ignored`；`IntentPerceptionMachine` 新增 `RequestReport`、`ApplyModelReport`、`MarkUnreported`，保留旧 `ObserveIntent/CompletePreconditions` 兼容手工测试。
- `PerceptionSession` 新增 `ObserveModelOutput`，`QueryEngine` 在每轮模型输出后调用。
- 机器采集失败不再伪造成 `流程[intent]=Blocked`，改为 `流程[machine]=Degraded`。
