# 0267. 工具三层放置（本进程 / 独立进程 / 外部 MCP）、静态基础工具面与 `exec` 宿主调度

> 根因：ADR 0266 仍把宿主状态工具挂在分组 exe 上，由 `jcc-tool-<组>` 启动新的 `jcc` 进程（`mcp_call` / `slash_call`）转发执行；TODO、蜂群、压缩上下文、门控状态、权限与 MCP 连接都在宿主进程内存里，子进程既拿不到真实状态，也让工具实现与分组 exe、宿主 CLI 三处耦合。同时 `tools` 字段与系统提示词一旦随运行期信号或 MCP 发现变化而重建，会打断 provider 前缀缓存；门控工具经 `jcc tool call` 新进程调用也无法操作宿主会话。
> 触发条件：涉及 `resources/tools/base.yaml`、`tool_exposure.yaml`、`cli_groups.yaml`、`group_map.yaml`、各 `modules/tools/cli_nodes/groups/*/node.yaml` 与 `Program.cs`、`CliNodeRunner`、`EffectiveTools` / `ToolExposureManifest` / `ToolExposureAnnouncer`、`CliToolCommand` / `McpCommand`、`ToolsSection`、`tools.yml`、宿主 MCP 工具注册或新增基础工具时适用。
> 有效期：2027-12-30（新增放置类型、暴露方式、MCP 调用通道或基础工具集合变更即重估）

- 状态：accepted（2026-12-30）
- 取代：[ADR 0266](0266-tool-exposure-registry-and-composable-gates.md) 的 D2（通道/送达）、D4（公告调用句式）与 D8（动态工具子进程 CLI 直达）；ADR 0266 的逐工具登记、可组合门控枚举、运行期信号与开关分级继续有效。
- 关联：[ADR 0157](0157-tool-exposure-data-driven-node-cli.md)（数据驱动节点 CLI） · [ADR 0265](0265-tool-catalog-unified-entry-and-error-first.md)（目录统一入口） · [ADR 0241](../architecture/0241-jcca-project-style-regulation.md)（开关与二值验收） · [TASK389](../../task/TASK389-工具暴露统一登记表与可组合门控落地.md)

## 1. 不变量（最高效力，任何实现不得违反）

1. **前缀稳定不变量**：同一会话内，协议 `tools` 数组与系统提示词对同一静态配置逐字节稳定；运行期信号（报错、窗口、MCP 工具发现/掉线、权限变化）一律不得增加、删除、重排或改写 `tools` 数组与系统提示词。常规变化只能**追加聊天记录**。
2. **唯一可重写历史的情形是上下文压缩**：压缩按既有压缩管线合法改写历史；除此之外任何功能不得回退、删改已发送消息。
3. **宿主状态不离开宿主进程**：依赖会话、DI、TODO、蜂群、上下文压缩、门控信号、权限代理或 MCP 连接状态的工具，一律在宿主 `jcc` 进程内执行，禁止启动新的 `jcc` 进程代替执行。
4. **跨进程工具独立成 exe**：不依赖宿主状态的工具归入独立分组可执行文件（`jcc-tool-<组>`），由 `bash` 直接执行；分组 exe 不得转发宿主，不得引用宿主内部程序集。
5. **门控不是权限边界**：门控只决定何时追加公告；执行入口仍按放置规则与权限策略校验，越权或门控未打开一律 fail-closed。

## 2. 三个正交维度与可组合枚举

| 维度 | 枚举 | 取值 | 语义 |
|---|---|---|---|
| `placement` | `ToolPlacement` | `in_process` / `process` / `mcp` | 在哪里执行：宿主进程内 / 独立分组 exe / 宿主代理的外部 MCP 工具 |
| `exposure` | `ToolExposureGate`（`[Flags]`，沿用 ADR 0266） | `always` / `on_error` / `within_time_window` / `on_context_map_pointer` / `on_ai_slash_enabled` | 何时可被 AI 调用；`gate != always` 只追加聊天记录公告 |
| `state_scope` | `ToolStateScope` | `session` / `workspace` / `external` | 状态边界；`session` 不得声明为 `process`，`external` 只能声明为 `mcp` |

- 逐工具登记：`resources/tools/tool_exposure.yaml` schema v4 的 `tools` 表每一项必须显式声明 `placement` 与 `state_scope`；`dynamic_tools` 同为 `in_process + session`。解析即校验，缺项、未知值或与分组 exe/宿主实现不一致一律抛错。
- 分组登记：同一 YAML 的 `groups` 节必须覆盖全部分组（`primary`、13 个 CLI 组与宿主内部 `diagnostics` 组），逐组声明允许的 `placements` 与 `state_scopes` 集合；该集合必须与组内全部工具实际取值**精确相等**（不能漏标，不能把纯本进程组标成跨进程）。混合组必须同时列出 `in_process` 与 `process`，使「哪部分不能跨进程」一眼可查。
- 合法性：常驻 `tools` 字段工具只能是 `in_process + session` 或 `mcp + external`；`process` 工具 `state_scope` 只能是 `workspace`；门控（`gate != always`）工具必须是 `in_process + session`；`process` 组必须有 `executable` 且禁止 `state_scope: session`；`in_process` 组不得声明可执行文件。

