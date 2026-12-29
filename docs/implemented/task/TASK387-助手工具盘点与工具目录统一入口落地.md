# TASK387 — 助手工具盘点与工具目录统一入口落地

<!-- TASK-STATUS
status: completed
evidence: 工具目录统一入口（read/write/edit/bash 可经 jcc tool call/find/help 发现调用，含 --help/-h 直接出帮助）+ 报错先浮顶（未知工具/错分组/未知节点给首行错误、次行相近建议、第三行正确写法；基础工具缺参/错参提示给正确写法与 jcc tool help）+ base.yaml 示例与 read.offset 1 起对齐运行时 + 两级开关 ToolCatalogUnified/ToolCatalogSuggestions 关→开真机二值验收 + 分组 exe 路径重建后真机通过 + 13 分组 exe 全部重建逐组真机通过（§6.4）+ `jcc slash_call /tools {}` 空态引导真机输出与单测断言；全量构建 0 警告 0 错误；CliNodes.Tests 247 通过 / ToolsCommand 12 通过 / Host.Tests.Cli 276 通过；Verify-FeatureFlagCatalog/EnvCatalog/DocMetadata/JccaRegulation 通过
updated: 2026-12-30
-->

> 状态：completed
> 日期：2026-12-29
> 关联：[ADR 0265](../adr/cli_jcc/0265-tool-catalog-unified-entry-and-error-first.md)（工具目录统一入口与报错先浮顶）、[ADR 0157](../adr/cli_jcc/0157-tool-exposure-data-driven-node-cli.md)（工具暴露与节点 CLI）、[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)（真实用户体验）、[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)（多级开关 + 二值验收）

**这条路径从哪到哪：** 从「助手可用工具在 jcc 里多数有同名能力，但工具表面体验割裂——首轮 4 个基础工具 `jcc tool call read/write/edit/bash` 全报未找到、`jcc tool find read` 搜不到、`jcc tool help read` 只回一句去别的命令看、base.yaml 自带示例 `jcc tool call file read` 全错、未知工具没有相近建议、`read.offset` 默认 0 与运行时 1 起校验相反」走到「**基础工具成为工具目录一等成员：一个入口可发现、可读参、可调用；所有未知/错分组报错首行错误、次行相近建议（带调用方式）、第三行正确写法；示例与默认值照抄即可用**」。

## 1. 助手可用工具盘点与 jcc 映射

助手当前工具面 24 类，逐项核对 jcc 现有工具目录（`resources/tools/tool_catalog.yaml` 13 组 669 个工具 + `base.yaml` 4 个首轮工具）：

| 助手工具 | 能力 | jcc 对应 | 结论 |
|---|---|---|---|
| Read / ViewImage | 读文本、图片、PDF | `read`（首轮）+ 图像/PDF 分支 | 已有，**入口断链已修** |
| Write / Edit | 创建覆写 / 局部替换 | `write` / `edit`（首轮） | 已有，**入口断链已修** |
| Bash / PowerShell | shell 执行 | `bash`（首轮）+ `powershell`（shell 组） | 已有，**bash 入口断链已修** |
| Glob / Grep | 文件名/内容检索 | `glob` / `grep`（search 组） | 已有（节点可发现可调用） |
| WebSearch / WebFetch | 联网搜索与抓取 | `web_search` / `web_fetch`（web 组） | 已有 |
| TaskCreate/Get/List/Update | 任务清单 | `task_create/task_get/task_list/task_update`（agent 组） | 已有；todo 三件套另有 `todo_*` |
| TaskOutput / TaskStop | 后台任务输出与停止 | `task_output` / `task_stop` | 已有 |
| AskUserQuestion | 向用户澄清 | `ask_user_question`（system 组） | 已有 |
| Agent / SendMessage / TeamCreate | 子代理与组消息 | `agent_*` / `swarm_*` / `team_*` / `subagent_control` | 已有，且更细 |
| Skill | 技能加载与执行 | `skill` / `skill_list` / `skill_search`（tools 组） | 已有（TASK383-385 已补齐目录与分页） |
| MemoryRecall / MemoryUpdate | 长期记忆读写 | `memory_*`（system 组） | 已有 |
| automation_update | 定时自动化 | `cron_create/list/delete/validate`（agent 组） | 已有 |
| ToolSearch / DeferExecuteTool | 工具检索与延迟执行 | `tool_search` + `jcc tool find/help/call` | 已有；本轮补**基础工具**统一入口 |
| present_files | 交付文件呈现 | `send_user_file`（file 组） | 已有 |
| screenshot_file_preview | 截图查看 | `screenshot` / `desktop_look`（media 组） | 已有 |
| ImageGen / VideoGen | 图片/视频生成 | 无（依赖宿主云端模型服务） | 不移植（与 TASK383 同一取舍：CLI 无对应 provider） |
| show_widget / widget_guidelines | 内联可视化组件 | 无（宿主 UI 专属） | 不移植（宿主界面能力，非 CLI 工具） |

