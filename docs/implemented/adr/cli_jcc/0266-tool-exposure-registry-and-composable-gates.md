# 0266. 工具暴露唯一登记表与可组合门控枚举（on_error / within_time_window …）

> 根因：工具暴露信息散在 `tool_exposure.yaml`（层级规则 + profile 差异）、`base.yaml` / 各组 `node.yaml`（层级事实）与 `EffectiveTools.cs` 的硬编码条件（`slash_call` 按 `JccAiContextMapMode.AiSlashEnabled`、`recall_map` 按 `Retrieval && PointerInjected`）。没有「逐个工具」的暴露说明：谁可被 AI 调用、走 mcp 还是 cli、何时才暴露，只能从层级默认值反推；「报错后才暴露」「仅在一定时间内可调用」这类时机性暴露无处声明，只能写死在代码里，新增一种触发条件就要改 `EffectiveTools`。
> 触发条件：涉及 `resources/tools/tool_exposure.yaml`（schema/字段/校验/生成）、`EffectiveTools` / `ToolExposureManifest` / `ToolExposureGate` / `ToolExposureRuntime`、工具暴露解析消费方（provider tools 字段、`ToolsSection`、`JccMcpServer`、`InvocationHint`）、`PermissionAwareToolExecutor` 的错误信号写入、`JccContextMapRuntime` 指针注入时刻、新增工具或改工具通道/门控时适用。
> 有效期：2027-12-30（到期复审；新增门控种类或暴露通道变更即重估）

- 状态：accepted（2026-12-30）
- 关联：[ADR 0157](0157-tool-exposure-data-driven-node-cli.md)（工具暴露数据驱动 + 节点 CLI） · [ADR 0265](0265-tool-catalog-unified-entry-and-error-first.md)（工具目录统一入口） · [ADR 0241](../architecture/0241-jcca-project-style-regulation.md)（多级开关与二值验收） · [DSG068](../../../proposed/design/DSG068-jcc工具三级暴露与MCP-CLI同构设计.md) · [DSG084](../../../proposed/design/DSG084-AI主动斜杠命令与MapReduce上下文折叠设计.md) · [TASK389](../../task/TASK389-工具暴露统一登记表与可组合门控落地.md)

## 1. 决策

### D1 逐工具暴露登记表：`tool_exposure.yaml` schema v2 是「谁能被 AI 调用、怎么调、何时调」的唯一真相源

| 节 | 语义 | 规模 |
|---|---|---|
| `tiers` | 层级默认通道与允许取值（`primary: mcp` 固定；`secondary: cli`，`allowed: [cli, mcp]`；`plugin: cli`，`allowed: [cli]`） | 3 |
| `tools` | **逐工具暴露说明**：`<id>: { channel: mcp\|cli, gate: [<门控>...], window_seconds?: N }`，与 `base.yaml` + `cli_groups.yaml` 的工具集合**完全等集**（缺一个、多一个、重复、未知 id 一律解析即抛） | 674（4 一级 + 670 CLI） |
| `dynamic_tools` | 不在 base/node.yaml 中的宿主内核动态入口：`<id>: { channel: mcp, gate: [...], summary: "..." }`；摘要只此一处，代码不再硬编码工具名与协议摘要 | 2（`slash_call`、`recall_map`） |
| `profiles` | 每份 profile 的差异：首轮 CLI 组列表 + 升级项（不变，语义同 DSG068） | 4 |
| `mcp_serve` | jcc 作为 MCP 服务端对外 `tools/list` 的口径（`all` / `model`，不变） | 1 |

- 通道合法性：`channel` 必须在对应 `tier.allowed` 内；二级常驻 mcp 仍只允许 `mode: host` 成员（DSG068 D5 不变）；**门控 mcp（`gate != always`）例外**：只在门控打开时短暂进入模型工具面，provider 仍按内核函数过滤兜底。
- 门控合法性：至少一个门控；`always` 不可与其他门控组合；`window_seconds` 必须正整数、且只在含 `within_time_window` 时允许（可省略，走参数 `ToolExposure.GateWindowSeconds`）。
- 维护纪律：新增工具必须同时在 `tools` 登记暴露说明（契约测试锁覆盖，漂移即红）；改通道/门控只改这张表。执行位、权限、策略仍由 `tool_execution.yaml` / `tool_permissions.yaml` / `policies/*.yaml` 各自唯一登记，不在这张表里重复。

### D2 暴露方式 = 三层枚举，最内层 `ToolExposureGate` 是 `[Flags]` 可组合门控

