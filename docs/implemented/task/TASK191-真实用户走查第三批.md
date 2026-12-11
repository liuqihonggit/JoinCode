# TASK191 真实用户走查第三批（CLI 契约与错误路径）

- 状态：待合并（2026-12-11；17 个提交，分支 `w2`，目标 `main`）
- 起点基线：`353add092`；开始时 `git status --short --branch` 为 `## w2...origin/w2`，无未提交变更；备份 `.xxx/ux-20261211-baseline.bundle` 已 `git bundle verify`。
- 依据：[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)（可用性 → 统一结构 → 易用性/审美）、[ADR 0080](../adr/engineering_ci_test/0080-manual-exe-testing-guide.md)、[ADR 0185](../adr/engineering_ci_test/0185-defense-in-depth-acceptance-method.md)、[ADR 0194](../adr/engineering_ci_test/0194-test-only-key-points-policy.md)。
- 范围：CLI 首跑、参数解析边界、子命令输出契约（JSON/错误/退出码）、工具与经验库命令的错误文案；不把未实操的 TUI 视觉、GUI 与未触达工具标为通过。

## 1. 本批硬规矩

1. **只认真实入口**：每条结论必须有 `jcc.exe` 的命令、stdout/stderr 分离、退出码；单测通过不算验收。
2. **无复现不修**：先在台账写「输入—预期—实际—证据」，同一根因合并成一个 commit；修不动的记「待观察」。
3. **一次一个根因**：提交信息写清症状、根因、修法，不夹带无关重构。
4. **三路径复验**：成功、失败、边界（空参/缺值/未知选项）各跑一次；未测路径单列，不冒充已验收。
5. **排序只看用户损失**：P0 任务不可完成/假成功/数据或凭据风险 → P1 契约不一致（退出码、JSON、默认格式）→ P2 误导或多一步 → P3 文案审美。
6. **安全与纪律**：不删文件（归档 `.xxx`）、不 `git pull`、不并行提交；每个 commit 前编译，推送前跑受影响测试组。

## 2. 走查事实与问题台账