结论：**能力面无缺口，缺口在「工具表面」**——首轮基础工具没有接入 CLI 发现/调用通道（真实缺陷，见 §6），因此本轮把「把这些工具真正落到 jcc 上、照着产品设计做工具友好与报错先浮顶」落成统一入口 + 报错结构 + 示例对齐。

## 2. 产品设计原则落地

- **工具友好**：
  - 一个入口：基础工具与 CLI 节点共用 `jcc tool call/find/help/tree/base`；`jcc tool call <基础工具名> --参数 值` 直接进程内执行（无需分组）。
  - 靠前的发现：`jcc tool find` 把基础工具命中块**置顶**（id、摘要、可照抄调用示例、`jcc tool help <名>`），随后才是节点结果。
  - 可照抄：`jcc tool help <基础工具名>` 直接给入口说明 + 用法 + 参数 + 默认值 + 示例；`jcc tool call <基础工具名> --help` / `-h` 同样直接给这份帮助（不再被参数校验当成未知参数 `help`）；base.yaml 的示例改成真实可执行写法；`read.offset` 默认值改 1（与运行时校验一致，照抄默认值不再必然报错）。
  - 缺参/错参提示同样走统一入口：`jcc tool call read` → `工具 'read' 缺少必填参数: file_path。正确写法: jcc tool call read --file_path <file_path>；参数详情: jcc tool help read`；未知参数在可用参数清单与相近参数之后同样指向 `jcc tool help read`（不再让调用方去猜 `jcc mcp_schema`）。
  - 不给无出路的话：`jcc tool tree`/`base` 首尾都写明基础工具清单与调用方式；`/tools` 注册表不可用/为空时附可执行下一步。
- **报错先浮顶**（首行问题 → 次行相近建议 → 第三行正确写法）：
  - 未知工具：`未找到工具 'reed'。` → `你是不是想用: read（基础工具，直接 jcc tool call read） / ...` → 分组清单与正确写法。
  - 错分组：`分组 'file' 内没有工具 'read'：'read' 是基础工具（首轮 tools 字段直接暴露，不属于任何分组）。` → `正确写法: jcc tool call read --file_path <file_path>`。
  - 组内拼错：`分组 'file' 内没有工具 'file_snip_pre'。` → `你是不是想用: file_snip_preview（本组内；jcc tool call file <工具名>）` → 组规模与 `jcc tool help file`。
  - 未知节点 / find 0 命中：错误句后跟 `你是不是想用: ...`（候选覆盖基础工具、分组节点与组内工具）。
  - 建议评分复用 `CliNodeRunner.Suggest`（包含优先、编辑距离 ≤2），与分组 exe 内「未知工具」提示同一套规则；基础工具命中时直接标注调用方式，避免「建议了名字却仍不会调」。

## 3. 落地改动