```
ToolTier（层级：primary / secondary / plugin）
  → ToolExposure（通道：怎么调 —— mcp 原生 tools 字段 | cli 目录 + jcc tool call）
    → ToolExposureGate（门控：何时可被 AI 调用，[Flags]，组合解释为「同时满足」）
```

| 门控 flag | YAML token | 含义 | 窗口锚点 |
|---|---|---|---|
| `Always` | `always` | 常驻暴露（DSG068 静态暴露） | — |
| `OnError` | `on_error` | 最近一次工具调用失败后才暴露给 AI 调用；下一次成功调用清除错误信号即收回 | `LastErrorAt` |
| `WithinTimeWindow` | `within_time_window` | 只在触发后 `window_seconds`（缺省 600s，参数 `ToolExposure.GateWindowSeconds`）内可调用，超时自动收回 | 见下 |
| `OnContextMapPointer` | `on_context_map_pointer` | 上下文地图检索开启且已注入 map 指针后才暴露（原 `recall_map` 硬编码条件 YAML 化） | `PointerInjectedAt` |
| `OnAiSlashEnabled` | `on_ai_slash_enabled` | AI 主动斜杠入口开启时才暴露（原 `slash_call` 硬编码条件 YAML 化） | 进程起点 |

- 组合语义：`OnError | WithinTimeWindow` = 报错后才暴露，且只在失败后的窗口内可调用（`diagnose_error` / `fix_shell_error` / `fix_file_error` / `fix_merge_conflict` 即此组合，默认 600s）。
- 窗口锚点：取门控内各触发条件事件时刻的最新值（`OnError → LastErrorAt`，`OnContextMapPointer → PointerInjectedAt`，`OnAiSlashEnabled → 进程起点`）；只有 `within_time_window` 没有触发条件时锚定进程起点（启动后窗口期内可用）。
- 门控关闭 = 该工具整条隐藏（既不进 `Mcp` 也不进 `CliGroups`，空组不出现）；门控只管**暴露面**，不是权限边界（权限仍由 tool_permissions / policies 裁决）。

### D3 运行期信号：单一写入点 + 无锁快照

- `ToolExposureRuntime`（`Abstractions.Primitives.Tools`）：进程级、`Volatile` 无锁。`RecordToolResult(toolId, isError)` 只在统一执行出口 `PermissionAwareToolExecutor.RaiseToolExecutionCompleted` 调用：失败 → 置 `ErrorActive` + 刷新 `LastErrorAt` / `LastErrorToolId`；成功 → 清除 `ErrorActive`。
- `ToolExposureSignal`（纯数据快照）：`Now / Epoch / ErrorActive / LastErrorAt / PointerInjected / PointerInjectedAt / AiSlashEnabled`；`ToolExposureRuntime.Capture()` 从自身、`JccContextMapRuntime`、`JccAiContextMapMode` 抓取。
- `JccContextMapRuntime` 增加 `PointerInjectedAt`（首次 `MarkPointerInjected` 用 `Interlocked.CompareExchange` 记录一次），供 `within_time_window` 锚定。
- `EffectiveTools.Resolve(..., ToolExposureResolveOptions? options = null)`：`Signal / GateEnabled / GateOnError / GateTimeWindow` 可由测试/探针注入；`null` 取实时快照与进程开关。`EffectiveTools.EvaluateGate(...)` 为 internal 纯函数，组合语义与锚点规则单测直测。

### D4 `EffectiveTools` 解析顺序与回退

1. 逐工具通道：门控开且 `tools` 有该工具 → 取表内 `channel` 并判门控（关闭则记入隐藏集）；否则取 `tiers[tier].exposure`。
2. 叠加 profile overrides（`ToolExposureOverride` 开关控制，语义不变）。
3. `Mcp`：一级 → 其余按 cli 组序 + node 工具序；隐藏工具不出现。
4. 动态工具：门控开 → 逐条按 `dynamic_tools` 门控评估后追加（`slash_call` / `recall_map` 由此 YAML 化）；**门控总开关关 → 走遗留分支**（原硬编码条件，回退逐字节一致）。
5. `CliGroups`：启用组 ∩ `first_prompt.cli_groups`，隐藏或已升 mcp 的工具移除，空组不出现，隔离数不变。

### D5 开关与回退（JCC-A 条例第十三条多级）

