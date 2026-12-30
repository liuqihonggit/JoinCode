# ADR 0157: 去生成器 + 基础工具 YAML 注册 + 全量工具独立 CLI.exe + CLI 搜索下钻

> 根因：1. 我想扔掉工具的源码生成器2. 我认为可以通过 yml 来注册基础工具3. 除了基础之外的全部转为独立的 CLI.exe 工具，这样可以各自被 -h 帮助说明让 LLM 自行按需阅读4. 分班再分组，是 AI 供应商协议本身不提供，所以 mcp 使用这个做法是错误的，但是 CLI 层面则可以通过搜索功能下钻探索，此时才是正确的。
> 触发条件：涉及「去生成器 + 基础工具 YAML 注册 + 全量工具独立 CLI.exe + CLI 搜索下钻」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：**accepted**（2026-11-17 验收通过；v3 修订 — 采用「按分组一个 exe + 特性原封不动 + 复用现有说明做 -h」）
- 后续修订：基础工具已扩为 9 个静态面（`read`/`write`/`edit`/`bash`/`exec`/`todo`/`compact_context`/`swarm`/`find_tools`）；分组 exe 不再转发宿主（host 工具在宿主进程内经 `exec` 执行），逐工具放置与门控登记以 **ADR 0267** 与 **ADR 0266** 为准；本文中关于 4 个基础工具、`jcc → exe → jcc` 转发链与 `JCC_HOST_EXE` 的描述已被取代。
- 验收依据：PR #682 全仓编译 + 全量测试通过；`Verify-ToolNodes.ps1` 13 组对账零偏差（local 217 / delegate 173 / host 250 = 640，`-Sample` 8 次真跑全通过）；CI 常驻两个 job（`Tool Nodes - declarations` / `Tool Nodes - reality`）守「声明 vs 现实」不漂移。
- 与原文的偏差：步骤 9「归档 `McpToolDispatch` 生成器」**已作废**——host 250 经逐组验伪为闭合边界，转发路径不退役，生成器是持久组件（见 TASK082 第十七轮）。
- 日期：2026-11-15
- 关联：ADR 0149（减少 exe 数量 — **本次显式收窄适用范围**）、ADR 0137（功能域就近隔离）、DSG048（节点插件继承架构）、DSG018（工具渐进式暴露 — **本次判定为错误层**）

---

## 1. 核心洞察（第 4 点）

**MCP / AI 供应商协议只提供扁平的 `tools` 数组，不提供分组、分级、下钻。** 项目现有的 `tool_groups` 自定义字段、提示词里教 LLM 的 `list_groups` → `map[组]` → `map[组][工具]` 三级下钻，都是在**错误的层**模拟一个协议不存在的能力。症状即证据：

| 症状 | 原始证据 |
|------|---------|
| 真实 API 直接忽略分组字段 | `modules/llm/docs/task/TASK010-ResponsesAPI支持任务.md:108`：「`tool_groups` + `tool_description_request` 是自定义协议，真实 DeepSeek API 忽略这两个字段」 |
| 占位符/延迟加载只在单一供应商实现 | `FilterDeferredTools` 仅见于 `AnthropicQueryService.cs:138` |
| 下钻能力要靠提示词"教"出来 | `ToolsSection.cs:33-40` 用 8 行系统提示词解释三级语法 |
| 补回的 schema 永久滞留上下文 | `ToolsSection.cs:36` 要求 LLM 直取 schema 后调用 |

**CLI / 文件系统原生拥有路径树与搜索**：`ls`、`find`、`grep`、`<tool> -h` 是协议无关的，LLM 用已有的 bash 工具即可按需探索，探索结果查完即弃、不占常驻上下文。因此在 CLI 层做下钻是正确的，在 MCP 层做分组是错误的。这与 harness2「差异编码为数据 + 靠目录树构造性复用」、DSH「Service/Context 不靠特性标注」同源。

---

## 2. 现状核实（原始证据）

| 事实 | 证据 |
|------|------|
| 466KB 巨型请求事故 | `McpToolDispatchAttribute.cs:18`；防复活守卫 `ToolKindDefaultGuardTests.cs:5-10` |
| 参数描述写在 C# 特性上，由生成器扫描成 schema | `McpToolParameterAttribute.cs:4-28`（`Description` / `Required` / `DefaultValue` / `EnumValues` / `WellKnown` / `Aliases`） |
| 工具生成器按**当前程序集**扫描全命名空间 | `McpToolDispatchGenerator.cs:13-41`：`CompilationProvider` + `VisitNamespaces` → `GenerateRegistrationCode`，凡跨 exe 边界即失效 |
| 生成器产物 | `GeneratedToolHandlerRegistration_*.g.cs`（`AddMcpToolDispatchSingletons` / `RegisterAllMcpToolDispatchAsync`），消费点 `ServiceRegistration.Mcp.cs:20-28` |
| 全仓规模 | 约 540 个 `[McpTool]` 方法 / 约 90 个 `[McpToolDispatch]` handler 类；另有 838 处 `[Register]` 属 DI 生成器，**不在本次移除范围** |
| 已有独立 exe 样板 | `modules/tools/rg/rg.csproj:4-13`（`OutputType=Exe` + `IsAotCompatible` + `ExcludeJccAnalyzers`，仅引 3 个 abstractions）；`modules/tools/gh/gh.csproj` 同构 |
| 已有 `-h` 自描述机制 | `CliSubCommand.cs:83,89` 的 `SelfHelp = true`（rg / gh 两个子命令自带帮助） |
| 已有 YAML 基础设施 | `NodeProfileLoader.cs:44` 使用 YamlDotNet `YamlStream`；`resources/profiles/*.yaml` 已内嵌资源化 |
| 已有工具 schema DTO | `modules/abstractions/abstractions_primitives_tools/src/ToolSchema.cs:6-50`（`ToolSchema` / `ToolSchemaProperty`） |
| 目录现状 | 16 功能域就近隔离（ADR 0137），非「一节点一目录」自包含 |

---

## 3. 决策

### 3.1 四层分离

| 层 | 内容 | 对 LLM 可见性 |
|----|------|--------------|
| **基础工具层**（4 个） | 读 / 写 / 编译 / bash，由 `resources/tools/base.yaml` 声明注册 | 以完整 schema 进入协议原生 `tools` 字段 |
| **CLI 工具层**（其余全部） | 每个工具一个独立 exe + `node.yaml` 自描述 + `-h` | 完全不进提示词，LLM 用 bash 按需 `ls` / 搜索 / `-h` |
| **发现层** | 目录树 + 关键词搜索下钻，**CLI 层实现，不进 MCP** | 按需查询，查完即弃 |
| **描述数据层** | 参数描述从 C# 特性迁到 YAML（单一数据源） | 永不注入 |

### 3.2 逐条落地

