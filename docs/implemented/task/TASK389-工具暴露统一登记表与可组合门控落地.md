# TASK389 — 工具暴露统一登记表与可组合门控落地（聊天记录追加公告送达）

> 后续修订：本任务落地的通道/公告调用句式与动态工具跨进程 CLI 路径已被 [ADR 0267](../adr/cli_jcc/0267-tool-placement-host-exec-and-static-base-tools.md) 取代；保留本文件作为历史验收记录，新实现按 ADR 0267 执行。
>
> 根因：工具能否被 AI 调用、走 mcp 还是 cli、何时才暴露，散在层级默认值与 `EffectiveTools.cs` 硬编码条件里，没有逐工具的 YAML 暴露说明；「报错后才暴露」「仅在一定时间内调用」无处声明，且动态改 `tools` 字段会打断前缀缓存。
> 触发条件：落地 ADR 0266（`tool_exposure.yaml` schema v3 逐工具登记 + `ToolExposureGate` 可组合门控 + 运行期信号 + `ToolExposureAnnouncer` 聊天记录追加公告）时适用。
> 有效期：2027-12-30（到期复审；条件变化即重估）

<!-- TASK-STATUS
status: completed
evidence: tool_exposure.yaml v3（674 逐工具 + 2 动态工具，门控工具/动态工具 cli+summary+params）；ToolExposureGate/ToolExposureGateEvaluator/ToolExposureRuntime/ToolExposureAnnouncer/ToolExposureManifest/EffectiveTools + QueryEngine 公告追加；CliGroupLocator/CliPreflightCatalog + ToolsSection 预检裁剪 + CliToolCommand 跨平台定位 + SessionInitStep 预检日志；3 个 CliPreflight 开关；DynamicToolCliCommand + AiSlashInvokeQueue 文件 spool（`.tmp` 原子发布 + 24h TTL 清扫）+ RecallMapReader + SessionController/SystemActuatorBase 会话桥（有效会话 cwd + 宿主开关枚举投影），dynamic_tools 彻底移出 tools 字段；CliNodes 测试 269/269；Brain.Context 队列测试 8/8；Hands.Shell 环境测试 5/5；Guard.Security 危险命令测试 8/8；全仓 Fast 构建 240 项目通过；五臂公告探针（gate-off/gate-on/onerror-off/window-on/window-off，含参数内联断言）全绿且 tools 字段全程恒为 4 基础工具；四臂预检探针（off/on/prompt-off/resolution-off）全绿；AI 斜杠/上下文地图 11 臂（legacy/ai-shadow/ai-on/map-off/map-shadow/map-on/map-ai/map-ablation/mode-map/mode-handoff/mode-claude）真机探针全绿（tools 逐请求恒 4 基础工具；/compaction 用户配置模式经宿主→CLI 环境投影生效）；静态门禁通过
updated: 2026-12-30
-->

- 状态：已完成
- 关联：[ADR 0266](../adr/cli_jcc/0266-tool-exposure-registry-and-composable-gates.md) · [ADR 0157](../adr/cli_jcc/0157-tool-exposure-data-driven-node-cli.md) · [ADR 0265](../adr/cli_jcc/0265-tool-catalog-unified-entry-and-error-first.md) · [DSG068](../../proposed/design/DSG068-jcc工具三级暴露与MCP-CLI同构设计.md) · [DSG084](../../proposed/design/DSG084-AI主动斜杠命令与MapReduce上下文折叠设计.md)

