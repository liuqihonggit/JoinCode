# DSG063 — gh 日志经路模式化深挖：策略 YAML、自适应下载链与纵深防御

> 状态：**已落地（2026-12-19；P2-1/P2-2 于 2026-12-20 由 TASK319 收尾）** · 仓库：`D:\project\w2` · 上游方法论：DSG062（全仓模式化深挖审计）、TASK317（全仓模式化治理落地）、ADR 0228（规则链）、ADR 0202（声明式组织推广）、ADR 0036（纵深防御）、ADR 0196（安全 fail-closed）
>
> 触发：PR #1114 动态路由合并后用户体感 `gh run view --log_failed` 变慢。实测根因不是路由，而是日志下载链路每次多付 RTT：resolve 对 11 位 run id 也预发一次 GET 校验；日志分片先 HEAD 探测（再跟 302 到 blob），随后每个分片再各走一次 API 302。
>
> 本轮目标：① 保留缓存与动态/延迟路由默认开启；② 并行默认压满、不暴露用户并行度旋钮；③ 以「YAML 策略 + 显式链 + 纵深防御 + 必要状态机」模式化 gh 流水线并顺手提速。

---

## 0. 结论（先看这里）

| 编号 | 对象 | 现状一句话 | 模式化手法 | 状态 |
|------|------|-----------|-----------|------|
| P0-1 | `GitHubApiClient.LogStreams` + `RangeDownloader/DownloadSession` | 日志固定「HEAD 探测 → 分片 → 每片重复 302」；分片线程数/阈值散落 env 与 params | YAML 策略链 `adaptive_direct → api_stream` + 下载器自适应直取 + 分片直连最终地址 | ✅ 本轮落地 |
| P0-2 | `GitHubToolHandlers.RunView.Resolve` | 所有 run id 先 GET 校验；下游 jobs 404 被吞成「无失败 job」 | 显式三步链（具体 id 直通 → 预检 → 短数字 404 回退 run number 搜索）+ 404 错误透传 | ✅ 本轮落地 |
| P1-1 | 并行默认值（`GetMaxConcurrency` / `FetchFailedJobLogsParallel` / `DownloadJobsParallelAsync` / `GhRunDownloadAsync`） | 并发默认 16、artifact 固定 4、3 个用户环境变量旋钮 | 统一由策略 `parallel.max_concurrency=0` / `artifact_workers=0` 推导（0=压满），删除用户旋钮 | ✅ 本轮落地 |
| P1-2 | `GitHubRunLogFilterRunner.CreateLogFetcher` | `JCC_RUN_LOG_FETCHER` 环境变量选 `parallel_jobs` / `zip` | fetcher 策略链迁入同一份 YAML `run_log_fetcher.strategy_chain` | ✅ 本轮落地 |
| P2-1 | `GhRunViewAsync` 模式分派 | 已是 `??` 链（8 个 mode），但 mode 名与优先级散在各方法字符串比较里 | `run_view_modes.yml` 有序清单 + `RunViewModeManifest` 严格加载与双向对账，分派按 YAML 顺序执行（TASK319） | ✅ 后续已落地 |
| P2-2 | 日志缓存记录布局 | `gh:log:{jobId}` 的 16 字节头（runId+expiry）以 `cached.Length > 16` / `ParseCachedLines(cached, 16)` 魔数分散在读写两端 | 抽 `JobLogCacheRecord` 编解码器，单一真相（TASK319） | ✅ 后续已落地 |
| P2-3 | `GitHubRunLogFilter` 失败提取 | 已有显式 `ErrorContextState` 状态机 | 保持现状，不重置 | — |

**判断**：gh 日志链是「单次请求内、无跨请求生命周期」的步骤组合，适合**策略链 + 纵深防御**，不适合新建状态机；`DownloadSession` 已有显式状态机（`DownloadStateMachine`），本轮自适应直取只是其内部一条新路径，复用既有 `Downloading → Merging → Completed/Failed` 迁移，未另起炉灶。

---

## 1. 审计范围与方法