| 原始诉求 | 决策 |
|---------|------|
| ① 扔掉工具源码生成器 | **v3 修订**：`[McpTool]` / `[McpToolParameter]` 特性**全部保留不动** — 它们是现成的描述单一数据源。生成器退役推迟到所有消费方切换完毕之后，避免在迁移期制造两套说明。当前先用编译期只读扫描器复用特性文本 |
| ② yml 注册基础工具 | 保留 v2 决策：`resources/tools/base.yaml` 声明 4 个基础工具（读/写/编译/bash），由 `BaseToolRegistry` 内嵌资源加载 |
| ③ 其余全部转独立 CLI.exe | **v3 修订**：不是「每个工具一个 exe」，而是**按 `ToolCategory` 分组，每组一个独立 exe**（全仓实测 51 个分组，覆盖 546 个工具）。组内每个工具是 exe 的一个子命令；`-h` 分组总览 + `<工具名> -h` 单工具详情 |
| ④ CLI 搜索下钻 | 保留 v2 决策：`jcc tool find` / `tree` / `help` 基于目录树与分组索引；分组索引由脚本从现有特性生成，不放进 MCP、不进提示词 |

### 3.2.1 v3 的关键简化（用户 2026-11-15 指令）

> 「大部分的 mcp 特性是不需要改的，你只需要按照每个分组单独一个 cli.exe，这样就可以 bash 调用它们了。而且复用现有的 mcp 说明，来制造 -h 说明也很好。」

由此取消 v2 的「把参数描述从 C# 特性搬到新 `node.yaml`」这一整套数据迁移工作。新增 `scripts/migrate_mcp_tools_to_cli_nodes.py`：**只读**扫描全仓 `.cs`（排除 `*.g.cs`），按分组把现有特性说明渲染成 `help.txt`（编译期内嵌）+ 分组级 `node.yaml`（供下钻索引），不修改任何源 .cs、不重复写一份描述。

实测产出（**v3 归并后**，2026-11-16 复跑核对）：扫描 7014 个 .cs / **原始命中 546 条** / 归入 **12 个功能大类** / 生成 24 个文件（每组 `help.txt` + `node.yaml`）。初次直接用 `[McpTool]` 第三参数当组名曾炸出 51 个碎组（20 个组仅 1~3 个工具），经用户指出「分组应该不多」后，改为 `resources/tools/group_map.yaml` 单一映射表向上归并；42 个旧碎组目录按规则移到项目根 `.xxx/` 归档，未删除。

> **口径对齐**：扫描器的 546 是**原始命中条数**（同一个工具名在多处登记会重复计入，实测多出 7 条），去重后 12 组共 **541** 条；再加斜杠命令 99 条，总数为 **640**。三个数字并非矛盾：`546` 是早期扫描原始量，`541` 是补收 2 个真实工具后的 MCP 工具数，`640` 是含斜杠命令的总口径（原先记为 539/638）。

12 个大类与工具数：`github` 172、`system` 71、`media` 60、`agent` 59、`search` 47、`code` 32、`shell` 27、`mcp` 25、`tools` 18、`file` 13、`git` 10、`web` 5。`github` 单独成组避免单 exe 塞入过多工具；`worktree` 归 `agent` 使 `git` 组保持既有 10 个本地实现工具。新增分类只需在 YAML 登记，不在脚本加分支。

首个完整样板：`modules/tools/cli_nodes/groups/git/` → `jcc-tool-git.exe`，10 个 git 工具全部可用 BCL `Process` 实现，零引擎依赖；`-h` 文本完全来自现有特性。

### 3.2.2 12 个大类 exe（转发实现，git 组为本地实现样板）

`--emit-exe` 为每组生成 `jcc_tool_<组>.csproj` + `Program.cs`，统一 Import `cli_node.props`。生成物带 `GENERATED BY` 标记，脚本幂等覆盖；检测到手工实现（git 组）则跳过，绝不覆盖。

| 能力 | 实现 |
|------|------|
| `-h` / `<工具名> -h` | 内嵌 `help.txt`（现有特性渲染），零引擎依赖 |
| 工具执行 | `mode: host` 的工具由 jcc 进程内直连执行（参数以字典直传，不走 argv 往返，工具参数名不会被元命令选项抢走）；其余组 exe 用 `ArgumentList` 传参不手工拼转义 |
| JSON 构造 | `JsonSerializerContext` 源生成（避免 AOT 的 IL3050），不手写字符串拼接 |
| 宿主缺失 | 退出码 3 + 四要素错误引导（原因/触发/拦截层/修复方式） |

**参数契约（2026-11-18 补）**：`jcc tool call <组> <工具> --参数 值` 是对**全部**工具统一的调用约定。
`mode: local/delegate` 由分组 exe 解析 `--参数`；`mode: host` 由 jcc 进程内解析。
两层共用同一个解析器（`McpToolArgumentBinder`），CLI 层只做语法解析，参数名与必填项一律对着
工具注册表的 `ToolSchema` 判定 —— 参数表的真相只有一处。详见
[TASK086](../../task/TASK086-工具参数契约统一.md)。

**诚实边界**：exe 的控制流是独立的（自带 `-h`、可 bash 调用、零引擎引用），但执行能力按组分布——`mode: local` 在该组 exe 内实现，`mode: delegate` 转发到另一个专用 exe（如 `jcc-gh.exe`），两者都不经过宿主；`mode: host` 由 exe 转发回宿主 `jcc mcp_call`。各占用多少**不写死在这里**（会随逐组下沉漂移），以 `Verify-ToolNodes.ps1` 的实测输出为准；当前快照见 3.2.8 的口径修正注。哪些工具真进程隔离由 `--list-local` 自报（见 3.2.8）。

### 3.2.3 混合模式（逐组做实的可持续路径）

用户 2026-11-15 选择「逐组做实本地实现」。设计要点：**不要求一次性实现全部 640 个工具**，每组独立推进且 exe 始终可用。

| 机制 | 说明 |
|------|------|
| 手工实现保护 | `Program.cs` 带 `// HANDCRAFTED` 标记，扫描器 `is_generated_or_missing` 优先识别并跳过覆盖；生成物带 `GENERATED BY` 可幂等重生成。12 组重跑实测：10 个生成物重生成、file/git 两个手工实现完整保留 |
| 本地优先 | `GroupCommands.Find(toolId)` 命中即本地执行（BCL），不启动宿主、零网络 |
| 转发兜底 | 未本地化的工具自动转发 `jcc mcp_call`，缺宿主时给四要素错误引导（退出码 3） |
| 描述不变 | `-h` 仍读内嵌 `help.txt`（现有特性渲染），手工实现不重复写任何说明 |

**第 2 个样板 `file` 组**：13 个工具中 11 个用 BCL 本地实现（`file_read/write/delete/edit/edit_regex/insert_lines/delete_lines/batch_edit`、`directory_list`、`file_snip_lines`、`file_snip_preview`）；`file_apply_patch`（unified diff）与 `send_user_file`（UI/链接）无零依赖实现，走转发兜底。每个命令是有名函数，必填参数缺失给 Rust 风格四要素引导。

真机验收（仅编译 `file` 组这一个改动项目，3.25s、0 警告）：`file_write` → `file_read` → `file_snip_preview` → `file_edit` 全链路本地跑通（仅在 artifacts 造临时探针文件，不触碰项目文件、未调用删除工具）；缺 `--file_path` 返回退出码 2 + 正确写法；`file_apply_patch` 返回退出码 3 + 宿主设置引导。

