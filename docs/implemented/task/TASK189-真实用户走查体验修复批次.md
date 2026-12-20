# TASK189 真实用户走查体验修复批次

> 状态：已实施（2026-12-10，含续批一/二；续批三 2026-12-12）
> 背景：以真实用户身份走查 jcc（CLI 首跑 / 正常对话 / bridge TUI 链路 / 斜杠命令全集），
> 记录体验不佳项，按重要性排序后逐个修复。所有结论以真机输出为准（MockServer + bridge_serve NDJSON）。

## 1. 走查面

| 面 | 手段 | 结果摘要 |
|----|------|----------|
| 帮助/版本 | `jcc -h`、`jcc --version` | 正常 |
| 首跑无配置 | 干净环境 `-p` | 401 引导含 /login，退出码 10 正确 |
| 正常对话 | MockServer `-p` / `bridge_serve` | 正常 |
| 斜杠命令全集 | bridge_serve 多轮 `/help /status /cost /model /usage /stats /?? /goal` | 命中下述问题 |
| goal 生命周期 | `/goal [提示]` → pause/resume/clear | 修复后正常 |

## 2. 问题清单与排序（重要性从高到低）

| # | 问题（真实用户视角） | 重要性 | 根因 |
|---|----------------------|--------|------|
| 1 | `/cost` 会话费用恒 $0、`/status` Token 用量恒"暂无"、`/usage` `/stats` 恒空 | P0 信任崩坏（费用/用量全不可信） | 主代理路径绕过 QueryLoop/ProcessUsage 中间件，CostTracker 无生产者；UsageTracker 未接线 |
| 2 | TUI/GUI 下 `/status` 会话ID空、`/rename` `/fork` `/resume` `/thinkback` 按空 ID 工作 | P0 功能失效 | 共享执行链路 `SlashCommandRunner`/`SlashToMcpAdapter` 未填 `ChatCommandContext.SessionId` |
| 3 | TUI/GUI 输入 `/??` 得到空白回合，且需求澄清横幅以裸文本直写 NDJSON 协议管道 | P1 协议污染 + 功能假死 | 命令走物理 stdout 重开 + `Console.ReadLine` 循环；bridge stdin 是协议流，读不到输入即空退出 |
| 4 | `/goal`（空参）把内部 GoalSpec 收集提示词整段当"目标"展示（含 `\u003C` 转义、JSON Schema） | P1 观感崩坏/像泄漏内部提示词 | 引擎 objective 即收集提示词，`ShowGoalState` 原样打印；示例 JSON 用默认 HTML 安全编码 |
| 5 | `[DIAG-*]` 生命周期诊断默认泄漏用户 stderr（如 `[DIAG-TERM] ReadLine...`、/diff /security-review 的 40+ 探针行） | P1 噪音 | `Diag.WriteLifecycle` 无条件输出，与类注释"默认隐藏"相悖 |
| 6 | `/help` 所有命令落入"其他"分类 | P2 可用性 | 共享链路从分类节点重建注册表时未回填 `Category` |
| 7 | `/status` 持续时间恒 0 秒 | P2 数据错误 | 命令上下文默认 `SessionStartedAt=Now`，共享链路未传引擎会话开始时间 |
| 8 | 每次启动两条 deepseek 401 警告（预设共用同一失效凭据） | P2 噪音 | 逐供应商各发一条 Warning |
| 9 | TabPanel 双标签在无交互宿主被拍平（`[概览]`+`概览` 重复表头） | P3 观感 | 内容提供者自行渲染标签名 —— 续批已修 |
| 10 | /cost /stats /usage /model /extra-usage 中英混排，extra-usage 读无生产者的 UsageTracker | P3 观感/数据 | 渐进式双语未收口；记账真相已收敛到 CostTracker —— 续批已修 |
| 11 | /session 列表条目全部显示相同 `20261210...` 前缀无法区分；刚结束的会话显示「8 小时前」 | P2 功能误导 | 时间戳型 ID 截断到 8 位（前 8 位是日期）；UTC 时间戳与本地 Now 直接相减叠加时区偏移 —— 续批已修 |
| 12 | /context 英文表头（Context Window / Model / Tokens）与 SYSTEM/USER 角色名；/diff 英文标签；/agents 内置代理描述全英文；/status 页签 `Token用量` 少空格；/mcp 已连接页措辞含「已配置」 | P3 观感 | 双语收口未覆盖 —— 续批已修 |
| 13 | /doctor 误报「Git 未安装」、npm 恒「未找到」 | P2 信任 | 探测进程继承 bridge 的 stdin 管道挂到 10s 超时；npm 在 Windows 只有 .cmd 垫片（CreateProcess 不补扩展名）—— 续批已修 |
| 14 | `/brief on/off` 同一条状态文案打印两遍 | P2 观感 | `ToggleCommandBase` 末尾统一打印状态，`BriefCommand` 三个 handler 内部又各打一次 —— 续批已修 |
| 15 | `/memory` 标签英文（User memory / (new)）；`/sampling`「最大 默认 tokens」；`/thinkback`「extended thinking」；`/doctor`「路由: Direct」 | P3 观感 | 剩余中英混排 —— 续批已修 |
| 16 | `/env` 明文打印 API Key / Secret / Token（屏幕共享或贴日志即泄露） | P1 安全 | 原样输出全部环境变量 —— 续批已修（敏感名脱敏） |
| 17 | `/help` 用法列中英混排宽度不齐（CJK 占 2 列而按字符补空格） | P3 观感 | `PadRight` 按字符数计宽 —— 续批已修（显示宽度对齐） |
| 18 | `/env <关键字>` 同时匹配值，`/env JCC` 会把因含 `.jcc` 路径的 `PATH` 带出来 | P3 语义 | 参数声明是「按名称过滤」而实现按名称或值 —— 续批已修（仅名称） |
| 19 | 输入裸 `?`（/help 声明的别名）被当普通消息发给模型，AI 开始回答而非打开帮助 | P2 功能误导 | 各宿主派发只认 `/` 开头 —— 续批已修（共享判定 `SlashCommandInput`） |
| 20 | `/version` 运行时行重复括号：`.NET 10.0.9 (.NET 10.0.9)` | P3 观感 | `FrameworkDescription` 已含版本仍再拼一次 —— 续批已修 |
| 21 | `/bridge status` 末行只显示「○ 未知」：Idle 枚举未渲染且整行无标签 | P2 状态误导 | `BridgeStatusIndicator` 缺 Idle 分支落到 default；调用处未加字段名 —— 续批已修（状态: ○ 空闲） |
| 22 | `/status` `/doctor` `/model info` `/oauth-refresh` 的 Provider / Endpoint / API Key 标签中英混排；`/vim` 描述含「toggle」、`/profile` 描述含「Profile」 | P3 观感 | 技术名词未收口 —— 续批已修（供应商/端点/API 密钥/配置档） |
| 23 | `/status` 最后活动括号里显示英文 role：`18:25:47 (assistant)` | P3 观感 | role 原样透传 —— 续批已修（用户/AI/工具/系统） |
| 24 | `/config list` 的 `effortLevel` 候选只列 `[low/medium/high/xhigh]`，而 `/effort` 实际使用并持久化 `max`，`auto/unset` 也可用 | P3 文档误导 | 候选值与 EffortLevel 规范值/别名未对齐 —— 续批已修 |
| 25 | `/history` 把整段系统提示词与工具原始载荷原样打印（`[System]: 您是一位交互式AI助手…` 刷屏并暴露内部上下文），角色名英文 | P2 观感/信息暴露 | 消息列表未过滤内部角色、未本地化 —— 续批已修（仅用户/AI） |
| 26 | `echo "/help" \| jcc` 管道输入被当成未知命令：命令名带尾随换行，解析不去空白 | P2 脚本用法失效 | `ChatCommandRegistry.Parse` 未裁剪输入首尾空白 —— 续批已修 |
| 27 | `/help` 与 CLI 未知命令输出公开列出 /buddy /chrome /mobile /desktop 等 15 个 `IsHidden` 命令；未知命令还把 96 条命令全量刷屏 | P3 观感/隐藏语义失效 | `HelpCommand` 与未知命令路径均未消费 `ChatCommandInfo.IsHidden`；CLI 与 TUI 的未知命令口径不一致 —— 续批已修（过滤隐藏 + 统一单行提示） |
| 28 | 未知命令无拼写建议，输错 `/hystory` 只能自己去 /help 里翻 | P3 可用性 | 注册表无近邻查找 —— 续批已修（`TrySuggestClosestCommandName`：前缀/编辑距离近邻） |
| 29 | `/config set effortLevel bogus` `/config set autoCompactEnabled maybe` 直接接受并持久化非法值，运行时只能静默回落 | P2 数据错误 | 斜杠路径未按 `ConfigKeyRegistry` 的 Options/boolean 类型校验（`config_set` 工具有校验）—— 续批已修（拒绝并给候选，大小写归一） |
| 30 | `jcc -h exit` 只显示「退出码 (10 个)」分类标题，10 个退出码本身不可见，页脚还是命令口径 | P2 文档误导 | `ShowExitCodes` 调用无 topic 的 `GetHelp()` 只拿到分类概览 —— 主干并行改动（#954）已修；本批补回归测试 `CliHelpTopicsTests` 防回退 |
| 31 | `/effort bogus` 的「有效选项」漏掉合法值 `unset`（用法行/帮助里有）；当前级别页脚同样漏 `unset` | P3 文档误导 | 两处提示文案未随 Options 收敛更新 —— 续批已修 |
| 32 | 管道模式下 `/session list` 列出会话后打印「输入编号恢复会话…」再立刻「已取消恢复（非交互模式）」——提示了一个不可能输入的交互 | P3 功能误导 | 非交互回退分支无条件打印输出型提示 —— 续批已修（真实非交互改为「使用 /session resume <id> 恢复指定会话」） |
| 33 | `/logout` 确认被拒（非交互自动拒绝）后没有任何回执，终端只剩悬空的「(y/N):」 | P3 观感 | 拒绝分支直接 return —— 续批已修（输出「已取消登出」） |
| 34 | 非交互 `/login` 只报「API Key 不能为空」，没有告诉用户凭据文件在哪、格式是什么 | P3 可用性 | 空密钥分支只报错 —— 续批已修（非交互附 auth.yml 路径与格式指引） |
| 35 | 空会话 `/rewind` 报「已撤回到 … 移除 0 条消息」假成功；目标里带内部检查点标记（SP-3/SP-0/SP-5） | P3 数据误导 | 移除 0 条也走成功分支；内部标记直接拼进用户文案 —— 续批已修（无对话/无需移除分别提示，去掉 SP-x） |
| 36 | 空会话 `/compact` 先打印「正在压缩上下文...」再告知没有内容 | P3 观感 | 先宣告后检查 —— 续批已修（先查历史再宣告） |
| 37 | 非交互宿主所有确认类命令打印 `(y/N):` 伪提示，无法回答 | P3 功能误导 | `CliSession.Confirm` 非交互分支仍输出交互提示 —— 续批已修（`（非交互模式自动拒绝）`） |
| 38 | `/export` 目标目录不存在时透出 .NET 英文异常原文（`Could not find a part of the path ...`） | P3 观感 | 异常直接交给 HandleError 拼原文 —— 续批已修（目录不存在/无权限中文化） |
| 39 | `/mcp status` 逐行列出全部已注册工具（388 行刷屏），与专用命令 `/tools` 职责重叠 | P3 观感 | 状态视图未做摘要 —— 续批已修（只报数量 + 指向 /tools） |
| 40 | `/cost` 的「API 总耗时」恒 0 秒，与当日 11 次请求矛盾 | P2 数据错误 | 主代理记账调用 6 参 `RecordUsage` 未传耗时；Complete chunk 自带 ExecutionTimeMs 但在 onDone 记账之后才写入运行态 —— 续批已修（记账前先落耗时，走 7 参重载） |
| 41 | 无目标时 `/goal pause` `/goal resume` 仍报「已暂停」「已恢复」；运行中的目标 `/goal resume` 也报「已恢复」 | P3 数据误导 | 生命周期命令未先校验当前状态，引擎侧 Pause/Resume 对无效状态是静默 no-op —— 续批已修（无目标给可操作提示；未暂停不报恢复） |
| 42 | `/doctor` 网络段列出 30+ 条 WFP/QoS/计划程序过滤驱动伪接口，真接口被淹没 | P3 观感 | 直接渲染原始接口清单 —— 续批已修（过滤过滤驱动伪接口） |
| 43 | `/doctor` 的「供应商」与顶部横幅不一致（doctor 读持久化 profile=anthropic，运行态是 openai）；Hub 模式误报「API 密钥未设置」 | P2 数据误导 | 取值顺序未对齐 /status，且未识别 Hub 凭据托管 —— 续批已修（运行态优先；Hub 显示凭据托管） |
| 44 | `/skills info <未知>` 只说「未知技能」，不告诉用户去哪看列表 | P3 可用性 | 缺下一步指引 —— 续批已修（附 /skills 提示） |
| 45 | `/insights` 生成的 HTML 报告全英文（Sessions/Messages/…），AI 文本未做 HTML 转义 | P3 观感/正确性 | 模板未本地化、直接插值 —— 续批已修（中文化 + WebUtility.HtmlEncode） |

| 46 | `/session delete <id>` 无二次确认直接删整份会话目录，且可删除当前正在写入的会话 | P1 数据丢失 | 删除前未校验当前会话、交互宿主未确认 —— 续批二已修 |
| 47 | `--vendor bogus` 静默改用别的供应商；`--profile bogus` 报英文 `Profile 'x' does not exist` | P1 请求路由/信任 | Hub 模型选择对未知 vendor 回退全部模型；Profile 解析器消息英文 —— 续批二已修 |
| 48 | bridge `submit` 缺 `text` 时收到 `回合执行失败：Object reference not set...` 英文冒烟 | P2 协议/脚本 | 协议层未校验空输入，直接进引擎触发 NRE —— 续批二已修 |
| 49 | `/env` 明文打印 `CODEARTS_CLI_AK/SK` 等 `_AK/_SK` 云凭据 | P1 安全 | 敏感名清单只有 KEY/SECRET/TOKEN 等，缺 AK/SK 后缀 —— 续批二已修 |
| 50 | `/version` 输出 `OS: ...`、`/release-notes` 输出 `Version 1.1.0:` 英文标签 | P3 观感 | 两处标签未随中文化收口 —— 续批二已修 |
| 51 | Hub 模式下 `--model gpt-4.1` 不生效且仍显示 gpt-4o-mini；`--model bogus` 静默回退 | P1 请求路由 | Hub 配置只读 settings 模型，CLI 模型未参与选择且未校验 —— 续批二已修 |
| 52 | `/model bogus` 报「已切换模型」并把拼错的名字持久化，下次启动静默换模型 | P2 数据错误 | 目录可用时未校验命中 —— 续批二已修 |
| 53 | `/sampling 0.7 abc` 报 MaxTokens 非法，但温度已被写成 0.7 | P3 部分写入 | 先写温度再校验 MaxTokens —— 续批二已修 |
| 54 | `--permission-mode bogus` 以「⚠ 警告」呈现后退出，`--quiet` 下完全静默；未知选项报英文 `Unknown option` | P2 诚实呈现 | 参数终止错误走 Warning 通道；生成器文案英文 —— 续批二已修（结构化 ARG_PARSE_ERROR） |
| 55 | `/diag` 用法列着不存在的 `clear`、漏掉实际支持的 `detail`；`/hooks remove/test` 未知事件不给可用清单 | P3 文档误导 | 用法未跟随分支维护 —— 续批二已修 |
| 56 | Hub 托管下 `/vendor anthropic` 报「已切换」却不说明已改回直连协议/端点、不再经 Hub | P2 状态误导 | 切换只打印端点与缺失密钥，未提示托管关系已断开 —— 续批二已修 |

## 3. 修复映射

| 问题 | 落点 | 决策 |
|------|------|------|
| 1 | `SessionController.RecordUsageForSession`（主代理每 Completion 记账，模型缺失时用 IFastModeService 兜底）；`ChatUsageProcessor` 传会话ID；`/status /usage /stats` 读 CostTracker 会话/今日/累计 | 记账真相收敛到 CostTracker；主代理路径不重复走中间件记账 |
| 2 | `SlashCommandRunner` / `SlashToMcpAdapter` 从 `IChatContextManager` 填充 `SessionId`/`SessionStartedAt` | 引擎上下文管理器是会话身份唯一真相 |
| 3 | `AskClarifyCommand` headless 分支：无参给用法引导；带参单轮澄清；仅真实终端才重开物理 stdout | 命令不得写宿主协议管道 |
| 4 | `GoalCommand` 启动回执只渲染 ID/状态；状态视图目标首行限长 80；`GoalSpecPromptBuilder` 用 `RelaxedJsonSerializer` | 内部提示词不进入用户视图 |
| 5 | `Diag.WriteLifecycle` 受 `JCC_DEBUGLOG` 门控；新增 `Diag.WriteNotice`（始终输出）承接 10 处用户可见警告/进度行 | 诊断与用户通知分通道 |
| 6 | `SlashCommandRunner` 注册命令时按节点分类回填 | 分类元数据随节点同源 |
| 7 | `IChatContextManager.SessionStartedAtUtc`（SwitchSession 重置），宿主透传 | 会话计时归会话上下文 |
| 8 | `ModelListFetcher` 失败汇总为单条 Warning，明细降 debug | 保留"配了但用不了"告知，消除刷屏 |
| 9 | `TabPanel` 统一渲染表头，`/help` 内容提供者去重 | 标签名单一渲染源 |
| 10 | Cost/Stats/Usage/Model/ExtraUsage 全中文化；时长走中文 `DurationFormatter`；extra-usage 改读 `CostTracker` | 记账真相与文案口径一致 |
| 11 | `ResumeCommand.GetTimeAgo` 统一 UTC 换算；列表回退显示完整会话 ID | 可区分优先于简短 |
| 12 | `ContextVisualizer` / `ContextCommand` / `DiffCommand` / `DiffComponents` 全中文化；内置代理 Description 中文化（Provider + RoleProfile 两处同源）；/status 页签空格、/mcp 措辞修正 | 延续双语收口 |
| 13 | 探测进程 `StandardInput=""`（FIX005 同型）；Windows 经 `where` 解析并优先 `.exe`，`.cmd` 走 `ComSpec /c`；`FindExecutableAsync` 优先返回可直接启动的形态 | 一次性探测不得继承父 stdin |
| 14 | 删除 `BriefCommand` 三个 handler 内的 `PrintStatusAsync`；基类契约显式化，回归测试断言状态只出现一次 | 状态打印单一出口 |
| 15 | `MemoryCommand` 标签/「新建」、`SamplingCommand` 最大 Token、`ThinkbackCommand` 扩展思考、`DoctorCommand` 路由（直连/VPN/代理）、`BuddyCommand` 稀有度（普通/罕见/稀有/史诗/传说）中文化 | 延续双语收口 |
| 16 | `EnvCommand` 按名称识别 KEY/SECRET/TOKEN/PASSWORD/PASSWD/CREDENTIAL/AUTH，值保留首尾 4 位 + `***`；页脚提示脱敏数量 | 凭据不出明文 |
| 17 | `HelpCommand` 计算显示宽度（CJK=2）全局对齐用法列，超长用法单空格接描述；空注册表守卫（`Max` 空序列异常归零） | 输出宽度按终端列口径 |
| 18 | `EnvCommand` 过滤只匹配变量名 | 语义与 `[ChatCommandArg]` 声明一致 |
| 19 | 新增 `SlashCommandInput.IsCommandInput`（`/` 开头或 `?`/`? 参数`），BridgeServeCommand / CliSession / EngineSession 三宿主统一接入 | 派发口径单一入口，别名不再形同虚设 |
| 20 | `VersionCommand` 仅当 `FrameworkDescription` 不含版本号时才补括号 | 重复信息不重复渲染 |
| 21 | `BridgeStatusIndicator` 补 Idle → 「○ 空闲」；`BridgeCommand` 输出加「状态: 」标签 | 枚举全集渲染，字段自描述 |
| 22 | `/status /doctor /model /oauth-refresh` 统一为供应商/端点/API 密钥；`/vim` 无参描述改「切换」；`/profile` 改「运行时配置档」；同步生成 help.txt 与参考页 | 标签口径统一 |
| 23 | `StatusCommand` 最后活动按 role 映射中文名 | 用户可见角色不露内部枚举 |
| 24 | `ConfigKeyRegistry` effortLevel Options 收敛为 `low/medium/high/max/xhigh/auto/unset`（规范值 + 别名） | 候选与 /effort 实际接受值一致 |
| 25 | `HistoryCommand` 过滤 system/tool 消息，角色映射 用户/AI；仅内部消息时回落占位提示 | 聊天历史只呈现对话本身 |
| 26 | `ChatCommandRegistry.Parse` 先 Trim 再拆命令名/参数 | 管道与行内输入同口径解析 |
| 27 | `HelpCommand` 按 `IsHidden` 过滤；`CliSession.ShowUnknownCommandHelp` 改为与 `SlashCommandResult.Unknown` 相同的单行提示 | 隐藏命令只登记不公开；三宿主未知命令口径统一 |
| 28 | `ChatCommandRegistry.TrySuggestClosestCommandName`（前缀命中或编辑距离 ≤2，含别名）；CLI 与共享 Runner 同步接入 | 未知命令给可操作的下一步 |
| 29 | `ConfigCommand.SetConfigAsync` 按 `ConfigKeyRegistry` 校验：boolean 键只收 true/false，声明了 Options 的键只收候选值；大小写不敏感写规范值 | 写盘前的取值校验向 `config_set` 工具看齐 |
| 30 | 复用生成器第二级展开（主干 #954 已把 `ShowExitCodes` 切到 `GetByCategory("退出码", hint)`）；本批新增 `CliHelpTopicsTests` | 修复已在上游，测试锁行为 |
| 31 | `EffortCommand` 无效参数提示与当前级别页脚补 `unset`；单测断言同步 | 提示集合与用法/ArgumentHint 同源 |
| 32 | `ResumeCommand` 非交互回退：真实非交互（非测试环境）直接给 `/session resume <id>` 提示；测试注入 Prompt 的编号选择流程保留 | 不向无输入通道的宿主输出交互提问 |
| 33 | `LogoutCommand` 确认拒绝分支输出「已取消登出」 | 每个用户动作都要有回执 |
| 34 | `LoginCommand` 空密钥且非交互时追加 auth.yml 路径与 `provider: <api-key>` 格式指引 | 失败提示附可执行的下一步 |
| 35 | `RewindCommand`：RemovedCount=0 时区分「当前没有可撤回的对话」与「已在目标位置」；目标名去掉 SP-x | 空操作不报成功；内部标记不外泄 |
| 36 | `CompactCommand` 先取历史判断空会话，再打印「正在压缩上下文...」 | 不先宣告后反悔 |
| 37 | `CliSession.Confirm` 非交互分支输出 `（非交互模式自动拒绝）` | 不输出无法回答的 (y/N) 提示 |
| 38 | `ExportCommand` 捕获 DirectoryNotFoundException / UnauthorizedAccessException 并中文化 | .NET 异常原文不直接展示 |
| 39 | `McpCommand.ShowStatusAsync` 工具清单改数量摘要 + `/tools` 指引 | 状态视图不承担明细，清单单一出口 |
| 40 | `SessionController` chunk 循环在 ProcessEvent 前写入 Complete 的 ExecutionTimeMs；`RecordUsageForSession` 改 7 参重载带耗时 | 记账数据与真实 API 调用时长同源 |
| 41 | `GoalCommand` pause/resume 先 rehydrate 再校验状态：无目标 → 「当前没有进行中的目标，无法…」；resume 仅 Paused 状态执行；registry 路径按活动目标数判断 | 生命周期回执与实际状态迁移一致 |
| 42 | `DoctorCommand.IsFilterDriverInterface` 过滤 WFP/Packet Scheduler/LightWeight Filter/QoS 伪接口 | 诊断只看真实网卡 |
| 43 | `DoctorCommand.AppendApiConnectionAsync` 供应商取值对齐 /status（运行态 → env → profile）；Protocol=hub 时显示「凭据与端点由本机 Hub 管理」 | 与横幅/状态同一真相源 |
| 44 | `SkillsCommand` 未知技能补「使用 /skills 查看全部可用技能」 | 错误附下一步 |
| 45 | `InsightHtmlReport` 模板中文化，AI 文本 `WebUtility.HtmlEncode` 后插入 | 报告可读且不被标记注入 |