| # | 真实输入 / 预期 | 修复前实际 | 级别 | 处置 |
|---|-----------------|------------|------|------|
| 1 | `jcc -p --await 5` 应报「-p 缺值」，不能把 `--await` 当提示词 | 提示词被赋成 `--await`，随后 `5` 被判「未识别的参数」，报错指向错误位置；`-r`/`--model` 同 | P1 | 已修：生成器取值遇到已知选项即报缺值 |
| 2 | `jcc -p ""` 应快速报空提示词 | 空提示词使 `IsNonInteractiveMode=false`，进入全屏交互并无限等待（曾把执行端卡掉线）；`--await` 下只能等到 1234 | P1 | 已修：显式 `-p/--prompt` 空值在启动前报 `ARG_PROMPT_EMPTY` |
| 3 | `jcc mcp_search --json`、`jcc mcp_search git --json --bad-flag` 应输出结构化错误 | stderr 纯文本「用法…」「error: 未知选项…」，stdout 为空；`slash_list --json --bad` 同 | P1 | 已修：子命令用法/未知选项错误在 JSON 模式走统一错误包 |
| 4 | `jcc -p hi --json-schema "{not json"` 应拒绝非法 Schema | 只打一条 `fail: [StructuredOutput] JSON Schema 验证失败` 日志，随后照常请求模型 | P1 | 已修：启动期校验，非法 Schema 在请求模型前终止（exit 2） |
| 5 | `jcc -r 不存在 --json` 的下一步应是会话列表 | `hint: 请使用 /history 查看可用会话列表`；`/history` 是当前对话历史，不是可恢复会话列表 | P2 | 已修：改为 `/session list` |
| 6 | `jcc tool bogus`、`jcc tool help bogus`、`jcc experience` 的错误应只讲用户动作 | 文案泄漏「CliToolCommand 动作分发层拦截」「节点查找层拦截」「experience 参数层拦截」等内部层名，共 20+ 处 | P2 | 已修：统一去掉内部层名与实现术语，保留正确写法 |
| 7 | `jcc -h options` 的 `--format` 说明应能预测实际输出 | 写「默认 text」，但 `mcp_search`/`mcp_schema`/`mcp_call`/`mcp_list`/`slash_list` 默认输出 JSON（ADR 0069 决策 6），`tool tree` 又是纯文本 | P2 | 已修：改为「默认由各命令决定」，不再给错误默认值 |
| 8 | `jcc schema --json --bad` 应拒绝未知选项 | 静默忽略 `--bad`，仍输出 6796 字节 schema，exit 0 | P2 | 已修：未知选项按统一错误包拒绝，exit 1 |
| 9 | `jcc mcp_call echo` 的「是否想用」应只给真正相近的工具 | 建议 `edit`（4 字名改 3 个字），误导用户；`jcc tool help bogus` 还建议 `tools` | P2 | 已修：距离 3 仅当名字足够长（改动≤一半）才建议 |
| 10 | `jcc tool find git` 的输出应可直接阅读 | 提示文字原样带 Markdown 反引号：`命中 4 个节点（\`-h\` 看该组完整参数）:` | P3 | 已修：改为「节点 exe 加 -h 看完整参数」 |
| 11 | `jcc mcp_schema git_status --format text` 的示例应能直接复制执行 | PowerShell 行 `--% "{"working_dir":"<string>"}"` 内层引号未转义；实测该写法报「缺少 '=' 分隔符」。Cmd 行同样未转义 | P3 | 已修：PowerShell/Bash 用单引号包整段 JSON，Cmd 用 `\"`，三种写法均已实测 |
| 12 | `jcc -h bogus` 应让脚本识别帮助主题不存在 | 打印「未知主题: bogus」后 exit 0；`jcc -h schem` 只给拼写建议也 exit 0 | P2 | 已修：未知主题与仅拼写建议均返回 3 |
| 13 | `jcc mcp_search` 无参应给出搜索/列表两条下一步 | 只有一行 `用法: jcc mcp_search <query> [--json]`；默认 JSON 模式下提示也仅有这一句 | P3 | 已修：用法行内补示例与 `mcp_list`，JSON/文本两种模式都能看到 |
| 14 | 致命配置错误应显示为错误而非警告 | `jcc -p hi --json-schema "{not json"` exit 2，却打印「⚠ 警告: 配置项 …」，随后才写「请检查配置」；JSON 模式 hint 变成「期望值: 请检查…」 | P2 | 已修：统一 `✖ [CONFIG_INVALID_VALUE]` 结构化块，文本/JSON 同源，去掉「期望值」误用 |
| 15 | 首次运行未选供应商时应给出可执行指引 | `jcc -p hi` 先出内部英文行 `[WARN] Provider Vendor 为空 — Hub 模式下配置尚未从 Hub 加载…`，再出 `✖ 致命错误 未知的 Provider ''…`（空引号），用户不知道该登录 | P2 | 已改：空供应商→结构化错误 + `/login`／`JCC_VENDOR` 指引；内部通知降为调试日志。Hub 接管配置后该路径未复验 |

## 3. 修复映射（随提交填写）

| 问题 | 落点 | 决策 |
|------|------|------|
| 1 | `modules/generators/cli_option_generator/CliOptionGenerator.cs` | 取值前检查下一个 token 是否为已知选项；已知选项即报「需要一个值」，错误文案中文化 |
| 2 | `modules/apps/cli/core/commands/core/Program.cs` | 显式 `-p/--prompt` 且值为空白 → `ARG_PROMPT_EMPTY`，结构化模式输出 JSON |
| 3 | `FlatSubCommandRouter` + MCP/Slash/Tool 子命令 | 新增统一 `WriteUsageError(args, ...)`，按 JSON 模式输出统一错误包 |
| 4 | `McpInitModule` / 启动参数校验 | 非法 Schema 抛配置错误，不再静默降级 |
| 5 | 会话恢复错误提示 | 指到 `/session list` |
| 6 | `CliToolCommand` / `ExperienceCommand` | 删除内部层名，保留用户可执行的下一步 |
| 7 | `CliArg.cs` `--format` 描述 | 不再声称统一默认值，改由各命令说明 |
| 8 | `SchemaCliCommandNode` | 接入 `DetectUnknownOptions`，未知选项不再静默 |
| 9 | `ToolNameResolver.ComputeNameSimilarity` | 距离 3 且改动超过名字一半时不再算建议；距离 1–2 保留 |
| 10 | `CliToolCommand` find 文案 | 去反引号 |
| 11 | `ShellCallExampleBuilder` | PowerShell/Bash 单引号、Cmd 反斜杠转义；引号提示同步改正 |
| 12 | `ApplicationBuilder.ShowHelp` + `Program` | `ShowHelp` 返回是否命中；未命中/仅建议 → 退出码 3 |
| 13 | `McpSearchCommand` 用法 | 单行用法内补示例与 `mcp_list`，不依赖文本模式 |
| 14 | `Program` 配置异常捕获 + `CliErrorCatalog` | 文本模式改用 `ErrorConsole.StructuredError`；新增 `ConfigInvalid(message, hint)` 避免二次拼「配置项」；`ConfigInvalidValue` 委派 |
| 15 | `NonInteractiveApiKeyCheckStep` / `SettingsMapper` | 空供应商区分文案并指向 `/login`；内部 `WriteNotice` 降 `WriteLine` |

