# TASK289 真实用户走查第四十二批 — 命令内部提示词与登录/初始化反馈收口

- 起点：`w2 = 2cb324c68`（TASK288 / PR #1062 已合并）。
- 方式：真实 `jcc.exe -p` 在隔离 `JCC_APP_DATA_FOLDER` 下逐命令走查，重点覆盖管理类、配置类与模型类斜杠命令及其连续执行后的会话状态。
- 遵循 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：真实路径复现，错误与状态必须可信。

## 1. 问题与判定

| # | 路径 | 修复前现象 | 判定 |
|---|------|------------|------|
| 1 | `/review`（全新数据目录） | 命令没有进入审查，反而被 D-ToT 前置检查截断并输出「该任务在历史记录中已有实现痕迹…回复序号」，随后还可能把注入提示当正文 | P0 命令被劫持，修 |
| 2 | `/review`（模型不可用） | 输出只剩「正在审查...」和 `[系统提示: 检测到 'Performance' 关键词，已自动注入 PerformanceAudit 提示词]`，把系统注入当成审查结论，缺少模型不可用提示 | P1 假结论误导，修 |
| 3 | 连续执行 `/init` 后再 `/insights` | `/init` 的内部提示词触发 D-ToT 并把追问快照写进会话，下一条命令 `/insights` 继承快照输出「未能识别上一条回复」 | P1 跨命令状态污染，修 |
| 4 | `/login`（非交互模式） | 不带参数时静默按 `openai` 登录，只报「API Key 不能为空」，没有说明非交互模式应显式指定供应商及可选列表 | P1 操作无从下手，修 |
| 5 | `/init`（模型不可用） | `ChatService` 返回通用兜底文案而非 null，`/init` 未识别该兜底，误报「模型没有写入 .jcc/rules/project_rules.md」而不是模型不可用 | P1 错误归因，修 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| D-ToT 前置检查把斜杠命令构造的一次性内部提示词当作用户任务输入；`ChatService.SendMessageAsync / SendMessageStreamAsync` 与交互式 `StreamWithEventsAsync` 没有区分 | `QueryOptions` 与 `ChatMiddlewareContext` 新增 `SkipDToTPreCheck`；`ChatService` 的一次性接口设置该标记，`QueryLoopMiddleware` 透传到查询选项，`DToTPreCheckMiddleware` 命中时直接放行且不写会话快照 | `DToTPreCheckMiddlewareTests.SkipOption_InternalCommandPrompt_CallsNextWithoutSavingState`；`ChatServiceMiddlewareTests.OneShotApis_MarkSkipDToTPreCheck_InteractiveStreamDoesNot`；D-ToT 过滤测试 76/76 |
| `PreChatMiddleware` 仅按 `SpanName == "chat.send.sync"` 排除内部提示词，`chat.send.stream`（`/review`、`/security-review`）仍执行关键词注入并输出系统提示 | 改为按 `SkipDToTPreCheck` 判定是否为用户输入；一次性接口统一跳过用户关键词/同义词注入 | `PreChatMiddlewareTests.InvokeAsync_OneShotCommandPrompt_SkipsUserPromptKeywordInjection`（同时覆盖 `chat.send.sync` / `chat.send.stream`）；Brain.Context.Tests 983/983 |
| 非交互 CLI 的 `Prompt` / `ReadPassword` 回调仍存在但返回空值，`LoginCommand` 无法识别无输入通道，裸 `/login` 走默认 openai 后报空 Key | `CliSession` 非交互模式不再注入 `Prompt` / `ReadPassword`；`LoginCommand` 裸命令无输入通道时输出无交互通道提示、支持提供商列表、`/login <provider>` 用法与 `/login status` 指引；未知 provider 提示补充“在交互式终端”前提 | `LoginCommandTest.Execute_EmptyArgs_NoInputChannel_ShowsProviderUsageInsteadOfDefaulting`；`LoginCommandTest.Execute_EmptyArgs_HubVendor_FallsBackToOpenAiInsteadOfReportingHubUnsupported` 补交互输入回调；Composition.Tests 1535/1535 |
| `/init` 用 `result is not null` 判定模型有产出，但 `ChatService` 空响应会返回 `抱歉，我无法生成回复。` 兜底文案 | `InitCommand` 识别空响应与通用兜底文案，改报「AI 未返回内容（模型或网络不可用）…可先用 /init quick 生成骨架」 | 新增 `InitCommandTest.Execute_AiMode_FallbackResponse_ReportsModelUnavailable`；Host.Tests InitCommandTests 11/11 |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 一次性聊天接口跳过 D-ToT 与关键词注入 | `ChatService`、`QueryLoopMiddleware`、`DToTPreCheckMiddleware`、`PreChatMiddleware` | 是 | 是：隔离数据目录真实执行 `/review` 输出 `正在审查...` 与 `未生成审查结论（模型或网络不可用）；请用 /status 检查模型与凭据后重试`；`/security-review` 输出 `正在执行安全审查...` 与对应模型不可用提示；连续 `/init` → `/insights` 不再出现 D-ToT 追问或「未能识别上一条回复」 |
| 非交互裸 `/login` 显式指引 | `CliSession` 上下文回调、`LoginCommand` | 是 | 是：真实 `jcc -p "/login"` 输出 `当前环境没有交互式输入通道，请显式指定供应商`、支持提供商列表、`用法: /login <provider>` 与 `/login status` 指引；`/login badprovider` 仍输出不支持提示与列表；`/logout` 仍提示非交互自动拒绝并取消 |
| `/init` 兜底文案识别 | `InitCommand.AiDrivenInitAsync` | 是 | 是：真实 `jcc -p "/init"` 输出 `AI 未返回内容（模型或网络不可用），项目规则未生成；可先用 /init quick 生成骨架`，不再误报文件未写入 |

## 4. 统一验证

- 编译：`JoinCode.csproj` 0 警告 0 错误；`Build-AllDomains.ps1` **239 个项目**全部通过。
- 测试：Composition.Tests **1535/1535**、Brain.Context.Tests **983/983**、Brain.Other.Tests D-ToT 过滤 **76/76**、Host.Tests InitCommandTests **11/11** 通过。
- 真机路径：真实 `jcc.exe -p` 在隔离数据目录验证 `/login`、`/login badprovider`、`/logout`、`/review`、`/security-review`、`/init`、`/init` 后 `/insights`。
- 门禁：`Verify-TaskNumbering.py`、`Verify-NoLockPrimitives.py`、`Verify-ConstClassification.py`、`Verify-FeatureFlagCatalog.py`、`Verify-ExplicitOrder.py`、`Verify-SlashCommandPolicies.py`、`Gen-UserReferenceDocs.py --check`、`git diff --check` 全部通过。

## 5. 残余

1. 真实外部模型 API Key 当前不可用，模型成功返回内容路径未由本批真机覆盖；本批验证的是 D-ToT 放行、系统提示不冒充正文与失败提示可见。
2. `/goal` 无参数在非交互模式下的收集流程提示仍较简略，留待下一批走查确认。