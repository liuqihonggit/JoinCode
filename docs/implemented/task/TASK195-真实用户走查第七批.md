# TASK195 真实用户走查第七批（CLI 参数与信息面板）

- 状态：进行中（2026-12-12）
- 起点基线：`4144393dd`（#990 合入后的 main，分支 `w2` 与其同步）。
- 规矩继承 [TASK194](./TASK194-真实用户走查第六批.md) §1 与 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口（命令 + stdout/stderr + 退出码）、无复现不修、一次一个根因、P1→P3 排序、不删文件、不自动 pull、不并行提交。
- 本批边界：CLI 入口参数错误路径（`slash_call --args-file` 等）与信息面板（`/context`、`/plugins`、`/stats`、`/agents`）的排版/文案；不重复 #986–#990 已修项。

## 1. 问题台账

| # | 真实输入 / 预期 | 修复前实际 | 级别 | 处置 |
|---|-----------------|------------|------|------|
| 1 | `jcc slash_call /model --args-file .xxx/nope.json` 该说「文件不存在」 | 抛 .NET 原文 `Could not find file '…'` 并套「✖ 致命错误」+ 日志路径，像程序崩溃 | P2 | 已修：先判存在性，输出 `参数文件不存在: <path>` exit 1 |
| 2 | `jcc slash_call /model --args-file`（缺值）该报错 | 静默忽略尾随选项，直接按空参执行命令（本次输出模型列表） | P2 | 已修：`--args-file 缺少参数值` + 用法，exit 1 |
| 3 | 同一 `/hooks add <event> <command>` 连写两次 | 两次都报「已添加 Hook」，列表出现两条相同记录，每次工具调用会重复执行 | P2 | 已修：同来源同事件同命令判重，输出「该 Hook 已存在，未重复添加」 |
| 4 | `/plugins` 每次启动顺序不同 | 同一台机器两次运行，工作流插件顺序变化（CSharpLanguage 在首位/末位之间跳），没法对照 | P3 | 已修：按类型 + 名称稳定排序 |
| 5 | `/assistant bogus` 静默显示状态 | 参数拼错也不提示，用户以为切换成功 | P3 | 已修：未知参数提示 + 用法，随后仍回显状态 |
| 6 | `/rewind`、`/mobile`、`/chrome` 的未知参数提示回显 `{"args":"…"}` | 用户输入 `list`，提示里出现 JSON 参数包，像内部错误 | P2 | 已修：统一走归一化参数，提示用户原始输入 |
| 7 | `/workflows list` 顺序每次启动不同 | 与 `/plugins` 同源（字典枚举），对照两次输出无法确认工作流是否变化 | P3 | 已修：按名称排序，与 `/plugins` 一致 |
| 8 | `/stats` 无记录时「会话数 0」却「活跃天数 1」 | 两个数字互相矛盾，用户会怀疑统计坏了 | P2 | 已修：无请求时活跃天数按 0 计 |
| 9 | `/doctor` 的 ripgrep 版本把多行特性矩阵直接拼进面板 | `features:+pcre2` 等行顶到左边界、破坏分节缩进，像面板坏了 | P3 | 已修：版本探测只取首行 |
| 10 | `/fast bogus` 静默显示状态 | 与 `/assistant` 同类：拼错参数无提示，用户以为切换成功 | P3 | 已修：未知参数提示 + 用法，随后仍回显状态 |
| 11 | `/voice bogus` 静默显示状态 | 同上，语音场景下用户会以为已开始/停止录音 | P3 | 已修：未知参数提示 + 用法，随后仍回显状态 |

## 2. 修复落点映射

