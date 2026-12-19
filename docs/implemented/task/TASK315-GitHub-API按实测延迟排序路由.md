# TASK315 GitHub API 按实测延迟排序路由

> 状态：implemented · 日期：2026-12-19 · 关联：ADR 0230 / ADR 0229

## 1. 背景与诉求

ADR 0229 的路由池是固定优先级（主 → 备），只有失败/限流才切换。用户提出：按**实测延迟**选首选路由，接受"先快速检测再业务"或"与业务并行"，要求落地。

痛点：主路由慢但未失败时每个请求都付慢 RTT；等出错才知道有更快路由。

## 2. 实现要点

| 模块 | 文件 | 内容 |
|------|------|------|
| 延迟探测与偏好 | `modules/tools/github_client/GitHubApiClient.Routing.Latency.cs`（新增） | 首请求并发 `HEAD {base}` 探测各路由；每样本返回即重排偏好；首个样本前最多等 `LatencyProbeBudgetMs`；样本落地即异步（去重合并）写缓存；缓存命中校验路由池一致 + TTL |
| 偏好驱动选择 | `GitHubApiClient.Routing.cs` | `SelectInitialRouteIndex` / `TryPickFailoverRoute` 遍历偏好顺序（冷却跳过），健康状态机语义不变 |
| 主流程接入 | `GitHubApiClient.cs` | 构造初始化自然顺序偏好；`SendAsync` 先 `EnsureLatencyRankingAsync` 再选起始路由 |
| JSON 缓存 DTO | `GitHubApiJsonContext.cs` | `RouteLatencyCacheDto`（routes / latencies_ms / measured_at），源码生成序列化（AOT 安全） |
| 开关与参数 | `flags.yaml` / `JccFeatureFlags.cs` / `params-tools.yaml` / `SessionInitStep.cs` | 开关 `GitHubApiLatencyRouting`（`JCC_GITHUB_API_LATENCY_ROUTING`，默认 true）；参数 `LatencyProbeBudgetMs`(300) / `LatencyProbeTimeoutMs`(1000) / `LatencyCacheTtlMs`(600000)；诊断 `[GH-ROUTING] dynamic=... latency=...` |
| 单测 | `github_client_tests/process/GitHubApiClientLatencyRoutingTests.cs`（新增 4 项）+ 既有路由测试隔离 | 快备排序、超预算不阻塞、缓存命中零探测、开关关闭；4 个改环境变量的测试类放入同一 xUnit 集合串行，消除环境泄漏 |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|---|---|---|---|
| 并发 HEAD 探测 + 样本排序 | `EnsureLatencyRankingAsync` / `ProbeRouteAsync` | ✅ | ✅ 真机 A：主 600ms / 备即时 → 日志 `路由按实测延迟排序: 18092 (63ms) → 18091 (未知)`，业务 GET 走 18092（exit 0） |
| 预算内等待首个样本 | `Task.WhenAny(_latencyReady, Delay(300ms))` | ✅ | ✅ 真机 C：主探测 600ms 超预算 → 约 300ms 即发业务走主路由；mock 日志 GET 先于 HEAD 完成（exit 0） |
| 跨进程缓存命中零探测 | `TryLoadLatencyCacheAsync` + `ScheduleLatencyCacheSave` | ✅ | ✅ 真机 B：缓存 `latencies_ms:[-1,63]` 命中 → mock 仅 1 个 GET 无 HEAD，仍走 18092（exit 0） |
| 开关关闭回退固定顺序 | `GitHubApiLatencyRouting` | ✅ | ✅ 真机 D：`JCC_GITHUB_API_LATENCY_ROUTING=0` → 无 HEAD、业务走主 18091（exit 0） |
| 单测覆盖 | `GitHubApiClientLatencyRoutingTests`（4 项） | ✅ | ✅ `GitHubClient.Tests` 66/66 通过 |
| 开关/参数门禁与参考页 | `Verify-FeatureFlagCatalog.py` / 两参考页脚本 | ✅ | ✅ 20 开关 / 1144 参数；`--check` 一致 |
| 部署链路 | `Deploy-JccDev.ps1 -SkipBuild` | ✅ | ✅ 指针切 `dev-c6-8df5de0635d0019`，验证通过 |

