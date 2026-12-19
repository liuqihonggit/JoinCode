# TASK318 — gh 日志经路提速与模式化落地：策略 YAML、自适应下载链与并行压满

- 状态：done（2026-12-19，全部项已落地并通过单元测试/构建/门禁/真机验收；本地提交，不创建 PR）
- 上游：DSG063（gh 日志经路模式化深挖）、DSG062/TASK317（模式化治理方法论）、ADR 0202（声明式组织推广）、ADR 0036（纵深防御）、ADR 0196（fail-closed）、ADR 0229/0230（动态/延迟路由，保持默认开启）
- 目标：以「YAML 策略 + 显式链 + 纵深防御」改造 gh 日志读取链路；缓存与路由检测保持默认开启；并行默认压满且不暴露用户并行度旋钮；消除 resolve 预检与日志 HEAD 探测/逐片 302 三类多余 RTT。

## 1. 设计决定

1. **策略单源**：新增 `resources/config/gh_log_pipeline.yml`（内嵌 `github_client` 程序集）+ `GhLogPipelinePolicy` 严格加载器（未知键/缺项/非法值/策略 id 缺失重复均抛错，双向对账全部策略 id）；并行默认值、分片阈值、两条策略链（日志下载 / run fetcher）、run id 直通阈值只读此文件。
2. **默认压满、去掉用户旋钮**：`parallel.max_concurrency=0` 表示自动 `max(32, CPU*8)`；`artifact_workers=0` 表示全部 artifact 并行。删除 `JCC_GH_MAX_CONCURRENCY`、`JCC_GH_LOG_SHARDS`、`JCC_RUN_LOG_FETCHER` 与 `GitHubApiClient.LogShardMinChunkSize` 参数并同步词典/参数目录/生成文档；仅保留诊断逃生阀 `JCC_GH_NO_RANGE=1`。
3. **自适应直取**：`DownloadOptions.AdaptiveDirect`（gh 日志设置、默认 false 不影响其他调用方）首请求即 GET 跟随 302；小文件（<256KB）直接用响应体流式落盘（省 HEAD 整轮 RTT），大文件分片直连重定向最终地址（省每片 302）；跨源剥离敏感头；分片失败仍回退 `api_stream`。
4. **resolve 直通 + 错误透传**：纯数字且长度 ≥ 阈值（10）的 run id 跳过预检 GET；下游 jobs 端点失败（尤其 404）经 `TryGetOrFetchJobsAsync` 上抛，不吞成「无失败 job」。
5. **不做过度模式化**：日志/解析属单次请求内步骤组合，用链式策略而非状态机；`DownloadSession` 复用既有显式状态机，未新建状态类；缓存与动态/延迟路由（默认 `true`）保持不变。

## 2. 任务清单