## 4. 四列验收表（真机结果，随修复填写）

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|----------|--------|--------|------------------------|
| 生成器缺值判定（末尾或下一个 token 是已知选项） | 全部 `AcceptsValue` 选项：`-p/-r/--model/--await/--format` 等 | ✅ | `jcc -p --await 5` → `✖ [ARG_PARSE_ERROR] -p 需要一个值（下一个参数 --await 是选项）`，exit 3；`jcc -r --json` → `-r 需要一个值（下一个参数 --json 是选项）`，exit 3；`jcc --model --version` → `--model 需要一个值（下一个参数 --version 是选项）`，exit 3；正常路径 `jcc --version` exit 0、`jcc rg "enum CliArg" ... -n` 命中 `CliArg.cs:7` exit 0 |
| 显式空值快速失败 | `-p/--prompt`、`-r/--resume` | ✅ | `jcc -p ""` 与 `jcc -p "   "` 均立刻 exit 3：`-p/--prompt 需要一个非空值…`；`jcc --json -p ""` stdout 输出 `{"ok":false,"error":{"code":"ARG_PARSE_ERROR"…}}`，stderr 空；`jcc -r ""` → `-r/--resume 需要一个非空会话标识：用 /session list 查看可恢复会话`，exit 3 |
| 子命令错误结构化 | `mcp_search` / `mcp_schema` / `mcp_list` / `mcp_call` / `slash_list` / `slash_schema` | ✅ | `jcc mcp_search git --json --bad-flag` → stdout `{"ok":false,"error":{"code":"ARG_PARSE_ERROR","message":"未知选项 '--bad-flag'"…}}`，exit 1，stderr 空；`jcc mcp_schema --json` → `message":"用法: jcc mcp_schema <tool> [--json]"`；`jcc mcp_list --json --bad`、`jcc slash_list --json --bad`、`jcc slash_schema --json` 同样结构化；文本模式 `jcc mcp_search --format text` 仍把用法写 stderr、stdout 空 |
| 非法 `--json-schema` 启动期拒绝 | 引擎启动 `McpInitModule.ConfigureAsync` | ✅ | `jcc -p hi --json-schema "{not json" --await 20` → stderr `✖ [CONFIG_INVALID_VALUE] 配置项 'json-schema' 的值无效: JSON Schema 无效（$: 无效的JSON Schema…）` + `💡 请检查配置文件或环境变量后重试`，exit 2；stdout 空；未进入 `[AI助手] 开始处理`（修复前只打一条后台日志后继续请求模型） |
| 会话恢复失败提示 | `-r/--resume` → `RESOURCE_SESSION_NOT_FOUND` | ✅ | `jcc --json -r definitely-no-such-session --await 10` → `{"ok":false,"error":{"code":"RESOURCE_SESSION_NOT_FOUND","message":"会话 'definitely-no-such-session' 不存在","hint":"在 jcc 交互界面输入 /session list 查看可恢复会话"…}}`，exit 5 |
| 错误文案去内部层名 | `CliToolCommand` 全部错误出口、`ExperienceCommand` 全部错误出口 | ✅ | `jcc tool find` → `缺少查询关键词。` + 正确写法，exit 2；`jcc tool bogus` → `未知动作 'bogus'。` + 可用动作 + 正确写法，exit 2；`jcc tool help bogus` → `未找到节点 'bogus'。是否想用: tools？`，exit 1；`jcc tool call tools nope` → `分组 'tools' 内没有工具 'nope'。` + `该分组共 18 个工具（其中 9 个以独立进程运行）。`，exit 2；`jcc experience` → `缺少动作（experience reflect|propose|round|effective）。`，exit 1；`jcc experience propose` → `propose 缺少 --cue。`，exit 1。全文 `rg "拦截"` 仅剩一处代码注释 |
| `--format` 帮助如实描述 | `-h options` 输出 | ✅ | 修复前 `--format` 行写「默认 text」，但 `jcc mcp_list` 首行即 `{"ok":true,...}`（JSON）、`jcc tool tree` 首行 `CLI 工具节点目录:`（文本）；修复后 `jcc -h options` → `--format <值> 输出格式 (text/json/ndjson)；默认由各命令决定`，exit 0；`jcc mcp_list --format text` → `agent (15):` 首行，exit 0 |
| `schema` 拒绝未知选项 | `SchemaCliCommandNode` / `jcc schema` | ✅ | `jcc schema --json --bad` → stdout `{"ok":false,"error":{"code":"ARG_PARSE_ERROR","message":"未知选项 '--bad'"…}}`，exit 1，stderr 空；`jcc schema --format text --bad` → stderr `error: 未知选项 '--bad'` + 命令回显，exit 1；成功路径 `jcc schema --json` 与 `jcc schema` 仍输出 6796 字节 schema，exit 0 |
| 工具名建议去噪 | `ToolNameResolver` → `mcp_call` / `tool help` 建议 | ✅ | `jcc mcp_call echo` → `未找到工具: echo（用 jcc mcp_list 查看已注册工具）`，不再建议 edit；`jcc mcp_call eidt` → 仍建议 `edit`；`jcc tool help bogus` → 不再建议 tools；`jcc tool help toolz` → 仍建议 tools。`dotnet test --filter ToolCallRepairServiceTests`：104 通过 0 失败（含新增 echo→edit 回归用例） |
| `tool find` 文案去 Markdown 记号 | `CliToolSearch` | ✅ | `jcc tool find git` → `命中 4 个节点（节点 exe 加 -h 看完整参数）:`，退出码 0，全文不再出现反引号 |
| shell 调用示例可直接复制 | `ShellCallExampleBuilder` → `mcp_schema --format text` | ✅ | 修复后输出 `PowerShell: jcc mcp_call git_status '{"working_dir":"<string>"}'`、`Cmd: ... "{\"working_dir\":\"<string>\"}"`；实测 PowerShell 单引号写法 `jcc mcp_call git_status '{"working_dir":"D:/project/w2"}'` → `{"ok":true...}` exit 0；cmd 脚本同款转义 → `{"ok":true...}` exit 0；修复前 `--% "{"..."}"` 写法实测 → `{"ok":false,...缺少 '=' 分隔符}` exit 1。`ToolCallRepairServiceTests` 104 通过 |
| 帮助未知主题退出码 | `ApplicationBuilder.ShowHelp` / `Program` | ✅ | `jcc -h bogus` → 打印 `未知主题: bogus` + 概览，exit 3；`jcc -h schem` → 拼写建议，exit 3；`jcc -h`、`jcc -h options`、`jcc -h gh`、`jcc mcp_call --help` 均 exit 0，stdout 正常 |
| `mcp_search` 无参给出下一步 | `McpSearchCommand` | ✅ | `jcc mcp_search`（默认 JSON）→ `{"ok":false,..."message":"用法: jcc mcp_search <query> [--json]；示例: jcc mcp_search git；列出全部工具: jcc mcp_list"...}`，exit 1；`jcc mcp_search --format text` → stderr 同一句，exit 1；`jcc mcp_search git --format text` 正常返回 14 条匹配，exit 0 |
| 配置错误按错误呈现 | `Program` 三处配置异常 + `CliErrorCatalog` | ✅（部分路径未触发） | 文本：`jcc -p hi --json-schema "{not json" --await 20` → stderr `✖ [CONFIG_INVALID_VALUE]  配置项 'json-schema' 的值无效: JSON Schema 无效（…）` + `💡 请检查配置文件或环境变量后重试`，无「⚠ 警告」，exit 2；JSON：`jcc --json -p hi --json-schema "{not json"` → stdout `{"ok":false,"error":{"code":"CONFIG_INVALID_VALUE","message":"配置项 'json-schema' 的值无效: …","hint":"请检查…"}}`，exit 2，stderr 空。URI/协议两个分支被 Provider 校验先行拦截，未取得真机证据（见 §5） |
| 首次运行供应商指引 | `NonInteractiveApiKeyCheckStep` / `SettingsMapper` | ⚠ 代码完成，未验收 | 修复前实测（本机 Hub 尚未接管配置时）：`jcc -p hi` → stderr `[WARN] Provider Vendor 为空 — Hub 模式下配置尚未从 Hub 加载，跳过 Provider 验证` + `✖ 致命错误 未知的 Provider ''…`。修复后同环境被共享 Hub 的配置/凭据接管（输出 `[HUB] AgentHubServer 已启动`，exit 1234 超时），无法再触发空供应商路径；`Guard.Config.Tests` 1524 通过 |

