# TASK389 — 工具暴露统一登记表与可组合门控落地

> 根因：工具能否被 AI 调用、走 mcp 还是 cli、何时才暴露，散在层级默认值与 `EffectiveTools.cs` 硬编码条件里，没有逐工具的 YAML 暴露说明；「报错后才暴露」「仅在一定时间内调用」无处声明。
> 触发条件：落地 ADR 0266（`tool_exposure.yaml` schema v2 逐工具登记 + `ToolExposureGate` 可组合门控 + 运行期信号）时适用。
> 有效期：2027-12-30（到期复审；条件变化即重估）

<!-- TASK-STATUS
status: completed
evidence: 核心提交 6c5dd248c；tool_exposure.yaml v2（674 逐工具 + 2 动态工具）；ToolExposureGate/ToolExposureRuntime/ToolExposureManifest/EffectiveTools 改造；CliNodes 测试 260/260；全仓 Fast 构建 240 项目通过；五臂真机探针（gate-off/gate-on/onerror-off/window-on/window-off）全绿；AI 斜杠与上下文地图 legacy/ai-on/map-on 回归探针全绿；静态门禁通过
updated: 2026-12-30
-->

- 状态：已完成
- 关联：[ADR 0266](../adr/cli_jcc/0266-tool-exposure-registry-and-composable-gates.md) · [ADR 0157](../adr/cli_jcc/0157-tool-exposure-data-driven-node-cli.md) · [ADR 0265](../adr/cli_jcc/0265-tool-catalog-unified-entry-and-error-first.md) · [DSG068](../../proposed/design/DSG068-jcc工具三级暴露与MCP-CLI同构设计.md) · [DSG084](../../proposed/design/DSG084-AI主动斜杠命令与MapReduce上下文折叠设计.md)

## 1. 批次

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 登记表 | `tool_exposure.yaml` schema v2：`tools` 逐一登记 674 个工具（4 一级 mcp + 670 CLI cli；4 个错误修复工具 `on_error + within_time_window` 门控 mcp），`dynamic_tools` 承接 `slash_call` / `recall_map` | 契约测试锁 674 覆盖 + 2 动态工具 + 8 类非法写法拒绝 | 已完成 |
| P2 分层与可组合枚举 | `ToolExposureGate` `[Flags]`（`always` / `on_error` / `within_time_window` / `on_context_map_pointer` / `on_ai_slash_enabled`）；`ToolExposureSpec`；`ToolExposureRuntime` + `ToolExposureSignal`；`JccContextMapRuntime.PointerInjectedAt` | 门控 AND 语义、窗口锚点、默认窗口参数、错误信号置位/清除单测 | 已完成 |
| P3 解析与消费 | `ToolExposureManifest` 解析/校验；`EffectiveTools.Resolve` 按逐工具通道 + 门控 + 动态工具解析，总开关关闭回退遗留分支；`PermissionAwareToolExecutor` 统一出口写错误信号 | 单元测试 260/260；全仓 Fast 构建 240 项目通过 | 已完成 |
| P4 开关与真机二值验收 | 3 开关（总 + 两子）+ 参数 `ToolExposure.GateWindowSeconds`；探针 `Probe-ToolExposureGate.py` 五臂；AI 斜杠/上下文地图回归探针 | 五臂全绿 + 回归 legacy/ai-on/map-on 通过 + 静态门禁通过 | 已完成 |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `tool_exposure.yaml` v2 逐工具表（674 + 2 动态） | `ToolExposureManifest` → `EffectiveTools` | 是 | 是（`ToolExposureContractTests`：覆盖等集、门控/通道合法性、非法写法拒绝；`EffectiveToolsTests` 260/260） |
| `ToolExposureGate` `[Flags]` 门控 + `EvaluateGate` | `EffectiveTools.Resolve` | 是 | 是（组合 AND、窗口锚点、子开关关闭、总开关回退单测） |
| `ToolExposureRuntime` / `ToolExposureSignal` | `EffectiveTools`、`PermissionAwareToolExecutor.RaiseToolExecutionCompleted` | 是 | 是（`RecordToolResult` 置位/清除单测；`gate-on` 真机探针报错后暴露 4 个错误修复工具） |
| 逐工具通道 + 门控解析 + 遗留回退 | provider tools 字段、`ToolsSection`、`JccMcpServer`、`InvocationHint` | 是 | 是（`gate-off` 真机探针 CLI 目录 79 / 首轮 4 个基础工具；`gate-on` CLI 目录 75 / 报错后 8 个 tools） |
| 3 开关 + 默认窗口参数 | `flags.yaml` / `params-tools.yaml` / `JccFeatureFlag` / `JccFeatureFlags` | 是 | 是（`Verify-FeatureFlagCatalog.py` 通过；五臂真机探针二值对照） |
| 动态工具 YAML 化 | `slash_call` / `recall_map` 门控 | 是 | 是（`Probe-AiContextMapFlow.py` `legacy` / `ai-on` / `map-on` 回归全绿） |

