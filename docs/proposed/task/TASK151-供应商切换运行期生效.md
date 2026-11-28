# TASK151 — 供应商切换在运行期生效（任务单，未实施）

> 由 [TASK150](TASK150-运行时换模型与set_model接入.md) §6.1 派生。TASK150 已让 `ModelId` 立即跟随，
> 但 `Protocol` / `Endpoint` / `Definition` 换不动 —— 本文说明为什么不是「再加一行写回」，
> 以及要做需要动什么。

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