## 4. 真机验收输出（原样）

部署指针：`C:/Users/54076/bin/jcc.d/dev -> dev-c6-8df5de0635d0019`。模拟服务：`latency_mock.py`（18091 慢主路由：HEAD 睡 600ms；18092 快备路由：即时响应，GET 回 `source=fast-fallback`；18091 GET 回 `source=slow-primary`）。四场景均带 `JCC_GH_DEBUG=1` 与 `--no-cache`。

```text
=== A 冷启动（无缓存）===
{"source":"fast-fallback","port":18092}
---A EXIT=0 elapsed=2042ms
[gh] GitHub API 路由按实测延迟排序: http://127.0.0.1:18092/ (63ms) → http://127.0.0.1:18091/ (未知)
<gh-meta>⏱ 132ms | 网络 117ms | LSM读 0ms | LSM写 0ms | 解析 0ms | 缓存 已禁用</gh-meta>
=== 缓存文件 ===
{"routes":["http://127.0.0.1:18091/","http://127.0.0.1:18092/"],"latencies_ms":[-1,63],"measured_at":"2026-12-19T14:58:39.3043445+00:00"}
=== mock 日志 ===
22:58:39.282 port=18092 HEAD /
22:58:39.307 port=18092 GET /rate_limit?per_page=100
22:58:39.883 port=18091 HEAD /

=== B 命中缓存（新进程）===
{"source":"fast-fallback","port=18092}
---B EXIT=0 elapsed=1502ms
[gh] GitHub API 路由按实测延迟排序: http://127.0.0.1:18092/ (63ms) → http://127.0.0.1:18091/ (未知)
<gh-meta>⏱ 79ms | 网络 67ms | LSM读 0ms | LSM写 0ms | 解析 0ms | 缓存 已禁用</gh-meta>
=== B mock 日志 ===
22:58:49.245 port=18092 GET /rate_limit?per_page=100

=== C 备用路由不可达 + 主路由探测 600ms（超 300ms 预算）===
{"source":"slow-primary","port":18091}
---C EXIT=0
=== C mock 日志 ===
22:58:58.511 port=18091 GET /rate_limit?per_page=100
22:58:58.835 port=18091 HEAD /
<gh-meta>⏱ 332ms | 网络 323ms | LSM读 0ms | LSM写 0ms | 解析 0ms | 缓存 已禁用</gh-meta>

=== D 关闭延迟路由（关开关）===
{"source":"slow-primary","port=18091}
---D EXIT=0
=== D mock 日志 ===
22:59:03.329 port=18091 GET /rate_limit?per_page=100
<gh-meta>⏱ 56ms | 网络 47ms | LSM读 0ms | LSM写 0ms | 解析 0ms | 缓存 已禁用</gh-meta>
```

> 读法：A 中业务 GET（39.307）先于慢主路由的 HEAD 返回（39.883）——说明没等慢探测；C 中 GET（58.511）比 HEAD（58.835）早约 324ms，对应预算到期即发业务；B 的 mock 只有 1 条 GET，证明确实命中缓存不再探测。

## 5. 未做 / 边界

- 长驻进程（如 `gh run watch` 跨 TTL）不会二次探测，刷新依赖下一个新进程。
- 极短命令可能在慢路由样本返回前退出，缓存该路由记为 `-1`（未知、排后），10 分钟 TTL 后重测；不影响正确性，仅排序偏保守。
- 真机未覆盖"缓存路由列表变化失效"与"探测异常不污染健康状态机"——由单测 / 代码路径保证。
