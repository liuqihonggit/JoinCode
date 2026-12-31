# TASK408 — 现有值对象剩余高价值消费点收尾

- 状态：已完成
- 日期：2027-01-01
- 对应条例：TASK396（非 ID 原始类型强类型化盘点与分批实施建议）§21.2 / §21.3
- 编号说明：本次用户口径称「TASK407」，但 TASK407 已被 `#1221`（Claude Code / Codex 功能对照）占用；按 `Verify-TaskNumbering.py` 全仓唯一编号约束，本批次顺延登记为 TASK408，不新建重复任务号。

## 1. 问题边界

TASK396 收尾后，已有值对象目录已经齐全，但 §21.2 / §21.3 仍列有一批内部领域消费点停留在裸 `string` / `int` / `long`：路径在 Git 执行器与系统执行器内部仍以 `string` 传递，字节大小在文件操作配置与 Pithos 配置中重复手写 `1024 * 1024` 与边界校验，代理端口/服务监听端口在配置模型、沙箱包装请求与服务端字段间重复校验与猜测合法范围，系统执行器内部超时仍以毫秒 `int?` 在三层内部状态间流转。

本任务只迁移**已有值对象**，不新建 B3 P2 类型；优先收口 TASK396 §21.2 / §21.3 点名的剩余高价值内部消费点，以及审计确认可消除重复转换/校验的点。协议/JSON/YAML DTO 边界保持 `string` / `int?`，不做机械基线替换。

## 2. 取舍与范围

| 值对象 | 本批纳入 | 本批不迁（边界/冻结）及理由 |
|---|---|---|
| `DirectoryPath` | `IGitCommandRunner` 四个方法的 `workingDirectory` → `DirectoryPath?`（`null` 或 `Empty` 均表示进程当前目录），同步 `GitCommandRunnerExtensions`、`GitCommandRunner` 实现与全部调用方；`SystemActuatorConfig.WorkingDirectory`、`SystemActuatorLaunchTarget.WorkingDirectory` → `DirectoryPath`，在 `SystemActuatorBase` 公共 `string? workingDirectory` 边界一次校验并转 `DirectoryPath.From(cwd)` | `ISystemActuator` / Shell 工具公共入口 `string? workingDirectory` 保持外部契约；`SystemActuatorRegistry` 后台任务条目/信息模型（登记表 DTO）保持 `string?`；`ProcessOptions.WorkingDirectory` 底层进程启动 string 边界保持；`SandboxWrapRequest.WorkingDirectory`（安全包装协议模型）保持 `string` |
| `Duration` | `SystemActuatorExecControl.TimeoutMs` / `SystemActuatorConfig.TimeoutMs` → `Duration? Timeout`，在 `SystemActuatorBase` 公共 `int? timeout` 边界一次转换（仅正数转为非空 `Duration`，0/负数/`null` 保持无超时语义）；`SystemActuatorCommandContext` 内部定时器与剩余预算判断消费 `Duration` | TASK396 列出的 `BridgeConfig`、`CacheAndToolExecutionSettings`、`SshSessionConfig`、`BridgeApiOptions` 均属配置/JSON DTO，保留 int 由映射层推进；Shell 工具入参 `timeout` 属工具协议边界，保留 `int?` |
| `ByteSize` | `FileOperationConfig` 的 `MaxReadSize` / `MaxWriteSize` / `BufferSize` / `BinaryDetectionBufferSize` → `ByteSize`（保留 `MaxReadTokens` 为 token 计数）；`PithosOptions` 的 `MemTableSizeThreshold` / `BlockCacheSizeBytes` → `ByteSize`；校验器、消费点改用 `ByteSize` 比较/换算，消除重复字节上限判断；为 `ByteSize` 补充配置绑定所需的 `TypeConverter`，使 `BindConfiguration` 的字符串值可跨平台正确绑定（不改变 JSON 裸数字格式） | 图像/PDF 等 `FeatureFlagCatalog.GetInt` 开关值保留；`PithosOptions.WalSyncIntervalMs` 等时间/间隔配置属性不在本批；更新清单 `SizeBytes` 等 JSON DTO 保持原始类型 |
| `PortNumber` | `SandboxConfig.HttpProxyPort` / `SocksProxyPort`、`SandboxWrapRequest.HttpProxyPort` / `SocksProxyPort` → `PortNumber?`；`SettingsMapper` 在映射边界从 `SandboxNetworkSettings` DTO 的 `int?` 转 `PortNumber?`（显式非法值 fail-fast）；`AgentHubServer.Port` / `TcpPort`、构造端口参数 → `PortNumber`（省略默认 3457，`TcpPort` 通过 `PortNumber.From` 计算）；`BridgeServer` 构造端口与内部 `_port` → `PortNumber`（省略默认 3456）；`UpdateServer` 内部 `_port` → `PortNumber`（外部 `Create(..., PortNumber? port = null)` 契约不变，`null` 仍为 OS 自动分配） | `SandboxNetworkSettings` 是带 `JsonPropertyName` 的设置 JSON DTO，保留 `int?`；HTTP/URL 插值与 `HttpListener` 前缀字符串在边界用 `.Value`；`0` 不再作为合法端口/自动分配哨兵，测试中原本用 `port: 0` 的构造改为临时有效端口或默认端口，生产默认端口不变 |
| `SemanticVersion` | 本批不迁 | TASK396 B.1 剩余落点均为 JSON/YAML 协议或清单 DTO（`UpdateManifest`、`BridgeMessage`、`BridgeServerMessage`、`SkillDefinition`、`BaseToolManifest`）或对外 `System.Version` 公共契约（`IUpgradeService` / `DynamicPluginRegistry`），没有可消除重复校验/转换的内部高价值消费点；保留现状 |
| `LineNumber` / `LineOffset` / `LineRange` | 本批不迁 | 文件编辑/Snip 生产消费点已迁；`LineRange` 源码明确「当前无生产消费点、冻结扩面」；剩余 LSP 成对坐标、按行范围编辑契约与 Patch/诊断索引属协议边界，不新增生产依赖 |
| `MimeType` | 本批不迁 | 剩余 `ToolContent.MimeType` 带 `[JsonPropertyName]`，属工具/LLM/MCP 协议 DTO；二进制存储、MIME 映射、图片缩放与 Notebook 元数据已迁，不机械替换 |
| B3 P2 六类 | 不新建 | 延续 TASK396 §21.4 暂缓结论，不为清零基线造新类型 |

