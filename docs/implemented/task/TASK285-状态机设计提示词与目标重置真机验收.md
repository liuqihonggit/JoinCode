# TASK285 状态机设计提示词注入、方向确认放行与目标重置真机验收

- 状态：已完成（2026-12-16）
- 起点：`w3 = 0184919ea`（TASK284 已提交，TASK283 计划中 C2 与方向确认放行尚未收口）
- 用户输入：「状态机设计要求（画图/入口/出口/中断/回退）应作为提示词写到 Agent 上诱导 LLM 生成；必须实际运行验收，不得用单元测试挡箭牌；优化用户体验」

## 1. 状态机设计规范写入 Agent 提示词

| 落点 | 内容 | 触发方式 |
|---|---|---|
| `resources/prompts/sections/workflow/state_machine_design.yml` | 四步规范：先图（Mermaid `stateDiagram-v2`）→ 七项评审表（起点/终点/回退上一步/回退第一步/中断/恢复/触发入口，不适用写原因）→ 代码落点（语义操作表唯一真相源、`Transit(state, operation)` 接生产校验、状态可观察、清理与迁移同一操作）→ 交付自检 | 关键词触发（状态机/状态转换/状态迁移/状态流转/状态图/有限状态机/生命周期/回退上一步/断点续跑/state machine/state diagram） |
| `modules/cognition/prompts/sections/workflow/StateMachineDesignSection.cs` + `resources/prompts/sections.yaml` | C# 仅声明 `[PromptSection(Name="state_machine_design", InjectOn=Keyword)]` 并转调 yml 资源，不内嵌正文；`sections.yaml` 登记顺序（未登记 JCCGEN001） | 提示词单源（ADR 0175） |
| `resources/prompts/sections/workflow/coding_philosophy.yml` | 常驻「状态机与流程编排」两条：先交评审表与状态图再写代码；转换规则集中语义操作表，命令/管线/中间件同一校验 | 常驻 |
| `resources/prompts/sections/workflow/coding_config.yml` | 第 3 条改为按语义操作查表目标状态，禁止散落赋值，先交七项表与图，转换校验接生产路径 | 常驻 |
| `resources/prompts/sections/rules/verification.yml` | 验证清单新增「状态机、流程编排、交互门禁改动：从真实入口实际运行并核对迁移、持久化与用户可见输出；单测不能替代」 | 常驻 |
| `KeywordInjectionMiddleware` | 合并同文重复注入（原先 `user-prompt-injection-*` 与 `section-injection-*` 各注入一份相同正文） | 运行期 |
| `PromptPrintCommand` | `jcc prompt --section <关键词段>` 不在常驻列表时回落 `KeywordSectionMapper`，可人工检查关键词段落正文 | 自省入口 |

快照 `modules/cognition/brain_prompts_tests/snapshots/system_prompt_sections.txt` 已刷新（常驻新增两处 + `rich:keyword:StateMachineDesign`）。

## 2. 诚实提示文案与 D-ToT 方向确认对接

- `resources/honesty/notice.yml`：标题、方向提示与三个选项（`① 继续上述目标` / `② 换一个目标` / `③ 暂不处理`）迁入资源文件；`HonestyNoticeText` 读取并渲染（缺资源 fail-closed），`HonestyNotice` 标题与方向提示不再写死文案。
- `resources/dtot/keywords.yml` 新增 `direction_choice_prefixes`（①~⑩）与 `direction_choice_phrases`（与选项文案对齐）；`DToTDirectionChoice.IsDirectionChoice` 在 `DToTStateMachine.RunAsync` 的 `clarifyResume` 判定前优先识别「方向确认而非任务补充」：保留快照原 `task_description` 直接 `Pass`，不再进入 `IsSupplement` 被吞成「补充要求」。

## 3. `/goal` 体验优化与真实持久化补齐

| 问题 | 处理 |
|---|---|
| 真机 `/goal status/reset` 永远「当前没有活跃目标」 | 排查发现 `IGoalRegistry` 与 `IGoalStateStore` 在 YAML 装配中从未注册（`GoalEngine` 拿到空 stateStore、注册表路径不可达）。已在 `resources/composition/services/engine.yaml` 的 goal 场景补注册 `Core.Goal.GoalStateStore` 与 `Core.Goal.PersistentGoalRegistry`，并加 `ClockModuleRegistrationTests.ConfigureServices_RegistersGoalPersistenceAndRegistry` |
| `/goal reset` 回执看不出重置的是哪个目标 | 回执改为「◎ /goal 已重置（同一目标从第一步重新开始）」+ 目标首行 + `ID · 轮数/Token 与评估已归零 · 继续发消息即从第一步推进` |
| `/goal status` 没有下一步指引 | `ShowGoalState` 增加按状态区分的 `下一步:`（Pursuing / Paused / 其他）；注册表路径单目标显示完整状态详情，不再只回一行列表 |
| `/goal clear` 无目标时假回执 | 引擎/注册表路径均先查目标；无目标输出「当前没有进行中的目标，无法清除」，成功后追加「若想保留目标从第一步重来，用 /goal reset（清除后目标不可恢复）」 |
| 拼错生命周期子命令被当成新目标启动 | `TrySuggestLifecycleSubcommand` 对短 ASCII 子命令做 1 次编辑距离匹配：`/goal rest` → 「未知子命令: rest。你是想用 /goal reset？」并给出可用列表，不启动新目标 |
| 注册表路径启动目标丢失 `--constraint` | `StartGoalSpecCollectionViaRegistryAsync` 将 `presetConstraints` 透传 `registry.StartAsync` |