## 3. 验收证据

- 单元测试：`dotnet test modules\abstractions\abstractions_primitives_tools_tests\Abstractions.Primitives.Tools.Tests.csproj -c Debug` → `已通过! - 失败: 0，通过: 260，已跳过: 0，总计: 260`。
- 全仓构建：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 02:00.03`（Fast，Debug）。
- 真机二值探针（同一 `jcc.exe`，`Probe-ToolExposureGate.py` 五臂，证据 `.xxx/tool-exposure-gate/<arm>/summary.json`）：
  - `gate-off`（`JCC_TOOL_EXPOSURE_GATE=0`）：request_count=3，system_group_count=79，三请求 tools 恒为 `['edit','write','read','bash']`，`error_tools_never_exposed=true`。
  - `gate-on`（`JCC_TOOL_EXPOSURE_GATE=1`）：request_count=3，system_group_count=75；报错后下一请求 tools=`['edit','write','read','bash','fix_shell_error','fix_file_error','diagnose_error','fix_merge_conflict']`，`error_tools_exposed_after_error=true`。
  - `onerror-off`（`JCC_TOOL_EXPOSURE_GATE_ON_ERROR=0`，总开关开）：system_group_count=75，报错后 tools 仍为 4 个基础工具，`error_tools_never_exposed=true`。
  - `window-on`（`JCC_TOOL_EXPOSURE_GATE_TIME_WINDOW=1`，窗口 5s）：报错后窗口内暴露 4 个错误修复工具（turn1 follow-up 与 turn2 均含）；睡眠 6.5s 后 turn3 tools 收回为 4 个基础工具，`error_tools_hidden_after_window=true`。
  - `window-off`（`JCC_TOOL_EXPOSURE_GATE_TIME_WINDOW=0`，窗口 5s）：窗口内暴露；睡眠后 turn3 仍含 4 个错误修复工具，`error_tools_still_exposed_after_window=true`。
- 回归探针（`Probe-AiContextMapFlow.py`）：`legacy` 7/7、`ai-on` 9/9（`slash_call_visible`、`only_one_extra_tool` 等）、`map-on` 17/17（`recall_map_discovered_after_pointer`、`recall_map_read_back_alpha` 等）全部 `pass=true`。
- 静态门禁：`Verify-FeatureFlagCatalog.py`（102 开关 / 多级 80 / 单级存量基线 22 / 1216 参数）、`Verify-AiSlashMapWiring.py`（6 开关 / 5 参数 / 工具门控 / 默认不可见检索）通过；`Verify-DocMetadata.py`、`Verify-AdrNumbering.py`、`Verify-TaskNumbering.py`、`Verify-JccaRegulation.py`、`Verify-ToolSurface.py`、`Verify-ToolExecutionPolicy.py`、`Verify-ToolGroupNodes.py` 通过（见交付汇报）。
- 未验证路径及原因：无（总开关、报错子开关、时间窗口子开关均有真机「关 → 开」二值对照）。

## 4. 文件清单

- 新增：`ToolExposureGate.cs`、`ToolExposureRuntime.cs`、`docs/implemented/adr/cli_jcc/0266-tool-exposure-registry-and-composable-gates.md`、`non_deliverables_tools/scripts/Probe-ToolExposureGate.py`
- 修改：`resources/tools/tool_exposure.yaml`（v2）、`ToolExposureManifest.cs`、`EffectiveTools.cs`、`JccAiContextMapMode.cs`、`PermissionAwareToolExecutor.cs`、`flags.yaml`、`params-tools.yaml`、`JccFeatureFlag.cs`、`JccFeatureFlags.cs`、`ToolExposureContractTests.cs`、`EffectiveToolsTests.cs`、`resources/jcca/doc_metadata.yaml`、`docs/README.md`