- [x] DSG063 审计与设计文档落盘
- [x] `resources/config/gh_log_pipeline.yml` + `GhLogPipelinePolicy`（严格加载 + 策略链双向对账）
- [x] 下载器自适应直取（`RangeSupportResult.FinalUri`、`RangeSupportProbe` 捕获最终 URI、`DownloadSession` 自适应流/分片 + 跨源剥离敏感头）
- [x] `GitHubApiClient.LogStreams` 策略链 + 阈值改读策略，移除 env 分片/参数阈值
- [x] `GitHubRunLogFilterRunner` 并发/ fetcher 链改读策略；`GhRunDownloadAsync` artifact 并行改读策略
- [x] `ResolveRunIdAsync` 具体 id 直通；`TryGetOrFetchJobsAsync` 错误透传并接入 RunView 5 处消费点
- [x] 删除并行度用户旋钮（env 枚举/词典/参数目录/生成文档同步）
- [x] 测试：下载器自适应 5 项 + 策略策略加载 8 项 + resolve 直通/404 透传 2 项
- [x] 全量构建、受影响测试组、门禁脚本、文档再生成
- [x] 真机部署与计时验收、提交

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `resources/config/gh_log_pipeline.yml` + `GhLogPipelinePolicy`（内嵌资源 + 严格解析 + 双向对账） | `GitHubApiClient.LogStreams` / `GitHubRunLogFilterRunner` / `RunView.Resolve` / `GhRunDownloadAsync` | ✅ | ✅ `GitHubClient.Tests` 74 passed（含 `GhLogPipelinePolicyTests` 8 项）；`Verify-StyleGate` 0 |
| 下载器自适应直取 `DownloadOptions.AdaptiveDirect` + `RangeSupportResult.FinalUri` + 跨源剥离 Authorization | `TryShardDownloadLogFileAsync` / `DownloadSession` 分片目标解析 | ✅ | ✅ `Downloader.Tests` 115 passed（含 `AdaptiveDirectDownloadTests` 4 项 + `Probe_HeadRedirected_CapturesFinalUri`）；真机冷读不再发 HEAD |
| 显式链 `TryDownloadViaChainAsync` + `run_log_fetcher.strategy_chain` | `GetRunLogsAsync` / `GetJobLogsAsync` / `CreateLogFetcher` | ✅ | ✅ `Gh.Tests` 859 passed、`GitHubClient.Tests` 74 passed |
| 并行默认压满 + 删除用户旋钮 | `GetMaxConcurrency` / `GhRunDownloadAsync` / `env_catalog.yaml` / `params-tools.yaml` | ✅ | ✅ `Verify-FeatureFlagCatalog`（20/6/1143/97）、`Verify-EnvCatalog`（153 项）、`Gen-UserReferenceDocs --check`、`Sync-OrgReferenceDocs --check` |
| resolve 具体 id 直通 + jobs 404 透传 | `ResolveRunIdAsync` / `GetJobsWithTimeoutIdsAsync` / RunView 5 个模式 | ✅ | ✅ `Gh.Tests` 859 passed（含 `RunView_ConcreteRunId_SkipsResolvePreflight`、`RunView_ExpandFailed_Jobs404_PropagatesNotFoundError`）；真机无效 id 返回 404 文案退出码 1 |
| 缓存与路由默认保留 | `CacheGitHubApiClient`/LSM 缓存、`GitHubApiDynamicRouting`/`GitHubApiLatencyRouting` | ✅ | ✅ 缓存命中真机 0.94s；`flags.yaml` 两开关默认仍为 true；未改动 |

## 4. 验收记录

- 构建：`dotnet build modules/tools/gh/gh.csproj -c Debug` → 0 警告 0 错误；`dotnet build modules/apps/cli/JoinCode.csproj -c Debug` → 0 警告 0 错误（1m12s）。
- 测试：`dotnet test modules/storage/downloader_tests/Downloader.Tests.csproj` → 115 passed；`dotnet test modules/tools/github_client_tests/GitHubClient.Tests.csproj` → 74 passed；`dotnet test modules/tools/gh_tests/Gh.Tests.csproj` → 859 passed。
- 门禁：`Verify-FeatureFlagCatalog.py` → `20 开关 / 6 阈值 / 1143 参数 / 97 TUI 参数`；`Verify-EnvCatalog.py` → `153 项（用户 109 / 诊断 22 / 内部 16 / 测试 6）`；`Verify-StyleGate.py` → 总计 0；`Verify-LineEndings.py` → 全部 LF；`Verify-ExplicitOrder.py` → 通过；`Verify-FailFastConsumers.py` → 通过；`Gen-UserReferenceDocs.py`/`Sync-OrgReferenceDocs.py` 已重新生成（`--check` 通过）。
- 真机（`Deploy-JccDev.ps1 -SkipBuild -Configuration Debug` → `dev-c6-8df5decba0f74c4`）：
  - 缓存命中（连续两次）`jcc gh run view 50506152240 --log_failed`：`972ms / 939ms`，`gh-meta ⏱ 130ms | 网络 0ms | 缓存 命中2`（基线 1.8s / 网络 830ms）；输出 122 行，与冷读输出逐行一致（`diff` rc=0）。
  - 冷读 `jcc gh run view 50506152240 --log_failed --refresh`（交错 3 轮）：自适应直取 4861~8784ms，`JCC_GH_NO_RANGE=1` 单流 4135~11849ms（同噪声带，已无 HEAD/逐片 302 固定开销）；当日 curl 单请求 job 日志 9.2s、jobs 接口 5.5s，说明绝对值为网络波动主导。
  - 无效 run id `jcc gh run view 12345678901 --expand jobs --no-cache` → rc=1，stderr：`{"type":"execution_failed","message":"Run '12345678901' 不存在或无权访问(GitHub 返回 404)。…"}`。

## 5. 后续（不在本任务范围）

- DSG063 §0 的 P2-1（RunView 模式顺序 YAML 化）、P2-2（job 日志缓存记录编解码器）留待后续按需立项。
- 不创建 PR（遵循用户历史约束）。
