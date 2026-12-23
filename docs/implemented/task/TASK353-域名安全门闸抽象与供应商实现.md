# TASK353 域名安全门闸抽象与供应商实现

- 状态：completed
- 日期：2026-12-24
- 关联：[ADR 0245](../adr/component_strategy/0245-web-domain-gate-abstraction.md)、[ADR 0138](../adr/component_strategy/0138-web-search-multi-provider-fallback.md)、[TASK352](TASK352-清理供应商专属工具设计与网页能力解耦.md)

## 目标

1. 把 `web_fetch` 本地抓取管道中写死 Anthropic 的 `DomainBlocklistChecker` 泛化为「通用抽象父类 + 供应商继承实现」：`IWebDomainGate` + `WebDomainGateBase` + `AnthropicDomainGate`。
2. 中间件只依赖抽象门闸集合，装配由 YAML 驱动，后续供应商只需新增实现类 + 一条装配。
3. 现有默认行为不变：Anthropic 门闸默认启用、失败 fail-open（`CheckFailed`）、`SkipWebFetchPreflight` 跳过开关、Allowed 缓存按门闸名隔离、超时参数化。
4. 工具层、工具描述不改动、不写专属注释；供应商能力声明留在运行时由提供方返回错误/诊断给 LLM。

## 清单

- [x] 归档旧 `IDomainBlocklistChecker.cs`、`DomainBlocklistChecker.cs` 到 `.xxx/`
- [x] 新增 `IWebDomainGate` / `WebDomainGateBase` / `AnthropicDomainGate`
- [x] `WebDomainCheckMiddleware` 改为按 `Priority` 遍历门闸链，任一 `Blocked` 短路，失败/不可用继续
- [x] `resources/composition/services/web.yaml` 装配 `service/IWebDomainGate → Services.Web.AnthropicDomainGate`
- [x] `params-cognition.yaml` 超时参数改为 `WebDomainGate.CheckTimeoutMs` 并同步 `docs/reference/params.md`
- [x] 移除共享 `JccEndpoints.DomainBlocklistApiBase`，Anthropic 预检 URL 私有化到 `AnthropicDomainGate`
- [x] 适配 `WebServiceTests` / `WebServiceBinaryContentTests`，新增 `WebDomainGateTests`（父类缓存/异常/fail-open、中间件链语义、Anthropic 响应判定、共享缓存隔离）
- [x] 更新 ADR 0063，新增 ADR 0245 与元数据登记
- [x] 全仓编译、测试、门禁与真机验收

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `IWebDomainGate` 契约与 `WebDomainGateBase` 模板父类（跳过开关 / 按门闸名隔离缓存 / 超时 / 异常归并 CheckFailed） | `AnthropicDomainGate`、未来供应商门闸 | 是 | 是：`WebDomainGateTests` 覆盖 Allowed 缓存、两门闸共享缓存不共享放行、异常→CheckFailed、Anthropic 三态响应；25/25 通过 |
| `WebDomainCheckMiddleware` 门闸链（Priority 升序、任一 Blocked 短路、CheckFailed/不可用继续 fail-open） | `WebService` 本地抓取管道（`WebValidation → WebCacheCheck → WebDomainCheck → WebFetch`） | 是 | 是：中间件测试 4 项通过；真机 `jcc mcp_call web_to_markdown url=https://example.com` 正常通过门闸链并返回页面文本 |
| YAML 装配 `service/IWebDomainGate → Services.Web.AnthropicDomainGate` | 组合服务生成器 / DI `IEnumerable<IWebDomainGate>` | 是 | 是：全仓 240 项目编译通过；真机启动解析门闸链无 DI 异常并成功抓取 |
| 超时参数 `WebDomainGate.CheckTimeoutMs` 与阈值目录同步 | `WebDomainGateBase`、`docs/reference/params.md` | 是 | 是：`Verify-FeatureFlagCatalog.py` 退出码 0（40 开关 / 6 阈值 / 1178 参数） |
| 供应商专属端点不外泄共享常量 | `JccEndpoints`、`AnthropicDomainGate`、ADR 0063 | 是 | 是：全仓编译通过；全仓检索无 `DomainBlocklistApiBase` 残留 |
| 工具声明中立性不回退 | `Verify-ToolSurface.py` 表5 | 是 | 是：`Verify-ToolSurface.py --live=artifacts/bin/JoinCode/Debug/net10.0` 退出码 0 |

## 验证记录

- `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed`：退出码 0，240 个项目通过（用时 01:37.60；日志 `.xxx/logs/build_domaingate5.txt`、`.xxx/logs/build/20261224-005703-full.log`）。
- `dotnet test modules\cognition\hands_api_tests\Hands.Api.Tests.csproj --no-restore --no-build --filter "FullyQualifiedName~WebDomainGateTests|FullyQualifiedName~WebServiceTests|FullyQualifiedName~WebServiceBinaryContentTests"`：25 通过 / 0 失败（日志 `.xxx/logs/test_domaingate3.txt`）。
- `dotnet test modules\cognition\hands_api_tests\Hands.Api.Tests.csproj --no-restore --no-build`：408 通过 / 1 跳过（既有 `SubAgent_E2E_RealDuckDuckGo_FetchesAndExtractsResults`） / 0 失败（日志 `.xxx/logs/test_handsapi_all.txt`）。
- 门禁：`Verify-FeatureFlagCatalog.py`、`Verify-ToolSurface.py --live` 退出码 0；`Sync-OrgReferenceDocs.py` 重新生成参考文档（`docs/reference/params.md` 更新）。

## 真机验收记录（2026-12-24）

- 环境：本地 Windows，`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`。
- `jcc.exe mcp_call web_to_markdown url="https://example.com" --trust --json`：退出码 0。日志先出现 `Services.Web.DeepSeekFetchProvider` 调用 DeepSeek Fetch 401，随后回退本地抓取管道，经 `WebDomainCheckMiddleware` 门闸链后成功返回 `{"ok":true,"data":"This domain is for use in documentation examples without needing permission. ...","schema_version":"1"}`；原始输出 `.xxx/logs/acc_web_to_markdown_gate.txt`。
- 结论：DI 能解析 `IEnumerable<IWebDomainGate>` 并注入 `AnthropicDomainGate`，门闸链与抓取管道正常；工具说明与提供方链无新增专属文案。