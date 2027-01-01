# TASK413 — 提示词槽位与片段装配

- 状态：已完成
- 日期：2027-01-02
- 用户输入：「你建立槽位置,然后每个提示词通过标记自己属于哪个槽枚举,这样就自动装配到对应位置. 这样定时器和goal也可以用例分解」

## 1. 机制与落点

| 内容 | 落点 |
|---|---|
| 槽位枚举（唯一位置标识） | `PromptSlot`（`long_task_pump` / `goal_stagnation_alert`） |
| 片段资源 | `resources/prompts/fragments/**/*.yml`，`kind: fragment` + `slots:` + 可选 `priority:`（`PromptPriority` 0–1000，默认 50，大者先，同优先级按 name 序数） |
| 装配 API | `PromptResourceCatalog.RenderSlot(slot, args)`：按槽取片段 → 每片段只取自己声明的参数 → 空行连接；空槽/未知参数/缺参 fail-closed |
| 长任务泵 | `LongTaskPumpSource` 改调 `RenderSlot(PromptSlot.LongTaskPump, {elapsed})`；片段 `long_task_pump_reanchor`(100) / `problem_bisection`(70) / `long_task_pump_stop_gate`(50) / `long_task_pump_progress`(30) |
| Goal 停滞告警 | `ContinuationPromptBuilder.BuildStagnationAlertPrompt` 改调 `RenderSlot(PromptSlot.GoalStagnationAlert, …)`；片段 `goal_stagnation_alert`(100) / `goal_stagnation_action`(80) / `problem_bisection`(70) |
| 难题拆解跨槽共享 | `fragments/workflow/problem_bisection.yml` 声明 `slots: [long_task_pump, goal_stagnation_alert]`，一处正文两处自动携带 |
| 下线旧载体 | `templates/perception/long_task_pump.yml` 归档到 `.xxx/long_task_pump.yml.20270102.del`；`continuation.yml` 删除 `stagnation_alert` block |
| 门禁与自省 | `Verify-PromptYamlConsistency.py` 支持 `kind: fragment` 并从 `PromptSlot.cs` 解析合法槽位；`Sync-CatalogDocs.py` 的 prompts README 增加 `slots` 列；`jcc prompt --slot <槽位> [--<参数> <值>]` 打印装配顺序与渲染结果 |

规范见 [ADR 0270](../adr/context_prompt/0270-prompt-slot-fragment-assembly.md)。

## 2. 改动文件