| 落点 | 改动 |
|---|---|
| `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/BaseToolSurface.cs`（新） | 基础工具统一入口纯逻辑：`Find`（空白分词 AND 匹配 id/name/summary）、`Resolve`（大小写不敏感）、`Invocation`/`ExampleInvocation`（必填参数占位）、`HelpCommand`/`UsageHint`（缺参/错参提示指向 `jcc tool help`）、`RenderFindHits`（置顶命中块）、`Suggest`（相近名 + 调用方式标注） |
| `.../cli_nodes/CliToolHelp.cs` | 基础工具分支：入口说明（首轮 tools 直接暴露 + 命令行示例）、用法改为 `jcc tool call <名> <必填> [--可选 <x>]` |
| `modules/apps/cli/core/commands/core/CliToolCommand.cs` | `call` 识别基础工具走宿主进程内执行（`--help`/`-h` 先给帮助）；`find` 置顶基础工具命中块 + 0 命中建议；`help` 直接渲染基础工具帮助；`tree`/`base`/用法提示基础工具调用方式；未知工具/错分组的报错首行错误 + 相近建议 + 正确写法 |
| `McpCommand.cs` / `McpToolArgumentBinder.cs` / `CliErrorCatalog.cs` | 参数校验支持调用方覆盖提示：统一入口调用基础工具时，缺参提示给「正确写法 + `jcc tool help <名>`」，未知参数尾部指向 `jcc tool help <名>`；非统一入口（`mcp_call` 等）保持 `jcc mcp_schema` 原提示 |
| `resources/tools/base.yaml` | 示例改为统一入口 `jcc tool call read/write/edit/bash ...`；`read.offset` 描述与默认值改为 1 起 |
| `modules/composition/slash/hands/tools/ToolsCommand.cs` | `/tools` 注册表不可用/为空时追加可执行下一步（`jcc tool tree` / `jcc tool find`） |
| `JccFeatureFlag.cs` / `JccFeatureFlags.cs` / `flags.yaml` / `env_catalog.yaml` | 两级开关（见 §4） |
| `CliNodes.Tests/BaseToolSurfaceTests.cs`（新）、`ToolCatalogFeatureFlagTests.cs`（新）、`BaseToolRegistryTests.cs` | 覆盖发现/示例/相近建议/帮助渲染/父子开关约束；offset 默认值断言更新为 1 |

## 4. 开关

| 开关 | env | 层级 | 默认 | fail_safe | 行为 |
|---|---|---|---|---|---|
| `ToolCatalogUnified` | `JCC_TOOL_CATALOG_UNIFIED` | 总开关 | `true` | `true` | 开：基础工具经 `jcc tool call/find/help/tree/base` 统一发现调用 + 统一报错结构；关：完整回退旧行为（基础工具不可经 CLI 通道调用、find 不列基础工具、help 只回旧提示） |
| `ToolCatalogSuggestions` | `JCC_TOOL_CATALOG_SUGGESTIONS` | 子（父 `ToolCatalogUnified`） | `true` | `true` | 开：未知工具/错分组/未知节点/find 0 命中给出「你是不是想用」相近建议；关：只报错与正确写法，不给建议 |

## 5. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `BaseToolSurface` 搜索/示例/建议/命中块 | `CliToolCommand.RunFindAsync` / `WriteUnknownTool` / `WriteFindSuggestions` / `TryWriteBaseToolWrongGroup` | ✅ | ✅ 真机 `tool find read` 置顶基础工具块；`tool call reed` 首行错误 + `你是不是想用: read（基础工具…）` |
| `CliToolCommand` 基础工具直调（宿主进程内） | `RunCallAsync` → `RunHostToolInProcessAsync` | ✅ | ✅ 真机 `tool call read/write/edit/bash` 全部返回 `{"ok":true,...}`（见 §6.1） |
| `CliToolHelp` 基础工具分支 | `RunHelpAsync` / `TryRunBaseToolAsync`（`--help`/`-h`） | ✅ | ✅ 真机 `tool help read` / `tool help bash` / `tool call read --help` 显示入口、用法、参数默认值与示例 |
| 缺参/错参提示统一入口 | `BaseToolSurface.UsageHint`/`HelpCommand` → `RunHostToolInProcessAsync` → `McpCliCommand.ExecuteCallWithArgumentsAsync` → `McpToolArgumentBinder.ValidateAgainstSchema` | ✅ | ✅ 真机 `tool call read`、`tool call write`、`tool call read --fil_path x` 的原样输出见 §6.1 |
| 错分组定向纠错 | `ResolveByGroupAndTool` → `TryWriteBaseToolWrongGroup` | ✅ | ✅ 真机 `tool call file read --file_path x` 首行错误、次行正确写法 |
| 相近名建议（统一规则） | `WriteUnknownTool` / `WriteFindSuggestions` / `TryBindTool` / `RunHelpAsync` | ✅ | ✅ 真机 `tool call file file_snip_pre` 给出 `file_snip_preview`；`tool help slas` 给出 `slash` |
| base.yaml 示例与 offset 一致化 | `BaseToolRegistry` / `BaseToolSurface.ExampleInvocation` | ✅ | ✅ 单测 `BaseToolRegistryTests` 断言 offset 默认值 `"1"`；真机 `tool help read` 显示「从 1 开始」与默认 1 |
| 两级开关与关态回退 | `JccFeatureFlags.ToolCatalogUnifiedEnabled` / `ToolCatalogSuggestionsEnabled` | ✅ | ✅ 真机 §6.2 总开关关→开、§6.3 子开关关→开二值对比 |
| `/tools` 空态引导 | `ToolsCommand.ExecuteAsync` | ✅ | ✅ 真机 `jcc slash_call /tools {}` 输出 `没有注册的工具。` + `正确写法: 确认当前会话已加载工具后重试；离线查看可发现的工具目录: jcc tool tree。`（§6.4）；`ToolsCommandTest` 两处空态均断言 `jcc tool tree` 引导（12 通过） |