**已知限制**：
1. 工具 id 由脚本从 `XxxEnumConstants.Yyy` 末段转 snake_case 得出，可能与实际 MCP 注册名有偏差；转发前需按分组核对（脚本在 `help.txt` 保留原说明，未保留常量全名，后续补 `source` 字段）
2. 位置参数被转成 `arg1`/`arg2` 键，对以位置参数为主的工具（如 rg）转发可能不匹配；这类组优先改本地实现
3. 宿主需 `JCC_HOST_EXE` 或 jcc 在 PATH；无 Hub 环境另需 `JCC_ALLOW_DIRECT_FALLBACK=1`
4. **12 个分组 exe 已全部编译通过**（每个 2~4 秒、0 警告、apphost 各 160KB），只编译这 12 个新项目，**未跑全仓编译**；其中 `system` 组曾因组名生成 `JoinCode.CliNode.System` 命名空间导致 `System.ComponentModel` 解析失败，已用 `global::` 在模板层修复
5. 生成文件头部带 `GENERATED BY`，重跑扫描器会覆盖；手工改动请删除该标记或另建实现文件

**真机验收**：`jcc-tool-file.exe -h`（13 工具总览）、`file_delete -h`（只输出该工具参数）、未设宿主时错误引导（退出码 3）、设宿主后转发返回结构化 `TOOL_ERROR`（退出码 1，全程无副作用）。

### 3.2.4 进程隔离执行器 — `jcc tool call`（用户 2026-11-15 最终指令）

用户在逐组做实之后进一步明确目标：**「拆分成多个 exe（例如 mcp / 斜杠命令），拆分后 jcc 通过启动外部程序方式调用，也就是进程隔离」**，并要求 **jcc 真机启动验证**。这是把工具拆成 exe 的目的是所在——工具逻辑跑在独立进程，与宿主进程隔离。

**关键设计**：这条执行路径位于最外层子命令路由（ Program.cs 步骤 3 之前），**完全不初始化引擎 DI、不加载任何工具实现、不连 Hub**。jcc 在此仅是一个"启动器"：定位 exe → `Process.Start` → 透传参数 → 回传 stdout/stderr/退出码。工具实现运行在被启动的独立进程里。

| 能力 | 实现 |
|------|------|
| 命令形态 | `jcc tool call <分组> <工具名> [--参数 值 ...] [--exe <path>]` |
| exe 定位优先级 | `--exe` > `JCC_TOOL_EXE_DIR`（平铺）> `JCC_CLI_TOOLS_DIR/<组>` > `<jcc目录>/tools/<组>` > 仓库 `artifacts/bin/jcc_tool_<组>/{Debug,Release}/<tfm>/` |
| 参数透传 | `ProcessStartInfo.ArgumentList` 逐参数传递，不手工拼命令行字符串（空格/引号/特殊字符安全） |
| 结果回传 | stdout→stdout、stderr→stderr、子进程退出码→jcc 退出码 |
| 缺参/无组/启动失败 | 四要素错误引导，退出码 2 / 3 / 4 |

**真机验收 jcc 启动外部 exe（七连验，读取增量编译后的 jcc.exe）**：
1. `jcc tool call`（缺参）→ 退出码 2 + 正确写法引导 ✅
2. `jcc tool call file file_read --file_path …` → 返回文件内容，退出码 0 ✅（jcc 启动 file 组 exe，本地 BCL 实现）
3. `jcc tool call git git_status` → 返回真实 git 状态，退出码 0 ✅（jcc 启动 git 组 exe）
4. 参数含空格（`"probe with space.txt"`）→ 正确读取，退出码 0 ✅（ArgumentList 转义正确）
5. `--exe` 显式指定 git exe → 执行到工具参数校验，退出码 2 ✅（显式定位生效）
6. 不存在的组 → 四要素引导 + 查找顺序，退出码 3 ✅
7. 转发兜底组（code）无宿主时 → exe 的宿主引导透传，退出码 3 ✅（子进程退出码正确回传）

### 3.2.5 斜杠命令独立 exe — `jcc-slash`（用户「例如 mcp 和斜杠命令」的另一半）

用户原话是「拆分成多个 exe，**例如 mcp 和斜杠命令**」。mcp 侧已按 12 组落地，斜杠命令同样拆成独立 exe，避免只做一半。

| 项 | 实现 |
|----|------|
| exe | `jcc-tool-slash.exe`（96 个命令 / 15 个分类 / 14 个隐藏命令 —— TASK185 收敛后数量；历史验收段保留当时的 99 口径） |
| `-h` | 按分类分组列出全部命令 + 单命令参数段；文本来自现有 `[ChatCommand]` / `[ChatCommandArg]` 特性，零手写说明 |
| 生成 | `scripts/generate_slash_cli_node.py` 只读扫描（枚举 `[EnumValue]` 还原 `rate-limit-options` 这类真实名），生成 `help.txt` + `csproj`；`Program.cs` 手写（`HANDCRAFTED`），脚本不覆盖、不修改任何源 .cs |
| 执行 | 斜杠命令依赖会话状态（聊天上下文 / 服务容器），无法零依赖实现，统一转发宿主 `jcc slash_call`；jcc 侧用 `jcc tool call slash <命令>` 启动它，形成 `jcc → exe → jcc` 进程隔离链 |
| Git Bash 兼容 | 命令名归一化：`/agents` 被 MSYS 展开成 Windows 路径时取末段还原；`--exe` 等透传参数不受影响 |

真机验收：`jcc tool call slash -h`（99 命令总览，退出码 0）、`jcc tool call slash agents -h`（单命令参数，退出码 0）、`jcc tool call slash /agents -h`（经 Git Bash 展开后仍正确恢复，退出码 0）、`file` / `git` 组回归通过。

**诚实边界**：jcc 进程隔离执行已打通，但被启动的 exe 分两类——`git`/`file`/`shell`/`tools` 组是本地实现（真隔离，离开宿主可跑）；`slash` 组与其余 8 个分组仍是转发实现，exe 会再转发宿主（`jcc → exe → jcc` 进程链，工具逻辑仍落在宿主进程）。要做成完全隔离，需把这些组也逐组做实本地实现。

### 3.2.6 主请求链路切换 — 首轮 `tools` 从 506 降到 4（步骤 9）

前面把工具拆成 exe，只是把能力物理外置；**真正决定首提示词体积的开关在这里**：只要 `tools` 字段还是全量 schema，拆多少 exe 都不影响请求大小。

