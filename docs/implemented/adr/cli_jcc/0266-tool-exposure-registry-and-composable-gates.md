# 0266. 工具暴露唯一登记表、可组合门控枚举与聊天记录追加公告（on_error / within_time_window …）

> 根因：工具暴露信息散在 `tool_exposure.yaml`（层级规则 + profile 差异）、`base.yaml` / 各组 `node.yaml`（层级事实）与 `EffectiveTools.cs` 的硬编码条件（`slash_call` 按 `JccAiContextMapMode.AiSlashEnabled`、`recall_map` 按 `Retrieval && PointerInjected`）。没有「逐个工具」的暴露说明：谁可被 AI 调用、走 mcp 还是 cli、何时才暴露，只能从层级默认值反推；「报错后才暴露」「仅在一定时间内可调用」这类时机性暴露无处声明。若把时机性工具动态塞进或撤出协议 `tools` 字段，会改变请求前缀（tools 字段是 provider 前缀缓存的最前段），每次门控翻转都打断前缀缓存。
> 触发条件：涉及 `resources/tools/tool_exposure.yaml`（schema/字段/校验）、`EffectiveTools` / `ToolExposureManifest` / `ToolExposureGate` / `ToolExposureGateEvaluator` / `ToolExposureRuntime` / `ToolExposureAnnouncer`、`QueryEngine` 的公告追加、`PermissionAwareToolExecutor` 的错误信号写入、`JccContextMapRuntime` 指针注入时刻、`CliGroupLocator` / `CliPreflightCatalog` / `ToolsSection` / `CliToolCommand` 的 CLI 目录与可执行文件定位、`DynamicToolCliCommand` / `RecallMapReader` / `AiSlashInvokeQueue` / `SessionController` / `SystemActuatorBase` 的动态入口会话桥、新增工具或改工具通道/门控时适用。
> 有效期：2027-12-30（到期复审；新增门控种类、暴露通道或送达方式变更即重估）

- 状态：accepted（2026-12-30）
- 后续修订：通道/送达（D2）、公告调用句式（D4）与动态工具跨进程 CLI 直达（D8）已被 [ADR 0267](0267-tool-placement-host-exec-and-static-base-tools.md) 取代；宿主状态工具改为本进程执行，`exec` 为宿主统一调度入口，基础工具面扩展为 9 个。本 ADR 的逐工具登记、可组合门控枚举、运行期信号与开关分级继续有效。
- 关联：[ADR 0157](0157-tool-exposure-data-driven-node-cli.md)（工具暴露数据驱动 + 节点 CLI） · [ADR 0265](0265-tool-catalog-unified-entry-and-error-first.md)（工具目录统一入口） · [ADR 0241](../architecture/0241-jcca-project-style-regulation.md)（多级开关与二值验收） · [DSG068](../../../proposed/design/DSG068-jcc工具三级暴露与MCP-CLI同构设计.md) · [DSG084](../../../proposed/design/DSG084-AI主动斜杠命令与MapReduce上下文折叠设计.md) · [TASK389](../../task/TASK389-工具暴露统一登记表与可组合门控落地.md)

## 1. 决策

### D1 逐工具暴露登记表：`tool_exposure.yaml` schema v3 是「谁能被 AI 调用、怎么调、何时调、怎么送达」的唯一真相源