## 6. 真机验收记录（2026-12-29，`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`）

### 6.1 开关开（默认，无 env 覆盖）

```text
$ jcc tool call read --file_path D:/project/w1/README.md --limit 5
{"ok":true,"data":"<file_content path=\"D:/project/w1/README.md\" start_line=\"1\" lines=\"5\" total_lines=\"563\">\n1\t# JoinCode\n...","schema_version":"1"}
```

```text
$ jcc tool call write --file_path D:/project/w1/.xxx/tmp386.txt --content hello386
{"ok":true,"data":"File created successfully at: D:\\project\\w1\\.xxx\\tmp386.txt","schema_version":"1"}

$ jcc tool call edit --file_path D:/project/w1/.xxx/tmp386.txt --old_string hello386 --new_string hello386edited
{"ok":true,"data":"The file D:\\project\\w1\\.xxx\\tmp386.txt has been updated successfully. (14 bytes, 1 lines)","schema_version":"1"}

$ jcc tool call bash --command "echo_hi_ok"
{"ok":true,"data":{"content":[{"type":"text","text":"...exit_code: 127（未加引号被 shell 拆词后按普通命令执行，宿主进程内路径生效）..."}]}}
```

```text
$ jcc tool help read
FileRead — 读取指定路径的文件内容，可按行偏移与行数限制截取

节点 ID: read
分类: file
入口: 首轮 tools 字段直接暴露（无需发现）；命令行: jcc tool call read --file_path <file_path>

用法:
  jcc tool call read --file_path <file_path> [--offset <offset>] [--limit <limit>]

参数:
  --file_path            string     必填   要读取的文件绝对路径
  --offset               integer    可选   起始行号（从 1 开始），省略则从头读取
  --limit                integer    可选   最多读取的行数，省略则读至文件末尾
    offset 默认值: 1
    offset 别名: -o,--offset
    limit 别名: -n,--limit

示例:
  jcc tool call read --file_path /abs/path/to/File.cs
  jcc tool call read --file_path /abs/path/to/File.cs --offset 120 --limit 40
```

```text
$ jcc tool find read
查询: read  |  目录: D:\project\w1\modules\tools\cli_nodes\groups
基础工具命中 1 个（首轮 tools 字段直接暴露，无需分组，直接 jcc tool call read <参数>）:
  read           读取指定路径的文件内容，可按行偏移与行数限制截取
        jcc tool call read --file_path <file_path>
  查看参数: jcc tool help <基础工具名>

命中 7 个节点（节点 exe 加 -h 看完整参数）:
  ...（CLI 节点结果照旧）
```

```text
$ jcc tool call read --help
FileRead — 读取指定路径的文件内容，可按行偏移与行数限制截取

节点 ID: read
分类: file
入口: 首轮 tools 字段直接暴露（无需发现）；命令行: jcc tool call read --file_path <file_path>

用法:
  jcc tool call read --file_path <file_path> [--offset <offset>] [--limit <limit>]
...（与 jcc tool help read 同一份渲染）
```

