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
- 其他供应商暂无独立域名预检 API（OpenAI 仅支持调用方传 `filters.allowed_domains/blocked_domains`；DeepSeek 在抓取/搜索时由服务端判定 403 或 `url_not_allowed`），不为其建空壳门闸；服务端拒绝由抓取提供商失败路径回传给 LLM。

### D3 中间件门闸链语义

- `WebDomainCheckMiddleware` 仅依赖 `IEnumerable<IWebDomainGate>`，按 `Priority` 升序执行可用门闸。
- 任一可用门闸返回 `Blocked` 即立即拦截并短路管道（即使先前门闸曾 Allowed，保证「任一拦截胜出」）；`CheckFailed` 与 `IsAvailable=false` 的门闸继续后续检查；全部失败或无可用门闸时保持 `CheckFailed` 并按 fail-open 继续抓取管道。
- 拦截错误文案保持供应商中立：`Domain {host} is blocked by safety policy. This domain may contain copyrighted or harmful content.`

## 2. 替代方案

| 方案 | 放弃原因 |
|------|----------|
| 保留具体类 `DomainBlocklistChecker` 并加 `if (provider == ...)` 分支 | 每新增供应商都要改共享类与中间件，仍保留品牌硬编码 |
| 用 `Dictionary<供应商, 支持的工具列表>` 在工具层静态声明 | 把「运行时由供应商表达的错误」提前写成静态专属文案，回到已清理的专属设计；能力探测应走运行时诊断与提供方链 |
| 为 OpenAI/DeepSeek 建无实现门闸空壳 | 无独立预检接口，空壳只增加装配噪声；服务端拒绝信息应在抓取提供商层映射 |

## 3. 后果

- 正面：域名预检与供应商解耦；新增供应商门闸只增文件与一条装配；开关、缓存、超时、fail-open 行为统一且测试覆盖；共享端点常量不再含供应商专属地址。
- 负面：门闸链按优先级全量检查（除首个 Blocked 短路外不提前退出），每增加一个可用门闸会多一次预检调用；当前仅一个门闸，无额外开销。