| 46 | `SessionCommand.DeleteSession`：拦截当前会话；交互宿主（Confirm 且 TUI 选择器/真实终端）二次确认，显式 ID 管道保持直删；Host 测试补当前会话/拒绝确认两例 | 整会话目录不可恢复，交互宿主必确认 |
| 47 | `EngineApplicationBuilder.FetchHubModelsAsync` 对未知 vendor 抛参数错误并列出可用供应商；`NodeProfileResolver` 不存在/超深/成环消息中文化 | 请求不得发往用户未选的供应商 |
| 48 | `BridgeServeLoop.DispatchRequest`：缺 text 且无附件 → `error` + `turn_completed`，不执行回合 | 协议层先拒绝可行动错误 |
| 49 | `EnvCommand.IsSensitiveName` 增加 `_AK`/`_SK` 后缀识别（不放宽到裸子串，避免 TASK/DISK 误伤） | 云凭据同样不许明文 |
| 50 | `VersionCommand` 改「系统:」；`ReleaseNotesCommand` 改「版本 x:」 | 标签与中文界面一致 |
| 51 | `LoadHubConfigAsync`：显式 `--model` 优先于 settings 模型；`ValidateExplicitModel` 未命中（含 vendor 范围）抛参数错误并列出前 20 个可用模型 | 显式模型必须生效，静默换模型不可接受 |
| 52 | `ModelCommand.SwitchToModelAsync`：目录可用时必须命中，否则拒绝且不持久化；目录缺失保持降级透传 | 不污染持久化配置 |
| 53 | `SamplingCommand` 先完成温度与 MaxTokens 全部校验，再一次性写入 | 报错不留下半截修改 |
| 54 | `Program` 三处参数校验改 `StructuredError(ArgParseError)`；生成器未知选项中文化为「未知选项」 | 终止性参数错误不是警告，--quiet 不得吞掉 |
| 55 | `DiagCommand` 用法/枚举对齐 recent/fence/ack/detail；`HooksCommand` 事件清单收敛为 `SupportedEvents` 常量并用于 add/remove/test/list 全部提示 | 帮助文案以真实分支为准 |
| 56 | `VendorCommand`：切换前记录 Protocol 是否 Hub，切换成功且原为 Hub 时追加「已退出 Hub 托管…重启可回到托管」 | 协议被改写必须显式告知 |

## 4. 验收表（四列）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| Diag 通道拆分 | 68 处 WriteLifecycle；10 处用户通知迁移 | ✅ | `-p "hi"`：stderr 0 条 `DIAG-`，`[AI助手]开始处理/[AI对话结束]/[EXIT]` 保留（EXIT=0）；bridge /status stderr 无 `[DIAG-TERM]` |
| 会话标识注入 | /cost /status /stats /rename /fork /resume /thinkback 等 | ✅ | bridge `/status`：`会话ID: 20261210-1115-w3-w3-parent-2`；`/cost` session `$0.0754` + gpt-4o 用量明细 |
| 主代理记账 | 每 Completion → CostTracker(sessionId) | ✅ | `cost-tracking.json` 新增记录 `gpt-4o in 6721 out 50 session 20261210-1115-...`；`/status` Token 用量 `输入 6,721 / 输出 50 / 会话费用 $0.0754` |
| 命令上下文时间 | /status 持续时间、/stats Longest Session | ✅ | bridge 延迟 4s 后 `/status`：`持续时间: 4秒` |
| /?? headless | TUI/bridge 无参引导、带参单轮 | ✅ | bridge `/??`：原始协议行 0 条，收到引导文案；`/?? 我想做一个登录页`：原始行 0 条，收到 AI 回复 |
| /goal 展示收口 | 启动回执、状态视图 | ✅ | bridge `/goal`：`◎ /goal 已启动 ID: goal_0001_... 状态: 运行中`；再次 `/goal`：`目标:` 仅首行，无 JSON Schema |
| /help 分类 | 共享链路命令注册表 | ✅ | bridge `/help`：按 `[会话]/[模型]/[代码]...` 分组 |
| 模型拉取告警 | ModelListFetcher | ✅ | `-p` 启动：单条 `[ModelListFetcher] 3 个供应商模型列表拉取失败（openai(...)、deepseek(401 凭据无效或已过期)、deepseek-anthropic(401 ...)）` |
| 单元测试 | GoalCommandTest / AskClarifyCommandTest / Status/Usage/Cost/SlashCommandRunner / ChatContextManager / ChatUsageProcessor / ModelListFetcher | ✅ | Composition 36 通过；Host 41+8 通过；Brain.Context 38 通过；Guard.Config 10 通过；全仓分域编译绿 |
| TabPanel 去重 | /help 等 TabPanel 消费命令 | ✅ | bridge `/help`：分类表头仅 `[分类]` 一处，无重复标签 |
| 成本类命令中文化 | /cost /stats /usage /model /extra-usage | ✅ | 真机输出全中文（会话费用/推理力度/按模型用量）；`/extra-usage` 显示 CostTracker 今日/累计 |
| 会话列表 | /session 非交互列表 | ✅ | 显示 `20261210-1208-w3-w3-parent-2` 等完整可区分 ID；相对时间 `12 分钟前`（修复前同日会话均显示「8 小时前」） |
| 上下文/差异中文化 | /context /diff | ✅ | `/context`：上下文窗口/模型/已用 Token/用户；`/diff`：差异（列表）/`变更文件: 8, +57/-24`/未暂存修改 |
| 代理与细节文案 | /agents /status /mcp | ✅ | `/agents`：协调代理 — 管理 Goal 生命周期与完整工具集…（9 个内置全中文）；`/status` 页签 `Token 用量`；`/mcp` [已连接]「当前无已连接的 MCP 服务器」 |
| 环境诊断 | /doctor Git、npm 探测 | ✅ | `/doctor`：`git version 2.55.0.windows.2`、`npm: 11.17.0`（修复前分别为「未安装」「未找到」） |
| 简要模式去重 | /brief on/off | ✅ | bridge `/brief off`：`简要消息模式已禁用 - LLM 将使用普通文本回复` 仅一行（修复前两行） |
| 剩余文案 | /memory /sampling /thinkback /doctor /buddy | ✅ | `/memory`：用户记忆（新建）/项目 AGENTS 规则…；`/sampling`：温度 默认, 最大 Token 默认；`/thinkback`：当 AI 启用扩展思考时将自动记录；`/doctor`：路由: 直连；`/buddy`：稀有度: 普通 |
| 环境变量脱敏 | /env | ✅ | bridge `/env KEY`：`DEEPSEEK_API_KEY=sk-3***5856`、`OPENAI_API_KEY=***`，页脚「2 个敏感值已脱敏」；`/env JCC` 非敏感值原样 |
| 帮助对齐/过滤语义 | /help /env | ✅ | bridge `/help`：`/compact [自定义摘要指令]` 与 `/session [list|resume|delete] [id]` 两列描述起始对齐；`/env JCC` 仅 6 个 JCC_* 变量（修复前含 PATH）；HelpCommandTest 6/6、EnvCommandTests 15/15 |
| 帮助别名派发 | 裸 `?` 输入（bridge/CLI/TUI 三宿主） | ✅ | bridge `?`：返回 `/help` 分类列表（修复前 mock AI 回复需求澄清）；`/version`：`运行时: .NET 10.0.9`（无重复括号）；SlashCommandInputTests 8 项、VersionCommandTest 通过 |
| 桥状态与标签口径 | /bridge status /status /doctor /model /oauth-refresh | ✅ | bridge：`状态: ○ 空闲`（修复前「○ 未知」）；`/status`：`供应商: openai`；`/doctor`：供应商/端点/API 密钥三行；`/help`：`/vim …（无参数时切换）`、`/profile …运行时配置档`；受影响测试组 40 项通过 |
| 最后活动与配置候选 | /status /config list | ✅ | 真机一轮对话后 `/status`：`最后活动: 18:25:47 (AI)`（修复前 `(assistant)`）；`/config list`：`effortLevel - [low/medium/high/max/xhigh/auto/unset]`（修复前缺 max/auto/unset） |
| 聊天历史过滤 | /history | ✅ | bridge 一轮对话后 `/history`：仅 `[用户]/[AI]` 两条，系统提示词与工具载荷不再出现（修复前整段系统提示词刷屏）；HistoryCommandTest 通过 |
| 管道输入与未知命令 | /help、拼写错误的斜杠命令 | ✅ | `echo "/help" \| jcc`：正常渲染分类帮助（修复前判为未知命令）；`/hystory`：`未知命令: /hystory（是否想输入 /history？输入 /help 查看可用命令）`；`/zzz-unknown`：单行提示（修复前 96 行全量刷屏）；`/help` 不再列出 /buddy /chrome /mobile 等隐藏命令（79 条可见）；Host 1517、Composition 856 全绿 |
| 配置取值校验 | /config set | ✅ | `/config set effortLevel bogus`：`无效取值: effortLevel = bogus（可选: low/medium/high/max/xhigh/auto/unset）` 且未写盘；`/config set effortLevel HIGH`：规范化为 `high` 后写入并已验证可读回；`/config set autoCompactEnabled maybe`：拒绝（true/false）；ConfigCommandTest 32 项通过 |
| 退出码帮助 | jcc -h exit | ✅ | `jcc -h exit`：10 条退出码全部可见（0 成功 … 1234 --await 超时）；页脚「退出码用于脚本判断：0=成功，非 0 按上方含义处理」（主干 #954 并行修复，本批回归测试锁行为：CliHelpTopicsTests 通过） |
| 命令提示口径 | /effort、/session list | ✅ | `/effort bogus`：`无效参数: bogus。有效选项: low, medium, high, max, auto, unset`；管道 `/session list`：列表后直接 `使用 /session resume <id> 恢复指定会话`（修复前先提示输入编号再取消）；Host 1518、Composition 命令组 860 全绿 |
| 认证命令回执 | /logout、/login | ✅ | 管道 `/logout`：确认提问后 `已取消登出`（修复前无回执）；管道 `/login`：`API Key 不能为空` + `非交互模式无法输入密钥：可直接编辑 C:\Users\54076\.jcc\auth.yml（格式: openai: <api-key>），或在交互式终端运行 jcc 后执行 /login`；Login/Logout 测试 23 项通过 |
| 空操作与失败口径 | /rewind、/compact、/export、非交互确认 | ✅ | 空会话 `/rewind`：`当前没有可撤回的对话`（修复前「已撤回…移除 0 条」且带 SP-3 标记）；空会话 `/compact`：仅 `没有对话内容可压缩`（修复前先「正在压缩上下文...」）；管道 `/exit`：`确定要退出吗？（非交互模式自动拒绝）`；`/export nonexistent-dir/x.md`：`导出失败: 目录不存在 —— D:\project\w3\nonexistent-dir`（修复前英文 .NET 异常）；Host 1519、Composition 命令组 860 全绿 |
| 状态视图与耗时记账 | /mcp status、/cost | ✅ | `/mcp status`：`已注册工具: 388 个（输入 /tools 查看完整列表）`，全文 5 行（修复前 398 行）；主代理记账测试断言 `RecordUsage("gpt-4o", 100, 20, 0, 0, 1234, "test-session")`（修复前 6 参无耗时，`/cost` API 总耗时恒 0 秒）；McpCommandTest 22 项、SessionControllerMainAgentPersistenceTests 3 项通过；Host 1519、Composition 命令组 860 全绿 |
| 目标生命周期回执 | /goal pause、/goal resume | ✅ | 无目标：`当前没有进行中的目标，无法暂停（/goal <描述> 启动新目标）`、`…无法恢复…`（修复前「已暂停」「已恢复」假回执）；运行中 resume：`目标当前状态: 运行中，无需恢复`；GoalCommandTest 40 项通过 |
| 诊断与报告口径 | /doctor、/skills info、/insights | ✅ | `/doctor`：`活跃接口 (5)`（修复前 30+ 条含 WFP/QoS 伪接口）、`供应商: openai（凭据与端点由本机 Hub 管理: C:\Users\54076\.jcc\auth.yml）`（修复前 anthropic + API 密钥未设置）；`/skills info bogus` 附列表指引；洞察 HTML 全中文且 AI 文本已转义；Doctor/Skills 测试 17 项通过 |
| 续批单元测试 | ResumeCommandTests / ContextCommandTest / 本批命令组 | ✅ | Host 18 通过（含 UTC 时间戳回归、完整 ID 回退）；Composition 51+7+68 通过（Status/Agents/Skills/Mcp、Context、Brief/Memory/Sampling/Thinkback，含 brief 单次输出回归） |

| 会话删除安全 | /session delete | ✅ | Host SessionCommandTests：22/22（当前会话拒绝、交互拒绝不删、显式 ID 直删）；bridge 管道 `delete <other>` 直删并回执「已删除会话」 |
| 启动参数校验 | --vendor / --profile / --model | ✅ | `--vendor bogus` → `--vendor 'bogus' 不在 Hub 可用供应商中（可用: agnes, anthropic, deepseek, openai, sensenova, zhipu）`，exit 1；`--profile bogus` → `Profile 'bogus' 不存在。可用 Profile: base, ci, headless, sdk`；`--model bogus-model` → `--model 'bogus-model' 不在 Hub 可用模型中（… 等 54 个）`；`--model gpt-4.1 --vendor openai` → session_info `model: gpt-4.1` |
| bridge 空提交 | bridge submit | ✅ | `{"type":"submit","seq":2}` → `{"type":"error","message":"submit 缺少 text 字段，已忽略本次提交。","ackSeq":2}` + `turn_completed`；后续 `/status` 正常；BridgeServeMultiQueryTests 5/5 |
| 环境变量凭据 | /env | ✅ | `/env CODEARTS` → `CODEARTS_CLI_AK=HPUA***POY8`、`CODEARTS_CLI_SK=pGj9***FsWr`、`共 2 个环境变量（2 个敏感值已脱敏）`；EnvCommandTests 19/19 |
| 版本与说明标签 | /version /release-notes | ✅ | `/version`：`系统: Microsoft Windows 10.0.19045`；发布说明标签改「版本 x:」（ReleaseNotesCommandTest 6/6） |
| 模型切换校验 | /model | ✅ | `/model bogus-xyz` → `未知模型: bogus-xyz（输入 /model 查看 openai 可用模型）` 且 `model = gpt-4o-mini` 未变；`/model gpt-4.1` 后 `model = gpt-4.1`；再切回 gpt-4o-mini 验证恢复；ModelCommandTest 13/13 |
| 采样参数原子性 | /sampling | ✅ | `/sampling 0.7 abc` → `无效最大 Token 数: abc。须为正整数`，紧接 `/sampling` 仍为 `温度 默认, 最大 Token 默认`；SamplingCommandTest 15/15 |
| 参数错误呈现 | CLI 参数 | ✅ | `--output-style bogus` → `✖ [ARG_PARSE_ERROR] 未知选项: --output-style` + `💡 使用 --help 查看可用选项`，exit 3；`--quiet --permission-mode bogus` 仍显示错误（修复前被静默） |
| 提示与用法对齐 | /diag /hooks | ✅ | bridge `/hooks test BogusEvent` 与 `/hooks remove BogusEvent echo hi` 均附 `支持的事件: PreToolUse, … PostCompact`；DiagCommandTest 用法断言对齐 detail |
| Hub 托管退出提示 | /vendor | ✅ | Hub 下 `/vendor anthropic`：原有端点/缺密钥提示后新增 `已退出 Hub 托管：后续请求直连 anthropic，不再经本机 Hub 路由；如需回到托管请重启 jcc`（探针前后 settings.json sha256 一致） |
| 回归与全仓编译 | 本批全部 | ✅ | Build-AllDomains：239 个项目通过（2m01s）；Host.Tests 1534/1534；Composition.Tests 1224/1224 |

- `/session delete` 的真实 TUI 二次确认弹层未目测：以注入 `Confirm` 的宿主判定与单测覆盖，真实 TTY 行为待 TUI 回归。
- Hub 托管下 `/vendor` 切回托管需重启（设计如此，已在回执中说明）；重启后的 Hub 重新选择模型未在本轮重测。
- `--model` 严格校验仅覆盖 Hub 模式：非 Hub 自定义模型仍按 `JCC_MODEL_ID` 语义放行（不在本批范围）。
- bridge 图片附件-only 提交（images 无 text）未在本批重测；空 text 且无附件已拒绝。

## 5. 未验证路径 / 残余风险

- 真实交互式 TTY 下 `/??` 多轮循环未在本轮重测（逻辑未改，仅新增 headless 分支；单测以 Pipe 输入覆盖带参单轮）。
- native TUI（Rust 桥客户端）渲染未直接目测，以 bridge_serve NDJSON 事件流等价验证。
- `/diff` 交互式（TTY 方向键/详情视图）未在本轮重测：逻辑未改，仅文案本地化，非交互路径已真机验证。
- `/cost` 中 gpt-4o 定价不在用户模型配置内，走默认价并提示可能有偏差 —— 属定价配置面，非本批范围。

## 6. 提交记录

- `d275a6dca` fix: 生命周期诊断默认隐藏，用户可见通知走独立通道
- `2f625b27d` fix: TUI/GUI 斜杠命令补齐引擎会话标识
- `dfe6ffc62` fix: 主代理路径补用量记账并统一成本展示口径
- `8ec620087` fix: 目标收集模式不再把内部提示词当目标灌屏
- `11e022b39` fix: 无交互终端下需求澄清不再空转与污染协议流
- `15950eeb9` fix: 模型拉取失败警告合并为单条摘要
- `2504367b6` feat: 会话启动时间随上下文管理器暴露，/status 持续时间不再恒为 0
- `812e21245` fix: TUI/GUI 帮助命令分类恢复
- `636c3afde` fix: 无交互宿主拍平输出不再重复标签页表头
- `82f3e3a6a` refactor: 成本/统计/用量/模型命令输出统一为中文
- `6ddd7c4ce` fix: 会话列表相对时间不再叠加时区偏移并显示完整 ID
- `30b357203` fix: 环境诊断不再误报 Git 未安装与 npm 未找到
- `2aef837d0` refactor: 上下文与差异命令输出统一为中文
- `be2ec7834` refactor: 内置代理描述与状态/MCP 细节文案中文化
- `04b954562` fix: 简要模式状态输出不再打印两遍
- `097e6487b` refactor: 记忆标签/采样/思考回放/网络路由文案中文化
- `8cdd7cabe` fix: /env 输出对密钥类环境变量脱敏
- `6327121f6` refactor: 伙伴精灵稀有度显示中文化
- `242fcf56a` refactor: /help 按显示宽度对齐且 /env 仅按名称过滤
- `dcd0287aa` fix: 裸问号帮助别名在三宿主可用且版本运行时去重
- `6b930c55f` fix: 桥状态不再显示未知且供应商/端点/密钥标签中文化
- `c05116c7c` fix: 状态最后活动角色中文化且推理力度配置候选对齐
- `208641d03` fix: 聊天历史只展示对话消息并本地化角色名
- `80052466a` fix: 斜杠命令管道解析容错并补拼写建议与隐藏命令过滤
- `7a61a0123` fix: 推理力度提示补齐合法选项且会话列表不再输出无法回答的交互提问
- `fd6f84782` fix: 登出取消留回执且非交互登录失败给出凭据文件指引
- `f47b8fa5b` fix: 空操作不再报假成功并中文化失败提示
- `f987e6c6f` fix: 成本记账补 API 耗时且状态视图不再刷全量工具清单
- `dc053ffc5` fix: 目标暂停恢复不再对无目标报假回执
- `d7664db6c` fix: 诊断口径与洞察报告收口
- `eda9ede98` fix: 会话删除增加交互确认并拦截当前会话
- `db6094030` fix: 无效 vendor 与 Profile 报错中文化且不再静默回退
- `f5bb4ea88` fix: bridge 空提交在协议层结构化拒绝，避免 NRE 英文原文冒烟
- `28e01b1ce` fix: /env 脱敏 _AK/_SK 结尾的云凭据变量
- `b9d5cf585` fix: 版本与发布说明输出英文标签中文化
- `fa0d9348f` fix: Hub 模式下 --model 生效且未命中即报错
- `565aebbdf` fix: /model 拒绝目录外的未知模型，不再污染持久化配置
- `37b90bf84` fix: /sampling 先校验后写入，非法 MaxTokens 不再留下半截温度
- `1b8375da2` fix: 参数错误统一结构化呈现并中文化未知选项
- `e478a9822` fix: /diag 用法与实际支持的 detail 对齐，/hooks 未知事件补可用清单
- `44912d279` fix: Hub 托管下切换供应商时明示已脱离 Hub 路由
- `0ed23dd8c` test: 对齐版本/发布说明/diag 文案断言

## 7. 续批三（2026-12-12 随机走查）

> 走查面：bridge_serve NDJSON 多轮斜杠命令（正常参/错误参/持久化读回）+ 配置文件核对 + CLI 参数错误。
> 全部问题先真机复现，修复后同一路径复验；涉及用户配置的探针先备份并在结束后还原（sha256 一致）。

### 7.1 问题清单（57 起）

| # | 问题（真实用户视角） | 重要性 | 根因 |
|---|----------------------|--------|------|
| 57 | `/config remove no.such.key` 报「已移除」，磁盘上本来就没有这个键 | P2 数据误导 | `RemoveAsync` 未先确认键存在，删缓存 + 写 null 即回 true |
| 58 | 列表里明确展示的 `coordinator`，`/agents info coordinator` 却说「未找到代理」 | P2 功能失效 | info 只按 executor 变体解析，未回退列表 DisplayId |
| 59 | `/agents info` 的「使用场景」仍是英文（General tasks — full toolset…），详情页中英混排 | P3 观感 | 内置代理 WhenToUse 两处定义未随中文化收口 |
| 60 | `--settings missing.yml` 报英文 `Configuration file not found`；选项缺值报英文 `requires a value`；终止错误只给警告样式 | P2 诚实呈现 | 加载器与生成器文案未中文化，配置异常走 Warning 通道 |
| 61 | `/privacy-settings telemetry on` 保存失败仍报「已启用」；回执显示英文键名 `telemetry:` | P2 诚实呈现 | 写盘返回值未进回执，标签直接拼接配置键 |
| 62 | `/add-dir <path> --remember` 保存失败仍报「已保存到本地设置」 | P2 诚实呈现 | 持久化方法返回 void，调用方无法区分成败 |
| 63 | `/statusline on/off/format <t>` 保存失败仍显示新状态 | P2 诚实呈现 | 三条写路径都未校验 SetAsync 结果 |
| 64 | `statusline.*`、`privacy.*`、`plugins.*`、`modelHistory` 写入静默失效；且 SetAsync 写盘失败仍进缓存，本进程能读回「新值」 | P1 数据/信任 | 这些键未注册进 ConfigKeyRegistry；旧实现先写缓存后落盘且不回读 |
| 65 | `/vim bogus` 不报错，直接切换了编辑模式 | P2 功能误导 | Toggle 基类把无法识别的参数当无参 toggle |
| 66 | 用法承诺支持 `/worktree remove`，实际执行报「未知子命令: remove」 | P2 文档误导 | 分发 switch 只有 delete/rm，漏 remove |
| 67 | `/permissions add x deny` 报「未知模式: deny。支持: allow, ask, deny, plan」自相矛盾；`allow` 成功回执显示内部枚举名 `→ Auto` | P2 语义/观感 | 提示文案含不存在的 deny；成功回执直接打印 `PermissionMode.Auto` |
| 68 | `/brief bogus` 不报错，直接启用简要模式（回复通道被误改） | P2 功能误导 | BriefCommand 未覆盖未知参数的默认 toggle 分支 |
| 69 | `/export --clipbord`（拼错）不报错，静默导出到默认文件；`--bogus` 同样落回无参分支 | P3 功能误导 | 未知 `-` 开头选项未被拒绝 |

