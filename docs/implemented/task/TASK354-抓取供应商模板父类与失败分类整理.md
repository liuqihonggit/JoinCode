# TASK354 抓取供应商模板父类与失败分类整理

- 状态：completed
- 日期：2026-12-24
- 关联：[ADR 0246](../adr/component_strategy/0246-web-fetch-provider-template-and-policy-failures.md)、[ADR 0245](../adr/component_strategy/0245-web-domain-gate-abstraction.md)、[TASK353](TASK353-域名安全门闸抽象与供应商实现.md)

## 目标

1. 清理上一轮核对发现的旧实现问题：`DeepSeekFetchProvider` 403 只抛普通异常、LLM 看不到策略拒绝；`SkipRetry=true` 与 DeepSeek 官方 408/429/5xx 重试建议不符；URL 长度校验与错误文案散落在子类。
2. 强化「一个父类 + 多个子类处理供应商差异」：`WebFetchProviderBase` 统一可用性检查、URL 校验、超时、重试退避、HTTP 状态分类与异常包装；子类只实现协议端点/鉴权/DTO/解析并通过钩子覆写差异。
3. 让策略拒绝运行时被 LLM 感知：新增 `WebFetchFailureKind` 与 `WebFetchResult.ProviderName/FailureKind/RetryAfter`，`PolicyBlocked` 在 `WebService` 短路回退，工具诊断输出 `provider` / `failure_kind`。
4. 顺手修复两项旧问题：`DeepSeekSearchProvider` 查询截断从 128 改为官方上限 10000；`ProviderCatalog` 跨类别同名（DeepSeek 同时为 LLM/Search/Fetch）唯一键冲突。
5. 保持域名门闸链与工具声明中立性不回退，文档、门禁、真机验收与提交全部完成。

## 清单

- [x] 新增 `WebFetchFailureKind` 并扩展 `WebFetchResult` 可选尾部字段
- [x] `IWebFetchProvider` 增加 `Priority`
- [x] 重写 `WebFetchProviderBase` 模板（校验 / 超时 / 重试 / 分类 / 异常 / 钩子）
- [x] 精简 `DeepSeekFetchProvider` 子类（端点、鉴权、DTO、403/401/404/空内容/非法 JSON 语义）
- [x] 新增 `WebFetchProvider.MaxAttempts` / `RequestTimeoutMs` / `RetryBaseDelayMs` / `RetryMaxDelayMs` 参数
- [x] `WebService.FetchAsync` 按优先级调度 + `PolicyBlocked` 短路；`WebDomainCheckMiddleware` / `WebFetchMiddleware` 标记失败分类
- [x] `WebToolHandlers` 诊断增加 `provider` / `failure_kind`，策略拒绝附带不要绕过建议
- [x] `DeepSeekSearchProvider` 查询上限 128 → 10000
- [x] `ProviderCatalog` 同名跨类别容错
- [x] 新增/更新测试：`WebFetchProviderBaseTests`、`DeepSeekFetchProviderTests`、`WebServiceTests`、`SearchProvidersTests`、`ProviderCatalogTests`
- [x] 新增 ADR 0246、TASK354，同步 README 计数与 `docs/reference/params.md`

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `WebFetchFailureKind` + `WebFetchResult` 扩展 | `WebFetchProviderBase`、`WebService`、`WebToolHandlers`、中间件 | 是 | 是：全仓 240 项目编译通过；相关测试通过 |
| `WebFetchProviderBase` 模板（可用性/URL/超时/重试/分类/钩子） | `DeepSeekFetchProvider` 及未来供应商子类 | 是 | 是：`WebFetchProviderBaseTests` 7 项通过（重试成功、策略不重试、超时重试耗尽、不可用、非法 URL、HTTP 异常分类、Retry-After、状态映射） |
| `DeepSeekFetchProvider` 子类 + HTTP 语义 | `WebService.FetchAsync` | 是 | 是：`DeepSeekFetchProviderTests` 16 项通过（403→PolicyBlocked 且 1 次调用、401→AuthFailed 且不重试、500→3 次重试 Transient、429→重试成功、非 HTTP URL 不调 API） |
| 提供商链优先级与 `PolicyBlocked` 短路 | `WebService.FetchAsync` | 是 | 是：`WebServiceTests` 10 项通过（PolicyBlocked 短路且本地管道 0 调用、AuthFailed 回退本地管道成功） |
| 参数 `WebFetchProvider.*` | `WebFetchProviderBase` | 是 | 是：`Verify-FeatureFlagCatalog.py` 退出码 0（40 开关 / 6 阈值 / 1182 参数） |
| 工具诊断 `provider`/`failure_kind` | `web_fetch`、`web_to_markdown` | 是 | 是：编译通过；错误文案包含供应商名与 HTTP 状态码，诊断明细结构化 |
| 查询上限与目录同名清理 | `DeepSeekSearchProvider`、`ProviderCatalog` | 是 | 是：长查询不再 128 截断、同名跨类别不抛错，相关测试通过 |
| 真机抓取链路 | `jcc.exe mcp_call web_to_markdown` | 是 | 是：退出码 0，返回 `{"ok":true,...}`；本地管道正常返回 example.com 内容 |

## 验证记录

- `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed`：退出码 0，240 个项目通过（最终日志 `.xxx/logs/build_fetchrefactor_final2.txt`、`.xxx/logs/build/20261224-011831-full.log`）。
- `dotnet test modules\cognition\hands_api_tests\Hands.Api.Tests.csproj --no-restore --no-build`：423 通过 / 1 跳过（既有 `SubAgent_E2E_RealDuckDuckGo_FetchesAndExtractsResults`）/ 0 失败（日志 `.xxx/logs/test_handsapi_fetchrefactor.txt`；筛选相关组 90 项通过，日志 `.xxx/logs/test_fetchrefactor2.txt`，新增 401 回退测试见 `.xxx/logs/test_webservice_fallback.txt`）。
- 门禁：`Verify-FeatureFlagCatalog.py`、`Verify-ToolSurface.py --live`、`Verify-DocMetadata.py`、`Verify-AdrNumbering.py`、`Verify-TaskNumbering.py`、`Verify-JccaRegulation.py`、`Verify-StyleGate.py` 全部退出码 0。

## 真机验收记录（2026-12-24）

- 环境：本地 Windows，`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`。
- `jcc.exe mcp_call web_to_markdown url="https://example.com" --trust --json`：退出码 0，输出 `{"ok":true,"data":"This domain is for use in documentation examples without needing permission. ...","schema_version":"1"}`；`JCC_DEBUGLOG=1` 时管线顺序为 `WebValidationMiddleware > WebSsrfGuardMiddleware > WebCacheCheckMiddleware > WebDomainCheckMiddleware > WebFetchMiddleware > WebContentProcessingMiddleware > WebCacheWriteMiddleware`，门闸与抓取管道正常（日志 `.xxx/logs/acc_web_to_markdown_fetchrefactor.txt`）。
- 供应商策略拒绝短路与 401 回退由单元测试覆盖（真实 API 403 需有效 DeepSeek Key，本机仅有无效 Key 无法触发；已用 mock 403 验证 `PolicyBlocked` 仅请求 1 次且不进入本地管道，mock 401 验证回退本地管道成功）。