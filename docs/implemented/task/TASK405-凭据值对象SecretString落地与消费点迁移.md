# TASK405 — 凭据值对象 SecretString 落地与消费点迁移

- 状态：已完成
- 日期：2027-01-01
- 对应条例：TASK396（非 ID 原始类型强类型化盘点与分批实施建议）§7.4 与附录 B.2

## 1. 问题边界

TASK396 将「凭据」列为非 ID 原始类型中存量最高、误泄漏代价最大的一类：OAuth 访问令牌、刷新令牌、供应商 API Key、Bridge JWT/AES 密钥、SSE 认证 Token、SSH 私钥与口令长期以裸 `string` 在接口、配置对象与日志参数间流转，`ToString()`/字符串插值/结构化日志参数任一处误传就会把明文写进日志或异常消息；同时同一语义（空凭据、JSON 裸字符串、值相等）在各消费点重复手写判断。

本任务在 `abstractions_primitives_shared/values` 落地凭据值对象 `SecretString`，并按 TASK396 B2 P1 批次把互不冲突的凭据消费点迁移到该类型；跨协议/跨配置文件边界 DTO 保持 `string`，在边界处显式 `Reveal()` 或 `From(...)` 转换。

## 2. 改动

| 项 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| 值对象 `SecretString` | 新建 `modules/abstractions/abstractions_primitives_shared/values/SecretString.cs`：`readonly record struct`，私有 `string? _value` 与私有构造；`From(string?)`（null/空串归一化为 `Empty`，其余原样保留不裁剪）、`Parse`（null 抛 `ArgumentNullException`）、`TryParse`（null 返回 false）、`Reveal()` 唯一取明文、`IsEmpty`、`Empty`、`Masked = "***"`、`ToString() => Masked`、`[DebuggerDisplay("{DebugDisplay,nq}")]` 脱敏；无到 `string` 的隐式转换；`SecretStringJsonConverter` 继承 `StringValueJsonConverter<SecretString>`，JSON 线上格式为裸字符串明文（null 反序列化为空凭据，非字符串 token 抛 `JsonException`） | `TypedValueJsonContractTests` 新增 `SecretStringRef` 契约 6/6 通过（字面量保留与空归一、Parse/TryParse、值相等且无隐式转换、ToString/DebuggerDisplay 脱敏、JSON 明文往返与空串、非字符串 token 抛 `JsonException`）；`Verify-PrimitiveCatalog.py` 值对象模板 19 个通过 | 已完成 |
| 登记表与模板门禁 | `resources/jcca/primitive_catalog.yaml` 登记 `SecretString`（`kind: secret`）；`Verify-PrimitiveCatalog.py` 模板兼容「Value 属性或 Reveal() 方法」取值形态，并对 `SecretString` 追加专项断言：必须有 `[DebuggerDisplay(`、`ToString` 必须返回脱敏 `Masked`、禁止公开 `Value` 属性 | `Verify-PrimitiveCatalog.py` 通过：值对象模板 19 个、登记表一致、准入与重复解析通过、原始类型声明基线 21 类 12880 处对账通过 | 已完成 |
| OAuth TokenStorage 迁移 | `OAuthToken.AccessToken` → `required SecretString`，`RefreshToken` → `SecretString?`（`TokenType` 保持 string）；`OAuthClient.MapToOAuthToken` 在响应边界 `SecretString.From(...)`（空 refresh 归一为 null）；`TokenRefreshEventArgs.RefreshToken` → `SecretString?`；`OauthRefreshCommand` 按 `SecretString?` 判空并在 `IOAuthClient.RefreshTokenAsync` 边界 `Reveal()`；`BridgeMainCommand.GetAccessTokenAsync` 出口 `Reveal()`；`OauthRefreshCommandTest` 3 处 `OAuthToken` 初始化改 `SecretString.From(...)`，Moq 断言仍按明文 `"refresh-secret"` 验证边界 | `Composition.Tests`（`OauthRefreshCommandTest`）通过；`Host.Tests`（`BridgeMainCommandGuardIntegrationTests` 3 处初始化同步 `SecretString.From`）13/13 通过；`OAuthTokenJsonContext` 源生成构建通过并保留裸字符串落盘格式 | 已完成 |
| VendorProfile 迁移 | `VendorProfileInput.ApiKey` → `SecretString`（默认 `Empty`）；`VendorProfileStore.SaveCustomAsync` 仅在落盘校验边界 `input.ApiKey.Reveal().Trim()`；`VendorCommand.Custom` 两处构造与 `DshLoginGuideCatalog.SaveCustomAsync` 用 `SecretString.From(...)` 包装命令行/Web 请求字符串；`VendorProfileStoreTests` / `VendorCommandTest` 辅助工厂同步 | `Guard.Config.Tests`（`VendorProfileStoreTests`）7/7、`Composition.Tests`（`VendorCommandTest` 等）合计 39/39 通过；`VendorConnectionTestRequest.ApiKey`/`DshVendorSaveArgs.ApiKey` 仍为 string 边界 | 已完成 |
| BridgeConfig 迁移 | `BridgeConfig.JwtSecretKey` / `EncryptionKeyBase64` / `ApiKey` → `SecretString`（默认 `Empty`）；`BridgeJwtService` 与 `WorkSecretStore` 按 `configured.IsEmpty` 判空并 `Reveal()`，空/缺省仍走随机密钥分支；`BridgeApiOptions(BridgeConfig)` 在 JSON DTO 边界 `config.ApiKey.Reveal()`（`BridgeApiOptions.ApiKey` 保持 `string?`）；`WorkSecretStoreTests` / `BridgeJwtServiceTests` / `BridgeIntegrationTests` / `BridgeExtensionHandlersTests` 7 处赋值改 `SecretString.From(...)` | `Bridge.Tests` 相关 4 类 64/64 通过 | 已完成 |
| SSE 与 SSH 迁移 | `SseTransportConfig.AuthToken` → `SecretString?`，`SseAgentTransport` POST/GET 两处仅 `is { IsEmpty: false }` 时 `Reveal()` 组装 Bearer 头（空/未设置不再发送空 Bearer）；`SshSessionConfig.PrivateKey` / `Passphrase` / `Password` → `SecretString?`；`SshSession.AddAuthArgsAsync` 两分支按 `is { IsEmpty: false }` 解包并 `Reveal()` 写入临时 keyFile / `SSHPASS`；`SshForwardedPort` 私钥分支同步判空 | 全仓 Build-AllDomains 242 项目通过；`Passphrase` 仓库内仍无消费点（仅类型迁移，未补接线） | 已完成 |
| AgentHubServer 运行态 Key 链迁移 | `ResolvedApiKey.Key` → `SecretString`（`IsEmpty => Key.IsEmpty`）；`_rejectedKeys` → `ConcurrentDictionary<string, SecretString>`；`ResolveApiKeyForEntry` / `ResolveApiKey` 返回 `SecretString`；`FetchModelsForProviderAsync`、`ForwardChatRequestAsync`、`IsKeyRejected`、`MarkKeyRejected` 参数改 `SecretString`，HTTP 头（`x-api-key` / `Authorization: Bearer`）在发送边界 `Reveal()`；被拒判定用 `SecretString` 值相等（与旧 `StringComparison.Ordinal` 语义一致）；日志仅输出「已配置/未配置」 | `Hub.Tests` 66/66 通过（真实 HttpListener + mock 上游头断言） | 已完成 |
| 基线更新 | `python non_deliverables_tools/scripts/Verify-PrimitiveCatalog.py --write-baseline` 写回 `non_deliverables_tools/baselines/primitive-baseline.txt` | 「凭据」类 526 处/228 文件 → 514 处/222 文件；总量 12892 → 12880 处 | 已完成 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `SecretString` 值对象 + `SecretStringJsonConverter`（脱敏 ToString/DebuggerDisplay、Reveal 唯一取值、JSON 裸字符串明文） | `Abstractions.Primitives.Shared/values`；所有凭据消费点 | 是 | 是（`TypedValueJsonContractTests` 6/6；探针 `.xxx/task405/secretprobe` 真机输出：`[tostring] ***`、`[interpolate] token=***`、`[debugger-display] runtime=***`、`[ilogger] oauth token=*** refresh=***`、`[log-leak] leaked=False`、`[json-boundary] {"accessToken":"sk-canary-405-PLAINTEXT",...}`、`[json-roundtrip] access=True refresh=True empty=True`） |
| 值对象模板与登记表门禁 | `resources/jcca/primitive_catalog.yaml`、`Verify-PrimitiveCatalog.py` | 是 | 是（模板 19 个通过；`SecretString` 专项断言 DebuggerDisplay/ToString 脱敏/禁止公开 Value；基线 21 类 12880 处对账通过） |
| OAuth 凭据链 | `OAuthToken`（`OAuthClient.MapToOAuthToken` / `TokenRefreshScheduler` / `OauthRefreshCommand` / `BridgeMainCommand`） | 是 | 是（`OauthRefreshCommandTest` + `VendorCommandTest` 合计 39/39；`BridgeMainCommandGuardIntegrationTests` 13/13） |
| 供应商自定义输入凭据 | `VendorProfileInput.ApiKey`（`VendorProfileStore.SaveCustomAsync` / `VendorCommand.Custom` / `DshLoginGuideCatalog`） | 是 | 是（`VendorProfileStoreTests` 7/7；`VendorCommandTest` 包含在 39/39；NativeGui.Core 全仓编译通过） |
| Bridge 密钥配置 | `BridgeConfig` 三凭据（`BridgeJwtService` / `WorkSecretStore` / `BridgeApiOptions`） | 是 | 是（`Bridge.Tests` 相关 4 类 64/64） |
| SSE 与 SSH 凭据 | `SseTransportConfig.AuthToken`、`SshSessionConfig` 三凭据（`SseAgentTransport` / `SshSession` / `SshForwardedPort`） | 是 | 是（全仓 Build-AllDomains 242 项目 0 错误；`Transport.Impl.Tests`/`Infrastructure` 编译通过，无直接凭据单测） |
| Hub 运行态 API Key 链 | `ResolvedApiKey` / `AgentHubServer`（Catalog / Requests / 被拒登记） | 是 | 是（`Hub.Tests` 66/66） |