### 7.2 修复映射

| 问题 | 落点 | 决策 |
|------|------|------|
| 57 | `ConfigurationService.RemoveAsync` 先按源读盘确认存在，写盘失败同样回 false | 删除成功必须以真实存在且落盘成功为前提 |
| 58 | `AgentsCommand.ShowAgentInfoAsync` 变体解析为空时回退全量定义按 DisplayId 匹配 | 列表与详情必须使用同一个名字 |
| 59 | `AgentDefinitionProvider` / `AgentRoleProfileRegistry` 八条 WhenToUse 中文化 | 该字段直接进入用户详情与工具清单 |
| 60 | `SettingsLoader` 中文异常文案；`CliOptionGenerator` 未知选项/缺值中文化；Program 配置异常改结构化 `CONFIG_ERROR` | 终止性错误按错误呈现，--quiet 不得吞掉 |
| 61 | `PrivacySettingsCommand.SetPrivacySettingAsync` 校验 on/off、检查落盘结果；标签改遥测/分析/崩溃报告 | 写盘返回值进回执，内部键名不上屏 |
| 62 | `AddDirCommand.PersistDirectoryAsync` 返回 bool，回执区分「已保存」与「本次生效但保存失败」 | 会话内变更与持久化结果分开说 |
| 63 | `StatuslineCommand` 抽出 `TrySaveAsync`，三条写路径统一检查返回值 | 保存失败不显示新状态 |
| 64 | `ConfigKeyRegistry` 增补 statusline.enabled/format、privacy.telemetry/analytics/crashReports、modelHistory、plugins.autoLoadExternalPlugins/disabledPlugins；`SetAsync` 先落盘、回读核对后再进缓存 | 未注册键不假装成功；缓存只装已确认落盘的值 |
| 65 | `VimCommand.OnDefaultAsync`：无参才 toggle，未知参数给用法 | 拼错参数不得改编辑模式 |
| 66 | `WorktreeCommand` 分发补 `CrudActionEnumConstants.Remove` 分支 | 用法承诺的子命令必须可执行 |
| 67 | `PermissionsCommand` 只接受提示列出的 allow/ask/plan（allow 等价 Auto）；回执展示用户模式名 | deny 无对应 PermissionMode，拒绝而非映射为 ask 以免误导 |
| 68 | `BriefCommand.OnDefaultAsync`：无参才 toggle，未知参数给用法 | 拼错参数不得改回复通道 |
| 69 | `ExportCommand` 对未知 `-` 开头选项报错 + 用法，不再落入无参导出 | 拼错 `--clipboard` 不能静默写出文件 |

### 7.3 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 删除诚实回执 | /config remove | ✅ | bridge `/config remove no.such.key` → `配置项 'no.such.key' 不存在` |
| 代理详情名字一致 | /agents info | ✅ | bridge `/agents info coordinator` → `=== 代理：coordinator ===`、`使用场景：通用任务 — 拥有完整工具集`、`禁止工具 (2): - agent - agent_spawn` |
| Worktree 子命令 | /worktree remove | ✅ | bridge `/worktree remove ghost-agent` → 进入「=== 移除 Worktree ===」并报 `未找到智能体 'ghost-agent' 的 worktree`（修复前「未知子命令: remove」） |
| Vim 参数校验 | /vim | ✅ | bridge `/vim bogus` → `未知参数: bogus` + `用法: /vim [on|off]，或不带参数切换` |
| 权限模式自洽 | /permissions add | ✅ | `/permissions add probe-agent deny` → `未知模式：deny。支持：allow, ask, plan`；`allow` → `已添加权限规则：probe-agent → allow`；`remove` 后回执 `已移除权限规则：probe-agent` |
| 简要模式参数校验 | /brief | ✅ | bridge `/brief bogus` → `未知参数: bogus` + `用法: /brief [on|off]`，未发生 toggle；随后 `/brief off` → `简要消息模式已禁用 - LLM 将使用普通文本回复` |
| 导出选项校验 | /export | ✅ | bridge `/export --clipbord` → `未知选项: --clipbord` + `用法: /export [filename|--clipboard]`；工作区无新增 `conversation-*.txt`（修复前会静默落盘） |
| 配置键注册与读回 | /statusline /privacy-settings /config | ✅ | 真机 `/statusline off` 后 settings.yml `statusline.enabled: false`；`/privacy-settings telemetry on` 后 `telemetry: on`；`/config set statusline.enabled true` 可读回；`/config list` 已列出 statusline/plugins/modelHistory/privacy 各键；`/config set bogus.key value` → 未知键提示 + `设置失败: bogus.key`（探针前备份、结束后还原，settings.json sha256 一致） |
| 保存失败回执 | /privacy-settings /statusline /add-dir | ✅ | 单测注入 SetAsync=false：隐私/状态栏/添加目录均出现「保存失败」字样且不显示新状态（AddDirCommandTest、StatuslineCommandTest、PrivacySettingsCommandTest） |
| 回归测试 | 本批全部 | ✅ | Build-AllDomains：239 个项目通过（2m20s）；Composition.Tests 1237/1237；Host.Tests 1537/1537；Guard.Config.Tests 1524/1524 |

### 7.4 提交记录（续批三）

- `6fd61cb6f` fix: /config remove 对不存在的键不再报已移除
- `1a4fec035` fix: /agents info 接受列表展示的内置代理 DisplayId
- `4376995a1` refactor: 内置代理使用场景文案中文化
- `ed34aeb3a` fix: --settings 配置文件缺失错误中文化
- `5e2c00624` fix: 隐私设置保存失败不再报已启用且标签中文化
- `8bba36046` fix: /add-dir --remember 保存失败不再报已保存
- `5ffc72780` fix: /statusline 保存失败不再报已启用/已禁用
- `a348b0183` fix: 注册命令面配置键并杜绝写入失败后的假读回
- `d69c12585` test: 对齐 --settings 缺失错误的本地化断言
- `03664e549` fix: /vim 未知参数不再静默切换模式
- `4f317c8b3` fix: /worktree remove 按帮助文档路由到移除分支
- `3d8ead701` fix: 权限规则命令只开放提示中的 allow/ask/plan 模式并展示用户模式名
- `55d413792` fix: /brief 未知参数不再静默切换模式
- `a5ca899d5` fix: /export 未知选项不再静默导出默认文件
- `7926b85dc` docs: 补记续批三随机走查问题与真机验收
- `e70d598d2` test: GUI 模型持久化测试先建立当前 profile

### 7.5 未验证路径 / 残余风险

- `additionalDirectories` 仍是未注册的数组型配置：`/add-dir --remember` 现在会如实报「保存失败」，但数组持久化尚未实现。
- `/permissions list` 只按 allow/ask/plan 分组渲染；外部配置写入的 bypass/unattended 规则仍不会出现在列表（本批只阻止从命令面创建）。
- `/brief <未知参数>` 在报错和用法之后仍会打印当前状态（ToggleCommandBase 的统一出口），状态本身真实但多一行；未改基类契约。
- 真实交互式 TTY 的确认/选择弹层未目测，以 bridge_serve NDJSON 与注入 Confirm 的单测等价验证。

## 8. 续批四（2026-12-12 随机走查，合并后第二批）

> 走查面：bridge_serve NDJSON 斜杠命令（正常/拼错子命令、未知范围、未知 ID）+ 配置副作用核对 + 模型/顾问校验。
> 每条先真机复现；修复后同路径复验。用户配置探针均先备份，结束后已还原（trusted_folders、plugins.disabledPlugins）。

### 8.1 问题清单（70 起）

| # | 问题（真实用户视角） | 重要性 | 根因 |
|---|----------------------|--------|------|
| 70 | `/simple bogus` 不报错，直接启用精简模式 | P2 功能误导 | Toggle 基类把无法识别的参数当无参 toggle |
| 71 | `/model default` 抛英文 `The value cannot be an empty string...` 并显示为命令失败 | P2 观感/诚实 | 目录返回空默认模型时只判 null 未判空白，空串传进 SetPrimaryModel |
| 72 | `/stats --bogus` 静默展示今日统计，看起来执行成功 | P2 功能误导 | scope 只做 TrimStart('-')，未知值落入 today 默认分支 |
| 73 | `/share` 与 `/export` 把系统提示词当助手消息导出，分享文件包含全部内部指令 | P1 隐私/上下文外泄 | 未过滤 system/tool 消息，非 user 一律渲染为 Assistant |
| 74 | `/advisor bogus` 警告后仍然启用；生产路径模型清单恒空，警告列不出任何模型 | P2 数据误导 | 命令由反射创建，构造函数注入不生效；警告分支不拦截 |
| 75 | `/plugin disable ghost` 报「已禁用插件」并把 ghost 写进 disabledPlugins | P2 配置污染 | 启停只读写配置，不校验插件是否已加载；写盘结果未进回执 |
| 76 | `/skills bogus` 静默回退成技能列表 | P3 功能误导 | 只识别 info，其余参数直接落入列表分支 |
| 77 | `/diff bogus` 静默展示全量交互式差异 | P2 功能误导 | default 分支同时承接无参和未知范围 |
| 78 | `/insights bogus` 直接发起 AI 洞察请求（消耗请求且答非所问） | P2 请求/信任 | else 分支无差别回退 AI 基础洞察 |
| 79 | `/workflows status ghost` 显示「状态：Failed、进度 0/0」 | P2 数据误导 | 执行器对未知 id 返回 Failed 占位对象，命令直接渲染 |
| 80 | `/agents bogus` 的「可用操作」漏掉已实现的 resume-all | P3 文档误导 | 本地化清单未随分支更新 |

### 8.2 修复映射

| 问题 | 落点 | 决策 |
|------|------|------|
| 70 | `SimpleCommand.OnDefaultAsync`：无参才 toggle，未知参数给用法 | 拼错参数不得改精简模式 |
| 71 | `ModelCommand.SwitchToDefaultModelAsync` 用 `IsNullOrWhiteSpace` 拦截空默认模型 | 空串与目录缺失同口径提示，不写运行态 |
| 72 | `StatsCommand` 先校验范围（today/total/session/7d/30d/all），未知直接报错 | 统计范围拼错不得静默回退 |
| 73 | `ShareCommand` / `ExportCommand.BuildExportContent` 只保留 user/assistant 消息，标签改「用户/助手」 | 系统提示词与工具载荷属于内部上下文 |
| 74 | `AdvisorCommand`：模型清单从配置加载器或运行态 `IModelCatalog` 解析；清单非空时未知模型列出候选并拒绝 | 有清单必须命中，警告不再等同于放行 |
| 75 | `PluginCommand.TogglePluginAsync`：校验已加载列表；`SetAsync` 返回值决定成功/失败回执 | 不存在的插件不写配置，保存失败不报生效 |
| 76 | `SkillsCommand`：args 非空且不是 info → 未知操作 + 用法 | 只有无参才列技能 |
| 77 | `DiffCommand`：files/cached/staged 之外的范围报错 | 未知范围不得落到全量差异 |
| 78 | `InsightsCommand`：未知模式报错，仅无参走 AI 基础洞察 | 拼错模式不发起请求 |
| 79 | `WorkflowsCommand.GetWorkflowStatusAsync`：TotalSteps=0 且无步骤明细 → 未找到执行记录 + /workflows list | 占位状态不等于真实执行记录 |
| 80 | Localizer `HostAgentsAvailableActions` 补 resume-all | 帮助清单覆盖全部实际分支 |

### 8.3 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 精简模式参数校验 | /simple | ✅ | `/simple bogus` → `未知参数: bogus` + `用法: /simple，或不带参数切换`，随后 `/simple` 才启用；状态未在报错时切换 |
| 默认模型空值 | /model default | ✅ | 修复前 `命令执行失败: The value cannot be an empty string...`；修复后 `模型目录不可用 — 无法解析默认模型，请显式指定模型 id` |
| 统计范围校验 | /stats | ✅ | `/stats --bogus` → `未知统计范围: --bogus。用法: /stats [--today|--total|--7d|--30d|--all|--session]` |
| 导出/分享脱敏 | /share /export | ✅ | 仅有系统消息的会话 `/share` → `暂无对话内容可分享`；`/export` 文件内容 `(暂无对话记录)`，不再出现系统提示词 |
| 顾问模型校验 | /advisor | ✅ | `/advisor bogus` → 警告 + 54 个可用模型清单 + `未设置顾问模型：请从上述模型中选择`（修复前警告后仍显示已启用） |
| 插件启停校验 | /plugin | ✅ | `/plugin disable ghost` 与 `/plugin enable ghost` → `插件 'ghost' 未加载`；settings.yml 无 ghost/plugins 节点（探针后已还原） |
| 子命令范围校验 | /skills /diff /insights | ✅ | `/skills bogus` → `未知操作: bogus。用法: /skills [info <skill-name>]`；`/diff bogus` → `未知差异范围: bogus。用法: /diff [files|cached]`；`/insights bogus` → `未知模式: bogus。用法: /insights [stats|deep|report]` |
| 工作流状态空判 | /workflows status | ✅ | `/workflows status ghost` → `未找到工作流执行记录：ghost` + `使用 /workflows list 查看已加载的工作流`（修复前 `状态：Failed`） |
| 代理操作清单 | /agents | ✅ | `/agents bogus` → `可用操作：list, info, resume-all` |
| 回归测试 | 本批全部 | ✅ | Build-AllDomains：239 个项目通过（4m28s）；Composition.Tests 1244/1244；Host.Tests 1537/1537；Guard.Config.Tests 1524/1524；NativeGui.Host.Tests 68/68；参考页与斜杠策略门禁通过 |

### 8.4 提交记录（续批四）

- `d74ec2767` docs: 同步续批三提交哈希到 rebase 后记录
- `cf7046255` fix: /simple 未知参数不再静默切换精简模式
- `32f37c590` fix: /model default 空默认模型不再抛英文异常
- `ea96f0980` fix: /stats 未知范围不再静默回退今日
- `5055d9f6e` fix: /share 与 /export 不再外泄系统提示词和工具载荷
- `05dd878c0` fix: /advisor 有模型清单时拒绝未知顾问模型
- `988979be1` fix: /plugin 启停未知插件不再写配置并报成功
- `cdd653a59` fix: /skills 未知子命令不再静默回退列表
- `582270151` fix: /diff 未知范围不再静默展示全量差异
- `cd452c63e` fix: /insights 未知模式不再发起 AI 洞察
- `a04eff473` fix: /workflows status 未知 ID 不再伪报 Failed
- `1c9944f16` fix: /agents 可用操作清单补上已实现的 resume-all

### 8.5 未验证路径 / 残余风险

- `/fast` `/voice` `/assistant` 对未知参数仍按设计显示当前状态（Status 模式），未改为报错。
- `/permissions list` 只按 allow/ask/plan 分组；外部配置写入的 bypass/unattended 规则仍不展示。
- `additionalDirectories` 数组持久化仍未实现（`/add-dir --remember` 如实报保存失败）。
- 真实交互式 TTY 的确认/选择弹层未目测，以 bridge_serve NDJSON 与单测等价验证。

## 9. 续批五（模型/推理力度持久化诚实 + hooks 配置链路）

### 9.1 问题清单（81–92）

| # | 问题 | 处理 |
|---|------|------|
| 81 | `/permissions list` 不展示外部写入的 bypass/unattended 规则 | 列表补 `[全部放行]`/`[无人值守]` 分组 |
| 82 | YAML 值以 `{` `[` `#` 等流式指示符开头时未加引号，`{model} {tokens}` 模板被重解析 | `QuoteString` 覆盖流式指示符 |
| 83 | `/add-dir README.md` 报「目录不存在」；`/add-dir <当前目录>` 无意义写入 | 区分文件/目录，拒绝当前目录 |
| 84 | `/debuglog bogus` 静默按「全部」显示 | 未知标志报错并列用法 |
| 85 | `/statusline formatting` 被拆成 `format` + 模板 `ting` | 子命令严格匹配，未知参数报错 |
| 86 | `/resume` 把内部入口标记打印到用户输出 | 改为 Diag 生命周期诊断 |
| 87 | `/worktree list` 因分隔符差异漏标当前工作树 | 归一正反斜杠后比较 |
| 88 | `/model` 持久化失败仍只报「已切换」 | 回执追加「本次生效，但保存设置失败：重启后可能回退」 |
| 89 | `/effort` 持久化失败同样静默 | 与 /model 同一诚实口径，提取统一辅助方法 |
| 90 | hooks 配置把 settings.yml 当 JSON 读，启动 stderr 堆栈、`/hooks add` 直接失败 | 读写走 `ConfigTextFormat`（YAML↔JSON），写回只替换 hooks 子树 |
| 91 | `/effort auto` 在无自定义值时把 `RemoveAsync=false`（键不存在）误判为保存失败 | 删除后回读判定，仅回读仍存在才提示 |
| 92 | `/hooks remove` 对未配置命令无条件报「已移除」 | 先查存在性，未命中报「未找到 Hook」 |

### 9.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 权限分组补全 | /permissions list | ✅ | 注入 mode:3/4 规则后显示 `[全部放行] (1)`、`[无人值守] (1)`（探针后 rules.json 还原为 `[]`） |
| YAML 引号 | /statusline format | ✅ | `/statusline format {model} {tokens}` 落盘为带引号字符串，回读显示模板；hooks stderr 堆栈消失 |
| 路径校验 | /add-dir | ✅ | `/add-dir README.md` → `路径不是目录: README.md`；`/add-dir D:\project\w3` → `当前目录已在工作区中` |
| 调试标志校验 | /debuglog | ✅ | `/debuglog bogus` → `未知参数: bogus。用法: /debuglog [all|mcp|hook|...]`，不再刷全部日志 |
| 状态栏子命令 | /statusline | ✅ | `/statusline formatting` → 用法提示，不再把 `ting` 当模板 |
| 入口标记降噪 | /resume | ✅ | 输出不再含 `[resume] 入口:`，恢复流程正常 |
| 工作树当前标记 | /worktree list | ✅ | 输出 `* D:/project/w3`（git 正斜杠与平台反斜杠混用场景） |
| 持久化诚实 | /model /effort | ✅ | 正常路径实测 `/effort medium` → `推理力度: medium (平衡，标准测试)`，`/effort` 回读一致；失败路径由单测覆盖（mock 配置服务返回 false） |
| effort auto 不误报 | /effort auto | ✅ | 无 effortLevel 键时 `/effort auto` 仅输出 `推理力度: auto (使用模型默认级别)`，无保存失败警告；有旧值时删除后回读仍在才警告 |
| hooks YAML 读写 | /hooks list/add/remove | ✅ | `/hooks list` 无 stderr 堆栈；`add` → `已添加 Hook: 事件=PreToolUse...`；`list` 显示 `[UserSettings] PreToolUse matcher=* → ...`；`remove` 后列表为空；settings.yml 的 `vendor/current/autoFetchModels/searchProviders` 全部保留 |
| hooks 移除存在性 | /hooks remove | ✅ | `remove PreToolUse not-exist-probe` → `未找到 Hook: 事件=PreToolUse, 命令=not-exist-probe`；不存在的命令不再假报已移除 |
| 回归测试 | 本批全部 | ✅ | EffortCommandTest 20/20；HooksCommandTest 16/16；Guard.Hooks.Tests 657/657；YamlJsonBridge 往返用例通过；JoinCode 与 Composition/Guard.Hooks 测试项目增量编译 0 警告 0 错误 |

> 说明：按用户指示，本批收口未再执行 Build-AllDomains 全量构建；以各提交点的增量编译 + 定向测试 + bridge_serve 真机验收为准。

### 9.3 提交记录（续批五）

- `7d1483754` fix: /permissions list 展示 bypass 与 unattended 规则
- `4c8b4a4a7` fix: YAML 字符串以流式指示符开头时强制加引号
- `e53fbc71c` fix: /add-dir 区分文件路径与当前目录
- `36290b5a2` fix: /debuglog 未知标志不再静默显示全部诊断
- `16b3b5782` fix: /statusline 子命令严格匹配 format
- `67ab91a89` fix: /resume 内部入口标记不再打印到用户输出
- `8cfc5b836` fix: /worktree 列表正确标记当前工作树
- `fc9803159` fix: /model 切换回执区分持久化失败
- `6e5210af3` fix: /effort 持久化失败时如实提示重启可能回退
- `0f072315f` fix: hooks 配置读写兼容 YAML settings 并保留其他顶层设置
- `292945a55` fix: /effort auto 删除后回读判定，键本就不存在时不误报保存失败
- `92baa4e7f` fix: /hooks remove 先查存在性，不再对未配置命令假报已移除

### 9.4 未验证路径 / 残余风险

- `/model` 持久化失败只在单测覆盖，真实 mock 供应商下无法稳定制造写盘失败。
- hooks 写回会经 YAML↔JSON 桥整文件重写：语义保留，但注释/空值写法会被规范化（如 `statusline:` → `statusline: null`），用户手写注释可能丢失。
- 真实交互式 TTY 的选择器/确认弹层未目测，仍以 bridge_serve NDJSON 与单测等价验证。
- `/context` `/doctor` 对多余参数不报错（状态展示类命令，按现状保留）。

## 10. 续批六（参数守卫 + 开关持久化）

### 10.1 问题清单（93–104）

| # | 问题 | 处理 |
|---|------|------|
| 93 | `/code-index bogus` 静默触发约 40 秒全量索引 | 无参数命令直接报未知参数 + 用法 |
| 94 | `/review bogus` 退化成「无 PR 号」模板并直接发起 LLM 审查 | 非正整数 PR 号报用法，不再调用模型 |
| 95 | `/security-review bogus` 忽略参数并执行 git 采集 + LLM 审查 | 未知参数先报用法 |
| 96 | `/stickers bogus` 忽略参数并直接打开浏览器 | 未知参数报用法，不产生浏览器副作用 |
| 97 | `/copy cdoe` 退化为复制最新整段回复 | 非 code/c/正整数参数报用法 |
| 98 | `/release-notes [version]` 参数被静默忽略 | 按最近发布过滤指定版本；未命中列出可用版本 |
| 99 | `/ultraplan --steps abc` 静默回退默认 5 步，未知选项被吞 | 严格解析 `--steps` 与未知选项 |
| 100 | `/fast on/off` 只改内存，重启后回退 | 持久化 `fastMode` 并对保存失败如实提示 |
| 101 | `/vim on/off` 只改内存，启动读取的 `editorMode` 永不写入 | 持久化 `editorMode`（vim/default） |
| 102 | `/theme` 持久化失败仍报设置成功 | 保存失败提示「重启后可能回退」 |
| 103 | `/statusline format` 把模板整体转小写后落盘 | 只归一子命令，模板字面文本原样保存 |
| 104 | `/share bogus` 忽略参数并直接生成分享文件 | 未知参数报用法，不落盘 |

