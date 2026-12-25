# TASK368 统一澄清模块与实现路径图要求

- 状态：已完成
- 日期：2026-12-26
- 范围：`modules/composition/slash`（新增 `ai/clarify/`）、`modules/abstractions/abstractions_primitives_shared`（`JccFeatureFlag`）、`modules/abstractions/abstractions_primitives_configuration`（`JccFeatureFlags`）、`modules/composition/composition_tests`（新增 `ai/ClarificationPromptBuilderTests.cs`）、`resources/config/feature_flags/flags.yaml`、`resources/config/env_catalog.yaml`、`docs/reference`（自动生成的两页）
- 依据：ADR 0241（JCC-A 条例）

## 目标

把 `/ask`（别名 `/??`）与 `/goal` 各自硬编码的澄清提示词收口为一个共享澄清模块，并把「先澄清 → 画实现路径图 → 确认才完成 → 实施中改图」写进同一份提示词契约。`/goal` 的 GoalSpec 6 字段收集作为共享模块的一种输出模板，不再是另一套澄清。

## 已拍板结论

1. **全统一**：公共段（触发判定 / 第一轮只澄清 / 兜底检索 / 画图 / 活文档）+ 输出模板（`Ask` 需求清单、`GoalSpec` 6 字段）；两边共用同一套阶段、完成标记与出口。
2. **总结出图，确认后才完成**：澄清总结时出实现路径图；用户确认（或改图后再确认）后，`/ask` 才输出 `【需求已明确】`，`/goal` 才输出 GoalSpec JSON 进入自主循环。
3. **图按项目文档规范落盘**：写入目标项目要求的文档位置（读该项目的 AGENTS.md / docs 约定；本仓 → `docs/` 下 task 文档）；项目没有约定时默认 `实现路径-<任务名>.md`。
4. **图必须可验收**：每张图必须标验收位置，可以在阶段之间做**中间验收**（不用等全部做完）；每张图必须写清用户怎么测——原样可敲的命令、按钮 / 菜单名、连续动作步骤 + 预期结果，写不出测法就不算交付。

## 现状校正：TASK347 之后 `/goal <目标>` 主链已不走 GoalSpec 收集

开工核查（以仓库代码为准）发现，TASK347（2026-12-23）已把 `/goal <目标>` 主链改为 GoalEngine 直接启动（`GoalCommand.StartGoalAsync`），**不再**向用户逐个询问 6 个字段。仓库里 `/goal` 的澄清入口只剩：

- `GoalSpecPromptBuilder.Build` ← `GoalCommand.StartGoalSpecCollectionViaRegistryAsync`（仅 `IGoalEngine` 未注册的 registry 回退路径）。

本次处置（项目经理裁定）：

- ✅ 按「共享澄清模块接上两处消费点」把 `/goal` 的 GoalSpec 模板入口接上共享模块（`ClarificationPromptBuilder.Build(ClarificationTemplate.GoalSpec, …)`），旧提示词保留为 `GoalSpecPromptBuilder.BuildLegacy`（总开关关闭时回退）。
- ❌ **没有**把澄清强行塞回 `/goal` 主链：那会回退 TASK347 的直接启动决定；且 Goal 循环回合跑在无人值守子 agent 里，用户根本看不到提问（TASK249 已记录过这个架构缺口）。
- 若要恢复 `/goal` 前置澄清：另立任务。做法是 TUI 侧 `ClarifyModeEngine` 同级拦截 `/goal` 作普通澄清回合 + 用户确认后由宿主解析 GoalSpec JSON 再调 `IGoalEngine.StartAsync`。
- 真机佐证（原样输出，见下方二值表）：`jcc -p "/goal 让登录页首屏快一点"` 在非交互入口被 TASK290 拦下——`当前没有交互式会话，无法持续运行自主目标，未启动 Goal`。

## 八条要求 → 共享澄清模块映射