- 读取 `docs/README.md`、DSG062、TASK317、ADR 0036/0196/0202；检查 `modules/tools/gh`、`modules/tools/github_client`、`modules/storage/downloader` 三个域的日志读取/下载链路。
- 三类信号筛选：
  1. **环境变量/参数散落**：并行度、分片数、阈值各自在 env、`FeatureFlagCatalog`、C# 常量里各写一份；
  2. **隐式固定顺序**：HEAD 探测 → 分片、预检 GET → 下游请求等，顺序不可声明、不可审计；
  3. **错误/失败吞噬**：失败返回空集合，导致上层给出误导文案。
- 实测取证（2026-12-19）：`jcc gh run view 50506152240 --log_failed` 冷读旧分片路径 9.8s（网络 10.0s）对比 `JCC_GH_NO_RANGE=1` 单流 6.5s；缓存命中 1.8s（其中网络 830ms 为 resolve 预检）；单条 job 日志 59,821 字节（远小于旧 1MB 默认下限，分片收益有限而探测/302 固定开销占主导）。

---

## 2. 本轮落地设计

### 2.1 YAML 策略单源：`resources/config/gh_log_pipeline.yml`

```yaml
version: 1
resolve:
  direct_id_min_digits: 10        # 纯数字且长度>=10 视为具体 run id，跳过预检 GET
parallel:
  max_concurrency: 0              # 0=自动压满 max(32, cpu*8)
  artifact_workers: 0             # 0=全部 artifact 并行
log_download:
  strategy_chain: [adaptive_direct, api_stream]
  adaptive_shard_threshold_bytes: 262144
  shard_max_threads: 16
  shard_min_chunk_bytes: 16384
run_log_fetcher:
  strategy_chain: [parallel_jobs, zip]
```

加载器 `GhLogPipelinePolicy`（嵌入式资源 `JoinCode.GitHub.Client.gh_log_pipeline.yml`）：

- 严格解析（`SimpleYaml`）：未知顶层/子字段、缺必填、非法整数、策略 id 未知/重复/缺失一律抛错（`[YAML-PARSE] 来源:行:列`），不静默降级——配置残缺时**不会退化回串行单线程**，而是 fail-closed 让问题显性暴露；
- 双向对账：`LogDownloadStrategies = [adaptive_direct, api_stream]`、`RunLogFetcherStrategies = [parallel_jobs, zip]` 必须全部出现在 `strategy_chain` 中，新增策略不登记即抛错；
- 单一来源：并行度/分片阈值/链顺序只读本文件，代码不再各写一份；`resolve/parallel/strategy_chain` 均无用户环境变量旋钮。

### 2.2 下载器自适应直取：`DownloadOptions.AdaptiveDirect`

旧路径（`Resume=false`）：`HEAD`（跟随 302）→ 规划分片 → 每片 `GET`（各自再跟一次 302）→ 合并。
新路径（`AdaptiveDirect=true && !Resume`，gh 日志专用，其他调用方默认不受影响）：

1. 首请求直接 `GET`（`ResponseHeadersRead`，跟随 302），拿到 `Content-Length`、`Accept-Ranges`、最终 URI（`response.RequestMessage.RequestUri`）；
2. 小文件（`< adaptive_shard_threshold_bytes` 或不支持 Range 或 `MaxThreads=1`）→ **直接用该响应体流式写盘**：省掉 HEAD 的整轮 RTT；
3. 大文件且支持 Range → 关闭本次响应体，按 `ChunkPlanner` 规划分片，**分片直连重定向后的最终地址**：省掉每片一次 API 302；
4. 纵深防御：分片直连跨源时剥离 `Authorization` / `Proxy-Authorization` / `Cookie`（对齐 HttpClient 跟随重定向自动 strip 的语义，避免把令牌发给第三方存储）；分片失败仍由策略链回退 `api_stream` 单流（含 zip/明文识别与 5xx 重试）；探测 HEAD 路径同样记录 `FinalUri`，让所有下载器调用方受益。

### 2.3 显式链：日志下载与 run 解析

