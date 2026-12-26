# TASK369 澄清提示词补「调研现状 / 架构建议 / 用法倒推验收 / 回答自明」

- 状态：已完成
- 日期：2026-12-26
- 范围：`modules/composition/slash/ai/clarify/ClarificationPromptBuilder.cs`、`modules/composition/composition_tests/ai/ClarificationPromptBuilderTests.cs`、`modules/abstractions/abstractions_primitives_shared/shared/JccFeatureFlag.cs`、`modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs`、`resources/config/feature_flags/flags.yaml`、`resources/config/env_catalog.yaml`、`docs/reference/env-vars.md`（生成物）
- 依据：TASK368（共享澄清模块）、ADR 0241（条例第十三条 开关分级）

## 现象

共享澄清模块（TASK368）只要求「澄清 / 画图 / 验收位置 / 你怎么测」，缺四类要求：

1. 开口问之前先查项目现状，已查到的事实不要反问用户；
2. 结论要落到架构候选（分层洋葱模型 / 链式装配 / YAML 组装零件）并写明取舍；
3. 方案从用户怎么用倒推，并明确每轮 AI 亲自做真机二值验收（关 → 开各跑一次）；
4. 回答自明（不靠上下文指代、术语给白话解释、结论带依据）。

## 根因

`ClarificationPromptBuilder.AppendCommon` 只覆盖触发边界与澄清规则，`AppendCompletion` 只覆盖实现路径图与确认；上述四类要求不在任何一段里，两个模板（`Ask` / `GoalSpec`）都拿不到。

## 实现

- 新增共享段 `AppendAdvice`，在 `Build` 里位于 `AppendCommon` 之后、`AppendCompletion` 之前，两个模板共用：
  - `【调研与架构建议】` 3 条：先查再问（只读查看，查到的不再反问）／问清目标与不清晰处／至少 2 个架构候选（洋葱模型、链式装配、YAML 组装零件为例）写清取舍并给推荐、由用户拍板。
  - `【从用法到验收】` 3 条：从用户视角路径倒推方案／每条路径写验收位置与测法／每轮 AI 亲自真机二值验收（关 → 开各一次、同一输入对比原样输出）。
  - `【回答自明】` 1 条：不写上下文指代、术语给白话解释、文件完整路径、命令原样可敲、结论紧跟依据。
- 开关：子开关 `ClarificationArchitectureAdvice`（`JCC_CLARIFICATION_ARCHITECTURE_ADVICE`，默认 `true`，`parent: UnifiedClarification`）；关闭时保持 TASK368 提示词逐字不变。启动诊断追加 `advice=` 位。
- 测试：`ClarificationPromptBuilderTests` 新增 5 条（Ask/GoalSpec 含新段、子开关关=不含新段且 TASK368 全段在、父开关关时子开关不生效）。

## 优化后的提示词（落进共享澄清模块的正文）

```text
【调研与架构建议】
1. 先查再问：开口问之前先只读查看项目现状（AGENTS.md、docs 约定、目录结构、已有实现；用检索命令取证，不改代码）；查得到的直接写成结论，查不到的才问用户，已查到的事实不要回头再问。
2. 问清目标与不清晰处：目标、范围、交付物、验收标准缺一项或说法含糊，就按【澄清规则】问成选择题（2–4 个选项 + 推荐项）。
3. 给架构建议：至少给出 2 个候选方案，可从常见套路里选——分层洋葱模型（依赖只能朝内）、链式 / 装配式编程（可组合的管线）、YAML 声明式组装零件（配置驱动，增删不改代码）等；每个候选写清它解决哪类问题、要改哪些地方、代价与风险、什么情况下不适用；确实只有一种合理做法时说明其他做法为何行不通再给唯一方案；最后给出推荐与理由，由用户拍板。

【从用法到验收】
1. 从用户怎么用倒推方案：先写用户视角的路径（谁 → 做什么 → 看到什么），再由路径反推实现；说不清用户怎么用的方案不要提。
2. 用户怎么验收：每条使用路径都要写明验收位置（可在阶段之间做中间验收）与测法——原样可敲的命令 / 按钮或菜单名 / 连续动作步骤 + 预期结果。
3. 每轮 AI 自主真机二值验收：带开关的行为变更，每轮实现完由 AI 亲自在真机把开关「关 → 开」各跑一次，同一输入对比两次原样输出（日志 / 截图 / 键鼠回放）并写进验收表；只跑一侧或只贴结论的，不算验收。

【回答自明】
1. 每次回答自明：不写「同上」「之前说过」这类要回看上下文才懂的指代；术语首次出现给一句白话解释；文件写完整路径、命令写成原样可敲的形式；结论紧跟依据（实测输出或文档出处），让用户单看这一条回答就能懂、能复述、能照着验收。
```