| # | 要求 | 共享模块中的落点 |
|---|---|---|
| ① | 目标 / 范围 / 交付物 / 验收标准缺一，或有多种合理做法 → 才触发 | 公共段·【触发与边界】1–2；清晰需求不打扰 |
| ② | 第一轮只澄清，1–3 个选择题，带推荐项，最多两轮 | 公共段·【触发与边界】3 +【澄清规则】1–3；阶段=澄清 |
| ③ | 用户答不上来 → 查 GitHub + 网络，2–3 条候选路线 + 推荐 + 来源 | 公共段·【澄清规则】4 |
| ④ | 动工前必画实现路径图（Mermaid，写进项目要求文档） | 公共段·【实现路径图】1、4；阶段=画图 |
| ⑤ | 一任务一张图，可拆多张，不凑数 | 公共段·【实现路径图】2 |
| ⑥ | 面向用户表达：业务语言、少术语 | 公共段·【实现路径图】3 |
| ⑦ | 实施中图不对就改同一份，并告知 | 公共段·【实现路径图】6；【确认与完成】2–3 |
| ⑧ | 每张图必须标验收位置（可做中间验收），并写清用户怎么测：命令 / 按钮 / 连续动作 + 预期 | 公共段·【实现路径图】4–5（双框节点 `[[✅ 验收点 N：…]]` + 「你怎么测」表） |

## 实现路径图（落地后回填）

一句话：从「两套各写各的澄清」到「一份共享澄清模块 + 两边共用 + 都带项目文档里的实现路径图」；落地位置与 TASK347 校正都标在图上。

```mermaid
flowchart TD
    S["起点：/ask 与 /goal 各写一套澄清提示词"] --> P1["① 立契约（TASK368）<br/>完成标记 · 退出词 · 默认图文件名"]
    P1 --> P2["② 建共享澄清模块<br/>slash/ai/clarify/：ClarificationContract / Template / PromptBuilder"]
    P2 --> V1[["✅ 中间验收 1：模块就位<br/>Build-AllDomains + ClarificationPromptBuilderTests"]]
    V1 --> P3["③ 接 /ask 三入口<br/>CLI 循环 · headless 单轮 · TUI 澄清模式"]
    P3 --> V2[["✅ 中间验收 2：/ask 可试<br/>jcc -p '/ask 我想做个登录页' 抓请求体"]]
    V2 --> P4["④ 接 /goal 的 GoalSpec 模板入口<br/>GoalSpecPromptBuilder → 共享 GoalSpec 模板"]
    P4 --> V3[["✅ 中间验收 3：GoalSpec 模板契约<br/>GoalSpecPromptBuilderTests 7/7"]]
    V3 --> P5["⑤ 开关分级 + 全仓验证<br/>UnifiedClarification / ClarificationPathDiagram"]
    P5 --> V4[["✅ 终验：开关关→开二值<br/>mock 抓请求体对照"]]
    V4 --> P6["⑥ 提交 PR"]
    P6 --> E["终点：一份澄清模块两边共用，都带项目文档里的实现路径图"]
    P4 -.->|"⚠ TASK347 现状：主链直启、不经 GoalSpec 收集；本次不改回（见「现状校正」）"| E
```

## 验收点与「你怎么测」

（本次已按此表逐项跑过，证据见下方各节；TUI/CLI 的测法就是敲命令 + 回车，不涉及按钮。）