## 5. 未验证路径与残余风险

- 真实交互式 TUI 全屏渲染、GUI 未在本批实操；相关结论不外推。
- 需要真实模型的完整对话回合未在本批作为验收条件（本机凭据/上游状态不可控）。
- `Program` 的 `UriFormatException` / 不支持的 scheme 两个配置错误分支：`JCC_ENDPOINT="http://[bad"` 与 `ftp://example.com/v1` 都先被 Provider 校验拦下（输出「未知的 Provider ''」），未走到这两个 catch；代码改动与 `ConfigurationException` 分支同源，但未取得独立真机证据。
- 首次运行空供应商文案：本机 3457 端口由另一会话的 Hub 占用，`jcc -p hi` 会从 Hub 取到凭据并进入真实请求（exit 1234），空供应商路径无法复现；改动仅涉及提示文案与日志级别，编译 0 警告 0 错误，`Guard.Config.Tests` 1524 通过，但缺目标路径真机证据。

## 6. 提交清单（17 个，基线上已合并的 main 提交不在列）

1. `c19b1696c` docs: 走查第三批硬规矩与问题台账
2. `0dd27447c` fix: 选项缺值不再吞掉后续选项
3. `d59e86f26` fix: 空提示词与空会话标识快速失败
4. `558aec83b` fix: 子命令 JSON 模式错误统一结构化输出
5. `20a30983a` fix: 非法 JSON Schema 在请求模型前终止
6. `0bd9014be` fix: 会话恢复失败指向会话列表而非对话历史
7. `9f24b554c` fix: 工具与经验命令错误文案去掉内部层名
8. `5be68efd5` fix: format 帮助不再声称统一默认 text
9. `e89c057b6` fix: schema 子命令不再静默忽略未知选项
10. `3dc983a66` fix: 工具名建议不再把远距离名字当拼写错误
11. `1c39f22ab` fix: tool find 提示不再带 Markdown 反引号
12. `7fe5d38fb` fix: shell 调用示例改为可直接复制的引号写法
13. `57a999c01` fix: 帮助主题不存在时返回参数错误退出码
14. `86332d28f` fix: mcp_search 无参时给出可执行的下一步
15. `152e8ba03` fix: 致命配置错误按结构化错误呈现
16. `2f10e3ff6` test: 非法 schema 用例改为期望配置错误
17. `ab98ac5bb` fix: 首次运行缺少供应商时给出登录指引

## 7. 验证汇总

- 编译：`dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-restore` → 0 警告 0 错误（改生成器 `CliOptionGenerator` 时用 `--no-incremental` 全量重建）。
- `Integration.Tests --filter ToolCallRepairServiceTests`：104 通过 0 失败。
- `Host.Tests`：1534 通过 0 失败（含修正后的 `McpInitModuleTests`）。
- `Guard.Config.Tests`：1524 通过 0 失败。
- `Composition.Tests`：1229 通过 0 失败。
- 真机验收均按「命令 / stdout / stderr / 退出码」四元组记录在 §4；未取得证据的路径单列在 §5。
