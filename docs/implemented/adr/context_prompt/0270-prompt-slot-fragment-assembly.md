# 0270. 提示词槽位与片段装配

> 根因：条件注入点的提示词此前散落在三处——独立 template（`long_task_pump`）、`continuation.yml` 的 block（`stagnation_alert`）、C# 硬编码字符串（循环警告、闸门文案）。同一句方法提示想在多个注入点复用，只能复制多份正文，改一处漏一处；新增注入点还要重新决定落在哪个载体。需要用「注入位置 = 槽位枚举」「提示词 = 声明所属槽的片段」把位置与正文解耦，按槽自动装配。
> 触发条件：新增或修改事件型提示词注入点（长任务泵、Goal 停滞告警、循环干预、轮次闸门等）、新增提示词片段 yml、或消费 `PromptSlot` / `RenderSlot` / `GetSlotFragments` 时适用。常驻系统提示词段落（`sections/`、`sections.yaml`、`assembly_plans.yaml`）不走槽位，仍按 ADR 0257 装配。
> 有效期：2028-01-02（到期复审；条件变化即重估）

- 状态：accepted（2027-01-02）
- 关联：[ADR 0241](../architecture/0241-jcca-project-style-regulation.md) · [ADR 0243](../architecture/0243-governance-elasticity-and-binary-verification.md) · [ADR 0257](../architecture/0257-prompt-assembly-plans-workflow-inversion-ab.md) · [ADR 0193](../architecture/0193-docs-governance-and-reading-protocol.md) · [TASK413](../../task/TASK413-提示词槽位与片段装配.md)

## 1. 决策

### D1 槽位枚举是唯一位置标识

- `PromptSlot`（`modules/abstractions/abstractions_primitives_utils/src/prompts/PromptSlot.cs`）枚举全部可注入位置，成员带 `[EnumValue("snake_case")]`，字符串值即 yml 的写法；不另建并行清单。
- 消费点只认枚举：调用 `PromptResourceLoader.Default.RenderSlot(PromptSlot.Xxx, args)`，不认片段名、不拼文案。
- 新增槽位 = 枚举加成员 + 写片段 + 消费点接线，三步缺一不可；枚举加上而没有任何片段的槽位在渲染时 fail-closed。

### D2 片段资源 `kind: fragment`

- 存放于 `resources/prompts/fragments/**/*.yml`，内嵌前缀 `JoinCode.Prompts.Fragments.`（扁平化文件名，全局唯一与现有提示词相同）。
- 必填：`name`（=文件名）、`kind: fragment`、`version`、`slots`（非空、去重、每个值必须是已定义槽位）、`content`。
- 可选：`priority`（`PromptPriority`，0–1000，默认 50；数值大者先出现，同优先级按 name 序数升序）、`params`、`category`、`description`。
- `blocks` 不参与槽位装配（片段只渲染 `content`）；非 fragment 资源声明 `slots` 或 `priority` 一律加载期报错，防止挂错位置。

### D3 装配语义

- `PromptResourceCatalog.GetSlotFragments(slot)` 返回该槽片段的有序列表；`RenderSlot(slot, args)` 依次渲染并以空行（`\n\n`）连接。
- 参数按片段隔离：每个片段只拿到自己 `params` 声明的参数；槽位整体只接受片段并集内的参数名，未知参数或缺失占位符一律抛错（沿用 `[PROMPT-ARG-*]`）。
- 空槽渲染抛 `[PROMPT-SLOT-EMPTY]`，不允许静默返回空串——注入点提示词消失属配置事故。
- `JCC_PROMPT_DIR` 外部目录同名覆盖语义不变：外部同名文件整体替换内嵌片段，新名新增。

### D4 已接线的槽位与消费点

| 槽位 | 消费点 | 片段（priority） |
|---|---|---|
| `long_task_pump` | `LongTaskPumpSource.CollectAsync` | `long_task_pump_reanchor`(100) · `problem_bisection`(70) · `long_task_pump_stop_gate`(50) · `long_task_pump_progress`(30) |
| `goal_stagnation_alert` | `ContinuationPromptBuilder.BuildStagnationAlertPrompt` | `goal_stagnation_alert`(100) · `goal_stagnation_action`(80) · `problem_bisection`(70) |

- `problem_bisection`（难题拆解）一处正文声明两个槽位，长任务泵与 Goal 停滞告警自动同时携带。
- 原 `templates/perception/long_task_pump.yml` 与 `continuation.yml` 的 `stagnation_alert` block 同步下线，正文只保留槽位片段一份。

### D5 门禁与自省

- `Verify-PromptYamlConsistency.py`：`VALID_KINDS` 增加 `fragment`；合法槽位值从 `PromptSlot.cs` 的 `[EnumValue]` 解析（单一真相在 C# 枚举）；校验片段必填 `slots` 与合法值，非片段禁止 `slots`/`priority`。
- `Sync-CatalogDocs.py` 生成的 `resources/prompts/README.md` 增加 `slots` 列。
- `jcc prompt --slot <槽位>` 打印该槽装配顺序、片段元数据与渲染结果（占位符用 `--<参数> <值>` 传入；缺参报错），观测与 `jcc prompt --section` 同级。
- `PromptSlotAssemblyTests` 守护加载期校验、排序、参数隔离与两个真实槽位都含 `problem_bisection`。

### D6 分批边界

- 本批只迁移原有独立载体（template / block）的两个注入点；C# 硬编码提示词（`LoopInterventionOptions.SoftIntervenePrompt`、`QueryEngine.BuildLoopWarning/BuildRepeatedToolWarning`、`RoundGatePrompts`）列为后续批，各自新增槽位枚举值后迁移。
- 常驻系统段、关键词触发段、AgentMode/CoordinatorMode 条件段与 D-ToT 提示词不纳入槽位机制。

## 2. 被否决的替代方案

| 方案 | 否决原因 |
|---|---|
| 复用 `templates` 的 `blocks` 当片段 | 片段需要跨模板被多个注入点引用；blocks 挂在单个资源名下，跨引用要把归属模板写进每个消费点，位置与正文仍耦合 |
| 用关键词触发段承载这类提示 | 关键词匹配只作用在用户输入上，事件型触发（泵、停滞、循环）没有可命中的用户关键词，且触发段会进静态前缀缓存段 |
| 每个注入点各写一份 yml，共享句子复制多份 | 复用句改一次要同步 N 处，漂移后各注入点口径不一致 |
| 槽位值全量写死在每条 yml 由生成器产出枚举 | 枚举值只有增不会改，生成器要扫全仓 yml 并重建整个 utils 项目；手写枚举 + 门禁从枚举反查 yml 成本更低且失败在编译期 |
| 空槽静默返回空串 | 片段被误删或槽位改名后，注入点悄悄不出声，模型行为退化无从察觉；fail-closed 让问题在第一次调用就暴露 |
