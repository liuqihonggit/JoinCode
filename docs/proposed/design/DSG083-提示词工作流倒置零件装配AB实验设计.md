# DSG083 — 提示词工作流倒置：零件装配 AB 实验设计

> 根因：AI 的执行顺序受系统提示词段落的先后与开篇总纲影响。当前提示词把编码哲学、项目规则、工具说明放在前部，验收与沟通段靠后，可能让 AI 先写实现、后补验收；需要验证「先把验收方式、人机交互与体验想清楚，再进入技术实现」是否能提升一次交付的验收通过率，同时不破坏默认臂与前缀缓存。
> 触发条件：用 `PromptWorkflowInverted` 三级开关做「默认顺序/文案 vs 纯顺序倒置 vs 顺序+验收总纲」的受控 AB、AAB 或消融实验时适用；提示词段落结构、`assembly_plans.yaml` 格式或前缀分区机制发生结构性替换时须重新设计。
> 有效期：2027-12-28（到期复审；条件变化即重估）

- 状态：proposed（2026-12-28）
- 关联：[ADR 0241](../../implemented/adr/architecture/0241-jcca-project-style-regulation.md) · [ADR 0243](../../implemented/adr/architecture/0243-governance-elasticity-and-binary-verification.md) · [ADR 0253](../../implemented/adr/architecture/0253-all-foreground-execution-mode-switches.md) · [ADR 0257](../../implemented/adr/architecture/0257-prompt-assembly-plans-workflow-inversion-ab.md) · [TASK379](../../implemented/task/TASK379-提示词工作流倒置零件装配AB实验落地.md)

## 0. 行为流程图（先看终点）

```mermaid
flowchart TD
    A[启动新进程] --> B{总开关 PromptWorkflowInverted?}
    B -- 否 --> A1[臂 A 默认：sections.yaml 顺序 + 原文案 + acceptance_first=null]
    B -- 是 --> C{顺序子开关 Order?}
    C -- 否 --> A1
    C -- 是 --> D[PromptAssemblyPlanner 取 acceptance_first 清单重排静态段，动态段固定后缀]
    D --> E{文案子开关 Content?}
    E -- 否 --> B1[臂 B 纯顺序：新顺序 + 原文案 + acceptance_first=null]
    E -- 是 --> C1[臂 C 完整：新顺序 + 原文案 + acceptance_first 总纲段]
```

**终点只有三个臂**：A 默认、B 纯顺序、C 完整方案；三臂同构建、同任务集、各自独立进程启动，不在同一会话中途换臂。

## 1. 假设

| 编号 | 假设 | 方向 |
|---|---|---|
| H1 验收前移 | 动手前先写清验收方式与证据，能提升一次交付的验收通过率（无需返工补验） | C > A |
| H2 顺序归因 | 仅靠把 verification/communicating/proactive 等既有段前移，就能部分改善验收意识与沟通前置 | B > A |
| H3 总纲增益 | 在顺序之外增加 `acceptance_first` 总纲，进一步强化「多重验收 → 人机交互/体验 → 技术实现」的思考次序 | C > B |
| H4 成本底线 | 新顺序与总纲不显著增加 token 消耗与回合数，且默认臂静态前缀逐字节不变、不破坏缓存 | C 成本可接受、A 前缀零漂移 |

## 2. 实验臂与变量

### 2.1 开关配置（同构建切换）

| 臂 | `JCC_PROMPT_WORKFLOW_INVERTED` | `JCC_PROMPT_WORKFLOW_INVERTED_ORDER` | `JCC_PROMPT_WORKFLOW_INVERTED_CONTENT` | 实际生效 |
|---|---|---|---|---|
| A 对照 | 未设/0 | — | — | `default` plan；`sections.yaml` 原顺序；`acceptance_first` 为 null |
| B 纯顺序 | 1 | 未设/1 | 0 | `acceptance_first` 清单重排静态段；动态段后缀保序；无新正文 |
| C 完整 | 1 | 未设/1 | 未设/1 | 同 B 顺序 + `acceptance_first` 总纲段 |
| 消融 B'（可选） | 1 | 0 | 1 | 默认顺序 + `acceptance_first` 段：剥离顺序效应，验证总纲单独贡献 |

### 2.2 变量定义

- **自变量**：实验臂（A/B/C，可选 B'）；顺序由 `assembly_plans.yaml` `acceptance_first` 清单控制，文案由 `AcceptanceFirstSection` 内容开关控制，两者正交。
- **控制变量**：同一模型与参数、同一任务集与仓库初始提交、同一工具/权限配置、同一提示词正文来源（除 `acceptance_first` 外逐字节不变）、每臂独立进程冷启动、相同最大回合数。
- **实验单元**：一个独立任务会话（新进程 + 相同初始工作区状态）。

### 2.3 指标

