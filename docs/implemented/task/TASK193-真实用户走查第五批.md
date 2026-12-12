# TASK193 真实用户走查第五批（日常命令与自我诊断）

- 状态：已完成（2026-12-12）
- 起点基线：`0c7d5982a`（#986、#987 合入后的 main）。前 4 条真机发现与 #986 重叠，rebase 时按上游实现为准合并；`/code-index` 参数守卫与 #987 完全重叠，本批去重，不重复提交。
- 本轮做过的两次上游 rebase 已全部对齐上游实现；最终提交 11 个，每个都经过编译 + 真机复验。
- 规矩继承 [TASK191](./TASK191-真实用户走查第三批.md) §1 与 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口（命令 + stdout/stderr + 退出码）、无复现不修、一次一个根因、三路径复验、P1→P3 排序、不删文件、不自动 pull、不并行提交。

## 1. 本批额外约束

1. 每条问题先写「输入—预期—实际—证据」，再改代码。
2. 同一命令族的同类问题合并成一个 commit；不同根因分开。
3. 修复后至少跑「成功 / 失败 / 边界」三条路径，并在 §4 记录四元组。
4. 触碰生成器必须 `--no-incremental` 重建；改 CLI 帮助/描述必须重跑 `Gen-UserReferenceDocs.py`。
5. 本批转向「日常真会用到的命令」：自我诊断、会话、配置、目标与计划、导出/分享等；不重复 TASK189–192 已修项。

## 2. 问题台账