### 10.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 昂贵/副作用命令参数守卫 | /code-index /review /security-review /stickers /share | ✅ | `/code-index bogus` → `未知参数: bogus。用法: /code-index`（未触发扫描）；`/review bogus`、`/review 0` → `无效 PR 编号: ...`；`/security-review bogus` → `未知参数: bogus。用法: /security-review`；`/stickers bogus` → `未知参数: bogus。用法: /stickers`；`/share bogus` → `未知参数: bogus。用法: /share`（shares 目录未新增文件） |
| 复制参数守卫 | /copy | ✅ | `/copy cdoe`、`/copy 0` → `未知参数: ... 用法: /copy [N|code]`，不再复制整段回复 |
| 版本过滤 | /release-notes | ✅ | 当前 Hub Mock 无发布数据，真机路径无回归（`暂无发布说明数据`）；过滤与未命中提示由单测覆盖 |
| 选项解析 | /ultraplan | ✅ | `/ultraplan 目标 --steps abc` → `--steps 需要正整数`；`--bogus` → `未知选项: --bogus`；合法路径由单测断言 `maximum 10 steps` |
| fast 持久化 | /fast | ✅ | `/fast on` 后 settings.yml `current.fastMode: true`；`/fast off` 后为 `false`；探针后已还原 |
| vim 持久化 | /vim | ✅ | `/vim on` 后 global.yml `editorMode: vim`；`/vim off` 后 `default`；探针后已还原 |
| theme 持久化诚实 | /theme | ✅ | `/theme light` → 输出浅色模式且 global.yml `theme: light`；失败分支单测覆盖 |
| 模板大小写 | /statusline format | ✅ | `/statusline format M: {Model} {Tokens}` → settings.yml 保存 `"M: {Model} {Tokens}"`（原样大小写） |
| 回归测试 | 本批全部 | ✅ | Composition.Tests 1284/1284；斜杠策略门禁 96 命令/98 参数通过；参考页与 CliArgParser 分派表一致；JoinCode 增量编译 0 警告 0 错误 |

> 说明：按用户指示未再执行 Build-AllDomains 全量构建；以增量编译、Composition 全量测试与 bridge_serve 真机验收为准。

### 10.3 提交记录（续批六）

- `0ae7960ca` fix: /code-index 未知参数不再触发全量索引重建
- `723e309e0` fix: /review 非数字 PR 号不再退化成无参数审查
- `89be2b75c` fix: /security-review 未知参数不再执行 git 采集与 LLM 审查
- `b2dd83763` fix: /stickers 未知参数不再直接打开浏览器
- `7d39a027e` fix: /copy 未知参数不再退化为复制最新回复
- `870cac3d8` fix: /release-notes 指定版本按最近发布过滤并如实提示未命中
- `3d2ffb0f3` fix: /ultraplan 严格校验 --steps 与未知选项
- `afc2661ed` fix: /fast 开关持久化到 fastMode 配置
- `6485c15c7` fix: /vim 开关持久化到 editorMode 全局配置
- `7e9aa78bc` fix: /theme 持久化失败时如实提示重启可能回退
- `1823b08f9` fix: /statusline format 不再把模板整体转小写
- `1a7b6db1a` fix: /share 未知参数不再直接生成分享文件

### 10.4 未验证路径 / 残余风险

- `/release-notes` 的版本过滤与 `/ultraplan` 合法步数路径未在真机命中数据（Hub Mock 无发布数据/模型响应慢），以单测为准。
- 走查产生的 `~/.jcc/shares/share-*.md` 已归档到 `.xxx/`；settings.yml 与 global.yml 均从探针前备份还原。
- 其余无参只读命令（/context、/history、/files、/tools、/usage 等）对多余参数仍按现状忽略，不视为缺陷。

## 11. 续批七（2026-12-12 随机走查，rebase #990 后）

> 本批基于 `origin/main` 的 #990（真实用户走查第六批）rebase。走查中发现的 `/add-dir` 无参静默、`/init` 未知模式落 AI、`/theme` 多余参数三项已被 #990 以等价方案修复（`/theme` 采用「警告多余参数 + 保留首个主题」），本批不再重复提交，冲突处以 main 方案为准。

### 11.1 问题清单（105–113）

| # | 问题 | 处理 |
|---|------|------|
| 105 | `/room model alice x --endpoint` 缺值被当成「未修改」继续提交 | 旗标缺值直接报错，不调用 SetMemberModel |
| 106 | `/sandbox on bogus`、`status extra`、`switch docker bogus` 静默丢弃多余 token | 固定参数子命令拒绝多余参数并给用法 |
| 107 | `/goal --budget abc` 静默变成无限制；`--constraint` 缺值静默忽略 | 选项非法值报错且不启动目标 |
| 108 | `/hooks add PreToolUse 'echo 检查权限'` 把引号写进配置，hook 必然执行失败 | 添加/移除统一剥离外层成对引号 |
| 109 | `/trust remove` 对未信任目录也报「已移除」；`clear` 空清单报「已清除 (0 个)」 | 增删清先查现状再回执 |
| 110 | `/goal --cron abc def ghi jkl mno ...` 漏出英文 `Invalid cron expression` | 存储层校验异常转中文格式提示 |
| 111 | `/vendor` 持久化失败仍报「重启后完全生效」 | 成功回执后追加「保存失败：重启后可能回退」 |
| 112 | `/plugin install` 自动加载列表写盘失败仍报「已添加」 | 按 SetAsync 结果如实回执 |
| 113 | `/logout openai --force` 忽略非法旗标并真的删除凭据 | 多余参数直接拒绝，不触达凭据文件 |

### 11.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 旗标缺值校验 | /room model | ✅ | `/room model alice x --endpoint` → `--endpoint 需要一个 URL`，team 状态未变 |
| 固定参数子命令守卫 | /sandbox | ✅ | `/sandbox on bogus` → `未知参数: bogus（子命令 on 不接受额外参数）`；`status extra`、`switch docker bogus` 同；`on --help` 仍出帮助 |
| 选项错误传播 | /goal budget | ✅ | `/goal --budget abc 目标` → `无效的 --budget 值: abc`；`--budget 0/-5` 同；`--constraint` 缺值 → `--constraint 需要一个值` |
| 引号剥离 | /hooks add/remove | ✅ | `add PreToolUse 'echo 检查权限'` → 配置存 `echo 检查权限`；`list` 显示无引号；`remove 'echo 检查权限'` 命中并移除；settings.yml 已从备份还原 |
| 状态回读 | /trust add/remove/clear | ✅ | `add`（已信任）→ `当前工作区已信任`；`remove` → 已移除；再次 `remove` → `当前工作区未信任`；trusted_folders.json 已还原 |
| cron 异常收敛 | /goal cron | ✅ | `--cron abc def ghi jkl mno 测试目标` → `无效的 Cron 表达式: abc def ghi jkl mno` + 格式提示，不再出现英文异常 |
| 持久化诚实 | /vendor | ✅ | 只读 settings.yml 下 `/vendor deepseek` → 成功回执后输出 `本次生效，但保存设置失败：重启后可能回退`；settings.yml/global.yml 已还原 |
| 持久化诚实 | /plugin install | ✅ | 写盘失败分支单测断言不再输出「已添加到自动加载列表」；真机 `/plugin` 列表回归正常 |
| 凭据安全 | /logout | ✅ | `/logout openai --force` → `未知参数: --force。用法: /logout [provider]`；auth.yml/auth.json MD5 前后一致 |
| 回归测试 | 本批全部 | ✅ | Composition.Tests 1327/1327；斜杠策略门禁 97 命令/100 参数；参考页与 CliArgParser 一致；JoinCode 增量编译 0 警告 0 错误；rebase 后真机冒烟 7 条命令输出符合预期 |

> 说明：按用户指示未执行 Build-AllDomains 全量构建；以增量编译、Composition 全量测试与 bridge_serve 真机验收为准。rebase 后 `/add-dir`、`/theme` 真机输出已切换为 #990 方案（`当前没有额外工作目录` / `多余参数已忽略: extra` + 应用 auto）。

### 11.3 提交记录（续批七，rebase 后）

- `1aa5483e1` fix: /room model 的 --endpoint/--provider 缺值不再静默按未修改处理
- `db093252f` fix: /sandbox 固定参数子命令拒绝多余 token
- `f781fc398` fix: /goal 预算/约束选项非法值报错不启动
- `b5ec0a4db` fix: /hooks 添加/移除时剥离命令外层引号
- `9fb212115` fix: /trust 增删清先查现状再回执
- `0fd6eac16` fix: /goal 非法 cron 表达式给中文格式提示
- `23a677626` fix: /vendor 持久化失败给出回退警告
- `c41a4695d` fix: /plugin install 自动加载列表写盘失败不再报已添加
- `5b1d7974c` fix: /logout 拒绝多余参数避免忽略非法旗标后删凭据

因与 #990 重复而在 rebase 中丢弃：`/add-dir` 无参用法、`/init` 未知模式守卫、`/theme` 多余参数（改用 main 的警告+首 token 语义）。

### 11.4 未验证路径 / 残余风险

- `/plugin install` 需要真实外部插件 exe 才能真机触发自动加载写盘失败，失败分支以单测为准；成功路径 `/plugin` 列表已真机回归。
- `/vendor` 失败分支通过临时只读 settings.yml 真机验证，覆盖「保存失败」路径；正常切换未在本批重复真机执行（避免改用户供应商）。
- `/hooks` 探针写入的临时 Hook 已通过 `/hooks remove` 清理并还原 settings.yml；`/trust`、`/theme` 探针改动的配置均已从备份还原。
- 走查遗留的计划模式状态（目标 `bogus`）已用 `/plan off` 真实退出，避免污染用户环境。

## 12. 续批八（2026-12-12 随机走查，rebase #994 后）

> 本批基于 `origin/main` 的 #994（真实用户走查第八批）rebase。原 `/mcp add/remove` 旗标缺值提交与 #994 等价，rebase 时整体丢弃（以 main 方案与测试为准），其余 11 项保留。

### 12.1 问题清单（114–124）

| # | 问题 | 处理 |
|---|------|------|
| 114 | `/permissions workspace clear` 空清单也回执「已清除」 | 先查现状，空清单如实报「当前没有额外工作目录」 |
| 115 | `/sampling high bogus`、`unset extra` 静默丢弃多余 token | 第三 token 与非 unset 附加参数均报错 |
| 116 | `/mcp list|status extra` 静默忽略多余参数（status 是全局视图） | 固定参数子命令拒绝多余 token 并给用法 |
| 117 | `/privacy-settings telemetryon` 被前缀匹配成 telemetry+on，误开遥测 | 子命令改词边界匹配 |
| 118 | `/falv --continuex` 被当成假定内容；`--continue bogus` 静默按 default 续费 | `--continue` 整词匹配，非法续费方式报「未知续费方式」 |
| 119 | `/add-dir "带空格路径"` 引号留在路径里必然「目录不存在」 | 统一剥离外层成对引号（/permissions workspace add/remove 同步） |
| 120 | `/add-dir <path> --remember` 永远报「保存设置失败」；且保存成功后续会话也读不到 | 数组键直改设置 JSON 树；启动时回灌权限配置与会话工作区 |
| 121 | `/resume my title` 只搜首词 `my`，带空格标题永远匹配不到；且先打印「含非法字符」内部诊断 | 全文作为搜索词；诊断降级到 Diag |
| 122 | `/session delete a b` 静默只删 a；`/session delete --force` 把伪选项当会话 ID | 多余参数与伪选项直接报错，不触达 transcript |
| 123 | `/worktree remove id --forc` 静默按非强制移除；create/status/list 忽略多余 token | 只认 `--force/-f`，未知参数与伪选项报错 |
| 124 | `/plan --force` 把伪选项写成计划目标；`/plan off` 未进入模式时漏出英文内部错误 | 伪选项报错；未进入模式回执「当前不在计划模式」 |
| 125 | `/model opus extra` 静默按首个词切换模型 | 模型 ID 不含空格，多余 token 报错不切换 |

### 12.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 空态回执 | /permissions workspace clear | ✅ | 空清单 → `当前没有额外工作目录`，不再假报已清除；单测断言 Clear 未调用 |
| 参数守卫 | /sampling | ✅ | `unset extra`、三 token 输入 → `未知参数: ...`；单测 18/18 |
| 参数守卫 | /mcp list/status | ✅ | `list extra` / `status extra` → `未知参数: extra。用法: /mcp list|status` |
| 词边界匹配 | /privacy-settings | ✅ | `telemetryon` → `未知子命令: telemetryon`，遥测状态不变 |
| 词边界匹配 | /falv | ✅ | `--continuex` 不再当假定内容；`--continue bogus` → `未知续费方式: bogus` |
| 引号剥离 + JSON 树写入 | /add-dir、/permissions workspace | ✅ | `/add-dir "D:\...\walk dir space" --remember` → `已保存到本地设置`；settings.yml 写入 `current.permissions.additionalDirectories: ["D:\...\walk dir space"]`；新进程 `/add-dir` 列出该目录；settings.yml/trusted_folders.json 已还原 |
| 启动回灌 | 权限配置 + 工作区 | ✅ | `PermissionRulesFileLoader` 热加载单测：写入目录进入 `PermissionConfig.AdditionalDirectories`，删除 settings 段即撤回（7/7 通过） |
| 搜索词完整传递 | /resume | ✅ | 隔离 appdata：`/rename my space title` 后新进程 `/resume my space title` → 命中（多个匹配列表），不再报「含非法字符」；不存在的标题 → `未找到匹配的会话：'does not exist title'` |
| 参数守卫 | /session | ✅ | `list extra` → `未知参数: extra` + 用法；`delete someid extra` 不触达删除；`delete --force` → `未知选项: --force` |
| 参数守卫 | /worktree | ✅ | `create --force` → `未知选项`；`remove agent-1 --forc` → `未知参数: --forc`；`status agent-1 extra` / `list extra` 同；单测 3/3 |
| 伪选项与状态收口 | /plan | ✅ | `/plan --force` → `未知选项: --force` + 用法，`/plan status` 仍为已关闭；`/plan off`（未进入）→ `当前不在计划模式`，不再出现英文 `Not currently in plan mode` |
| 参数守卫 | /model | ✅ | `model-a extra` / `info extra` → `未知参数: extra。用法: /model [model-id|default|info]` |
| 回归测试 | 本批全部 | ✅ | Composition.Tests 1363/1363；Guard 权限热加载 7/7；斜杠策略门禁 97 命令/100 参数；参考页与 CliArgParser 一致；JoinCode 编译 0 警告 0 错误 |

### 12.3 提交记录（续批八，rebase #994 后）

- `f8a437a90` fix: /permissions workspace clear 空清单不再假报清理成功
- `7f574e508` fix: /sampling 拒绝多余与 unset 附加参数
- `0e9b680cf` fix: /mcp list|status 拒绝多余参数
- `726f04ee1` fix: /privacy-settings 子命令改用边界匹配
- `2b03e5701` fix: /falv 选项整词匹配且拒绝未知续费方式
- `16bfa6866` fix: 打通 /add-dir --remember 持久化读写链并支持带空格路径
- `7ccd091ab` fix: /resume 标题搜索保留完整搜索词并移除诊断噪音
- `d3a6f59bc` fix: /session 拒绝多余参数与伪选项
- `89918ebb3` fix: /worktree 拒绝未知参数与伪选项
- `b54e611a7` fix: /plan 拒绝伪选项并将未进入模式时的 off 收口为中文提示
- `ca5f5b51c` fix: /model 拒绝多余参数

rebase 中丢弃：`312756047`（/mcp add/remove 旗标缺值）— #994 已含等价实现与测试。

### 12.4 未验证路径 / 残余风险

- `/add-dir --remember` 的权限生效链路以 `PermissionRuleReloadAndCacheTests` 单测为准（`PermissionConfig.AdditionalDirectories` 写入/撤回）；未构造真实工具调用验证目录内读取被自动放行。
- `/resume` 真机使用隔离 `JCC_APP_DATA_FOLDER`，未触碰用户真实会话；恢复后的消息回放路径未在本批重验（引用既有测试覆盖）。
- `/worktree` 真机只验证参数守卫，未真实创建/移除 worktree（避免改动仓库 worktree 状态）。
- `/plan` 探针使用隔离 appdata；`on/status/open` 成功路径沿用既有行为。
- 探针备份：settings.yml、trusted_folders.json 已从 `.xxx/*.pre-adddir-remember.bak` 还原；隔离 appdata 位于 `.xxx/probe-appdata-resume`。
- 其余无参只读命令（/cost、/usage、/stats 等）对多余参数仍按现状忽略，不视为缺陷。

## 13. 续批九（2026-12-18 随机走查，基于 #1070 后）

### 13.1 问题清单（126–134）

| # | 问题 | 处理 |
|---|------|------|
| 126 | `/login --oauth` 把 `--oauth` 当成供应商名报不支持的提供商；`--oauth2` 等伪旗标也不报错 | 先拆旗标再校验未知旗标/多余位置参数；仅旗标无输入时给交互指引 |
| 127 | `/export "my file.md"` 引号留在文件名里导致写出引号字面文件名 | 文件名参数统一剥离外层成对引号 |
| 128 | `/share` 保存目录硬拼 `UserProfile` + `AppDataFolder`，忽略 `JCC_APP_DATA_FOLDER` 隔离 | 统一走 `AppDataConstants.Paths.JccDirectory` |
| 129 | `/oauth-refresh OpenAI` 大小写未归一匹配不到小写存盘键；`openai extra` 静默忽略多余 token | 供应商名归一为小写；多余参数报错并给用法 |
| 130 | `/memory add x --tags --type User` 把 `--type` 吞成标签值；`--tags ,,,` 接受空标签集 | 下一 token 以 `--` 开头按缺值报错；空标签报错并给格式 |
| 131 | `/analyze` 声明 `ExposeToMcp` 但直接把 JSON 字符串当代码分析 | 改用 `GetNormalizedArgs` 解包 `code` 字段 |
| 132 | `/compact` PTL 回滚后仍用旧历史快照算消息数/Token 并判断空 | 回滚后重取消息列表并重算指标 |
| 133 | `/thinkback abc`/`0`/`2 extra` 静默按 1 条回放 | 非正整数或多 token 报无效参数并给用法，不读存储 |
| 134 | `/plugin install "带空格路径"` 引号留在路径里必然报插件路径不存在 | 剥离外层成对引号后再查找加载；空引号回退用法 |

### 13.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 旗标分离解析 | /login | ✅ | `/login --oauth2` → `未知参数: --oauth2。用法: /login [provider] [--oauth] | /login status`；`/login openai --oauth2` 同；`/login --oauth` 不再报不支持的提供商（进入 openai 登录流程） |
| 引号剥离 | /export | ✅ | 隔离 appdata `/export "a b.md"`（空历史）→ `暂无可导出的对话内容`（不产出垃圾文件）；去引号写文件单测 `Execute_QuotedFilenameWithSpaces_StripsQuotesAndWritesFile` 通过 |
| 保存路径统一 | /share | ✅ | 隔离 appdata `/share`（空历史）→ `暂无对话内容可分享`；路径构造经 `AppDataConstants.Paths.JccDirectory` 单测覆盖 |
| 参数归一 + 拒绝多余参数 | /oauth-refresh | ✅ | `/oauth-refresh openai extra` → `未知参数: extra。用法: /oauth-refresh [provider]`；`/oauth-refresh OpenAI` → `供应商 'openai' 无已存储的 Token`（已归一为小写） |
| 选项值守卫 | /memory add | ✅ | `--tags --type User` → `选项 --tags 缺少取值。用法: /memory add <内容> [--type <类型>] [--tags <标签1,标签2>]`；`--tags ,,,` → `选项 --tags 至少需要一个标签（格式: 标签1,标签2）`；`--type --tags a` → `选项 --type 缺少取值...` |
| MCP 参数解包 | /analyze | ✅ | 单测 `AnalyzeCommandTest`：`{"code":"function test() {}"}` 解包为 `function test() {}`，纯文本原样透传 |
| 回滚后重取历史 | /compact | ✅ | 单测 `Execute_PromptTooLongAfterRewind_RecomputesMetricsFromRefreshedHistory`：3 条回滚到 1 条后输出 `消息: 1 条已摘要`，`GetMessageListAsync` 调用 2 次 |
| 参数守卫 | /thinkback | ✅ | `/thinkback abc` → `无效参数: abc。用法: /thinkback [count]（正整数条数，省略默认 1）`；`0`、`2 extra` 同；`/thinkback 2` → `当前会话暂无思考过程记录` |
| 引号剥离 | /plugin install | ✅ | `/plugin install "C:\no such plugin\tool.exe"` → `插件路径不存在: C:\no such plugin\tool.exe`（引号已剥离）；`/plugin install ""` → `用法: /plugin install <exe-path>`；含空格路径加载单测通过 |
| 生成物刷新 | slash CLI 节点 help.txt | ✅ | `scripts/generate_slash_cli_node.py` 刷新 help.txt（thinkback 参数说明）；`Verify-SlashCommandPolicies.py` → `[OK] 斜杠命令对账通过: 97 个命令 / 100 个参数，help/node/策略与源码一致` |
| 回归测试 | 本批全部 | ✅ | Composition.Tests 1565/1565（含本批新增单测）；`Gen-UserReferenceDocs.py --check` → `[OK] 参考页与源码一致`（97 命令 / 35 CLI 参数 / 156 环境变量）；JoinCode 编译 0 警告 0 错误 |

### 13.3 提交记录（续批九）

- `0a2d63132` fix: /login 旗标与供应商参数分离解析
- `2c2a01f99` fix: /export 带空格文件名剥离外层引号
- `8d17a2482` fix: /share 保存目录统一走 AppDataPaths
- `7b9cbfe83` fix: /oauth-refresh 供应商名归一为小写并拒绝多余参数
- `ee3e8f0c0` fix: /memory add 选项缺值与空标签报错
- `7809063e3` fix: /analyze 经 MCP slash_call 传入 JSON 时解包代码文本
- `b97d9b3a2` fix: /compact PTL 回滚后重取历史重算指标
- `2e5ad9e52` fix: /thinkback 非法条数报错不再静默按 1 条回放
- `28f5be9d2` fix: /plugin install 剥离含空格路径外层引号
- `4d0ecbaa7` chore: 刷新 slash 节点 help 生成物（thinkback 参数说明）

### 13.4 未验证路径 / 残余风险

- `/analyze` 真机桥探针在隔离 appdata 无模型/凭据下 30 秒内未返回（模型调用链路挂起），JSON 解包以单测 `AnalyzeCommandTest` 为准；`/compact` PTL 回滚指标重算依赖 mock `IChatContextManager` 单测，未在真机触发真实 prompt_too_long。
- `/export` 引号剥离的真实写盘路径需要非空对话历史，桥探针隔离会话为空只能验证空历史早退；写盘去引号以单测为准。`/share` 保存路径同理受空历史限制，路径构造经单测与源码走查确认。
- 探针全部使用隔离 `JCC_APP_DATA_FOLDER=D:\project\w3\.xxx\probe-appdata-resume`，未触碰用户真实会话与配置。
- 其余无参只读命令（/cost、/usage、/stats 等）对多余参数仍按现状忽略，不视为缺陷。

## 14. 续批十（2026-12-18 随机走查，基于 #1071 后）

### 14.1 问题清单（135–140）

| # | 问题 | 处理 |
|---|------|------|
| 135 | 模型/网络异常把内部阶段前缀 `[Hub.StreamingChatCompletion]` / `[LLM.StreamingChatCompletion]` 暴露给用户 | 新增 `ChatCommandBase.FormatUserError` 剥离含点号的 ASCII 阶段标签，保留 `[BRN010]`/`[CMP123]` 等业务码；接入 HandleError、SlashCommandRunner、14 处命令直接输出、TUI 查询/启动错误与 Bridge 回合错误 |
| 136 | `-h/--help` 被当成业务参数：`/rename --help` 真把会话改名成 `--help`、`/fork --help` 创建分支、`/btw --help` 调模型超时、`/compact --help` 当自定义指令 | 新增 `IsHelpFlag`，rename/fork/oauth-refresh/btw/analyze/execute/install/compact/model/resume/vendor/add-dir/sampling 先回用法不产生副作用 |
| 137 | `--force`/`-x` 等伪选项被 /rename、/fork、/oauth-refresh 当成名称执行 | 前导 `-` 统一报 `未知选项: ...。用法: ...`，不落盘不调服务 |
| 138 | `/goal --cron`、`/goal -c` 无表达式时报「未知选项: --cron」且提示自相矛盾 | 裸 `--cron`/`-c` 进入 cron 分支，输出 `错误: 定时模式需要指定 Cron 表达式` |
| 139 | `/add-dir --help` 报 `目录不存在: --help` | 帮助旗标回显当前额外目录与 `用法: /add-dir <path> [--remember]` |
| 140 | `/sampling --help` 报 `无效温度: --help` | 帮助旗标输出用法与示例，不再要求 ExecutionSettingsProvider |