## 3. 实施记录

| 项 | 内容 | 验收 | 状态 |
|---|---|---|---|
| Git 执行器路径（`DirectoryPath`） | `IGitCommandRunner` 的 `ExecuteAsync` / `ExecuteArgvAsync` / `DetectMergeConflictAsync` / `DetectStaleConflictMarkersAsync` 四方法 `workingDirectory` 改 `DirectoryPath?`；`GitCommandRunnerExtensions` 三 helper 同步改 `DirectoryPath? workDir`；`GitCommandRunner` 新增 `ToProcessWorkingDirectory` 把 `null`/`Empty` 统一为 `null`，传给 `ProcessOptions.WorkingDirectory` 时取 `.Value`；生产调用方（abstractions/infrastructure、infrastructure_hot_spot、guard_security、brain_query、hands_core、composition/slash、agents 协调与 worktree 服务、tools/gh、legacy handlers）在边界用 `DirectoryPath.From(...)` 转换；15 个测试替身/Moq Setup 同步签名与匹配器（`It.IsAny<DirectoryPath?>()`），`WorktreeStaleCleanupTests` 断言按目录路径归一化后的 `DirectoryPath.From(...).Value` 校验 | `Infra.IO.Tests` 341/341、`Infra.Utils.Tests` 606/606、`Infra.Services.Tests` 446/446、`Composition.Tests` 1845/1845、`Agents.Tests` 856/856、`Brain.Other.Tests` 868/868、`McpToolDispatch.Tests` 573/573、`Host.Tests` 1598/1598、`Integration.Tests`（MCP IsolatedTestHost 相关 20/20）通过 | 已完成 |
| 系统执行器内部工作目录与超时（`DirectoryPath` + `Duration`） | `SystemActuatorConfig.WorkingDirectory`、`SystemActuatorLaunchTarget.WorkingDirectory` 改 `DirectoryPath`；`SystemActuatorExecControl.TimeoutMs`、`SystemActuatorConfig.TimeoutMs` 改 `Duration? Timeout`；`SystemActuatorCommandContext` 私有构造/字段、`CwdTracker` 构造参数同步改强类型；`SystemActuatorBase` 两个公共入口保持 `string? workingDirectory` / `int? timeout` 契约，在构造 LaunchTarget/ExecControl 处一次转换（`DirectoryPath.From(cwd)`；`timeout is > 0 ? Duration.FromMilliseconds(timeout.Value) : null`）；Context 内 `ProcessOptions.WorkingDirectory`、`WaitTarget.FromCommand`、`ToolDurationHistory.Signature` 等 string 边界显式 `.Value`，定时器改 `TimeSpan` 重载，剩余预算判断消费 `Duration` 并防御空/非正 | `Hands.Shell.Tests` 555/555 通过；`SystemActuatorCwdIsolationTests` 既有行为保持；未改动 `ISystemActuator` 公共契约与 Shell 工具入参 | 已完成 |
| 字节大小配置（`ByteSize`） | `FileOperationConfig` 四字段改 `ByteSize`（默认 256 KiB 读取、10 MiB 写入、8 KiB 缓冲、8 KiB 二进制检测缓冲）；移除不适用于 struct 的 `[Range]` 特性，范围校验保留在 `ServiceRegistration.ValidateFileOperationConfig`（按 `.Value` 比较 1024..1GiB / 512..1MiB / 1024..64KiB，语义不变）；`ByteSize.cs` 新增 `ByteSizeTypeConverter` 并标注 `[TypeConverter]`，以 InvariantCulture 解析配置字符串的非负 long 字节数、支持反向输出，JSON 裸数字转换器与其他模板约束不变；`PithosOptions.MemTableSizeThreshold` / `BlockCacheSizeBytes` 改 `ByteSize`（默认 4 MiB / 8 MiB），`Validate` 保持阈值必须 >0 / 缓存大小不得为负语义，PithosDb 缓存禁用、写入触发与统计边界改 `.Value`/`IsZero`；`PithosDB.Core.csproj` 补 `Abstractions.Primitives.Shared` 引用；`FileReader`/`FileWriter` 与相关配置/诊断测试同步 | `Abs.Core.Tests` 2403/2403（含新增 TypeConverter 3 组契约测试）、`Composition.Tests` 1845/1845（含 `ServiceRegistrationConfigTests` 10 用例边界断言）、`Infra.IO.Tests` 341/341 通过 | 已完成 |
| 端口值对象（`PortNumber`） | `SandboxConfig` / `SandboxWrapRequest` 的 `HttpProxyPort` / `SocksProxyPort` 改 `PortNumber?`；`SettingsMapper.MapSandboxNetwork` 经 `MapProxyPort` 把设置 DTO 的 `int?` 转为 `PortNumber?`（DTO null 保留默认，显式 0/负值/越界由 `PortNumber.From` fail-fast）；`AgentHubServer` 构造端口改 `PortNumber? port = null`（null 默认 3457），`Port`/`TcpPort` 改 `PortNumber`（`TcpPort = PortNumber.From(Port.Value + 1)`），`Program.ParseHostAndPort` 用 `PortNumber.TryParse` 并保持非法输入回退默认；`BridgeServer` 构造端口改 `PortNumber? port = null`（null 默认 3456），内部 `_port` 改 `PortNumber`；`UpdateServer` 内部 `_port` 改 `PortNumber`（`Create` 契约不变，null 仍由 OS 自动分配）；测试中 `port: 0` 改为临时可用端口（`TcpListener` 探测）或默认端口，WebSocket 测试在构造边界 `PortNumber.From(int)`、URL 仍用 int，`BwrapCommandBuilderTest` helper 参数改 `PortNumber?` | `Hub.Tests` 66/66、`Bridge.Tests` 639/639、`Guard.Security.Tests` 1575 通过 / 2 跳过（与平台条件跳过一致）、`Guard.Config.Tests` 1573/1573 通过 | 已完成 |
| 门禁附带修复 | 集成修复：`ByteSizeTypeConverter` 的 null 检查消除 CS8604；`JoinCode.Abstractions.Values` / `System.ComponentModel` 局部 using 移入对应 `GlobalUsings.cs`（满足 JCC 风格门禁）；`SettingsMapper` XML cref 改 `<c>` 合法写法；`WorktreeStaleCleanupTests` 表达式树去除空传播运算符；`ReviewInstructionsTests`（主干 #1221 引入的唯一未登记 null-forgiving）改为显式空检查消零；新增 TASK408 后 `docs/README.md` implemented/task 计数 263 → 264 | `Verify-NullForgivingBudget.py` 通过（测试存量随清理下降至基线内，无新增）；`Verify-PrimitiveCatalog.py --write-baseline` 回写基线：路径 3418→3408、时间/时长 1274→1272、大小/容量 825→819、端口 56→46，总量 12823→12795 | 已完成 |

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `DirectoryPath`（值对象已存在） | `IGitCommandRunner`/`GitCommandRunnerExtensions`/`GitCommandRunner`、`SystemActuatorConfig`/`SystemActuatorLaunchTarget`/`SystemActuatorCommandContext`/`CwdTracker` 及全仓调用与测试 | 是 | 是（全仓 242 项目编译通过；Infra/Composition/Agents/Brain/McpToolDispatch/Host/Integration 相关测试通过） |
| `Duration`（值对象已存在） | `SystemActuatorExecControl`/`SystemActuatorConfig`/`SystemActuatorCommandContext` 内部超时，公共 `int? timeout` 边界保持不变 | 是 | 是（`Hands.Shell.Tests` 555/555 通过；零/负/null 无超时语义保持） |
| `ByteSize`（值对象已存在，新增 TypeConverter 支持配置绑定） | `FileOperationConfig` 四字段、`PithosOptions` 两字段及 FileReader/FileWriter/PithosDb 消费点、校验器与测试 | 是 | 是（Abs.Core 2403/2403、Composition 1845/1845、Infra.IO 341/341 通过） |
| `PortNumber`（值对象已存在） | `SandboxConfig`/`SandboxWrapRequest`/`SettingsMapper`、`AgentHubServer`/`Program`、`BridgeServer`、`UpdateServer` 及测试 | 是 | 是（Hub 66/66、Bridge 639/639、Guard.Security 1575 通过/2 跳过、Guard.Config 1573/1573 通过） |
| 不迁项取舍 | `SemanticVersion`、`LineNumber`/`LineRange`、`MimeType`、B3 P2 | 已记录取舍 | 是（TASK396 §21 复核同步；`Verify-PrimitiveCatalog.py` 通过） |

