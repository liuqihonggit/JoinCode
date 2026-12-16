# TASK282 真实用户走查第三十九批 — 登录门、命令发现与中文界面统一

- 起点：`w2 = 70b88b21e`（TASK281 / PR #1057 已合并，主干最新）。
- 方式：真实 `jcc.exe` 原生 TUI（ConPTY，隔离 `JCC_APP_DATA_FOLDER`）走查拦截/错误路径与权限、选择器，一次性修复后同一探针复验。
- 遵循 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：关键路径必须真机可复现，状态与下一步必须可信。

## 1. 问题与判定

| # | 路径 | 修复前现象 | 判定 |
|---|------|------------|------|
| 1 | 未登录提交（`/model`、任意消息） | 拦截后输入框文本被回填保留；用户按要求接着敲 `/login` 或下一条命令时被拼成 `/model/login`、`hello/status` 再次失败；必须知道先 Ctrl+U/Esc 才能自救（真机：`.xxx/ux38/logs/ux40_scenarios.txt`） | P0 交互死结，修 |
| 2 | 未登录拦截提示 | 「命令未执行：未登录，请先处理下方状态栏提示」要求用户自己找底部；实际 footer 已有可直接执行的原因 | P1 可操作性，修 |
| 3 | `/help` 关键词 | 只支持命令名/别名精确匹配；不知道 `/login` 英文名的新手输入 `/help 模型`、`/help 版本` 只能看到「未找到命令」 | P1 发现性，修 |
| 4 | `/vendor` 与 `/vendor list` | 列出未内置也未配置的 `bedrock`、`jev`；真机选中后切换服务报「未知供应商」，与 `/login` 只列 7 个可用供应商矛盾 | P1 选项可信度，修 |
| 5 | `/login` 交互选择 | 提示只收序号；输入 `openai` 被静默当成默认供应商；错误文案不提示可去列表选 | P1 容错性，修 |
| 6 | 权限/问答/确认/模型选择器 | 权限对话框仍是 `Tool use / Do you want to proceed? / Yes / Yes, and don't ask again for this tool / No`；问答标题 `Question 1/1`、`Space 切换`；确认框 `Yes/No`；模型选择器默认标题/effort 行英文（`Medium effort ← → to adjust` / `Effort not supported`） | P1/P2 中英混杂，修 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| 登录门把回填输入框当作“重试便利”，但 TUI 输入区保留文本导致下一条命令直接拼接；且提交开头文本已入历史，↑ 本就能找回 | `SubmitController` 登录拦截不再 `FillInput`：输入框保持清空、历史保留（↑ 可找回）；拦截提示直接使用 footer 的 `LoginError`（无则给 `/login` 兜底），删除「请看下方状态栏」 | `LoginGateTests.NotLoggedInSubmit_ClearsInputAndNextCommandStartsClean`（含 ↑ 找回与下一条 `/status` 不粘连）；`NotLoggedInSubmit_BlockedFeedbackUsesFooterLoginReason` |
| `/help` 只查名称/别名，未查描述 | `HelpCommand` 未命中命令名时按 `Description`/别名做关键词搜索（最多列 12 条，超出提示收窄关键词或 `/help all`）；仍保留拼写近似建议（`versio` → `/version`）；更新 Usage/ArgumentHint/Examples 与总览指引 | `HelpCommandTest.Execute_WithDescriptionKeyword_ListsMatchingCommands`、元数据/用法断言更新；刷新 `docs/reference/slash-commands.md`、`modules/tools/cli_nodes/groups/slash/help.txt` |
| `/vendor` 列表与 `VendorPickerAssembly` 直接用 `VendorKind` 全枚举，未经过 `IProviderDefinitionRegistry` | 两处都按注册表过滤（保留当前供应商；无注册表时保持原有兜底行为），与 `/login` 可用供应商一致 | `VendorCommandTest.Execute_NoArgs_WithRegistry_FiltersUnregisteredVendors`；`VendorPickerAssemblyTests.LoadItems_WithRegistry_FiltersUnregisteredVendors` |
| `/login` 无参只解析整数，输入名字落回默认 | 提示改为「序号或名称（如 openai）」；解析支持序号、供应商名、DisplayName（大小写不敏感）；未知 provider 错误加「不带参数运行 /login 可按列表选择」 | `LoginCommandTest.Execute_EmptyArgs_AcceptsProviderNameInInteractivePrompt` + 错误文案断言 |
| 权限/问答/确认/模型选择器残留英文 | 权限标题（`工具调用`/`Bash 命令`/`PowerShell 命令`/`Shell 命令`/`读取文件`/`写入文件`/`编辑文件`）、询问、选项（`允许` / `允许，此工具不再询问` / `拒绝`）；问答 `问题 N/M`、`空格 切换`；确认框 `确认/取消`；模型选择器默认标题/副标题与 effort 行（`高推理（默认） · ← → 调节`、`当前模型不支持推理力度调节（模型）`）统一中文 | 更新 `Permission*Tests`、`ModelPickerTests`、`ModelPickerEffortTests` 断言；权限探针真机复验 |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 登录拦截清空输入且保留历史 | `SubmitController` → TUI 输入/历史 | 是 | 是：`.xxx/ux38/logs/ux40_after.txt` 中 `/model` 被拦截后输入框清空、提示「命令未执行：未登录 · 未配置凭据，运行 /login」，紧接着 `/status` 独立执行成功，无 `/modelstatus` 粘连 |
| `/help` 关键词搜索 | `HelpCommand` → TUI/CLI/MCP | 是 | 是：`jcc.exe -p "/help 模型"` 输出 5 条匹配（`/advisor /fast /model /room /status`）；`-p "/help 登录"` 命 `/login`；`-p "/help versio"` 仍提示「你是不是要找 /version？」 |
| `/login` 序号或名称 | `LoginCommand.PickProviderName` → 命令对话框 | 是 | 是：`.xxx/ux38/logs/ux40_login.txt` 裸 `/login` 同屏显示 7 家供应商与「请输入供应商序号或名称」，输入 `openai` 直接进入 Key 输入并显示「openai 登录成功！」 |
| `/vendor` 注册表过滤 | `VendorCommand`、`VendorPickerAssembly` → `/vendor` 选择器与列表 | 是 | 是：`.xxx/ux38/logs/ux40_esc.txt` 真机 `/vendor` 选择器只显示 7 家（1. openai … 7. zhipu，无 bedrock/jev）；Esc 正常关闭，`/model` 选择器显示中文标题「选择模型」与「当前模型不支持推理力度调节（gpt-4o-mini）」 |
| 权限/问答/确认中文界面 | `PermissionRequestItem`、`ToolPermissionForms`、`AskQuestionDialogItem`、`CommandDialogItem`、`ModelPickerDialog`/effort 行 | 是 | 是：`.xxx/ux38/logs/ux40_after.txt` 权限探针三次确认依次显示「读取文件 / 写入文件 / 工具调用」、`是否允许执行？`、`1. 允许 / 2. 允许，此工具不再询问 / 3. 拒绝` 与 `Esc 取消`；`.xxx/ux38/logs/ux40_esc.txt` 复验模型选择器中文 |

