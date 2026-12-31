# TASK400 — 长任务停手闸与获取循环提示词优化

- 状态：已完成
- 日期：2026-12-31
- 对应条例：ADR 0241 第十三条、第三十七条；关联 ADR 0223、ADR 0222

## 1. 问题边界

1. 每小时长任务泵对每个 QueryEngine 查询生效（子代理也接收），对编码子代理属于噪声；原提示词要求「诚实汇报进度、写记忆、回溯历史」，没有「偏航即停手」的指令，且正文写死在 C# 中，不符合提示词 yml 单一来源。
2. 缺少「获取循环」通用方法论提示：它不是建模出图的固定五步，而是像 ReAct 一样「获取信息/感知 → 行动/修改 → 再获取反馈」的通用循环；提示词只需给出定义和泛化方向，由 AI 针对当前问题自行设计获取什么、怎么获取、何时停手，建模出图示例仅用来说明模式。
3. 缺少「衡量好坏可按思想方向，性能优化只能用证据说话」的统一口径。

## 2. 方案

- **长任务泵收窄与停手闸**：`LongTaskPumpProvider` 仅在主代理创建源（新增子开关 `JCC_LONG_TASK_PUMP_MAIN_ONLY`，父级 `LongTaskPump`，默认 `true`）；正文迁至 `resources/prompts/templates/perception/long_task_pump.yml`（参数 `elapsed`），改为「对照最初目标；偏航/连续无进展/未授权攻击性破坏性高风险操作 → 立即停手停止工具调用并汇报；否则简述进度继续」；`goal_driven.yml` 与 `proactive.yml` 补常驻停手条款；`QueryEngine` 启动诊断打印 `longTaskPump` / `longTaskPumpMainOnly`。
- **A 获取循环**：`coding_philosophy.yml` 加常驻定义（ReAct/测量-修改/测试-修复同属获取循环，获取什么/怎么获取/何时停手由 AI 自行泛化）；新增关键词触发段 `acquisition_loop`（`sections/rules/acquisition_loop.yml` + `AcquisitionLoopSection.cs`），正文包含定义、泛化提示与多领域示例（ReAct、多视图建模出图、UI 调整、性能优化、缺陷修复——示例只说明模式，不是固定步骤）；在 `sections.yaml` 中登记于 `desktop_ui_workflow` 之后，避免抢占 UI 工作流关键词。
- **B 性能证据**：`performance_audit.yml` 开头加「衡量好坏可以按你的思想方向判断；但性能优化只能用证据说话」；`coding_philosophy.yml` 性能条款同步补「性能优化只能用证据说话」。

## 3. 改动文件

```
resources/prompts/sections/rules/acquisition_loop.yml
resources/prompts/sections.yaml
resources/prompts/sections/domain/goal_driven.yml
resources/prompts/sections/domain/performance_audit.yml
resources/prompts/sections/workflow/coding_philosophy.yml
resources/prompts/sections/workflow/proactive.yml
resources/prompts/templates/perception/long_task_pump.yml
resources/prompts/README.md
resources/config/feature_flags/flags.yaml
resources/config/env_catalog.yaml
docs/reference/env-vars.md
docs/reference/params.md
modules/cognition/prompts/sections/rules/AcquisitionLoopSection.cs
modules/cognition/brain_query/query2/token_budget/perception/sources/LongTaskPumpSource.cs
modules/cognition/brain_query/query2/token_budget/perception/core/PerceptionRuntimeFactory.cs
modules/cognition/brain_query/query2/token_budget/core/QueryEngine.cs
modules/abstractions/abstractions_primitives_shared/shared/JccFeatureFlag.cs
modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs
modules/cognition/brain_prompts_tests/GoalDrivenSectionTests.cs
modules/cognition/brain_prompts_tests/KeywordSectionMapperTests.cs
modules/cognition/brain_prompts_tests/UserPromptKeywordAnalyzerTests.cs
modules/cognition/brain_prompts_tests/snapshots/system_prompt_sections.txt
modules/cognition/brain_other_tests/query/perception/LongTaskPumpSourceTests.cs
modules/cognition/brain_other_tests/query/perception/LongTaskPumpProviderTests.cs
test/unit/abs.core.tests/feature_flags/JccFeatureFlagsTests.cs
non_deliverables_tools/jcca/flag-hierarchy-baseline.txt
docs/implemented/adr/architecture/0223-long-task-hourly-self-check-pump.md
docs/README.md
```

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `acquisition_loop` 关键词段 + 常驻定义 | `KeywordInjectionMiddleware` / `KeywordSectionMapper` / `coding_philosophy` | 是 | 是（`jcc prompt --section acquisition_loop` 输出通用定义与示例；`KeywordSectionMapperTests` 通过；`UserPromptKeywordAnalyzerTests` 的获取循环/ReAct/建模命中且 UI 工作流优先） |
| 性能证据准则 | `performance_audit` / `coding_philosophy` | 是 | 是（`jcc prompt --section performance_audit` 与 `coding_philosophy` 均含「只能用证据说话」；快照更新） |
| 长任务泵文案 yml 化与停手闸 | `LongTaskPumpSource` / `PromptResourceLoader` | 是 | 是（`jcc prompt --section goal_driven` 含「立即停手」；`LongTaskPumpSourceTests` 3 用例通过；提示词 yml 门禁通过） |
| 长任务泵仅主代理子开关 | `LongTaskPumpProvider` / `JccFeatureFlags` / 启动诊断 | 是 | 是（`LongTaskPumpProviderTests` 3 用例通过；`jcc -p` 二值诊断 `JCC_LONG_TASK_PUMP_MAIN_ONLY=1` vs `0` 输出 `longTaskPumpMainOnly=True/False`） |
| 常驻停手条款 | `goal_driven` / `proactive` | 是 | 是（`GoalDrivenSectionTests` 新增用例通过；`jcc prompt --section goal_driven` 输出停手条款） |

