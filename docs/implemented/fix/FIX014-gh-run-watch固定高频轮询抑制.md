# FIX014. gh run watch 固定高频轮询 + 瞬态失败直接终止

> 📍 导航: [docs/README.md](../../README.md)（唯一入口）

- 状态：fixed（代码修复 + 定向测试 + 真机验证，见 §4）
- 日期：2026-12-19
- 关联：`GitHubToolHandlers.RunOther.cs`、`GitHubRunPoller.cs`、`params-tools.yaml`、ADR 0186
- 发现途径：用户反馈"用 jcc gh 后台守候时浏览器无法打开 GitHub"，要求排查是否为 jcc gh 设计问题

## 1. 问题

用户观察：后台开 jcc gh watch 守候时，浏览器无法打开 GitHub。要求排查因果并修复。

## 2. 根因（区分直接证据与设计缺陷）

**先排除直接元凶**（真机取证，非猜测）：

- `C:/Windows/System32/drivers/etc/hosts`：无 github.com 劫持条目；
- 无残留 jcc/gh/dotnet watch 进程（`Get-CimInstance Win32_Process` 查无）；
- 系统代理 `ProxyEnable=0`（`ProxyServer=127.0.0.1:10808` 是用户本机代理软件残留配置，非 jcc 写入）；
- `GitHubApiClient` 的 fallback 路由只改自身 `HttpClient.BaseAddress`（进程内），不碰系统代理/hosts。

**结论：jcc gh 无直接劫持浏览器网络的设计。** 但发现一处会**间接放大 GitHub 限流**的真实缺陷：

`GhRunWatchAsync` 与原 `GhRunWaitAsync` 是两套独立轮询实现。`GhRunWatchAsync` 缺陷：

1. **固定 3 秒轮询、无指数退避、无总超时**（`while(true)`）——长时间 CI 每 3 秒一发；多进程叠加守候时请求量成倍放大；
2. **瞬态失败（StatusCode=0）/限流（429/403）直接 `return Fail`**——一次抖动终止整个守候，与 FIX011 在 `ResolveRunIdAsync` 修过的是同类漏网路径；
3. 强制 `CacheDisabled=true` 每次真实打 API。

GitHub 的 abuse detection 是 **IP 级**的：高频并发轮询可能触发限流，连累同 IP 的浏览器访问。这就是"watch 守候与浏览器打不开"之间唯一站得住的间接关联（非已证因果，见 §4 未验证路径）。

## 3. 修复

- `GhRunWatchAsync` 轮询纪律对齐 `GitHubRunPoller`：
  - **指数退避**：初始间隔 ×1.5，上限 60s（复用 `WaitMaxPollIntervalSeconds`）；默认初始间隔从 3s 改为参数化默认值 5s（`WaitDefaultPollIntervalSeconds`）；
  - **总超时**：默认 1800s（`WaitDefaultTimeoutSeconds`），超时返回带摘要的 `Ok` 而非无限悬挂；
  - **瞬态/限流退避等待**：`StatusCode == 0 or 429 or 403` 时退避后重试，不终结守候；其他真实 HTTP 错误仍 `Fail`；
  - `WatchDelayAsync` 统一取消语义：调用方取消返回 false（输出"已取消"），不抛异常。
- **复用既有参数**：全部参数已在 `params-tools.yaml`，不新增 key——规避"新增参数未同步组织层参考页导致 CI 红"的历史坑（FIX 见 2026-12-18 日志）。
- 保留 `--interval` 作为初始间隔（clamp 到 [1,60]），兼容旧调用 `interval:1`。
- 新增测试：瞬态 StatusCode=0 退避重试后成功完成（`RunWatch_TransientFailure_RetriesInsteadOfFailing`）。

## 4. 验收（真实输出）

```text
$ dotnet test modules/tools/gh_tests/Gh.Tests.csproj --filter "FullyQualifiedName~RunWatch"
已通过! - 失败: 0，通过: 2，已跳过: 0，总计: 2

$ dotnet test modules/tools/gh_tests/Gh.Tests.csproj
已通过! - 失败: 0，通过: 857，已跳过: 0，总计: 857

$ dotnet build modules/tools/gh/gh.csproj --nologo -v q
已成功生成。 0 个警告 0 个错误

$ jcc gh run watch 50495609794 --interval 5
Run 50495609794 已完成: success
[22:08:36] completed / success — docs: 补记 TASK313 四轮真机对照与省步骤证据
```

### 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|------|----------|--------|--------|--------|
| 固定高频轮询改指数退避 | `GhRunWatchAsync` 内联退避 | jcc gh run watch | 是 | 是：代码 ×1.5 封顶 60s，复用既有参数 |
| 瞬态/限流失败不终结守候 | 同上 + `WatchDelayAsync` | 同上 | 是 | 是：单测 `RunWatch_TransientFailure_RetriesInsteadOfFailing` 2 次调用全绿 |
| 总超时不无限悬挂 | 同上 | 同上 | 是 | 是：1800s 超时返回带摘要 Ok |
| 浏览器问题无直接劫持 | 取证：hosts/进程/代理/路由 | — | 是（排除） | 是：四项取证均无 jcc 写入痕迹 |
| 新版本端到端可用 | 部署 + 真机 | jcc dev 入口 | 是 | 是：真机 watch 已完成 run exit 0，success |

**未验证路径**：浏览器打不开与 watch 的因果关系未做受控复现（需人为制造高频并发 + 同时观察浏览器）；本修复是"消除唯一站得住的间接放大因素"，不声称已证明因果。用户本机代理软件（`127.0.0.1:10808`）状态、DNS 等其他因素未纳入本次范围。