| 项 | 改动 |
|----|------|
| 数据源 | 三个 provider（OpenAI / Responses / Anthropic）的 `BuildToolsFromKernel` 全部删除，改为 `BuildBaseTools`：只保留 `resources/tools/base.yaml` 里登记的 id，其余 540+ 工具不再进入协议原生 `tools` 字段 |
| `tool_groups` | 退役——`request.ToolGroups` 不再写入（三个 Type 上的字段保留仅作兼容，恒为空） |
| 两阶段加载 | `CreateSecond*RequestWithDescriptions` 已无调用方，随 `tool_groups` 一起失效 |
| 提示词 | `ToolsSection` 重写：只推荐 `base.yaml` 里真实声明的工具，并给出 `jcc tool tree / find / help / call` 四步发现通道；删除 `Glob` / `Grep` / `TodoWrite`（已不在首轮清单）与 `tool_search` `list_groups` `map[...]` 三级下钻文案 |
| schema 来源 | 参数 schema 取内核元数据、描述取 `base.yaml`。理由：handler 就在内核里，用它的参数定义能保证 LLM 看到的必填项与执行期校验完全一致；而给模型看的文案仍以 YAML 为单一数据源 |
| 回归守卫 | `BuildBaseTools_*`（9 个单测，三个 provider 各 3 个）锁定「非基础工具一律不进 tools 字段、描述来自 YAML」 |

**同时修正了一个假工具**：`base.yaml` 原先登记的第 3 项 `code_execution` 在 546 个内核工具里**并不存在**（是凭空命名的）。步骤 9 一旦接上，LLM 会拿到一个永远「工具不存在」的槽位。编译/构建本就由 `bash` 覆盖，故改为真实高频的 `file_edit`（局部查找替换，与 `file_write` 的整体覆写互补）。`BaseToolRegistryTests` 7/7 通过，`jcc tool base` 真机输出已变为 `file_read / file_write / file_edit / bash`，`file_edit` 走进程隔离实跑成功（写→改→读回验证）。

### 3.2.7 自包含装配目录 — jcc 离开仓库开发布局也能启动子进程

进程隔离执行器有一处隐含前提：分组 exe 得能被找到。开发态靠仓库里的 `artifacts/bin/jcc_tool_<组>/`，发布态没有这个路径，等于「拆了 exe 但部署后调不到」。

| 项 | 实现 |
|----|------|
| 脚本 | `non_deliverables_tools/scripts/Pack-ToolNodes.ps1` → `<Target>/tools/<组>/`，每组装 apphost + 程序集 + `deps.json`/`runtimeconfig.json` + `node.yaml` + `help.txt` |
| 按需编译 | 只在缺 exe 时编该组；`obj` 被清过时先按需 restore 一次；单组失败不影响其余组，末尾汇总并返回非 0 |
| jcc 消费 | 目录发现与 exe 定位都认 `JCC_CLI_TOOLS_DIR`（`jcc tool tree` 首行会打印实际解析到的目录），或直接放到 `<jcc>/tools/` |
| 实测 | 13 组 / 9045 KB / 装配 23.6 秒；`jcc tool tree` 首行指向装配目录，`jcc tool call file file_read` 退出码 0，装配后的 exe 自带 `-h` |

**诚实边界**：装配产物是框架依赖构建（每组约 680 KB，含契约层 DLL），不是单文件；AOT 单文件本机不可测（缺 `advapi32.lib`，`reg.exe` 被安全策略拦截）。

### 3.2.8 入口统一与逐组做实进展（2026-11-16）

**入口统一**：13 个 exe 原本各写一份「`-h` / `--list-local` / 参数解析 / 本地分发 / 转发宿主 / 退出码」，到第 6 组时已经长出差异（catch 过滤器不同、未知工具提示各写一套）。现收到契约层 `CliNodeRunner` + `CliNodeDefinition`：

| 关注点 | 收口位置 |
|--------|----------|
| `-h` / `<工具> -h` / `--list-local` | `CliNodeRunner`（帮助文本仍读各组内嵌 `help.txt`，不重复维护说明） |
| 参数解析 | 一处实现，支持 `--k v`、`--k=v`、单横线短选项（`-i` / `-A 3`，排除 `-5` 这类负数） |
| 未知工具 | 按帮助文本的工具清单判定，给近似名建议（包含关系 + 编辑距离 ≤ 2），退出码 2 |
| 本地/转发分发 | `CliNodeDefinition.Resolve` 返回 null 即转发；本地异常统一映射退出码 2 并给下一步 |
| 转发宿主 | `jcc mcp_call <工具> <json>`，`ArgumentList` 传参，失败退出码 3 |
| 委托独立 exe | `DelegateExecutable` 声明后改走另一进程（github → `jcc-gh.exe --call-tool`），定位顺序：环境变量 → 同目录 → 同目录 `delegate/` → 上一级目录 → PATH，缺失退出码 3 且提示缺的是哪个 exe；命中后 `--list-local` 自报 `delegate_path=`、`-h` 打印该绝对路径，否则无从判断「跑的是刚编的还是几个月前部署的那份」 |
| `-h` 输出分档 | 工具数 ≤ 20 的组输出全文；超过则只输出「标题 + 用法 + 分组索引」，详情走 `-h <工具名>` 或 `-h <关键字>` |

**`-h` 为什么必须分档**：github 组 172 个工具的完整参数表是 1037 行 / 70 KB（约 2 万 token），LLM 调一次 `-h` 就吃满上下文，而它通常只需要「这组有哪些工具」。分档后各组体积：github 69926→2315、slash 28247→1467、system 21125→1524、search 23725→1161、shell 12414→846 字节；file/git/web/tools 四组维持全文（≤20 个工具，全文反而更有用）。索引按名字前缀折叠（`gh_issue/` 收 15 个），有类别分节时（斜杠命令的 `[Agent]`）直接用类别当分组键。

**参数解析的一条硬约束**：长选项必须「真的是键」（`--` 后全是字母/数字/`_`/`-`，或遇到 `=`）才算选项。此前只判 `StartsWith("--")`，导致 unified diff（必然以 `--- a/x` 开头）被整段当成选项名，`file_apply_patch` 永远报「没有可用的 hunk」。同一原因，**值本身以 `-` 开头时要写成 `--key=值`**（如 `--pattern=-class`），否则会被当成下一个选项。

结果：13 组 `Program.cs` 退化为 10~20 行声明（git 组保留「工具 id → git 命令行」翻译，经 `ArgBag(options)` 复用已解析参数，不再有第二套 `--key` 规则）。

**逐组做实清单（`--list-local` 自报，2026-11-17 实测：local 217 + delegate 173 + host 250 = 640）**：

口径说明：工具总数为 `node.yaml` 的 `tool_count` 之和 = 640（12 个 MCP 分组 541 + 斜杠命令 99）。扫描器报的 546 不是总数，而是**原始命中条数**（同一工具名在多处登记会重复计入，实测多 7 条），去重后为 541；两个数字的关系见 3.2 开头的「口径对齐」。