- **日志下载链**：`TryDownloadViaChainAsync` 按 `log_download.strategy_chain` 顺序执行：`adaptive_direct` 返回 `null` → 下一个 `api_stream` → 由 API 单流占用；未知策略 id 抛 `[GH-POLICY-UNKNOWN-STRATEGY]`。
- **run 解析链**：`ResolveRunIdAsync` = `IsConcreteRunId`（读 `direct_id_min_digits`）直通 → 预检 GET（瞬态重试）→ 404 且短数字才查 run number；具体 id 不存在时由下游 jobs 端点 404 透传（`TryGetOrFetchJobsAsync`），不再把 404 吞成「无失败 job」。
- **fetcher 链**：`CreateLogFetcher` 取 `run_log_fetcher.strategy_chain[0]`，`parallel_jobs` 默认、`zip` 备选。

### 2.4 并行默认压满（不暴露给用户）

- `GetMaxConcurrency()` = `parallel.max_concurrency`（0 → `max(32, CPU*8)`），`FetchFailedJobLogsParallel`、`DownloadJobsParallelAsync`、`ExtractFailuresForJobsAsync`、timeout annotation 探测全部使用它，典型失败 job 数（≤32）下等于全量并发；
- artifact 下载 worker = `parallel.artifact_workers`（0 → 全部 artifact 同时下载），替代固定 4；
- 删除用户旋钮：`JCC_GH_MAX_CONCURRENCY`、`JCC_GH_LOG_SHARDS`、`JCC_RUN_LOG_FETCHER` 与 `GitHubApiClient.LogShardMinChunkSize` 参数（同步 `JccEnvVar`、`env_catalog.yaml`、`params-tools.yaml`，生成物重新生成）；保留诊断逃生阀 `JCC_GH_NO_RANGE=1`（SimpleDownloader 单流对照，非并行旋钮）。

### 2.5 保留不动

- 缓存全保留：`CacheGitHubApiClient` 装饰器与 TTL 策略、LSM `gh:jobs:full:{runId}` / `gh:jobs:timeout:{runId}` / `gh:log:{jobId}`、PR/SHA→runId 反查索引；
- 路由默认开启：`GitHubApiDynamicRouting=true`、`GitHubApiLatencyRouting=true` 保持不变。

---

## 3. 验收与计时（真实输出）

- 单元测试：`Downloader.Tests` 115 passed（含新增 5 个自适应直取/探测测试）、`GitHubClient.Tests` 74 passed（含 8 个策略加载测试）、`Gh.Tests` 859 passed（含 resolve 直通与 jobs 404 透传测试）；
- 构建：`dotnet build modules/apps/cli/JoinCode.csproj -c Debug` 0 警告 0 错误；`dotnet build modules/tools/gh/gh.csproj -c Debug` 0 警告 0 错误；
- 门禁：`Verify-FeatureFlagCatalog.py`（20 开关 / 6 阈值 / 1143 参数 / 97 TUI）、`Verify-EnvCatalog.py`（153 项）、`Verify-StyleGate.py`（0）、`Verify-LineEndings.py`、`Verify-ExplicitOrder.py`、`Verify-FailFastConsumers.py`、`Gen-UserReferenceDocs.py --check`、`Sync-OrgReferenceDocs.py --check` 全部通过；
- 真机（部署 `dev-c6-8df5decba0f74c4`）：
  - 缓存命中 `jcc gh run view 50506152240 --log_failed`：**1.8s → 0.94s**（`gh-meta` 946ms → 130ms，网络 830ms → 0ms，resolve 预检不再发请求；输出 122 行与冷读一致）；
  - 冷读 `--log_failed --refresh`：旧分片路径固定多付 HEAD 探测 + 每片 302（历史同网络对比：分片 9.8s vs 单流 6.5s）；新路径同条件实测 4.9~8.8s 波动，与 `JCC_GH_NO_RANGE=1` 单流 4.1~11.8s 处于同一噪声带（当日 curl 直取该 job 日志单请求 9.2s、jobs 接口 5.5s，网络本身大幅波动）；结构上已消除 HEAD 与逐片 302 两次固定 RTT；
  - 无效 run id `jcc gh run view 12345678901 --expand jobs --no-cache` → exit 1，stderr 输出 `Run '12345678901' 不存在或无权访问(GitHub 返回 404)…`（不再静默「无失败 job」）。
