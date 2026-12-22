# 0230. GitHub API 按实测延迟的路由排序（冷启动探测 + 跨进程缓存）

> 根因：ADR 0229 的路由池顺序是固定优先级「主路由 → 备用路由」，只在失败/限流后才切换。实测环境（国内网络）里主路由与备用路由的往返可能差数倍（api.github.com ~1s，网页域 6~12s），固定顺序有两个缺口。
> 触发条件：涉及「GitHub API 按实测延迟的路由排序（冷启动探测 + 跨进程缓存）」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-19 实现，TASK315）
- 日期：2026-12-19
- 上游：[ADR 0229](0229-github-api-dynamic-routing.md)（动态路由）、[ADR 0073](../interaction/0073-gh-rest-api-direct-call.md)（gh REST 直调）、[ADR 0036](../platform_transport/0036-defense-in-depth-l1-l10.md)（纵深防御）
- 影响面：`modules/tools/github_client/GitHubApiClient.Routing.Latency.cs`（新增）、`GitHubApiClient.Routing.cs`、`GitHubApiClient.cs`、`GitHubApiJsonContext.cs`、`resources/config/feature_flags/flags.yaml`（`GitHubApiLatencyRouting`）、`params-tools.yaml`（`LatencyProbeBudgetMs` / `LatencyProbeTimeoutMs` / `LatencyCacheTtlMs`）、`modules/apps/cli/entry/startup/core/SessionInitStep.cs`、`modules/tools/github_client_tests/process/GitHubApiClientLatencyRoutingTests.cs`（新增）

## 1. 背景

ADR 0229 的路由池顺序是固定优先级「主路由 → 备用路由」，只在失败/限流后才切换。实测环境（国内网络）里主路由与备用路由的往返可能差数倍（api.github.com ~1s，网页域 6~12s），固定顺序有两个缺口：

- 主路由慢但没失败时，每个请求都白付慢 RTT，永远不会切；
- 只有"出错"才知道还有更快路由，等于拿失败换信息。

诉求：按实测延迟选首选路由；允许"先快速检测再业务"或"与业务并行"。

## 2. 决策

### D1. 探测：冷启动并发 HEAD + 预算内等首样本

- 进程内**首个真实请求**到达 `SendAsync` 时启动探测（不放在构造期：gh 的 LSM 缓存命中路径不会调 `SendAsync`，构造期探测会白发 HEAD 且随进程退出白白丢弃）。
- 对路由池每条路由并发发一次 `HEAD {base}`，只测传输往返：任意 HTTP 响应（含 4xx/5xx）即算样本；异常/超时记为未知 `-1`。**不写健康状态机、不记路由失败**——健康仍只由业务请求的限流/传输信号驱动（ADR 0229）。
- 每条样本返回即增量重排路由偏好；`SendAsync` **只在首个成功样本到达前最多等 `LatencyProbeBudgetMs`**（默认 300ms）：样本一到立刻按实测发业务；预算耗尽则照常先发业务（自然顺序），探测在后台继续、返回后重排供同进程后续请求使用。

### D2. 偏好顺序同时驱动起始选择与切换

- 路由偏好是不可变快照 `LatencyPreference(Order, LatenciesMs, MeasuredAt)`：`Order` 按实测毫秒升序（未知 `-1` 排最后、同值保持原顺序），整份发布（`Volatile`），不原地改数组。
- `SelectInitialRouteIndex` 与 `TryPickFailoverRoute` 均改为遍历偏好顺序（冷却中的路由跳过）；冷却/恢复/预算语义不变（ADR 0229）。

### D3. 跨进程缓存（避免每次调用都付一次 RTT）

- 位置 `{GhCacheDirectory}/route_latency.json`（`~/.jcc/gh_cache/`），内容 `{routes, latencies_ms, measured_at}`。
- 命中条件：`routes` 与当前路由池逐项一致 **且** `now - measured_at ≤ LatencyCacheTtlMs`（默认 10 分钟）；命中则直接采用，零探测。
- 每条样本到达即触发去重合并的异步落盘（写中只置脏标记，循环补写最新快照），保证 CLI 短命令在退出前也能留下缓存；解析失败/字段不符一律按失效重探测。

### D4. 开关与参数

- 行为开关 `GitHubApiLatencyRouting`（`JCC_GITHUB_API_LATENCY_ROUTING`，默认 `true`，fail-safe）：关闭时不探测、偏好为自然顺序，完全退回 ADR 0229 行为。动态路由关闭或路由池只有 1 条路由时不探测。
- 新增参数 `GitHubApiClient.LatencyProbeBudgetMs`（300）/ `LatencyProbeTimeoutMs`（1000）/ `LatencyCacheTtlMs`（600000）。

## 3. 替代方案

1. **每个请求都探测/竞速**：放弃——每请求多 N 个 HEAD，放大 GitHub 侧请求量还把热路径拖慢。
2. **同步探测全部路由再发业务（无预算）**：放弃——慢路由/死路由会把每次冷启动拖到探测超时（实测 600ms+/1s 超时）。
3. **只后台探测、不改首个请求**：放弃——首个请求仍落慢主路由，"按实测选首选"落空；预算机制已给出"最多 300ms"的上界。
4. **探测失败写入健康状态机**：放弃——探测超时属网络噪声，不等于路由不可用；健康交给业务请求的限流/传输侦测。
5. **把延迟塞进 gh 的 LSM 缓存**：放弃——LSM 是子命令响应级缓存，与传输层 RTT 无关。

## 4. 后果

- 正面：慢主/快备场景首个业务请求即走最快路由（真机 A：63ms 备用 vs 主路由 600ms+）；缓存命中时零探测（真机 B：仅 1 个 GET）；预算耗尽不额外阻塞业务（真机 C：约 300ms 后即发业务，探测 600ms 才回）。
- 负面：无缓存时每路由多 1 个 HEAD；短命令可能在慢路由样本返回前退出，缓存里该路由记为未知（10 分钟 TTL 内偏保守地排后）；多一个缓存文件。
- 中性：长驻进程只探测一轮，后续刷新依赖下一个进程按 TTL 重测；预算/超时/TTL 均可用参数调整。