## 1. 批次

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 登记表 | `tool_exposure.yaml` schema v3：`tools` 逐一登记 674 个工具（4 一级 mcp + 670 CLI cli；4 个错误修复工具 `channel: cli` + `gate: [on_error, within_time_window]` + `summary` + `params`），`dynamic_tools` 承接 `slash_call` / `recall_map` | 契约测试锁 674 覆盖 + 2 动态工具 + 非法写法拒绝（含 params 必填、常驻禁写 params） | 已完成 |
| P2 分层与可组合枚举 | `ToolExposureGate` `[Flags]`（`always` / `on_error` / `within_time_window` / `on_context_map_pointer` / `on_ai_slash_enabled`）+ `ToolExposureDelivery`（静态工具面 / 聊天记录追加公告）；`ToolExposureSpec`；`ToolExposureGateEvaluator`；`ToolExposureRuntime` + `ToolExposureSignal`；`JccContextMapRuntime.PointerInjectedAt` | 门控 AND 语义、窗口锚点、默认窗口参数、错误信号置位/清除单测 | 已完成 |
| P3 解析与追加公告 | `ToolExposureManifest` 解析/校验（门控工具必须 cli + summary、不可 override）；`EffectiveTools.Resolve` 静态面只放 `always` 工具（隐藏与信号无关，动态工具迁出见 P7）；`ToolExposureAnnouncer` + `QueryEngine.InjectToolExposureAnnouncements` 在门控打开时向聊天记录追加 `<tool-exposure>` user 消息（锚点令牌去重、随历史持久化） | 单元测试通过；全仓 Fast 构建 240 项目通过 | 已完成 |
| P4 开关与真机二值验收 | 3 开关（总 + 两子）+ 参数 `ToolExposure.GateWindowSeconds`；探针 `Probe-ToolExposureGate.py` 五臂；AI 斜杠/上下文地图回归探针 | 五臂全绿（tools 恒 4 基础工具 + 公告追加/不追加/有效期对照）+ 回归 legacy/ai-on/map-on 通过 + 静态门禁通过 | 已完成 |
| P5 公告参数表内联 | `ToolExposureSpec.Params` / `ToolExposureAnnouncement.Params` / `ToolExposureManifest` 校验门控工具 `params` 必填、常驻禁写；4 个报错工具参数表（与分组 `help.txt` 对齐）；`ToolExposureAnnouncer.Render` 增 `参数:` 行 | 契约/单元测试锁校验与渲染；`gate-on`/`window-on`/`window-off` 真机探针含 `参数:` 断言通过 | 已完成 |
| P6 开机预检与跨平台 CLI 清单 | `CliGroupLocator`（平台可执行名 + 五级查找 + Unix 可执行位）；`CliPreflightCatalog`（会话级 `Lazy` 快照、Available/HostOnly/Missing、无结论回退）；`ToolsSection` 按预检裁剪并展示平台可执行名；`CliToolCommand.ResolveGroupExe` 走定位器（子开关关闭回退旧版）；`SessionInitStep` 启动预热日志；3 个 `CliPreflight*` 开关 | CliNodes 预检测试全绿；`Probe-CliPreflight.py` 四臂（off/on/prompt-off/resolution-off）全绿；提示词测试含开关对照通过 | 已完成 |
| P7 动态工具迁出 tools 字段 | `EffectiveTools.Resolve` 移除动态注入与 `AddLegacyDynamicTools`（`slash_call`/`recall_map` 永不在 Mcp/CliGroups）；`dynamic_tools` 改 `channel: cli` + `params` 必填 + `gate≠always`，`ToolExposureAnnouncer.Poll` 一并输出动态公告；`DynamicToolCliCommand`（`jcc tool call <id>` 直达、授权、`JCC_SESSION_ID`）；`AiSlashInvokeQueue` 文件 spool（`.tmp` 原子发布 + `AiSlashPending.TtlMs` TTL 清扫）跨进程投递 + `RecallMapReader` CLI 读盘；`SessionController`/`SystemActuatorBase` 注入会话、有效工作目录与宿主开关投影；`danger_commands.yml` 登记 `jcc` 并加守卫契约断言 | 单测（CliNodes 269、Context 8、Hands.Shell 5、Guard.Security 8）+ `Probe-AiContextMapFlow.py` 全 11 臂真机全绿（tools 恒 4 基础工具、公告送达、bash CLI 跨进程投递/读回归档原文） | 已完成 |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `tool_exposure.yaml` v3 逐工具表（674 + 2 动态） | `ToolExposureManifest` → `EffectiveTools` / `ToolExposureAnnouncer` | 是 | 是（`ToolExposureContractTests`：覆盖等集、门控/通道/summary/override 合法性、旧版本拒绝；`EffectiveToolsTests` 261/261） |
| `ToolExposureGate` `[Flags]` + `ToolExposureDelivery` + `ToolExposureGateEvaluator` | `ToolExposureAnnouncer`（含动态工具公告）、`EffectiveTools`（静态面只放 `always`） | 是 | 是（组合 AND、窗口锚点、子开关关闭、总开关回退单测） |
| `ToolExposureRuntime` / `ToolExposureSignal` | `ToolExposureAnnouncer`、`PermissionAwareToolExecutor.RaiseToolExecutionCompleted` | 是 | 是（`RecordToolResult` 置位/清除单测；`gate-on` 真机探针报错后追加公告含 4 个错误修复工具） |
| 静态工具面常量 + 聊天记录追加公告 | provider tools 字段、`ToolsSection`、`JccMcpServer`、`InvocationHint`、`QueryEngine.PrepareTurnAsync` | 是 | 是（`gate-off` 真机探针 CLI 目录 79 / 无公告；`gate-on` CLI 目录 75 / 报错后追加 `<tool-exposure>` user 消息且 tools 恒 4；`window-on` 公告含「有效期至」且过期后不再新增；`window-off` 公告含「不设有效期」） |
| 3 开关 + 默认窗口参数 | `flags.yaml` / `params-tools.yaml` / `JccFeatureFlag` / `JccFeatureFlags` | 是 | 是（`Verify-FeatureFlagCatalog.py` 通过；五臂真机探针二值对照） |
| 动态工具 YAML 化 | `slash_call` / `recall_map` 门控（`channel: cli`、公告 + CLI 直达） | 是 | 是（`ToolExposureContractTests` 锁动态通道/参数/门控约束；`EffectiveToolsTests` 锁任意信号/总开关下 Mcp 恒 4 基础工具；`Probe-AiContextMapFlow.py` 全 11 臂全绿） |
| 动态工具 CLI 直达 + 跨进程会话桥 | `DynamicToolCliCommand`、`AiSlashInvokeQueue`（文件 spool + `.tmp` 原子发布 + 24h TTL 清扫）、`RecallMapReader`、`SessionController`（主代理 Context.SessionId）、`SystemActuatorBase`（`JCC_SESSION_ID`/`JCC_AGENT_CWD`/宿主开关投影） | 是 | 是（`ai-on`：bash 执行 `jcc tool call slash_call --command compact` → `Queued` → 活会话 `Drain` → compact 执行；`map-on`：`jcc tool call recall_map` 下钻并读回 ALPHA；全 11 臂 tools 恒 4 基础工具；`AiSlashInvokeTests` 跨实例 spool/原子发布/TTL 清扫测试；`ShellCliAuthorizationEnvironmentTests` 有效会话 cwd/会话注入测试；`DangerCommandDataTests` jcc safe 断言） |
| 门控公告参数表内联 | `ToolExposureSpec.Params`、`ToolExposureAnnouncement.Params`、`ToolExposureAnnouncer.Render` | 是 | 是（`ToolExposureContractTests` 校验门控 params 必填/常驻禁写/非空；`EffectiveToolsTests` 渲染含 `参数: --errorMessage string 必填…`；`gate-on` / `window-on` / `window-off` 真机探针 `announcement_inlines_params=true`） |
| 开机预检目录与跨平台定位 | `CliGroupLocator`、`CliPreflightCatalog`、`ToolsSection`、`CliToolCommand.ResolveGroupExe`、`SessionInitStep.LogCliPreflight` | 是 | 是（`CliPreflightTests` 五级查找优先序/平台可执行名/HostOnly/Missing/无结论/重载；`ToolsSectionTests` 平台名与子开关对照；`Probe-CliPreflight.py` 四臂全绿） |
| 3 个 `CliPreflight*` 开关 | `flags.yaml` / `JccFeatureFlag` / `JccFeatureFlags` | 是 | 是（`Verify-FeatureFlagCatalog.py` 105 开关通过；`Probe-CliPreflight.py` 日志与提示词二值对照） |

