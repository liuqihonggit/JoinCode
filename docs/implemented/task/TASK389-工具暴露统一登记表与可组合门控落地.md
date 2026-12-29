# TASK389 — 工具暴露统一登记表与可组合门控落地（聊天记录追加公告送达）

> 根因：工具能否被 AI 调用、走 mcp 还是 cli、何时才暴露，散在层级默认值与 `EffectiveTools.cs` 硬编码条件里，没有逐工具的 YAML 暴露说明；「报错后才暴露」「仅在一定时间内调用」无处声明，且动态改 `tools` 字段会打断前缀缓存。
> 触发条件：落地 ADR 0266（`tool_exposure.yaml` schema v3 逐工具登记 + `ToolExposureGate` 可组合门控 + 运行期信号 + `ToolExposureAnnouncer` 聊天记录追加公告）时适用。
> 有效期：2027-12-30（到期复审；条件变化即重估）

<!-- TASK-STATUS
status: completed
evidence: tool_exposure.yaml v3（674 逐工具 + 2 动态工具，门控工具 cli+summary）；ToolExposureGate/ToolExposureGateEvaluator/ToolExposureRuntime/ToolExposureAnnouncer/ToolExposureManifest/EffectiveTools + QueryEngine 公告追加；CliNodes 测试 261/261；Brain.Prompts.Tests 272/272；全仓 Fast 构建 240 项目通过；五臂真机探针（gate-off/gate-on/onerror-off/window-on/window-off）全绿且 tools 字段全程恒为 4 基础工具；AI 斜杠与上下文地图 legacy/ai-on/map-on 回归探针 7/9/17 全绿；静态门禁通过
updated: 2026-12-30
-->

- 状态：已完成
- 关联：[ADR 0266](../adr/cli_jcc/0266-tool-exposure-registry-and-composable-gates.md) · [ADR 0157](../adr/cli_jcc/0157-tool-exposure-data-driven-node-cli.md) · [ADR 0265](../adr/cli_jcc/0265-tool-catalog-unified-entry-and-error-first.md) · [DSG068](../../proposed/design/DSG068-jcc工具三级暴露与MCP-CLI同构设计.md) · [DSG084](../../proposed/design/DSG084-AI主动斜杠命令与MapReduce上下文折叠设计.md)

## 1. 批次

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 登记表 | `tool_exposure.yaml` schema v3：`tools` 逐一登记 674 个工具（4 一级 mcp + 670 CLI cli；4 个错误修复工具 `channel: cli` + `gate: [on_error, within_time_window]` + `summary`），`dynamic_tools` 承接 `slash_call` / `recall_map` | 契约测试锁 674 覆盖 + 2 动态工具 + 10 类非法写法拒绝 | 已完成 |
| P2 分层与可组合枚举 | `ToolExposureGate` `[Flags]`（`always` / `on_error` / `within_time_window` / `on_context_map_pointer` / `on_ai_slash_enabled`）+ `ToolExposureDelivery`（静态工具面 / 聊天记录追加公告）；`ToolExposureSpec`；`ToolExposureGateEvaluator`；`ToolExposureRuntime` + `ToolExposureSignal`；`JccContextMapRuntime.PointerInjectedAt` | 门控 AND 语义、窗口锚点、默认窗口参数、错误信号置位/清除单测 | 已完成 |
| P3 解析与追加公告 | `ToolExposureManifest` 解析/校验（门控工具必须 cli + summary、不可 override）；`EffectiveTools.Resolve` 静态面只放 `always` 工具（隐藏与信号无关），`dynamic_tools` 仍按门控进 tools 字段、总开关关回退遗留分支；`ToolExposureAnnouncer` + `QueryEngine.InjectToolExposureAnnouncements` 在门控打开时向聊天记录追加 `<tool-exposure>` user 消息（锚点令牌去重、随历史持久化） | 单元测试 261/261；全仓 Fast 构建 240 项目通过 | 已完成 |
| P4 开关与真机二值验收 | 3 开关（总 + 两子）+ 参数 `ToolExposure.GateWindowSeconds`；探针 `Probe-ToolExposureGate.py` 五臂；AI 斜杠/上下文地图回归探针 | 五臂全绿（tools 恒 4 基础工具 + 公告追加/不追加/有效期对照）+ 回归 legacy/ai-on/map-on 通过 + 静态门禁通过 | 已完成 |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `tool_exposure.yaml` v3 逐工具表（674 + 2 动态） | `ToolExposureManifest` → `EffectiveTools` / `ToolExposureAnnouncer` | 是 | 是（`ToolExposureContractTests`：覆盖等集、门控/通道/summary/override 合法性、旧版本拒绝；`EffectiveToolsTests` 261/261） |
| `ToolExposureGate` `[Flags]` + `ToolExposureDelivery` + `ToolExposureGateEvaluator` | `EffectiveTools`（dynamic_tools）、`ToolExposureAnnouncer` | 是 | 是（组合 AND、窗口锚点、子开关关闭、总开关回退单测） |
| `ToolExposureRuntime` / `ToolExposureSignal` | `ToolExposureAnnouncer`、`EffectiveTools`（dynamic_tools）、`PermissionAwareToolExecutor.RaiseToolExecutionCompleted` | 是 | 是（`RecordToolResult` 置位/清除单测；`gate-on` 真机探针报错后追加公告含 4 个错误修复工具） |
| 静态工具面常量 + 聊天记录追加公告 | provider tools 字段、`ToolsSection`、`JccMcpServer`、`InvocationHint`、`QueryEngine.PrepareTurnAsync` | 是 | 是（`gate-off` 真机探针 CLI 目录 79 / 无公告；`gate-on` CLI 目录 75 / 报错后追加 `<tool-exposure>` user 消息且 tools 恒 4；`window-on` 公告含「有效期至」且过期后不再新增；`window-off` 公告含「不设有效期」） |
| 3 开关 + 默认窗口参数 | `flags.yaml` / `params-tools.yaml` / `JccFeatureFlag` / `JccFeatureFlags` | 是 | 是（`Verify-FeatureFlagCatalog.py` 通过；五臂真机探针二值对照） |
| 动态工具 YAML 化 | `slash_call` / `recall_map` 门控 | 是 | 是（`Probe-AiContextMapFlow.py` `legacy` 7/7、`ai-on` 9/9、`map-on` 17/17 全绿） |

