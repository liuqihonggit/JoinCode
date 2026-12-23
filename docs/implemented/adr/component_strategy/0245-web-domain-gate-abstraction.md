# 0245. 网页抓取域名安全门闸抽象与供应商实现

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 根因：本地抓取管道的域名预检与 Anthropic 私有接口（`api.anthropic.com/api/web/domain_info`）以及 `DomainBlocklistChecker` 具体类写死绑定，供应商专属端点泄漏进共享 `JccEndpoints`；新增其他供应商门闸需要改动中间件与调用方。
> 触发条件：新增、修改或装配网页抓取域名安全门闸（`IWebDomainGate` / `WebDomainGateBase` / 供应商门闸实现 / `WebDomainCheckMiddleware`）时适用。
> 有效期：2027-12-24（到期按 [0241](../architecture/0241-jcca-project-style-regulation.md) 第四十一条复审，条件变化即重估）
>
> 上位规范：[JCC-A 条例 0241](../architecture/0241-jcca-project-style-regulation.md) · [ADR 0138](0138-web-search-multi-provider-fallback.md) · [ADR 0063](../endpoint_update/0063-unified-external-endpoints.md)

- 状态：accepted（2026-12-24）
- 日期：2026-12-24
- 决策者：项目负责人

## 1. 决策

### D1 通用契约与模板父类

- `IWebDomainGate`（`modules/cognition/hands_web/web/domain_gates/contracts/IWebDomainGate.cs`）：暴露 `Name`、`Priority`、`IsAvailable`、`CheckAsync(domain, cancellationToken)`，返回既有 `DomainCheckResult`（`Allowed` / `Blocked` / `CheckFailed`）。
- `WebDomainGateBase` 统一模板流程：检查跳过开关 `SkipWebFetchPreflight`（`true`/`1` 直接 Allowed）→ 按 `"{Name}:{domain}"` 查询 `IWebFetchCache` 域名预检缓存 → 以参数 `WebDomainGate.CheckTimeoutMs`（默认 10 秒，`JCC_PARAM_WEB_DOMAIN_GATE_CHECK_TIMEOUT_MS`）创建超时调用 `CheckCoreAsync` → 仅 `Allowed` 写缓存（按门闸名隔离，不同门闸不共享放行结论）→ 取消/异常归并为 `CheckFailed`。子类只实现 `CheckCoreAsync`，不重复写开关、缓存、超时与异常处理。
- 禁止新增供应商专属公开接口或共享端点常量：供应商端点 URL、鉴权与响应判定归该供应商门闸私有实现。

### D2 供应商实现与装配

- 每个供应商门闸放在 `web/domain_gates/providers/<supplier>/`，继承 `WebDomainGateBase`；在 `resources/composition/services/web.yaml` 追加一条 `service/IWebDomainGate` 实现条目即完成装配，不改中间件、工具层与调用方。
- 现有实现：`AnthropicDomainGate`（`Name="Anthropic"`，调用 Anthropic 私有预检 `https://api.anthropic.com/api/web/domain_info?domain=...`，仅当响应 2xx 且含 `"can_fetch":true` 判 Allowed，否则 Blocked；非 2xx 判 CheckFailed）。
- 其他供应商暂无独立域名预检 API，不为其建空壳门闸：
  - OpenAI 无独立 URL Fetch 工具，网页访问只通过 Responses API 的 `web_search`（推理模型支持 `open_page` / `find_in_page` 动作）；域名控制仅支持调用方传 `filters.allowed_domains` / `blocked_domains`（各最多 100 个，仅 Responses API `web_search`），没有查询某域名是否被拦截的预检接口。
  - DeepSeek 有独立抓取接口 `POST /v1/tools/fetch`，被安全策略拒绝时返回 HTTP 403；服务端联网工具 `deepseek_read_url` 在响应块内返回 `url_not_allowed` / `url_not_accessible` / `unavailable`；Search API 仅支持在 query 中用 `site:` / `-site:` 语法限定域名，联网工具明确拒绝 `allowed_domains` / `blocked_domains` / `user_location`（HTTP 400）；没有独立预检接口。
  - 当前 `DeepSeekFetchProvider` 将 403 作为提供商失败抛出并由 `WebService` 记录后回退本地抓取管道；若需把服务端拒绝映射为策略错误，应在抓取提供商层解析，不在门闸链新增空壳。

### D3 中间件门闸链语义

- `WebDomainCheckMiddleware` 仅依赖 `IEnumerable<IWebDomainGate>`，按 `Priority` 升序执行可用门闸。
- 任一可用门闸返回 `Blocked` 即立即拦截并短路管道（即使先前门闸曾 Allowed，保证「任一拦截胜出」）；`CheckFailed` 与 `IsAvailable=false` 的门闸继续后续检查；全部失败或无可用门闸时保持 `CheckFailed` 并按 fail-open 继续抓取管道。
- 拦截错误文案保持供应商中立：`Domain {host} is blocked by safety policy. This domain may contain copyrighted or harmful content.`

## 2. 替代方案

| 方案 | 放弃原因 |
|------|----------|
| 保留具体类 `DomainBlocklistChecker` 并加 `if (provider == ...)` 分支 | 每新增供应商都要改共享类与中间件，仍保留品牌硬编码 |
| 用 `Dictionary<供应商, 支持的工具列表>` 在工具层静态声明 | 把「运行时由供应商表达的错误」提前写成静态专属文案，回到已清理的专属设计；能力探测应走运行时诊断与提供方链 |
| 为 OpenAI/DeepSeek 建无实现门闸空壳 | 两者均无独立域名预检接口，空壳只增加装配噪声；服务端拒绝如需映射为策略错误，应在抓取提供商层处理 |

## 3. 后果

- 正面：域名预检与供应商解耦；新增供应商门闸只增文件与一条装配；开关、缓存、超时、fail-open 行为统一且测试覆盖；共享端点常量不再含供应商专属地址。
- 负面：门闸链按优先级全量检查（除首个 Blocked 短路外不提前退出），每增加一个可用门闸会多一次预检调用；当前仅一个门闸，无额外开销。