| 组 | local | delegate | host | 计 | 依据 / 仍留宿主的理由 |
|----|-------|----------|------|----|----------------------|
| github | 0 | 173 | 0 | 173 | 实现已在 `modules/tools/gh`（18K 行，自带 REST 调用与 hosts.yml 凭据）且本身是独立 exe；分组 exe 用 `--call-tool` 直调，不经宿主 |
| slash | 5 | 0 | 94 | 99 | local：`/color` `/env` `/heapdump` `/help` `/version`；其余依赖会话上下文与服务容器 |
| system | 24 | 0 | 48 | 72 | local：`sleep*` / 进程信息 / 窗口闪烁与通知 / 诊断修复 / `permission_*` 7（读写 `.jcc/permission/rules.json`，宿主按内容戳感知外部写入）/ `config_*` 2 / `policy_list` / `model_search`；留宿主 48 = agent 控制、analytics、cron、TUI |
| media | 60 | 0 | 0 | 60 | 全部 local：鼠标注入、GDI 截图、UI Automation、透明窗标注、四叉树场景、VCR 录制，直接用 Win32 API |
| agent | 29 | 0 | 30 | 59 | local：计划 8 + 任务队列 13 + `todo_*` 3 + `worktree_*` 8（真相源是 git，用 plumbing 读写）+ `cron_validate`；留宿主 30 = 活 agent 控制（起 subagent、发消息、等结果） |
| search | 14 | 0 | 33 | 47 | local：`glob` / `grep`（优先 `rg --json`）/ `search_*` 家族 / `symbol_search`；留宿主 33 = `code_index_*` 与 `graph_*`，依赖宿主内存里的 `CodeIndexerRegistry` 实例 |
| code | 32 | 0 | 0 | 32 | 全部 local：`.ipynb` 是纯 JSON（`JsonNode` 直读）；`lsp_*` 自带 LSP 客户端（stdio JSON-RPC，起独立语言服务器进程，短生命周期以免第二份索引）；`generate_*` / `analyze_*` 走模型 HTTP 直调 |
| shell | 11 | 0 | 16 | 27 | local：`bash` / `powershell` 族 + `repl` / `evaluate_expression` / `execute_csharp_code` / `terminal_capture`；留宿主 16 = 构建 / 沙箱 / 终端会话，依赖宿主进程注册表与中间件栈 |
| mcp | 7 | 0 | 18 | 25 | local：`auth_*` 7（凭据落盘）；留宿主 18 = 连接、能力枚举、工具/资源/提示词调用，都在宿主进程内 |
| tools | 9 | 0 | 9 | 18 | local：`skill_batch` / `skill_debug` / `skill_list` / `skill_simplify` / `skill_stuck` / `skill_verify` / `test_tool` / `tool_list_templates` / `tool_show_template`；留宿主 9 = `tool_score*` / `tool_hypergraph`（路由评分由宿主定时器维护，读文件也读不对）、`discover_skills` / `skill_search` / `skill_recommend` / `skill_execute` / `tool_create`（索引是宿主全量视图 / 注册进当前会话表） |
| file | 13 | 0 | 0 | 13 | 全部 local（BCL）：读写 / 正则替换 / 行操作 / `apply_patch`（unified diff，含逐行诊断、BOM 与 CRLF 保真）/ `send_user_file` |
| git | 10 | 0 | 0 | 10 | 全部 local → `git` 子进程；参数→命令行翻译，零宿主依赖 |
| web | 3 | 0 | 2 | 5 | local：`download_file`（分块并发 + 断点续传 + MD5）/ `web_fetch`（HTTP 取回 + 同主机重定向跟随 + 二级模型提炼）/ `web_to_markdown`（自研 HTML→Markdown）；留宿主 2 = `web_search`（7 家 provider 选择矩阵，两个实现即两处决策）/ `web_browser`（需浏览器实例） |

**三类执行方式**（`node.yaml` 的 `mode`）：`local` 本 exe 内实现；`delegate` 委托另一个独立 exe（不经宿主，与 local 同档计入隔离）；`host` 转发宿主。三者都可由 `--list-local` 自报（委托时输出 `delegated_to=jcc-gh` 与实际解析到的 `delegate_path=`），`-h` 会打印当前工具的执行方式。

**委托执行器的落位**（两套布局都要成立，否则 delegate 会静默退回 PATH 上的旧副本）：
- 开发布局：`jcc_tool_github.csproj` 在 `AfterBuild` 把 `artifacts/bin/gh/<cfg>/net10.0/` 的产物拷进本工程输出目录的 **`delegate/` 子目录**。不能平铺到输出目录——gh 是卫星项目，输出里带整套引擎（85 个文件），平铺会 ① 破坏工具节点的依赖墙（本组只该有 5 个 DLL）；② 用 gh 侧那份更旧的 `Abstractions.Primitives.Tools.dll` 覆盖本组刚编的，症状是「重新编译了但行为没变」（实测踩过）。
- 装配/部署布局：`tools/<组>/jcc-tool-<组>.exe`，委托执行器 `tools/jcc-gh.exe` 由上级目录规则命中，20 MB 只放一份。

**对账脚本**：`non_deliverables_tools/scripts/Verify-ToolNodes.ps1` 做四件事——① `--list-local` 的 local 数与 `node.yaml` 的 `mode: local` 条数必须相等（实现与登记漂移即失败）；② local 工具的 **id 集合**必须一致（只比数量抓不到「A 从 local 换到 host、B 从 host 换到 local」这种等量互换）；③ `tool_count` / `tools` 条目数 / `-h` 索引里的工具名个数三者一致；④ `-h` 体积不超阈（大组必须走索引）、单工具 `-h` 能定位到参数表。加 `-Sample` 才真跑，且只用无副作用工具（读文件 / git 状态 / glob / worktree 列表 / sleep 1 秒 / 临时目录里建一个 notebook 再读回），校验脚本不改仓库。当前实测输出：`共 13 组 / 640 个工具，进程隔离 390（60%），其中 1 组走 delegate`。

> 2026-11-16 口径修正：不再说「其余 411 个转发宿主 / 进程隔离 35%」。
> 按用户明确的心智模型——**Agent 自身功能（配置/记忆/权限/会话等依赖宿主状态的）保留在 jcc 内；
> 能被外部调用的工具（gh/rg 等）才做独立 exe**——`jcc tool call` 对 `mode: host` 的工具直接在当前
> jcc 进程执行 `mcp_call`，不再先起分组 exe 再起 jcc 子进程（那白白多两层进程）。
> 因此分界从「隔离 vs 转发」改为「独立 exe 实现的工具 vs 留在 jcc 内的 Agent 功能」，
> 数字不变（228 独立 exe / 412 Agent 功能），但不再暗示后者是「没做完的隔离」。

> 2026-11-17 口径修正：上面的 228/412 是当日快照，后续逐组下沉后已不适用。以 `Verify-ToolNodes.ps1`
> 的实测输出为准，三分法口径为 **local 217 + delegate 173 + host 250 = 640**，
> 「不经过宿主」= local + delegate = 390/640（60.9%；脚本按整数向下取整打印 `60%`）。不要再用把 local 与 delegate 混算的
> 「独立 exe 实现 xxx」单一数字——delegate 组（github）转发的仍是独立 exe（`jcc-gh.exe`），
> 与 local 在「不经宿主」这一点上同类，但在「谁实现」这一点上不同。