| 验收点 | 位置 | 你怎么测（照着做） | 预期看到 |
|---|---|---|---|
| 中间验收 1 | ② 共享澄清模块建好后 | 仓库根运行 `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed`（改到 `flags.yaml` 会自动升级全仓）；再 `dotnet test modules/composition/composition_tests/Composition.Tests.csproj --filter ClarificationPromptBuilderTests` | 编译 240 项目 0 警告；契约测试 10/10：公共段含「验收位置 + 中间验收 + 你怎么测 + GitHub 兜底 + 第一轮只澄清」，`Ask` / `GoalSpec` 两模板都在，总开关关=旧提示词原样 |
| 中间验收 2 | ③ `/ask` 三入口接完后 | 带 mock LLM（见「真机二值验收记录」）跑：`jcc -p "/ask 我想做个登录页"`、`jcc -p "/?? 帮我把项目跑起来"`；TUI 里输入 `jcc` → `/ask 我想做个登录页` | mock 收到的请求体（TUI 路径由宿主注入的 `AskClarifyPrompts.SystemPrompt`）含【触发与边界】【澄清规则】【实现路径图】【确认与完成】【输出模板 · 需求清单】，结尾 `用户需求: …`；`/??` 别名结果相同 |
| 中间验收 3 | ④ GoalSpec 模板接完后 | `dotnet test test/integration/integration.tests/Integration.Tests.csproj --filter GoalSpecPromptBuilderTests` | 7/7：6 字段 + JSON schema + hint/预填约束 + 执行流程；⚠ 真机 `/goal 让登录页首屏快一点` 现状是直接启动目标循环（TASK347），不再逐题问 6 字段——见「现状校正」 |
| 终验 | ⑤ 开关关→开后 | 同一输入关→开各跑一次：`$env:JCC_UNIFIED_CLARIFICATION=0; jcc -p "/ask 我想做个登录页"` → `=1` 再跑；子开关 `$env:JCC_CLARIFICATION_PATH_DIAGRAM=0` 再跑；`/goal` 同法 | 0=旧提示词；1=共享澄清新提示词（选择题 + 画图 + 验收点 + 确认点）；子开关 0=统一澄清但去掉实现路径图。原样请求体见下方二值表 |

## 开关与参数

| 开关 | 环境变量 | 层级 | 默认 | 行为 |
|---|---|---|---|---|
| `UnifiedClarification` | `JCC_UNIFIED_CLARIFICATION` | 总开关 | `true` | 关=回退两侧旧提示词（`AskClarifyPrompts.LegacySystemPrompt` / `GoalSpecPromptBuilder.BuildLegacy`） |
| `ClarificationPathDiagram` | `JCC_CLARIFICATION_PATH_DIAGRAM` | 子开关（挂 `UnifiedClarification` 下） | `true` | 关=保留统一澄清问答，不要求出实现路径图（改为文字版实施步骤 + 每步验收办法） |

启动诊断：`[CLARIFY] unified=True pathDiagram=True`（`ClarificationPromptBuilder` 静态构造，TUI 在宿主装配期打一次，CLI 首次 `/ask` 打一次）。

