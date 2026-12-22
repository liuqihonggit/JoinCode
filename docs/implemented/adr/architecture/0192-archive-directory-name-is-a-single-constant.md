# ADR 0192 — 归档目录名固定为 `.xxx`，只保留一处常量

> 根因：「删除不真删，移动到同级归档目录」是这个项目的安全规则，但归档目录的名字被当成常量散落在 15 处：guard 的拒绝/确认文案（DeletionRiskHandlerBase、DangerousCommandProtectionMiddleware、PathCaseSensitiveGuard、ShellBackupHintMiddleware）、plan 归档（PlanFileStore）、facet 缓存清理（FacetCacheService）、子代理输出落盘（SubAgentOutputTruncator…
> 触发条件：涉及「归档目录名固定为 .xxx，只保留一处常量」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-07 落地：单一常量 + 15 处消费方收敛，验收见 §5）
- 日期：2026-12-07
- 关联：[0008](0008-archive-to-xxx-not-delete.md)（归档而非删除的原始约定）· [0191](../engineering_ci_test/0191-e2e-shard-split-is-at-its-floor.md)（本轮 CI 收口）
- 前置：`modules/abstractions/abstractions_primitives_tools/src/constants/TrashDirectoryCatalog.cs`（2026-12-07 二次修正下沉，见 §2 D5）

## 1. 背景

「删除不真删，移动到同级归档目录」是这个项目的安全规则，但归档目录的**名字**被当成常量散落在 15 处：
guard 的拒绝/确认文案（`DeletionRiskHandlerBase`、`DangerousCommandProtectionMiddleware`、
`PathCaseSensitiveGuard`、`ShellBackupHintMiddleware`）、plan 归档（`PlanFileStore`）、
facet 缓存清理（`FacetCacheService`）、子代理输出落盘（`SubAgentOutputTruncator`、`SubAgentArchiveConfig`）、
gh 扩展移除（`GitHubToolHandlers.P4`）、搜索忽略集（`SearchCommands`）、审计排除集（`ExcludedDirectoryCatalog`）。

两个具体后果：

1. **旧名与新名并存**：`.x` 早被 `.xxx` 取代，但 `ExcludedDirectoryCatalog.CoreArray` 排的仍是 `.x`，
   真正的归档目录反而**没有**进核心排除集 —— 索引器、Markdown 遍历、热文件检测都会去扫一堆 `.del` 死文件。
   `AuditExcluded` 是靠额外补一个 `.xxx` 才盖住的，两套名字靠人工对齐。
2. **改名要全仓搜索**：想改名字没有任何单一落点。

