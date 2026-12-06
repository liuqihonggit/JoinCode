# ADR 0192 — 归档目录名是用户偏好，不是代码字面量

- 状态：accepted（2026-12-07 落地：单一数据源 + 15 处消费方收敛 + settings 覆盖，验收见 §5）
- 日期：2026-12-07
- 关联：[0008](../../implemented/adr/architecture/0008-archive-to-xxx-not-delete.md)（归档而非删除的原始约定）· [0191](engineering_ci_test/0191-e2e-shard-split-is-at-its-floor.md)（本轮 CI 收口）
- 前置：`modules/abstractions/abstractions_primitives_utils/src/constants/directory/TrashDirectoryCatalog.cs`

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
2. **改名要全仓搜索**：用户想换个归档目录名（比如与既有仓库的 `.trash` 对齐），没有任何配置入口。

更严重的一个旁证来自 E2E：`StreamingConcurrentToolE2ETests` 把归档目录写死成 `D:\JoinCode\.x\`，
而 `MockToolCallScript.ToolResult` 从头到尾没有被 mock 配置消费（`AppendMockTurn` 只序列化
`tool_name` + `arguments`），脚本里的 `Write` 是**真执行**的 —— 于是每跑一次本机全量 E2E，
就在 D 盘凭空造出一棵 `D:\JoinCode\.x\` 目录树。

## 2. 决策

**D1：归档目录名收敛到唯一数据源 `TrashDirectoryCatalog`，字面量只允许出现在 `DefaultName` 一处。**

```csharp
public static class TrashDirectoryCatalog {
    public const string DefaultName = ".xxx";        // 全仓唯一字面量
    public static string Name { get; }               // 当前生效值
    public static string Configure(string? name);    // 应用用户配置，非法值回落默认
    public static string ResolveIn(string directory);// 同级归档子目录
    public static bool IsTrashSegment(ReadOnlySpan<char> s);
}
```

消费方只允许调这三/四个成员，禁止再写字符串。

**D2：名字由用户配置 —— `settings.json` 的 `current.trashDir`。**

- `SettingsJson.CurrentSettings.TrashDir`（`[JsonPropertyName("trashDir")]`，合并策略 `Override`）。
- 装配最早处生效：`SettingsMapper.ToWorkflowConfig` 首行调用 `TrashDirectoryCatalog.Configure(...)`，
  早于任何扫描器/守卫的首次使用。
- **只接受纯目录名**：空、纯空白、`.`、`..`、含路径分隔符、含 `:` 的值一律回落默认 —— 归档永远与目标同级，
  不允许被配置成绝对路径或跨盘落点。

**D3：排除集必须跟着名字走，不能是编译期常量。**

`ExcludedDirectoryCatalog` 的五个分层集合改为按当前名字重建（`RebuildForTrashDirectory`，
由 `Configure` 回调），对外仍是 `FrozenSet<string>` / `string[]`，消费方零改动。
核心集从「bin/obj/.git/.x」改为「bin/obj/.git/归档目录」，`AuditExcluded` 不再额外补 `.xxx`（4 + 4 = 8）。

**D4：E2E 脚本里的工具调用是真执行，路径必须落在 `%TEMP%`。**

`StreamingConcurrentToolE2ETests` 改用一次性临时 fixture（`Path.GetTempPath() + jcc_e2e_streaming_<guid>`），
`finally` 删除；并把「写入后内容应等于 test1/test2」补成断言 —— 落点错了当场红，而不是静默绿。

## 3. 迁移范围

| 位置 | 原值 | 现取法 |
|---|---|---|
| `DeletionRiskHandlerBase` / `DirectoryDeletionRiskHandler` / `FileDeletionRiskHandler` | `const ".xxx"` | `TrashDirectoryCatalog.Name` |
| `DangerousCommandProtectionMiddleware`（3 处文案） | 内插字面量 | 同上 |
| `PathCaseSensitiveGuard` / `ShellBackupHintMiddleware` | 文案字面量 | 同上 |
| `PlanFileStore.GetDeletedPath` | `Path.Combine(dir, ".x", ...)` | `TrashDirectoryCatalog.ResolveIn(dir)` |
| `FacetCacheService.MoveToDeleted` | `Path.Combine(dir, ".x")` | 同上 |
| `SubAgentOutputTruncator` | `const ".xxx"` | `TrashDirectoryCatalog.Name` |
| `SubAgentArchiveConfig.Dir` | `.xxx/subagent` | 退化为叶子名 `subagent`（本工程不依赖 catalog，且该配置当前无消费方） |
| `GitHubToolHandlers.P4` | `~/.xxx` | `Path.Combine(profile, TrashDirectoryCatalog.Name)` |
| `SearchCommands` / `ctor_scanner` / `DToTProbes` / `CodeIndexOptions` | 忽略集字面量 | catalog（`ctor_scanner` 直接删掉该条，它只枚举 `*.cs`，`.del` 本来匹配不到） |
| `ExcludedDirectoryCatalog` | 核心集含 `.x` | 核心集含归档目录 + 动态重建 |

不迁移：`ProjectStructureRule`（Roslyn 分析器，独立性约束不能引用 abstractions）只删掉过时的 `.x`，
不再维护归档目录名；Robocopy 守卫测试里 `\.xxx\` 是**路径数据**（保留设备名用例），不是对名字的依赖，保留。

## 4. 影响与风险

- **行为变化**：旧 `.x` 目录不再被排除集识别。仓库里若残留 `.x` 目录，会被索引/遍历扫到 —— 这是把「排错名」
  修正为「排真名」的必然代价，`.x` 已是淘汰名。
- **静态初始化顺序**：`ExcludedDirectoryCatalog` 首次触碰时用当前 `Name` 建集；若某个入口在配置装配前就开始扫描，
  会先拿到默认名，随后 `Configure` 触发重建修正。所有已知入口（CLI/engine/测试宿主）都经 `ConfigLoader` → `ToWorkflowConfig`。
- **配置写错静默回落**：非法值不报错、回落到默认。取舍是「不能因为一个错字让删除守卫失效」；单元测试覆盖了
  空/空白/`.`/`..`/含分隔符/含盘符六类。
- `SubAgentArchiveConfig.Dir` 语义从「相对路径」退化为「叶子名」。该配置全仓无读取方（`SubAgentConfig.Archive` 零消费），
  改动实际行为影响为零；将来接线时用 `TrashDirectoryCatalog.ResolveIn(cwd)` 拼。

## 5. 验收判据

- 全仓产品代码（`modules/**/*.cs`）除 `TrashDirectoryCatalog.DefaultName` 外无 `.x` / `.xxx` 字面量。
- `dotnet build modules/apps/cli/JoinCode.csproj` 0 错误。
- `Abs.Core.Tests` 518 通过（新增 `TrashDirectoryCatalogTests` 12 例：默认/覆盖/回落/重建/ResolveIn/IsTrashSegment）。
- `CodeIndex.Tests` 795 通过；`Guard.Config.Tests` 1504 通过；`Guard.Security.Tests` 1359 通过。
- `StreamingConcurrentToolE2ETests` 2 通过，运行后 `D:\JoinCode` 不存在、`%TEMP%/jcc_e2e_streaming_*` 为空。

## 6. 落地记录（2026-12-07）

| 项 | 内容 |
|---|---|
| 新增 | `TrashDirectoryCatalog`（默认值 / 配置 / 校验 / 解析 / 段匹配） |
| 排除集 | `ExcludedDirectoryCatalog` 五集合改为 `Volatile` 缓存的属性 + `RebuildForTrashDirectory`；核心集换归档目录，`AuditExcluded` 9 → 8 |
| 配置 | `CurrentSettings.TrashDir`；`SettingsMapper.ToWorkflowConfig` 首行 `Configure` |
| 消费方 | 上述 15 处改读 catalog；7 个模块的 `GlobalUsings` 补 `JoinCode.Abstractions.Constants` |
| 测试 | 新增 `TrashDirectoryCatalogTests`；`ExcludedDirectoryCatalogTests` 与 code_index 两处测试改按 `DefaultName` 构造；`SettingsMapperTests` 增 2 例覆盖配置生效/回落；`McpToolSmokeTests` 断言改用 `Name` |
| E2E | `StreamingConcurrentToolE2ETests` 改临时 fixture + 落盘内容断言 |

未验证路径：真实 `settings.json` 里写 `trashDir` 后走一次完整删除拦截（需要真 LLM 会话）；本轮用
`SettingsMapperTests` 覆盖「配置 → catalog」这一段，文案与落点由 catalog 单元测试覆盖。

<!-- 🤖 Auto Decision: 2026-12-07 -->
<!-- 决策: 归档目录名进 settings（current.trashDir），代码只保留 TrashDirectoryCatalog.DefaultName 一处字面量 -->
<!-- 原因: 15 处散落字面量导致旧名 .x 与新名 .xxx 并存，排除集排错目录；改名无入口 -->
<!-- 替代方案: 环境变量专用开关（不采用——settings 是既有偏好载体，且 env 无法出现在 help/诊断里） -->
<!-- 验证: CLI 编译 0 错误；Abs.Core 518 / CodeIndex 795 / Guard.Config 1504 / Guard.Security 1359 全绿；E2E 2 通过且不再造目录 ✅ -->