| 节 | 语义 | 规模 |
|---|---|---|
| `tiers` | 层级默认通道与允许取值（`primary: mcp` 固定；`secondary: cli`，`allowed: [cli, mcp]`；`plugin: cli`，`allowed: [cli]`） | 3 |
| `tools` | **逐工具暴露说明**：`<id>: { channel: mcp\|cli, gate: [<门控>...], window_seconds?: N, summary?: "...", params?: "..." }`，与 `base.yaml` + `cli_groups.yaml` 的工具集合**完全等集**（缺一个、多一个、重复、未知 id 一律解析即抛） | 674（4 一级 + 670 CLI） |
| `dynamic_tools` | 不在 base/node.yaml 中的宿主动态入口：`<id>: { channel: cli, gate: [...], summary: "...", params: "..." }`；**永不进 tools 字段**，门控打开时只追加聊天记录公告，模型用 `jcc tool call <id>` 调用；摘要与参数表只此一处 | 2（`slash_call`、`recall_map`） |
| `profiles` | 每份 profile 的差异：首轮 CLI 组列表 + 升级项（不变，语义同 DSG068；**门控工具禁止被 override**） | 4 |
| `mcp_serve` | jcc 作为 MCP 服务端对外 `tools/list` 的口径（`all` / `model`，不变） | 1 |

- 通道合法性：`channel` 必须在对应 `tier.allowed` 内；常驻 mcp 仍只允许 `mode: host` 成员（DSG068 D5 不变）；**门控工具（`gate != always`）必须是 `channel: cli`**，**`dynamic_tools` 恒为 `channel: cli` 且 `gate` 不能为 `always`（必须带条件门控）** — 静态工具面不收门控工具与动态工具，条件暴露唯一的送达方式是聊天记录追加公告，模型用 `jcc tool call <组> <id>`（动态工具无组，`jcc tool call <id>`）调用。
- 门控合法性：至少一个门控；`always` 不可与其他门控组合；`window_seconds` 必须正整数、且只在含 `within_time_window` 时允许（可省略，走参数 `ToolExposure.GateWindowSeconds`）。
- 摘要与参数合法性：门控工具与 `dynamic_tools` **必须写 `summary`**（追加公告一句话用途）与 `params`（追加公告内联参数表，格式 `--名 类型 必填/可选 说明`，多项用 `；` 分隔，与分组 `help.txt` 参数段一致）；常驻工具不得写 `summary` 或 `params`。
- 维护纪律：新增工具必须同时在 `tools` 登记暴露说明（契约测试锁覆盖，漂移即红）；改通道/门控只改这张表。执行位、权限、策略仍由 `tool_execution.yaml` / `tool_permissions.yaml` / `policies/*.yaml` 各自唯一登记，不在这张表里重复。

### D2 暴露方式 = 四层枚举，`ToolExposureGate` 是 `[Flags]` 可组合门控，`ToolExposureDelivery` 由门控派生

```
ToolTier（层级：primary / secondary / plugin）
  → ToolExposure（通道：怎么调 —— mcp 原生 tools 字段 | cli 目录 + jcc tool call）
    → ToolExposureGate（门控：何时可被 AI 调用，[Flags]，组合解释为「同时满足」）
      → ToolExposureDelivery（送达：静态工具面 | 聊天记录追加公告，由 gate == always 与否派生）
```

| 门控 flag | YAML token | 含义 | 窗口锚点 |
|---|---|---|---|
| `Always` | `always` | 常驻暴露（DSG068 静态暴露）；`Delivery = StaticSurface` | — |
| `OnError` | `on_error` | 最近一次工具调用失败后可被 AI 调用（触发公告）；下一次成功调用清除错误信号，停止公告 | `LastErrorAt` |
| `WithinTimeWindow` | `within_time_window` | 只在触发后 `window_seconds`（缺省 600s，参数 `ToolExposure.GateWindowSeconds`）内可调用，超时后不再公告 | 见下 |
| `OnContextMapPointer` | `on_context_map_pointer` | 上下文地图检索开启且已注入 map 指针后才可用（原 `recall_map` 硬编码条件 YAML 化；公告后用 `jcc tool call recall_map` 调用） | `PointerInjectedAt` |
| `OnAiSlashEnabled` | `on_ai_slash_enabled` | AI 主动斜杠入口开启时才可用（原 `slash_call` 硬编码条件 YAML 化；公告后用 `jcc tool call slash_call` 调用） | 进程起点 |