| key | env | 父开关 | 默认 | fail_safe | 行为 |
|---|---|---|---|---|---|
| `ToolExposureGate` | `JCC_TOOL_EXPOSURE_GATE` | —（总开关，带两子开关） | `true` | `true` | 开：按 `tools` / `dynamic_tools` 逐工具门控解析；关：回退 DSG068 静态暴露 + DSG084 遗留动态入口 |
| `ToolExposureGateOnError` | `JCC_TOOL_EXPOSURE_GATE_ON_ERROR` | `ToolExposureGate` | `true` | `true` | 开：`on_error` 条件正常判定；关：`on_error` 条件恒不满足（相关工具不暴露，CLI 目录同样不放回） |
| `ToolExposureGateTimeWindow` | `JCC_TOOL_EXPOSURE_GATE_TIME_WINDOW` | `ToolExposureGate` | `true` | `true` | 开：`within_time_window` 到期自动收回；关：忽略窗口限制，只受其余触发条件约束 |

参数 `ToolExposure.GateWindowSeconds`（env `JCC_PARAM_TOOL_EXPOSURE_GATE_WINDOW_SECONDS`，默认 `600`，fail_safe）— `within_time_window` 工具未显式声明 `window_seconds` 时的默认窗口秒数。

带开关的行为变更按 ADR 0243 D2 做「关 → 开」同输入真机二值验收，证据见 TASK389（探针 `Probe-ToolExposureGate.py` 五臂：`gate-off` / `gate-on` / `onerror-off` / `window-on` / `window-off`）。

### D6 与既有机制的关系

- `OnErrorToolInjectionMiddleware`（`ToolKind.OnError` 工具在报错结果里注入协议摘要）保留：它是**结果消息级**即时注入；本 ADR 的 `on_error` 门控是**工具面级**暴露（下一请求起进入 tools 字段，窗口到期自动收回），两者互补不互斥。
- `ToolExposureOverride` 开关与 overrides 语义不变；`slash_call` / `recall_map` 的摘要与门控迁入 `dynamic_tools`，`AddLegacyDynamicTools` 仅作总开关关闭时的回退分支存在。
- `Verify-AiSlashMapWiring.py` 继续校验 `EffectiveTools` / `McpParts` 的接线与默认不可见；`ToolExposureContractTests` 锁 674 逐工具覆盖与 5 类非法写法。

## 2. 替代方案

| 方案 | 放弃原因 |
|---|---|
| 只在 `node.yaml` 每个工具上加 `exposure:` 字段 | 暴露规则碎到 14 个文件，profile 差异、动态工具、覆盖完整性校验没有统一落点，违背「一张登记表」 |
| 门控用布尔字段数组（`on_error: true` / `time_window: 600`） | 无法表达「组合且同时满足」「非法组合（always+on_error）」，新增条件扩字段而不扩枚举；`[Flags]` 枚举正是分层+可组合 |
| `window_seconds` 必填 | 默认窗口（600s）要在每个工具重复写；改为可省略并走唯一参数口径，探针可整体缩短窗口做真机二值 |
| 二级门控 mcp 仍一律要求 `mode: host` | `diagnose_error` 等 4 个错误修复工具在宿主内核也有 `[McpToolDispatch]` 实现（CLI 节点同时提供 local 入口），门控只让它在报错后短暂进模型工具面；保持 host 限制会让「报错后原生可用」无法落地 |
| 门控 mcp 工具关闭时回落到 CLI 目录 | 关闭即隐藏才是「报错后才暴露给 AI 调用」的语义；回落到 CLI 目录等于一直暴露，违背初衷 |
| 不改 `PermissionAwareToolExecutor`，在各 provider 里判错 | 错误事实有多条执行路径，统一出口一处写入才能保证所有 provider/CLI 看到同一信号；且避免 provider 重复推理 |

## 3. 后果

- 正面：所有工具的暴露方式（能否被 AI 调、走 mcp 还是 cli、何时可调）在一张 YAML 里逐条可读；新增时机性暴露只加门控枚举值 + YAML 一行，不动 `EffectiveTools` 流程；`slash_call` / `recall_map` 的条件不再硬编码；`diagnose_error` 等 4 个错误修复工具真正「报错后才暴露、窗口内可调用」。
- 负面：`tool_exposure.yaml` 体积增至约 770 行（674 条逐工具登记），新增工具必须同步登记（由契约测试强制）；`EffectiveTools` 增加运行期信号参数与开关读取。
- 中性：总开关关闭时行为与改动前逐字节一致（首轮 4 个基础工具、CLI 670、遗留动态入口条件不变）；`ToolExposureGateOnError=false` 时 4 个报错工具不暴露（CLI 目录 75 条口径），`ToolExposureGateTimeWindow=false` 时窗口不回收。