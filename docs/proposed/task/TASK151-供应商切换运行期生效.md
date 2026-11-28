# TASK151 — 供应商切换在运行期生效

> 由 [TASK150](TASK150-运行时换模型与set_model接入.md) §6.1 派生。TASK150 已让 `ModelId` 立即跟随，
> 但 `Protocol` / `Endpoint` / `Definition` 换不动 —— 本文先说明为什么不是「再加一行写回」，
> 再记录实施结果与证据。决策见 [ADR 0170](../adr/0170-runtime-provider-switching.md)。
> 状态：已实施（2026-11-28），真机探针 PASS。

## 1. 现象

会话内执行 `/vendor anthropic`（或 TUI 的供应商选择器）后：

- `WorkflowConfig.Provider.Vendor` / `ModelId` 已改（TASK150 起原地写，请求层能看到）；
- 但下一轮请求仍发往**启动时那个供应商**的协议与端点，只是模型名换成了新供应商的默认模型。

结果比「没生效」更糟：请求带着 A 供应商的模型名打到 B 供应商的端点。真实 API 会返回
「model not found」，看起来像 CLI 坏了。

## 2. 为什么改不动（结构性证据）

| 事实 | 位置 | 含义 |
|------|------|------|
| `IQueryService` 在 **DI 解析期一次性**构造：`AddSingleton<IQueryService>(sp => CreateQueryService(sp, providerConfig))`，`CreateQueryService` 里按 `providerConfig.ProtocolKind` 选实现 | `modules/llm/core/dependency_injection/ServiceRegistration.cs:84-114` | 「用哪个协议实现」是启动决策，不是一个字段 |
| `IQueryService` 被 **17 处**构造函数注入 | `grep "IQueryService queryService"` | 换实例需要重建这些消费者，不是换一个引用 |
| `ProviderConfig.Protocol` / `Endpoint` / `Definition` 是 `init`-only | `ProviderConfig.cs:20/35/65` | 原地改供应商也补不上这三项 |
| `Definition` 由 `ConfigLoader` 在加载时注入，`QueryServiceBase` 缺它直接抛 | `QueryServiceBase.cs:46` | 运行期必须能重新解析出目标供应商的定义 |

`IQueryService` 实现有 **12 个**（含 Azure/Agnes/Jev/Responses/Pipe/Hub/Fallback 装饰器），
所以「原地改配置」不足以切协议 —— 必须换掉实现本身。

## 3. 方案（推荐：路由型 QueryService）

```
QueryEngine ──► ProviderRoutingQueryService ──► 按 provider 身份指纹缓存 inner
                       │                          ├─ OpenAIQueryService
                       │ 指纹 = (Vendor, Protocol, Endpoint, ApiKey?, Definition.Identity)
                       │                          ├─ AnthropicQueryService
                       └─ 指纹变了 → 用新 ProviderConfig 重建 inner（复用 QueryServiceFactory）
```

要点：

1. `ProviderConfig` 的 `Protocol`/`Endpoint`/`Definition` 改为可写（或在 `WorkflowConfig` 上加
   `ApplyVendor(ProviderConfig)`，由唯一一处解析 vendor → 四项）；解析点复用
   `SettingsLoader` + `IProviderDefinitionRegistry`，不新增第二套映射。
2. `/vendor` 与 TUI 选择器都调这一个入口；写完后 `Generation++`，路由在下一轮请求重建 inner。
3. **pipe 模式必须绕过**（`JCC_PIPE`/Hub 下 `IQueryService` 是 `PipeQueryService`，不该被路由）。
4. 与 `WrapWithFallback` 的关系：路由放在 fallback **内层**（每轮重建的是真实现，fallback 保持一层）。
5. 需要 ADR：这改变了「协议在启动期固定」这条隐含契约，影响 GUI（`EngineApplicationBuilder`）与 hub。

## 4. 验收方式（先写红测试，再实施）

| # | 判据 | 方法 |
|---|------|------|
| 1 | 切供应商后下一轮请求打到新端点 | 两个 mock 服务端（OpenAI 兼容 + Anthropic 形），记录各自收到的请求；`/vendor` 后第二轮必须命中新服务端 |
| 2 | 回切能用 | 再切回原供应商，第三轮回到第一个服务端 |
| 3 | 指纹不变时不重建 | 连续两轮同供应商 → inner 构造次数 == 1（计数器断言） |
| 4 | pipe 模式不路由 | `AddKernelWithPlugins(providerConfig, pipeConfig)` 下 `IQueryService` 仍是 `PipeQueryService` |
| 5 | 失败可归因 | 目标供应商缺少 API Key / 定义时，回一条可读错误而不是发到旧端点 |