- 组合语义：`OnError | WithinTimeWindow` = 报错后触发公告，且只在失败后的窗口内可调用（`diagnose_error` / `fix_shell_error` / `fix_file_error` / `fix_merge_conflict` 即此组合，默认 600s）。
- 窗口锚点：取门控内各触发条件事件时刻的最新值（`OnError → LastErrorAt`，`OnContextMapPointer → PointerInjectedAt`，`OnAiSlashEnabled → 进程起点`）；只有 `within_time_window` 没有触发条件时锚定进程起点（启动后窗口期内可用）。
- **前缀稳定不变量**：同一会话里协议 `tools` 字段与系统提示词只由 `StaticSurface` 工具（`gate: [always]`）决定，与运行期信号无关；门控工具与 `dynamic_tools` 永不进 `Mcp` 也不进 `CliGroups`（逐请求逐字节稳定，不打断前缀缓存）。门控只管「何时追加公告」，不是权限边界（权限仍由 tool_permissions / policies 裁决，`jcc tool call` 照常受管）。

### D3 运行期信号：单一写入点 + 无锁快照

- `ToolExposureRuntime`（`Abstractions.Primitives.Tools`）：进程级、`Volatile` 无锁。`RecordToolResult(toolId, isError)` 只在统一执行出口 `PermissionAwareToolExecutor.RaiseToolExecutionCompleted` 调用：失败 → 置 `ErrorActive` + 刷新 `LastErrorAt` / `LastErrorToolId`；成功 → 清除 `ErrorActive`。
- `ToolExposureSignal`（纯数据快照）：`Now / Epoch / ErrorActive / LastErrorAt / PointerInjected / PointerInjectedAt / AiSlashEnabled`；`ToolExposureRuntime.Capture()` 从自身、`JccContextMapRuntime`、`JccAiContextMapMode` 抓取。
- `JccContextMapRuntime` 增加 `PointerInjectedAt`（首次 `MarkPointerInjected` 用 `Interlocked.CompareExchange` 记录一次），供 `within_time_window` 锚定。
- `ToolExposureGateEvaluator`（internal 纯函数）：组合门控 AND 语义、窗口锚点、默认窗口的**唯一判定点**；`ToolExposureAnnouncer` 是唯一消费者（静态工具面不随信号变化）。

### D4 送达：静态工具面 + 聊天记录追加公告（append-only）

- `EffectiveTools.Resolve(..., ToolExposureResolveOptions? options = null)`：`options` 只含 `Signal` / `GateEnabled`（测试/探针注入）。解析顺序：
  1. 逐工具通道：门控开且有逐工具表 → 取表内 `channel` 并令 `gate != always` 记入隐藏集（**静态判定，与信号无关**）；否则取 `tiers[tier].exposure`。
  2. 叠加 profile overrides（`ToolExposureOverride` 开关控制，语义不变；门控工具解析期已禁止 override）。
  3. `Mcp`：一级 → 其余按 cli 组序 + node 工具序；隐藏工具不出现。
  4. 动态工具：**彻底不进 tools 字段**（无论门控总开关/子开关/信号如何）；`AddLegacyDynamicTools` 已删除，静态面三种开关组合下都逐字节稳定。
  5. `CliGroups`：启用组 ∩ `first_prompt.cli_groups`，隐藏或已升 mcp 的工具移除，空组不出现，隔离数不变。