| # | 落点（文件 / 组件） | 说明 |
|---|---------------------|------|
| 1 | `SlashCommandExecutors.ResolveArgsJsonAsync` | 读取前 `File.Exists` 判定，IO/权限异常转一句可读错误 |
| 2 | 同上 | `HasFlag` + 空值判定尾随 `--args-file`，直接报用法 |
| 3 | `HooksCommand.AddHookAsync`（命令侧） | 加之前查 `GetHooksForEventAsync`，同来源同命令直接返回 |
| 4 | `PluginCommand.ListPluginsAsync` | 汇总后按类型 + 名称排序再渲染 |
| 5 | `AssistantCommand.OnDefaultAsync` | 非空未知参数先提示再走状态分支 |
| 6 | `RewindCommand` / `MobileCommand` / `ChromeCommand` / `ProactiveCommand` | 提示改用归一化后的参数，不再回显原始 JSON |
| 7 | `WorkflowsCommand.ListWorkflows` | 列表按名称排序 |
| 8 | `StatsCommand.MapToStatsData`（两个重载） | 零请求时 `ActiveDays=0`，与 `TotalSessions` 一致 |
| 9 | `DoctorCommand.FirstLine` / `AppendToolCheckAsync` | 版本探测只渲染首行，多行特性矩阵不再破坏版面 |
| 10 | `FastCommand.OnDefaultAsync` | 非空未知参数先提示再走状态分支 |
| 11 | `VoiceCommand.OnDefaultAsync` | 非空未知参数先提示再走状态分支 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|----------|--------|--------|------------------------|
| `--args-file` 文件缺失可读错误 | `jcc slash_call /model --args-file …` | ✅ | `参数文件不存在: .xxx/nope.json` exit 1（修复前 `✖ 致命错误 / Could not find file …`） |
| `--args-file` 缺值报用法 | 同上，选项在末尾 | ✅ | `--args-file 缺少参数值` + `用法: jcc slash_call <cmd> --args-file <path>` exit 1（修复前照常执行 `/model`） |
| `/hooks add` 幂等 | `/hooks add Stop echo once` 连写两次 | ✅ | 第一次 `已添加 Hook: 事件=Stop, 命令=echo once`；第二次 `该 Hook 已存在，未重复添加: 事件=Stop, 命令=echo once`，列表保持一条；`Composition.Tests` 18 项通过（新增 1 个用例） |
| `/plugins` 排序稳定 | `/plugins` 连续运行 | ✅ | 两次输出均为 `AgentRoles → CSharpLanguage → Dream → LlmProviders → McpInit → Telemetry`（修复前顺序随机）；`Composition.Tests` 21 项通过（新增 1 个用例） |
| `/assistant` 未知参数 | `/assistant bogus` | ✅ | 输出 `未知参数: bogus` + `用法: /assistant [on|off|status]` + 当前状态；`AssistantCommandTest` 10 项通过 |
| 未知参数不泄漏 JSON | `/rewind list`、`/mobile bogus`、`/chrome bogus`、`/proactive bogus` | ✅ | 四条均为 `未知参数: <原始输入>`；修复前三条显示 `{"args":"…"}` |
| `/workflows` 排序稳定 | `/workflows list` 连续运行 | ✅ | `AgentRoles → CSharpLanguage → Dream → LlmProviders → McpInit → Telemetry`；`WorkflowsCommandTest` 15 项通过（新增 1 个用例） |
| `/stats` 数字自洽 | `/stats`（隔离目录、无任何会话记录） | ✅ | 修复前 `会话数: 0` + `活跃天数: 1`；修复后 `活跃天数: 0` |
| `/doctor` 面板缩进 | `/doctor`（本机装了 ripgrep 15.2.0） | ✅ | 修复前 `features:+pcre2`、`simd(...)`、`PCRE2 ...` 三行顶格；修复后 `[搜索工具]` 只有一行 `ripgrep: ripgrep 15.2.0 (rev e89fff89ac)`，后续分节缩进正常 |
| `/fast` 未知参数 | `/fast bogus` | ✅ | 输出 `未知参数: bogus` + `用法: /fast [on|off]` + 当前状态；`FastCommandTest` 17 项通过 |
| `/voice` 未知参数 | `/voice bogus` | ✅ | 输出 `未知参数: bogus` + `用法: /voice [on|off|status]` + `语音服务状态: Idle`；`VoiceCommandTest` 12 项通过 |

## 4. 未验证路径与残余风险

- 文件存在但内容非法 JSON 的提示仍由后续授权层统一报（未单独验证）。
- `--args-stdin` 空输入未验证。