| # | 真实输入 / 预期 | 修复前实际 | 级别 | 处置 |
|---|-----------------|------------|------|------|
| 1 | `/skills` 应告诉我在本产品自己的目录里放技能 | 空态只给 `.trae/commands`（别家产品的目录）与 `~/.jcc/commands`；而加载器根本不扫 `.jcc/commands`——按产品名建目录完全不生效 | P2 | 已修：`ProjectCommandDirs` 增加 `.jcc/commands`；空态改为 `.jcc` 优先 + 兼容目录说明；新增加载器契约测试 |
| 2 | `/hooks` 应能读我写在 `settings.yml` 里的 hooks | 用户配置早已是 YAML（ADR 0176），Hook 提供者仍按 JSON 解析：直接往终端打 `fail:` + 完整 .NET 栈帧，且一条 Hook 都读不出来（上游 PR #986 已用 `ConfigTextFormat` 修掉读写；本批 rebase 后保留上游实现） | P1 | 上游已修；本批负责收尾：见第 3、4 条 |
| 3 | `/hooks add` 写回的内容该是用户能看懂的官方格式 | 写回的 hook 带框架内部判别名 `$hook_type`，用户照官方文档改成 `type` 后下次写回又冒出来 | P3 | 已修：`RestoreOfficialDiscriminator` 在写回前把 `$hook_type` 还原成 `type` |
| 4 | `/hooks` 配置写错时要能解释「为什么是空的」 | 读取失败只在 debug 日志里刷栈帧，终端只显示「当前无已配置的 Hook」，用户以为正常 | P2 | 已修：管理器暴露 `GetLoadDiagnostics()`，列表页追加 `⚠ N 个 Hook 配置文件读取失败` + 文件:行号原因；日记载体降为一行 |
| 5 | `jcc slash_call /statusline off` 该按斜杠命令的参数用 | 第二个位置参数被当成 key=value 解析，报「缺少 '=' 分隔符」；`/hooks add X Y`、`/statusline on` 这类整串参数的命令全走不通，只能猜 `args=...` 写法 | P2 | 已修：裸文本（不含 `=`、不以 `{` 开头）原样作为命令参数；`"/statusline on"` 这种连命令带参数粘一起的也按首个空格切开 |
| 6 | `/config sett theme dark` 该告诉我子命令拼错了 | `switch` 的 `default` 直接落到 list：拼错的子命令静默变成「看一眼配置」，用户以为设置成功了 | P3 | 已修：未知子命令输出 `未知操作: sett。用法: /config [get|set|list|remove]…`，不再渲染列表；原「未知 action 回退 list」测试改为反向断言 |
| 7 | `/memory` 该告诉我记忆文件到底在哪 | 自动记忆目录显示 `~/.jcc/memories/`，实际拼成 `~/.jcc/.jcc/memories`（又叠了一次 `.jcc`）；把 `JCC_APP_DATA_FOLDER` 设成绝对路径后，所有描述变成 `~/D:\…`、`./D:\…` | P2 | 已修：目录取 `JccDirectory + memories`（与 `MemoryPaths` 一致）；描述统一由真实路径推导（用户目录→`~/`、项目内→`./`、其余原样） |
| 8 | `/export` 在没有对话时该说「没内容」 | 先写文件再报成功：往当前工作目录落一个只含 `(暂无对话记录)` 的 `conversation-*.txt`，用户点一次仓库就多一个垃圾文件 | P2 | 已修：过滤后无用户/助手消息时只打印 `暂无可导出的对话内容`，不落盘（含 `--clipboard` 与显式文件名） |
| 9 | `/init` 生成的规则该真的被加载 | 写到 `.jcc/project_rules.md`，而 `ProjectRulesLoader` 只扫 `.jcc/rules/`——规则生成完永远不生效；而且模型没写文件也照报「项目规则已生成」 | P1 | 已修：路径统一到 `.jcc/rules/project_rules.md`（与加载器、`/memory` 一致），prompt 与提示语同步；落盘后才报成功，否则提示模型未写入 |
| 10 | `/memory` 里的「用户记忆」该真的进上下文 | `~/.jcc/rules/` 只被 `/memory` 宣传和 `MemoryFreshnessNote` 引用，两个规则加载器都只扫 `~/.codex/rules`——用户按提示写进去的规则永远不生效 | P1 | 已修：`ProjectRulesLoader` 用户规则目录增加 `JccDirectory/rules`（绝对路径，尊重 appdata 覆盖）；新增契约测试 |
| 11 | `/doctor` 在管道里不该吐出一行「1. 关闭」 | 诊断报告套在交互 `Dialog` 里，非交互执行时正文后残留一个空菜单项，像是命令没跑完 | P3 | 已修：非交互直接打印 `环境诊断` + 报告正文，不再创建 Dialog |
| 12 | `/code-index bogus` 打错字不该全量重建索引 | 参数被完全忽略，直接跑 20 多秒的扫描/嵌入；用户以为查了个状态，实际在烧 CPU | P2 | 上游 #987（第六批）已用同一思路修掉：`未知参数 + 用法` 且不重建；本批去重，不再重复提交 |
| 13 | `/tasks detail 9999` 该按「任务不存在」回话 | 裸文本参数被包成单个 `args` 字段后没有再拆词，`detail 9999` 整串被当成子命令 → `未知操作: detail 9999`，同时下面还列着「detail 可用」 | P2 | 已修：`GetSplitArgs` 对「只有一个 args 字符串字段」的裸文本再按空格拆词；新增 4 条拆分契约测试 |
| 14 | `/status`、`/context` 在无会话上下文时该显示占位而非空白 | `会话ID:`、`供应商:`、`当前模型:`、`模型:` 后面直接跟换行，像字段丢了；`slash_call`/MCP 调用必然命中 | P3 | 已修：空值统一渲染为 `-` |

## 3. 修复落点映射