- `ToolExposureAnnouncer`（`Abstractions.Primitives.Tools`）：`Poll(signal)` 求值门控 → 对 `Delivery = HistoryAppend` 的静态门控工具与全部 `dynamic_tools` 产出 `ToolExposureAnnouncement`（动态工具 GroupId 为空，调用句式自动变成 `jcc tool call <id> --<参数> <值>`）；字段含 ToolId / GroupId / Summary / Params / Gate / WindowSeconds / WindowActive / Anchor / ExpiresAt；`Render` 生成公告正文（含 `参数: <参数表>` 内联行、调用句式、触发原因、有效期 UTC 时刻、去重令牌 `<!-- jcc-tool-exposure:<toolId>:<anchorTicks> -->`）。
- `QueryEngine.PrepareTurnAsync` 在感知注入后调用 `InjectToolExposureAnnouncements`：总开关开 → `Poll(ToolExposureRuntime.Capture())` → 按令牌在 `ChatHistory` 里去重（同一触发器锚点只公告一次；新失败刷新 `LastErrorAt` 即新锚点、允许再公告）→ `ChatHistory.AddUserMessage(Render(fresh))`。该消息以普通 user 消息随历史持久化（`ChatMessagePersister` 只剥离感知临时投影，`<tool-exposure>` 不在剥离之列）→ 后续请求是「旧前缀 + 追加」，前缀缓存不被破坏；门控关闭/窗口过期只是不再追加，不撤回已追加历史（公告内已写明有效期）。

### D5 开关与回退（JCC-A 条例第十三条多级）

| key | env | 父开关 | 默认 | fail_safe | 行为 |
|---|---|---|---|---|---|
| `ToolExposureGate` | `JCC_TOOL_EXPOSURE_GATE` | —（总开关，带两子开关） | `true` | `true` | 开：静态面只放 `always` 工具，门控工具与 `dynamic_tools` 打开时向聊天记录追加公告；关：回退 DSG068 静态暴露（4 个报错工具回到 CLI 目录），不追加任何公告；动态工具仍永不进 tools 字段 |
| `ToolExposureGateOnError` | `JCC_TOOL_EXPOSURE_GATE_ON_ERROR` | `ToolExposureGate` | `true` | `true` | 开：`on_error` 条件正常判定；关：`on_error` 条件恒不满足（相关工具永不公告，静态面同样不放回） |
| `ToolExposureGateTimeWindow` | `JCC_TOOL_EXPOSURE_GATE_TIME_WINDOW` | `ToolExposureGate` | `true` | `true` | 开：`within_time_window` 到期后评定为关闭（不再公告，公告写明有效期至）；关：忽略窗口过期且不设有效期（公告写「时间窗口子开关关闭：不设有效期」） |
| `CliPreflight` | `JCC_CLI_PREFLIGHT` | —（总开关，带两子开关） | `true` | `true` | 开：启动时探测一次 CLI 组可执行文件并缓存为进程级清单；关：跳过探测与预热日志，提示词回退静态目录、命令解析回退旧版 Windows-only 查找 |
| `CliPreflightPromptCatalog` | `JCC_CLI_PREFLIGHT_PROMPT_CATALOG` | `CliPreflight` | `true` | `true` | 开：首轮提示词按预检快照隐藏缺失组并展示当前平台可执行名（Windows 带 `.exe`，macOS/Linux 无后缀）；关：提示词仍按 `cli_groups.yaml` 静态全列（基名不带后缀） |
| `CliPreflightExeResolution` | `JCC_CLI_PREFLIGHT_EXE_RESOLUTION` | `CliPreflight` | `true` | `true` | 开：`jcc tool call` 分组 exe 定位走 `CliGroupLocator`（跨平台命名、发布/仓库/PATH 全顺序）；关：回退旧版 Windows-only `jcc-tool-<组>.exe` 查找 |

参数 `ToolExposure.GateWindowSeconds`（env `JCC_PARAM_TOOL_EXPOSURE_GATE_WINDOW_SECONDS`，默认 `600`，fail_safe）— `within_time_window` 工具未显式声明 `window_seconds` 时的默认窗口秒数。

带开关的行为变更按 ADR 0243 D2 做「关 → 开」同输入真机二值验收，证据见 TASK389（探针 `Probe-ToolExposureGate.py` 五臂：`gate-off` / `gate-on` / `onerror-off` / `window-on` / `window-off`；探针 `Probe-CliPreflight.py` 四臂：`off` / `on` / `prompt-off` / `resolution-off`）。