## 4. 已执行验证（2027-01-01）

- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`（Fast，Debug）→ 通过 242 个项目，用时 01:49.83，日志 `.xxx/logs/build/20270101-020810-full.log`。
- 相关单测（`--no-build`）：
  - `dotnet test test/unit/abs.core.tests/Abs.Core.Tests.csproj --filter "FullyQualifiedName~SecretString"` → 通过 6，失败 0。
  - `dotnet test modules/guard/guard_config_tests/Guard.Config.Tests.csproj --filter "FullyQualifiedName~VendorProfileStoreTests"` → 通过 7，失败 0。
  - `dotnet test modules/composition/composition_tests/Composition.Tests.csproj --filter "FullyQualifiedName~OauthRefreshCommandTest|FullyQualifiedName~VendorCommandTest"` → 通过 39，失败 0。
  - `dotnet test test/unit/host.tests/Host.Tests.csproj --filter "FullyQualifiedName~BridgeMainCommandGuardIntegrationTests"` → 通过 13，失败 0；`--filter "FullyQualifiedName~BridgeBuilderGuardServicesTests|FullyQualifiedName~InitCommandTests"` → 通过 27，失败 0。
  - `dotnet test modules/services/bridge_tests/Bridge.Tests.csproj --filter "FullyQualifiedName~WorkSecretStoreTests|FullyQualifiedName~BridgeJwtServiceTests|FullyQualifiedName~BridgeExtensionHandlersTests|FullyQualifiedName~BridgeIntegrationTests"` → 通过 64，失败 0。
  - `dotnet test modules/services/hub_tests/Hub.Tests.csproj` → 通过 66，失败 0（16 s）。
- 日志脱敏真机探针 `.xxx/task405/secretprobe`（独立 `Directory.Build.props` 切断仓内构建继承，`ProjectReference` 真实 `Abstractions.Primitive.Shared` 工程 + `Microsoft.Extensions.Logging` 10.0.9，Debug 运行），原样输出：

```
[tostring] ***
[interpolate] token=***
[format] token=***
[equality] same=True empty=True
[debugger-display] template={DebugDisplay,nq} runtime=***
[ilogger] Information: oauth token=*** refresh=***
[ilogger] Error: open failed for key=***
[json-boundary] {"accessToken":"sk-canary-405-PLAINTEXT","refreshToken":"refresh-canary-405","empty":""}
[json-roundtrip] access=True refresh=True empty=True
[log-leak] leaked=False
[reveal] sk-canary-405-PLAINTEXT
```

  结论：`ToString`/字符串插值/`string.Format`/`DebuggerDisplay`/`ILogger` 结构化参数全部输出 `***`，日志行内不含 canary 明文（`leaked=False`）；JSON 边界按配置读写需要输出/读回明文裸字符串（`accessToken` 明文往返一致），`Reveal()` 仅在显式调用处返回明文。
- 门禁：`Verify-PrimitiveCatalog.py` 通过（19 个值对象、登记表一致、基线 21 类 12880 处）；`Verify-ConstClassification.py` 399 项在册通过；`Verify-StyleGate.py` 总计 0；`Verify-LineEndings.py`、`Verify-NoWarnCentralized.py`、`Verify-BuildCoverage.py`、`Verify-GuiHostConfigIo.py`、`Verify-EnvCatalog.py`（199 项）、`Verify-TaskNumbering.py`（398 份任务文档）、`Verify-DocMetadata.py`、`Gen-UserReferenceDocs.py --check`、`Sync-OrgReferenceDocs.py --check`、`Sync-CatalogDocs.py --check` 全部通过（pre-commit 钩子全绿，日志 `.xxx/logs/task405/`）。

## 5. 未验证路径与说明

- `SseAgentTransport` / `SshSessionConfig` / `SshForwardedPort` 无既有凭据单测，本次只由全仓编译覆盖，未新增行为测试；`SshSessionConfig.Passphrase` 在仓库内仍无消费点（仅类型迁移，未补 `ssh` 口令接线）。
- 跨协议/跨文件边界 DTO 保持 `string` 未迁移，转换只发生在边界：`OAuthOptions.ClientSecret`/`OAuthConfig`/`OAuth2TokenResponse`、`BridgeApiOptions.ApiKey`、`VendorConnectionTestRequest.ApiKey`、`DshVendorSaveArgs.ApiKey`、`ProviderConfig`/`ProfileSettings`、MCP 认证配置等。后续批次可继续收口。
- `WorkflowConfig.Bridge` 配置往返未单独起真机配置加载验证，由 `SecretStringJsonConverter` 契约测试与全仓编译覆盖。
- `OAuthTokenJsonContext` 源生成下的旧 `.token` 文件反序列化/写回明文格式未做历史样本回放，由 `SecretString` JSON 契约测试（null/空串/明文往返）覆盖语义。
- `Verify-NullForgivingBudget.py` 仍报 2 个既有文件未登记基线：`modules/llm/agents_tests/agents/worktree/WorktreeMiddlewareOrderAgnosticTests.cs`（1 处）与 `test/unit/abs.core.tests/values/TypedValueJsonParameterizedTests.cs`（18 处）；两者在 HEAD `01850e2ce` 即存在且本批未触碰，属合并遗留债务（同 FIX023 记录的每日门禁滞后问题）。本批修改/新增文件未增加 null-forgiving（`TypedValueJsonContractTests.cs` 新增用例 0 处 `!`）。