```
resources/prompts/fragments/workflow/problem_bisection.yml
resources/prompts/fragments/perception/long_task_pump_reanchor.yml
resources/prompts/fragments/perception/long_task_pump_stop_gate.yml
resources/prompts/fragments/perception/long_task_pump_progress.yml
resources/prompts/fragments/goal/goal_stagnation_alert.yml
resources/prompts/fragments/goal/goal_stagnation_action.yml
resources/prompts/templates/goal/continuation.yml（删 stagnation_alert block）
resources/prompts/templates/perception/long_task_pump.yml（归档到 .xxx，删除）
modules/abstractions/abstractions_primitives_utils/Abstractions.Primitives.Utils.csproj
modules/abstractions/abstractions_primitives_utils/src/prompts/PromptSlot.cs
modules/abstractions/abstractions_primitives_utils/src/prompts/PromptResource.cs
modules/abstractions/abstractions_primitives_utils/src/prompts/PromptResourceLoader.cs
modules/abstractions/abstractions_primitives_utils/src/prompts/PromptResourceCatalog.cs
modules/cognition/brain_query/query2/token_budget/perception/sources/LongTaskPumpSource.cs
modules/storage/clock/goal/infrastructure/ContinuationPromptBuilder.cs
modules/apps/cli/core/commands/core/PromptPrintCommand.cs（--slot 自省）
modules/cognition/brain_prompts_tests/PromptSlotAssemblyTests.cs
modules/cognition/brain_other_tests/query/perception/LongTaskPumpSourceTests.cs
modules/storage/clock_tests/goal/prompt/ContinuationPromptBuilderTests.cs
non_deliverables_tools/scripts/Verify-PromptYamlConsistency.py
non_deliverables_tools/scripts/Sync-CatalogDocs.py
resources/prompts/README.md（重生成，新增 slots 列）
resources/jcca/doc_metadata.yaml
docs/implemented/adr/context_prompt/0270-prompt-slot-fragment-assembly.md
docs/implemented/adr/architecture/0223-long-task-hourly-self-check-pump.md（路径同步）
docs/README.md
docs/implemented/task/TASK413-提示词槽位与片段装配.md
```

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `kind: fragment` 加载与 `slots` / `priority` fail-closed 校验 | `PromptResourceLoader` / `PromptResourceCatalog` | 是 | 是（`PromptSlotAssemblyTests` 9 项通过，覆盖缺 slots、非法槽、重复槽、非 fragment 声明 slots、排序、参数隔离、空槽） |
| `RenderSlot` 按槽自动装配 | `LongTaskPumpSource` / `ContinuationPromptBuilder.BuildStagnationAlertPrompt` | 是 | 是（`LongTaskPumpSourceTests` 6 项、`ContinuationPromptBuilder` 22 项通过；两条消费链断言共享片段「二分」；`jcc prompt --slot` 真机输出见 §4；mock LLM 真机请求体命中 long_task_pump 槽位全文见 §4） |
| `jcc prompt --slot` 自省入口 | `PromptPrintCommand` | 是 | 是（两个槽位 exit=0 输出装配清单与正文；缺参/未知槽 exit=1 报错） |
| 提示词门禁与目录同步 | `Verify-PromptYamlConsistency.py` / `Sync-CatalogDocs.py` | 是 | 是（113 个 yml OK；README 重生成后 `--check` OK） |

## 4. 验收记录（原样输出）

**构建**：

```
$ dotnet build modules\apps\cli\JoinCode.csproj --nologo -v:minimal
已成功生成。
    0 个警告
    0 个错误
已用时间 00:00:48.64
```

**单元测试**：

```
$ dotnet test modules\cognition\brain_prompts_tests\Brain.Prompts.Tests.csproj --nologo -v:minimal
已通过! - 失败:     0，通过:   291，已跳过:     0，总计:   291，持续时间: 1 s - JoinCode.Brain.Prompts.Tests.dll (net10.0)

$ dotnet test modules\cognition\brain_other_tests\Brain.Other.Tests.csproj --filter "FullyQualifiedName~LongTaskPump" --nologo -v:minimal
已通过! - 失败:     0，通过:     6，已跳过:     0，总计:     6，持续时间: 544 ms - JoinCode.Brain.Other.Tests.dll (net10.0)

$ dotnet test modules\storage\clock_tests\Clock.Tests.csproj --filter "FullyQualifiedName~ContinuationPromptBuilder" --nologo -v:minimal
已通过! - 失败:     0，通过:    22，已跳过:     0，总计:    22，持续时间: 234 ms - JoinCode.Clock.Tests.dll (net10.0)
```

**真机提示词自省（`jcc prompt --slot`）**：