```text
$ jcc tool call read
{"ok":false,"error":{"code":"TOOL_ERROR","message":"工具 'read' 缺少必填参数: file_path。正确写法: jcc tool call read --file_path <file_path>；参数详情: jcc tool help read","retryable":false},"schema_version":"1"}

$ jcc tool call write
{"ok":false,"error":{"code":"TOOL_ERROR","message":"工具 'write' 缺少必填参数: file_path, content。正确写法: jcc tool call write --file_path <file_path> --content <content>；参数详情: jcc tool help write","retryable":false},"schema_version":"1"}

$ jcc tool call read --fil_path x
{"ok":false,"error":{"code":"TOOL_ERROR","message":"工具 'read' 没有参数 'fil_path'。工具 'read' 的可用参数: --file_path, --offset, --limit, --pages; 是不是想写 --file_path?。用 jcc tool help read 查看完整参数表","retryable":false},"schema_version":"1"}
```

```text
$ jcc tool call file file_snip_preview --file_path D:/project/w1/global.json
文件: D:/project/w1/global.json
大小: 87 字节
行数: 6
{ "sdk": { "version": "10.0.301", "rollForward": "latestFeature" } }

$ jcc tool call file_snip_preview --file_path D:/project/w1/global.json
（同上 —— 省略分组名的裸工具名同样直达分组流程，Policy.Trust 校验通过）
```

```text
$ jcc tool call reed
未找到工具 'reed'。
你是不是想用: read（基础工具，直接 jcc tool call read） / repl（jcc tool call shell repl）
当前工具目录的可用分组: agent, code, file, git, github, mcp, media, search, shell, slash, system, tools, web
正确写法: 基础工具直接 jcc tool call <工具名> [--参数 值]（read / write / edit / bash）；分组工具 jcc tool call <分组> <工具名> [--参数 值]，或 jcc tool find <关键词> 先搜索。
```

```text
$ jcc tool call file read --file_path x
分组 'file' 内没有工具 'read'：'read' 是基础工具（首轮 tools 字段直接暴露，不属于任何分组）。
正确写法: jcc tool call read --file_path <file_path>

$ jcc tool call file file_snip_pre
分组 'file' 内没有工具 'file_snip_pre'。
你是不是想用: file_snip_preview（本组内；jcc tool call file <工具名>）
该分组共 11 个工具（其中 10 个以独立进程运行）。
正确写法: jcc tool help file 查看全部工具，或 jcc tool find <关键词> 搜索。

$ jcc tool find reed
查询: reed  |  目录: D:\project\w1\modules\tools\cli_nodes\groups
未找到匹配的 CLI 工具节点。
  你是不是想用: read（基础工具，直接 jcc tool call read） / repl（jcc tool call shell repl）

$ jcc tool help slas
未找到节点 'slas'。你是不是想用: slash（分组，jcc tool help slash 查看组内工具）？
正确写法: 先用 jcc tool find <关键词> 找到节点 ID，再 jcc tool help <ID>。
```

```text
$ jcc tool tree（前 3 行）
CLI 工具节点目录: D:\project\w1\modules\tools\cli_nodes\groups
基础工具（首轮 tools 字段直接暴露，无需分组，直接 jcc tool call <工具名>）: read / write / edit / bash；参数: jcc tool help <工具名>
共 13 组 / 669 个工具，独立 exe 实现 387（57%：local 本 exe 内实现 + delegate 独立 exe），其余 282 个是 Agent 功能，由 jcc 内执行

$ jcc tool base（末行）
命令调用: jcc tool call <id> [--参数 值]（无需分组）；参数详情: jcc tool help <id>
```

### 6.2 总开关关 → 开二值对比（`JCC_TOOL_CATALOG_UNIFIED=false`）