## 4. 统一验证

- 真机证据：`.xxx/ux38/logs/ux40_scenarios.txt`（修复前拦截粘连复现）、`.xxx/ux38/logs/ux40_after.txt`（拦截清空、权限探针、`/vendor` 过滤）、`.xxx/ux38/logs/ux40_esc.txt`（Esc 关闭选择器、模型选择器中文）、`.xxx/ux38/logs/ux40_login.txt`（`/login` 名称选择）；CLI 输出见上表命令。
- 全量测试：Composition.Tests **1523/1523**、NativeTui.Tests **3472/3472**、NativeTui.Host.Tests **195/195** 通过。
- 编译：`JoinCode.csproj` 0 警告 0 错误；`Build-AllDomains.ps1 -Mode Fast` 239 个工程通过。
- 门禁：`Verify-TaskNumbering.py`、`Verify-NoLockPrimitives.py`（28 文件 / 64 处存量，零新增）、`Verify-ExplicitOrder.py`、`Verify-SlashCommandPolicies.py`、`Verify-ConstClassification.py`（327 项）、`Verify-FeatureFlagCatalog.py`、`Gen-UserReferenceDocs.py --check` 通过。

## 5. 残余

1. 真实外部模型 Key 不可用，对话与模型目录走查仍依赖本地 SSE mock；真实上游凭据路径待具备凭据环境确认。
2. `/help all` 仍是完整分类长列表（显式全量请求，已加描述关键词搜索缓解），分页/翻页留后续。
3. `/login` 命令对话框打开时底部左侧状态栏仍显示 `esc 打断`（对话框内部已有 `Esc 取消`），属状态栏全局 busy 口径的小瑕疵，留后续批次统一。