### 14.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 用户可见错误清洗 | ChatCommandBase.HandleError / SlashCommandRunner / 命令直接输出 / TUI / Bridge | ✅ | 本地 mock 返回 HTTP 400 后 `/btw 1+1` → `侧边提问失败: HTTP 400: mock invalid key`（无 `[LLM.StreamingChatCompletion]`/`[Hub.StreamingChatCompletion]` 前缀）；`FormatUserError` 单测覆盖去除多层前缀、保留 `[BRN010]`/`[CMP123]`/`[INF001]`/`[APP002]` |
| 帮助旗标守卫 | /rename /fork /oauth-refresh /btw /analyze /execute /install /compact /model /resume /vendor /add-dir /sampling | ✅ | 桥探针：`/rename --help` → `用法: /rename <new-name>`；`/fork --help` → `用法: /fork [name]`；`/btw --help` → 用法三行（不再超时）；`/analyze --help`/`/execute --help`/`/install --help`/`/compact --help`/`/model --help`/`/resume --help`/`/vendor --help`/`/oauth-refresh --help` 均只回用法 |
| 伪选项拒绝 | /rename /fork /oauth-refresh | ✅ | 桥探针：`/rename --force` → `未知选项: --force。用法: /rename <new-name>`；`/fork -x`、`/oauth-refresh --force` 同；单测断言未重命名/未建分支 |
| 定时目标缺表达式 | /goal | ✅ | 桥探针：`/goal --cron` → `错误: 定时模式需要指定 Cron 表达式`；`/goal -c` 同；`ParseGoalArgs` 理论测试补充裸旗标用例 |
| 帮助旗标收口 | /add-dir /sampling | ✅ | 桥探针：`/add-dir --help` → `当前没有额外工作目录` + `用法: /add-dir <path> [--remember]`；`/sampling --help` → `用法: /sampling [温度] [最大Token|unset]` + 示例 |
| 回归测试 | 本批全部 | ✅ | Composition.Tests 1591/1591；`Verify-SlashCommandPolicies.py` → `[OK] 斜杠命令对账通过: 97 个命令 / 100 个参数`；`Gen-UserReferenceDocs.py --check` → `[OK] 参考页与源码一致`；JoinCode 与 NativeTui.Host 编译均 0 警告 0 错误 |

### 14.3 提交记录（续批十）

- `1a89302ef` fix: 命令错误展示剥离内部阶段前缀并保留业务码
- `b847cfa22` fix: TUI 与 Bridge 查询错误同样剥离内部阶段前缀
- `f924e593f` fix: 帮助旗标不再被当作业务参数送给模型或落盘
- `494eb41c8` fix: 补全 cron 缺表达式提示与 add-dir/sampling 帮助旗标

### 14.4 未验证路径 / 残余风险

- 错误前缀清洗的真实桥验证用本地 mock 返回 HTTP 400 覆盖 `/btw` 的 HandleError 路径；`BridgeServeLoop` 回合错误与 TUI `EngineTurnClient` 事件清洗复用同一 `FormatUserError` 函数，经编译验证，未单独驱动 GUI 弹窗复验。
- `/analyze`、`/compact`、`/install` 的帮助旗标仅验证不进入模型/确认流程；其正常业务路径沿用既有单测与既有走查记录。
- 其余读命令（如 `/diag recent extra`、`/hooks test ... extra`）对多余参数仍按现状容忍（matcher 允许空格），本批未改变其契约。
- 探针均使用隔离 `JCC_APP_DATA_FOLDER=D:\project\w3\.xxx\probe-appdata-resume`；本地 mock HTTP 服务仅在探针进程内监听 127.0.0.1 随机端口并随探针退出关闭。

## 15. 续批十一（2026-12-18 状态输出走查，rebase #1073 后）

### 15.1 问题清单（141–143）

| # | 问题 | 处理 |
|---|------|------|
| 141 | `/fast off` 先回执「使用 primary model」再叠一层「当前模型: 未设置」，同一输出两行措辞冲突 | `ToggleCommandBase` 新增 `PrintStatusAfterAction` 钩子；Fast 关闭动作后状态块，on/off 只出单行回执 |
| 142 | `/voice on` 录制中仍提示「使用 /voice on 开始录制」；状态查询在录制中同时给开始与停止两条相反指引 | Voice 关闭动作后状态块；`PrintStatusAsync` 按 `IsRecording` 只提示下一步（录制中只给 `/voice off`） |
| 143 | `/status` 空模型目录时提示「运行 /status 查看密钥状态」，在 /status 面板内自我指涉 | `ModelAvailabilityHint.UnsetModelSuffix` 增加 `includeStatusHint`；/status 面板内改为「运行 /login 配置凭据」 |

### 15.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 动作后状态块钩子 | ToggleCommandBase / FastCommand | ✅ | 桥探针：`/fast on` → 仅 `快速模式需要先设置主模型：/model <model-id>`；`/fast` → 状态块（当前模型: 未设置 + 先设置主模型提示）；`/fast off` → 仅 `快速模式: 已禁用 (使用 primary model)`；`FastCommandTest` 新增单行断言 |
| 语音指引按录制态收敛 | VoiceCommand | ✅ | 桥探针：`/voice on` → 仅 `语音录制已开始，请说话...`；`/voice`（Recording）→ `录制中: 是` + 仅 `使用 /voice off 停止录制并识别`；`/voice off` → 仅 `语音录制已停止`；`VoiceCommandTest` 12/12 |
| 面板内提示去自我指涉 | ModelAvailabilityHint / StatusCommand | ✅ | 桥探针 `/status` → `当前模型:   未设置（该供应商没有可用模型，运行 /login 配置凭据）`，不再出现「运行 /status」；`StatusCommandTest`/`ContextCommandTest`/`ModelCommandTest` 51/51 |
| 回归测试 | 本批全部 | ✅ | Composition.Tests 1593/1593；`Verify-SlashCommandPolicies.py` → `[OK] 斜杠命令对账通过: 97 个命令 / 100 个参数`；`Gen-UserReferenceDocs.py --check` → `[OK] 参考页与源码一致`；JoinCode 全量重建 0 警告 0 错误 |

### 15.3 提交记录（续批十一，rebase #1073 后）

- `f83499ba2` fix: /fast on/off 不再重复输出冲突的状态块
- `356a8b4fd` fix: /voice 录制回执与状态查询不再给出相反指引
- `c50a4a968` fix: /status 未设置模型提示不再叫用户重跑 /status

### 15.4 未验证路径 / 残余风险

- `/assistant on/off` 与 `/proactive on/off` 动作后仍会附带状态块：前者展示下一步开关命令、后者被既有测试显式约定为「执行尾部应回显状态」，本批未改动。
- `/voice` 只验证隔离 appdata 下的状态/提示文案与录制启停回执，未接入真实麦克风验证音频采集。
- 本批工作期间 w3 被自动 rebase 到 #1073（事件订阅 token 化与弱事件移除），提交哈希为 rebase 后版本，已在最新基线上全量重建与复测。

## 16. 续批十二（2026-12-18 CLI 错误与帮助旗标走查，基于 #1076 后）

### 16.1 问题清单（144–151）

| # | 问题 | 处理 |
|---|------|------|
| 144 | CLI 非交互（`-p`/`-c`）异常把 `[Hub.StreamingChatCompletion]` 等内部阶段前缀直接印到终端与 `--json` 错误信封 | `NonInteractiveExecuteStep` 终端/结构化错误与超时路径统一走 `ChatCommandBase.FormatUserError`；错误日志仍保留原始堆栈 |
| 145 | `jcc --resume <不存在>` 终端提示「使用 /history 查看可用会话列表」，与结构化错误里的 `/session list` 不一致（`ExitCodeExtensions` 同样残留 `/history`） | `SessionResumeStep` 与 `ExitCodeExtensions` 统一改为 `/session list` |
| 146 | `/statusline format --help` 把 `--help` 当模板写进配置；`/statusline --help` 报未知参数 | 顶层与 `format` 子命令识别帮助旗标，输出用法与变量清单且不写配置 |
| 147 | `/advisor --help` 在无模型清单时执行 `SetAdvisorModel("--help")` 落盘；有清单时也报「不支持的模型: --help」 | 帮助旗标先于服务/模型校验输出用法，不调用 `SetAdvisorModel` |
| 148 | 空会话时 `/export --help`、`/export --clipbord` 被「暂无可导出的对话内容」早退吞掉，参数错误不可见 | 先校验帮助旗标与未知选项，再读取对话历史；`--help` 输出用法 |
| 149 | `/commit --help` 进入渐进式披露/提交链路；`/commit --amend` 被当成提交消息；slash_call JSON 参数会把 JSON 原文当消息提交 | 顶部识别帮助旗标与伪选项；提交消息改用 `GetNormalizedArgs` 解包 |
| 150 | `/logout --help` 输出「未登录 --help」 | 帮助旗标先回用法，不触碰凭据 |
| 151 | `/profile --help` 输出「未知 Profile: --help」，且服务缺失时先报未初始化 | 参数校验先于服务解析，帮助旗标回用法 |

### 16.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| CLI 错误清洗 | NonInteractiveExecuteStep | ✅ | 隔离 appdata `jcc.exe -c -p hi` → `错误: HTTP 400: 凭据已被上游拒绝：deepseek（环境变量 DEEPSEEK_API_KEY） —— 请更新对应环境变量后重启 jcchub（或结束 Hub 让 jcc 自动拉起）`（无 `[Hub.StreamingChatCompletion]`）；`--json` → `error.message` 同为 `HTTP 400: 凭据已被上游拒绝：…`，`hint` 仍指向详细日志 |
| 会话恢复提示统一 | SessionResumeStep / ExitCodeExtensions | ✅ | `jcc.exe --resume no-such-session -p hi` → `错误: 未找到会话 'no-such-session'` + `使用 /session list 查看可用会话列表`；`--json --resume …` → `hint: 在 jcc 交互界面输入 /session list 查看可恢复会话`；`CliOutputEnvelopeTests` 34/34 通过（含 hint 断言） |
| 状态栏帮助旗标 | StatuslineCommand | ✅ | 桥探针：`/statusline --help` → `用法: /statusline [on|off|format]` + 子命令/变量说明；`/statusline format --help` → `用法: /statusline format <template>` + 变量清单；单测断言 `SetAsync` 从未调用 |
| 顾问帮助旗标 | AdvisorCommand | ✅ | 桥探针：`/advisor --help` → `用法: /advisor [model|off]` + 模型/关闭说明；单测断言 `SetAdvisorModel` 从未调用 |
| 导出参数先校验 | ExportCommand | ✅ | 桥探针：空会话 `/export --help` → `用法: /export [filename|--clipboard]` + 示例；`/export --clipbord` → `未知选项: --clipbord` + 用法；单测断言历史读取不调用、未知选项不被空内容提示吞掉 |
| 提交帮助与伪选项 | CommitCommand | ✅ | 桥探针：`/commit --help` → `用法: /commit [message]` + 示例；`/commit --amend` → `未知选项: --amend。用法: /commit [message]`；单测断言 git 命令从未执行；JSON 参数提交单测断言实际执行 `commit -m "fix: json message"` |
| 登出/配置档帮助旗标 | LogoutCommand / ProfileCommand | ✅ | 桥探针：`/logout --help` → `用法: /logout [provider]` + 说明（不再出现 `未登录 --help`）；`/profile --help` → `用法: /profile [名称|list]` + 说明（不再出现 `未知 Profile: --help`）；单测断言凭据文件保持、服务缺失也能回用法 |
| 回归测试 | 本批全部 | ✅ | Composition.Tests 1603/1603；`Verify-SlashCommandPolicies.py` → `[OK] 斜杠命令对账通过: 97 个命令 / 100 个参数`；`Gen-UserReferenceDocs.py --check` → `[OK] 参考页与源码一致`；JoinCode 全量重建 0 警告 0 错误 |

### 16.3 提交记录（续批十二）

- `43121ccd3` fix: CLI 非交互错误去除内部阶段前缀并修正会话恢复提示
- `765b96524` fix: 帮助旗标不再被当成模板或模型落盘并拒绝伪选项

### 16.4 未验证路径 / 残余风险

- 真机 `-c -p hi` 探针曾自动拉起本机 jcchub（使用隔离 appdata，但 Hub 仍读到宿主环境变量里的 DEEPSEEK_API_KEY）；该探针进程随后枚举 PID 并终止，避免污染 `StatusCommandTest` 的 Hub 健康探测。首次全量 Composition.Tests 因该遗留 Hub 报 1 例失败，终止后 1603/1603 通过。
- `/statusline format --help` 落盘防护以单测 `SetAsync` 未调用为准；桥探针仅验证输出，未比对隔离 appdata 中既有（此前探针写入的）settings 内容。
- 其余命令（如 `/session --help`、`/debug-log` 等）对未知 `--help` 仍按「未知操作/未知参数 + 支持清单」处理；本批只修「会落盘、会触发业务链路或与错误语义冲突」的命令。
- 探针均使用隔离 `JCC_APP_DATA_FOLDER=D:\project\w3\.xxx\probe-appdata-resume`，未触碰用户真实会话与配置。

## 17. 续批十三（2026-12-18 记忆子系统走查，基于 #1078 后）

### 17.1 问题清单（152–154）

| # | 问题 | 处理 |
|---|------|------|
| 152 | 新进程 `/memory list` 能看到磁盘记忆，但 `/memory stats`、`/memory health` 报“总记忆数 0”，且 `/memory add` 会用空内存表覆盖磁盘聚合快照导致旧记忆从快照消失 | `MemoryStore.InitializeAsync` 改为首次访问惰性加载一次（`Lazy<Task>` + 可取消等待）；`MemoryManagementService` 的统计、扫描、健康、增删改查、归档/恢复、历史检索与日志接口统一先 `await InitializeAsync` |
| 153 | `/memory search no-such-keyword-xyz` 返回全部记忆（相关度 0.5/0.4）：无关键词/标签/标题命中时仍把老化分（默认下限 0.1）按 50% 混入总分，正分通过过滤 | `MemoryRelevanceSelector.ScoreMemory` 在语义分清零时直接返回 0，不再让老化分下限兜底；既有 boost 单测补齐命中基线，新增真实 `MemoryAgeCalculator` 无匹配返回空的回归测试 |
| 154 | `/memory search 持久化` 搜不到内容含“批十三持久化验证”的记忆（仅按空白分词求交集）；结果尾部“共找到 2 条相关记忆”实际打印的是候选总数，展示只有 1 条 | 查询词含 CJK 时改用内容/标题子串包含判定；结果计数改用 `RelevantMemories.Count`；补充中文子串与计数断言单测 |

### 17.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 记忆快照启动加载 | MemoryStore.InitializeAsync / MemoryManagementService | ✅ | 桥探针新进程：`/memory list` 2 条 → `/memory stats` `总记忆数：2` / `平均健康分：50.0` → `/memory health` `总记忆数：2` / `健康度：50.0/100`；新进程再次 `/memory list` 旧记忆 + 新记忆共 2 条（快照未覆盖），`memories.json` 条目 `['探索测试内容', '批十三持久化验证']` |
| 无匹配不再返回记忆 | MemoryRelevanceSelector.ScoreMemory | ✅ | 桥探针：`/memory search no-such-keyword-xyz` → `未找到相关记忆`；`/memory search 持久化` → `[87ddf38a67ae48bd] [User]   相关度：0.7`、`匹配原因：内容匹配`、`共找到 1 条相关记忆`；`/memory search probe` → `匹配原因：标签匹配`、`共找到 1 条相关记忆` |
| 回归测试 | 本批全部 | ✅ | `Vault.Memdir.Tests` 496/496；`Composition.Tests` 1604/1604；`Verify-SlashCommandPolicies.py` → `[OK] 斜杠命令对账通过: 97 个命令 / 100 个参数`；`Gen-UserReferenceDocs.py --check` → `[OK] 参考页与源码一致`；JoinCode 编译 0 警告 0 错误 |

### 17.3 提交记录（续批十三）

- `9c8a7869c` fix: 记忆统计与健康检查首次访问加载磁盘快照
- `3539ab809` fix: 记忆搜索排除无关项并支持中文关键词

### 17.4 未验证路径 / 残余风险

- `/memory health` 平均健康分 50.0 与行内健康分 50 为四舍五入显示差异；健康分随记忆年龄变化，单测 fixture 通过 `accessCount` 提升到 50 阈值以上验证 `HealthyMemories == 1`。
- `/stats`（默认 today）仍按 CostTracker 用量记录统计“会话数: 0”，`/stats --7d` 与 `/insights stats` 经会话文件扫描为 1；两者数据源口径不同（用量记录 vs 会话文件），本批未改动。
- 探针使用隔离 `JCC_APP_DATA_FOLDER=D:\project\w3\.xxx\probe-appdata-resume`，未触碰用户真实会话与配置。

## 18. 续批十四（2026-12-18 帮助旗标补漏，基于 #1080 后）

### 18.1 问题清单（155–156）

| # | 问题 | 处理 |
|---|------|------|
| 155 | `/tag add --help` 真的把 `--help` 当标签写入当前会话，`/tag remove --help` 也按标签名处理；`/tag --help` 报「未知操作: --help」；`/tag add --bogus` 同样按标签名落库 | `TagCommand` 顶级与 add/remove 识别帮助旗标输出用法与子命令，add/remove 拒绝前导 `-` 选项且不触碰服务；增删分支抽为 `HandleTagMutationAsync` 以满足新 NASA 60 行上限 |
| 156 | `/memory --help` 报「未知操作: --help」，`/memory search --help` 把 `--help` 当真关键词执行搜索 | `MemoryCommand` 顶级帮助旗标输出用法与子命令；`SearchMemoryAsync` 识别 `--help`/`-h` 输出 search 用法且不调用扫描服务；选项解析抽为 `TryParseSearchOptions` 保持单函数行数上限 |

### 18.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 标签帮助旗标与伪选项拒绝 | TagCommand | ✅ | 桥探针：`/tag --help`、`/tag add --help`、`/tag remove --help` → `用法: /tag [add|remove|list] [tag_name]` + 子命令行；`/tag add --bogus` → `未知选项: --bogus。用法: /tag add <tag_name>`；`/tag list` 保持 `(暂无标签)`（未把 `--help` 写入），随后 `/tag add batch14-ok` → `已添加标签: batch14-ok`，`/tag list` 显示 `#batch14-ok`，`/tag remove batch14-ok` → `已移除标签: batch14-ok`，再 `/tag list` 回到 `(暂无标签)` |
| 记忆帮助旗标 | MemoryCommand | ✅ | 桥探针：`/memory --help` → `用法: /memory [list|search|add|edit|open|db|stats|health|cleanup]` + 子命令行；`/memory search --help` → `用法: /memory search <关键词> [--type <类型>]` + 示例；原有 `/memory search 持久化` 仍命中 1 条（相关度 0.7，内容匹配），`no-such-keyword-xyz` 仍为未找到 |
| 回归测试 | 本批全部 | ✅ | `Composition.Tests` 1612/1612；`Verify-SlashCommandPolicies.py` → `[OK] 斜杠命令对账通过: 97 个命令 / 100 个参数`；`Gen-UserReferenceDocs.py --check` → `[OK] 参考页与源码一致`；JoinCode Debug 编译 0 警告 0 错误 |

### 18.3 提交记录（续批十四）

- `36a0f0830` fix: /tag 与 /memory 帮助旗标不再落盘或触发搜索

### 18.4 未验证路径 / 残余风险

- `/skills info --help`、`/agents info --help`、`/workflows run --help`、`/session --help`、`/tasks --help`、`/stats --help` 等只读或纯参数错误命令仍按「未知操作/未找到 + 支持清单」呈现，不产生副作用；本批优先修复会写入标签或触发业务搜索的路径，其余可后续统一收口。
- 上游 #1079 新增 NASA Power of Ten 规则 4（单函数 ≤60 行），本批新增/改动的 `TagCommand` 与 `MemoryCommand` 同步拆分辅助函数后编译通过。
- 探针使用隔离 `JCC_APP_DATA_FOLDER=D:\project\w3\.xxx\probe-appdata-resume`，未触碰用户真实会话与配置。

## 19. 续批十五（2026-12-18 会调模型的帮助旗标补漏，基于 #1081 后）

### 19.1 问题清单（157–158）

| # | 问题 | 处理 |
|---|------|------|
| 157 | `/generate --help` / `/generate -h` 被当作代码描述进入 `CodeService.GenerateCodeAsync` 触发模型调用（无凭据时打印「正在生成代码...」再报未生成） | `GenerateCommand` 入口识别帮助旗标输出用法与示例，不进入生成链路 |
| 158 | `/ask --help`（及别名 `/?? --help`）被当作需求描述，交互/非交互宿主输出「需求澄清模式 / AI 分析中」并向模型发起澄清请求 | `AskClarifyCommand` 在分流前识别帮助旗标输出用法、示例与宿主行为说明，不调用 ChatService |

### 19.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 代码生成帮助旗标 | GenerateCommand | ✅ | 桥探针：`/generate --help`、`/generate -h` → `用法: /generate <描述>` + `示例: /generate 创建一个 Hello World 程序`，无「正在生成代码...」与模型兜底文案 |
| 需求澄清帮助旗标 | AskClarifyCommand | ✅ | 桥探针：`/ask --help`、`/?? --help` → `用法: /ask [需求描述]` + 示例 + 宿主说明，无「需求澄清模式 / AI 分析中」，不发起模型请求 |
| 回归测试 | 本批全部 | ✅ | `HelpFlagCommandTests` 将 generate/ask 纳入统一帮助旗标无副作用表；`Composition.Tests` 1614/1614；`Verify-SlashCommandPolicies.py` → `[OK] 斜杠命令对账通过: 97 个命令 / 100 个参数`；`Gen-UserReferenceDocs.py --check` → `[OK] 参考页与源码一致`；JoinCode Debug 编译 0 警告 0 错误 |

### 19.3 提交记录（续批十五）

- `9b7d55bcb` fix: /generate 与 /ask 帮助旗标不再触发模型调用

### 19.4 未验证路径 / 残余风险

- `/ultraplan --help` 返回 `未知选项: --help。用法: /ultraplan <goal> [--steps N] [--execute]`（未触发模型调用）；`/review --help` 返回 `无效 PR 编号` 用法提示；`/security-review --help` 返回 `未知参数` 用法提示，均未改动。
- `/generate` 与 `/ask` 的正常业务路径沿用既有实现与单测覆盖；本批只拦截帮助旗标入口。
- 探针使用隔离 `JCC_APP_DATA_FOLDER=D:\project\w3\.xxx\probe-appdata-resume`，未触碰用户真实会话与配置。

## 20. 续批十六（2026-12-18 引号处理与持久化快照，基于 #1081 后）

### 20.1 问题清单（159–161）