| 输入 | 关（`JCC_TOOL_CATALOG_UNIFIED=false`） | 开（默认） |
|---|---|---|
| `jcc tool call read --file_path D:/project/w1/README.md --limit 2` | `未找到工具 'read'。` + 可用分组 + 旧正确写法 | `{"ok":true,"data":"<file_content ...>"}` |
| `jcc tool find read` | 仅 `命中 7 个节点`（无基础工具块） | 置顶 `基础工具命中 1 个` + 调用示例 |
| `jcc tool call read --help` | `未找到工具 'read'。` + 可用分组 + 旧正确写法 | 渲染 read 帮助（入口/用法/参数/默认值/示例） |
| `jcc tool call read`（缺参） | `未找到工具 'read'。`（无缺参提示） | `工具 'read' 缺少必填参数: file_path。正确写法: jcc tool call read --file_path <file_path>；参数详情: jcc tool help read` |
| `jcc tool help read` | `'read' 是基础工具（base.yaml），不是 CLI 工具节点。` + 去看 mcp_schema | 渲染完整 read 帮助（入口/用法/参数/示例） |
| `jcc tool call file read --file_path x` | `分组 'file' 内没有工具 'read'。` + 组规模 + 泛泛正确写法 | 首行定向说明是基础工具 + 次行可照抄写法 |
| `jcc tool call reed` | `未找到工具 'reed'。`（无建议） | `未找到工具 'reed'。` + `你是不是想用: read（基础工具…）` |

### 6.3 子开关关 → 开（父开：`JCC_TOOL_CATALOG_UNIFIED=true`）

| 输入 | `JCC_TOOL_CATALOG_SUGGESTIONS=false` | 默认（true） |
|---|---|---|
| `jcc tool call reed` | `未找到工具 'reed'。` + 分组 + 新正确写法（无建议） | 第二行 `你是不是想用: read（基础工具…） / repl…` |
| `jcc tool find reed` | `未找到匹配的 CLI 工具节点。`（无建议） | 追加 `你是不是想用: read（基础工具…） / repl…` |
| `jcc tool help slas` | `未找到节点 'slas'。` + 正确写法 | `未找到节点 'slas'。你是不是想用: slash（分组…）？` |
| `jcc tool call file file_snip_pre` | 首行错误 + 组规模 + 正确写法（无相近建议） | 首行错误后 `你是不是想用: file_snip_preview（本组内…）` |

### 6.4 二次补验（2026-12-30）—— 13 分组 exe 逐组 + `/tools` 空态

前置：重建全部 13 个分组工程（`dotnet build modules/tools/cli_nodes/groups/<组>/jcc_tool_<组>.csproj -c Debug --no-restore`），`artifacts/bin/jcc_tool_*/` 时间戳刷新至 00:38–00:39，内嵌策略与当前 `resources/tools/policy_trust.yaml` 同源。

| 分组 | 真机调用 | 原样结果（节选） |
|---|---|---|
| agent | `jcc tool call agent get_plan_status` | `计划状态` / `计划ID:` / `描述:` |
| code | `jcc tool call code notebook_get_cell` | 到达组 exe：`工具 'notebook_get_cell' 缺少必填参数 --file_path`（策略放行） |
| git | `jcc tool call git git_status` | `## w1...origin/w1` |
| github | `jcc tool call github gh_auth_status` | `已登录: liuqihonggit` / `Token 状态: 有效` |
| mcp | `jcc tool call mcp auth_get_status` | `无认证配置` |
| media | `jcc tool call media desktop_scene_status` | 到达组 exe：缺少必填参数 `--sceneId`（策略放行） |
| search | `jcc tool call search glob --pattern "*.csproj" --path modules/tools/cli_nodes/groups` | 列出 `modules/tools/cli_nodes/groups/*/jcc_tool_*.csproj` |
| shell | `jcc tool call shell powershell_version` | PowerShell 版本表 |
| slash | `jcc tool call slash version` | `[CLI-AUTH] denied | layer: Policy.Ask`（既有 ask 策略，非 `Policy.Trust` 哈希不匹配） |
| system | `jcc tool call system config_list` | `{"ok":true,"data":"Available settings: ..."}` |
| tools | `jcc tool call tools skill_list` | 到达组 exe：`工具 \`skill_list\` 无法满足本地执行前提`（策略放行） |
| web | `jcc tool call web web_fetch` | 到达组 exe：缺少必填参数 `--url`（策略放行） |

`/tools` 空态引导（同一命令处理器真机执行）：

