# TASK314 GitHub API 动态路由与限流/滥用侦测自动切换

> 状态：implemented · 日期：2026-12-19 · 关联：ADR 0229 / ADR 0073 / FIX015

## 1. 背景与诉求

用户要求把 GitHub 的限流/滥用侦测策略实现到工程中，做**动态路由**：一个路由不可用/被限流时自动切下一个，无需人工切换。审查现有 `GitHubApiClient` 发现：

- 仅有单 `BaseAddress`；`JCC_GITHUB_API_FALLBACK_URLS` 只在发送异常时做一次 TCP 可达探测切换，无健康状态、无冷却、无恢复；
- `MaxRateLimitRetries` 参数已登记却未被使用；只识别 `403 + X-RateLimit-Remaining:0`，漏掉 `429`、secondary rate limit / abuse detection、`Retry-After`、`X-RateLimit-Reset`；
- 5xx 只在原路由指数退避，耗尽后不换路由；分页 `next` 绝对地址在切路由后会回落到旧地址。

## 2. 实现要点

| 模块 | 文件 | 内容 |
|------|------|------|
| 路由状态机 | `modules/tools/github_client/GitHubApiClient.Routing.cs`（新增） | 路由池（主 + `JCC_GITHUB_API_FALLBACK_URLS`）、不可变 `RouteState` 快照 + CAS、冷却/恢复、限流信号识别 |
| 请求主流程 | `GitHubApiClient.cs` | `SendAsync` 拆小函数：传输失败/读体失败/限流/5xx 重试耗尽 → 切换备用路由；切换预算 = 路由数 - 1；分页从头重取 |
| 请求构造 | `GitHubApiClient.HttpHelpers.cs` | `BuildRequest` 显式带当前路由 base；绝对 `Link next` 重绑当前路由 |
| 端口检测 | `GitHubApiClient.PortCheck.cs` | 移除旧一次性 fallback，错误提示跟随 `CurrentBaseUri` |
| 其它路径 | `GitHubApiClient.LogStreams.cs` / `.Transfers.cs` | 使用 `CurrentBaseUri` 跟随当前路由 |
| 开关与参数 | `flags.yaml` / `JccFeatureFlags.cs` / `params-tools.yaml` / `SessionInitStep.cs` | 开关 `GitHubApiDynamicRouting`（`JCC_GITHUB_API_DYNAMIC_ROUTING`，默认 true）；参数 `RouteCooldownBaseMs`(30s) / `RouteCooldownMaxMs`(5min)；启动诊断 `[GH-ROUTING] dynamic=...` |
| 诊断日志 | `modules/tools/gh/GhHost.cs` | `JCC_GH_DEBUG=1` 时把 `GhDebugLogger<GitHubApiClient>` 接入客户端，路由切换日志可见 |
| 部署链路 | `modules/apps/cli/JoinCode.csproj`（FIX015） | gh 自有依赖 `JoinCode.GitHub.Client.*` 无条件跟进最新，不再被主输出旧 DLL 卡住 |

### 2.1 限流信号判定（避免误切普通 403）

- `429` 任意 → 限流；
- `403 + X-RateLimit-Remaining: 0` → primary 限流；
- `403/429 + Retry-After` 头，或响应体含 `secondary rate limit` / `abuse detection` → secondary/abuse；
- 等待时间：`Retry-After` 秒 → `X-RateLimit-Reset - now` → 无；
- 普通 403（如 `Resource not accessible by integration`）不命中任何信号 → 原样返回，不切路由。

### 2.2 降级策略

