# 0229. GitHub API 动态路由与限流/滥用侦测切换

> 根因：GitHub API 对调用方有两类“侦测”信号。
> 触发条件：涉及「GitHub API 动态路由与限流/滥用侦测切换」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-19 实现，TASK314）
- 日期：2026-12-19
- 上游：[ADR 0073](../interaction/0073-gh-rest-api-direct-call.md)（gh REST 直调）、[ADR 0033](../platform_transport/0033-transport-fallback-chain-priority.md)（回退链）、[ADR 0036](../platform_transport/0036-defense-in-depth-l1-l10.md)（纵深防御）
- 影响面：`modules/tools/github_client/GitHubApiClient.cs`、`GitHubApiClient.Routing.cs`、`GitHubApiClient.HttpHelpers.cs`、`GitHubApiClient.PortCheck.cs`、`GitHubApiClient.LogStreams.cs`、`GitHubApiClient.Transfers.cs`、`resources/config/feature_flags/flags.yaml`（`GitHubApiDynamicRouting`）、`params-tools.yaml`（`RouteCooldownBaseMs` / `RouteCooldownMaxMs`）

## 1. 背景

GitHub API 对调用方有两类“侦测”信号：

1. **primary rate limit**：403/429 + `X-RateLimit-Remaining: 0`，恢复时间在 `X-RateLimit-Reset`；
2. **secondary rate limit / abuse detection**：403/429 + `Retry-After`，或响应体含 `secondary rate limit` / `abuse detection` 文案。

旧实现（0073）只有单一路由 `JCC_GITHUB_API_URL`，存在四个缺口：

- `JCC_GITHUB_API_FALLBACK_URLS` 只在发送异常时做一次 TCP 可达探测切换，不看路由健康、不复位、无冷却；
- `MaxRateLimitRetries` 参数定义了却未使用，限流重试无上限也无 `X-RateLimit-Reset` 解析；
- 只识别 `403 + remaining=0`，漏掉 `429`、secondary rate limit/abuse detection 与 `Retry-After`；
- 5xx 只在原路由指数退避，重试预算耗尽后不尝试备用路由；分页 `next` 绝对地址在切路由后会回落到旧地址。

## 2. 决策

### D1. 路由池

- 主路由（`JCC_GITHUB_API_URL` 或默认 `https://api.github.com/`）+ `JCC_GITHUB_API_FALLBACK_URLS`（逗号分隔，规范化补 `/`、去重）构成路由池，主路由优先级最高。
- 路由只影响 `GitHubApiClient` 进程内状态，不改系统代理/hosts/全局 `HttpClient.BaseAddress`。
- `SendAsync` 内部按当前选中路由拼绝对 URI；LogStreams/Transfers 使用 `CurrentBaseUri` 跟随当前路由。

### D2. 限流/滥用侦测规则

仅 403/429 且命中任一信号才判为限流，避免把普通 403 权限错误（如 `Resource not accessible by integration`）误切换：

| 信号 | 判定 | 等待时间取法 |
|------|------|--------------|
| primary | `429` 或 `403 + X-RateLimit-Remaining: 0` | `Retry-After` → `X-RateLimit-Reset - now` |
| secondary/abuse | `403/429` + `Retry-After` 头，或响应体含 `secondary rate limit` / `abuse detection` | `Retry-After` → `X-RateLimit-Reset - now` |

### D3. 健康状态机（无锁）

- 路由健康为不可变快照 `RouteState(Routes, UnavailableUntil, FailureCounts)`，所有更新整份拷贝后 `Interlocked.CompareExchange` 发布（符合 JCC4008，不用 `lock`）。
- 选择顺序：从主路由起取第一个“未冷却”的路由；全部冷却时取最早恢复者探测。
- 失败冷却：默认按失败次数指数退避 `RouteCooldownBaseMs`（30s）×2ⁿ 封顶 `RouteCooldownMaxMs`（5min）；限流场景用协商等待时间（钳制到 `[0, RouteCooldownMaxMs]`）。
- 任一请求成功即清零该路由失败计数/冷却，后续请求自动回到优先级最高的健康路由。

### D4. 降级流程与预算

- 传输异常 / 响应体读取中断 / 限流 / 5xx 重试耗尽 → 记录路由失败 → 有备用路由则立即切换（不睡眠），无备用路由时才走原地等待或返回错误。
- 限流原地重试：`wait ≤ RetryAfterThresholdMs`（默认 60s）且未超 `MaxRateLimitRetries` 才睡眠重试；否则返回 `StatusCode=429` 错误（含 reset 秒数）。
- 单次 `SendAsync` 的切换预算 = 路由池数量 - 1；切换后重置分页进度与重试计数并从第一页重取（保留原 body/query 供重放）。
- 分页 `next` 为绝对地址时重绑到当前路由（保留 base 路径前缀）。

### D5. 开关与参数

- 行为开关 `GitHubApiDynamicRouting`（`JCC_GITHUB_API_DYNAMIC_ROUTING`，默认 `true`，fail-safe）：关闭时路由池仅保留主路由，回退旧单路由行为。
- 新增参数 `GitHubApiClient.RouteCooldownBaseMs`（30000）/ `GitHubApiClient.RouteCooldownMaxMs`（300000）。

## 3. 替代方案

1. **每次请求轮询所有路由**：放弃——对正常调用放大请求量且引入额外延迟/探测成本。
2. **所有 403 都判限流并切换**：放弃——权限/业务 403 会被误切，且掩盖真实错误。
3. **限流时一律睡眠等待**：放弃——长重置窗口会卡死 CLI；有备用路由时切换更快。
4. **用 lock 保护路由表**：放弃——违反项目并发纪律（JCC4008），改为不可变快照 + CAS。
5. **每次失败无限切换**：放弃——用 failover 预算与冷却防止乒乓。

## 4. 后果

- 正面：GitHub 限流/滥用/5xx/传输失败自动降级到备用路由；主路由恢复后自动回归；无线程阻塞；单路由部署行为与旧版相近且限流处理更准确。
- 负面：新增一个进程内状态快照与测试面；多路由下请求可能在主/备之间切换，日志需通过 `JCC_GH_DEBUG=1` 观察。
- 中性：`MaxRateLimitRetries` 由此开始真实生效；`_httpClient.BaseAddress` 不再被原地改写（仅构造期设置）。