### D7 开机预检与跨平台 CLI 清单（提示词动态捕获 + 命令解析同源）

- 问题：首轮提示词目录直接来自编译期内嵌 `cli_groups.yaml`，不知道当前机器到底有没有对应可执行文件；且解析写死 Windows 的 `jcc-tool-<组>.exe`，macOS/Linux 用无后缀可执行名 + 可执行位，路径来源（平铺目录 / 工具目录树 / 发布目录 / 仓库产物 / PATH）各不相同。
- `CliGroupLocator`（`Abstractions.Primitives.Tools`，公开纯函数）：`ExecutableName(exeBase)` 按平台给名（Windows 带 `.exe`，macOS/Linux 无后缀）；`Locate(groupId, exeBase)` 按固定顺序查找：`JCC_TOOL_EXE_DIR/<exe>` → `JCC_CLI_TOOLS_DIR/<组>/<exe>` → `<jcc目录>/tools/<组>/<exe>` → 仓库开发布局 `artifacts/bin/jcc_tool_<组>/{Debug,Release}/<tfm>/<exe>` → PATH；macOS/Linux 要求文件带任一可执行位。`LocateCore` 接受注入的「文件存在判定 / 目录枚举」纯函数供单测零磁盘验证。
- `CliPreflightCatalog`（`Abstractions.Primitives.Tools`）：启动时（`SessionInitStep` 的 `LogCliPreflight`）调用 `Warmup()` 探测一次，进程级 `Lazy<CliPreflightSnapshot>` 缓存（无锁，`ExecutionAndPublication`）；每组的 `CliGroupProbe` 记 `GroupId / ExeBase / ExecutableName / Availability(Available|HostOnly|Missing) / ResolvedPath`；`IsolatedCount == 0` 的纯 host 组记 `HostOnly`（无需独立 exe）。快照逐轮不变 → 首轮提示词与 `tools` 字段在会话内稳定，不破坏前缀缓存。
- `ToolsSection` 消费（`CliPreflight && CliPreflightPromptCatalog`）：快照有结论（至少一组非 `Missing`）时，只列 `IsUsable` 的组，并把行内可执行名换成 `ExecutableName`（当前平台真实名字）；全部组缺失视为预检无结论（裸测试宿主没带工具产物），回退静态全列不隐藏能力目录；配置有组但全被预检隐藏时输出 `preflight_empty` 文案，不与 `restricted_empty` / `profile_empty` 混淆。
- `CliToolCommand.ResolveGroupExe` 消费（`CliPreflight && CliPreflightExeResolution`）：走 `CliGroupLocator.Locate`（含 PATH 兜底与平台命名）；子开关关闭时回退旧版 Windows-only `jcc-tool-<组>.exe` 查找（`ResolveGroupExeLegacy`）。
- 开关在 D5 表：总开关 `CliPreflight` + 子开关 `CliPreflightPromptCatalog`（提示词目录）/ `CliPreflightExeResolution`（命令解析），均默认 `true`、fail_safe `true`。
- 边界：`dynamic_tools`（`slash_call` / `recall_map`）不是 CLI 组工具，不参与 CLI 预检；其迁出 `tools` 字段的会话桥/数据区方案见 D8。
- 证据：`Probe-CliPreflight.py` 四臂（`off` / `on` / `prompt-off` / `resolution-off`）全绿，详见 TASK389。

### D8 动态工具迁出 `tools` 字段 + 子进程 CLI 直达（核心不变量落地）