另设 `-DeclarationsOnly`：只验声明侧自洽（`tool_count` / `local_tool_count` 与条目数对得上、`mode` 只有 local/delegate/host、工具 id 不重复、`exe` 名与组名一致、`delegates` 段与 `group_map.yaml` 双向一致、13 个分组工程与 `groups:` 段双向一致），不编译、不跑 exe，几秒完成。这部分已进 CI 单测矩阵（job `Tool Nodes - declarations`），因为不需要 13 个 exe 就能拦住「登记与实现漂移」。

完整对账（含编译 13 个分组 exe、`--list-local` 自报、local id 集合、`-h` 体积与定位、抽样真跑）也已进 CI（job `Tool Nodes - reality`，`windows-latest`，15 分钟超时）——此前它只靠人记得在本地跑，等于不存在。CI 冷启动不走本地快路径：`--no-restore` 与 `-p:BuildProjectReferences=false` 假设依赖产物已就绪，干净容器里没有 assets 文件也没有契约层 DLL，所以该 job 用 `-FromScratch` 让 MSBuild 自己还原并构建契约层（契约层只依赖 YamlDotNet、`ExcludeStructura=true`，成本很低）。

`slash` 组不在 `groups:` 段是设计如此——它由 `[ChatCommand]` 经 `generate_slash_cli_node.py` 生成，没有 MCP 分类可映射，脚本里以显式例外登记并注明原因。

**为什么剩下 250 个（`mode: host`）不硬做**：按组分布为 `slash` 94（会话命令）、`system` 48（agent 控制 / analytics / cron / TUI）、`search` 33（宿主内存索引）、`agent` 30（活 agent 控制）、`mcp` 18（连接与认证）、`shell` 16（进程注册表）、`tools` 9（技能索引与共享评分）、`web` 2（浏览器实例）。归到依赖上只有三类：① **宿主内存里的活对象**（已注册的 indexer、运行中的 agent / 定时器 / 终端会话、进程表、MCP 连接）——exe 起一个新进程就拿到另一份空对象；② **宿主维护的派生状态**（技能索引、路由评分、工具注册表），读文件要么读不到、要么读到过期值；③ **需要长生命周期进程的能力**（浏览器、LLM 会话上下文、子代理 fork）。在零依赖 exe 内等价实现任何一类，要么引入整套引擎（81 DLL / 16 MB，违反依赖墙），要么分叉出第二份真相源。这是**能力边界，不是遗漏**。

> 2026-11-17 补充：250 已逐组验过实现，不再是「待评估」。典型反例是 `tool_score` 系列——健康记录确实落盘，但参与路由的是 `ToolHypergraphScorer` 里宿主定时器维护的共享评分，exe 读到的文件值过期且与路由实际用值不一致，**「能读到 ≠ 读得对」，诊断类工具错报比缺报更有害**；`graph_register/unregister/repos` 的注册表是纯内存 `CodeIndexerRegistry`（无落盘，下游 `graph_*` 靠同一实例取 indexer）；`skill_*` 的索引覆盖宿主发现的全部技能（磁盘 + 插件/市场），自扫即第二份清单。逐条证据见 TASK082 第十七轮。此前判定的「能力边界」项（`lsp_*`、`permission_*` 写类、`web_fetch`、`worktree_*`）已分别于第十三~十五轮下沉，说明这里的边界是逐条验出来的，不是一次划定的。

**判定原则（重要）**：只有「宿主无状态依赖」才本地实现。像 `memory_*`、`permission_*`、任务/计划类工具，其数据落在宿主持有的存储里——在 exe 内重写一份会分叉出第二个真相源（LLM 在 A 处写、宿主在 B 处读），比不隔离更糟。这类工具标 `mode: host`，**直接在 jcc 进程内执行**（2026-11-16 起）——它们本就是 Agent 功能，留在 jcc 内是正确归属而非退让。分组 exe 对它们没有实现职责，只有 local/delegate 工具才需要独立 exe。`-h` 会打印「执行方式: Agent 功能，jcc 内执行」让调用方可审计。

**安全边界**：本地化的 `bash` / `powershell` 直连操作系统，绕过宿主 Shell 中间件栈与 `DangerousCommandCatalog`。生产环境命令执行仍应走宿主；该组本地实现只用于进程隔离验证与离线可用性，已在组入口注释中标注。

**转发路径的隐含依赖（实测 2026-11-16）**：未本地化的工具走 `jcc mcp_call`，而宿主的进程内 handler 注册表由 `McpToolDispatch` 生成器产出、且依赖 Hub：

| 场景 | 实测结果 |
|------|----------|
| 无 Hub 直接调用 | `jcc mcp_call config_list '{}'` → 致命错误「Hub 服务不可达」 |
| `JCC_ALLOW_DIRECT_FALLBACK=1` | `jcc mcp_list` → `total_count: 0`；`mcp_call config_list` → `TOOL_ERROR 未找到工具` |

结论：**`modules/generators/mcp_tool_dispatch_generator/` 现在不能归档**（TASK082 步骤 9 的前提不成立）——转发兜底正是靠它注册的 handler。这也解释了为什么「剩下 250 个 host 工具真隔离」不能靠转发达成，只能逐组做实或改走 delegate。无 Hub 环境下的转发验收需先起 `jcchub.exe`，或在 CI 里注入假 Hub。

### 3.3 对 ADR 0149 的显式收窄

ADR 0149:18「减少 exe 数量 — 不要搞那么多 exe」在**交互宿主**语境下仍然成立（`jcc.exe` + `NativeGui.Host.exe` 保持），但**不适用于工具层**：工具 exe 不是用户交互宿主，而是能力的物理封装单元。本次决策把工具层从「宿主内进程」改为「独立可执行文件」，exe 数量显著增加。记录为对 0149 适用范围的收窄，而非整体废弃。

### 3.4 不做什么

- **不删除文件** — 生成器项目归档到 `.xxx/`，引用同步修复
- **不动 `[Register]` DI 生成器** — 838 处属服务注册，与工具 schema 是两回事
- **不新增 MCP 分组能力** — `tool_groups` 相关路径随工具迁移一并退役

---

## 4. 工程代价与缓解（如实记录）

| 风险 | 量级 | 缓解 |
|------|------|------|
| NativeAOT 独立 exe 编译时间/体积 | 540 个 exe，非线性增长 | **先垂直切片实测单 exe 成本**（编译秒数 / 体积 / 依赖数），用真实数据决定批量策略；工具 exe 只允许引用 contracts + 必要 abstractions，禁止引用整个引擎 |
| 跨工具共享服务断裂 | 现工具普遍注入 `IFileSystem` / `ITelemetryService` / `MiddlewarePipeline` / `IProfileManager` | 工具 exe 内自建最小依赖；共享逻辑下沉到契约层；禁止把引擎 DI 容器搬进工具 exe |
| 安全守卫失效 | Shell 15 中间件 / `DangerousCommandCatalog` / 路径守卫原本在宿主进程 | 独立 exe 的调用仍经 bash 工具，宿主侧守卫不变；工具 exe 自身补最小输入校验 |
| 生成器移除导致全仓编译失败 | 16 域 slnx + 4 个 Analyzer 引用 | 每批迁移后立即 `Build-AllDomains.ps1` 全仓编译；归档前先切换所有消费方 |
| 小模型不会用 CLI 探索 | 行为退化 | 系统提示词保留 3 行自然语言引导（不是语法教程）；基础 4 工具覆盖高频操作 |