| # | 问题 | 处理 |
|---|------|------|
| 159 | shell 风格外层引号被当成字面内容：`/tag add "quoted tag"` 标签名带引号、`/config set theme "dark"` 校验失败、`/memory search "持久化"` 查不到、`/fork "带 空格 分支"` 标题带引号 | Tag/Config/Tasks/Memory/Fork 在拼接/取值后统一 `ChatCommandBase.Unquote`；Memory 的 `--type`/`--tags` 与 Tasks 的优先级/状态选项同步剥离引号 |
| 160 | `/tasks update 1 --title "新的 标题"` 只吃 `--title` 后第一个词，后续词被当未知参数（`--title` 本来就支持带空格标题的意图被破坏） | `TryParseUpdateOptions` 的 `--title` 消费到下一个 `--` 选项前的全部词，拼接并去外层引号；`create` 的 `--assignee` 同样去引号 |
| 161 | 会话标签与思考记录跨进程丢失：新进程 `/tag list` 看不到上次标签（`SessionTagService.LoadAsync` 从未被调用），`/tag add` 用空内存表覆盖 `session_tags.json`；`ThinkingStore` 同理首次 `StoreAsync` 覆盖 `thinking_store.json` 旧会话 | `SessionTagService` 增加惰性单次 `InitializeAsync`（接口补齐），`TagCommand` 使用前 await；`ThinkingStore` 的 `StoreAsync`/`GetRecentAsync`/`GetLatestAsync`/`ClearAsync` 入口 await 惰性快照加载，补跨实例回归测试 |

### 20.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 引号剥离 | Tag / Config / Tasks / Memory / Fork | ✅ | 桥探针：`/tag add "quoted tag"` → `已添加标签: quoted tag`，列表 `#quoted tag`，remove 后为空；`/config set theme "dark"` → `已设置: theme = dark`；`/tasks create "quoted task"` → `标题: quoted task`；`/memory search "持久化"` → 命中 1 条（`=== 搜索记忆：'持久化' ===`，相关度 0.7） |
| 任务更新多词标题 | TasksCommand.TryParseUpdateOptions | ✅ | 单测 `Update_QuotedMultiWordTitle_ConsumesAllWordsAndStripsQuotes` 断言 `UpdateTaskRequest.Title == "新的 标题"` 且 `--status in_progress` 仍生效；`Create_QuotedMultiWordTitle_StripsOuterQuotes` 断言创建标题 `带 空格 标题` |
| 标签/思考快照启动加载 | SessionTagService / TagCommand / ThinkingStore | ✅ | 两进程桥探针（隔离 appdata）：进程1 `/tag add persisted-tag` → `/tag list` 显示 `#persisted-tag`，磁盘 `session_tags.json` 有 `20261217-2204-w3-w3-parent-2: ["persisted-tag"]`；进程2 `/tag list` 仍显示 `#persisted-tag`，`/tag add second-tag` 后两条并存，remove `persisted-tag` 后仅剩 `#second-tag`；`Vault.Other.Tests` 新增 `FreshService_InitializeLoadsPersistedTags_AndDoesNotOverwriteOtherSessions` 与 `FreshStore_LoadsPersistedEntry_AndAppendKeepsOtherSessions` 通过 |
| 回归测试 | 本批全部 | ✅ | `Composition.Tests` 1621/1621；`Vault.Other.Tests` 405/405；全仓编译 `Build-AllDomains.ps1` → `通过：239 个项目`；`Verify-SlashCommandPolicies.py` → `[OK] 斜杠命令对账通过: 97 个命令 / 100 个参数`；`Gen-UserReferenceDocs.py --check` → `[OK] 参考页与源码一致`；JoinCode Debug 编译 0 警告 0 错误 |

### 20.3 提交记录（续批十五 + 十六，累积待发 PR）

- `9b7d55bcb` fix: /generate 与 /ask 帮助旗标不再触发模型调用
- `96a3ad2a0` docs: 记录续批十五帮助旗标阻止模型调用与验收
- `0a4f4a26b` fix: 斜杠命令参数剥离 shell 风格外层引号
- `27906e2` fix: 会话标签与思考存储首次访问加载持久化快照

### 20.4 未验证路径 / 残余风险

- `ThinkingStore` 的跨实例回归以 `Vault.Other.Tests` 共享 `InMemoryFileOperationService` 验证；真机未触发真实模型扩展思考写入，仅验证编译与桥探针构建可用。
- `/tasks create` 写入 `ITaskService`（`~/.jcc/tasks/`），`/tasks todo` 读 `ITodoService`（`todos.json`），两者数据源不同导致新建任务不在 todo 列表出现；属存量双服务架构问题，未在本批合并。
- `/statusline format` 模板引号未纳入本批；探针均使用隔离 `JCC_APP_DATA_FOLDER`（`probe-appdata-resume` / 新建 `probe-appdata-tags17`），未触碰用户真实配置。

## 21. 续批十八至二十（2026-12-18 结构化错误、参数解包与帮助旗标收口，基于 #1083 后）

### 21.1 问题清单（162–169）

| # | 问题 | 处理 |
|---|------|------|
| 162 | `--json` / `--format json` / `--format ndjson` 下参数解析失败（未知选项、缺值）仍写人类文本到 stderr，与结构化输出契约冲突 | `Program.ReportArgParseError(args, message)` 提升为 internal 并按原始参数识别输出模式：JSON 输出 `CliOutputEnvelope.Fail(ArgParseError)` 到 stdout，NDJSON 输出 `SdkResultMessage` 错误事件，退出码 3；`ApplicationBuilder.ParseArgs` 失败分支与密钥告警分支统一走该入口 |
| 163 | `/statusline format "{model} | {tokens}"` 把 shell 外层引号写进配置，`/statusline` 显示带引号模板 | `StatuslineCommand` 的 format 取值经 `ChatCommandBase.Unquote` 剥离外层引号后保存 |
| 164 | `/generate` 经 slash_call/MCP 传入 JSON 参数时把整段 JSON 当代码描述送模型；带引号描述保留字面引号 | `GenerateCommand` 以 `Unquote(GetNormalizedArgs(context))` 作为唯一描述来源，帮助/空参/生成链路共用 |
| 165 | `/ask` 经 slash_call 传入 JSON 参数时把 JSON 原文作为需求摘要/澄清要求；带引号需求保留引号 | `AskClarifyCommand` 先解包并去外层引号再分流帮助、无交互 headless 与交互多轮澄清 |
| 166 | `/execute` 直接使用 `context.Arguments` 原文（JSON 参数被交给 C# 编译器、外层引号成为编译错误）；`/analyze`、`/compact`、`/btw` 解包 JSON 但未剥离引号 | 四命令统一 `ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context))` 并在帮助、空参、执行入口共用 |
| 167 | `/switch --help` 报服务未初始化或按代理名查找；`/agents --help` 报未知操作、`/agents info --help` 报未找到代理；`/skills --help` 报未知操作、`/skills info --help` 报未知技能；`/tasks --help` 报未知操作、`create --help` 报未知选项、`update --help` 只打印红字用法 | 四命令入口补齐帮助旗标与子命令用法提示；`/switch` 参数解包去引号并在服务检查前处理帮助；`/skills info` 与 `/tasks create/update` 帮助分支不触碰提供者或任务服务 |
| 168 | `/stats --help` 报未知统计范围；`/session --help` 报未知操作、`resume/delete --help` 报未知选项；`/help --help` 走命令名查找或关键词搜索 | 三命令帮助旗标在业务分发或注册表查询前返回用法与范围/子命令说明；`/help --help` 不再依赖命令注册表 |
| 169 | `/workflows --help` 报未知操作、`run/status --help` 走执行器或插件查找；`/plugin --help` 报未知操作，`install/enable/disable/uninstall --help` 被当作路径或插件名校验 | Workflows 与 Plugin 顶层及子命令帮助旗标统一输出用法，Plugin 子命令目标同步去外层引号，且不访问插件管理器、执行器或文件系统 |

### 21.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 结构化参数解析错误 | Program / ApplicationBuilder | ✅ | CLI 探针：`--does-not-exist --json` rc=3 stdout `{"ok":false,"error":{"code":"ARG_PARSE_ERROR","message":"未知选项: --does-not-exist","hint":"使用 --help 查看可用选项","retryable":false},"schema_version":"1"}`；`--json --model` rc=3 stdout `{"ok":false,"error":{"code":"ARG_PARSE_ERROR","message":"--model 需要一个值","hint":"使用 --help 查看可用选项","retryable":false},"schema_version":"1"}`；`--quiet --does-not-exist` 保持 stderr 人类文本；`CliArgParseErrorOutputTests` 3 用例通过，`Host.Tests` 1590/1590 |
| 状态栏与模型命令参数解包 | Statusline / Generate / AskClarify / Execute / Analyze / Compact / Btw | ✅ | 桥探针：`/statusline format "{model} | {tokens}"` → `状态栏格式: {model} | {tokens}`，`/statusline` 显示 `格式: {model} | {tokens}`；`/generate --help` → 用法与示例；`/execute "System.Console.WriteLine(1+1);"` → `执行结果: [输出] 2`；`/execute {"code":"System.Console.WriteLine(3);"}` → `执行结果: [输出] 3`；`/execute --help`、`/analyze --help`、`/compact --help`、`/btw --help` 均返回用法；对应单测通过 |
| 帮助旗标收口第一批 | Switch / Agents / Skills / Tasks | ✅ | 桥探针：`/switch --help` → `用法: /switch [agentName|all]`；`/agents --help` → `用法: /agents [list|info <name>|resume-all]` + `可用操作：list, info, resume-all`；`/agents info --help` → `用法: /agents info <name>`；`/skills --help` / `/skills info --help` → 各自用法；`/tasks --help` / `create --help` / `update --help` → 用法与示例，无未知操作/未知选项 |
| 帮助旗标收口第二批 | Stats / Session / Help / Workflows / Plugin | ✅ | 桥探针：`/stats --help` → 用法与范围清单；`/session --help` / `resume --help` / `delete --help` → 各自用法；`/help --help` → 用法与示例；`/workflows --help` / `run --help` / `status --help` → 用法；`/plugin --help` / `install --help` / `enable --help` → 用法；`HelpFlagCommandTests` 表驱动覆盖新增命令 |
| 回归测试 | 本批全部 | ✅ | `Composition.Tests` 1644/1644；`Host.Tests` 1590/1590；`Verify-SlashCommandPolicies.py` → `[OK] 斜杠命令对账通过: 97 个命令 / 100 个参数，help/node/策略与源码一致`；`Gen-UserReferenceDocs.py --check` → `[OK] 参考页与源码一致`；JoinCode Debug 编译 0 警告 0 错误 |

### 21.3 提交记录（续批十八至二十，累积待发 PR）

- `6952ba0dc` fix: --json 下参数解析错误输出结构化错误信封
- `c9a3ac7a6` fix: /statusline format 与 /generate 剥离引号并解包 JSON 参数
- `5184376cd` fix: /ask 解包 JSON 参数并剥离外层引号
- `6051f3b6a` fix: /execute 等模型命令解包 JSON 与外层引号
- `0b00ddcab` fix: /switch /agents /skills /tasks 帮助旗标输出用法而非业务错误
- `ca1b8cf3f` fix: /stats /session /help /workflows /plugin 帮助旗标统一输出用法

### 21.4 未验证路径 / 残余风险

- `/tasks create` 写入 `ITaskService`（`~/.jcc/tasks/`），`/tasks todo` 读 `ITodoService`（`todos.json`），新建任务不在 todo 列表出现；属存量双服务架构问题，未在本批合并。
- `/stats` 默认 today 与 `--7d` / `/insights stats` 数据源不一致（CostTracker 用量与 InsightSessionScanner 会话扫描），今日会话数可能显示 0；属存量数据源问题，未在本批修改。
- `/ultraplan --help` 仍返回 `未知选项: --help` 附带用法（不触发模型调用），其余未列入本批的只读命令仍按既有错误提示呈现。
- 探针均使用隔离 `JCC_APP_DATA_FOLDER`（`probe-appdata-codecmds` / `probe-appdata-batch19` / `probe-appdata-batch20` 等），未触碰用户真实配置；探针间接拉起的 `jcchub.exe`（PID 4160）已结束。

## 22. 续批二十一（2026-12-18 帮助旗标全覆盖与开关/配置引号收口，待发 PR）

### 22.1 问题清单（170–177）

| # | 问题 | 处理 |
|---|------|------|
| 170 | `/plan` `/review` `/security-review` `/goal` `/ultraplan` `/login` `/permissions` `/exit` `/env` `/review` `/trust` `/upgrade` `/reset-config` `/init` `/doctor` 等帮助旗标会被当作业务参数，`/clear` `/version` `/context` `/usage` `/history` `/files` `/summary` `/status` 等零参数命令报未知参数；`/feedback "含空格 反馈"` 把引号写入正文 | 前批三提交补齐帮助旗标与自由文本去引号；`RejectUnexpectedArguments` 对 `--help`/`-h` 输出用法；`/insights` `/thinkback` 同步收口 |
| 171 | `/vim` `/fast` `/brief` `/simple` `/voice` `/assistant` `/proactive` 由 `ToggleCommandBase` 处理参数，`--help` 被当未知动作（虽不切换但先报未知参数），带引号 `"on"` 不生效 | `ToggleCommandBase.ExecuteAsync` 统一先识别帮助旗标输出 `用法: {Usage}` 并返回；参数统一 `Unquote` 后再解析开关 |
| 172 | `/config --help` 报「未知操作: --help」，`/config list --help` 报未知参数；`/config get "theme"` 与 `remove "theme"` 保留引号导致查不到键 | `ConfigCommand` 顶层与 list/get/set/remove 子命令识别帮助旗标并回用法，不读取/写入配置；get/remove 键名同步 `Unquote` |
| 173 | `/theme --help` 被当作未知主题进入交互式主题选择器；`/rewind --help` `/release-notes --help` `/privacy-settings --help` `/copy --help` `/tools --help` 报未知参数或把 `--help` 当关键词过滤；`/bridge-kick --help` 可能触发断开 Bridge 连接；`/install-github-app --help` 进入 gh 检查与安装向导 | 各命令入口先识别帮助旗标输出用法；`/theme` `/rewind` `/privacy-settings` `/release-notes` `/copy` `/tools` 同步去外层引号；`/install-github-app` 走 `RejectUnexpectedArguments` |
| 174 | `/heapdump` `/buddy` `/share` `/stickers` `/desktop` `/peers` `/code-index` `/extra-usage` 的帮助旗标报未知参数或直接执行业务 | 无参命令改用 `RejectUnexpectedArguments`（`/heapdump` 保留既有「忽略其他参数」契约，仅识别帮助旗标）输出统一用法 |
| 175 | `/mcp` `/hooks` `/worktree` `/diff` `/bridge` `/chrome` `/mobile` `/ide` `/room` `/diag` `/debuglog` `/rate-limit-options` 的帮助旗标报未知操作/未知参数/进入服务检查或交互流程；多个子命令入口（如 `/mcp remove --help`）会访问配置存储或连接服务 | 各命令在服务/存储/IO 访问前识别顶层帮助旗标输出用法；`/mcp` add/remove/reconnect/enable/disable 与 `/hooks list` 子命令帮助同样短路；子命令词与 `/bridge` `/chrome` `/mobile` `/ide` `/room` 参数去外层引号 |
| 176 | 帮助旗标覆盖不完整，无法保证后续新增命令延续同一体验 | `HelpFlagCommandTests` 表驱动扩展至 84 个命令，统一断言 `--help` 返回用法且不出现「失败:」；`Verify-SlashCommandPolicies.py` 97 命令对账通过 |
| 177 | `/mcp add --help` 走红色缺参错误样式，`/hooks add/remove/test --help` 走缺参提示或直接进入测试输出，`/worktree list/status/create/remove/cleanup --help` 报红色未知参数/未知选项 | `/mcp` 与 `/hooks` 子命令在缺参检查前识别帮助旗标并输出普通用法与示例；`/worktree` 新增 `WriteSubCommandHelp` 按子命令回用法，全部无配置/服务访问 |

### 22.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 开关命令统一帮助与去引号 | ToggleCommandBase / Assistant / Fast / Brief / Proactive / Vim / Simple / Voice | ✅ | 桥探针（隔离 `probe-appdata-batch23`）：`/vim --help` → `用法: /vim [on|off]`；`/fast --help` → `用法: /fast [on|off]`；`/brief --help` → `用法: /brief [on|off]`；`/assistant --help` → `用法: /assistant [on|off|status]`；`/proactive --help` → `用法: /proactive [on|off|pause|resume|status]`；`/voice --help` → `用法: /voice [on|off|status]`；`/simple --help` → `用法: /simple`；正常 `/fast` 仍输出 `快速模式: 已禁用 (当前模型: 未设置)`，`/vim status` 仍输出 `编辑模式: Normal (标准 readline 键绑定)` |
| 配置与主题帮助/引号 | ConfigCommand / ThemeCommand | ✅ | 桥探针：`/config --help` → `用法: /config [list|get|set|remove] [key] [value]` + 子命令/示例；`/config list --help` → `用法: /config list`；`/config get --help` → `用法: /config get <key>`；`/config set theme "light"` → `已设置: theme = light`；`/config get "theme"` → `theme = light`；`/theme "light"` → `主题已设置为：浅色模式`；`/theme --help` → 用法 + 可选主题列表，不进入选择器 |
| 自由文本/查询命令帮助与引号 | Rewind / PrivacySettings / ReleaseNotes / Copy / Tools / BridgeKick / InstallGitHubApp | ✅ | 桥探针：`/rewind --help` → `用法: /rewind [last|<n>|all]` + 三行目标说明；`/privacy-settings --help` `/release-notes --help` `/copy --help` `/tools --help` `/bridge-kick --help` `/install-github-app --help` 均首行输出各自 `用法:`；`/copy "code"` 正常进入复制流程并输出 `没有可复制的 AI 消息` |
| 无参命令统一帮助 | Heapdump / Buddy / Share / Stickers / Desktop / Peers / CodeIndex / ExtraUsage | ✅ | 桥探针：`/heapdump --help` `/buddy --help` `/share --help` `/stickers --help` `/desktop --help` `/peers --help` `/code-index --help` `/extra-usage --help` 均输出 `用法: /<name>`；`/extra-usage` 正常输出 `额外用量:` 与今日/累计统计；`HeapdumpCommandTest.Execute_IgnoresArguments_AlwaysRendersDiagnostics` 保持通过 |
| 子命令/服务命令帮助 | Mcp / Hooks / Worktree / Diff / Bridge / Chrome / Mobile / Ide / Room / Diag / DebugLog / RateLimit | ✅ | 桥探针：`/mcp --help` `/hooks --help` `/worktree --help` `/diff --help` `/bridge --help` `/chrome --help` `/mobile --help` `/ide --help` `/room --help`（输出用法 + 聊天室帮助）`/diag --help` `/debuglog --help` `/rate-limit-options --help` 均首行输出 `用法:`；`/mcp remove --help` → `用法: /mcp ...` + `示例: /mcp remove myserver -s project`；`/mcp add --help` `/mcp reconnect --help` `/mcp enable --help` `/hooks list --help` 均回用法不触达配置/服务；`/diff files` 仍正常输出 `=== 变更文件 ===` |
| 子命令帮助收口 | Mcp / Hooks / Worktree 子命令 | ✅ | 桥探针：`/mcp add --help` → 普通 `用法:` + 示例；`/hooks add --help` `/hooks remove --help` `/hooks test --help` 均输出 `用法: /hooks ...` 与支持事件；`/worktree list/status/create/remove/cleanup --help` 分别输出对应子命令 `用法:`，无红色报错、无服务访问 |
| 回归测试 | 本批全部 | ✅ | `Composition.Tests` 1706/1706；`Host.Tests` 1591/1591；JoinCode Debug 编译 0 警告 0 错误；`Verify-SlashCommandPolicies.py` → `[OK] 斜杠命令对账通过: 97 个命令 / 100 个参数，help/node/策略与源码一致`；`Gen-UserReferenceDocs.py --check` → `[OK] 参考页与源码一致` |

### 22.3 提交记录（续批二十一，累积待发 PR）

- `1ae146028` fix: 斜杠命令帮助旗标与自由文本引号处理补漏
- `52d9c8216` fix: 零参数与配置命令帮助旗标统一输出用法
- `04bc5ed66` fix: /insights 与 /thinkback 帮助旗标输出用法
- 本批收口提交：开关命令帮助/引号、配置主题帮助/引号、37 个命令帮助旗标全覆盖与回归测试

### 22.4 未验证路径 / 残余风险

- `/heapdump` 仍按既有单元测试契约忽略非帮助参数（仅 `--help`/`-h` 输出用法）。
- 出现在第三段及之后的帮助旗标（如 `/mcp add name --help`）按该命令的业务参数处理，不属于顶层/子命令帮助范围。
- 探针使用隔离 `JCC_APP_DATA_FOLDER`（`probe-appdata-batch23`），未触碰用户真实配置。

## 23. 续批二十二（2026-12-18 随机深入走查：斜杠参数引号统一与 advisor 防误存）

### 23.1 问题清单（178–180）

| # | 问题 | 处理 |
|---|------|------|
| 178 | shell 风格外层引号只在少数命令里被剥离：`/env "PATH"` 过滤不到、`/effort "high"` `/vendor "list"` `/profile "list"` `/upgrade "check"` `/doctor "params"` 报无效参数、`/model "--help"` 不显示帮助反报未知模型、`/sampling "0.7" "2048"` 与 `/thinkback "2"` 解析失败、`/plan "status"` `/session "list"` `/tasks "list"` `/skills "list"` `/agents "list"` `/permissions "list"` 报未知操作、`/resume "id"` `/install "nodejs"` 把引号带进提示文本 | `ChatCommandBase.GetNormalizedArgs` 统一对整串/还原文本执行 `Unquote`；`GetSplitArgs` 对每个拆出的 token 执行 `Unquote`，由共享参数入口一次收口，不再逐命令补丁 |
| 179 | `Unquote` 只检查首尾字符：`"set" "openai"` 这类两个独立带引号参数会被误当成一对引号剥成 `set" "openai` | 收紧 `Unquote`：仅当首尾引号之间不存在同种引号时才剥离；新增边界回归用例 |
| 180 | 模型目录为空时 `/advisor --bogus` 把未知选项 `--bogus` 当作顾问模型保存并启用；`/advisor "off"` 此前也会把 `"off"` 当模型名写入 | 问题 178 修复引号后 `"off"` 正常关闭；`AdvisorCommand` 增加前导 `-` 选项拒绝，输出未知选项与用法，不调用 `SetAdvisorModel` |

### 23.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 共享参数入口统一去外层引号 | `GetNormalizedArgs` / `GetSplitArgs` 及全部斜杠命令 | ✅ | 隔离 `probe-appdata-batch26` 桥探针：`/effort "high"` → `推理力度: high (全面，广泛测试)`；`/vendor "list"` → `=== 可用供应商 ===`；`/profile "list"` → `=== 可用 Profile ===`；`/install "nodejs"` → `即将安装: nodejs` 且后续提示无引号；`/env "PATH"` 命中 PATH；`/sampling "0.7" "2048"` → `采样参数已更新: 温度 0.70, 最大 Token 2048`；`/resume "nonexistent-xyz"` → `未找到匹配的会话：'nonexistent-xyz'`；`/doctor "params"` → `[可调参数] 全部域 1127 项`；`/upgrade "check"` 正常进入检查更新 |
| 分段参数命令去引号 | Plan / Session / Tasks / Skills / Agents / Permissions / Model 等 | ✅ | 桥探针：`/plan "status"` → `=== 计划模式状态 ===`；`/session "list"` `/tasks "list"` `/skills "list"` `/agents "list"` `/permissions "list"` 均进入对应列表/选择流程；`/model "--help"` → `用法: /model [list|model-id|default|info]`；`/model "gpt-4"` 报 `未知模型: gpt-4`（不再带引号）；`/config get "theme"` `/theme "light"` 保持正常 |
| 引号边界收紧 | `Unquote` + `SlashArgSplitTests` | ✅ | `GetNormalizedArgs_QuotedWholeText_ShouldStripShellQuotes`、`GetNormalizedArgs_SingleQuotedWholeText_ShouldStripShellQuotes`、`GetNormalizedArgs_TwoSeparatelyQuotedTokens_ShouldNotMangleBoundary`、`GetSplitArgs_QuotedTokens_ShouldStripShellQuotes`、`SamplingCommandTest.Execute_QuotedTokens_StripsQuotesAndUpdates` 全部通过 |
| `/advisor` 防误存 | `AdvisorCommand` + `AdvisorCommandTest` | ✅ | 桥探针：`/advisor "--bogus"` → `未知选项: --bogus` + `用法: /advisor <model-id>（/advisor off 关闭）`；`/advisor "off"` → `顾问模式：已禁用`；`Execute_QuotedOff_ClearsAdvisorModel`、`Execute_DashOption_RejectedInsteadOfSavedAsModel` 通过 |
| 回归测试 | 本批全部 | ✅ | `Composition.Tests` 1713/1713；`Host.Tests` 1591/1591；JoinCode Debug 编译 0 警告 0 错误；`Verify-SlashCommandPolicies.py` → `[OK] 斜杠命令对账通过: 97 个命令 / 100 个参数`；`Gen-UserReferenceDocs.py --check` → `[OK] 参考页与源码一致` |

