# TASK192 真实用户走查第四批（参数边界与首跑一致性）

- 状态：进行中（2026-12-12）
- 起点基线：`382cd2496`（PR #978 合并后的 main），分支 `w2` 与 `origin/main` 同步。
- 规矩继承 [TASK191](./TASK191-真实用户走查第三批.md) §1 与 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口（命令 + stdout/stderr + 退出码）、无复现不修、一次一个根因、三路径复验、P1→P3 排序、不删文件、不自动 pull、不并行提交。
- 范围：参数非法值、未知子命令、帮助与实现的默认值一致性、首跑引导；不重复 TASK189/190/191 已修项。

## 1. 本批额外约束

1. 每条问题先写「输入—预期—实际—证据」，再改代码。
2. 同一命令族的同类问题合并成一个 commit；不同根因分开。
3. 修复后至少跑「成功 / 失败 / 边界」三条路径，并在 §4 记录四元组。
4. 触碰生成器必须 `--no-incremental` 重建；改 CLI 帮助/描述必须重跑 `Gen-UserReferenceDocs.py`。

## 2. 问题台账

| # | 真实输入 / 预期 | 修复前实际 | 级别 | 处置 |
|---|-----------------|------------|------|------|
| 1 | `jcc bogus` 应显示为参数错误 | exit 3，但输出「⚠ 警告: 未识别的参数…」，把致命错误降级成警告 | P2 | 已修：文本模式改走 `ErrorConsole.StructuredError` |
| 2 | agent shell 内嵌套启动应给出可执行指引 | exit 126，输出「⚠ 警告: [CLI-AUTH] denied \| launcher: jcc \| layer: Host.Launcher \| reason…」，内部层名直出；hint 还误导到 `--permission-mode` | P2 | 已修：结构化 `CONFLICT_PERMISSION_DENIED`，hint 改为 `JCC_ALLOW_NESTED_LAUNCH=1` |
| 3 | `jcc -h exit` 应列出脚本能碰到的全部退出码 | 只列 0/1/2/3/4/10/11/12/130/1234，漏 5（会话恢复失败）、13（子进程异常退出）、1240-1244（各类超时）；`ExitCode` 枚举里都有，脚本作者只能翻源码 | P2 | 已修：`JccExitCode` 补 7 个成员 + 一条覆盖测试 |
| 4 | `jcc --dump-profile <错值>` 应报参数错误 | exit 3，但输出「⚠ 警告: Profile 'not-a-profile' 不存在…」；警告读起来像「程序照常运行」，实际紧接着就退出了 | P3 | 已修：改 `StructuredError(ArgParseError(...))` |
| 5 | `jcc --json tool find read` 应输出 JSON（`--json` 帮助承诺「子命令生效」） | 输出人类文本、exit 0；脚本直到 jq 解析失败才发现。`experience`/`slash_call` 同样；反向的 `jcc --format text schema` 仍输出 JSON | P2 | 已修：固定格式命令在子命令分发前提示「该选项不生效」，退出码不变 |
| 6 | `jcc bridge --help` 应说明 bridge 是否可用 | 直接落成全局总览、exit 0；前面那个拼错/不存在的裸位置参数被静默丢掉，和 `jcc bridge`（exit 3）自相矛盾 | P2 | 已修：`--help` 无主题时取首个裸位置参数当主题 → 未知主题/斜杠命令提示 + 建议 |
| 7 | `jcc --json --version` 应输出 JSON（`--json` 覆盖子命令与非交互模式） | 仍输出两行人类文本，脚本要判断版本只能正则抓字符串 | P3 | 已修：结构化信封 `{"ok":true,"data":{"version","runtime"}}` |
| 8 | 未知斜杠命令的拼写建议应可信 | `slash_schema bogus` 建议 `/logout`（5 字改 3 个，正好半个词）；`slash_schema zg` 建议 `/??`、`/tag`（2 字全错） | P3 | 已修：距离 3 改为严格要求小于半个词；≤3 字输入的距离 2 只接受同字母换序 |
| 9 | `jcc rg` 参数错误应与「没有匹配」区分 | 缺 pattern / 未知选项 / 路径非法全部 exit 1，与「无匹配」同码；帮助里还把超时写成 2（实际 124），`jcc-rg --help` 也是 1 | P3 | 已修：用法错误统一 2，帮助/退出码说明对齐实际（0/1/2/124） |
| 10 | `jcc -h env （未知分类）`、`jcc -h scenario （未知名）` 应与 `-h bogus` 同口径 | 打印「未知分类/未知情景模式」但 exit 0，脚本以为帮助查到了 | P3 | 已修：未知子页返回 false → exit 3；合法子页仍 0 |
| 11 | `jcc prompt --section`（拼错段落名）应给近邻 | 只打印「未找到」+ 49 个段落全量清单，用户要自己肉眼找 | P3 | 已修：先给 `是否想用: tools, tone?` 再列全量 |
| 12 | `jcc -h options` 各列应对齐 | 带值选项的描述比不带值的多缩进一列（「值」全角占两列，`PadRight` 按字符数补），整页参差 | P3 | 已修：生成器按显示宽度补齐（CJK 计两列） |
| 13 | JSON 默认命令的用法文案应说明怎么要文本 | `mcp_search`/`mcp_schema`/`slash_schema` 缺参提示写 `[--json]`，但默认就是 JSON；用户想读文本不知道要加 `--format text` | P3 | 已修：三处用法改为 `[--format text]（默认输出 JSON）` |
| 14 | 从 `tool base` 抄名字查帮助会走进死路 | `jcc tool base` 列了 `read`，照抄 `jcc tool help read` 只说「未找到节点 'read'」，还让去 `tool find` 找节点 ID——基础工具不在节点组里 | P2 | 已修：识别 base.yaml 工具后直说「是基础工具，不是节点」并给 `tool call read --help` / `mcp_schema read` |