## 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 共享澄清模块 `modules/composition/slash/ai/clarify/`：`ClarificationContract`（完成标记 / 退出词 / 默认图文件名）、`ClarificationTemplate`（`Ask` / `GoalSpec`）、`ClarificationPromptBuilder`（公共段 + 实现路径图段 + 两模板 + 开关回退） | `AskClarifyCommand`、`AskClarifyPrompts`、`ClarifyModeEngine`（宿主注入）、`GoalSpecPromptBuilder` | ✅ 落地位置 `slash/ai/clarify/`（原计划 `core/clarify/` 会被 JCC10002「同目录文件+子目录混放」拦下，故放纯子目录 `ai/` 下） | ✅ `ClarificationPromptBuilderTests` 10/10 |
| `/ask` 三入口改引共享模块：CLI 循环与 headless 单轮都读 `AskClarifyPrompts.SystemPrompt`（动态属性）；TUI 由 `native_tui_host/Program.cs:514` 注入同一属性，交互不动 | `AskClarifyCommand.cs`、`native_tui_host/Program.cs` | ✅ 旧提示词保留为 `AskClarifyPrompts.LegacySystemPrompt`（总开关关时回退），不删除 | ✅ 实机 headless 四档：`case-ask-on` / `case-ask-off` / `case-ask-diagram-off` / `case-ask-alias-on`（`/??`）；`AskClarifyCommandTests`（Host.Tests）24/24；`AskClarifyCommandTest` + `GoalCommandTest` + 新测试共 90/90；`ClarifyModeEngineTests` 7/7 |
| `/goal` GoalSpec 收集改走共享 `GoalSpec` 模板：`GoalSpecPromptBuilder.Build` → `ClarificationPromptBuilder.Build(ClarificationTemplate.GoalSpec, …)`；模板第 4 步写明「用户确认后输出 JSON（等价 /ask 的【需求已明确】门槛，确认前不得输出）」 | `GoalSpec.cs`（`GoalSpecPromptBuilder`）、`GoalCommand.StartGoalSpecCollectionViaRegistryAsync` | ✅ 旧提示词保留为 `GoalSpecPromptBuilder.BuildLegacy` | ✅ `GoalSpecPromptBuilderTests` 7/7；`ClarificationPromptBuilderTests` 的 GoalSpec / 回退 / 子开关 5 条；⚠ `/goal` 主链现状见「现状校正」 |
| 路径图规范进公共段：每张图必标验收位置（含中间验收）+ 「你怎么测」表（命令 / 按钮 / 连续动作 + 预期）+ 活文档 + 一任务一张 + 面向用户 | 公共段提示词；`/ask`、`/goal` 每次出图 | ✅ | ✅ 契约测试关键词断言 + 实机请求体含 `【实现路径图】` / `[[✅ 验收点 N：…]]` / `你怎么测` / `GitHub` / `第一轮只澄清` |
| 开关登记：`JccFeatureFlag` 枚举成员 + XML 注释、`JccFeatureFlags` 门面 `*Enabled`、`flags.yaml`（parent/child）、`env_catalog.yaml`、`docs/reference/env-vars.md` + `params.md` 自动生成 | `JccFeatureFlag.UnifiedClarification` / `ClarificationPathDiagram`、`JccFeatureFlags.*Enabled`、`ClarificationPromptBuilder` | ✅ | ✅ `Verify-FeatureFlagCatalog.py`：63 开关（多级 41 / 单级存量基线 22）/ 6 阈值 / 1200 参数 / 97 TUI 参数；`Verify-EnvCatalog.py` 176 项；关→开真机二值见下 |
| 测试文件落点：`composition_tests/commands` 已满 40 个文件（JCC10001），新测试放 `modules/composition/composition_tests/ai/ClarificationPromptBuilderTests.cs` | — | ✅ | ✅ 与 `/ask`、`/goal` 命令测试同属 `command-output` 集合串行跑，切开关不互相干扰（90/90） |

## 真机二值验收记录（2026-12-26）

- 环境：本地 Windows，`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`；mock LLM `python .xxx/accept-task368/mock_llm.py --port 18868`（只记请求体 + 回固定文本）；夹具脚本 `.xxx/accept-task368/run_case.ps1`；每档 `JCC_APP_DATA_FOLDER` 指向独立目录；`JCC_ENDPOINT=http://127.0.0.1:18868`、`JCC_VENDOR=deepseek`、`JCC_MODEL_ID=deepseek-chat`、`DEEPSEEK_API_KEY=sk-mock-not-real`、`JCC_SKIP_MODEL_FETCH=1`。
- 命令形态：`jcc.exe -p "<输入>" --trust --bypass`（非交互 → `/ask` 走 headless 单轮入口，请求体原文被 mock 记下）。
- 原始输出：`.xxx/logs/accept/case-<name>.txt`（含 stdout/stderr/exit 与 mock 收到的每条 message；本轮实跑目录 `.xxx/accept-task368/`）。