## 5. 已执行验证（2027-01-01）

- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`（Fast，Debug）→ 通过 242 个项目，用时 02:15.49，日志 `.xxx/logs/build/20270101-041055-full.log`。
- 相关单测（`dotnet test <csproj> -c Debug --no-build`，日志 `.xxx/logs/task408/`）：
  - `Abs.Core.Tests`：2403/2403 通过（含 ByteSize TypeConverter 3 组契约测试）。
  - `Infra.IO.Tests` 341/341、`Infra.Utils.Tests` 606/606、`Infra.Services.Tests` 446/446 通过。
  - `Composition.Tests` 1845/1845 通过；`Host.Tests` 1598/1598 通过。
  - `Agents.Tests` 856/856 通过；`Brain.Other.Tests` 868/868 通过（含 `ReviewInstructionsTests`）。
  - `McpToolDispatch.Tests` 573/573 通过。
  - `Hands.Shell.Tests` 555/555 通过；`Hands.ToolHandlers.Tests` 866/866 通过。
  - `Guard.Config.Tests` 1573/1573 通过；`Guard.Security.Tests` 1575 通过、2 跳过（1577）。
  - `Hub.Tests` 66/66 通过；`Bridge.Tests` 639/639 通过。
  - `Integration.Tests`（IsolatedTestHost / GitToolCoverage / McpConnectCoverage / McpToolSmoke / McpToolRegistrationValidation 过滤集）：20/20 通过。
- 门禁（脚本 `non_deliverables_tools/scripts/`，日志 `.xxx/logs/task408/`）：
  - `Verify-PrimitiveCatalog.py` 通过（值对象模板 20 个、登记表一致、基线 21 类 12795 处对账通过；基线与 `non_deliverables_tools/baselines/primitive-baseline.txt` 一致）。
  - `Verify-ConstClassification.py` 通过（400 项在册：compiletime=36 / local=14 / unreachable=3 / internal=347）。
  - `Verify-StyleGate.py` 0 项；`Verify-NullForgivingBudget.py` 通过（生产 0 处，测试无新增未登记）；`Verify-LineEndings.py`、`Verify-TaskNumbering.py`（401 份任务文档，TASK408 编号唯一）、`Verify-DocMetadata.py`（task 264 对账通过）、`Verify-NoWarnCentralized.py`、`Verify-BuildCoverage.py`、`Verify-GuiHostConfigIo.py`、`Verify-EnvCatalog.py` 全部通过。
  - `Gen-UserReferenceDocs.py --check`、`Sync-OrgReferenceDocs.py --check`、`Sync-CatalogDocs.py --check` 全部通过；`Verify-NoLockPrimitives.py`、`Verify-JccaRegulation.py` 通过。

## 6. 未验证路径与说明

- `GitCommandRunnerExtensions` / `IGitCommandRunner` 的路径参数已强类型化；`IGitHubCommandRunner` 独立重载、`IGitDiffProvider`、`IAgentWorktreeService` 对外服务契约、`PrBodyGenerator` 公共 helper 与各工具 handler 的 cwd 字符串仍保留 `string`，在调用 Git runner 的边界转换，避免扩大跨域公共契约变更面。
- `FileOperationConfig` 的 `[Range]` 特性已移除，范围约束由 `ServiceRegistration.ValidateFileOperationConfig` 单独承担（与注册时 Options 校验一致）；配置字符串绑定由新增 `ByteSizeTypeConverter` 覆盖，未改变 JSON 裸数字线上格式。
- `AgentHubServer` / `BridgeServer` 端口构造参数改为可空 `PortNumber? = null` 以保留默认端口；测试中不再用非法端口 0，`UpdateServer` 的 `null` 自动分配语义保持不变。
- `SemanticVersion`、`LineNumber`/`LineOffset`/`LineRange`、`MimeType` 本批复核后不迁，剩余落点均为协议/清单/公共契约边界或 `LineRange` 冻结项；B3 P2 仍按 TASK396 §21.4 暂缓，不新建类型。