## 3. 验收证据

- 单元测试：`dotnet test modules\abstractions\abstractions_primitives_tools_tests\Abstractions.Primitives.Tools.Tests.csproj -c Debug` → `已通过! - 失败: 0，通过: 261，已跳过: 0，总计: 261`。
- 单测回归：`dotnet test modules\cognition\brain_prompts_tests\Brain.Prompts.Tests.csproj -c Debug` → `已通过! - 失败: 0，通过: 272，已跳过: 0，总计: 272`。
- 全仓构建：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 01:49.75`（Fast，Debug）。
- 真机二值探针（同一 `jcc.exe`，`Probe-ToolExposureGate.py` 五臂，证据 `.xxx/tool-exposure-gate/<arm>/summary.json`）：
  - `gate-off`（`JCC_TOOL_EXPOSURE_GATE=0`）：request_count=3，system_group_count=79，三请求 tools 恒为 `['edit','write','read','bash']`，`never_announced=true`。
  - `gate-on`（`JCC_TOOL_EXPOSURE_GATE=1`）：request_count=3，system_group_count=75；三请求 tools 恒为 4 个基础工具；turn1 报错后下一请求聊天记录追加 1 条 `<tool-exposure>` user 消息（含 `jcc tool call system diagnose_error` 等 4 个工具 + 有效期至 UTC 时刻 + 令牌），turn2 该公告仍在历史（`announcement_persisted_next_turn=true`）。
  - `onerror-off`（`JCC_TOOL_EXPOSURE_GATE_ON_ERROR=0`，总开关开）：system_group_count=75，三请求 tools 恒 4，`never_announced=true`。
  - `window-on`（`JCC_TOOL_EXPOSURE_GATE_TIME_WINDOW=1`，窗口 5s）：报错后窗口内追加公告（含「有效期至」）；睡眠 6.5s 后 turn3 不再新增公告（exposure_count 保持 1），tools 恒 4。
  - `window-off`（`JCC_TOOL_EXPOSURE_GATE_TIME_WINDOW=0`，窗口 5s）：报错后追加公告（含「不设有效期」）；同一触发锚点只公告一次（turn3 exposure_count=1），tools 恒 4。
- 回归探针（`Probe-AiContextMapFlow.py`）：`legacy` 7/7、`ai-on` 9/9、`map-on` 17/17 全部 `pass=True`。
- 静态门禁：`Verify-FeatureFlagCatalog.py`、`Verify-AiSlashMapWiring.py`、`Verify-DocMetadata.py`、`Verify-AdrNumbering.py`、`Verify-TaskNumbering.py`、`Verify-JccaRegulation.py`、`Verify-ToolSurface.py`、`Verify-ToolExecutionPolicy.py`、`Verify-ToolGroupNodes.py` 全部通过（见交付汇报）。
- 未验证路径及原因：无（总开关、报错子开关、时间窗口子开关均有真机「关 → 开」二值对照）。

## 4. 文件清单

- 新增：`ToolExposureGate.cs`（含 `ToolExposureDelivery`）、`ToolExposureGateEvaluator.cs`、`ToolExposureAnnouncer.cs`、`ToolExposureRuntime.cs`、`docs/implemented/adr/cli_jcc/0266-tool-exposure-registry-and-composable-gates.md`、`non_deliverables_tools/scripts/Probe-ToolExposureGate.py`
- 修改：`resources/tools/tool_exposure.yaml`（v3）、`ToolExposureManifest.cs`、`EffectiveTools.cs`、`QueryEngine.cs`（追加公告注入）、`JccAiContextMapMode.cs`、`PermissionAwareToolExecutor.cs`、`flags.yaml`、`params-tools.yaml`、`JccFeatureFlag.cs`、`JccFeatureFlags.cs`、`ToolExposureContractTests.cs`、`EffectiveToolsTests.cs`、`resources/jcca/doc_metadata.yaml`、`docs/README.md`