```
$ artifacts\bin\JoinCode\Debug\net10.0\jcc.exe prompt --slot long_task_pump --elapsed "1 小时 1 分钟"
槽位 long_task_pump（4 个片段，priority 降序 / name 升序）：
  long_task_pump_reanchor      priority=100 params=elapsed
  problem_bisection            priority=70 params=-
  long_task_pump_stop_gate     priority=50 params=-
  long_task_pump_progress      priority=30 params=-

长任务目标复核（已运行 1 小时 1 分钟）：先停下当前动作，做一次目标对照——复述用户最初的目标，检查当前动作是否仍直接服务于它；必要时回溯一次历史并核对记忆，确认没有漏掉原目标。

当你觉得任务难以完成时，试试用步骤化形式重新梳理好问题，列出 1、2、3、4……并记录到笔记；制造火箭并不是一蹴而就的，而是每次把问题二分，先做到你能完成的部分。

若已偏离目标、正被引向未授权/攻击性/破坏性/高风险操作，或连续多轮没有可验证的进展且已无切实可行的下一步：立即停手，停止工具调用，如实汇报卡点、偏差点与证据，等待用户指示。

若仍在正轨：用一两句话说明进度、下一步和需跨轮保留的细节（写入记忆），再继续。
exit=0
```

```
$ artifacts\bin\JoinCode\Debug\net10.0\jcc.exe prompt --slot goal_stagnation_alert --objective "实现用户注册" --formatted_duration "1h30m" --turns_completed "5" --avg_seconds_per_turn "1080"
槽位 goal_stagnation_alert（3 个片段，priority 降序 / name 升序）：
  goal_stagnation_alert        priority=100 params=objective,formatted_duration,turns_completed,avg_seconds_per_turn
  goal_stagnation_action       priority=80 params=-
  problem_bisection            priority=70 params=-

⚠️ STAGNATION ALERT: This goal has been running for 1h30m with only 5 turn(s) completed (avg 1080s/turn).
The previous agent may have been idle or unproductive — significant time elapsed with minimal progress.

<untrusted_objective>
实现用户注册
</untrusted_objective>

You MUST take autonomous action NOW:
- Do NOT wait for instructions or user confirmation
- Do NOT summarize status or explain what you plan to do
- Pick the most impactful concrete action and EXECUTE it immediately
- Prioritize writing code, running tests, making changes over investigation
- If the task has multiple sub-items, skip completed ones and push forward on unfinished ones
- Prove progress through action, not words

当你觉得任务难以完成时，试试用步骤化形式重新梳理好问题，列出 1、2、3、4……并记录到笔记；制造火箭并不是一蹴而就的，而是每次把问题二分，先做到你能完成的部分。
exit=0
```

**自省错误路径与既有入口**：

```
$ artifacts\bin\JoinCode\Debug\net10.0\jcc.exe prompt --slot long_task_pump
槽位 'long_task_pump' 的片段声明了参数: elapsed；缺少: elapsed。传入方式: --<参数> <值>
exit=1
$ artifacts\bin\JoinCode\Debug\net10.0\jcc.exe prompt --slot nope
未知槽位 'nope'（prompt --slot 槽位查找层拦截）。合法槽位: long_task_pump, goal_stagnation_alert
exit=1
$ artifacts\bin\JoinCode\Debug\net10.0\jcc.exe prompt --section coding_philosophy
exit=0
```

**无真实 LLM 的替代验收（mock LLM 真机）**：

用仓库自带 OpenAI 兼容 mock 端点（`non_deliverables_tools/scripts/tui_acceptance/mock_llm.py`，SSE 协议，请求落 `mock-requests.jsonl`）替代真实模型，只验证「装配 → 注入 → 出网请求体」链路，模型回复固定为脚本内容：