## 3. 静态基础工具面（首轮 `tools` 字段固定 9 个）

| 工具 | 放置 | 状态边界 | 职责 |
|---|---|---|---|
| `read` | `in_process` | `session` | 读文件（保留） |
| `write` | `in_process` | `session` | 整体写文件（保留） |
| `edit` | `in_process` | `session` | 精确查找替换（保留） |
| `bash` | `process`（由外执执行器启动） | `workspace` | 外部 shell 与独立分组 exe（`jcc-tool-<组>`）的唯一入口 |
| `exec` | `in_process` | `session` | 宿主内执行器：只调度 `in_process` 工具与宿主登记的外部 MCP 工具，**不创建新进程、不接 `process` 工具** |
| `todo` | `in_process` | `session` | TODO 表读写，围绕任务推进 |
| `compact_context` | `in_process` | `session` | 主动请求上下文压缩（入队当前会话，回合末执行；不在工具调用栈内清空历史） |
| `swarm` | `in_process` | `session` | 蜂群提交/查询/等待/控制，操作宿主 `ISwarmService` |
| `find_tools` | `in_process` | `session` | 按关键词检索基础工具、独立进程组、宿主内工具、门控公告工具与外部 MCP 工具，返回放置、状态边界与调用语法 |

- `exec` 参数：`--tool <id>`、`--args '<json 对象>'`（可选，默认 `{}`）；只查宿主注册表，按 `placement` 拒绝 `process` 工具并提示改用 `bash <组> <工具> --参数 值`。门控工具必须复核 `ToolExposureAccess`，窗口过期、报错信号已清除或子开关关闭时拒绝执行。
- `find_tools` 输出必须固定给出调用方式：`in_process` / `mcp` → `exec --tool <id> --args '{...}'`；`process` → `bash -lc "jcc-tool-<组> <工具> --参数 值"`（或平台可执行名）；门控工具额外标注当前是否可用及有效期。

## 4. 独立进程分组（剥离，不耦合宿主）

- `modules/tools/cli_nodes/groups/<组>` 是独立 exe 工程；只实现 `local` 工具或委托另一个独立 exe（`delegate`，如 github → `jcc-gh`）。`node.yaml` 中每个工具同时保留 `mode` 与 `placement/state_scope`，生成物与登记表对账。
- 删除分组 exe 的「转发宿主」路径：`CliNodeRunner` 遇到非本 exe 所属的 `mode: host` 工具不得读取 `JCC_HOST_EXE` 启动新 `jcc`，应返回明确错误，指引改用模型静态工具 `exec --tool <id> --args '{...}'`（宿主进程内；命令行等价 `jcc tool call exec --tool <id> --args '{...}'`）。`HostVerb` / `HostEnvironmentVariable` / `HostNameNormalizer` 等转发字段已删除，不得再被调用。
- `jcc tool call <组> <工具>` 是宿主统一启动器：解析 `placement`，`in_process` 直接在**当前 jcc 进程**调用宿主注册表（含 `slash` 组的宿主命令经宿主斜杠队列），`process` 才启动分组 exe，`mcp` 走宿主 MCP 代理；禁止先起分组 exe 再转回宿主。
- 宿主工具注册表生成期必须按 `tool_exposure.yaml` 执行放置过滤：`placement: process` 的工具（除 `base.yaml` 中的静态基础工具 `bash`）不得生成到 `JoinCode.Composition` 的宿主目录与 handler 绑定；`McpToolDispatchGenerator.FilterHostRegistryHandlers` 负责该过滤，`Composition.csproj` 通过 `AdditionalFiles` 提供登记表，`find_tools` 与运行时 `mcp_list` 均不得再出现这些工具。
- 仅用于 `process` 放置的旧宿主 handler 源码物理迁出宿主项目，归档到 `modules/tools/legacy_process_tool_handlers` 测试专用程序集（`JoinCode.LegacyProcessToolHandlers`），仅供历史行为测试引用；生产项目与 `jcc` 不得引用它，`jcc` 输出目录不得包含该程序集。仍同时承载 `in_process` 工具的混合 handler 类保留在宿主，其 `process` 方法由生成期注册过滤剔除。
- 情景模式元数据属于宿主 CLI 的静态发现目录，唯一来源为宿主 `modules/cognition/hands_core/scenarios/*ScenarioRegistration.cs` 中的 `[Scenario]` 注册类型，由 `ScenarioGenerator` 生成 `ScenarioRegistry`；`process` handler 不声明 `[Scenario]`，元数据不随 handler 迁出宿主。