- **绝对不变量**：`DynamicTools`（`slash_call` / `recall_map`）在一切开关/信号组合下都不进 `EffectiveTools.Mcp`，也不进 `CliGroups`；`AddLegacyDynamicTools` 已删除。门控打开时它们只通过 D4 的 `<tool-exposure>` 追加公告送达（`GroupId` 为空 → `jcc tool call <id> --<参数> <值>`），门控关闭/总开关关闭 → 不公告。
- **CLI 直达执行器**：`DynamicToolCliCommand`（`apps/cli`）——`jcc tool call <id>` / `jcc tool help <id>` 在分组查找前命中 `dynamic_tools`；先 `CliHostToolAuthorization.AuthorizeAsync` 用统一 broker 工具域授权；从 `JCC_SESSION_ID` 绑定当前 agent 会话（缺失报错提示需在 agent shell 内调用）；`--help` 输出 YAML 登记的 `summary`/`params` 与 `jcc tool call <id> --<参数> <值>` 句式；结果用统一 `CliOutputEnvelope<string>` JSON 信封。
- **会话桥（零新常驻进程）**：
  1. `SessionController.RunMainAgentTurnAsync` 每回合把 `turnSessionId` 写入 `mainAgent.Context.SessionId`，使 `SubAgentContext.Current`、broker scope 与 shell 子进程同源；
  2. `SystemActuatorBase.AppendCliAuthorizationEnvironment` 注入 `JCC_SESSION_ID`、`JCC_AGENT_CWD`（`SubAgentContext.GetEffectiveCwd` 有效会话工作目录，而非进程当前目录），并把宿主当前生效的 AI 斜杠/上下文地图开关（含 `/compaction` 用户配置派生值）按 `JccFeatureFlag` 枚举取环境变量名投影给子进程，避免 CLI 子进程未加载会话配置而误判总开关关闭；
  3. `slash_call`：`AiSlashInvokeQueue` 待执行项先写 `.json.tmp` 再原子重命名为 `{root}/.xxx/logs/ai-slash/pending/<session>/<ticks>-<seq>-<guid>.json`，避免活会话读到半截文件；`Drain(sessionId)`（活会话回合末）按序消费并清理，且入队与 Drain 都会清扫超过 `AiSlashPending.TtlMs`（默认 24 小时）TTL 的孤儿会话待执行项/残留临时文件；子进程 `jcc tool call slash_call` 用同一文件系统实现写盘，因此跨进程投递给活会话，无需共享内存或新 IPC；
  4. `recall_map`：抽出 `RecallMapReader`（`mcp_tool_handlers`），宿主 handler 与 CLI 共用同一读取/格式化逻辑；CLI 用 `FileContextMapIndexStore(PhysicalFileSystem)` 按 `JCC_SESSION_ID` 直接读盘，token 上限同 `ContextMapRetrieval.MaxTokens`。
- **权限**：`resources/guard/danger_commands.yml` 登记 `jcc` 为 safe（与 python/node 等开发工具一致），bash 危险命令分类不再因未知命令拦截；真正权限仍由 broker `CliHostToolAuthorization` 与宿主策略裁决。
- **兼容/边界**：`dynamic_tools` YAML 通道由 `mcp` 改为 `cli`、`params` 必填、`gate` 禁止 `always`；旧运行期动态注入路径全部移除。`recall_map` 读盘依赖会话索引文件（`AppDataConstants` 同源）；`slash_call` 依赖活会话在回合末 `Drain`（进程退出后待执行项仍留盘，可由同一 `JCC_AGENT_CWD` 的后续活会话读走；无人续用的孤儿文件由 24 小时 TTL 在后续入队或 Drain 时清扫）。

### D6 与既有机制的关系

- `OnErrorToolInjectionMiddleware`（`ToolKind.OnError` 工具在报错结果里注入协议摘要）保留：它是**结果消息级**即时注入；本 ADR 的 `on_error` 门控是**聊天记录级**追加公告（独立 user 消息，带有效期与 CLI 调用句式），两者互补不互斥。
- `ToolExposureOverride` 开关与 overrides 语义不变；`slash_call` / `recall_map` 的摘要与门控迁入 `dynamic_tools`，`jcc tool call <id>` 子进程直达（D8）。
- `Verify-AiSlashMapWiring.py` 继续校验接线（动态工具已不再经 `EffectiveTools.Mcp` 进入 tools 字段）；`ToolExposureContractTests` 锁 674 逐工具覆盖、动态工具 channel=cli/params 必填/gate≠always 与门控工具静态隐藏。

