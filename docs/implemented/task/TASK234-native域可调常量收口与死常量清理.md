# TASK234 — native 域可调常量收口（TUI 本地参数目录 / GUI 接入主目录）与死常量清理

- 状态：已完成（2026-12-15）
- 关联：[ADR 0213 §8](../adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[TASK233](TASK233-参数口径修正与常量分类台账门禁.md)、[TASK232](TASK232-可调参数全量YAML化与门禁零依赖化.md)
- 起点：main `55d8d2e62`（PR #1029 合并后）

## 1. 背景（TASK233 §4 遗留）

TASK233 收口时留了三笔账：`WorkflowConstants` 14 个死常量只记账未清理；`native_tui`/`native_gui` 的 174 个数值常量因「零依赖核心」被一刀切登记为 `unreachable`，其中既有真正可调的动画/时序/容量/评权参数，也有 Win32 控制台 API 魔数和演示夹具；门禁对 native 本地参数没有对账。这三笔账让「所有开关超参数进 YAML」在 native 域仍是空话。

## 2. 实施

1. **死常量清理**：删除 `WorkflowConstants` 14 个全仓零引用的 `public const`（`Timeouts.BridgeRequestTimeoutSeconds`、`Retry.DefaultRetryCount/MinRetryDelayMs/MaxRetryDelayMs`、`ToolExecution.MaxToolResultLength`、`ContextCompression.SummaryIntervalMs`、`ProgressBar` 整个类、`Limits.FileContentTruncateLength/CodeLinesCollapseThreshold/FileSizeWarningBytes/FileLinesWarning/DockerExtraTimeoutSeconds/NotificationDurationMs`、`Paths.DefaultBridgePort`），台账 `--write` 同步清过期条目。
2. **NativeTui.Core 本地参数目录**（保持零项目依赖）：
   - 新增 `native_tui/resources/tui_params.yml`（73 个 key：动画时序 `Spinner.*`、交互窗口 `ReplShell.*`/`EscapeFlushPolicy.*`/`SelectionState.*`、容量 `InputBuffer.*`/`KillRing.*`/`History.Capacity`/`RawStdinPump.*`、建议与评权 `AtFileSuggester.*`/`FuzzyMatcher.*`/`SlashSuggester.*`、折叠与上限 `ToolFoldingPolicy.*`/`SpinnerItem.*`/`TokenUsageTracker.*` 等）。
   - 新增 `TuiParams`（`internal Parse` 可单测）：YamlDotNet 解析，fail-closed（未知 key / 类型不符 / 非法值均抛 `[TUI-PARAM-*]`），支持环境变量覆盖 `JCC_TUI_PARAM_<KEY 大写下划线>`；`NativeTui.Core.csproj` 增加 `EmbeddedResource`（LogicalName `NativeTui.Core.tui_params.yml`）。
   - 74 处 `const` → `static readonly` 从 `TuiParams.Get*` 读取；`ToolFoldingPolicy.MaxToolOutputLines` 因作为 `ToolResultItem` 构造器默认参数值被引用（CS1736）保留 const 并登记 `compiletime`。
3. **NativeGui 接入主参数目录**：13 个参数写入 `resources/config/feature_flags.yaml`（`group: native_gui`，`env: JCC_PARAM_NATIVE_GUI_*`）；`NativeGui.Core` 与 `NativeGui.Host` 的 GlobalUsings 增加 `JoinCode.Abstractions.Configuration.FeatureFlags`；15 处声明改 `static readonly` + `FeatureFlagCatalog.GetInt`。`DshRpcDispatcher.SessionListLimit` / `DshSessionRpcHandlers.SessionListLimit` 改为引用 `DshSessionStore.MaxSessions`（不重复占 key）。
4. **台账归真**：native 剩余 87 项按真实原因重归类——Win32 控制台 API / VT 协议魔数、ConPTY `STARTUPINFOEXW`、演示引擎固定时间线（`SimulatedEngine`）、布局/对话框结构契约（缩进/行数/固定选项数/参考画布）、算法哨兵值（`GlimmerOff`/`UnboundedLayoutWidth`/`EmptyCursor`）、Vim 协议规格；`MessageRenderer.Tool.BlinkIntervalMs` 为方法内局部 `local`。`unreachable` 仅保留 21 项 modules 依赖边界（`abstractions_primitives_tools` 9 / cli_nodes 独立工具节点 9 / `simd_vector_verify` 3）。
5. **门禁增强**：`Verify-FeatureFlagCatalog.py` 新增 `tui_params.yml ↔ TuiParams.Get*` 双向对账（孤立 YAML 项、读取未声明 key 均 FAIL），输出合并为 `[OK] 开关目录通过：10 开关 / 6 阈值 / 335 参数 / 73 TUI 参数`。
6. **单测**：`native_tui/tests/NativeTui.Tests/core/TuiParamsTests.cs`（5 项：默认值抽样、未知 key、类型不符、环境变量名规则、解析器拒绝重复 key/非法 type）。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收（真机/命令输出） |
|---|---|---|---|---|
| 死常量清理 | 删除 14 个零引用 const（含空类 `ProgressBar`） | `WorkflowConstants` | ✅ | ✅ 全仓 grep 零引用；全量编译 0/0 |
| NativeTui 可调参数进 YAML | `tui_params.yml` + `TuiParams` + 内嵌资源 | 74 处读取 / 73 key | ✅ | ✅ 门禁 `73 TUI 参数`；`TuiParamsTests` 5 项全绿；`NativeTui.Core` 0/0 |
| 保持 NativeTui 零项目依赖 | 仅 NuGet YamlDotNet，沿 `PrimaryInputData` 同款解析模式 | `NativeTui.Core.csproj` 无 ProjectReference | ✅ | ✅ `dotnet build native_tui/src/NativeTui.Core/NativeTui.Core.csproj` 0/0 |
| NativeGui 参数进主目录 | `feature_flags.yaml` 13 项 + GlobalUsings + `GetInt` | 15 处声明（含 2 处别名引用 `MaxSessions`） | ✅ | ✅ 门禁 `335 参数`（322→335）；`NativeGui.Core` 与 `NativeGui.Host` 编译 0/0 |
| 编译期约束回退 | `MaxToolOutputLines` 保留 const + 台账 `compiletime` | `MessageItems.cs` 默认参数值 | ✅ | ✅ `NativeTui.Core` 编译通过（修复 CS1736） |
| 台账归真 | native 87 项重归类；`unreachable` 仅留 modules 21 项 | `const-classification-ledger.json` | ✅ | ✅ 门禁 `511 项在册（compiletime=178 / local=19 / unreachable=21 / internal=293）` |
| TUI 参数对账门禁 | `verify_tui_params()` 双向检查 | `Verify-FeatureFlagCatalog.py` | ✅ | ✅ 正向 0.93s OK；负向追加孤立 key 判红 `tui_params 孤立项: ['Spinner.FakeOrphan']` 后还原 OK |
| 全量编译 | `dotnet build build/sln/JoinCode.slnx -m:1` + 两个 native 宿主单独编译 | — | ✅ | ✅ slnx 0 警告 0 错误（2m35s）；`NativeTui.Host` 0/0；`NativeGui.Host` 0/0 |
| 行为回归 | TUI/GUI 测试工程 | — | ✅ | ✅ `NativeTui.Tests` 3468 项全绿；`NativeGui.Core.Tests` 438 项全绿；`NativeGui.Host.Tests` 68 项全绿 |

## 4. 测试与未验证路径

- `NativeTui.Tests` 3468 / `NativeGui.Core.Tests` 438 / `NativeGui.Host.Tests` 68 全通过（0 失败 0 跳过）；`TuiParamsTests` 5 项含在 TUI 套件内。
- 未验证路径：
  - TUI 参数的环境变量覆盖未做真机（只做了 `EnvNameOf` 单测 + 读取路径同构于 `FeatureFlagCatalog`）；`TuiParams` 未接入 `/doctor params`（TUI 无该命令，参数目录在本地 yml）。
  - GUI 宿主 `/doctor` 未实测（沿用 TASK233 边界）。
  - 87 项归为 `internal` 的布局/演示/Win32 常量未逐项行为回归（默认值未改，仅改归类；迁移项默认值与原值逐一保留在 `// yaml默认 X` 注释）。

## 5. 决策记录

见 ADR 0213 §8 的 Auto Decision。
