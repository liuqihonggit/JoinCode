# TASK319 — DSG063 P2 收尾：RunView 模式清单 YAML 化与 job 日志缓存记录编解码器

- 状态：done（2026-12-20，两项均已落地并通过单元测试/构建/门禁/真机验收）
- 上游：DSG063 §0 P2-1 / P2-2、TASK318（gh 日志经路提速与模式化）、ADR 0202（声明式组织推广）、ADR 0036（纵深防御）
- 目标：把 `GhRunViewCoreAsync` 的 8 个模式分派顺序迁入严格加载的 `run_view_modes.yml` 并做双向对账；把 `gh:log:{jobId}` 的 16 字节头布局收拢为 `JobLogCacheRecord` 编解码器单一真相，消除读写两端魔数。

## 1. 设计决定

1. **模式清单 YAML 单源**：新增 `resources/config/run_view_modes.yml`（内嵌 `gh` 程序集 `JoinCode.Gh.run_view_modes.yml`），`modes` 序列声明顺序即分派优先级；`RunViewModeManifest` 严格解析：未知顶层字段/版本非 1/非序列/空条目/未知模式 id/重复 id/缺任一模式一律 `[YAML-PARSE]` 抛错，不静默降级。
2. **双向对账**：`RunViewMode` 枚举 8 个模式与 YAML 清单全量登记对账，`DispatchRunViewMode` 遍历 YAML 顺序逐项调用，首个非 null 结果返回；`detail` 兜底但清单仍要求全量声明。dispatch switch 对未命名枚举值 fail-closed 抛 `[GH-RUN-VIEW-MODE]`。
3. **缓存记录编解码器单一真相**：新增 `JobLogCacheRecord`（`Encode` / `TryDecode` / `TryReadRunId` / `TryReadExpiry` + `HeaderSize=16`），保持既有 `[runId(8)][expiryTicks(8)][日志 UTF-8]` 小端布局以兼容旧缓存；`JobLogCacheKey` 只保留 key 构造职责。
4. **迁移所有读写端**：`GhCacheService` 写入改用 `JobLogCacheRecord.Encode`、反查改用 `TryReadRunId`；`GitHubRunLogFilterRunner.Fetch` 命中改用 `TryDecode` 并将 `ParseCachedLines` 改为接收已去掉头部的 `ReadOnlyMemory<byte>`，消除 `cached.Length > 16` / `ParseCachedLines(cached, 16)` 魔数。

## 2. 任务清单

- [x] P2-1：`resources/config/run_view_modes.yml` + `RunViewModeManifest` 严格加载（未知/重复/缺项抛错）+ 分派按 YAML 顺序执行
- [x] P2-1：清单加载与顺序测试（默认 8 项、自定义顺序、未知/重复/缺项/非法结构）
- [x] P2-2：`JobLogCacheRecord` 编解码器（头部常量、编码、解码、头字段读取）统一读写两端
- [x] P2-2：迁移 `GhCacheService` / `GitHubRunLogFilterRunner.Fetch` / `RunLogCacheStore` 注释与调用点并补测试
- [x] 编译、受影响测试、门禁脚本
- [x] 真机 `gh run view` 验收
- [x] 文档回写（TASK319 / DSG063）与提交

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `resources/config/run_view_modes.yml` + `RunViewModeManifest`（内嵌资源 + 严格解析 + 8 模式双向对账） | `GitHubToolHandlers.DispatchRunViewMode` | ✅ | ✅ `Gh.Tests` 870 passed（含 `RunViewModeManifestTests` 7 项）；真机内嵌资源核验 `JoinCode.Gh.run_view_modes.yml` 含 8 模式声明 |
| `JobLogCacheRecord` 编解码器（16 字节头布局 + `Encode`/`TryDecode`/`TryReadRunId`/`TryReadExpiry`） | `GhCacheService` / `GitHubRunLogFilterRunner.Fetch` / `RunLogCacheStore` | ✅ | ✅ `Gh.Tests` 870 passed（含 `JobLogCacheRecordTests` 4 项 + 缓存服务解码测试 3 项）；真机缓存命中 `网络 0ms / LSM读 3ms / 解析 5ms / 命中2` |

## 4. 验收记录

- 构建：`dotnet build modules/tools/gh/gh.csproj -c Debug` → 0 警告 0 错误；`dotnet build modules/apps/cli/JoinCode.csproj -c Debug` → 0 警告 0 错误（2m05s）。
- 测试：`dotnet test modules/tools/gh_tests/Gh.Tests.csproj -c Debug --no-restore` → `失败: 0，通过: 870，已跳过: 0，总计: 870`（原有 859 + 新增 11）。
- 回归：`dotnet test test/unit/host.tests/Host.Tests.csproj -c Debug --no-build` → `已通过! - 失败: 0，通过: 1591`；`Composition.Tests` → `失败: 1，通过: 1748，总计: 1749`，唯一失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`（输出受本机 `DEEPSEEK_API_KEY`/本地凭据环境影响，与本批 gh 改动无关）。
- 门禁：`Verify-StyleGate.py` → 总计 0；`Verify-LineEndings.py` → 全部 LF；`Verify-TaskNumbering.py` → 312 份任务文档编号唯一标题一致；`Verify-ExplicitOrder.py` → 通过；`Verify-FailFastConsumers.py` → 通过；`Verify-FeatureFlagCatalog.py` → `20 开关 / 6 阈值 / 1143 参数 / 97 TUI 参数`；`Verify-EnvCatalog.py` → `153 项`；`Verify-ConstClassification.py` → `332 项在册（compiletime=36 / local=12 / unreachable=3 / internal=281）`（`HeaderSize`/`RunIdOffset`/`ExpiryOffset` 以 internal 归类登记，属缓存格式固化常量）。
- 嵌入资源核验：`jcc-gh.dll` 的 manifest resource 含 `JoinCode.Gh.run_view_modes.yml`，输出含 `version: 1`、`modes:` 及 8 个模式 id。
- 真机（隔离 `JCC_APP_DATA_FOLDER=.xxx/probe-appdata-task319`）：
  - 冷读 `jcc.exe gh run view 50506152240 --log_failed --max_lines 5` → exit 0，`<gh-meta>⏱ 7196ms | 网络 10470ms | LSM读 4ms | LSM写 8ms | 解析 0ms | 缓存 命中0 未命中3</gh-meta>`；
  - 同命令缓存命中 → exit 0，`<gh-meta>⏱ 153ms | 网络 0ms | LSM读 3ms | LSM写 0ms | 解析 5ms | 缓存 命中2 未命中0</gh-meta>`（证明 `JobLogCacheRecord` 编解码写读生效）；
  - `jcc.exe gh run view 50506152240 --expand jobs --max_lines 8` → exit 0，输出 30 个 job 汇总并命中缓存（`⏱ 127ms | 缓存 命中1`），验证 YAML 模式顺序（`expand_jobs`）分派正常。

## 5. 未验证路径 / 残余风险

- 真机仅验证了 `expand jobs` 与 `log_failed`（→ `expand failed`）两条主路径；其余模式由既有 `Gh.Tests` 859 项行为测试覆盖。
- 既有缓存中仅含 16 字节头无正文的记录仍会被 `TryDecode` 判为未命中并重新下载（与旧 `cached.Length > 16` 语义一致）。
- `JobLogCacheRecord` 头部沿用未压缩的 `BitConverter` 小端布局以兼容既有 LSM 缓存，未引入版本号；若未来调整布局需兼容旧值或清缓存。
- `Composition.Tests` 的 1 项环境相关失败未在本任务处理（与本批改动文件无交集）。
- 遵循历史约束不创建 PR。