## 5. 报错才出现的工具与 MCP 外部工具

- 报错门控工具（`diagnose_error`、`fix_shell_error`、`fix_file_error`、`fix_merge_conflict`）归宿主诊断逻辑组（当前登记在 `system` 组载体中，但逐工具 `placement: in_process`、`state_scope: session`、`gate: [on_error, within_time_window]`，不随 `jcc-tool-system` 启动）；不在 `tools` 字段、不在首轮提示词。报错后由 `ToolExposureAnnouncer` 向聊天记录追加 `<tool-exposure>` 公告，模型用静态 `exec --tool diagnose_error --args '{"errorMessage":"...","failedToolName":"..."}'` 调用；宿主执行入口复核门控状态，成功调用或超时后收回。
- 外部 MCP 工具：YAML（`tool_exposure.yaml` 的 `mcp_servers` 或既有 MCP 配置）只登记连接，不把外部工具写进静态 `tools` 字段或首轮提示词。宿主 MCP 注册表运行时发现后登记到会话级只读叠加层（`id: mcp__<server>__<tool>`、`placement: mcp`、`state_scope: external`）；发现/掉线只更新宿主内存叠加层，不重建 `tools` 数组与系统提示词。模型通过静态 `find_tools` 发现，通过 `exec --tool mcp__<server>__<tool> --args '{...}'` 由宿主代理调用。新发现如需模型感知，只能追加聊天记录公告。

## 6. 兼容与迁移规则

- `dynamic_tools`（`slash_call`、`recall_map`）保留逐工具登记与门控，但 `placement` 改为 `in_process`、`state_scope: session`；公告调用句式改为 `exec --tool <id> --args '{...}'`。旧 `jcc tool call <id>` 在新宿主进程内调用仍可用，但其实现必须留在宿主进程内（读盘/会话队列可以保留，不得靠启动新 `jcc` 冒充执行）。
- `cli_groups.yaml` 由生成器从 `group_map.yaml` + 各 `node.yaml` + `tool_exposure.yaml` 生成，附带 `placements` / `state_scopes`；手工只改登记表与生成器，不手改生成物。
- 旧文档指引：ADR 0266 的通道与公告调用句式以本 ADR 为准；ADR 0157 的「所有非基础工具一律独立 exe」以本 ADR 的三层放置为准；ADR 0265 的目录入口保留。
- 开关：行为变更沿用 `ToolExposureGate`（及其两子开关）、`CliPreflight`（及两子开关）；新增 `exec` / `find_tools` / `todo` / `compact_context` / `swarm` 的静态暴露属于结构变更，不再增加可动态改写 `tools` 数组的开关。执行入口需要灰度时按 ADR 0241 第十三条增加独立总开关 + 子开关并做关→开二值验收。

## 7. 替代方案

| 方案 | 放弃原因 |
|---|---|
| 保持分组 exe 转发宿主（`jcc mcp_call` / `slash_call`） | 宿主状态（TODO、蜂群、门控、权限、MCP 连接）不在子进程；每次调用冷启动一个 `.NET` 进程，且工具实现被拆在 exe 与宿主两处 |
| 门控/MCP 发现变化时动态增删 `tools` 数组 | `tools` 位于 provider 前缀最前段，任何增删改序都会全量打断前缀缓存；门控撤回还会造成二次 miss |
| 所有非基础工具都塞进 `exec` | 独立 exe 已经能做到真隔离且无需启动宿主；`exec` 只负责宿主内工具与 MCP 代理，避免把宿主变成万能进程管理器 |
| 为宿主内工具保留 `jcc tool call` 跨进程直达 | 与不变量 3 冲突；旧路径只能兼容读取型/队列型工具，不能操作真实会话状态 |
| 把门控工具直接放回首轮 `tools` 字段 | 等于常驻暴露；「报错才出现」失效，且工具集随信号变化违反不变量 1 |

## 8. 后果

- 正面：一个模型请求只看到 9 个稳定基础工具；宿主状态类工具全部在宿主内执行且可校验门控；独立 exe 彻底脱钩宿主，不会再出现「起分组 exe 再转回 jcc」；MCP 外部工具与报错门控工具不再污染 `tools` 字段和系统提示词，发现变化只追加聊天记录；`find_tools` 让模型无需猜调用语法。
- 负面：宿主内工具体验依赖 `exec --args '<json>'`，参数 JSON 转义成本高于原生函数调用；`tool_exposure.yaml` 每项多两个必填字段，新增工具需同步 `base.yaml`/分组/登记表/生成物并过契约测试；宿主内部工具无法通过独立进程隔离。
- 中性：上下文压缩仍是唯一合法改写历史的功能；`jcc tool call` 保留为宿主启动器与独立 exe 入口，但不再承担「启动新 jcc 执行宿主状态工具」的职责。