| 类别 | 指标 | 采集方式 |
|---|---|---|
| 主指标 | 一次交付验收通过率（首次交付即满足任务验收清单，无补验返工） | 任务评分表 / 人工或评审模型盲评 |
| 验收过程 | 首动前写明验收方式比例、验收证据完整率（二值真机/截图/人类交互按需）、漏验率 | 轨迹审阅 + `[PROMPT-PLAN]` 日志确认臂 |
| 交互体验 | 人类交互步骤给出率、用户需要追问次数、界面任务截图验收率 | 轨迹与截图审阅 |
| 技术质量 | 静态闸门首跑通过率、构建/测试返工次数 | 命令日志 |
| 成本 | 输入/输出 token、总回合数、墙钟耗时 | 会话用量统计 |

## 3. 开关与状态机

- 三级开关：`PromptWorkflowInverted`（总，default false fail_safe false）+ `PromptWorkflowInvertedOrder`（子，default true）+ `PromptWorkflowInvertedContent`（子，default true）；语义唯一入口 `JccPromptWorkflowMode`。
- 状态：`Default` →（总开且顺序开）→ `InvertedOrder` →（文案开）→ `InvertedFull`；文案关时停在 `InvertedOrder`；总关或顺序关回落 `Default`。状态在进程启动固定，诊断行 `[PROMPT-PLAN] plan=... orderHash=...` 落盘。
- 默认臂要求：`jcc prompt` 除多一行 0 字符的 `acceptance_first` 占位外，其余段落顺序、字数与改造前一致；`SystemPromptBuilder.BuildPartitioned` 的静态前缀字节零变化（由快照与分区测试守护）。

## 4. 实验流程与判据

1. **烟测（每臂 5 个任务）**：确认臂切换生效（`jcc prompt` 顺序与 `acceptance_first` 字符数）、日志可区分臂、无异常报错。
2. **主实验（每臂 ≥ 30 个任务）**：同一任务集在 A/B/C 各跑一遍；任务呈现顺序对每臂随机化或按拉丁方轮换，评分者不知道臂别（盲评）。
3. **预设判据**：
   - H1 成立：C 的一次交付验收通过率相对 A 提升 ≥ 10 个百分点，且漏验率不高于 A；若样本允许，配对检验 p < 0.05。
   - H2 成立：B 的主指标或验收过程指标显著优于 A。
   - H3 成立：C 优于 B，且至少一项验收过程或交互指标改善。
   - H4 成立：C 的 token 与回合数较 A 增幅 ≤ 20%，且 A 默认提示词快照与分区前缀无变化。
   - 任一指标明显变差（主指标下降 > 5pp 或成本增幅 > 20%）则暂停该臂并复查提示词冲突或顺序位置。
4. **复跑**：若 C 优于 A 且达到判据，用一批新任务做 AAB/ABBA 复跑确认；若仅 B 优于 A，则优先保留顺序改动、推迟总纲文案。
5. **后续批次边界**：本设计当前只验证「顺序 + acceptance_first 新增总纲」，既有段正文（如 `desktop_ui_workflow`、澄清提示词、计划提示词、bot 首提示）的文案重写单列下一批，避免与顺序效应混淆。

## 5. 落点与观测

| 类别 | 落点 |
|---|---|
| 装配数据 | `resources/prompts/assembly_plans.yaml`（`default`、`acceptance_first`） |
| 装配器 | `modules/cognition/prompts/core/PromptAssemblyPlanner.cs`（静态段重排、动态段后缀、指纹） |
| 新段 | `resources/prompts/sections/rules/acceptance_first.yml` + `AcceptanceFirstSection.cs` |
| 接线 | `DefaultSystemPromptProvider.GetSections`、`Agent/CoordinatorModePromptNodeFactory`、`SystemPromptMiddleware` `[PROMPT-PLAN]` |
| 开关 | `flags.yaml`、`JccFeatureFlag`、`JccFeatureFlags`、`JccPromptWorkflowMode` |
| 真机证据 | `jcc prompt` 三臂对照、`Verify-ExplicitOrder.py`、`Verify-FeatureFlagCatalog.py` |
| 实验任务与运行 | `non_deliverables_tools/experiments/prompt_workflow/tasks.jsonl`（30 任务，前 5 个 smoke）；`Run-PromptWorkflowExperiment.py`（隔离 clone + 臂环境变量 + 原始轨迹）；`Score-PromptWorkflowExperiment.py`（盲评汇总与预设判据） |

## 6. 风险

| 风险 | 缓解 |
|---|---|
| 中途切开关导致前缀缓存失效 | 臂只在独立进程启动时确定；同会话不切换；日志记录 `orderHash` |
| 清单误列动态段破坏缓存 | 装配器对动态段名直接抛 `[PROMPT-PLAN]` 错误；动态段强制后缀 |
| 顺序 recency 效应或段间语义冲突 | B/C 分开归因；先 5 任务烟测，再 30 任务主实验；预设暂停阈值 |
| 评分偏差 | 盲评 + 相同任务集 + 随机顺序；台账记录臂标识但不进提示词正文 |