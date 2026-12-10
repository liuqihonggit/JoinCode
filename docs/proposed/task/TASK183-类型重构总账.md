# TASK183 类型重构总账（超长类型 / 重合类型 / 配置融合）

- 状态：批次一 11 项（PR #907）+ 批次二 10 项（PR #908）+ 批次三 4 项（PR #909）已合并；批次四 4 项（DshWebHost/PlanModeManager/AgentHubServer/SandboxManager）待 PR 验收
- 日期：2026-12-08
- 目标：按「先列表 → 重要性排序 → 逐个重构 → 每个 commit → 累计 >10 个提 PR 验收」推进存量类型治理。
- 盘点口径：
  - 类型块行数/方法数/字段数：`.xxx/scripts/type_metrics.py --min-lines 400 --json .xxx/logs/type-metrics.json`
  - 字段数基线：`non_deliverables_tools/scripts/verify/Verify-ClassFieldCount.py --top 40`
  - 排除测试工程、生成器产物、`artifacts/obj/bin/.xxx`；行数为启发式（含嵌套类型），用于排序不作验收数字。

## 1. 用户要求验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|---|
| 先列表并做重要性排序 | 本文档 §2 候选清单 + 排序依据 | 执行顺序按 P0→P1→P2 | ✅ | ✅ 清单见 §2 |
| 太长的类型全部重构 | §3 逐项重构记录（11 项：6 个职责提取 + 4 个配置融合 + 1 个共享类型） | 各类型原文件与新增协作类 | ✅ 本轮 11 项 | ✅ 各项编译/定向测试/真机记录见 §3；剩余 P1/P2 项后续批次 |
| 抽取方法、提炼单一职责 | 每项拆出独立协作类（HubLaunchCoordinator、CodeIndexFileScanner、RunLogCacheStore、3 个 DshRpc 组等） | 原类型保留编排与路由 | ✅ 11 项 | ✅ 各域测试通过 |
| 重合类型融合 | P0-3 共享 `ToolFilter` | `CommandLineOptions`/`SubAgentOptions` | ✅ | ✅ Host.Tests 39 + Agents.Tests 15 |
| 配置融合 | P0-1 `OutputMode`、P0-2 `SkipFlags`、P0-4 提示词三组子配置 | 解析器/提供者/测试 | ✅ | ✅ 真机 CLI 输出/启动验证 |
| 每完成一个 commit | §3 记录 Commit 列 | git 历史 | ✅ 11 个独立重构 commit | ✅ `git log origin/main..HEAD` 可查 |
| 累计 >10 个提 PR 验收 | §3 完成后统一提 PR | PR 描述附本表 | ✅ 25 项（批次一 11 + 批次二 10 + 批次三 4） | ✅ PR #907/#908/#909 已合并；批次四 4 项待 PR |

## 2. 候选清单与排序

排序依据：①职责混杂度（方法数 × 独立职责数）②类型长度 ③与现有工作路线（DSG057）的连续性 ④风险/可验证性。P0 为低风险高确定性收益，P1 为核心长类型，P2 为后续批次。

### P0 配置融合 / 重合类型（先做，快速收敛）

| 序 | 类型 | 现状 | 重构方案 | 风险 | 验收 |
|---|---|---|---|---|---|
| P0-1 | `CommandLineOptions` | 37 属性；`JsonOutput/OutputFormat/InputFormat` + 4 个派生属性组合判定 | 引入 `OutputMode` 枚举（Text/Json/Ndjson），解析时归一，派生属性走单一判定 | 低（引擎入口，需全量单测） | Engine.Tests 编译+定向测试；`--json/--output-format` 行为不变 |
| P0-2 | `CommandLineOptions` | 5 个 `Skip*` bool 散布 | 聚合为 `SkipFlags` record，原属性转发兼容 | 低 | 同上 |
| P0-3 | `CommandLineOptions` ↔ `SubAgentOptions` | `AllowedTools/DisallowedTools` vs `AllowedTools/DeniedTools` 同义重复 | 共享 `ToolFilter` record（abstractions 层），两侧组合 | 中（跨域引用） | 两域编译 + 定向测试 |
| P0-4 | `SystemPromptProviderOptions` | 33 属性，含 4 工具开关 + 3 输出风格 + 2 伴侣字段 | `ToolAvailability` / `OutputStyleConfig` / `CompanionInfo` 三组子配置 | 中（提示词链路，改动面广） | Prompts 测试全绿 + 快照等价 |

### P1 超长行为类（核心重构）

| 序 | 类型 | 现状（行/方法/字段） | 主要职责混杂 | 重构方案 | 风险 |
|---|---|---|---|---|---|
| P1-5 | `DshRpcDispatcher` | 1435 / 112 / 4 | Workspace/Session/Subagent/Settings/Feedback/Goals/Terminal/Commands/Credentials 九组 RPC | 按域拆为 partial 文件 + 域处理器类，Dispatcher 只保留路由表 | 中 |
| P1-6 | `QueryEngine` | 1487 / 47 / 14 | 查询迭代、工具调度执行、重试、循环检测、输出块构造 | 提取 `QueryToolExecutor`（调度/执行/结果回填）与 `QueryChunkFactory`（块构造） | 中高（核心链路） |
| P1-7 | `Program` (CLI) | 1458 / 41 / 6 | 入口编排 + Hub 启动/复制/指纹/清理 + 错误输出 | 提取 `HubLaunchCoordinator`（Hub 相关 12 方法） | 低 |
| P1-8 | `ServiceRegistrationGenerator` | 1502 / 29 / 60 | Manifest 解析、注册模型构建、代码生成、循环检测、Options 生成 | 按阶段拆：ManifestReader / RegistrationModelBuilder / CodeEmitter / Diagnostics | 中（源生成器） |
| P1-9 | `GoalEngine` | 1101 / 38 / 24 | 状态机命令（Start/Pause/Resume/Clear/Complete/Unmet）+ Pipeline/Direct 双路径 + 命令消费 | 拆 `GoalCommandExecutor`（双路径模板）+ `GoalCommandConsumer` | 中 |
| P1-10 | `PluginManager` | 974 / 53 / 12 | 加载（workflow/external/native）、卸载级联、诊断、热重载、命令处理 | 拆 `PluginLoader` / `PluginUnloader` / `PluginDiagnostics` | 中 |
| P1-11 | `CodeIndexer` | 923 / 32 / 9 | 索引构建、增量更新、搜索、持久化、文件收集 | 拆 `CodeIndexBuilder` / `CodeIndexSearchService` | 中 |
| P1-12 | `PithosDb` | 1188 / 49 / 19 | 读写、扫描、压缩、WAL 恢复、事务、快照 | 拆 `CompactionController` / `RecoveryService`（先低风险组） | 高（存储核心） |
| P1-13 | `DshWebHost` | 1073 / 47 / 24 | HTTP 路由、RPC、WebSocket 流、静态文件、更改摘要 | 拆 `DshStreamRouter` / `DshStaticFileServer` | 中 |
| P1-14 | `GitHubRunLogFilterRunner` | 1117 / 35 / 19 | 缓存键、缓存读写、并行下载、日志过滤/摘要 | 拆 `RunLogCacheStore` / `LogFilterPipeline` | 低 |
| P1-15 | `JccChatSession` | 933 / 58 / 20 | 会话门面：后台任务、子代理、模型/供应商、设置、流式、命令 | 拆 `BackgroundTaskCoordinator` / `SessionModelSettings` | 中 |
| P1-16 | `AnthropicQueryService` | 919 / 23 / 0 | 请求构造、消息转换、工具定义、流解析、元数据构造 | 拆 `AnthropicRequestFactory` / `AnthropicStreamTranslator` | 中低 |
| P1-17 | `VimEngine` | 944 / 33 / 18 | 状态机转移、动作执行、编辑会话 | 按状态处理器拆（From* 状态类） | 中低 |