## 验收点与「你怎么测」

| 验收点 | 位置 | 你怎么测（照着做） | 预期看到 |
|---|---|---|---|
| 契约测试 | 共享段 + 子开关 | `dotnet test modules/composition/composition_tests/Composition.Tests.csproj --filter ClarificationPromptBuilderTests` | 15/15：Ask 与 GoalSpec 都含三段头与关键句；子开关关=不含三段且【实现路径图】【澄清规则】仍在；父关子不生效 |
| 真机二值 | 子开关关→开 | 启 mock（`.xxx/accept-task369/mock_llm.py 18869`），同一输入 `jcc.exe -p "/ask 我想做个登录页" --trust --bypass`，`JCC_CLARIFICATION_ARCHITECTURE_ADVICE=0` 与 `=1` 各跑一次，对比 mock 记下的请求体（`case-advise-off.txt` / `case-advise-on.txt`、`requests-advise-off.jsonl` / `requests-advise-on.jsonl`） | 关=请求体无三段（1317 字符）；开=三段齐全（2062 字符），含洋葱模型/链式/YAML/真机二值/回答自明 |
| 别名 | `/??` | `jcc.exe -p "/?? 帮我把项目跑起来"`（子开关开） | 请求体含三段与 `用户需求: 帮我把项目跑起来`（`requests-alias-on.jsonl`） |

## 开关与参数

| 开关 | 环境变量 | 层级 | 默认 | 行为 |
|---|---|---|---|---|
| `ClarificationArchitectureAdvice` | `JCC_CLARIFICATION_ARCHITECTURE_ADVICE` | 子开关（挂 `UnifiedClarification` 下） | `true` | 关=保持 TASK368 的统一澄清契约不变；开=追加调研/架构/用法验收/自明三段 |

## 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ClarificationPromptBuilder.AppendAdvice`（三段正文，位于公共段与实现路径图之间） | `ClarificationPromptBuilder.Build` → `AskClarifyPrompts.SystemPrompt`（`/ask`、`/??`、TUI `ClarifyModeEngine`）与 `GoalSpecPromptBuilder.Build`（`/goal` GoalSpec 模板） | ✅ `modules/composition/slash/ai/clarify/ClarificationPromptBuilder.cs` | ✅ `ClarificationPromptBuilderTests` 15/15（Ask / GoalSpec 各 1 条 + 关态 2 条 + 父约束 1 条） |
| 开关登记：`JccFeatureFlag` 枚举 + `JccFeatureFlags` 门面 + `flags.yaml`（`parent: UnifiedClarification`）+ `env_catalog.yaml` + `docs/reference/env-vars.md` 生成 | `JccFeatureFlags.ClarificationArchitectureAdviceEnabled`、`ClarificationPromptBuilder` | ✅ | ✅ `Verify-FeatureFlagCatalog.py`（64 开关）/ `Verify-EnvCatalog.py`（177 项）/ `Gen-UserReferenceDocs.py` 重生成；关→开真机二值见下 |
| 启动诊断 `[CLARIFY] unified=… pathDiagram=… advice=…` | `ClarificationPromptBuilder` 静态构造 | ✅ | ✅ 静态构造首次构造提示词时输出 |