### 23.3 未验证路径 / 残余风险

- 交互式 TUI 真实按键输入未在本次 headless 会话中走查，验证入口为 `jcc slash_call` 与单元测试。
- `slash_call` 传 `{"args":""}` 时实际参数串是 JSON 原文（正常空参调用应为 `{}` 或不传），本批未改动该调用形态。
- 探针使用隔离 `JCC_APP_DATA_FOLDER`（`probe-appdata-batch25` / `probe-appdata-batch26`），未触碰用户真实配置；探针间接拉起的 `jcchub.exe`（PID 53640）已结束。

## 24. 续批二十三（2026-12-18 选项边界与首跑引导补齐）

### 24.1 问题清单（181–183）

| # | 问题 | 处理 |
|---|------|------|
| 181 | `/plan on --bogus`、`/plan on -x` 把伪选项当作计划目标进入计划模式，与 `bogus` 拼错子命令拒绝的行为不一致 | `PlanCommand.EnterPlanModeAsync` 在描述以 `-` 开头时输出 `未知选项: ...` 与 `用法: /plan on [目标描述]`，不进入计划模式 |
| 182 | `/rewind -1` 被当成消息索引送入服务层，空会话时误报「当前没有可撤回的对话」，非空会话才报越界 | `RewindCommand` 对负数索引在命令层直接拒绝，输出 `无效消息索引: -1（必须为非负整数）` 与用法，不调用服务 |
| 183 | 非交互空输入（`jcc` 且 stdin 为空 / `echo | jcc` 空内容）只输出「错误: 未提供提示词。」，没有下一步用法提示；同场景 `-p ""` 有完整错误与提示 | `NonInteractivePromptStep` 在文本错误下补一行 `提示: 用法: jcc -p "你的问题" 或 echo "问题" | jcc`，结构化 `--json` 路径保持原错误信封 |

### 24.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 计划模式描述拒绝伪选项 | `PlanCommand` + `UltraplanCommandTest` | ✅ | 隔离 `probe-appdata-batch31` 桥探针：`/plan on --bogus` → `未知选项: --bogus` + `用法: /plan on [目标描述]`；`/plan on -x` → `未知选项: -x`；`/plan on 重构登录模块` → `已进入计划模式 / 目标: 重构登录模块` 且 `/plan status` 正常显示目标 |
| 撤回负数索引前置校验 | `RewindCommand` + `RewindCommandTest` | ✅ | 桥探针：`/rewind -1` → `无效消息索引: -1（必须为非负整数）` + 用法；`/rewind 0` `/rewind last` 仍正常回 `当前没有可撤回的对话` |
| 非交互空输入补用法提示 | `NonInteractivePromptStep` | ✅ | 真机探针：空 stdin 运行 `jcc` → rc=3，输出 `错误: 未提供提示词。` + `提示: 用法: jcc -p "你的问题" 或 echo "问题" | jcc`；`jcc --json` 空 stdin 输出结构化 `ARG_PROMPT_EMPTY`（含 hint，schema_version=1）不变 |
| 回归测试 | 本批全部 | ✅ | `Composition.Tests` 1716/1716；`Host.Tests` 1591/1591；JoinCode Debug 编译 0 警告 0 错误；`Verify-SlashCommandPolicies.py` → `[OK] 97 个命令 / 100 个参数`；`Gen-UserReferenceDocs.py --check` → `[OK] 参考页与源码一致` |

### 24.3 未验证路径 / 残余风险

- 交互式 TUI 真实按键路径未在本次 headless 会话中走查，验证入口为 `jcc slash_call`、CLI 空 stdin 探针与单元测试。
- `/theme dark extra` 仍按既有契约提示「多余参数已忽略」并应用有效参数，未在本批改为拒绝。
- 探针使用隔离 `JCC_APP_DATA_FOLDER`（`probe-appdata-batch31`），未触碰用户真实配置；探针间接拉起的 `jcchub.exe`（PID 47020）已结束。

## 25. 续批二十四（2026-12-18 子命令帮助旗标全覆盖）

### 25.1 问题清单（184–187）

| # | 问题 | 处理 |
|---|------|------|
| 184 | `/tasks kill --help` `/tasks detail --help` `/tasks complete --help` 把 `--help` 当任务 ID 查询；`/tasks todo --help` 报多余参数；`/agents resume-all --help` 实际执行 transcript 恢复流程而非显示帮助，`/agents list --help` 报未知参数 | `TasksCommand` 新增 `WriteSubCommandHelp` 按 action 输出对应用法；`AgentsCommand` 在 list/resume-all 分支前置识别帮助旗标并回用法，不进入任务查询与恢复流程 |
| 185 | `/permissions remove --help` 把 `--help` 当规则模式查询；`clear --help` 报未知参数；`workspace --help` 报未知工作区操作；`workspace add/remove/list --help` 把 `--help` 当路径拼进工作目录；`/trust add|remove|clear --help` 报「不接受参数」 | `PermissionsCommand` 顶层 `--help` 按操作输出子命令用法，`ManageWorkspaceAsync` 在路径处理前拦截 `workspace <action> --help`；`TrustCommand` 对第二段帮助旗标输出完整信任用法 |
| 186 | `/session list --help`、`/skills list --help`、`/plugin list --help`、`/workflows list --help`、`/mcp list --help`、`/mcp status --help` 均报未知参数 | 各命令 list/status 分支在多余参数报错前识别单独 `--help`，输出 `用法: /<cmd> list|status` |
| 187 | `/memory list|db --help` 把 `--help` 当记忆类别查询；`edit --help` 报无效编号；`open/stats/health/cleanup --help` 报未知参数；`add --help` 报未知选项；`/room new|ls --help` 把 `--help` 当会议配置路径或多余参数 | `MemoryCommand` 新增 `WriteSubCommandHelp` 在子命令分发前统一短路；`RoomCommand` 在 help 分支后识别子命令后的单独帮助旗标，输出用法与房间帮助，不解析 `--help` 为路径 |

### 25.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 任务/代理子命令帮助 | TasksCommand / AgentsCommand | ✅ | 隔离 `probe-appdata-batch37` 桥探针：`/tasks list --help` → `用法: /tasks list`；`kill/detail/complete/todo --help` 分别输出对应 `用法: /tasks ...`；`/agents list --help` → `用法: /agents list`；`/agents resume-all --help` → 仅输出 `用法: /agents resume-all`，无「正在从 transcript 恢复」副作用 |
| 权限/信任子命令帮助 | PermissionsCommand / TrustCommand | ✅ | 桥探针：`/permissions remove --help` → `用法: /permissions remove <agent-pattern>`；`clear --help` → `用法: /permissions clear`；`workspace --help` → 工作区用法与示例；`workspace add|remove|clear|list --help` 分别输出对应子用法；`/trust add --help` `/trust list --help` 输出完整信任用法 |
| 列表/状态子命令帮助 | Session / Skills / Plugin / Workflows / Mcp | ✅ | 桥探针：`/session list --help`、`/skills list --help`、`/plugin list --help`、`/workflows list --help`、`/mcp list --help`、`/mcp status --help` 均输出对应 `用法:`；正常 `/tasks list` `/permissions list` `/trust list` `/session list` `/skills list` `/plugin list` `/workflows list` `/mcp status` 行为不变 |
| 记忆/聊天室子命令帮助 | MemoryCommand / RoomCommand | ✅ | 桥探针：`/memory list|db --help` → `用法: /memory list|db [类型]`；`edit --help` → `用法: /memory edit <编号>`；`open/stats/health/cleanup --help` 与 `search/add --help` 均输出对应用法；`/room new --help` `/room ls --help` → `用法: /room [init|new|ls|in|out|say|log|who|topup|rejoin|model|help]` + 聊天室帮助；正常 `/memory list` `/room help` 行为不变 |
| 回归测试 | 本批全部 | ✅ | `HelpFlagCommandTests` 新增 30 条子命令帮助理论用例全部通过；`Composition.Tests` 1746/1746；`Host.Tests` 1591/1591；JoinCode Debug 编译 0 警告 0 错误；`Verify-SlashCommandPolicies.py` → `[OK] 97 个命令 / 100 个参数`；`Gen-UserReferenceDocs.py --check` → `[OK] 参考页与源码一致` |

### 25.3 未验证路径 / 残余风险

- `/goal status --help` 等目标生命周期子命令仍返回 `未知参数: --help。用法: /goal status`（含用法、无副作用），本批未改其解析路径。
- `/permissions add --help` 仍沿用既有缺参用法（含模式清单），未进入新增的帮助短路。
- 交互式 TUI 真实按键路径未在本次 headless 会话中走查，验证入口为 `jcc slash_call` 与单元测试。
- 探针使用隔离 `JCC_APP_DATA_FOLDER`（`probe-appdata-batch37`），未触碰用户真实配置；最终探针未残留 `jcchub.exe`。

## 26. 续批二十五（2026-12-21 w3 分支 DSG071~073 审核整改）

### 26.1 问题清单（188–201）

| # | 问题 | 处理 |
|---|------|------|
| 188 | `EnvironmentHintPublisher` 在 `QueryLoopMiddleware` 调用点移除后无任何生产调用者，测试与 DSG072 验收表仍声称在用 | 归档删除 `EnvironmentHintPublisher.cs` 与其测试，DSG072/073 同步删除兼容路径描述 |
| 189 | `FileReadState.SizeBytes` 只写不读 | 删除该死字段（二轮风险整改：快速放行被判定会漏检同 tick 同长度外部修改，守卫改为始终校验 SHA-256） |
| 190 | `runtime_events.yml` 含 6 条无生产者预留规则与 4 个空分类 | 删除预留规则与 `task/time/config/ci` 分类，仅保留 git/file/system 与 4 条实际事件规则 |
| 191 | `RuntimeEventRule.Action`/`EnvironmentEvent.Action` 与 `hint`/`email` 重复且无消费者 | 删除 `action` 字段（规则模型/事件/格式化/路由/测试/文档），行为只由 `hint`/`email` 决定 |
| 192 | `EnvironmentPerceptionSource` 硬编码 `"normal"`/`"timer"` 与 600/300 回退间隔为死逻辑 | `DeliverDue` 仅读取 YAML 等级 `IntervalSeconds`，删除 `NowInterval`/`eventIntervalOverride` |
| 193 | 工具入口同步 `Observe()` 触发最多约 20 个 git 进程，首次命中还在工具栈内同步 SMTP（默认 100s 超时） | 移除 `PermissionAwareToolExecutor`/`LocalToolRegistry` 的 `Observe()`；改为查询边界 `Observe(cwd, scanOverlap:false)` + `jcc inbox`；新增 `RuntimeEvents.SmtpTimeoutMs`（默认 10s）设置 `SmtpClient.Timeout` |
| 194 | `FileStateGuardNode` 每次写入都全量读盘+哈希，且 `ComputeHash` 重复实现 | 哈希复用 `FileStateCache.ComputeHash`，删除重复私有方法；二轮风险整改移除不安全的 mtime 快速放行，保持始终校验指纹 |
| 195 | `ToolTraceScope.Begin` 在检查开关前对完整参数做三遍正则脱敏；输出也是全量脱敏后截断 | 总开关关闭时 `Begin` 返回空作用域；参数/结果只脱敏预览窗口+128 字符余量，预览截断按总长度标注 |
| 196 | 为 560 字冲突卡把全局 `PerceptionSession.MaxEventChars` 从 240 抬到 600 | 恢复默认 240 与原描述；冲突卡预算按 `MaxEventChars-16` 自适应夹取 [120,560] |
| 197 | `env-events.jsonl` 无保留上限且感知源每步全量解析整个文件 | 新增 `EnvironmentInbox.MaxLogBytes`（默认 1MB）超限压缩保留最新一半；新增 `ReadSince` 字节偏移增量读取，感知源改用增量游标 |
| 198 | 0 轮探测每次新建检测器、缓存无界、并发查询不共享在途任务；仓库根定位重复三份 | `EnvironmentBootstrapProbe` 静态复用检测器、TTL 过期清理+32 条上限、同仓库共享在途探测、超时 3s；抽取 `GitRepoLocator` 统一三处实现 |
| 199 | `EnvironmentInbox=0` 关闭后 `file_stale_write` 仍经路由写日志 | `EnvironmentEventRouter.Route` 前置检查 `EnvironmentInbox` 开关，关闭时直接丢弃 |
| 200 | `jcc inbox --kind X --mark-read` 推进全局游标，误清其他类型未读 | 游标升级为 `{total,kinds}`（兼容旧整数格式），`MarkRead(kind)` 只标记该类型，全局未读排除已按 kind 标记的事件 |
| 201 | DSG072/073 文档与实现脱节（HintPublisher、version=1、YAML 即改即生效、action 等） | 同步更新设计文档与参数表 |

### 26.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 冗余清理（188–192、196） | Environment*/RuntimeEvent*/FileStateGuard/EnvironmentPerceptionSource | ✅ | `Build-AllDomains.ps1 -Changed -Since main` 全仓 239 项目通过；`Infra.Utils.Tests` 585/585；`Brain.Other.Tests` Perception 63/63；`Hands.Tests` FileFingerprint 2/2；`Vault.Other.Tests` TodoToolHandlers 29/29 |
| 热路径与性能（193–198） | QueryEngine/PermissionAwareToolExecutor/LocalToolRegistry/ToolTraceRecorder/RuntimeNotifier/EnvironmentInbox/EnvironmentConflict | ✅ | `McpToolDispatch.UniqueTests` 231/231；`Abs.Core.Tests` FeatureFlagCatalogParameters+BotPromptCatalog 25/25；`Abstractions.Primitives.Tools.Tests` EffectiveTools+ToolExposureContract 27/27；`Host.Tests` 1593/1593 |
| 语义修复（199–200） | EnvironmentEventRouter/EnvironmentInbox/InboxCommand | ✅ | `Infra.Utils.Tests` 新增 `Inbox_MarkReadByKind_DoesNotClearOtherKinds`、`EventLog_ReadSince_ReadsOnlyAppendedBytes` 通过；隔离 `probe-appdata-review` 真机：`jcc inbox --kind git_branch --mark-read --format text` 后游标 `{"total":0,"kinds":{"git_branch":0}}`，再查全局 `jcc inbox --format text` 仍 `unread="1"` |
| 真机 CLI 与门禁 | jcc inbox/trace/tool call | ✅ | 隔离 appdata 真机：`jcc inbox --limit 5 --format text` 输出 `<environment_inbox unread="1" total="1">` 并落 outbox `.eml`；`jcc trace summary --format text` 在 `jcc tool call agent todo_list` 后输出 `count="1" errors="0"` 且 `tool name="todo_list"`；`Verify-FeatureFlagCatalog.py` → `26 开关 / 6 阈值 / 1163 参数`；`Verify-SlashCommandPolicies.py` → `97 个命令 / 100 个参数`；`Gen-UserReferenceDocs.py --check` → 一致 |
| 回归测试 | 本批全部 | ✅ | `Composition.Tests` 1749/1750（唯一失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 为本机 `localhost:3457` Hub 返回 `LoggedIn:false` 导致，改动前后无关，属环境依赖既有用例）；`Host.Tests` 1593/1593；JoinCode Debug 全仓编译 0 警告 0 错误 |

### 26.3 风险二轮整改（2026-12-21）

| 风险 | 处理 |
|------|------|
| 文件指纹快速放行会漏检同 tick 同长度外部修改 | 移除 mtime+字节数快速放行与 `SizeBytes` 字段，完整读指纹恢复“始终比对 SHA-256”；复用单一 `FileStateCache.ComputeHash` |
| 事件日志压缩与跨进程追加并发可能丢事件；压缩后偏移失效可能重复投递旧事件 | `Append`/压缩与 `MarkRead` 统一走 `NamedMutexMailboxLock` 跨进程文件租约（5s 超时降级并写 Diag）；压缩后写代际标记 `env-events.gen`；`Append` 自动补全 Id/Ts；感知源用代际标记识别重写 + 锚点事件 `_lastEventId` 跳过已消费/基线前旧事件 + 有界已见集合（1024）去重 |

二轮整改验证（真实输出）：

- 全仓编译：`Build-AllDomains.ps1 -Changed -Since main` → `通过：239 个项目，用时 00:50.11`
- `Infra.Utils.Tests` 586/586（新增 `EventLog_AppendBeyondLimit_CompactsKeepingNewestHalf`）；`Brain.Other.Tests` `EnvironmentPerceptionSource` 5/5（新增 `CompactionReset_DoesNotRedeliverBaselineOrConsumedEvents`）；`Hands.Tests` FileFingerprint 2/2；`Vault.Other.Tests` TodoToolHandlers 29/29
- 隔离 appdata 真机复跑：`probe-appdata-review2` 下 `jcc inbox --limit 3 --format text` 输出 `<environment_inbox unread="1" total="1">`，`environment` 目录仅 `env-events.jsonl` / outbox / 快照 / notify-state，无 `.jcclease` 残留（租约正常释放）

### 26.4 未验证路径 / 残余风险

- `NamedMutexMailboxLock` 获取超过 5s 时降级为无租约追加并写 Diag（仍保留原追加语义，不丢事件）；该情形仅可能发生在另一进程压缩阻塞超过 5s 的极端场景。
- 仅在读取「本批之前写入且缺少事件 Id」的旧格式日志时，压缩后首次重置无法用锚点/已见集合区分基线前旧事件；本批起 `Append` 自动补全 Id/Ts，新日志不再出现该形态。
- `Composition.Tests` 上述 1 项依赖本机 Hub（`http://localhost:3457/config/default`），在无 Hub/已登录环境才会通过，非本批引入。
- 真机探针使用隔离 `JCC_APP_DATA_FOLDER=probe-appdata-review*`，未触碰用户真实配置；探针在真实仓库检测到 w3 与 backup 分支重叠并写隔离 outbox，属预期行为。

## 27. CI 修复（2026-12-21 PR #1128 E2E 未知工具用例红）

### 27.1 问题与根因（202）

| # | 问题 | 处理 |
|---|------|------|
| 202 | CI run 50663722295（shard B/D）`DualRoleConversationTestsB.UnknownToolCall_ShouldShowFailure`、`StreamInterruptionE2ETests.UnknownTool_ShouldFallbackToTextResponse` 确定性失败：未知工具返回 `[OK] [NonExistentTool] 已转入后台执行…` 而非失败 | 根因：`PermissionAwareToolExecutor.ExecuteAsync` 在工具执行热路径内首次访问 `s_traceCatalog.Value`（`ToolCatalog.LoadDefault()` 解析 657 条内嵌 YAML），冷启动耗时超过全后台 50ms 前台捕获窗口，未知工具即使立即返回 not found 也被 ToolTaskHost 上转后台并给模型 Pending（非失败）。修复：移除热路径 ToolCatalog 懒加载，`ToolTraceScope.Begin` 后从 `handler.Category ?? handler.GroupName` 补充分组元数据，层级等缺失字段由 `jcc trace` 读取侧 `EnrichMetadata` 补齐 |
| 203 | CI run 50666433012 `unit-tests / Module order (CLI)`、`Static gates` 失败：`[FAIL] 发现未接 YAML 的时长字面量: EnvironmentInbox.cs:373` | 新增参数 `RuntimeEvents.InboxLockTimeoutMs`（默认 5000ms，夹取 0.5s–60s）与 `RuntimeEventSettings.InboxLockTimeout`，`TryAcquireGate` 改用参数 |
| 204 | CI run 50666433012 `architecture / gate` 失败：组织层参考页过期（`docs/reference/params.md`、`modules.md`） | 运行 `Sync-OrgReferenceDocs.py` 重新生成参考页并随提交同步 |
| 205 | CI run 50668974416 `Static gates` 失败：数值常量分类台账发现 4 处新增未登记常量（`EnvironmentConflict::MaxCacheEntries`、`EnvironmentInbox::tailBytes`、`ToolTraceRecorder::SanitizeMargin`、`EnvironmentPerceptionSource::MaxSeenIds`） | 全部迁入 feature_flags 参数目录：`RuntimeEvents.BootstrapCacheEntries`(32)、`EnvironmentInbox.TailReadBytes`(8192)、`ToolTrace.SanitizeMarginChars`(128)、`RuntimeEvents.MaxSeenEventIds`(1024)；代码改读 `RuntimeEventSettings` / `FeatureFlagCatalog`，同步重新生成参考页 |

### 27.2 验收（真实输出）

- 本地复现（修复前，单测 `DualRoleConversationTestsB.UnknownToolCall_ShouldShowFailure`）：`FAIL: ToolCallFailed Expected="NonExistentTool" Actual="NonExistentTool=OK result=[NonExistentTool] 已转入后台执行（task_id: tooltask-289e34e7abf0…）"`
- 修复后：`dotnet test test/mock/mock_server.e2e.tests/MockServer.E2E.Tests.csproj --filter "…UnknownToolCall_ShouldShowFailure|…UnknownTool_ShouldFallbackToTextResponse"` → `已通过! - 失败: 0，通过: 2`
- 全仓编译：`Build-AllDomains.ps1 -Changed -Since main` → `通过：239 个项目，用时 02:02.48`（含 203/204 修复后复编）
- 静态门禁：`Verify-FeatureFlagCatalog.py` → `26 开关 / 6 阈值 / 1168 参数 / 97 TUI 参数`；`Verify-ConstClassification.py` → `332 项在册`；`Sync-OrgReferenceDocs.py --check` → 最新；`Gen-UserReferenceDocs.py --check` → 一致；`Verify-SlashCommandPolicies.py` → 97 命令 / 100 参数
- `McpToolDispatch.UniqueTests` 231/231；`Abs.Core.Tests` FeatureFlagCatalogParameters 8/8；`Infra.Utils.Tests` EnvironmentInbox+Overlap+Trace 18/18；两个未知工具 E2E 用例 2/2 通过

## 28. 环境推荐与通知状态机（2026-12-21 DSG074）

### 28.1 问题清单（206–208）