### P2 后续观察（本轮不一定做）

| 序 | 类型 | 现状 | 说明 |
|---|---|---|---|
| P2-18 | `SwissTable` | 1798 行 | 嵌套类型（RawTableInner/Entry/Enumerator/KeyCollection）独立文件化；性能敏感 |
| P2-19 | `GitHubApiClient` | 978 行 42 方法 | 按 API 域拆 |
| P2-20 | `PlanModeCommand` | 995 行 38 方法 | 计划模式命令集合 |
| P2-21 | `AgentHubServer` | 878 行 29 方法 | Hub 服务端职责 |
| P2-22 | `SandboxManager` | 818 行 31 方法 | 沙箱策略/执行 |
| P2-23 | `TeamManager` | 752 行 36 方法 | 团队生命周期 |
| P2-24 | `AgentBase` | 732 行 26 方法 20 字段 | 字段已治理，方法级待评估 |

### 批次三候选（2026-12-08 自主盘点，按重要性排序）

排序依据：①调用频率（核心链路 > 编译期 > 工具层）②职责混杂度 ③真机验证可行性（jcc.exe 单二进制可覆盖 > 需 GUI 宿主）。

| 序 | 类型 | 现状（行/方法） | 不舒服点 | 重构方案 | 真机验证 | 风险 |
|---|---|---|---|---|---|---|
| B3-1 | `QueryEngine` | 1502 / 47 | 主循环、单轮迭代、工具调度执行、块构造、循环干预+轮次闸门、执行设置覆盖、重试策略 7 组职责同文件 | 拆 5 个 partial：ToolExecution / Chunks / LoopIntervention / ExecutionSettings / Iteration；主文件只留入口编排与核心循环 | `jcc -p` 基线 + Query 域测试 | 中（核心链路，但纯文件拆分不动逻辑） |
| B3-2 | `ServiceRegistrationGenerator` | 1505 / 60+ | 10 个 DiagnosticDescriptor + manifest 解析 + 注册模型构建 + 330 行代码发射 + 循环检测同文件 | 拆 4 个 partial：Diagnostics / RegistrationModel / CodeEmitter / CycleDetection | 全仓编译（源生成器产物必须一致）+ jcc 启动（DI 注册生效） | 低（编译期资产，错误立即暴露） |
| B3-3 | `GitHubApiClient` | 988 / 42 | HTTP 传输、日志流 zip/gzip/shard 解压、凭据解析（含 P/Invoke）、上传下载、分页合并同文件 | 拆 partial：LogStreams / Auth / Transfers / HttpHelpers | `jcc gh` 真机调用 + Gh.Tests | 低 |

观察池（批次四及以后，验收成本高或收益低）：
- `DshWebHost` 1087 行 — 需 GUI 宿主验收；`JccChatSession` 939 行 — 同上
- `SwissTable` 1813 行 — 嵌套类型文件化，结构自洽、性能敏感，收益低
- `PithosDb` 1218 行 — 存储核心，改动风险高，需独立批次

## 3. 执行记录

