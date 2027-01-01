# FIX028. Hub 转发上游非鉴权失败时错误详情丢失（550 空响应体裸状态码）

- 状态：completed
- 日期：2027-01-02
- 关联：`AgentHubServer.Requests.cs`、`HubUpstreamFailureTests.cs`

## 现象

冷启动 Hub 后首个请求能拿到上游 401 的完整详情；Hub 常驻后再发同一请求，上游间歇性返回 550（`Response Reset by EdgeOne`，空响应体）/ 502（连接中断）时，客户端只看到 `HTTP 550: (空响应体)`，`--json` 信封 `error.message` 同样为空体提示，错误日志也只剩裸状态码。

## 根因

Hub 服务端 `ForwardChatRequestAsync`（OpenAI 兼容路径）只对 401/403 走 `BuildKeyRejectedMessage` 组装富文案（供应商名 + 上游原句 + 来源提示 + 下一步）；其余所有非 2xx（500/502/503/504/429/550 等）直接 `RelayUpstreamResponseAsync` 原样透传上游状态码与原始体。当上游因网关重置/连接中断返回空体时：

- 透传路径不带供应商名、上游原因短语与下一步建议；
- 连接级异常（catch 块）只写 `ex.Message`，丢掉 `GetBaseException()` 的内层 SocketException 信息；
- 上游 `ReasonPhrase`（如 `Response Reset by EdgeOne`）在转发时被丢弃，客户端执行器只读响应体，空体时无任何线索。

直连上游小体探针恒定 401，550/502 只在 Hub 转发 185KB 真实请求时出现，属上游/边缘网关间歇性重置，不是 Hub 会话内凭据或健康状态被污染。

## 修复

- `AgentHubServer.Requests.cs`：
  - 非 401/403 的非成功响应新增 `BuildUpstreamFailureMessage` 包装：保留原状态码、原因短语与上游错误体原句，补供应商名、网络/限流/换供应商下一步；空体时标注「上游未返回详情」，不再重复原因短语。
  - catch 块改用 `ex.GetBaseException().Message` 取内层连接异常信息，错误体补供应商名与网络/服务排查提示，状态码保持 502。
- `HubUpstreamFailureTests.cs`（新增）：两项回归测试 —— 上游 550 空体包装携带供应商/状态/原因/下一步；401 连续两次请求第二次仍保留供应商名与上游原句。

## 验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机） |
| --- | --- | --- | --- |
| `BuildUpstreamFailureMessage` 包装非鉴权失败 | Hub OpenAI 兼容转发路径 | 是 | 是：warm Hub 550 输出 `HTTP 550（Response Reset by EdgeOne）` 并带供应商与下一步 |
| catch 块取内层异常并补上下文 | Hub 连接级失败 | 是 | 是：warm Hub 502 重试日志带「远程主机强迫关闭了一个现有的连接」 |
| 550/401 回归单测 | `Hub.Tests` | 是 | 是：72 项测试全部通过 |

## 未改与边界

- 未新增 FeatureFlag：属行为纠正型 bug fix，恢复既有意图行为。
- 未改重试/降级策略：502 仍按既有策略重试一次（退避约 1.9s）；401/550 不重试、不触发非流式降级。
- Anthropic 路径已有 `WriteUpstreamErrorAsync` 错误翻译，本次未动。