## 3. 验收证据

- 单元测试：`dotnet test modules\abstractions\abstractions_primitives_tools_tests\Abstractions.Primitives.Tools.Tests.csproj -c Debug` → `已通过! - 失败: 0，通过: 269，已跳过: 0，总计: 269`（新增 `CliPreflightTests` 7 条 + 公告/契约用例）。
- 单测回归：`dotnet test modules\cognition\brain_prompts_tests\Brain.Prompts.Tests.csproj -c Debug` → `已通过! - 失败: 0，通过: 273，已跳过: 0，总计: 273`（新增预检提示词目录子开关对照用例）。
- 全仓构建：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 01:49.89`（Fast，Debug）。
- 真机二值探针（同一 `jcc.exe`，`Probe-ToolExposureGate.py` 五臂，证据 `.xxx/tool-exposure-gate/<arm>/summary.json`）：
  - `gate-off`（`JCC_TOOL_EXPOSURE_GATE=0`）：request_count=3，system_group_count=79，三请求 tools 恒为 `['edit','write','read','bash']`，`never_announced=true`。
  - `gate-on`（`JCC_TOOL_EXPOSURE_GATE=1`）：request_count=3，system_group_count=75；三请求 tools 恒为 4 个基础工具；turn1 报错后下一请求聊天记录追加 1 条 `<tool-exposure>` user 消息（含 `jcc tool call system diagnose_error` 等 4 个工具 + 内联 `参数: --errorMessage string 必填 失败的错误信息；--failedToolName string 必填 失败的工具名称；--workingDirectory string 可选 工作目录路径` 等参数表 + 有效期至 UTC 时刻 + 令牌，`announcement_inlines_params=true`），turn2 该公告仍在历史（`announcement_persisted_next_turn=true`）。
  - `onerror-off`（`JCC_TOOL_EXPOSURE_GATE_ON_ERROR=0`，总开关开）：system_group_count=75，三请求 tools 恒 4，`never_announced=true`。
  - `window-on`（`JCC_TOOL_EXPOSURE_GATE_TIME_WINDOW=1`，窗口 5s）：报错后窗口内追加公告（含「有效期至」与 `参数:` 行，`announcement_inlines_params=true`）；睡眠 6.5s 后 turn3 不再新增公告（exposure_count 保持 1），tools 恒 4。
  - `window-off`（`JCC_TOOL_EXPOSURE_GATE_TIME_WINDOW=0`，窗口 5s）：报错后追加公告（含「不设有效期」与 `参数:` 行）；同一触发锚点只公告一次（turn3 exposure_count=1），tools 恒 4。
- 开机预检真机二值探针（`Probe-CliPreflight.py` 四臂，证据 `.xxx/cli-preflight/<arm>/summary.json`）：
  - `off`（`JCC_CLI_PREFLIGHT=0`）：日志 `[CLI-PREFLIGHT] enabled=false`；提示词 `system（jcc-tool-system，75 个）` 走旧版静态基名。
  - `on`（`JCC_CLI_PREFLIGHT=1`）：日志 `enabled=true prompt=True exeResolution=True … available=13 missing=0 conclusive=True exe=jcc-tool-system.exe`；提示词 `system（jcc-tool-system.exe，75 个）` 展示当前平台可执行名。
  - `prompt-off`（`JCC_CLI_PREFLIGHT_PROMPT_CATALOG=0`）：日志 `prompt=False`；提示词回退 `system（jcc-tool-system，75 个）`。
  - `resolution-off`（`JCC_CLI_PREFLIGHT_EXE_RESOLUTION=0`）：日志 `exeResolution=False`；命令解析回退旧版查找（跨平台定位器单测另行覆盖五级顺序与平台命名）。
- 回归探针（`Probe-AiContextMapFlow.py`）：全 11 臂（`legacy` / `ai-shadow` / `ai-on` / `map-off` / `map-shadow` / `map-on` / `map-ai` / `map-ablation` / `mode-map` / `mode-handoff` / `mode-claude`）通过；`ai-on` 10/10（`first_tools_are_four_base=true`、`slash_call_announced_in_history=true`、`tool_result_queued=true`、`compact_executed_in_process=true`、`dynamic_tools_never_in_tools_field=true`、`tools_field_stable_four_base=true`）；`map-on` 18/18（新增 `recall_map_announced_after_pointer=true`、`recall_map_read_back_alpha=true`、`tools_field_stable_four_base=true`；mock 模型只通过 bash 执行 `jcc tool call slash_call|recall_map`，tools 字段逐请求恒为 4 个基础工具；`/compaction` 用户配置模式经宿主开关投影在 CLI 子进程生效）。
- 动态入口清理回归：`Brain.Context.Tests` 8/8（新增 `.tmp` 原子发布与 24h TTL 清扫孤儿文件）；`Hands.Shell.Tests` 5/5（新增 `JCC_AGENT_CWD` 取有效会话 cwd）；`Guard.Security.Tests` 8/8（新增 `jcc` safe 契约断言）。
- 静态门禁：`Verify-FeatureFlagCatalog.py`、`Verify-AiSlashMapWiring.py`、`Verify-DocMetadata.py`、`Verify-AdrNumbering.py`、`Verify-TaskNumbering.py`、`Verify-JccaRegulation.py`、`Verify-ToolSurface.py`、`Verify-ToolExecutionPolicy.py`、`Verify-ToolGroupNodes.py` 全部通过（见交付汇报）。
- 未验证路径及原因：无（门控总开关/两子开关 + 预检总开关/两子开关均有真机「关 → 开」同输入对照；`CliPreflightExeResolution` 在 Windows 上旧版与定位器结果同为 `.exe`，其跨平台差异由 `CliPreflightTests.LocateCore_*` 零磁盘单测覆盖）。

## 4. 文件清单

- 新增：`ToolExposureGate.cs`（含 `ToolExposureDelivery`/`ToolExposureSpec.Params`）、`ToolExposureGateEvaluator.cs`、`ToolExposureAnnouncer.cs`、`CliGroupLocator.cs`、`CliPreflightCatalog.cs`、`DynamicToolCliCommand.cs`、`RecallMapReader.cs`、`docs/implemented/adr/cli_jcc/0266-tool-exposure-registry-and-composable-gates.md`、`non_deliverables_tools/scripts/Probe-ToolExposureGate.py`、`non_deliverables_tools/scripts/Probe-CliPreflight.py`
- 修改：`resources/tools/tool_exposure.yaml`（v3）、`ToolExposureManifest.cs`、`EffectiveTools.cs`、`QueryEngine.cs`（追加公告注入）、`JccAiContextMapMode.cs`、`PermissionAwareToolExecutor.cs`、`flags.yaml`、`params-tools.yaml`、`JccFeatureFlag.cs`、`JccFeatureFlags.cs`、`ToolsSection.cs`、`resources/prompts/sections/tools/tools.yml`、`CliToolCommand.cs`、`SessionInitStep.cs`、`DynamicToolCliCommand.cs`、`AiSlashInvokeQueue.cs`、`RecallMapToolHandlers.cs`、`SessionController.cs`、`SystemActuatorBase.cs`、`CliAuthorizationEnvironment.cs`、`resources/guard/danger_commands.yml`、`ToolExposureContractTests.cs`、`EffectiveToolsTests.cs`、`ToolsSectionTests.cs`、`CliPreflightTests.cs`、`AiSlashInvokeTests.cs`、`ShellCliAuthorizationEnvironmentTests.cs`、`DangerCommandDataTests.cs`、`Probe-AiContextMapFlow.py`、`Verify-AiSlashMapWiring.py`、`resources/jcca/doc_metadata.yaml`、`docs/README.md`