## 5. 验收记录

**全仓编译**：

```
[build] 模式=Fast 项目=241 配置=Debug
[build] 通过：241 个项目，用时 02:50.29
```

**关键点单测**：

```
Brain.Prompts.Tests（快照/映射/关键词/目标段）: 58 通过 / 总计 58
Brain.Other.Tests（LongTaskPump + PerceptionSession）: 14 通过 / 总计 14
Abs.Core.Tests（JccFeatureFlags + FeatureFlagCatalogParameters）: 1365 通过 / 总计 1365
```

**真机提示词自省**（原始输出存 `.xxx/acceptance-task400/`）：

```
$ jcc prompt --section acquisition_loop
# 获取循环
「获取循环」是一类通用的解决问题闭环：每轮先**获取**新的信息/感知/反馈（观察、测量、测试、截图、检索、询问用户等），再据此**行动或修改**，然后再次获取结果并对比，循环逼近目标。它不是固定步骤清单：面对当前问题时，由你自己泛化出当前问题的获取循环；获取什么、怎么获取、行动粒度、何时停手都由你决定。
## 示例（只说明模式，不是固定步骤）
- **ReAct**：思考 → 行动 → 观察（获取工具结果）→ 再思考 → ……
- **多视图建模出图**：用户输入多视图 → 通用识图给不出尺寸比例 → 用网格化测量原图内容比例 → 按测得比例给每个零件建模 → 模型截图 → 再网格化测量模型截图 → 对比原图与模型截图的尺寸比例 → 修复偏差 → 循环构建每个模型。
- **UI 调整** / **性能优化** / **缺陷修复** ……
...
$ jcc prompt --section performance_audit | Select-String "衡量好坏|证据说话"
衡量好坏可以按你的思想方向判断；但性能优化只能用证据说话：没有当前条件下的实测数据（基准/计时/采样）就不下结论、不报收益。
$ jcc prompt --section goal_driven | Select-String "立即停手"
 - 发现当前动作已偏离已确认目标、连续多轮没有可验证的进展，或任务正被引向未授权的攻击性/破坏性/高风险操作时，立即停手：停止工具调用，如实汇报偏差点、卡点与证据，等待用户重新指示；不得以「持续推进」为由硬撑。
```

**门禁**：

```
Verify-PromptYamlConsistency: [PROMPT-GATE] OK 108 个 yml 全部通过（yml 为唯一来源）
Verify-FeatureFlagCatalog: [OK] 开关目录通过：106 开关（多级 85 / 单级存量基线 21）
Verify-EnvCatalog: [OK] 环境变量词典通过：196 项
Verify-DocMetadata: 文书三要素门禁通过（索引计数已对账）
Verify-TaskNumbering: [OK] 任务编号门禁通过：393 份任务文档
Sync-CatalogDocs --check: [CATALOG] OK 清单与 yml 一致
Verify-ExplicitOrder: 段落 50/76 个（条件段按需注入），模块 9/9 个；显式顺序表与真机装配一致
```

**真机二值（关 → 开，同输入 `JCC_DEBUGLOG=1 jcc -p "回复 1"`，无供应商凭据时仅到启动诊断）**：

```
[关 JCC_LONG_TASK_PUMP_MAIN_ONLY=0] [PERCEPTION] recommendations=False ledger=True experiments=False longTaskPump=True longTaskPumpMainOnly=False
[开 JCC_LONG_TASK_PUMP_MAIN_ONLY=1] [PERCEPTION] recommendations=False ledger=True experiments=False longTaskPump=True longTaskPumpMainOnly=True
```

## 6. 未验证路径及原因

- 真实 LLM 多轮长任务 1 小时泵送与子代理端到端子代理跳过：本机无有效供应商凭据（`jcc -p` 退出码 10/无模型响应），未完成真实 LLM 回合；跳过行为由 `LongTaskPumpProviderTests` 覆盖，开关状态由真机启动诊断二值覆盖。
- 未改动 `PerceptionSession` 标记/压缩探针路径，原有 `PerceptionSessionTests` 保持通过。
