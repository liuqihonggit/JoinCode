# FIX011. gh run watch 前置解析瞬态网络失败直接终止

> 📍 导航: [docs/README.md](../../README.md)（唯一入口）

- 状态：fixed（代码修复 + 定向测试，见 §4）
- 日期：2026-12-19
- 关联：`GitHubToolHandlers.RunView.Resolve.cs`、`GitHubRunPoller.cs`、`GitHubApiClient.PortCheck.cs`、ADR 0073
- 发现途径：TASK301 合并后真机守候 `jcc gh run watch` 时两次 `execution_failed`，而同一端点的 `jcc gh api` 每次可读

## 1. 问题

`jcc gh run watch <id>` 在长时间守候中偶发整体失败，报：

```text
{"type":"execution_failed","message":"GitHub API 连接失败（api.github.com:443 端口可达，
可能是 API 服务端问题或 SSL 握手失败）。\n原始错误: An error occurred while sending the request."}
```

但同一时段 `jcc gh api repos/.../actions/runs/<id>` 单次调用全部成功。现象矛盾，一度误判为"GitHub API 服务端问题"。

## 2. 根因（调用链定位，静态可证）

```
GhRunWaitAsync
  → ResolveRunIdOrFailAsync
    → ResolveRunIdAsync
      → client.SendAsync(GET repos/.../actions/runs/{id})
        → 传输层异常 → HandleSendExceptionAsync → StatusCode=0 + 友好错误
      → if (direct.StatusCode == 0) return (null, direct.Error);   ← 直接判致命
    → Fail(apiError)  ← 整个工具返回 execution_failed，从未进入轮询循环
```

**关键矛盾**：`GitHubRunPoller.PollUntilAsync` 里已有 `ClassifyApiFailure` 把 `StatusCode == 0` 判为 `TransientError` 并指数退避继续轮询（`RunWait_TransientNetworkFailure_RetriesAndCompletes` 测试守着这条路径）。但 `ResolveRunIdAsync` 的**前置解析阶段在轮询机制之外**——一次传输层抖动就把整个 watch 干掉，Poller 的瞬态重试根本没机会执行。

**测试为何没发现**：`RunWait_ResolveNetworkFailure_ReturnsNetworkError` 把"前置解析失败立即返回网络错误"写成了断言，等于在守着 bug 行为。

## 3. 修复

- `ResolveRunIdAsync` 的 `StatusCode == 0` 分支改为**有限次重试 + 短退避**后再返回真实错误；HTTP 真实状态码（401/404 等）仍保持终态，不重试。
- 重试次数与退避基数走 `FeatureFlagCatalog`（`GitHubToolHandlers.ResolveTransientRetries` / `ResolveRetryBaseDelayMs`），符合开关优先铁律。
- 保留"网络错误不能误报 run 不存在"语义：重试耗尽后仍返回原始网络错误文本。
- **顺带修正同一函数的错误分类缺陷**：401/403/500 等真实 HTTP 错误原本被 `if (StatusCode != 404 || !IsLikelyRunNumber)` 吞成"run 不存在"，误导排查方向；改为透传原始错误文本（404 短数字仍走 run_number 回退，语义不变）。
- 同步更新 `RunWait_ResolveNetworkFailure_ReturnsNetworkError`：入队 N 次瞬态失败后成功，验证重试而非立即失败；新增"重试耗尽仍返回网络错误"、"HTTP 状态码不重试且透传原文"守护测试。

**为什么不在 `SendAsync` 层统一重试**：Poller 依赖 `StatusCode == 0` 自行判定瞬态并做退避，客户端层再重试会形成双重重试、放大延迟，且改变 `jcc gh api` 单次调用语义。修复限定在前置解析这一处漏网路径。

## 4. 验收（真实输出）

```text
$ dotnet test modules/tools/gh_tests/Gh.Tests.csproj --filter "FullyQualifiedName~GitHubRunWaitTests"
已通过! - 失败: 0，通过: 33，已跳过: 0，总计: 33

$ dotnet test modules/tools/gh_tests/Gh.Tests.csproj
已通过! - 失败: 0，通过: 853，已跳过: 0，总计: 853

$ dotnet build build/sln/JoinCode.slnx -c Debug
已成功生成。 0 个警告 0 个错误

$ pwsh Deploy-JccDev.ps1 -Branch dev -KeepVersions 2
指针已切换: dev -> dev-c6-8df5dcc4acf54ad；验证通过

$ jcc which
版本：dev-c6-8df5dcc4acf54ad

$ jcc gh run watch 50486986629 --compact
Run 50486986629 已完成: success
[20:36:22] completed / success — refactor: 看门狗零件化拆分与 YAML 扩展点装配
exit=0

$ jcc doctor params
[可调参数] 全部域 1138 项（与 YAML 实测 1138 一致）
$ strings jcc.d/dev/Abstractions.Primitives.Shared.dll | grep ResolveTransientRetries
Binary file ... matches  ← 新参数已进产物
```

### 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|------|----------|--------|--------|--------|
| 前置解析瞬态失败不再立即终止 | `SendResolveWithTransientRetryAsync` | `GhRunWaitAsync` / `GhRunWatchAsync` | 是 | 是：单测 `RunWait_ResolveTransientFailure_RetriesAndContinues` 3 次调用全绿 |
| 重试耗尽仍报真实网络错误（不误报不存在） | 同上 | 同上 | 是 | 是：单测 `RunWait_ResolveTransientExhausted_ReturnsNetworkErrorNotMissing` |
| HTTP 真实状态码不重试且透传原文 | 同上 | 同上 | 是 | 是：单测 `RunWait_ResolveHttpStatusError_DoesNotRetry`（401 原文透传，CallLog 单条） |
| 调用方取消继续传播 | 同上 | 同上 | 是 | 是：`RunWait_CallerCancellation_Propagates` 等既有测试仍全绿（853/853） |
| 新版本端到端可用 | 部署 + 真机 run watch | jcc dev 入口 | 是 | 是：`jcc gh run watch 50486986629` exit 0，success |

**未验证路径**：真实网络抖动不可控，瞬态故障通过 FakeClient 注入验证（等价于 `HandleSendExceptionAsync` 产出的 `StatusCode=0`）；未用真实断网重放。