## 5. 不做时的最小诚实行为（TASK150 已落地）

`/vendor` 原地改 `Vendor`/`ModelId`，并在输出里明说「协议与端点仍按启动时的配置发请求，重启后完全生效」。
用户至少知道要重启，而不是对着一个 model-not-found 猜。

## 6. 实施结果（2026-11-28）

| 文件 | 改什么 | 对应判据 |
|------|--------|----------|
| `ProviderConfig.cs` | `Protocol` / `Endpoint` / `Definition` 由 `init` 改 `set` | 前提：原地写才有得谈 |
| `IProviderSwitchService.cs`（新） | 切换契约 + `ProviderSwitchResult`（`Error` 非空即未生效） | 5 |
| `ProviderSwitchService.cs`（新，guard） | 六项一次写齐：Vendor / Protocol / Endpoint / Definition / ModelId / ApiKey；`JCC_PROTOCOL`/`JCC_ENDPOINT` 显式设置时不覆盖；API Key 解析不到就**清空 + 提示**，绝不把旧供应商的密钥发到新端点；fast mode 不支持的模型自动关闭并同步主模型台账 | 1 / 5 |
| `ProviderRoutingQueryService.cs`（新，llm） | 按 (Vendor, Protocol, Endpoint, ApiKey, Definition) 指纹重建内层；`ModelId` **不入指纹**（切模型靠每轮读，不重建） | 1 / 3 |
| `ServiceRegistration.cs`（llm） | 非 pipe 路径注册 `WrapWithFallback(router)`，pipe 路径原样；拆出 `CreateQueryServiceCore`（不带 fallback 装饰器） | 3 / 4 |
| `VendorCommand.cs` | 生产路径调切换服务；拒绝时**不写 profile**、原样打印原因；装配缺切换服务时降级为旧行为并保留「重启后完全生效」提示 | 1 / 5 |
| `VendorPickerAssembly.ApplyVendor`（TUI） | 同一条链；返回 `ProviderSwitchResult?` 供调用方展示；拒绝时不写 profile | 1 / 5 |

单测：`ProviderRoutingQueryServiceTests` 8 条（含「模型变化不重建」「流式与非流式同一条路由」）、
`ProviderSwitchServiceTests` 10 条、`VendorCommandTest` +2（委派/拒绝）、`VendorPickerAssemblyTests` +2。

## 7. 证据（进程级）

```bash
python non_deliverables_tools/scripts/task151_vendor_switch_probe.py
```

探针起一个「两种协议都说」的服务端，记录每个 POST 的路径与关键请求头，驱动 jcc 跑两轮，中间 `/vendor anthropic`：

```
[probe] 请求#1 path=/chat/completions
  [probe] path=/v1/messages x-api-key=True anthropic-version=2024-10-22
[probe] PASS
```

stderr 同步可见 `已切换供应商: openai → anthropic（默认模型: claude-sonnet-5）`。

判决性：修复前第二轮必然还是 `chat/completions`（协议实现没换），现在变成 `/v1/messages` 且带上
Anthropic 的认证头 —— 换的是**实现**，不只是字段。

回归：`task150_set_model_probe.py`（7/7）与 `--scenario slash`（4/4）在同一基线上仍全过，
说明套上路由层没有打断 TASK150 的「每轮读同一实例」链路。

全量：Host.Tests 1481 / Llm.Tests 624 / Guard.Config.Tests 1371 / Composition.Tests 1181 /
NativeTui.Host.Tests 186，全绿；StyleGate 1821（= 基线），两个顺序门禁双向一致。

## 8. 仍未闭合（如实记录）

1. **端点跟随只有单测证据。** 探针把 `JCC_ENDPOINT` 钉在本地 mock（这也是 `ApplyEndpoint` 的保留分支），
   所以进程级只能证明「协议/实现 + 认证头」换了，端点没换是**设计如此**。两个变量不能在同一进程里同时验。
2. **协议未在 profile 声明时是请求期拒绝，不是切换期拒绝。** `LlmProviderDeclaration.AssertEnabled`
   在 LLM 层（guard 看不到），所以 `/vendor` 会先成功、下一轮请求才报
   `[LLM-PROVIDER-DISABLED] ... 处置: 在 profiles 补节点声明`。要提前到切换期需要把声明契约下沉到配置层。
3. **effort 降级没有跟着供应商切换做。** `set_model` 那条链有 `SupportsMaxEffort` 降级；
   `/vendor` 换了主模型后若仍停在 `max`，要等下一次 `/model` 或 `/effort` 才修正。
4. **回切（判据 2）由扫描不到的服务端验证缺席。** 探针只切一次；回切在单测层面覆盖
   （同一实例连切两次，指纹每次变），进程级未做第二个 mock。