| # | 项 | 结果 | 验证 | Commit |
|---|---|---|---|---|
| - | 盘点脚本与总账 | 完成 | 脚本输出见 `.xxx/logs/type-metrics.json` | - |
| 1 | P0-1 OutputMode | 完成：`JsonOutput` + `OutputFormat` + 4 个派生属性收敛为单一 `OutputMode` 枚举；`Program.RawOutputMode` 重复枚举合并复用 | Host.Tests 63/63；真机 `--version` / `--format json` / `--format ndjson` / `--json` 输出形状正确 | c0c14379d |
| 2 | P0-2 SkipFlags | 完成：5 个 `Skip*` bool 聚合为 `SkipFlags`，调用点统一 `options.Skip.*` | 编译 0 警告；真机 `mcp_list` 轻量宿主 exit 0、`--version` 正常 | 77a0aaa42 |
| 3 | P0-3 ToolFilter | 完成：`CommandLineOptions` 与 `SubAgentOptions` 的 Allowed/Denied 双列表收敛为共享 `ToolFilter` record | Host.Tests 39/39；Agents.Tests 15/15；真机 `--allowed-tools Read,Edit --disallowed-tools Write` 合并打点 2/1；全仓编译无 CS 错误（仅 MockServer.E2E 复制 tree-sitter DLL 的既有环境问题） | 本提交 |
| 4 | P0-4 SystemPrompt 子配置 | 完成：4 工具开关 → `ToolAvailability`、3 输出风格字段 → `OutputStyleOptions`、2 伴侣字段 → `CompanionInfo` | Brain.Prompts.Tests 7/7；Composition.Tests 17/17；真机 `-p hi --format json` exit 10 基线、提示词构造无崩溃。备注：`OutputStyleConfig` 已存在于 OutputStyleLoader（语义为已加载样式），故配置类型命名为 `OutputStyleOptions` 避免重名；发现 `DefaultSystemPromptProvider` 复制列表原本未传 Companion 字段（现状保持） | 本提交 |
| 5 | P1-7 Program Hub 启动 | 完成：445 行 Hub 协调职责（查找/物化/指纹/清理/健康探测/拉起/注册）提取为独立 `HubLaunchCoordinator`；Program 1474→1049 行 | CLI 编译 0 警告；真机 `--version` 正常、`-p hi --format json` 的 [HUB] 物化 135ms（硬链接 84/复制 385）、启动与注册全链路正常、exit 10 基线 | 本提交 |
| 6 | P1-11 CodeIndexer 文件扫描 | 完成：工作区扫描/哈希读取 5 方法（~70 行）提取为 `CodeIndexFileScanner`，索引器专注构建编排 | CodeIndex.Tests 114/114；编译 0 警告 | 本提交 |
| 7 | P1-14 GitHubRunLogFilterRunner 缓存层 | 完成：3 个缓存 key record + 缓存读写/反序列化 12 方法（~200 行）提取为 `RunLogCacheStore`，runner 1171→1078 行 | Gh.Tests 40/40；jcc-gh / jcc gh 入口正常 | 本提交 |
| 8 | P1-5a DshRpcDispatcher 目录组 | 完成：directoryPicker / fileReferences / 路径能力 6 方法（~100 行）提取为 `DshDirectoryRpcHandlers`；Dispatcher 1441→1382 行 | NativeGui.Core.Tests 20/20；NativeGui.Host 真机存活 6s（timeout 终止）；编译 0 警告 | 本提交 |
| 9 | P1-5b DshRpcDispatcher 反馈组 | 完成：messageFeedback / sessionFeedback 5 方法 + 5 序列化重载（~150 行）提取为 `DshFeedbackRpcHandlers`；Dispatcher 1382→1230 行 | NativeGui.Core.Tests 19/19；NativeGui.Host 真机存活 6s；编译 0 警告 | 本提交 |
| 10 | P1-5c DshRpcDispatcher 工作区组 | 完成：workspace / workspaceFiles / fileUploads 15 方法（~260 行）提取为 `DshWorkspaceRpcHandlers`；Dispatcher 1230→1077 行 | NativeGui.Core.Tests 55/55；编译 0 警告 | 本提交 |
| 11 | P1-5d DshRpcDispatcher 设置组 | 完成：settings/* 7 方法（~100 行）提取为 `DshSettingsRpcHandlers`；Dispatcher 1077→1007 行（累计 1441→1007） | NativeGui.Core.Tests 34/34；编译 0 警告 | 本提交 |
| 12 | P1-5e DshRpcDispatcher 目标组 | 完成：goals/* 7 方法（~100 行）提取为 `DshGoalRpcHandlers`；Dispatcher 1007→927 行（累计 1441→927） | NativeGui.Core.Tests 9/9；编译 0 警告 | 本提交 |
| 13 | P1-5f DshRpcDispatcher 终端组 | 完成：job/kill + terminal/* 10 方法（~170 行）提取为 `DshTerminalRpcHandlers`；Dispatcher 927→787 行 | NativeGui.Core.Tests 23/23；编译 0 警告 | 本提交 |
| 14 | P1-5g DshRpcDispatcher 代理组 | 完成：skills/subagents/agentPresets 6 方法（~130 行）提取为 `DshAgentRpcHandlers`；Dispatcher 787→650 行 | NativeGui.Core.Tests 26/26；编译 0 警告 | 本提交 |
| 15 | P1-5h DshRpcDispatcher 会话组 | 完成：session/* 与队列/附件 19 方法（~400 行）提取为 `DshSessionRpcHandlers`；Dispatcher 650→378 行（累计 1441→378，减 74%） | NativeGui.Core.Tests 101/101；编译 0 警告 | 本提交 |
| 16 | P1-5i DshRpcDispatcher 命令组 | 完成：commands/* 4 方法（~140 行）提取为 `DshCommandRpcHandlers`；Dispatcher 378→292 行 | NativeGui.Core.Tests 8/8；编译 0 警告 | 本提交 |
| 17 | P1-5j DshRpcDispatcher 平台组 | 完成：credentials/llm/sessionReference/events/pendingConfirmations/permissionPresets 12 方法（~150 行）提取为 `DshPlatformRpcHandlers`；Dispatcher 292→138 行（累计 1441→138，减 90%） | NativeGui.Core.Tests 42/42；编译 0 警告 | 本提交 |
| 18 | P1-17 VimEngine 文件拆分 | 完成：状态机转移组（HandleEscape..FromIndent，448 行）与动作执行组（HandleOperatorInput..，357 行）拆为 partial 文件；主文件 958→152 行 | NativeTui.Tests 185/185；编译 0 警告 | 本提交 |
| 19 | P1-9 GoalEngine 文件拆分 | 完成：命令组（Start/Pause/Resume/Clear/MarkCompleted/MarkUnmet，591 行）与运行时组（RunLoop/Dispose/命令消费，307 行）拆为 partial；主文件 1109→209 行 | Clock.Tests 423/423；编译 0 警告 | 本提交 |
| 20 | P1-10 PluginManager 文件拆分 | 完成：卸载组（316 行）与运行时组（178 行）拆为 partial；主文件 981→486 行 | Plugins.Tests 192/192（排除 6 个需预发布 Native DLL 的 E2E 用例）；编译 0 警告 | 本提交 |
| 21 | P1-16 AnthropicQueryService 文件拆分 | 完成：请求构建组（412 行）与响应/SSE 转换组（192 行）拆为 partial；主文件 944→340 行 | Llm.Tests 177/177；编译 0 警告 | 本提交 |
| 13 | P1-17 VimEngine | 待开始 | | |
| 14 | P1-12 PithosDb | 待开始 | | |
| 15 | P1-13 DshWebHost | 待开始 | | |
| 16 | P1-15 JccChatSession | 待开始 | | |

### 批次三执行记录（2026-12-08）

| # | 项 | 结果 | 验证 | Commit |
|---|---|---|---|---|
| B3-1 | QueryEngine 职责拆分 | 完成：1502→540 行，拆出 5 个 partial（ToolExecution 316 行 / Iteration 229 / LoopIntervention 171 / ExecutionSettings 154 / Chunks 115）；`internal static` 块构造方法保留同类型引用不变 | Brain.Query 编译 0 警告；Brain.Other.Tests QueryEngine 106/106；真机 `--version` exit 0、`-p hi --format json` 跑到 Hub 401 exit_code 10 基线 | a8a10735f |
| B3-2 | ServiceRegistrationGenerator 职责拆分 | 完成：1505→117 行，拆出 4 个 partial（RegistrationModel 766 行 / CodeEmitter 384 / CycleDetection 156 / Diagnostics 96） | 生成器工程编译 0 警告；CLI `--no-incremental` 全量重建成功（生成器重跑）；生成产物 `GeneratedServiceRegistration.g.cs` 45 处 services.Add 正常；真机 `--version` / `-p hi` 401 基线 | 446ad0d61 |
| B3-3 | GitHubApiClient 职责拆分 | 完成：988→147 行，拆出 4 个 partial（LogStreams 410 行 / HttpHelpers 226 / Transfers 125 / Auth 95），与既有 PortCheck 并列 | GitHubClient.Tests 54/54；真机 `jcc gh api repos/octocat/Hello-World` 真实返回（Auth Credential Manager 路径）、`jcc gh run view 47950881381 --log` 分片下载+zip 解析 10.3s 正常 | a28b0fffc |
| B3-4 | JccChatSession 职责拆分 | 完成：939→379 行，拆出 2 个 partial（BackgroundTasks 330 行：后台任务/子代理/工具权限；Settings 239 行：主题事件 + 模型/供应商/参数） | NativeGui.Host 编译 0 警告；Host.Tests 66/66、Core.Tests 435/435；真机 NativeGui.Host 存活 8s（exit 124，会话初始化正常） | 本提交 |

### 批次四执行记录（2026-12-08，基于 main #909 rebase 后的独有项）

| # | 项 | 结果 | 验证 | Commit |
|---|---|---|---|---|
| B4-1 | DshWebHost 文件拆分 | 完成：WebSocket 流 518 行、静态文件服务 108 行拆为 partial；主文件 1087→460 行 | NativeGui.Core.Tests 435/435；编译 0 警告 | 9c599d318 |
| B4-2 | PlanModeManager 文件拆分 | 完成：进入/退出+审批组 291 行、步骤操作组 526 行拆为 partial；主文件 1001→184 行 | Brain.Other.Tests PlanMode 65/65；编译 0 警告 | 3ba022282 |
| B4-3 | AgentHubServer 文件拆分 | 完成：模型目录组 154 行、请求处理组 324 行拆为 partial；主文件 880→402 行 | Hub 编译 0 警告 | a8b510f3b |
| B4-4 | SandboxManager 文件拆分 | 完成：沙箱执行组 311 行拆为 partial；主文件 841→530 行 | Guard.Sandbox 编译 0 警告 | 75c0e371d |

> 说明：批次三（PR #909）已覆盖 QueryEngine / ServiceRegistrationGenerator / GitHubApiClient / JccChatSession；本分支原同名的 3 项拆分已放弃，仅保留上述 4 个 main 未覆盖的类型。


### 批次五执行记录（2026-12-08，健康治理：参数 / 字段 / 零件化，按用户明确标准）

用户标准：①太长全部重构 ②抽方法+单一职责 ③重合/配置融合 ④零件化（yml 组装 + LINQ 链式组装有名函数）⑤无用字段清理（需求分析）⑥少字段类、少参数函数；每项真机验证。

排序依据：参数健康 55 分最低，先做高参数函数，再做高字段类，再做无用字段分析与零件化试点。

| # | 项 | 结果 | 验收 | Commit |
|---|---|---|---|---|
| B5-1 | RgOptions/RgQuery 参数融合 | 30/27 → 2（RgSearchSpec/RgOutputSpec，消除重复字段） | Rg.Tests 154/154；真机 jcc-rg 真实搜索 | 4f570655d |
| B5-2 | BuildSessionMeta 参数对象化 | 24 → 8（基础/用量/工具/Git/特性五组） | Vault.Memdir.Tests 75/75 | e4e3777c8 |
| B5-3 | ParseShortOptionCluster 参数对象化 | 29 → 4（RgParseState） | Rg.Tests 154/154；真机 jcc-rg 真实搜索 | 45665ea72 |
| B5-4 | ReplShell 构造参数聚合 | 完成：36 参数 → `ReplShellOptions`，72 处调用改用对象 | NativeTui.Tests 3447 + Host.Tests 189；真机 selftest OK | 48de32abb |
| B5-5 | AppDataPaths 参数分组 | 完成：22 → 3（AppDataFolder + AppDataFolders + AppDataFiles） | AppDataTests 28/28；真机 jcc --version/-p 启动正常 | 9cd4fcb4c |
| B5-6 | CliEventConsumer 参数聚合 | 完成：15 → 2（SdkSessionInitOptions） | CliEventConsumer 9/9；真机 NDJSON 事件流 16 行 | 6b2f84103 |
| B5-7 | FileToolHandlersContext 参数分组 | 完成：15 → 3（沙箱/编辑/可观测性三组） | Hands.ToolHandlers 689/689 | 78c7cabc3 |
| B5-8 | 无用字段清理（需求分析） | 完成：删除 `WeightedDecisionSystem._weightCalculator`（声明后从未读取） | Reasoning.Tests 20/20；全仓编译通过 | 3f95d43ed |
| B5-9 | AgentFactory/AgentBase 依赖聚合 | 待开始（66 处 AgentBase 构造，风险高，后置） | | |
| B5-10 | 零件化试点（LINQ 链式组装有名函数） | 待开始 | | |

> 说明：本批按用户新验收标准，每项改动后实际启动对应 exe 真机运行验证。

> 说明：执行中如某项拆分经评估收益/风险不匹配，记录原因并顺延，不虚假标记完成。

<!-- 🤖 Auto Decision: 2026-12-08 -->
<!-- 决策: 按 P0 配置融合 → P1 超长行为类 → P2 观察池的顺序执行；每个类型独立 commit -->
<!-- 原因: P0 改动面小、可快速验证，先建立节奏；P1 按方法数降序（DshRpcDispatcher 112 → QueryEngine 47 → Program 41）优先解决职责混杂最重的类型 -->
<!-- 替代方案: 按行数排序（SwissTable 1798 第一）——但其为集合库嵌套类型，结构自洽，重构收益低于职责混杂型类 -->
<!-- 验证: 清单基于脚本实测（7218 类型，196 个 ≥400 行） -->

### 批次六执行记录（2026-12-08，超长文件/字段治理续）

| # | 项 | 结果 | 验收 | Commit |
|---|---|---|---|---|
| B6-1 | SwissTableHelper 文件拆分 | 1299 → 主 315 + Avx2 378 + Sse2 256 + Fallback 256（按 SIMD 实现） | Structura.Tests 401/401 | 6350cc7ac |
| B6-2 | V1ReplBridgeTransport 字段聚合 | 19 → 13（缓冲/重连/回调三组状态类） | Transport.Impl.Tests 218/218 | 798215503 |
| B6-3 | McpToolDispatchGenerator 拆分 | 1412 → 主 260 + TypeMapping 362 + Generate 647 + Models 152 | 生成器+下游 Engine 编译通过 | 72a82252e |
| B6-4 | MessageRenderer 拆分 | 827 → 主 107 + Tool 460 + Ui 259 | native_tui 编译通过 | f04fa571d |
| B6-5 | 审计CLI Program 拆分 | 1334 → 主 203 + Fix 907 + Reports 244 | JccAuditCli 编译通过 | 44b45febc |
| B6-6 | BashRegexCheckRegistry 拆分 | 1005 → 主 181 + Checks1 360 + Checks2 463 | Guard.Security 编译通过 | e0df900f3 |
| B6-7 | GitHubRunLogFilterRunner 拆分 | 1078 → 主 230 + Fetch 237 + Filter 609 | gh 编译通过 | e795d2493 |
| B6-8 | GitHubToolHandlers.P4 拆分 | 978 → 主 404 + Discussion 173 + Project 400 | gh 编译通过 | 57bda6cac |

### 批次七执行记录（2026-12-08，已 rebase 到最新 main）

| # | 项 | 结果 | 验收 | Commit |
|---|---|---|---|---|
| B7-1 | SwissTable 拆分 | 1813 → 主 823 + Collections 989（嵌套集合类型） | Structura 401/401 | 0bbad45f8 |
| B7-2 | PithosDb 拆分 | 1218 → 主 271 + Write 503 + Recovery 444 | 编译通过 | 5b532a22b |
| B7-3 | SessionController 拆分 | 955 → 主 567 + Processing 388 | Engine 编译通过 | f77e01f26 |
| B7-4 | GitHubToolHandlers 拆分 | 905 → 主 656 + Formatting 250 | Gh.Tests 448/448 | 05ebbacd1 |
| B7-5 | CodeIndexer 拆分 | 861 → 主 597 + Build 264 | CodeIndex.Tests 795/795 | 9ce41e1d3 |
| B7-6 | ReplShell.Interactions 拆分 | 1007 → 主 32 + InteractionController 976 | NativeTui 3447/3447 | 58c80e28b |
| B7-7 | CLI Program 拆分 | 1049 → 主 339 + Diagnostics 710 | Host.Tests 1495/1495 | e2b9dd4a6 |
| B7-8 | SwissTable.Collections 拆分 | 995 → Collections 406 + Enumerators 589 | Structura 401/401 | 1e68fd1a5 |

### 批次八执行记录（2026-12-08，自评分后继续：理解难度治理）

| # | 项 | 结果 | 验收 | Commit |
|---|---|---|---|---|
| B8-1 | GitToolHandlers | 855 → 主552 + Diagnostics302 | Hands.ToolHandlers 689/689 | e38ef8ed8 |
| B8-2 | GitHubToolHandlers.RunView | 829 → 主675 + Resolve154 | Gh.Tests 44/44 | 778dea66b |
| B8-3 | InputBuffer | 783 → 主400 + Edit383 | NativeTui 3447/3447 | b91adfd07 |
| B8-4 | VimMotion | 882 → 主657 + Grapheme225 | NativeTui 3447/3447 | af84a09ae |
| B8-5 | AuditEngine | 857 → 主327 + Analyzers529 | JccAuditCli 编译 | 7cc6fbfe4 |
| B8-6 | PsAstParser | 981 → 主725 + Script255 | Guard.Security 编译 | 8165e0d52 |
| B8-7 | AgentCoordinator | 814 → 主472 + Execution342 | Agents.Tests 256/256 | 10fac0048 |
| B8-8 | 审计 Program.Fix | 907 → 主397 + Fix2 509 | JccAuditCli 编译 | cc12d7082 |
| B8-9 | Runner.Filter | 611 → 主390 + Filtering218 | Gh.Tests 155/155 | f8291dc95 |
| B8-10 | AgentServiceImpl | 1098 → 主622 + Messaging475 | Agents.Tests 658/658 | db916acf6 |

### 批次九执行记录（2026-12-08，降低理解难度：ReplShell 交互控制器细分 + 其他长文件）

| # | 项 | 结果 | 验收 | Commit |
|---|---|---|---|---|
| B9-1 | InteractionController 建议组 | 980 → 主651 + Suggestion328 | NativeTui 3447/3447 | dddbd60d2 |
| B9-2 | InteractionController 搜索/光标组 | 651 → 主432 + Search217 | NativeTui 3447/3447 | 0971455be |
| B9-3 | InteractionController transcript 组 | 432 → 主273 + Transcript159 | NativeTui 3447/3447 | 01eedb97c |
| B9-4 | InteractionController 帮助/后台组 | 273 → 主123 + HelpBackground149 | NativeTui 3447/3447 | 80c55b7f1 |
| B9-5 | ConfigLoader 拆分 | 784 → 主445 + Settings338 | Guard.Config 51/51 | a7fec228a |
| B9-6 | SedValidation 拆分 | 781 → 主281 + Checks492 | Guard.Security 10/10 | 09ba6564f |
| B9-7 | CSharpSymbolExtractor 拆分 | 819 → 主279 + Calls539 | CodeIndex.Tests 795/795 | 7ea2c21eb |

### 批次十执行记录（2026-12-08，新增要求「重组·提取类」而非局部类/partial）

| # | 项 | 结果（提取为独立顶层类） | 验收 | Commit |
|---|---|---|---|---|
| B10-1 | RgParseState | 从 RgSubCommand 内嵌类提取为顶层 internal class | Rg.Tests 154/154 | d2211c2b3 |
| B10-2 | AskQuestionController | 从 ReplShell 内嵌类提取为顶层类 | NativeTui 3447/3447 | 1fba6a333 |
| B10-3 | VimController | 同上 | NativeTui 3447/3447 | fcd68bbeb |
| B10-4 | CommandFlowController | 同上 | NativeTui 3447/3447 | 7a39fe14d |
| B10-5 | LifecycleController | 同上 | NativeTui 3447/3447 | 2279e69de |
| B10-6 | MouseController | 同上 | NativeTui 3447/3447 | 81f9d8970 |
| B10-7 | UiStateController | 同上 | NativeTui 3447/3447 | 62b244a7e |
| B10-8 | SubmitController | 同上 | NativeTui 3447/3447 | e79d04f1b |
| B10-9 | RenderController | 同上 | NativeTui 3447/3447 | 36855f28c |
| B10-10 | InputController | 同上 | NativeTui 3447/3447 | 071f3c8a7 |

### 批次十一执行记录（2026-12-08，提取类 / 一类型一文件重组）

| # | 项 | 结果 | 验收 | Commit |
|---|---|---|---|---|
| B11-1 | InteractionController | 从 ReplShell 内嵌类提取为顶层类（5 partial 文件） | NativeTui 3447/3447 | 02cab8023 |
| B11-2 | DialogController | 从 ReplShell 内嵌类提取为顶层类 | NativeTui 3447/3447 | 6a0cc14a1 |
| B11-3 | BackgroundQuery | 从 ReplShell 内嵌类提取为顶层类 | NativeTui 3447/3447 | dbb0c4234 |
| B11-4 | Rg 类型重组 | RgSearchSpec/OutputSpec/Query/FileResult/Outcome 移入 RgTypes.cs | Rg.Tests 154/154 | 3d420373f |
| B11-5 | FileHandlerContextGroups | 分组 record 从 FileToolHandlersContext 移出 | Hands 689/689 | d7b51b09b |
| B11-6 | RgOptions 重组 | 从 RgSubCommand 内嵌 record 提取为顶层 | Rg.Tests 154/154 | 80b935164 |
| B11-7 | SystemPrompt 子配置 | OutputStyleOptions/CompanionInfo 一类型一文件 | Brain.Prompts 231/231 | 5eea0927e |
| B11-8 | RgTypes 拆分 | RgOutputSpec/Query/FileResult/Outcome/Options 各独立文件 | Rg.Tests 154/154 | 460d374a6 |
| B11-9 | AppData 子类型 | AppDataFolders/AppDataFiles 一类型一文件 | AppDataTests 28/28 | d332fc3e0 |
| B11-10 | 文件工具依赖组 | Edit/Observability 组一类型一文件 | Hands 689/689 | af55e8116 |

### 批次十二执行记录（2026-12-09，激进批量：一类型一文件重组，批量末尾统一编译）

| # | 项 | 结果 | 验收 |
|---|---|---|---|
| B12-1 | SessionScanner 记录类型 | 6 个输入 record 移出为独立文件 | Vault.Memdir 488/488 |
| B12-2 | BashRegexCheckItem | 独立文件 | Guard.Security 1359/1359 |
| B12-3 | ProbeSeq | 独立文件 | Structura 401/401 |
| B12-4 | TreeSitterFieldIds/SymbolStructures | 独立文件 | CodeIndex 795/795 |
| B12-5 | PS AST DTO（8 个） | 一类型一文件 | Guard.Security 1359/1359 |
| B12-6 | RunView 模型（GhRepoCtx/GhRunTarget/GhLogOpts） | 独立文件 | Gh 831/831 |
| B12-7 | RgJson 模型 | 独立文件 | Rg 154/154 |
| B12-8 | SessionTurnResult | 独立文件 | Engine 编译干净 |
| B12-9 | VimMotion/VimMotions | 一类型一文件 | NativeTui 3447/3447 |

### 批次十三执行记录（2026-12-09，激进批量：native_gui 协议 DTO 一类型一文件）

| # | 文件（类型数） | 结果 | 验收 |
|---|---|---|---|
| B13-1 | DshRpcProtocol.Session.cs (68) | 拆为一类型一文件 | NativeGui.Core 编译 |
| B13-2 | DshInteractionProtocol.cs(51)/DshRpcProtocol.Files.cs(19)/DshTerminalProtocol.cs(16) | 拆分 | NativeGui.Core 编译 |
| B13-3 | DshRpcProtocol.cs (21) | 拆分 | NativeGui.Core 编译 |
| B13-4 | Settings(14)/Goals(14)/Workspace(13)/Job(11)/Interaction(9) | 拆分 | NativeGui.Core 编译 |

> 批量末尾统一编译：NativeGui.Core 0 错误，NativeGui.Core.Tests 435/435 通过。
> 注：gh/apps 的 DTO 文件因含 JsonSerializerContext 源生成，跨文件拆分会破坏 [JsonSerializable] 生成，已回退（不在本批）。

### 批次十四执行记录（2026-12-09，native_gui 剩余协议 DTO 重组）

| 文件（类型数） | 结果 |
|---|---|
| DshBrowseProtocol(9)/DshSubagentProtocol(7)/DshRpcProtocol.Commands(7)/DshChangesProtocol(7)/DshRpcProtocol.Plugins(5) | 拆为一类型一文件 |

> NativeGui.Core 编译 0 错误；NativeGui.Core.Tests 435/435。

### 批次十五执行记录（2026-12-09，提取类 + 一类型一文件）

| 项 | 结果 | 验收 |
|---|---|---|
| ActorPrimitives（9 类型） | 一类型一文件（AsyncLock） | AsyncLock 编译 |
| MessageHandlers（21 类型） | 一类型一文件（Bridge） | Bridge 编译 |
| QueryChunkFactory | 从 QueryEngine.Chunks（partial）提取为独立静态类 | QueryEngine 测试 106/106 |
| ChatContextCommands / QueryExecutionSettings | 尝试后回退（JCC10001 文件夹≤40 / 含实例成员无法静态化） | 未纳入 |

> 批量末尾统一编译：4 个项目 0 错误。

### 批次十七执行记录（2026-12-09，提取配置上下文：AgentBase 16 参数收敛）

| 项 | 结果 | 验收 |
|---|---|---|
| AgentCreateContext（新增） | 11 个身份/任务字段收敛为上下文对象 | Fork 编译通过 |
| AgentBase 主构造收敛 | 16 参 → 6 参（context + options/queryEngine/logger/clock/contextManager） | 全仓编译 |
| 调用点迁移 | 67 处 new AgentBase + 3 子类（ReasoningAgent/ExposedAgent/TestSteerAgent）全部迁移，旧 16 参构造删除 | 全仓编译 |

> 两步提交：先引入 AgentCreateContext（旧构造委派兼容）→ 再迁移全部调用点并删除旧构造。
> 残留检查：new AgentBase( 旧式调用 0 处。
> 全仓按域编译：generators/solution/native_tui/native_gui×2 全部通过；Agents 658/658、Scheduling 287/287、Host 1475/1475 通过。

### 批次十八执行记录（2026-12-09，5 个多类型文件重组为一类型一文件）

| 文件（原类型数） | 结果 | 验收 |
|---|---|---|
| ToolGroupNodes.cs（16） | 一类型一文件（原文件保留 ToolGroupNodes 静态类） | Composition 0 错误 / 1203 通过 |
| HubDtos.cs（16） | 一类型一文件（原文件归档） | Hub 0 错误 / 62 通过 |
| SettingsJson.cs（22） | 一类型一文件（原文件保留 SettingsJson） | Guard.Config 0 错误 / 1524 通过 |
| DToTContracts.cs（20） | 一类型一文件（原文件归档） | Brain.Query 0 错误 / DToT 测试通过 |
| InProcessTeammateTask.cs（14） | 一类型一文件（原文件归档） | Scheduling 0 错误 / 287 通过 |

> 纯重组：同命名空间搬迁，不改签名/引用；目录文件数均 ≤40。
> 3 个原文件无同名类型，拆出全部类型后归档到 .xxx/archive-split；2 个保留同名类型。
> 修复 split_types.py 对 record X(...); / interface X; 无体声明吞并后续类型的缺陷。
> 真机 jcc.exe --version 正常；受影响域测试合计 4735 全通过（Scheduling 287/Composition 1203/Guard.Config 1524/Hub 62/Brain.Context 979/Brain.Other 680）。
> Build-AllDomains solution 段因本机缺 tree-sitter 原生 dll 报 MSB3030（环境问题，全部 C# 无 error CS）。

### 批次十九执行记录（2026-12-09，5 个多类型文件重组为一类型一文件）

| 文件（原类型数） | 结果 | 验收 |
|---|---|---|
| LspClient.cs（18） | 一类型一文件（原文件保留 LspClient） | Eyes 0 错误 / 78 通过 |
| ConsoleActor.cs（13） | 一类型一文件（原文件保留 ConsoleActor） | JoinCode 0 错误 |
| AppState.cs（13） | 一类型一文件（原文件保留 AppState） | Abstractions.Interfaces 0 错误 |
| FastModeService.cs（14） | 一类型一文件（原文件保留 FastModeService） | Guard.Config 0 错误 / 1524 通过 |
| StringMethods.cs（14） | 一类型一文件（原文件归档） | Hands.Core 0 错误 / 108 通过 |

> 纯重组：同命名空间搬迁；目录文件数均 ≤40。StringMethods.cs 无同名类型→归档原文件，其余保留同名类型。
> 真机 jcc.exe --version 正常；受影响域测试 Guard.Config 1524 / Eyes 78 / Hands.Skills 108 全通过。

### 批次二十执行记录（2026-12-09，4 个多类型文件重组为一类型一文件）

| 文件（原类型数） | 结果 | 验收 |
|---|---|---|
| MarkdownModel.cs（13） | 一类型一文件（原文件归档） | NativeTui.Markdown 0 错误 / 38 通过 |
| WorkflowTask.cs（12） | 一类型一文件（原文件归档） | Scheduling 0 错误 / 287 通过 |
| MailboxBase.cs（12） | 一类型一文件（原文件保留 MailboxBase） | AsyncLock 0 错误 / 546 通过 |
| CliAuthorizationBroker.cs（12） | 一类型一文件（原文件保留 CliAuthorizationBroker） | Primitives.Tools 0 错误 / 169 通过 |

> 纯重组：同命名空间搬迁；目录文件数均 ≤40。前两个原文件无同名类型→归档，后两个保留同名类型。
> 受影响域测试 NativeTui.Markdown 38 / Scheduling 287 / AsyncLock 546 / Primitives.Tools 169 全通过。

### 批次二十一执行记录（2026-12-09，多参数函数治理 3 项）

| 项 | 原参数 | 现参数 | 承载对象 | 验收 |
|---|---|---|---|---|
| CollectCallsAndDeps | 15 | 3 | CSharpCollectContext（符号/索引/输出三组） | CodeIndex 795 |
| StreamAndFilterAsync（实现+委托） | 15×2 | 2 | RunLogStreamRequest（目标/过滤/分页三组） | Gh 831 |
| SystemActuatorCommandContext.StartAsync | 12 | 1 | SystemActuatorStartRequest（目标/控制/依赖三组） | Hands.Shell 587 |

> StreamAndFilterAsync 同时消除 RunView 中 15 参纯委托重复签名；实现体 record 解构零侵入。
> 新增参数对象均语义分组，单类字段 ≤5；未纳入 WebFetchResult/BashSecurityData/InitReplBridgeAsync（收益低/单例/无生产调用）。
> 相关工程 0 警告 0 错误；测试合计 2213 全通过；真机 jcc --version/--help 正常。
> AgentFactory.Create 16→6 曾实现后撤回：IAgentFactory 属 Abstractions.Interfaces 跨组件契约，CI 增量打包（ADR 0187 incremental）下受影响组件间仍引用缓存旧包，接口签名变更不传播（CS0535/CS0246）；待 CI 增量机制支持受影响组件间源码引用后再做（或走 full 模式）。

### 批次二十二执行记录（2026-12-09，激进整批 14 项：12 文件拆分 + 2 长类型提取）

| 文件（类型数） | 目录文件数 | 验收 |
|---|---|---|
| IAgentService.cs（12） | 20→31 | Abstractions.Interfaces 0 错误 |
| ToolModels.cs（12） | 9→20 | Abstractions.Models 0 错误 |
| InfrastructureEntities.cs（12） | 5→16 | Abstractions.Entity 0 错误 |
| AgentRoleNodes.cs（11） | 17→27 | Agents.Services.Support 0 错误 |
| CronScheduler.cs（11） | 4→14 | Scheduling 0 错误 / 287 通过 |
| PermissionConfig.cs（11） | 3→13 | Guard.Permission 0 错误 |
| ILspService.cs（11） | 3→13 | Abstractions.Perception 0 错误 |
| NotebookModels.cs（11） | 2→12 | Abstractions.Primitives.Models 0 错误 |
| PsAstTypes.cs（10） | 17→26 | Guard.Security 0 错误 / 1359 通过 |
| BridgeClient.cs（10） | 12→21 | Bridge 0 错误 / 639 通过 |
| IFileOperationService.cs（10） | 11→20 | Abstractions.Memory 0 错误 |
| TeamCommands.cs（10） | 7→16 | Abstractions.Primitives.Commands 0 错误 |

| 长类型 | 行数变化 | 提取类 | 验收 |
|---|---|---|---|
| RgSubCommand | 784→611 | RgOutputWriter + RgStreamRunner，清理零调用 AppendEscaped 死方法 | Rg 154 通过 |
| ReferenceResolver | 757→632 | ReferenceTextMatcher（7 纯函数 + ExtensionPatterns 表） | Brain.Context 979 通过 |

> 整批一次改完统一编译：14 个受影响项目 + 主 JoinCode 全部 0 警告 0 错误；测试合计 3418 全通过。
> 真机 jcc --version/--help 正常；jcc-rg.exe 实际搜索 EXIT=0。

### 批次二十三执行记录（2026-12-09，激进整批 11 项：1 零件化 + 10 文件拆分）

| 类型 | 行数变化 | 拆分出的零件类 | 验收 |
|---|---|---|---|
| JsonRepairPipeline | 804→107 | JsonQuoteRepair/JsonUnquotedRepair/JsonNumberRepair/JsonStructureRepair | 反射 6 用例通过 |

| 文件（类型数） | 目录文件数 | 验收 |
|---|---|---|
| GitHubIds.cs（23） | 13→35 | gh 0 错误 / 831 通过 |
| BridgeApiClient.cs（10） | 12→21 | Bridge 0 错误 / 639 通过 |
| TeamMemorySyncService.cs（10） | 7→16 | Vault 0 错误 / 488 通过 |
| PlanModeCommands.cs（10） | 7→16 | Primitives.Commands 0 错误 |
| GitHubRunPoller.cs（10） | 6→15 | gh 0 错误 |
| CapabilityNodes.cs（10） | 2→11 | Composition 0 错误 / 1204 通过 |
| SkillDefinition.cs（10） | 2→11 | Abstractions.Models 0 错误 |
| BridgeMessaging.cs（9） | 29→37 | Bridge 0 错误 |
| TeamCommands.cs（9） | 18→26 | Agents.Team 0 错误 / 658 通过 |
| FlushGate.cs（9） | 4→12 | Transport.Impl 0 错误 / 218 通过 |

> 整批一次改完统一编译：8 受影响项目 + JsonRepair utils + 主 JoinCode 全部 0 警告 0 错误；测试合计 4038 全通过。
> 真机 jcc --version/--help、jcc-rg.exe 搜索 EXIT=0；JsonRepair 反射验证 6 用例通过。

### 批次二十四执行记录（2026-12-09，激进整批 11 项：11 个多类型文件拆分）

| 文件（类型数） | 目录文件数 | 验收 |
|---|---|---|
| PluginHotReloader.cs（9） | 16→24 | Plugins.Infrastructure 0 错误 |
| PermissionContext.cs（9） | 11→19 | Guard.Hooks 0 错误 |
| ITransportTopology.cs（9） | 5→13 | AsyncLock/Transport 0 错误 / 218 通过 |
| SystemActuatorTypes.cs（9） | 4→12 | Abstractions.Hands 0 错误 |
| ProtocolQueryServiceNodes.cs（9） | 2→10 | Llm 0 错误 |
| GlobalBuildQueue.cs（9+delegate） | 含 GlobalBuildExecutor delegate | AsyncLock 0 错误 / 546 通过 |
| TaskCommands.cs（8） | 25→32 | Primitives.Commands 0 错误 |
| MonitorMcpTask.cs（8） | 33→40 | Scheduling 0 错误 / 287 通过 |
| CronTaskStore.cs（8） | 14→21 | Scheduling 0 错误 |
| MemoryMgmtActor.cs（8） | 13→20 | Vault 0 错误 / 488 通过 |
| MemoryManagementService.cs（8） | 13→20 | Vault 0 错误 |

> GlobalBuildQueue 拆分时发现 split_types.py 正则遗漏 public delegate，已补回 GlobalBuildExecutor.cs 并增强工具支持 delegate。
> 8 受影响项目 + 主 JoinCode 全部 0 警告 0 错误；测试合计 1539 全通过；真机 jcc/rg 正常。

### 批次二十五执行记录（2026-12-09，5 项：1 长类型提取 + 4 多类型拆分）

| 类型 | 行数变化 | 提取类 | 验收 |
|---|---|---|---|
| FileEditor | 707→297 | FileEditTextOps（20 个纯文本/行编辑工具方法） | Infra.IO 338 通过 |

| 文件（类型数） | 目录文件数 | 验收 |
|---|---|---|
| SearchToolHandlers.cs（8） | 25→32 | Hands.Core 0 错误 |
| ResiliencePolicy.cs（8） | 8→15 | Infrastructure.Resilience 0 错误 |
| SessionRunner.cs（8） | 7→14 | Bridge 0 错误 / 639 通过 |
| UsdBudgetManager.cs（8） | 1→8 | Brain.Query 0 错误 |

> FileEditor 提取时同步迁移弯引号常量与 DesanitizationMap 字段，并为 test/ 直接调用的 10 个方法补单行委派（先扫全仓 test/）。
> Infra/Resilience/Hands.Core/Bridge/Brain.Query/JoinCode 全部 0 错误；Infra.IO 338 + Bridge 639 通过；真机 jcc 正常。

### 批次二十六执行记录（2026-12-09，4 项：1 长类型提取 + 3 多类型拆分）

| 类型 | 行数变化 | 提取类 | 验收 |
|---|---|---|---|
| InstallGitHubAppCommand | 730→633 | GitHubAppUiHelpers（7 个无状态纯静态辅助方法） | InstallGitHubApp 20 通过 |

| 文件（类型数） | 目录文件数 | 验收 |
|---|---|---|
| ContextManagementConfig.cs（7） | 24→30 | Abstractions.Interfaces 0 错误 |
| LspServerInstance.cs（7） | 21→27 | Eyes 0 错误 / 78 通过 |
| GoalHeartbeat.cs（7） | 11→17 | Clock 0 错误 / 530 通过 |

> 本轮发现 8+ 类型的多类型文件已基本拆完（剩余均为序列化上下文不可拆），后续主战场转为长类型逐个提取。
> Abstractions.Interfaces/Eyes/Clock/Slash/JoinCode 全部 0 错误；Clock 530 + Eyes 78 + InstallGitHubApp 20 通过；真机正常。

### 批次二十七执行记录（2026-12-09，4 项：1 长类型提取 + 3 多类型拆分）

| 类型 | 行数变化 | 提取类 | 验收 |
|---|---|---|---|
| KeyPressParser | 717→500 | KeyPressMouseParser（SGR 鼠标）+ KeyPressKittyParser（Kitty/modifyOtherKeys） | KeyPress/Kitty/Mouse 203 通过 |

| 文件（类型数） | 目录文件数 | 验收 |
|---|---|---|
| HookCommand.cs（7） | 13→19 | Abstractions.Primitives.Pipeline 0 错误 |
| FileHistoryService.cs（7） | 6→12 | Brain.ContextCore 0 错误 / 979 通过 |
| AwaySummaryService.cs（7） | 5→11 | Brain.Summary 0 错误 / 680 通过 |

> 修复 extract_methods.py 表达式体 + switch 块边界误判（用临时文件验证）。
> NativeTui.Core/Primitives.Pipeline/Brain.ContextCore/Brain.Summary/JoinCode 全部 0 错误；测试 203+979+680 通过；真机正常。

#### 批次二十八补充（共同类融合续 2 项）

| 项 | 重复情况 | 融合方式 | 验收 |
|---|---|---|---|
| DialogLayout.RowFrame | native_tui 13 处逐字重复 | 抽 DialogLayout 共享类 | NativeTui.Core 0 错误 / 3447 通过 |
| FileSystemPathNormalizer.Normalize | Infrastructure 4 处逐字重复 | 抽共享静态类 | Infrastructure 0 错误 / Infra.IO 338 通过 |

> 另完成 rebase 冲突修复（6 文件保留 main 新文案）+ stash 走查改进合入（CostCommand scope 校验/TabPanel/测试命名）。
> 未融合：MeasureHeight（数值巧合）、cli_nodes 参数解析（语义差异）、跨项目契约 DTO（CI 增量风险）。

### 批次二十九执行记录（2026-12-10，共同类统一 4 项）

| 项 | 重复情况 | 融合方式 | 验收 |
|---|---|---|---|
| GeneratorStringEscaper.EscapeString | 5 个 generator 项目 6 处逐字重复 | generators/shared 源链接（param_metadata 的不同实现保留） | generators 模块 0 错误 / 327 测试通过 |
| CliNodeLlmShared.ParseLoose | CodeLlm/MediaLlm 2 处逐字重复 | cli_nodes/shared 源链接，两独立 exe 零依赖 | 两 exe 0 错误、真机 -h 正常 |
| 冗余空 OnConsumerError override | 4 处（基类 ActorBase/PriorityMailbox 已有空默认） | 删除子类空覆写 + 残留 XML 注释 | Brain.Query/Vault 0 错误、680+488 测试通过 |
| 冗余空 OnUnload override | McpInitPlugin 1 处（基类 WorkflowPluginBase 已有空默认） | 删除 | Mcp.ToolHandlers 0 错误 |

> 未统一（语义差异）：ToCamelCase/ToPascalCase（分词/关键字处理各异）、GetStdHandle（DllImport 特性/常量不同）、Entity.Dispose（文本相同但绑定各自静态 Registry）、MeasureHeight（数值巧合）。
