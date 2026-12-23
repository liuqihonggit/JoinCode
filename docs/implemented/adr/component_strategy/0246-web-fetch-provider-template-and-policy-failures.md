# 0246. 网页抓取供应商模板父类与失败分类短路

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 根因：旧 `WebFetchProviderBase` 只做 try-catch，URL 校验、8192 限制、HTTP 状态处理与错误文案散落在 `DeepSeekFetchProvider`；`EnsureSuccessStatusCode` 把 403/404/429/5xx 统一抛成普通异常，LLM 感知不到供应商安全策略拒绝，且旧实现设置 `SkipRetry=true`，未按 DeepSeek 官方建议对 408/429/5xx 等待后重试。多供应商抓取没有优先级，ProviderCatalog 跨类别同名（LLM/Search/Fetch 都叫 DeepSeek）会因唯一键冲突抛错。
> 触发条件：新增、修改或装配网页抓取供应商（`IWebFetchProvider` / `WebFetchProviderBase` / `WebFetchFailureKind` / `WebService.FetchAsync` 提供商链 / `WebToolHandlers` 抓取诊断 / `ProviderCatalog`）时适用。
> 有效期：2027-12-24（到期按 [0241](../architecture/0241-jcca-project-style-regulation.md) 第四十一条复审，条件变化即重估）
>
> 上位规范：[JCC-A 条例 0241](../architecture/0241-jcca-project-style-regulation.md) · [ADR 0245](0245-web-domain-gate-abstraction.md) · [ADR 0138](0138-web-search-multi-provider-fallback.md) · [ADR 0063](../endpoint_update/0063-unified-external-endpoints.md)

- 状态：accepted（2026-12-24）
- 日期：2026-12-24
- 决策者：项目负责人

## 1. 决策

### D1 统一失败分类契约

- `modules/abstractions/perception/web/WebFetchFailureKind.cs` 定义失败分类：`None`、`InvalidUrl`、`Unavailable`、`AuthFailed`、`InsufficientBalance`、`PolicyBlocked`、`NotFound`、`RateLimited`、`Timeout`、`Transient`、`InvalidRequest`、`InvalidResponse`、`EmptyContent`、`Unknown`。
- `WebFetchResult` 追加可选尾部参数 `ProviderName`、`FailureKind`、`RetryAfter`，现有构造调用与本地管道保持兼容；失败结果必须带分类，供应商结果必须带 `ProviderName`。

### D2 抓取供应商模板父类

- `WebFetchProviderBase` 统一模板流程：
  1. 可用性检查（不可用返回 `Unavailable`，由 `UnavailableReason` 暴露缺少的配置）；
  2. URL 校验：非空、不超过 `MaxUrlLength`、绝对 HTTP/HTTPS、不含凭据，失败返回 `InvalidUrl`；
  3. 单次请求超时与重试：`WebFetchProvider.RequestTimeoutMs`、`WebFetchProvider.MaxAttempts`、`WebFetchProvider.RetryBaseDelayMs`、`WebFetchProvider.RetryMaxDelayMs`（均登记在 `params-cognition.yaml`）；仅对 `RateLimited` / `Timeout` / `Transient` 重试，优先使用供应商 `Retry-After`，否则指数退避并受最大退避上限约束；
  4. HTTP 状态分类：`ClassifyStatusCode` 将 400/401/402/403/404/408/429/5xx 映射为失败分类，`BuildHttpFailureMessage` 生成面向调用方的错误文案，子类可按供应商术语覆写；
  5. 异常包装：外部取消原样抛出；超时归 `Timeout`，`HttpRequestException` 按状态码分类（无状态码归 `Transient` 网络错误），未知异常归 `Unknown`；成功结果自动补齐 `ProviderName`。
- 子类只实现 `FetchCoreAsync`（端点、鉴权、请求/响应 DTO 与内容解析），供应商差异通过覆写 `Priority`、`MaxUrlLength`、`UnavailableReason`、`BuildHttpFailureMessage` 等钩子表达，禁止在子类重复实现 URL 校验、重试、超时或异常包装。
- 现有实现 `DeepSeekFetchProvider`：端点 `https://api.deepseek.com/v1/tools/fetch`、`DEEPSEEK_API_KEY`、`MaxUrlLength=8192`、请求/响应 DTO 保留在子类；403 映射 `PolicyBlocked` 并输出 "DeepSeek Fetch rejected this URL by safety policy (HTTP 403)"；401 提示检查 `DEEPSEEK_API_KEY`；404 提示无法提取可用内容；空内容归 `EmptyContent`，非法 JSON 归 `InvalidResponse`。

### D3 抓取提供商链短路规则

- `IWebFetchProvider` 增加 `Priority`；`WebService.FetchAsync` 按 `Priority` 升序尝试可用供应商。
- 供应商返回 `PolicyBlocked` 时**立即返回该失败结果，终止回退**到后续供应商与本地中间件管道，避免绕过供应商安全策略；错误文案带供应商名与状态码，由工具层原样暴露给 LLM。
- 其余失败分类（`AuthFailed`、`InsufficientBalance`、`NotFound`、`RateLimited` 重试耗尽、`Transient` 重试耗尽、`EmptyContent` 等）继续尝试后续供应商或回退本地管道。

### D4 工具层运行时感知

- `WebToolHandlers` 的 `FetchFailed` 诊断追加 `provider` 与 `failure_kind` 明细；`PolicyBlocked` 给出「目标被安全策略拒绝，不要尝试绕过；请改用其他来源或向用户说明」建议。
- `WebDomainCheckMiddleware` 域名门闸拦截、`WebFetchMiddleware` 出网策略拦截与 SSRF 拦截均标记 `PolicyBlocked`；重定向异常标记 `InvalidResponse`，非法 URL 标记 `InvalidUrl`，本地 HTTP 失败附带状态码。

### D5 供应商目录跨类别同名容错

- `ProviderCatalog` 允许不同类别（LLM / Search / Fetch）存在同名供应商（如 DeepSeek 同时是 LLM、Search、Fetch 供应商）：`GetAll` 保留全部描述符，`GetByCategory` 类别隔离，`TryGet(name)` 按 LLM → Search → Fetch 的注册顺序返回首个匹配项，不再因同名抛错。

## 2. 替代方案

| 方案 | 放弃原因 |
|------|----------|
| 保持每个供应商自己处理 URL 校验、重试与错误文案 | 重复代码多、状态码语义不一致，新增供应商会继续复制旧逻辑 |
| 重试放在 WebService 或中间件层 | 不同供应商限流/临时故障语义与 Retry-After 不同；父类模板内聚更简单，WebService 只负责链调度与策略短路 |
| PolicyBlocked 也回退本地管道 | 会绕过供应商安全策略，LLM 也看不到拒绝原因；策略拒绝必须短路并向调用方暴露 |
| ProviderCatalog 要求供应商名全局唯一 | 现实中 LLM/Search/Fetch 共享厂商名（DeepSeek），强制改名破坏配置与展示语义 |

## 3. 后果

- 正面：抓取供应商差异收口在子类钩子，父类统一超时/重试/分类/异常；策略拒绝可被 LLM 感知；DeepSeek Fetch 行为与官方文档一致（403 策略拒绝、429/5xx 退避重试）；ProviderCatalog 不再因跨类别同名崩溃。
- 负面：DeepSeek Fetch 遇到 5xx/429 时单次抓取会按退避最多等待约 1.5 秒（3 次尝试、500ms 基础退避）；可通过 `JCC_PARAM_WEB_FETCH_PROVIDER_MAX_ATTEMPTS` 等环境变量调整。