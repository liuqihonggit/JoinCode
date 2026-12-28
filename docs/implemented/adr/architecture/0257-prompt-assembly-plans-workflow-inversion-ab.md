# 0257. 提示词零件装配清单与工作流倒置 AB 实验开关

> 根因：系统提示词各段顺序写死在生成器与 `sections.yaml` 中，调整「验收优先 / 人机交互 / 技术实现」顺序只能改死顺序或复制整套提示词；既无法做顺序与文案解耦的可归因 AB 实验，也容易把动态段移进静态前缀而破坏供应商前缀缓存。需要一种「提示词 = 零件、顺序 = 显式装配清单」的机制，并带可回退的多级开关与逐字节不变的默认臂。
> 触发条件：调整系统提示词常驻静态段的装配顺序、为提示词实验增加实验臂、或消费 `PromptAssemblyPlanner` / `assembly_plans.yaml` / `PromptWorkflowInverted` 系列开关时适用；关键词/AgentMode/CoordinatorMode 条件段的相对顺序、动态段（`CacheBreak=true`）不得被清单移动。
> 有效期：2027-12-28（到期复审；条件变化即重估）

- 状态：accepted（2026-12-28）
- 关联：[ADR 0241](0241-jcca-project-style-regulation.md) · [ADR 0243](0243-governance-elasticity-and-binary-verification.md) · [ADR 0253](0253-all-foreground-execution-mode-switches.md) · [DSG083](../../../proposed/design/DSG083-提示词工作流倒置零件装配AB实验设计.md) · [TASK379](../../task/TASK379-提示词工作流倒置零件装配AB实验落地.md)

## 1. 决策

### D1 零件与显式装配清单

- **零件** = 现有 `SystemPromptSection`（正文仍以 yml 为唯一来源）；**顺序** = `resources/prompts/assembly_plans.yaml` 的 `plans.<planId>` 逗号分隔零件名清单。
- 清单只允许列静态段（`CacheBreak=false`）；未列出的静态段按 `sections.yaml` / 生成注册顺序补在清单之后，新增段落不必同步改所有 plan。
- 未登记段落、重复零件、缺失 plan、清单列出动态段均 fail-closed 抛 `[PROMPT-PLAN]` 错误。
- `default` plan 必须存在且为空清单；总开关关闭或顺序子开关关闭时 `PromptAssemblyPlanner.Apply` 原样返回入参序列，保证默认臂静态前缀逐字节不变。

### D2 前缀缓存硬不变量

- 装配器先按 `SystemPromptSection.CacheBreak` 把段落分为静态组与动态组：清单只重排静态组，动态组保持原相对顺序并固定在动态后缀。
- plan 在进程启动/首次装配时确定，不在回合间切换；切换开关导致的前缀变化属于换臂成本，按实验协议在新进程执行。
- 不在提示词正文写入实验臂名、开关名或 `[PROMPT-PLAN]` 标签；臂信息只进诊断日志与实验台账。

### D3 三级开关（1 总 + 2 子）

| key | env | 默认 | fail_safe | parent | 作用 |
|---|---|---|---|---|---|
| `PromptWorkflowInverted` | `JCC_PROMPT_WORKFLOW_INVERTED` | false | false | — | 总开关；关闭时默认提示词逐字节不变 |
| `PromptWorkflowInvertedOrder` | `JCC_PROMPT_WORKFLOW_INVERTED_ORDER` | true | true | `PromptWorkflowInverted` | 顺序子开关；开启按 `acceptance_first` 清单重排静态段，关闭回退默认顺序 |
| `PromptWorkflowInvertedContent` | `JCC_PROMPT_WORKFLOW_INVERTED_CONTENT` | true | true | `PromptWorkflowInverted` | 文案子开关；开启输出 `acceptance_first` 新段，关闭得到纯顺序臂 |

- 唯一判定入口：L0 共享层 `JccPromptWorkflowMode`（`Inverted` / `InvertedOrder` / `InvertedContent`），消费点只问本类，不各自组合开关。
- 三个开关在 `flags.yaml`、`JccFeatureFlag`、`JccFeatureFlags` 登记并通过 `Verify-FeatureFlagCatalog.py` 分级门禁。

### D4 装配与接线

- `PromptAssemblyPlanner`（`modules/cognition/prompts/core/PromptAssemblyPlanner.cs`）内嵌读取 `assembly_plans.yaml`（LogicalName `JoinCode.Prompts.AssemblyPlans.assembly_plans.yaml`），提供 `CurrentPlanId`、`Apply`、`ComputeOrderFingerprint`。
- 消费点：
  - `DefaultSystemPromptProvider.GetSections()`：先收集 always/agent/coordinator 段并 `BindSnapshot`，再 `PromptAssemblyPlanner.Apply`；
  - `AgentModePromptNodeFactory` / `CoordinatorModePromptNodeFactory`：对各自模式段同样应用 `Apply`，避免节点装配绕过 plan；
  - `SystemPromptMiddleware`：按最终段序列记录 `[PROMPT-PLAN] plan=<id> orderHash=<12位> sections=<n>` 诊断行；`DefaultSystemPromptProvider` 构造时记录 `plan/master/order/content` 开关态势。
- `sections.yaml` 登记常驻段 `acceptance_first`（`AcceptanceFirstSection` 位于 `sections/rules/`），内容开关关闭时返回 `null`，由 `SystemPromptBuilder` 跳过，不占静态前缀字节，也不改变任何既有段落正文。

### D5 顺序表与观测

- `acceptance_first` 清单顺序体现工作流倒置：验收/人机交互段（`acceptance_first`、`verification`、`communicating`、`tone`、`output_efficiency`、`proactive`）→ 交互动作与项目边界（`actions`、`project_rules`、`external_rules`）→ 技术实现段（`coding_philosophy`、`hooks`、`context_compression`、`doing_tasks`）。
- 真机观测：`jcc prompt` 打印实际段序列与每段字符数（默认臂与各实验臂对照）；`jcc prompt --section acceptance_first` 验证新段正文只在文案开关开启时输出；`Verify-ExplicitOrder.py` 继续校验默认臂实际段序列是 `sections.yaml` 的子序列。
- 单元测试守护：`PromptAssemblyPlannerTests` 覆盖默认 plan 原样、静态重排、动态后缀保序、真实 always 段全覆盖与指纹变化；`SystemPromptSectionSnapshotTests` 快照仅新增 `<null>` 的 `acceptance_first` 占位。

## 2. 被否决的替代方案

| 方案 | 否决原因 |
|---|---|
| 直接改死 `sections.yaml` 顺序做实验 | 默认臂与实验臂无法并存，不能回退，也无法用同一构建做 AB 对比 |
| 把全部段（含动态段）按清单整体重排 | 动态段会进入静态前缀，破坏供应商前缀缓存，且每轮尾部变化无法被缓存复用 |
| 把实验臂写进提示词正文当提示 | 污染默认行为且影响缓存；臂标识只应存在日志与台账 |
| 为每个实验臂复制整套 prompt yml | 维护双份正文，内容与顺序无法解耦归因，漂移风险高 |
| 先改写所有旧段落文案再做顺序实验 | 顺序与文案效应混在一起无法归因；先以「纯顺序 B 臂 + 新增总纲 C 臂」分批验证，旧段文案改写后续单列批次 |