---

### 4.1 依赖墙收敛实测（2026-11-15）

建立 `modules/tools/cli_nodes/cli_node.props` 共享配置：工具 exe 只引用 `Abstractions.Primitives.Tools` 契约层，关闭全仓分析器 / 代码风格 / 文档生成 / Structura 全局引用，AOT 改为发布阶段显式开关。最小样板为 `modules/tools/cli_nodes/sample/`。

| 指标 | 基线（`jcc-rg` 引 `Infrastructure`） | 收敛后（clean publish） | 变化 |
|------|-----------------------------------|------------------------|------|
| 依赖 DLL 数 | 81 | **5** | −94% |
| 输出目录体积 | 16 MB | **653 KB** | −96% |
| 构建依赖项目数 | 80+ | **2**（契约层 + 工具） | −97% |
| 首次编译 | 1m33s | 9.8s | −89% |
| 增量编译 | — | **1.94s** | 540 个串行约 17 分钟 |
| AOT 发布 | — | 本环境不可测（见下） | 环境限制 |

根因：`Infrastructure.csproj:17-95` 单项目挂 20+ ProjectReference + 5 个 Microsoft.Extensions 包 + 2 个源码生成器；`Directory.Build.props:148-152` 另给所有 net10.0 项目全局注入 `Structura`；`Directory.Build.props:64` 在 Release 全局开 AOT。三者叠加导致每个工具 exe 都被拖入整个引擎。

**AOT 实测的环境限制（如实记录）**：`dotnet publish -p:PublishAot=true` 在本机链接阶段报 `LNK1181: 无法打开输入文件 advapi32.lib`（Windows SDK 链接库不全），且工具链调用的 `reg.exe` 被安全策略拦截。按规则未重试、未绕过；AOT 单文件体积待具备完整 Windows SDK 的 CI 环境补测。当前 AOT 开关设计为 `-p:CliNodePublishAot=true` 显式启用，不影响日常编译速度。

**由此产生的批量迁移硬约束**：所有工具 exe 必须 Import `cli_node.props`，禁止新增 `Infrastructure` / 引擎 / DI 容器 / 源码生成器引用；`YamlDotNet.dll`（293 KB）是剩余依赖中的最大项，若后续需再压缩，方向是编译期把 `node.yaml` 转为内嵌纯文本帮助。

---

## 5. 替代方案（考虑过但放弃）

| 方案 | 放弃原因 |
|------|---------|
| v1：复用 `mcp_call` / `mcp_schema` / `mcp_search`，不新增 exe，Profile 只做开关 | 用户否决。工具描述仍以 MCP schema 形式存在，未真正外置；且沿用了被判定为错误层的 MCP 分组 |
| 只把 `FilterDeferredTools` 推广到全部供应商 | 仍在错误的层修修补补，schema 会随 `tool_search` 往返累积 |
| 每工具一个独立 csproj 但共享宿主 exe（薄壳） | 不满足「独立 CLI.exe + 各自 `-h`」；跨 exe 时生成器仍失效，问题只解决一半 |
| 保留生成器，仅把描述移到 YAML | 生成器按程序集扫描的本质约束未变，独立 exe 仍无法注册 |

---

## 6. 实施路径（渐进式，每步编译 → 测试 → commit）

| 步骤 | 内容 | 状态 |
|------|------|------|
| 1 | 备份 tag + ADR v1 + TASK082（已完成 `211f4f379`） | 已完成 |
| 2 | **本 ADR v2 修订 + TASK082 任务重排** | ✅ 已完成（v3 定稿、状态 accepted） |
| 3 | 契约层：`ICliToolNode` / `BaseToolManifest` DTO / YamlDotNet Loader / `BaseToolRegistry` / CLI 搜索下钻 | ✅ 已完成（13/13 单测） |
| 4 | `resources/tools/base.yaml` 注册 4 个基础工具 + 单元测试 | ✅ 已完成（`jcc tool base` 真实 exe 验收） |
| 5 | 垂直切片：改造 `jcc-rg.exe`（`node.yaml` + `-h` + 独立可运行），实测单 exe 编译/体积成本 | ✅ 已完成（实测 81 DLL / 16 MB，见 TASK082 §4） |
| 6 | 依赖墙收敛 + `cli_node.props` 共享配置 + AOT 成本实测 | ✅ 已完成（81 DLL/16MB → 5 DLL/653KB，增量编译 1.94s） |
| 7 | 只读扫描器 + `group_map.yaml` 按 12 大类重切，生成各组索引/帮助/exe，`jcc-tool-git.exe` 本地实现样板 | ✅ 已完成（12 组 / 去重后 539 工具，扫描原始命中 546；42 个旧碎组归档 `.xxx/`；3 组编译零警告 + 真机验收） |
| 8 | 逐组做实本地实现（混合模式）：13 组全部做实，`lsp_*` / `permission_*` 写类 / `web_fetch` / `worktree_*` 边界项逐条验伪后下沉 | ✅ 已完成（13 组；当前门禁 635 工具 / 隔离 388 = local 215 + delegate 173，host 247 为闭合边界，见 TASK082 第十七轮） |
| 8b | **进程隔离执行器** `jcc tool call <组> <工具>`：jcc 启动分组 exe、透传参数、回传 stdout/stderr/退出码，不初始化引擎 DI | ✅ 已完成（七连真机验收，退出码 0/2/3 全覆盖） |
| 8c | **斜杠命令独立 exe** `jcc-tool-slash.exe`（99 命令 / 15 分类）+ `jcc tool call slash <命令>` 进程隔离调用 | ✅ 已完成（生成器 + 真机验收，含 Git Bash 命令名归一化） |
| 9 | 切换主请求链路：首轮 `tools` 只读 `BaseToolRegistry`；退役 `tool_groups` / 两阶段加载 / `ToolsSection` 三级下钻 | ✅ 已完成（三个 provider 的 `BuildBaseTools`；`BuildToolsFromKernel` / `BuildAnthropicToolsFromKernel` 已删除；`request.ToolGroups` 不再写入；9 个单测改写为「只发基础工具」契约） |
| 10 | 目录节点化重组 + 全部消费方切换（原计划含归档生成器，已作废）+ 修复引用 | ✅ 已完成：自包含装配目录落地（`Pack-ToolNodes.ps1` → `tools/<组>/`，13 组；jcc 经 `JCC_CLI_TOOLS_DIR` 真机消费通过）；`mcp_tool_dispatch.generator` 是转发兜底的持久组件，**不归档**（见本节结论与文档头「与原文的偏差」） |
| 11 | 全仓编译 + 全量测试 + 真实 exe 验收 + 四列验收表 + ADR 转 accepted | ✅ 已完成（PR #682 全仓编译 + 全量测试通过；`Verify-ToolNodes.ps1` 13 组对账零偏差；ADR 2026-11-17 转 accepted） |