```text
$ jcc slash_call /tools '{}'
没有注册的工具。
正确写法: 确认当前会话已加载工具后重试；离线查看可发现的工具目录: jcc tool tree。
exit=0
```

单测补齐：`ToolsCommandTest` 两处空态用例新增断言（输出含 `jcc tool tree` 与 `正确写法:`），过滤运行 12 通过。

## 7. 自动化验证

```text
dotnet build build/sln/JoinCode.slnx -c Debug --no-restore -v quiet
→ 已成功生成。0 个警告 0 个错误

dotnet test modules/abstractions/abstractions_primitives_tools_tests/Abstractions.Primitives.Tools.Tests.csproj --no-build
→ 已通过! - 失败: 0，通过: 247，已跳过: 0，总计: 247（含 BaseToolSurfaceTests、BaseToolRegistryTests 契约、ToolCatalogFeatureFlagTests）

dotnet test modules/composition/composition_tests/Composition.Tests.csproj --no-build --filter "FullyQualifiedName~ToolsCommand"
→ 已通过! - 失败: 0，通过: 12，已跳过: 0，总计: 12

dotnet test test/unit/host.tests/Host.Tests.csproj --no-build --filter "FullyQualifiedName~Host.Tests.Cli"
→ 已通过! - 失败: 0，通过: 276，已跳过: 0，总计: 276

Verify-FeatureFlagCatalog.py → [OK] 开关目录通过：99 开关（多级 77 / 单级存量基线 22）/ 6 阈值 / 1215 参数 / 99 TUI 参数
Verify-EnvCatalog.py → [OK] 环境变量词典通过：193 项（用户 149 / 诊断 21 / 内部 17 / 测试 6）
Verify-DocMetadata.py → 文书三要素/时效/覆盖/索引计数全部通过
Verify-JccaRegulation.py → JCC-A 条例门禁通过
Verify-AdrNumbering.py → ADR 编号门禁通过
```

## 8. 未验证路径及原因

- 交互式 TUI 终端内 `/tools` 的实时渲染：本机通过 `jcc slash_call /tools {}` 直调同一命令处理器，验证了空态文案与退出路径（§6.4）；终端渲染复用既有 `TerminalHelper` 路径，未在真实 TTY 中肉眼观察排版。
- 分组 exe 13 组已于 2026-12-30 全部重建（`artifacts/bin/jcc_tool_*/` 时间戳 00:38–00:39）并逐组真机验证，无 `Policy.Trust` 拒绝（§6.4）；其中 `slash` 组 `/version` 等工具按既有策略 `effect: ask` 被判 `Policy.Ask` 拒绝（策略要求交互确认，非哈希不匹配），需交互确认的工具未在非交互宿主下逐一确认。

## 9. 设计取舍

- 基础工具不复制进 `file`/`shell` 分组 node.yaml：它们由宿主内核实现、首轮 tools 直接暴露；复制一份必然出现两套行为漂移，且会多起进程。统一入口在 `CliToolCommand` 侧做定向路由与纠错。
- 搜索/建议/示例规则放 `BaseToolSurface` 纯逻辑而不是散在 CLI 入口：单测可直接覆盖，`find`/`call`/`help` 共用一份规则，避免「搜到的写法与报错建议不一致」。
- 报错统一为「首行错误 → 次行建议 → 第三行正确写法」：模型和脚本第一行就能判定失败原因，第二行即可自助恢复；关态保留旧文案，便于二值验收对照。
- 缺参提示覆盖沿用参数校验结果的同一 JSON 契约（`TOOL_ERROR` 单行 message），只把尾部从 `jcc mcp_schema` 换成「正确写法 + `jcc tool help`」：不改校验层职责、不新增错误码，`mcp_call` 等非统一入口路径保持原提示不变。
- `--help`/`-h` 在 `RunCallAsync` 命中基础工具后立刻返回帮助，不下沉到参数校验：基础工具没有 `help` 参数，让参数校验报「未知参数 help」等于让用户自己再查一次用法。
- `base.yaml` 是首轮工具 schema 的单一来源，示例和默认值等同对外契约：`offset` 默认值跟随运行时校验改 1，并更新既有契约测试断言，避免「照抄默认值必然报错」。