1. 记录失败路由冷却（传输/5xx：基准 30s ×2ⁿ 封顶 5min；限流：协商等待时间钳制到 `[0, 5min]`）；
2. 有备用可用路由 → **立即切换不睡眠**，重置分页并从首页重放；
3. 无备用路由 → 仅当 `wait ≤ 60s` 且未超 `MaxRateLimitRetries` 才睡眠重试；否则返回 `StatusCode=429`（错误含 reset 秒数）；
4. 成功即清零该路由失败计数/冷却；下次请求按优先级（主路由优先）选第一个健康路由。

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|---|---|---|---|
| 路由池 + 路由切换 | `GitHubApiClient.SendAsync` | ✅ | ✅ `jcc gh api rate_limit --no-cache`（A/B/C/D，2026-12-19） |
| 传输异常切换 | `SendAttemptAsync` 异常路径 | ✅ | ✅ 真机 A：`127.0.0.1:1` 拒绝 → 日志 `路由切换(transport)` → 真实 API 返回 |
| primary 限流切换 | `TryGetRateLimit`（403/429 + remaining=0 + reset） | ✅ | ✅ 真机 B：本地 mock 403 响应 → 日志 `路由切换(rate-limit)` → 真实 API 返回 |
| secondary 限流切换 | `TryGetRateLimit`（Retry-After / 文案） | ✅ | ✅ 真机 C：mock 403 Retry-After=3600 → 日志 `路由切换(rate-limit)` → 真实 API 返回 |
| 开关关闭回退单路由 | `GitHubApiDynamicRouting` | ✅ | ✅ 真机 D：`JCC_GITHUB_API_DYNAMIC_ROUTING=0` → 报端口不可达失败，未切换 |
| 单测覆盖 | `GitHubApiClientRoutingTests`（8 项） | ✅ | ✅ `GitHubClient.Tests` 62/62 通过 |
| `gh` 回归 | `Gh.Tests` | ✅ | ✅ 857/857 通过 |
| 参数/开关门禁 | `Verify-FeatureFlagCatalog.py` / 参考页同步 | ✅ | ✅ 19 开关 / 1141 参数通过；两参考页 `--check` OK |
| 部署链路 FIX015 | `JoinCode.csproj` + `Deploy-JccDev.ps1` | ✅ | ✅ 修复前真机 MissingMethodException；修复后指针 `dev-c6-8df5dde08ca2b49` 四场景通过 |

## 4. 真机验收输出（原样）

部署：`Deploy-JccDev.ps1 -Configuration Debug` 指针切到 `dev-c6-8df5dde08ca2b49`；模拟服务：本地 Python `fake_ratelimit_server.py`（18089 primary 403 remaining=0 reset=+1h；18090 secondary 403 Retry-After=3600）。

```text
=== 真机 A：传输失败 → 切备用路由 ===
[gh] GitHub API 请求失败: GET rate_limit
    HttpRequestException: 由于目标计算机积极拒绝，无法连接。 (127.0.0.1:1)
[gh] GitHub API 路由切换(transport): http://127.0.0.1:1/ → https://api.github.com/
{"limit":5000,"used":45,"remaining":4955,"reset":1797692531}
---A EXIT=0

=== 真机 B：primary 403 remaining=0 → 切备用路由 ===
[gh] GitHub API 路由切换(rate-limit): http://127.0.0.1:18089/ → https://api.github.com/
{"limit":5000,"used":45,"remaining":4955,"reset":1797692531}
---B EXIT=0

=== 真机 C：secondary 403 Retry-After → 切备用路由 ===
[gh] GitHub API 路由切换(rate-limit): http://127.0.0.1:18090/ → https://api.github.com/
{"limit":5000,"used":45,"remaining":4955,"reset":1797692531}
---C EXIT=0

=== 真机 D：开关关闭 → 单路由不切换 ===
{"type":"execution_failed","message":"0 — GitHub API 端口不可达: 127.0.0.1:1 连接失败。\n可能原因: ① 网络断开 ② 代理/VPN 断开 ③ DNS 解析失败 ④ 防火墙拦截端口 1\n建议: 检查网络连接、代理配置、DNS 解析(nslookup 127.0.0.1)","details":[],"suggestions":[]}
<gh-meta>⏱ 4099ms | 网络 4075ms | LSM读 0ms | LSM写 0ms | 解析 0ms | 缓存 已禁用</gh-meta>
---D EXIT=1
```

> 注：首轮未加 `--no-cache` 时 B/C 命中了 15s TTL 的 LSM 缓存返回真实 API 旧结果，模拟服务无请求；改为 `--no-cache` 后复测通过。真实请求路径由 mock 服务日志佐证：`[fake-server] primary 403 served for /rate_limit?per_page=100`。

## 5. 未做 / 边界

- 真实 5xx 连续 3 次退避（2+4+8s）再切换、冷却恢复后的回主路由：由单测 `FakeTimeProvider` 覆盖，未在真机等待完整窗口。
- `LogStreams` / `Transfers` 仅跟随 `CurrentBaseUri`，未做独立失败切换（主流程 `SendAsync` 已覆盖）。
- 未修改 `ci-gui-daily` 等无关工作流；本轮真机仅在 dev 版本目录验证。