## 4. 真机验收（真实 `jcc.exe`，非单测）

| 场景 | 命令与输出 | 证据 |
|---|---|---|
| 提示词可打印 | `jcc.exe prompt --section state_machine_design` → 输出 3639 字节规范正文（exit 0）；`--section coding_philosophy` 含「## 状态机与流程编排」 | 终端输出 |
| 关键词注入与去重 | 隔离 `JCC_APP_DATA_FOLDER=.xxx/task285/appdata_v2 JCC_DUMP_MESSAGES=1`，连本地 MockServer 运行 `jcc.exe -p "请帮我设计一个订单状态机，说明状态流转" --trust`：日志 `[系统提示: 检测到 '状态机' 关键词，已自动注入 StateMachineDesign 提示词]`；转储 `chat_20261216-1236-w3-w3-parent-1_turn0_iter0.txt` 中 `状态机设计规范` 出现 1 次（去重前 2 次），第 45 行常驻「状态机与流程编排」、第 277 行 verification 新条、第 732 行关键词段全文 | `.xxx/task285/run_sm_v2.txt`、`.xxx/task285/appdata_v2/dumps/` |
| D-ToT 方向确认放行 | 第一轮 `-p "实现登录功能"` 落 S3 快照；第二轮 `-p "① 继续上述目标"` 命中快照后输出 `[DTOT-DIRECTION] 方向确认输入（非任务补充）→ 保留上下文直接放行` → `[DTOT-PASS] 放行旧链路`，快照 `task_description` 保持「实现登录功能」（不再出现 `补充要求:`），`s3Turns=0` | `.xxx/task285/dtot_state/`、`.xxx/task285/dtot_turn2*.txt` |
| 目标状态跨进程恢复 | 预置 `.jcc/goal-state/verify-session/g1.json` 后 `jcc.exe slash_call /goal '{"subcommand":"status"}' --resume verify-session` → 输出目标、ID、状态运行中、轮数 4、Token 3210/20000、约束与「下一步: /goal pause 暂停 · /goal reset 从第一步重来 · /goal clear 清除」 | 终端输出 |
| `/goal reset` 真机回执与落盘 | `slash_call /goal '{"subcommand":"reset"}' --resume verify-session` → 「◎ /goal 已重置（同一目标从第一步重新开始）」+ 目标摘要；随后 JSON 中 `status=0`、`turnsCompleted=0`、`tokensUsed=0`、`lastEvaluation=null`，`goalId/objective/constraints/tokenBudget` 保留 | 终端输出 + `g1.json` |
| 拼错子命令纠错 | `slash_call /goal rest --resume verify-session` → 「未知子命令: rest。你是想用 /goal reset？」+ 可用列表；目录内未新增目标（仍只有 `g1.json`） | 终端输出 |
| clear 与无目标诚实提示 | `slash_call /goal '{"subcommand":"clear"}' --resume verify-session` → 「目标已清除」+「若想保留目标从第一步重来，用 /goal reset（清除后目标不可恢复）」，落盘 `status=3`（Unmet）；随后 status 输出「当前没有活跃目标」，再次 clear 输出「当前没有进行中的目标，无法清除（/goal <描述> 启动新目标）」 | 终端输出 + `g1.json` |
| 诚实提示 `/model` 真机触发 | 隔离 `JCC_APP_DATA_FOLDER=.xxx/task285/appdata_honesty`（`settings.yml` 配 openai 两模型 + `auth.yml`）下，经 **TUI 宿主真实入口** `EngineSession.CreateAsync()` → `Client.Submit`：`/model list` 显示 `1. GPT-4o * / 2. GPT-4o mini`；`/model gpt-4o-mini` 输出「═══ 诚实提示：模型已切换为 gpt-4o-mini ═══」「已确认的目标：（无）」+ 未完成项指引 +「请确认方向：① 继续上述目标 ② 换一个目标 ③ 暂不处理。确认前不会动手。」「已切换模型: GPT-4o mini」 | `.xxx/task285/honesty_probe_run.txt` |

## 5. 测试与门禁

- `Host.Tests` 过滤 `ClockModuleRegistrationTests`：2/2 通过（新增持久化与注册表注册断言）。
- `Composition.Tests` 过滤 `GoalCommandTest|HonestyNoticeTests`：65/65 通过（新增 registry 单目标详情与下一步提示断言）。
- `Brain.Other.Tests` 过滤 D-ToT 相关 75 通过；`Brain.Prompts.Tests` 含快照通过（前序记录）。
- 文档门禁见交付记录：`Verify-TaskNumbering.py`、`Sync-CatalogDocs.py`、`Verify-PromptYamlConsistency.py`、`Check-TaskDocStatus.py`、`Gen-UserReferenceDocs.py --check`。

## 6. 未做项与边界

- **`jcc slash_call /model` 的入口边界（既有限制，非本功能缺陷）**：`slash_call` 走工具元命令宿主（`Skip.ProviderConfig=true`），按设计不加载供应商/模型配置，模型目录为空会被 `/model` 模型校验拦下；真机验证已改走 TUI 宿主的真实入口 `EngineSession.CreateAsync()`（见 §4 最后一行），不再依赖工具元命令宿主。
- 未新建自动化 E2E 覆盖 `/goal` 真机持久化，本轮以预置状态 + 真实 `jcc.exe slash_call` 验证并留存输出；后续可在 E2E 中补目标启动→重启→reset 全链路。
- 清理：验收用的 `.jcc/goal-state/verify-session` 已删除，不污染项目状态。