## 3. 修复映射

| 问题 | 落点 | 决策 |
|------|------|------|
| 1 | `Program` 未知位置参数分支 | 与空值/JSON 分支同源，统一 `StructuredError(ArgParseError(...))` |
| 2 | `Program` 授权拒绝分支 + `CliErrorCatalog.ConflictPermissionDenied` | 文本/JSON 同源；删内部 `[CLI-AUTH]` 行；hint 指向真实开关 |
| 3 | `JccExitCode`（帮助镜像枚举）+ `Host.Tests` | 帮助清单是手写镜像，靠测试守同步；不改成运行时反射枚举，避免启动期反射与 NativeAOT 剪裁风险 |
| 4 | `Program.Diagnostics.DumpProfileInfo` | 致命错误统一走 `StructuredError`，保留可用 Profile 清单 |
| 5 | 新增 `CliCommands.FixedOutputContract` + `Program.ExecuteSubCommandAsync` | 不改成报错：命令本身能跑，只是格式不符预期，报错会把「能用」变「不能用」；改为先提示再照常执行。只检测子命令**之前**的前置参数，避免把 `jcc tool call <tool> --json` 里的工具参数误判成全局选项 |
| 6 | `Program` 帮助分支 | 复用既有 `ShowHelp` 主题通道（已内含斜杠命令提示与近名建议）；复用 `FindUnexpectedPositional` 精确跳过选项值，避免 `-p hi --help` 误报 |
| 7 | `ApplicationBuilder.ShowVersion(bool)` + `CliVersionResult` + `CliOutputJsonContext` | 走泛型信封而不是手拼字符串；DTO 必须注册进 JSON 上下文（AOT 剪裁），由序列化测试守 |
| 8 | `ToolNameResolver.ComputeNameSimilarity` | 一处修两类噪声：距离 3 的「半个词」判定改为严格小于；短名距离 2 只认同字母换序（`gti→git` 保住，`zg→tag` 去掉） |
| 9 | `modules/tools/rg/RgSubCommand.cs` | 不引入新枚举：沿用 rg 约定 0/1/2，超时保持既有 124；`ParseArgs` 的 null 用 `-h/--help` 区分成功与用法错误 |
| 10 | `ApplicationBuilder.ShowEnvironmentVariables` / `ShowScenarioDetail` 返回 bool | 帮助子页沿用主题层的 bool 协议（false → exit 3），与 `-h bogus` 一致；同时删掉 `ShowVersion` 上方重复的 `<summary>` |
| 11 | `PromptPrintCommand` 未知段落分支 | 复用 `LlmJsonHelper.SuggestToolNames`（与斜杠/工具建议同一套阈值），不新增第二套相似度实现 |
| 12 | `CliOptionGenerator` 短帮助/分类帮助 | 生成期就补好空格，运行期零成本；宽字符判定用常用区段近似，不做完整 Unicode East Asian Width 依赖 |
| 13 | `McpSearchCommand` / `McpSchemaCommand` / `SlashCommandExecutors` 用法串 | 命令本身已支持 `--format text`，只改提示，不动行为 |
| 14 | `CliToolCommand.RunHelpAsync` | 未知节点前先查 `BaseToolRegistry`，只在命中基础工具时换文案；未知/未授权/未启用三条既有分支不动 |

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|----------|--------|--------|------------------------|
| 未知位置参数结构化 | `jcc bogus` | ✅ | `jcc bogus` → stderr `✖ [ARG_PARSE_ERROR] 未识别的参数: bogus（…）；💡 使用 --help 查看可用选项`，exit 3；`jcc --json bogus` → stdout `{"ok":false,"error":{"code":"ARG_PARSE_ERROR","message":"未识别的参数: bogus…"}}`，exit 3，stderr 空 |
| 嵌套启动拒绝结构化 | `JCC_CLI_AUTH_PIPE` 已设置时的 `jcc -p` | ✅ | `JCC_CLI_AUTH_PIPE=fake-pipe jcc -p hi --await 3` → stderr `✖ [CONFLICT_PERMISSION_DENIED] 操作被权限拒绝: 当前 agent shell 不允许启动新的 jcc 会话…；💡 确认需要启动新会话时，设置 JCC_ALLOW_NESTED_LAUNCH=1 后重试`，exit 126，无 `[CLI-AUTH]`/`layer:` 字样 |
| 退出码帮助补全 | `jcc -h exit` | ✅ | 修复前 10 行 → 修复后 17 行，`5/13/1240/1241/1242/1243/1244` 全部在列，exit 0；`ExitCodeHelpCoverageTests` 1 passed |
| dump-profile 错误结构化 | `jcc --dump-profile` | ✅ | `--dump-profile not-a-profile` → stderr `✖ [ARG_PARSE_ERROR] 未知 Profile 'not-a-profile'。可用 Profile: base, ci, headless, sdk；💡 使用 --help 查看可用选项`，exit 3；`--dump-profile base` → 首行 `═══ Profile: base ═══`，exit 0 |
| 固定格式命令不再静默忽略选项 | `tool`/`experience`/`slash_call`/`schema` 的前置 `--json`/`--format` | ✅ | `--json tool find read` → stderr `⚠ 警告: tool 固定输出文本（供人和 agent 直接阅读），--json/--format 对它不生效…` + 正常文本，exit 0；`--format text schema` → 同类提示 + JSON，exit 0；`--json schema`、`--json mcp_list` 无提示（未误报）；`FixedOutputContractTests` 9 passed |
| 未知命令 + `--help` 不再静默回总览 | `jcc <拼错命令> --help` | ✅ | `jcc schem --help` → `未知主题: schem。是否想用: schema?…`，exit 3；`jcc bogus --help` → `未知主题: bogus` + 总览，exit 3；`jcc bridge --help` → `/bridge 是斜杠命令：Bridge 远程控制管理 / 在 jcc 交互界面输入 /bridge；查看参数: jcc slash_schema /bridge`，exit 0；`jcc -p hi --help` 仍只显示总览（未误报） |
| 版本支持结构化输出 | `jcc --json --version` | ✅ | `--json --version` → `{"ok":true,"data":{"version":"1.0.0.0","runtime":"10.0.9"},"schema_version":"1"}`，exit 0；`--format ndjson --version` 同样结构化；裸 `--version` 仍是两行文本；`CliOutputEnvelopeTests` 34 passed |
| 斜杠命令建议去噪 | `jcc slash_schema`（错名） | ✅ | `bogus` → 无建议；`zg` → 无建议；`/comapct` → `是否想用: /compact, /commit?`；`/comap` → `/compact`；`/hepl` → `/help`；`ToolCallRepairServiceTests` 105 passed（含既有 `gti→git` 用例） |
| rg 退出码语义 | `jcc rg` 各路径 | ✅ | 无参数 → 2；无匹配 → 1；有匹配 → 0；未知选项 → 2；`jcc-rg.exe --help` → 0；帮助文本退出码段改为 0/1/2/124 |
| 帮助子页未知值非零退出 | `jcc -h env （分类）` / `jcc -h scenario （名称）` | ✅ | `-h env 不存在的分类` → `未知分类: 不存在的分类` + 可用分类，exit 3；`-h env 认证` → 列出 `JCC_ENABLE_OAUTH`，exit 0；`-h scenario nope` → `未知情景模式: nope`，exit 3；`-h scenario desktop`、`-h scenario`、`-h env`、`-h exit` 均 exit 0 |
| prompt 段落拼写建议 | `jcc prompt --section`（拼错） | ✅ | `--section tols` → `是否想用: tools, tone?` + 现有段落清单，exit 1；`--section bogus` → 无建议、仅清单；`--section TOOLS` 仍正常打印全文，exit 0 |
| 选项帮助列对齐 | `jcc -h options` | ✅ | 重建后 `-r, --resume <值>` 与 `--pipe <值>`、`-c, --continue` 描述列一致（4+40 显示列），全页不再参差 |
| JSON 默认命令用法文案 | `jcc mcp_search` / `mcp_schema` / `slash_schema` 缺参 | ✅ | 三者均输出 `用法: … [--format text]（默认输出 JSON）`，exit 1；`mcp_search git --format text` 输出 `搜索 'git'：匹配 14 个…` 文本；`mcp_list --format text` 输出 `agent (15): …` |
| 基础工具查帮助 | `jcc tool help read` / `read_file` / `bogus` | ✅ | `read` → `'read' 是基础工具（base.yaml），不是 CLI 工具节点。` + `查看参数: jcc tool call read --help（或 jcc mcp_schema read --format text）`，exit 1；`read_file` 仍给 `是否想用: file？`；`bogus` 无建议；`jcc tool call read --help` exit 0 正常列参数 |