---

## 7. 验收标准

| 验收项 | 方法 |
|--------|------|
| 首次请求 `tools` 字段只含 4 个基础工具 | 真实 exe + debuglog 抓 `[WIRE]` 请求体 |
| 请求体字节数量级下降 | 与 466KB 事故基线对比 |
| 基础工具由 YAML 注册 | `jcc tool base --dump` 输出 4 条，与 `base.yaml` 一致 |
| 任意分组 exe 独立运行 | `jcc-tool-git.exe git_status` / `git_log` 真实执行，不依赖会话 |
| 任意工具 `-h` 自描述 | `jcc-tool-git.exe -h` 分组总览 + `<工具名> -h` 单工具详情，文本来自现有 `[McpTool]` 特性 |
| 描述数据不进提示词，也不重复维护 | 脚本只读扫描源 .cs，未修改任何特性；系统提示词快照无工具参数描述 |
| CLI 搜索下钻 | `jcc tool find <query>` / `jcc tool tree` 实测 |
| MCP 分组已退役 | 代码检索无 `tool_groups` 生产路径 |
| 全仓编译 + 全量测试 | `Build-AllDomains.ps1` + mainAgent 全量测试 |

---

## 8. 决策记录

| # | 问题 | 决策 | 理由 |
|---|------|------|------|
| 1 | 是否新增 exe | 是，工具层全量独立 exe；宿主仍 2 exe | 工具描述必须物理外置，`-h` 是协议无关的自描述 |
| 2 | 参数描述放哪 | `node.yaml` / `base.yaml`，单一数据源 | 去掉生成器后无编译期扫描，YAML 是唯一 SSOT |
| 3 | 发现机制在哪层 | CLI 目录树 + 搜索，不在 MCP | 供应商协议不提供分组；CLI 原生有路径与 grep |
| 4 | 生成器如何处理 | 渐进退役，归档到 `.xxx/`，不删除 | 禁止删除文件；需先切换全部消费方 |
| 5 | 批量迁移策略 | 先垂直切片实测成本，再按域分批 | 540 个 AOT exe 成本未知，禁止盲目全铺 |

---

## 9. 2026-11-16 补记：目录 id 与运行时注册名对齐（生成器的假 id）

只读扫描器的 `to_snake(枚举成员名)` 会把 `[McpTool(...)]` 里的枚举常量翻成**成员名的驼峰转写**，
而内核注册表用的是 `[EnumValue("...")]` 字符串。两者在 33 个工具上不一致，例如：

| 生成器算出的假 id | 运行时真名 | 后果 |
|---|---|---|
| `file_read` / `file_write` / `file_edit` / `file_apply_patch` | `read` / `write` / `edit` / `apply_patch` | `base.yaml` 三条全匹配不上，首轮 tools **只剩 bash** |
| `code_index_search` / `code_index_stats` 等 23 个 | `search_symbol` / `search_stats` 等 | `jcc tool call search ...` 被目录校验层拦死 |
| `mcp_auth_o_auth2` / `sub_agent_control` | `mcp_auth_oauth2` / `subagent_control` | 同上 |

**决策更新（覆盖第 8 节决策 2 的表述）**：YAML 仍是描述/参数的单一数据源，但**工具 id 的单一数据源是运行时
`[EnumValue]`**，不是生成器对 C# 标识符的猜测。新增约束：

- 生成器扫描全仓枚举，按「枚举类型 → 成员 → EnumValue」解析 id；`XxxToolNameEnumConstants.Member` 剥掉 `EnumConstants` 后缀再查表；
- 同名成员跨枚举有歧义时不用「取第一个」（`AllowedPromptTool.Bash="Bash"` vs `ShellToolName.Bash="bash"`），歧义与查不到都 fail-fast；
- 本地实现的注册键（`groups/file/private/*.cs`）、`base.yaml` 的 `id`、提示词里的工具名，全部以解析后的 id 为准；
- 改名不是增补；同轮把两个此前漏收的真实工具（`list_peers` / `subscribe_pr`，描述走 `StringKey` 本地化键）补入目录，并排除测试项目里的 `[McpTool]` 桩，总数由 638 调整为 **640**（541 MCP + 99 slash）。

**验收**：`python scripts/migrate_mcp_tools_to_cli_nodes.py --scan modules --out modules/tools/cli_nodes/groups` 零 warn；
`Verify-ToolNodes.ps1 -DeclarationsOnly` 声明自洽；`jcc tool base` 4 条；`jcc tool call file read/write/edit` 与
`search_stats` 真机退出 0。`BaseToolRegistryTests` / `ToolsSectionTests` / 三个 provider 的
`BuildBaseTools` 测试均改为断言运行时名。

---

## 10. 2026-11-16 架构归属决策：Agent 功能留 jcc 内，外部工具才是独立 exe

用户原话：「我感觉是不是做错了？如果是 Agent 的功能，应该保留在 jcc 内；如果是可以外部调用的，
例如 gh、rg，还有其他，就应该另外独立的 exe，这个 exe 就是一些工具。」

这纠正了此前「所有工具都要进程隔离、35% 是没做完」的错误框架。正确的判定轴不是「隔离程度」，
而是「这个能力属于谁」：

| 归属 | 例子 | 执行位置 | mode |
|---|---|---|---|
| **外部可调用工具** | gh / rg / file_* / git_* / shell / search_* | 独立 exe（local 本 exe 内实现，delegate 委托 jcc-gh） | `local` / `delegate` |
| **Agent 自身功能** | config_* / memory_* / permission_* / session / slash / task 队列 | 留在 jcc 进程内（`mcp_call`） | `host` |

**代码落地**：
- `CliToolCommand.RunCallAsync`：`mode: host` 且未显式指定 exe 时，直接调
  `RunHostToolInProcessAsync` → `McpCallCommand.ExecuteAsync`，跳过分组 exe。保留 `--timeout` 语义（超时 124）。
  local/delegate 仍走 `ResolveGroupExe` + `LaunchAsync`，不变。
- 文案统一：`jcc tool tree` / `tool help` / `--list-local` 从「进程隔离 227（35%）／转发宿主」
  改为「独立 exe 实现 228（35%）／Agent 功能，jcc 内执行」，避免把后者读成「不可用／没做完」。
- `CliToolNodeTests` 断言同步。

**收益**：host 工具原先 `jcc → 分组 exe → jcc mcp_call` 三层进程，现在 `jcc → mcp_call` 一层；
少两次进程启动。真机验证三条路径：`host config_list` / `search_stats` / local `read` / delegate `gh` 均退出 0。

**未变**：工具总数 640，独立 exe 228（35%），Agent 功能 412；依赖墙、delegate 定位顺序、名称对齐等前序决策全部保留。

> 本节是 2026-11-16 该次决策的当日记录，里面的数字是当天快照（`228/412`、`638`）。现行口径见 3.2.8 的
> `2026-11-17 口径修正`（local 217 + delegate 173 + host 250 = 640），不要引用本节数字作为现状。