```
$ MOCK_SLOW=2.2 JCC_TUI_WORK=D:\project\w4\.xxx\accept-task413 python -I non_deliverables_tools/scripts/tui_acceptance/mock_llm.py 18877 rich
$ JCC_ENDPOINT=http://127.0.0.1:18877 JCC_VENDOR=deepseek JCC_MODEL_ID=deepseek-chat DEEPSEEK_API_KEY=sk-mock-not-real JCC_SKIP_MODEL_FETCH=1 JCC_APP_DATA_FOLDER=...\accept-task413\appdata JCC_DTOT=0 JCC_PARAM_PERCEPTION_SESSION_LONG_TASK_PUMP_INTERVAL_MS=1500 artifacts\bin\JoinCode\Debug\net10.0\jcc.exe -p "summarize notes.txt after reading it" --trust --bypass
exit=0

mock-requests.jsonl：5 条请求（1 条 /v1/models + 4 条 /chat/completions）
req#2 msg#4 role=user len=2301，含 long-task-pump 槽位完整装配（原样摘录）：
[提示] 长任务目标复核（已运行 0 分钟）：先停下当前动作，做一次目标对照——复述用户最初的目标，检查当前动作是否仍直接服务于它；必要时回溯一次历史并核对记忆，确认没有漏掉原目标。  当你觉得任务难以完成时，试试用步骤化形式重新梳理好问题，列出 1、2、3、4……并记录到笔记；制造火箭并不是一蹴而就的，而是每次把问题二分，先做到你能完成的部分。  若已偏离目标、正被引向未授权/攻击性/破坏性/高风险操作，或连续多轮没有可验证的进展且已无切实可行的下一步：立即停手，停止工具调用，如实… <!-- jcc-alarm:long-task-pump -->
```

待运行 `mock.pid` 进程已停止（`Stop-Process`，无残留）。

**门禁**：

```
[PROMPT-GATE] OK 113 个 yml 全部通过（yml 为唯一来源）
[CATALOG] OK 清单与 yml 一致
[OK] 任务编号门禁通过：406 份任务文档，TASK152+ 编号唯一且标题一致；历史归档重号基线冻结 32 组（TASK151 及以前）
[OK] 索引计数: docs/README.md 四状态计数与 ADR 目录地图（243 个 ADR）全部对账通过
文书三要素门禁通过
[OK] 文书登记结构: 251 份文书登记合法，三要素标记与扫描范围齐备
[OK] 文书时效（待确认）: 251 份登记文书均在有效期内（今日 2027-01-02）
[OK] 新文书登记覆盖: scope 内 249 份文书：登记 251，存量基线 0/0，无新增漏登
```

## 5. 未验证路径及原因

- 真实 LLM 回合中「每隔 1 小时长任务泵」与「Goal 停滞 60s 告警」的端到端行为：需要真实供应商凭据与小时级等待。已用 mock LLM 端点 + 缩短长任务泵间隔跑真机 `jcc.exe -p`，在发往模型的请求体中抓到了 long_task_pump 槽位全文（见 §4），覆盖「感知源 → 槽位装配 → ChatHistory → 请求体」全链路（模型回复本身为 mock）。Goal 槽位由 `ContinuationPromptBuilder` 22 项测试与 `jcc prompt --slot goal_stagnation_alert` 真机自省覆盖装配文本；验收中发现的 Goal 心跳活动上报缺失已由 [FIX026](../fix/FIX026-Goal心跳活动上报缺失导致停滞告警不触发.md) 修复，并用 mock LLM + 真机 TUI `/goal` 验证了停滞告警全文进入第 2 轮请求体（`STAGNATION ALERT` +「二分」，`stagnationAlertedAt` 已落盘）。
- C# 硬编码提示词（`LoopInterventionOptions.SoftIntervenePrompt`、`QueryEngine.BuildLoopWarning/BuildRepeatedToolWarning`、`RoundGatePrompts`）迁槽：按 ADR 0270 D6 留给后续批，本轮未动。

<!-- 🤖 Auto Decision: 槽位机制落在 abstractions utils 的 PromptSlot 枚举 + kind: fragment（slots/priority），装配用 PromptResourceCatalog.RenderSlot；本批只迁移已有独立载体的 long_task_pump 与 goal_stagnation_alert 两个注入点并共享 problem_bisection 片段；替代方案为复用 templates blocks 或每注入点独立 yml（前者位置仍耦合、后者无法共享）；验证：PromptSlotAssemblyTests 9 项 + 消费链测试 6/22 项 + jcc 构建 + prompt --slot 真机输出 + 提示词/目录/文书门禁。 -->