| 行为 | 关闭（同一输入） | 开启（同一输入） | 差异判据 |
|---|---|---|---|
| `UnifiedClarification` 总开关：`/ask 我想做个登录页` 发出去的提示词 | `JCC_UNIFIED_CLARIFICATION=0`，`case-ask-off.txt`（exit=0，mock 1 条请求）：user 消息含旧提示词「你是一个通用编程智能体…」「每次回应优先使用 ask_user_question 工具向用户提问,提供2-4个选项让用户选择」；**不含**「【实现路径图】」「第一轮只澄清」 | `=1`，`case-ask-on.txt`（exit=0，mock 1 条请求）：含「【触发与边界】」「【澄清规则】」「【实现路径图】」「[[✅ 验收点 N：…]]」「你怎么测」「第一轮只澄清」「GitHub」「【确认与完成】」「【输出模板 · 需求清单】」，结尾 `用户需求: 我想做个登录页`；**不含**旧提示词 | 关=旧提示词原样；开=共享澄清契约全段（选择题 + 画图 + 验收点 + 确认点） |
| `ClarificationPathDiagram` 子开关（总开关开）：`/ask 我想做个登录页` | `JCC_UNIFIED_CLARIFICATION=1`、`JCC_CLARIFICATION_PATH_DIAGRAM=0`，`case-ask-diagram-off.txt`（exit=0）：含「第一轮只澄清」「澄清最多两轮」，**不含**「【实现路径图】」「[[✅ 验收点」；总结顺序为「给出文字版实施步骤（每步写明验收位置与你怎么测…）」 | 同上行开启态（含实现路径图段） | 子开关只去掉图要求，统一澄清问答保留 |
| `/??` 兼容别名 | — | `case-ask-alias-on.txt`（`/?? 帮我把项目跑起来`，exit=0）：请求体含「【实现路径图】」「[[✅ 验收点」与 `用户需求: 帮我把项目跑起来` | 别名与 `/ask` 走同一共享提示词 |
| `/goal` 主链现状（TASK347 后） | — | `case-goal-on.txt`（`/goal 让登录页首屏快一点`，exit=0，mock 0 条请求）：stdout 原样 `当前没有交互式会话，无法持续运行自主目标，未启动 Goal` / `请在交互式终端运行 /goal <目标>；已有目标可用 /goal status 查看。` | 非交互入口被 TASK290 拦下；交互入口（TASK347）直启目标循环——`/goal` 澄清入口不在主链，GoalSpec 模板由测试守 |

原样片段（`case-ask-off.txt` 中 user 消息尾部）：

```text
【澄清规则】
1. 用户已描述需求时,第一步先用你自己的话重述你认为用户的目标是什么、试图解决的问题是什么,请用户确认或纠正,确认后再进入提问环节;用户尚未描述需求时,先问清用户想做什么
...
6. 当你认为需求已经足够明确时,输出"【需求已明确】"标记,然后总结需求清单
7. 把用户当成什么都不懂的新手,以产品经理思维理解需求,主动发现需求中的矛盾和遗漏

---

用户需求: 我想做个登录页
```

原样片段（`case-ask-on.txt` 中 user 消息尾部）：

```text
【确认与完成】
1. 总结顺序：复述目标与要解决的问题 → 出实现路径图（含验收点与「你怎么测」表，并说明图写在哪个文件）→ 问用户确认。
2. 用户确认（或按用户意见修改后再确认）后才算澄清完成；确认前不要开始动手实施。
3. 完成后按下面的输出模板收尾。

【输出模板 · 需求清单】
用户确认后，输出「【需求已明确】」标记，然后给出需求清单：目标、范围、交付物、验收标准，以及实现路径图所在文件与「你怎么测」表。
未确认前不要输出「【需求已明确】」。

---

用户需求: 我想做个登录页
```

## 验证记录

- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed -IncludeUntracked` → `[全仓] 改动命中契约面/资源生成输入 1 个文件 — 自动升级全仓编译。resources/config/feature_flags/flags.yaml` → `[build] 通过：240 个项目，用时 01:54.94`（日志 `.xxx/logs/build/20261226-034146-full.log`）。
- 单元/集成测试：`Composition.Tests --filter ClarificationPromptBuilderTests|AskClarifyCommandTest|GoalCommandTest` 90/90；`Host.Tests --filter AskClarifyCommandTests` 24/24；`Integration.Tests --filter GoalSpecPromptBuilderTests` 7/7；`NativeTui.Tests --filter ClarifyModeEngineTests` 7/7。
- 静态门禁：`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py` 均通过；`Gen-UserReferenceDocs.py` / `Sync-OrgReferenceDocs.py` 已刷新 `docs/reference/env-vars.md`、`params.md`。
- 未验证路径：TUI 交互态 `/ask` 的 GUI 真机点击（本机虚拟桌面环境报需重启，未接管主桌面）；该入口与 CLI 读同一个 `AskClarifyPrompts.SystemPrompt` 属性，由 `ClarifyModeEngineTests` 7/7 + `native_tui_host` 全仓编译 + 属性同源断言覆盖。

## CI 首轮跟进（PR #1171，2026-12-26）

- 首轮 CI（run 51839580458，base 97fe23f）唯一红项为 `unit-tests / Unit - llm-mcp`：其中 `Agents.Tests.csproj` 首次与重跑共 3 个偶发失败，均与本任务改动无关（本任务只改提示词与开关）：
  - `SwarmPermissionGuardrailTests.Router_RequestProcessorTimeout_IsCaughtAndLoggedWithoutUnobservedException`：首次尝试外层 `WaitAsync(2s)` 超时（被测内层 50ms 超时的守卫过紧）。
  - `SwarmServiceTests.Wait_BeeFilter_ReturnsOnlyMatchingEventsAndKeepsOthers`：重跑失败 `agent agent-1 未启动`。根因：`SwarmFormationGuardMiddlewareTests` 在并行集合中临时写进程级 `JCC_SWARM_FORMATION=1`，而 `SwarmService` 构造时经 `SwarmFormationOptionsCatalog.Load()` 实时读开关 → `SwarmFormationShadow`（默认 true、挂总开关下）被打开 → 提交走影子模式不派蜂。
  - `SubAgentPermitTests.PermitPool_Resize_ChangesCapacity`：`Task.Run` + `WaitAsync(2s)` 超时（线程池繁忙时排队延迟触发超时守卫）。
- 修复（仅测试代码，不动生产行为）：
  - 读/写 `JCC_SWARM_FORMATION` 的三个测试类（`SwarmServiceTests`、`SwarmPermissionGuardrailTests`、`SwarmFormationGuardMiddlewareTests`）同属 `[Collection("SwarmFormationFlags")]` 串行；
  - `Harness.Complete` → `CompleteAsync`：先等蜜蜂注册完成（上限 10s）再交付结果；
  - `Router_RequestProcessorTimeout` 与 `SubAgentPermitTests` 两处 2s 超时守卫放宽到 15s；`PermitPool_Resize_ChangesCapacity` 去掉 `Task.Run`，直接在测试线程发起 `AcquireAsync().AsTask()`；
  - `Delete_SlowStop` 宽限 80ms→1000ms（`WaitAsync` 200ms→10s、轮询上限 15s）；`Submit_SlowSpawn` 的 1s 守卫→10s；`WaitUntilAsync` 默认 3s→10s。
- 验证：`Agents.Tests` 全量 854/854 连续 4 次通过（每次 10–14s）。

<!-- 🤖 Auto Decision: 共享澄清模块落在 modules/composition/slash/ai/clarify/（ClarificationContract/ClarificationTemplate/ClarificationPromptBuilder），/ask 三入口与 /goal 的 GoalSpecPromptBuilder 均接同一构造器；开关分两级 UnifiedClarification→ClarificationPathDiagram，默认开、关态回退旧提示词。TASK347 后 /goal 主链直接启动 GoalEngine、不再经 GoalSpec 收集，本次不把澄清塞回主链（避免回退 TASK347 与用户看不见提问的 TASK249 缺口），仅接 GoalSpec 模板入口并在文中记明；恢复 /goal 前置澄清需另立任务。 -->