旁证来自 E2E：`StreamingConcurrentToolE2ETests` 把归档目录写死成 `D:\JoinCode\.x\`，
而 `MockToolCallScript.ToolResult` 从头到尾没有被 mock 配置消费（`AppendMockTurn` 只序列化
`tool_name` + `arguments`）——该属性与 59 处赋值已在本轮删除——脚本里的 `Write` 是**真执行**的，
于是每跑一次本机全量 E2E，就在 D 盘凭空造出一棵 `D:\JoinCode\.x\` 目录树。

## 2. 决策

**D1：归档目录名固定为 `.xxx`，收敛到唯一常量 `TrashDirectoryCatalog.Name`。**

```csharp
public static class TrashDirectoryCatalog {
    public const string Name = ".xxx";               // 全仓唯一字面量
    public static string ResolveIn(string directory); // 同级归档子目录
    public static bool IsTrashSegment(ReadOnlySpan<char> s);
}
```

消费方只允许调这三个成员，禁止再写字符串。

**D2：不做用户可配置 —— 明确否决 `settings.json` 的 `trashDir` 方案。**

曾实现过「`current.trashDir` 配置 + 非法值回落 + 排除集动态重建」，评估后回退：

- 收益仅覆盖「想换目录名」这一低频诉求，代价是三层间接（配置项 → 静态可变状态 → 排除集重建）；
- 静态可变状态带来初始化顺序问题：`ExcludedDirectoryCatalog` 在配置装配前首次触碰就会锁死默认值，
  需要 `Configure` 回调重建兜底，并额外约束「所有入口必须先走 `ConfigLoader`」；
- 配置写错只会静默回落，用户看不出异常 —— 比固定名字更难排查。

结论：名字是代码约定，不是用户偏好。改名字就改 `Name` 一处，并同步 `.gitignore` 与文档。

**D3：排除集可以是编译期常量，不需要重建。**

名字固定后，`ExcludedDirectoryCatalog` 五个分层集合回到 `static readonly` 初始化。
核心集从「bin/obj/.git/.x」改为「bin/obj/.git/.xxx」，`AuditExcluded` 不再额外补 `.xxx`（4 + 4 = 8）。

**D4：E2E 脚本里的工具调用是真执行，路径必须落在 `%TEMP%`。**

`StreamingConcurrentToolE2ETests` 改用一次性临时 fixture（`Path.GetTempPath() + jcc_e2e_streaming_<guid>`），
`finally` 删除；并把「写入后内容应等于 test1/test2」补成断言 —— 落点错了当场红，而不是静默绿。

**D5：常量落在 `Abstractions.Primitives.Tools`（最低层契约），不是 Utils 的 constants 目录。**

首版把 `TrashDirectoryCatalog` 放在 `abstractions_primitives_utils/src/constants/directory/`，CI 直接红：

```
groups/search/GlobalUsings.cs(1,36): error CS0234: 命名空间 'JoinCode.Abstractions' 中不存在 'Constants'
```

`jcc-tool-search` 按 ADR 0157 v2 的依赖墙**只引用** `Abstractions.Primitives.Tools`（纯 DTO + YamlDotNet），
看不到 Utils；而它的 `WalkFiles` 必须跳过归档目录（否则 `search_text`/`grep` 会命中已删除文件的 `.del` 内容）。
三条路里选了下沉：

- 让 exe 自己再写一份 `.xxx` 字面量 → 违背 D1 的单一数据源，改名时静默落后；
- 给 exe 加 Utils 引用 → 破依赖墙（81 DLL/16 MB 的教训）；
- **常量下沉到两边都看得见的最低层** —— Utils 本就引用 Tools，其余 15 处消费方的 using 与行为一字不改。

代价已知并接受：`Abstractions.Primitives.Tools` 是 `AllowPack=true` 的对外契约包，仓库路径约定因此进入包 API。

## 3. 迁移范围

| 位置 | 原值 | 现取法 |
|---|---|---|
| `DeletionRiskHandlerBase` / `DirectoryDeletionRiskHandler` / `FileDeletionRiskHandler` | `const ".xxx"` | `TrashDirectoryCatalog.Name` |
| `DangerousCommandProtectionMiddleware`（3 处文案） | 内插字面量 | 同上 |
| `PathCaseSensitiveGuard` / `ShellBackupHintMiddleware` | 文案字面量 | 同上 |
| `PlanFileStore.GetDeletedPath` | `Path.Combine(dir, ".x", ...)` | `TrashDirectoryCatalog.ResolveIn(dir)` |
| `FacetCacheService.MoveToDeleted` | `Path.Combine(dir, ".x")` | 同上 |
| `SubAgentOutputTruncator` | `const ".xxx"` | `TrashDirectoryCatalog.Name` |
| `SubAgentArchiveConfig.Dir` | `.xxx/subagent` | 已删除（见 §7 D6）：归档根归 `TrashDirectoryCatalog`，叶子归常量 `subagent` |
| `GitHubToolHandlers.P4` | `~/.xxx` | `Path.Combine(profile, TrashDirectoryCatalog.Name)` |
| `SearchCommands` / `ctor_scanner` / `DToTProbes` / `CodeIndexOptions` | 忽略集字面量 | catalog（`ctor_scanner` 直接删掉该条，它只枚举 `*.cs`，`.del` 本来匹配不到） |
| `ExcludedDirectoryCatalog` | 核心集含 `.x` | 核心集含 `.xxx` |

唯一允许的副本：`ProjectStructureRule`（Roslyn 分析器，独立性约束连 `Abstractions.Primitives.Tools` 都引用不了，
只能留本地数组）—— 数组按 `SearchExcluded` 同步为 7 个，归档目录写 `.xxx`，注释里点名对账来源。
Robocopy 守卫测试里 `\.xxx\` 是**路径数据**（保留设备名用例），不是对名字的依赖，保留。

## 4. 影响与风险

- **行为变化**：旧 `.x` 目录不再被排除集识别。仓库里若残留 `.x` 目录，会被索引/遍历扫到 —— 这是把「排错名」
  修正为「排真名」的必然代价，`.x` 已是淘汰名。
- **改名成本**：改 `TrashDirectoryCatalog.Name` 一处 + `.gitignore` 一行，编译期即生效，无运行时状态。
- ~~`SubAgentArchiveConfig.Dir` 语义从「相对路径」退化为「叶子名」~~ → **已删除该字段（§7 D6）**：归档路径完全由
  `TrashDirectoryCatalog.Name` + 常量叶子 `subagent` 决定，配置里只留 `retentionDays`，且它现在有真实消费方。

## 5. 验收判据

- 全仓产品代码（`modules/**/*.cs`）除 `TrashDirectoryCatalog.Name` 外无 `.x` / `.xxx` 字面量。
- `dotnet build modules/apps/cli/JoinCode.csproj` 0 错误。
- **每个 cli 节点组 exe 单独编译通过**（`dotnet build modules/tools/cli_nodes/groups/<组>/jcc_tool_*.csproj`）——
  依赖墙下的工具 exe 看不到 Utils，主工程编译通过不代表它们通过（D5 的教训）。
- `Abs.Core.Tests` 全绿（`TrashDirectoryCatalogTests` 覆盖常量值/纯目录名/ResolveIn/IsTrashSegment/与排除集一致）。
- `CodeIndex.Tests`、`Guard.Config.Tests`、`Guard.Security.Tests` 全绿。
- `StreamingConcurrentToolE2ETests` 2 通过，运行后 `D:\JoinCode` 不存在、`%TEMP%/jcc_e2e_streaming_*` 为空。

## 6. 落地记录（2026-12-07）

| 项 | 内容 |
|---|---|
| 新增 | `TrashDirectoryCatalog`（唯一常量 + 解析 + 段匹配） |
| 排除集 | `ExcludedDirectoryCatalog` 五集合回到 `static readonly`；核心集换 `.xxx`，`AuditExcluded` 9 → 8 |
| 配置 | 无。明确不提供 `trashDir` 配置项 |
| 消费方 | 上述 15 处改读 catalog；7 个模块的 `GlobalUsings` 补 `JoinCode.Abstractions.Constants` |
| 测试 | `TrashDirectoryCatalogTests` 按常量语义重写；`ExcludedDirectoryCatalogTests` 与 code_index 两处测试改按 `Name` 构造；`McpToolSmokeTests` 断言改用 `Name` |
| E2E | `StreamingConcurrentToolE2ETests` 改临时 fixture + 落盘内容断言 |
| 顺带清理 | 删除 `MockToolCallScript.ToolResult`（0 消费）与 59 处赋值；删除 `test/mock/open_ai.mock_server/` 下 7 个零引用、未进 csproj `Content` 的配置 json |
| 二次修正（D5） | `TrashDirectoryCatalog.cs` 从 `abstractions_primitives_utils/src/constants/directory/` 迁到 `abstractions_primitives_tools/src/constants/`；search 组 exe 不再需要 Utils |
| 残留 `.x` 收口 | `ProjectStructureRule` 本地副本与两条 `HelpLinkUri` 文案改 `.xxx`；`inject_migration/Program.cs` 扫描过滤改 `\.xxx\`；`cli/GlobalUsings.cs` 过时注释改 `.xxx/`；`mockserver_dirty_tools_multi.json` 10 处路径改 `.xxx` |
| 二轮清扫（注释/脚本/文档） | 代码注释：`MarkdownWalker` / `HotFileDetector` / `SessionInitStep` / `FileWatcherIntegration` / `IncrementalUpdater` / `CodeIndexer` / `CodeIndexExcludedDirCatalog` / `IncrementalUpdaterTests`；脚本排除集：`check-remaining.ps1` / `rename-dpsk*.ps1` / `inject_migration`；文档：`CLI2CLI_PIPE_TESTING.md`、`TASK031`、`TASK081`（ve 组 25 → 现存 16） |
| 死数据清理 | 删 `mock_server.core/configs/` 三个零引用 fixture（`dirty_tools` / `dirty_tools_multi` / `test`，目录随之消失）；`anthropic`/`deep_seek`/`responses` 三个 provider mock 的 `read` 载荷从 `D:\JoinCode\README.md` 改相对 `README.md`（原来只有作者本机可读，CI 与开发机行为不一致） |
| 保留（有意） | `TrashDirectoryCatalogTests` 里 `IsTrashSegment(".x").Should().BeFalse()` 是「旧名已淘汰」的回归钉子；历史文档（`docs/implemented/`、ADR 0079/0173）引用已删文件的叙述按原样保留，属当时事实 |

<!-- 🤖 Auto Decision: 2026-12-07 -->
<!-- 决策: 归档目录名固定 .xxx，只在 TrashDirectoryCatalog.Name 保留一处字面量，不做 settings 配置 -->
<!-- 原因: 15 处散落字面量导致旧名 .x 与新名 .xxx 并存、排除集排错目录；配置方案的间接层与静态状态收益不抵成本 -->
<!-- 替代方案: settings current.trashDir 可配置（不采用——静态可变状态＋初始化顺序＋静默回落，排查成本高于收益） -->
<!-- 验证: CLI 编译 0 错误；Abs.Core / CodeIndex / Guard.Config / Guard.Security 全绿；E2E 2 通过且不再造目录 ✅ -->

## 7. D6 落地记录 — 归档保留期接线（2026-12-07）

起因：`SubAgentConfig.Archive` 两个字段全仓零读取。排查中出现过一次**误判并已纠正**，记在此避免后人重踩：

- **误判**：只 grep `modules/**/*.cs` 就得出「`SubAgentOutputTruncator` 未注册 DI、L0-L3 在生产是关的」。
  实际服务注册代码生成在 `artifacts/obj/Composition/Debug/net10.0/generated/McpToolDispatch.Generator/.../GeneratedServiceRegistration.g.cs`，
  其中 `service/SubAgentOutputTruncator`、`service/SubAgentSummaryGenerator` 都在（源头是 `resources/composition/services/agents.yaml` 第 204-207 行）。
  结论：L0/L2/L3 一直是生效的。**查 DI 注册不要只扫 `modules/`。**
- 真缺口只有一处：`SubAgentConfig` 不是 DI 零件 → `BuiltInAgentToolHandlers` 的 `subAgentConfig` 参数恒为 `null`，
  于是 `archive.retentionDays` 永远没有读者，`.xxx/subagent/` 里的落盘文件永久累积。

| 项 | 处理 |
|---|---|
| `SubAgentArchiveConfig.Dir` | **删除**。归档根由 `TrashDirectoryCatalog.Name`、叶子由 `SubAgentOutputTruncator.ArchiveLeaf = "subagent"` 决定 —— 与 D1「名字不许配」一致，不留第二个真相源 |
| `SubAgentArchiveConfig.RetentionDays` | **保留并接线**。`SubAgentOutputTruncator` 落盘后 `PruneExpiredArchives()` 删掉超期文件；`0` = 永久保留 |
| `SubAgentOutputTruncator` 构造 | 新增**必需** `WorkflowConfig` 参数。可选参数会被 DI 容器静默填 `null`（实测 .NET 10 的 `CallSiteFactory` 与 `ActivatorUtilities` 都如此），必需参数才能让「配置没送到」当场炸 |
| `BuiltInAgentToolHandlers` | 新增可选 `WorkflowConfig` 参数，`subAgentConfig ?? workflowConfig.SubAgent` —— 输出预算不再只用硬编码默认值 |
| 清理边界 | 只删本类命名的文件（`{agentId}_{yyyyMMddHHmmssfff}.md`）。`archiveDir` 可被指向别处，绝不按扩展名误删别人的 `.md`；清理异常只记 debug，不影响本次落盘 |

验证：

- `Agents.Tests` 16 通过（新增 2：超期清理只删自家旧文件、`retentionDays=0` 不清理）
- `Sync.Integration.Tests` 新增 `AddWorkflowServices_ShouldRegisterSubAgentOutputPipeline`：真实容器解析截断器
  （必需参数在位即可证明配置送达）+ `WorkflowConfig` 可解析

## 8. D8 落地记录 — 补上 subAgent 配置入口 + 归档清理判定（2026-12-07）

D7 接线后核查发现：`WorkflowConfig.SubAgent` 全仓没有任何赋值点，`SettingsMapper` 不映射它，
`SettingsJson` 也没有对应字段。也就是说 `retentionDays` / 输出预算一直是编译期默认值 ——
不是「用户改了不生效」，而是**用户根本没有地方改**。

| 项 | 处理 |
|---|---|
| `SettingsJson.Current.SubAgent` | 新增 `current.subAgent`，随 `subagent.yml` 一起落盘、合并 |
| 映射 | `SettingsMapper.ApplySubAgentSettings` **逐字段回落**，不做整体替换 |
| 反序列化陷阱 | 源生成的 JSON 对 record 走**参数化构造**，缺失属性填 `null`/`0`。直接把 `SubAgentConfig` 当 settings DTO，会在只配 `archive.retentionDays` 时把 `summary`、预算一起打成 `null`（实测表现为 `plan_agent` NRE）。因此另设 `SubAgentSettings` / `SubAgentSummarySettings` / `SubAgentArchiveSettings` 三个全可空 DTO |
| 清理判定 | 从文件 `mtime` 改为**文件名里的归档时间戳**。备份/同步/检出会重写 mtime，按 mtime 判定会让老归档永远不过期；文件名里的时间戳是本类写入时钉死的 |
| e2e | 新增 `AgentToolCoverageTests.SubAgentOversizedOutput_ShouldArchiveAndPruneExpired`：真实 `jcc.exe` 进程 + settings 把预算压到 1 token、关掉 L2，断言 `.xxx/subagent/` 有新落盘、预置的超期归档被删 |

验证：

- `Guard.Config.Tests` 1504 全绿（新增 2：子代理配置映射、未配置时取默认值）
- `Agents.Tests` 658 全绿
- `MockServer.E2E.Tests` / `AgentToolCoverageTests` 5 全绿（含新增落盘+清理用例）
- 真实 exe 冒烟：`jcc.exe mcp_call list_agents {}` 正常返回 9 个内置 agent
  （激活 `BuiltInAgentToolHandlers` 必解析带必需 `WorkflowConfig` 的截断器）