| # | 问题 | 处理 |
|---|------|------|
| 206 | 推荐投递把多个条件揉在一起：`RuntimeDeliveryCadence.TodoRoundOrInterval` 同时表示轮次与 10 分钟间隔，`EnvironmentPerceptionSource.DeliverDue` 用 `now-lastAt>=interval \|\| todoGen!=lastTodoGen` 混合判断，待投递队列按等级名硬编码 `_normalPending`/`_timerPending` 双列表，新增触发方式要同步改枚举/解析/双列表/switch | `runtime_events.yml` 升 `version: 3`：`delivery` 改为显式 `triggers` 列表（`every_step` 每步 / `round` 轮次 / `every_commit` 每次 commit / `interval` 固定间隔 600s=10 分钟 / `timer` 定时器 300s）+ 独立 `interval_seconds`/`timer_seconds`/`flush_on_end`；新增 `EnvironmentDeliveryMachine`（FSM 生成器三态 Idle/Holding/Ready，每个触发原语一条带守卫转换，每策略一实例）；`EnvironmentPerceptionSource` 只负责入队与传入本步事实，删除双 pending 列表与 OR 判断 |
| 207 | 人工通知冷却与发送条件耦合在 `if (nowSec-last<cooldown*60) return false` 中 | 新增 `EnvironmentNotifyGate`（Ready↔Cooldown 两态，`Expire` 守卫冷却到期，`Send` 占用资格），`RuntimeNotifier.TryAcquireCooldown` 改走门控状态机 |
| 208 | 缺少每次 commit / 轮次 / 10 分钟 / 定时器的独立可验证语义 | 默认 `normal` 策略 `triggers: [round, every_commit, interval]`、`urgent: [every_step]`、`timer: [timer]`；新增状态机与触发原语单测（含 `CommitTrigger_DeliversPendingHints_OnNewCommitEvent`、`DeliveryMachine_RoundCommitAndInterval_AreIndependentTriggers`、`DeliveryMachine_EveryStepAndTimer_AndFlushDiscard`、`NotifyGate_CooldownBlocksUntilElapsed`） |

### 28.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| YAML v3 触发原语与状态机 | `RuntimeEventRules` / `EnvironmentDeliveryMachine` / `EnvironmentPerceptionSource` | ✅ | `Build-AllDomains.ps1 -Changed -Since main` → `通过：239 个项目，用时 00:29.52`；`Infra.Utils.Tests` 590/590；`Brain.Other.Tests` EnvironmentPerceptionSource 6/6（新增 commit 触发用例通过） |
| 人工通知状态机 | `EnvironmentNotifyGate` / `RuntimeNotifier` | ✅ | `Infra.Utils.Tests` `EnvironmentInboxTests` 冷却去重用例 + `EnvironmentStateMachineTests.NotifyGate_CooldownBlocksUntilElapsed` 通过 |
| 静态门禁 | 常量/参数/锁/参考页 | ✅ | `Verify-ConstClassification.py` → `332 项在册`；`Verify-FeatureFlagCatalog.py` → `26 开关 / 6 阈值 / 1168 参数`；`Verify-LineEndings.py` → LF；`Verify-NoLockPrimitives.py` → 通过；`Sync-OrgReferenceDocs.py --check` → 最新 |
| 真机探针 | 隔离 appdata `jcc inbox` | ✅ | `JCC_APP_DATA_FOLDER=.xxx/probe-appdata-dsg074` 运行 `jcc inbox --limit 3 --format text` 输出 `<environment_inbox unread="1" total="1">`，v3 内嵌规则加载正常，exit=0 |

### 28.3 残余风险

- `timer` 触发目前由查询迭代步进时钟评估（与旧行为一致），尚未接后台独立调度器；状态机转换表已独立出 `TimerTick`，后续接调度 tick 只需驱动该事件。
- 默认 `normal` 新增 `every_commit` 触发：已有待投递推荐时，新 `git_commit` 事件会让其提前到当前步投递（逐 commit 语义），其余默认行为与 DSG073 一致。
- 设计文档见 `docs/proposed/design/DSG074-环境推荐与通知状态机.md`。

## 29. 状态机全链路接线：ReAct 每步观测与 0 轮环境捕获（2026-12-21 DSG074 续）

### 29.1 问题清单（209–210）

| # | 问题 | 处理 |
|---|------|------|
| 209 | 状态机虽已接入 `QueryEngine -> PerceptionSession` 每步收集，但 `every_commit` 原语在 ReAct 期间没有事实来源：`EnvironmentMonitor.Observe` 只在查询创建前与 `jcc inbox` 调用（审计整改时为避免工具热路径阻塞移除了工具入口的 Observe），LLM 在 ReAct 中执行 `git commit` 不会被检测，下一轮收集 `commitArrived` 恒为 false | `EnvironmentPerceptionSource.CollectAsync` 每个 ReAct 迭代步首调用 `EnvironmentMonitor.Default.Observe(workingDirectory, scanOverlap:false)`（纯 .git 文件读取，不跑 git 进程），同一步 `PollNewEvents` 即可读到新 `git_commit` 事件并置 `commitArrived=true` 驱动 `CommitTick`；源构造新增 `workingDirectory`/`roundZeroProbe`/`observe` 注入点 |
| 210 | 0 轮环境捕获（`Observe` + `EnvironmentBootstrapProbe` fresh 冲突探测 + 冲突卡注入）分散在 `QueryEngine` 循环外预探测与 `EnvironmentPerceptionSource.AddBootstrap` 直塞 events 的特例，未经过状态机与 delivery 策略 | 新增触发原语 `round_zero`（`RuntimeDeliveryTrigger.RoundZero` + 状态机 `RoundZeroTick` 转换/守卫）；首次 `CollectAsync` 执行 `CaptureRoundZeroAsync`（注入的 Probe 委托）→ 冲突卡作为 `EnvironmentDeliveryItem.RawText` 入队 → 以 `roundZero:true` 驱动状态机投递（默认 `normal.triggers` 含 `round_zero`）；`QueryEngine` 不再在循环外预探测，只传 `workingDirectory` 与 `roundZeroProbe` |

### 29.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| ReAct 每步观测驱动 every_commit | `EnvironmentPerceptionSource.CollectAsync` / `EnvironmentMonitor.Observe` | ✅ | `Build-AllDomains.ps1 -Changed -Since main` → `通过：239 个项目，用时 00:51.50`；`Brain.Other.Tests` `EnvironmentPerceptionSource` 8/8（新增 `ReactObserve...`/`RoundZeroCapture...` 通过——首轮观测后写入新 commit 事件，下一步收集同一 Collect 内触发 every_commit 并投递排队推荐） |
| round_zero 第 0 轮环境捕获入状态机 | `RuntimeEventRules` / `EnvironmentDeliveryMachine` / `QueryEngine` | ✅ | `Infra.Utils.Tests` 591/591（`EnvironmentInbox+Overlap+StateMachine` 18/18，含新增 `DeliveryMachine_RoundZero_DeliversCapturedEnvironmentOnlyOnFirstRound`）；`EnvironmentPerceptionSourceTests.RoundZeroCapture_AndPerStepObserve_AreWiredThroughStateMachine` 验证首轮捕获只探测一次、冲突卡经 round_zero 投递、之后每步 Observe 仍执行 |
| 静态门禁 | 常量/参数/锁/参考页/换行 | ✅ | `Verify-ConstClassification.py` / `Verify-FeatureFlagCatalog.py` / `Verify-LineEndings.py` / `Verify-NoLockPrimitives.py` / `Sync-OrgReferenceDocs.py --check` 全部通过；隔离 appdata 真机 `jcc inbox --limit 3 --format text` 正常加载 v3 规则（exit=0） |

### 29.3 残余与说明

- ReAct 期间的 commit/分支检测精度取决于每步 Observe 的文件快照比对（读取 `.git/HEAD`、分支 ref 与快照 JSON），不执行 `git` 进程；非 commit 类环境变化仍依赖事件日志既有生产者。
- 系统提示词中的 `EnvironmentSection` 静态环境块（日期/工作目录/是否 Git/平台/编码/开发工具）仍由提示词构建器渲染，不进入感知队列；进入状态机的是会变化的运行时环境捕获（Git 快照与冲突探测推荐）。
- `round` 原语仍指 TODO 轮次推进（`TodoToolHandlers` 写/改触发 `NotifyTodoRound`），`every_step` 为每个 ReAct 迭代步；`round_zero` 为第 0 轮环境捕获。

## 30. 第 0 轮环境预检状态机：工具版本与项目指令文件引导首轮提示（2026-12-21 DSG074 三轮）

### 30.1 问题清单（211–212）

| # | 问题 | 处理 |
|---|------|------|
| 211 | 第 0 轮只做了 Git 冲突探测，没有用户要求的预先环境检测：Python 是否存在及版本、PowerShell 版本、Node 版本、是否存在 AGENTS.md / CLAUDE.md 等，因而无法先知道预先环境再引导 AI 首次提示词 | `runtime_events.yml` 新增顶层 `round_zero`：`tools`（`python`/`powershell`/`node`，注册表另支持 `python3/git/dotnet/go/rustc/java/php/ruby`）、`instruction_files`（`AGENTS.md`/`CLAUDE.md`）、`tool_timeout_ms`（1500）；新增 `EnvironmentRoundZeroProbe`（`IProcessService` 并发探测版本：python 回退 python3、powershell 先 pwsh 后 powershell，参数化启动 + 可配超时；工具结果按清单+超时进程内缓存，TTL=`RuntimeEvents.RoundZeroProbeCacheTtlMs` 默认 300000；文件存在性按工作目录实时检查）与 `EnvironmentRoundZeroFormatter`（紧凑 `<environment_round_zero>` 卡片含事实与建议：先读并遵循 AGENTS.md、未安装工具避免直接调用等）；默认规则新增 `environment_round_zero`（`hint: true`、`delivery: normal`、`bootstrap: true`） |
| 212 | 第 0 轮捕获缺少显式生命周期状态，探测失败/降级路径不可观测 | 新增 `EnvironmentRoundZeroMachine`：`Pending --Begin--> Probing --FactsCaptured--> Recommending --RecommendationsBuilt--> Ready --Delivered--> Delivered`，失败走 `Probing --CaptureFailed--> Degraded --Delivered--> Delivered`；`EnvironmentPerceptionSource` 首次 `CollectAsync` 驱动该状态机，并把环境预检卡 + Git 冲突卡一起入队，由 `round_zero` 触发原语经 `EnvironmentDeliveryMachine` 投递进首轮 `<perception>`（`QueryEngine` 并行调用 `EnvironmentRoundZeroProbe.Default.ProbeAsync` 与 `EnvironmentBootstrapProbe.ProbeAsync`） |

### 30.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 第 0 轮预检探测与首轮引导卡 | `RuntimeEventRules` / `EnvironmentRoundZeroProbe` / `EnvironmentRoundZeroFormatter` / `QueryEngine` | ✅ | `Build-AllDomains.ps1 -Changed -Since main` → `通过：239 个项目，用时 00:47.85`；`Infra.Utils.Tests` 595/595（新增 `EnvironmentRoundZeroTests`：`Probe_DetectsPythonPowerShellNodeVersionsAndInstructionFiles` 断言 python=3.12.4、powershell=5.1.22621.1、node=22.11.0、AGENTS.md=有/CLAUDE.md=无 与卡片建议；`Probe_FallsBackToPython3_AndCachesToolDetection` 验证回退与缓存；`RuntimeEventRules_RoundZero_RejectsUnsupportedToolAndBadPath` 验证非法工具/越界路径拦截） |
| 第 0 轮生命周期状态机与首轮注入 | `EnvironmentRoundZeroMachine` / `EnvironmentPerceptionSource` | ✅ | `Infra.Utils.Tests` `RoundZeroMachine_HappyAndDegradedLifecycles` 通过；`Brain.Other.Tests` `EnvironmentPerceptionSource` 9/9（新增 `RoundZeroProbe_InjectsEnvironmentFactsGuidanceIntoFirstPrompt` 验证首轮 MustNotify 卡包含 `python=3.12.4`、`powershell=7.4.6(pwsh)`、`node=未安装`、`AGENTS.md=有`、`CLAUDE.md=无`、`先读并遵循 AGENTS.md`，且 `RoundZeroState=Delivered`） |
| 静态门禁/真机 | 参数目录/参考页/换行/锁 | ✅ | `Sync-OrgReferenceDocs.py` 重新生成参考页；`Verify-FeatureFlagCatalog.py` → `26 开关 / 6 阈值 / 1169 参数`；`Verify-ConstClassification.py` → `332 项在册`；`Verify-LineEndings.py` → LF；隔离 appdata 真机 `jcc inbox --limit 3 --format text` 正常加载含 `round_zero` 的 v3 规则（exit=0） |

### 30.3 说明

- 工具探测并发执行，单个命令超时由 `round_zero.tool_timeout_ms` 控制（默认 1500ms），任一工具缺失/异常只记为 `Present=false` 并进入引导卡「未安装」，不阻塞主流程；工具结果进程内缓存 5 分钟（`RuntimeEvents.RoundZeroProbeCacheTtlMs`）。
- 首轮引导卡与冲突卡分属规则 `environment_round_zero` / `git_worktree_overlap`，均走 `normal` 策略的 `round_zero` 触发进首轮 `<perception>`；系统提示词 `EnvironmentSection` 静态环境块保持原样未迁。

## 31. 复用既有首轮环境探测 + 缺失工具推荐安装/全后台自动安装（2026-12-21 DSG074 四轮）

### 31.1 问题清单（213–215）

| # | 问题 | 处理 |
|---|------|------|
| 213 | 未复用既有首轮提示词环境探测：`EnvironmentSection` 已探测 Node/Python/Python3/Go/Rust/Java/dotnet/PHP/Ruby/PowerShell 写入系统提示词，`ProjectRulesLoader` 已加载 AGENTS.md/CLAUDE.md 注入项目规则段；上一轮 `EnvironmentRoundZeroProbe` 另写一套工具探测与进程调用，重复起进程且版本可能不一致 | `EnvironmentRoundZeroProbe` 成为工具探测唯一注册表（支持 `FormatDisplayLine`/`ProbeToolsSync`/按工具名缓存）；`EnvironmentSection.DetectDevTools()` 删除自带的 `DetectDevTools`+`TryDetectTool` 实现，改调 `EnvironmentRoundZeroProbe.Default.ProbeToolsSync(DevToolList, RoundZero.ToolTimeoutMs)`，与第 0 轮共享同一缓存（命中后不再重复起进程）；`ProjectRulesLoader` 保持注入 AGENTS.md/CLAUDE.md 正文，第 0 轮只探存在性 |
| 214 | 探测到缺失工具（python/node/powershell 未安装）时不提示如何安装 | 新增 `EnvironmentInstallCatalog` 平台安装计划：Windows `winget install -e --id ...`、macOS `brew install ...`、Linux `sudo apt-get install -y ...`（仅推荐不自动执行）；缺失 `EnvironmentFact.InstallCommand` 写入事实并由首轮卡展示 `node=未安装[安装: winget ...]`；`round_zero` 新增 `install_mode`（`recommend` 默认 / `background` / `off`）与 `install_timeout_ms`（默认 600000）严格解析 |
| 215 | 全后台架构下可将缺失环境安装交给后台任务而不是阻塞首轮 | `install_mode: background` 时 `QueryEngine.RoundZeroInstall` 通过 `IToolTaskHost.Start("environment_install","system",sessionId,...)` 托管平台安装命令（参数化启动、超时 `install_timeout_ms`），首轮卡显示 `(后台安装中 tooltask-xxx)`；复用 `ScheduleCompletionWake` 完成回灌（成功带重新探测版本，失败带输出摘要）；安装后清空工具缓存并复测；同工具运行中复用任务，失败/取消不自动重试、回退为推荐命令 |

### 31.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 首轮环境探测统一（共享注册表/缓存） | `EnvironmentSection` / `EnvironmentRoundZeroProbe` | ✅ | `Build-AllDomains.ps1 -Changed -Since main` → `通过：239 个项目，用时 00:15.24`；`Brain.Prompts.Tests` EnvironmentSection 3/3；`Infra.Utils.Tests` `EnvironmentRoundZeroTests.ProbeToolsSync_ReusesCachedToolResult_AndFormatsDisplayLines` 验证同步/异步共享缓存且进程只起一次 |
| 缺失工具安装推荐/后台安装配置与首轮卡 | `EnvironmentInstallCatalog` / `EnvironmentRoundZeroFormatter` / `RuntimeEventRules` / `QueryEngine.RoundZeroInstall` | ✅ | `Infra.Utils.Tests` 598/598（新增 `Probe_MissingTool_CarriesInstallHint_AndFormatterShowsIt`、`Probe_Formatter_ShowsBackgroundInstallTaskId`、`RuntimeEventRules_RoundZero_RejectsUnsupportedToolAndBadPath` 的非法 install_mode/background 缺超时拦截）；`Brain.Other.Tests` `EnvironmentPerceptionSource` 10/10（新增 `RoundZeroFacts_InstallModeOff_DoesNotShowInstallHint`，并验证卡片含 `node=未安装[安装: winget install -e --id OpenJS.NodeJS.LTS]`） |
| 静态门禁/真机 | 参数目录/常量/锁/换行/参考页 | ✅ | `Sync-OrgReferenceDocs.py --check` → 最新；`Verify-FeatureFlagCatalog.py` → `26 开关 / 6 阈值 / 1169 参数`；`Verify-ConstClassification.py` → `332 项在册`；`Verify-LineEndings.py` → LF；`Verify-NoLockPrimitives.py` → 通过；隔离 appdata 真机 `jcc inbox --limit 3 --format text` 正常加载含 `round_zero.install_mode` 的 v3 规则（exit=0） |

### 31.3 残余与说明

- 默认 `install_mode: recommend`（保守安全，自动安装可能修改本机软件环境）；需要全后台自动安装时把 `runtime_events.yml` 的 `round_zero.install_mode` 改为 `background` 并重新编译。Linux `apt-get` 计划标记 `AutoInstallable=false`，即使 background 也只显示推荐命令（避免无提权后台静默失败）。
- 后台安装依赖 `IToolTaskHost`（存在时启动；独立测试/无宿主环境自动退回推荐命令）；实际安装进程由平台安装器决定是否需要网络/用户交互，失败通过后台任务完成回灌告知会话，不阻塞首轮。
- 系统提示词 `EnvironmentSection` 仍负责日期/工作目录/平台/编码/工具版本渲染（现与第 0 轮共享探测缓存）；AGENTS.md/CLAUDE.md 正文仍由 `ProjectRulesLoader` 注入 `ProjectRulesSection`，第 0 轮卡仅补充存在性与引导。

## 32. 首轮提示词减 token 手术、项目感知推荐与真机首请求验证（2026-12-21 DSG074 五轮）

### 32.1 问题清单（216–218）

| # | 问题 | 处理 |
|---|------|------|
| 216 | 首轮提示词信息冗余：`EnvironmentSection` 已渲染开发工具版本、`ProjectRulesSection` 已注入 AGENTS.md/CLAUDE.md 正文，但第 0 轮卡又重复列出全部工具版本与规则文件有无；且实际真机首请求暴露出更严重问题——第 0 轮探测放在 `CollectAsync` 内，工具探测 + Git 冲突扫描超过 `PerceptionSession.SourceTimeoutMs`(300ms)，环境源每轮降级为 `[降级] 感知源 environment 本轮不可用`，第 0 轮引导卡根本没送到模型 | ① 0 轮探测移到 `QueryEngine.AddEnvironmentPerceptionSourceAsync`（在感知源 300ms 超时预算之外 await），结果注入 `EnvironmentPerceptionSource(roundZeroResult)`；首次 `CollectAsync` 仅驱动 `EnvironmentRoundZeroMachine` + 投递状态机。② `EnvironmentRoundZeroFormatter` 只输出可执行建议：跳过已安装工具与已存在规则文件，只列缺失且推荐的工具 + 全部规则文件缺失时的创建建议；无可执行建议返回空串（零注入）。③ `EnvironmentSection.DetectDevTools` 对 python/python3 同版本去重 |
| 217 | 缺失工具推荐是「一刀切」：配置里探测什么缺了就推荐/自动安装什么，不结合用户项目 | `round_zero` 新增 `universal_recommend_tools: [python]`（通用推荐）与 `project_markers`（工具→项目文件/glob：python→pyproject.toml/requirements.txt/...、node→package.json/...、powershell→*.ps1、dotnet→*.csproj/*.slnx/...、go→go.mod、rustc→Cargo.toml、java→pom.xml/...、php→composer.json、ruby→Gemfile）；`EnvironmentRoundZeroProbe` 扫描工作目录标记并给事实标注 `RecommendedForProject/RecommendationReason`；只有推荐工具才进入卡片与全后台自动安装，其他缺失工具不打扰 |
| 218 | 缺少真实首请求验证，无法确认环境信息是否冗余/注入是否生效 | 用 OpenAI MockServer + `JCC_DUMP_MESSAGES=1` + `/__control__/requests` 抓真实 `/chat/completions` 请求体，在隔离工作目录与隔离 appdata 下验证三类场景（见 32.2） |

### 32.2 验收（真实输出）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出 / 测试） |
|----------|--------|--------|--------------------|
| 超时隔离 + 去重卡 + 项目感知 | `EnvironmentRoundZeroProbe` / `EnvironmentRoundZeroFormatter` / `QueryEngine` / `EnvironmentPerceptionSource` / `EnvironmentSection` | ✅ | `Build-AllDomains.ps1 -Changed -Since main` → `通过：239 个项目，用时 02:00.81`；`Infra.Utils.Tests` 598/598；`Brain.Other.Tests` EnvironmentPerceptionSource 11/11（新增 `RoundZeroFacts_NoActionableRecommendations_ProducesNoPerceptionMessage` 等）；`Brain.Prompts.Tests` EnvironmentSection 4/4；参数/常量/锁/换行/组织层参考页门禁通过 |
| 真机首请求场景 A（修复前） | MockServer 抓包 | 问题复现 | 真实 `/chat/completions` 请求 `messages=4`：`msg[3]` 69 字符 `<perception>[降级] 感知源 environment 本轮不可用…</perception>`；`# 环境` 行重复 `Python 3.12.10, Python3 3.12.10` |
| 真机首请求场景 B（修复后，仓库有 AGENTS.md 且 py/node/powershell 已安装） | MockServer 抓包 | 零冗余 | `messages=3`（无 `<perception>` 消息，零额外 token）；`# 环境` 行为 `开发工具: Node.js 26.4.0, Python 3.12.10, dotnet 10.0.301, PowerShell 7+ 7.7.1`（Python3 同版本已去重）；system 总计 38,725 字符（对比修复前 38,733，且不再出现降级提示）；日志 `[PERCEPTION-ENV] round0 state=Delivered facts=5 conflicts=0 recommendations=0` |
| 真机首请求场景 C（PATH 去掉工具、无 package.json） | MockServer 抓包 | 只推荐通用 python | 日志 `recommendations=1`、`[PERCEPTION] inject len=230`；`<perception>` 仅 `python(通用)=未安装[安装: winget install -e --id Python.Python.3.12]`，缺失的 powershell 未出现在卡片 |
| 真机首请求场景 D（PATH 去掉工具 + 新建 package.json） | MockServer 抓包 | 项目感知 node+python | 日志 `recommendations=1`、`[PERCEPTION] inject len=300`；`<perception>` 为 `python(通用)=未安装[...]; node(package.json)=未安装[安装: winget install -e --id OpenJS.NodeJS.LTS]｜建议: 勿直接调用缺失工具，可先安装或等待后台任务`，未推荐 powershell |

### 32.3 残余与建议

- 0 轮工具探测（并发、单工具 1.5s 超时）与 Git 冲突探测（3s 超时）现在在查询循环前 `await`：缓存命中时开销极小（工具缓存 5 分钟、冲突探测缓存 5 秒），冷启动最坏会多等约 1.5–3s；后续可改为查询创建后并行预热、首轮不阻塞（卡片延后一轮注入）。
- 真机首请求 system 提示词 38.7k 字符的主要占用来自父目录 `AGENTS.md` 等 `ProjectRulesSection` 内容（约 17k 字符），不是环境段；若需继续省 token，建议审查项目规则注入上限/按需加载，而不是只削减环境段。
- MockServer 抓包验证脚本与临时隔离工作目录放在 `.xxx/prompt-probe`（gitignore），未触碰用户真实配置。