## 2. 替代方案

| 方案 | 放弃原因 |
|---|---|
| 只在 `node.yaml` 每个工具上加 `exposure:` 字段 | 暴露规则碎到 14 个文件，profile 差异、动态工具、覆盖完整性校验没有统一落点，违背「一张登记表」 |
| 门控用布尔字段数组（`on_error: true` / `time_window: 600`） | 无法表达「组合且同时满足」「非法组合（always+on_error）」，新增条件扩字段而不扩枚举；`[Flags]` 枚举正是分层+可组合 |
| 门控翻转时把工具动态塞进/撤出协议 `tools` 字段（原生函数动态可调） | `tools` 字段在 provider 请求最前段且 Anthropic `cache_control` 打在最后一个工具定义上，每次翻转都改变请求前缀、打断前缀缓存；撤回同样造成一次 miss。改为追加进聊天记录（messages 尾部），前缀只增不动 |
| 门控 mcp 工具关闭时回落到 CLI 目录 | 关闭即静态隐藏才是「报错后才暴露给 AI 调用」的语义；回落到 CLI 目录等于一直暴露，且工具集随信号变化让提示词/目录口径不稳定 |
| 公告用临时投影消息（进请求但不持久化） | 下次请求投影消失 → 前缀回退、缓存失效；且聊天记录里看不到，违背「追加进聊天记录」 |
| 公告不去重、每轮重发 | 窗口内每个 ReAct 轮次重复追加、白烧 token；用锚点令牌去重（同锚点只公告一次，新错误新锚点再公告） |
| 不改 `PermissionAwareToolExecutor`，在各 provider 里判错 | 错误事实有多条执行路径，统一出口一处写入才能保证所有 provider/CLI 看到同一信号；且避免 provider 重复推理 |

## 3. 后果

- 正面：所有工具的暴露方式（能否被 AI 调、走 mcp 还是 cli、何时可调、怎么送达、怎么传参）在一张 YAML 里逐条可读；新增时机性暴露只加门控枚举值 + YAML 一行，不动 `EffectiveTools` 流程；`slash_call` / `recall_map` 的条件不再硬编码且**彻底迁出 tools 字段**（任何开关/信号下 tools 恒为 4 个基础工具，公告追加后模型用 `jcc tool call slash_call|recall_map` 执行，跨进程投递/按会话读盘均真机通过）；`diagnose_error` 等 4 个错误修复工具报错后以公告形式进聊天记录（内联参数表与调用句式）、窗口内可调用；**tools 字段与系统提示词逐请求稳定，门控翻转只追加消息、不破坏前缀缓存**；开机预检让首轮提示词只列当前机器真实可用的 CLI 并展示当前平台真实可执行名，`jcc tool call` 与提示词共用同一定位器。
- 负面：`tool_exposure.yaml` 体积约 780 行（674 条逐工具登记），新增工具必须同步登记（由契约测试强制）；公告窗口过期后历史里的旧公告不会消失（append-only 的固有性质，靠公告内的有效期说明约束语义）；`QueryEngine` 每轮多一次门控求值（无 IO 纯计算）；`slash_call` 跨进程走文件 spool、`recall_map` 走索引磁盘读，子进程启动有一次 .NET 冷启动开销；`jcc` 进入 bash safe catalog 后依赖 broker 授权拦住越权工具调用。
- 中性：总开关关闭时静态面与改动前一致（首轮 4 个基础工具、CLI 670），动态工具不再经遗留分支进 tools 字段（门控关闭即不公告）；`ToolExposureGateOnError=false` 时 4 个报错工具永不公告（CLI 目录 75 条口径），`ToolExposureGateTimeWindow=false` 时窗口不回收且公告不写有效期；`CliPreflight` 关闭时提示词与命令解析回到静态目录与旧版查找。