| # | 落点（文件 / 组件） | 说明 |
|---|---------------------|------|
| 1 | `CustomCommandLoader.ProjectCommandDirs`、`SkillsCommand.ListSkillsAsync`、`CustomCommandLoaderTests` | 目录常量用 `AppDataConstants` 拼；空态文案与测试同改，兼容目录不删 |
| 2 | `ConfigTextFormat`（上游 #986） | 读写在 `JsonFileHookConfigurationProvider` 内统一走 YAML↔JSON 转换，不再按扩展名各写一套 |
| 3 | `JsonFileHookConfigurationProvider.RestoreOfficialDiscriminator` | 写回前遍历 `hooks` 子树，删 `$hook_type`、补 `type`；`EditHooksFileAsync` 两条写路径都调用 |
| 4 | `IHookConfigurationManager.GetLoadDiagnostics`、`HooksCommand.WriteLoadDiagnostics`、`LoadHooksAsync` 的 catch | 管理器汇总各 provider 的 `LastLoadError`；命令只在有诊断时打印，空行由它统一收尾 |
| 5 | `SlashCallExecutor.ResolveArgsJsonAsync` / `BuildRawArgsJson` / 内联参数切分、`SlashCommandJsonContext` | 裸文本包成 `{"args":"..."}`（`ChatCommandBase` 取值后还原整串）；JSON 序列化走 source-gen |
| 6 | `ConfigCommand.ExecuteAsync` 的 `default` 分支、`ConfigCommandTest` | 只让 list/ls/空参走列表；其余未知 action 给用法；测试从「回退 list」改为「不再读列表」 |
| 7 | `MemoryCommand.GetMemoryFilePaths` / 新增 `DisplayPath` | 目录常量只叠一次；五行描述全部由真实路径推导，不再手写前缀 |
| 8 | `ExportCommand.ExecuteAsync` / `FilterDialogue`、`ExportCommandTest` | 先算对话再决定导出；空对话直接返回 Warning；占位文案测试改为「不落盘」反向断言 |
| 9 | `InitCommand` 的 `RulesRelativePath` / `EnsureRulesDirectory` / `BuildInitPrompt` | 规则路径与加载器同源；成功提示前用 `fs.FileExists` 校验，未落盘给出 Warning |
| 10 | `ProjectRulesLoader.GetUserRulesDirectoryPaths` 及三处扫描点、`ProjectRulesLoaderTests` | 用户规则目录改绝对路径，加入 `JccDirectory/rules`；`LoadRulesAsync`/`HasRulesFile`/`TryGetRulesFilePath` 共用同一来源 |
| 11 | `DoctorCommand.ExecuteAsync` | 非交互分支直接 `TerminalHelper.WriteLine`（标题 + 正文），仅有 TTY 时才走 Dialog |
| 13 | `ChatCommandBase.GetSplitArgs`、新增 `SlashArgSplitTests` | 仅当 JSON 只有一个 `args` 字符串字段时拆词；键值字段值保持原样；`GetNormalizedArgs` 仍拼回整串 |
| 14 | `StatusCommand.OrDash`、`ContextVisualizer.Render` | 字段值为空白时统一输出 `-`，不改真实数据 |

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|----------|--------|--------|------------------------|
| 项目级自定义命令目录 | `/skills` 空态引导、会话加载器 | ✅ | `jcc slash_call /skills --format text` → `项目级: .jcc/commands/<skill-name>.md` / `用户级: ~/.jcc/commands/<skill-name>.md` / `兼容: .claude/commands、.codex/commands、.trae/commands 同样会被加载`，exit 0；`CustomCommandLoaderTests` 13 passed（新增 `.jcc/commands` 契约用例） |
| YAML 里的 hooks 可读 | `/hooks`（隔离 `JCC_APP_DATA_FOLDER`） | ✅ | `settings.yml` 写 `theme/model/hooks` → `jcc slash_call /hooks --format text` 输出 `[UserSettings] PreToolUse matcher=* → echo hi`，exit 0，无 `fail:`/栈帧 |
| hooks 写入保留其它设置且是官方格式 | `/hooks add` / `remove` | ✅ | `jcc slash_call /hooks add PreToolUse echo-hi` → `theme: dark`、`model: x` 保留，hook 内为 `type: command`（无 `$hook_type`）；`JsonFileHookConfigurationProviderTest` 11 passed、`Guard.Hooks.Tests` 659 passed |
| 配置写错可见 | `/hooks`（坏 YAML） | ✅ | 坏 `settings.yml` → `当前无已配置的 Hook` 后紧跟 `⚠ 1 个 Hook 配置文件读取失败（已跳过）:` + `…settings.yml:3 语法错误: While parsing a node…`，exit 0；`HooksCommandTest` 17 passed（新增诊断用例） |
| 斜杠命令裸参数 | `jcc slash_call /statusline off` / `/hooks add X Y` / `"/statusline on"` | ✅ | 三者均按斜杠命令语义执行：`/statusline` → `状态栏: 已启用` exit 0；`/hooks add PreToolUse echo-hi` → `已添加 Hook…` 并落盘 exit 0；`"/statusline on"` → `状态栏: 已启用` exit 0 |
| config 未知操作 | `/config bogus` / `/config list` | ✅ | `bogus` → `未知操作: bogus。用法: /config [get|set|list|remove] [key] [value]`，exit 0，不再渲染列表；`list` → 仍输出 `当前配置`；`ConfigCommandTest` 32 passed |
| 记忆文件路径可见且可信 | `/memory` | ✅ | 默认：`~/.jcc/rules/project_rules.md`、`./.jcc/rules/project_rules.md`、`./AGENTS.md`、`./CLAUDE.md`、`~/.jcc/memories/`；绝对 `JCC_APP_DATA_FOLDER`：用户/项目记忆与自动记忆都显示真实位置 `./.xxx/ux7/jccdata/...`（不再是 `~/D:\…`）；`MemoryCommandTest` 24 passed |
| 空对话不产出垃圾文件 | `/export`、`/export demo.md` | ✅ | 两者均输出 `暂无可导出的对话内容`，exit 0；执行前后 `conversation-*.txt` 数量 0 → 0；`ExportCommandTest` 13 passed；E2E 脚本断言同步为「暂无可导出」，`ExportCommand_ShouldExportConversation` 本地通过 |
| init 规则落在被加载的目录 | `/init quick`、`/init` | ✅ | 隔离项目 `.xxx/ux9/proj`：`/init quick` 报 `✓ 创建 …/rules/project_rules.md`（此前是 `.jcc/project_rules.md`）；`ProjectRulesLoaderTests.LoadRulesAsync_DotJccRules_Should_Load` 固定 `.jcc/rules/project_rules.md` 可被加载；`/init` 全量模式因共享 Hub 无可用模型超时，走到新分支前已由 `fs.FileExists` 兜底（未落盘不报成功） |
| 用户级 `.jcc/rules` 进上下文 | `/memory` 宣传的用户记忆、规则加载器 | ✅ | `ProjectRulesLoaderTests` 22 passed（新增 `LoadRulesAsync_UserJccRulesDir_Should_Load`：mock 命中 `JccDirectory/rules/user_rules.md` 时返回其内容） |
| doctor 非交互无残留菜单 | `/doctor` | ✅ | `jcc slash_call /doctor --format text` 首行 `环境诊断`、末行 `并行实例: 8 (自动, CPU/2)`，exit 0；`^\s*1\. 关闭` 匹配数 0（修复前为 1）；`DoctorCommandTest` 7 passed |
| 多段裸参数正确拆分 | `/tasks detail 9999`、`/tasks kill 9999`、`/tasks bogus`、`/model gpt-4o-mini` | ✅ | 前两者 `未找到任务: 9999`；`bogus` → `未知操作: bogus` + 可用操作；`/model` 仍按模型名解析；`SlashArgSplitTests` 4 passed |
| 空字段有占位 | `/status`、`/context` | ✅ | `/status`：`会话ID: -`、`供应商: -`、`当前模型: -`（其余字段不变）；`/context`：`模型: -`；`StatusCommandTest`/`ContextVisualizer`/`ContextCommand` 共 17 passed |

## 5. 未验证路径与残余风险

- 交互式 TUI 与 GUI 未在本批实操。
- 需要真实模型的对话回合不列为验收条件（`/init` 全量模式因此在共享 Hub 上只能验到超时分支）。
- rebase 到 `0c7d5982a` 后复验：`/memory`、`/doctor`、`/tasks detail 9999`、`/code-index bogus`、`/export` 输出与表中一致；Host.Tests 1549、Composition.Tests 1289、Guard.Config.Tests 1527、Guard.Hooks.Tests 659、Integration.Tests 524（跳过 1）全绿。