## 真机二值验收记录（2026-12-26）

- 环境：本地 Windows，`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`；mock `python .xxx/accept-task369/mock_llm.py 18869 .xxx/accept-task369/requests.jsonl`（记录完整请求体，回固定文本）；每档独立 `JCC_APP_DATA_FOLDER`；`JCC_ENDPOINT=http://127.0.0.1:18869`、`JCC_VENDOR=deepseek`、`JCC_MODEL_ID=deepseek-chat`、`DEEPSEEK_API_KEY=sk-mock-not-real`、`JCC_SKIP_MODEL_FETCH=1`；两档统一 `JCC_DTOT=0`（D-ToT 前置检查与本任务无关，关闭后 `/ask` 才会把澄清提示词发给模型）。
- 原始输出：`.xxx/accept-task369/case-advise-off.txt`、`case-advise-on.txt`、`case-alias-on.txt`，请求体 `requests-advise-off.jsonl` / `requests-advise-on.jsonl` / `requests-alias-on.jsonl`。

| 行为 | 关闭（同一输入） | 开启（同一输入） | 差异判据 |
|---|---|---|---|
| `ClarificationArchitectureAdvice` 子开关：`/ask 我想做个登录页` 发出的澄清提示词 | `JCC_CLARIFICATION_ARCHITECTURE_ADVICE=0`（exit=0，mock 1 条请求，澄清提示词 1317 字符）：含【实现路径图】【第一轮只澄清】；**不含**【调研与架构建议】【从用法到验收】【回答自明】 | `=1`（exit=0，mock 1 条请求，澄清提示词 2062 字符）：三段齐全，含「先查再问」「分层洋葱模型」「链式 / 装配式编程」「YAML 声明式组装零件」「每轮 AI 自主真机二值验收」「关 → 开」「结论紧跟依据」；且仍含【实现路径图】【第一轮只澄清】【需求已明确】 | 关=保持 TASK368 契约；开=+745 字符为新增三段，旧段不缺失 |
| `/??` 别名 | — | `requests-alias-on.jsonl`（exit=0）：澄清提示词含三段，`用户需求: 帮我把项目跑起来` | 别名与 `/ask` 同源 |
| `/goal` GoalSpec 模板 | — | 契约测试 `Build_GoalSpec_Default_Contains_AdviceSections` + `Build_AdviceOff_GoalSpec_Keeps_SixFields_Without_Advice` 通过；非交互 `/goal` 仍由 TASK290 拦下（TASK347 主链直启，见 TASK368 现状校正） | 模板同源，由测试守 |

原始片段（`requests-advise-on.jsonl` 中澄清提示词新增三段，原文见上「优化后的提示词」；`requests-advise-off.jsonl` 同位置直接从【实现路径图】开始）。

## 验证记录

- 单元测试：`dotnet test modules/composition/composition_tests/Composition.Tests.csproj --filter ClarificationPromptBuilderTests` → 通过 15 / 失败 0。
- 编译：`dotnet build modules/apps/cli/JoinCode.csproj` → 0 警告 0 错误。
- 参考文档：`python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py` → `97 命令 / 35 CLI 参数 / 177 环境变量`（新增 `JCC_CLARIFICATION_ARCHITECTURE_ADVICE`）。
- 静态门禁：`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、`Verify-DocMetadata.py`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py` 均退出码 0（见提交前实跑输出）。

<!-- 🤖 Auto Decision: 新段落在共享构造器 `ClarificationPromptBuilder` 里以 `AppendAdvice` 实现，两个模板一次覆盖；用子开关 `ClarificationArchitectureAdvice`（挂 `UnifiedClarification`）而非改 TASK368 默认文案，保证关态逐字回退旧契约、可做关→开二值。候选方案示例保留用户原话的三类（洋葱/链式/YAML 组装零件），并补「只有一种合理做法时说明为何其他不行」以不与既有「清晰就不打扰」冲突。 -->