## 5. 未验证路径与残余风险

- 交互式 TUI 与 GUI 未在本批实操。
- 需要真实模型的对话回合不列为验收条件。
- `--dump-profile` 是纯文本诊断命令：`--json --dump-profile <错值>` 时 stderr 仍是文本、stdout 为空（错误契约与其它命令不一致）。诊断场景不面向脚本，暂列为观察项。
- `jcc tool help read` 的死路已修（见 §2 第 14 条）；`read_file` 等别名仍只给节点建议，不指向基础工具——基础工具清单以 `jcc tool base` 为准，不做别名映射。

## 6. 提交清单与收尾验证

相对 `origin/main` 共 13 个提交，一个体验问题一个提交，提交前都跑过编译与真机复验：

```text
fix: 启动期参数与授权错误不再显示为警告
fix: 补全 -h exit 退出码清单并加覆盖测试
fix: --dump-profile 错值改为参数错误而非警告
fix: 固定输出格式命令不再静默忽略 --json/--format
fix: 未知命令带 --help 时不再静默回落到总览
feat: --version 支持 --json 结构化输出
fix: 收紧命令名建议阈值，去掉半词匹配噪声
fix: rg 参数错误退出码改为 2，与无匹配区分
fix: 帮助子页未知分类/情景模式非零退出
fix: prompt 未知段落给出近邻建议
fix: 选项帮助按显示宽度对齐，去掉全角错列
docs: JSON 默认命令的用法提示改为 --format text
fix: tool help 对基础工具给出可用入口而非未找到节点
```

收尾验证（真实输出）：

```text
dotnet build modules\apps\cli\JoinCode.csproj -c Debug --no-incremental
已成功生成。 0 个警告 0 个错误
Host.Tests         已通过! 失败: 0，通过: 1548
Integration.Tests  已通过! 失败: 0，通过: 105（ToolCallRepairServiceTests + McpInitModuleTests）
Composition.Tests  已通过! 失败: 0，通过: 1244
Guard.Config.Tests 已通过! 失败: 0，通过: 1524
Gen-UserReferenceDocs.py  96 命令 / 35 CLI 参数 / 154 环境变量，docs/reference 无差异
```

