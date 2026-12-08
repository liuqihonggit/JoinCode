# TASK151 — 供应商切换在运行期生效
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 由 [TASK150](TASK150-运行时换模型与set_model接入.md) §6.1 派生。TASK150 已让 `ModelId` 立即跟随，
> 但 `Protocol` / `Endpoint` / `Definition` 换不动 —— 本文先说明为什么不是「再加一行写回」，
> 再记录实施结果与证据。决策见 [ADR 0170](../../implemented/adr/architecture/0170-runtime-provider-switching.md)。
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
| `VendorPickerAssembly.ApplyVendor`（TUI） | 同一条链；返回 `ProviderSwitchResult?` 供调用方展示；拒绝时不写 profile | 1 / 5（进程级见 TASK158） |

单测：`ProviderRoutingQueryServiceTests` 8 条（含「模型变化不重建」「流式与非流式同一条路由」）、
`ProviderSwitchServiceTests` 10 条、`VendorCommandTest` +2（委派/拒绝）、`VendorPickerAssemblyTests` +2。

## 7. 证据（进程级）

```bash
python non_deliverables_tools/scripts/task151_vendor_switch_probe.py --scenario switch
```

探针起一个「两种协议都说」的服务端，记录每个 POST 的路径、关键请求头与请求体里与模型/推理力度
相关的字段，驱动 jcc 跑两轮，中间 `/vendor anthropic`。**配置目录用 `JCC_APP_DATA_FOLDER` 隔离**，
不再把 profile 持久化进用户真实的 `~/.jcc`。

```
[probe] #1 path=/chat/completions model=gpt-4o-mini x-api-key=False
[probe] #2 path=/v1/messages     model=gpt-4o-mini x-api-key=True
PASS 第一轮走 OpenAI 协议路径
PASS 切换后协议实现换成 Anthropic（判决性）
PASS Anthropic 请求带 x-api-key
```

判决性：修复前第二轮必然还是 `chat/completions`（协议实现没换），现在变成 `/v1/messages` 且带上
Anthropic 的认证头 —— 换的是**实现**，不只是字段。

五个场景（2026-11-30 全部 PASS）：

| 场景 | 判据 | 实测 |
|------|------|------|
| `switch` | 协议实现跟随 | `chat/completions` → `/v1/messages` + `x-api-key` |
| `roundtrip` | 回切不是单向（§8.4） | 三条请求 `openai → anthropic → openai` |
| `effort` | max 不支持时降 high（§8.3） | 请求体 `thinking.budget_tokens` 64000 → 32000 |
| `protocol` | 未声明协议在切换期被拒（§8.2） | `/vendor jev` 被拒、模型未变、文案带 `LLM-PROVIDER-DISABLED` |
| `endpoint` | 端点跟随配置（§8.1 / TASK157） | 两个服务端各配一个端点：A 收 `chat/completions`、B 收 `/v1/messages`，A 之后 0 请求 |

回归：`task150_set_model_probe.py`（7/7）与 `--scenario slash`（4/4）、`--scenario fast`（4/4）、
`task156_tui_entry_probe.py`（两个场景）在同一基线上仍全过。

全量：Host.Tests / Llm.Tests / Guard.Config.Tests / Composition.Tests / NativeTui.Host.Tests 全绿；
StyleGate 与基线持平，两个顺序门禁双向一致（具体数字见 §9）。

## 8. 仍未闭合（如实记录）

> 2026-11-30 更新：下面 1 ~ 6 全部闭合（实现 + 进程级证据）。
> 1 由 [TASK157](TASK157-切换时端点按用户配置解析.md) 修完；5 的根因是
> `NodeProfileResolver.ResolveSelf` 根本不应用 excludes，已修（3 条回归测试 + 探针改用正式 `excludes` 复现）。

1. ~~端点只认定义默认值~~ → **已修（TASK157）**。
   - 先让端点**可观测**：`/vendor` 成功输出多一行「实际生效端点」，被 `JCC_ENDPOINT` 钉住时写明来源；
   - 再修**值本身**：新增 `IProviderEndpointSource`（配置层窄契约）+ `SettingsEndpointSource`（装配层实现，
     与启动期同走 `SettingsLoader.LoadAllSourcesAsync` 合并链），`ApplyEndpoint` 改为四级优先
     `JCC_ENDPOINT` > `settings.json` 的 `vendor.<名称>.endpoint` > `definition.DefaultEndpoint` > 协议内置。
   - 判决性证据：探针 `endpoint` 场景两个服务端各配一个端点，切换后请求从 A 换到 B；
     把配置端点分支临时摘掉重跑，B 收到 0 个请求且第二轮 `error_during_execution`（打到协议内置官方地址）。
2. ~~协议未在 profile 声明时是请求期拒绝~~ → **已前置到切换期**。
   `IProtocolEnablement`（配置层契约）+ `ProfileProtocolEnablement`（装配层实现）把
   `LlmProviderDeclaration` 的判定与**措辞**搬到了写回之前；拒绝文案直接取自
   `AssertEnabled` 抛出的异常原文，两处判据同源，不会分叉。单测 6 条 + 探针 `protocol` 场景。
3. ~~effort 降级没有跟着供应商切换~~ → **已补**。`IEffortLevelSetting`（只读写的窄接口）
   转发给请求侧的 `IExecutionSettingsProvider`，不自己存值；`ProviderSwitchService` 在
   `ApplyFastMode` 之后按 `definition.SupportsMaxEffort` 把 `max` 降到 `high`。
   探针 `effort` 场景给出判决性证据 64000 → 32000。
4. ~~回切进程级未做~~ → **已做**。探针 `roundtrip` 场景一条进程验三次切换。
5. ~~profile `excludes` 摘不掉声明型节点~~ → **已修（根因不在 provider 契约）**。
   想用 profile 的正式能力复现「协议未声明」时发现：在外部 `base.yaml` 里加
   `excludes: ["llm-providers:jev"]` 后 `--dump-profile` 里 `jev` 仍在，连中间件节点
   （`crash-snapshot-mw`）一起测也不生效。根因是 `NodeProfileResolver.ResolveSelf`（无 `inherits`
   的根 profile）**完全跳过 excludes 应用**，静默丢弃；抽出 `ApplyExcludes` 给 `ResolveSelf` 与 `Merge`
   共用后修复。验证：3 条回归测试（根 profile 排除 / 无 scope 排除 / 排除不存在的节点不抛）+ 探针
   `protocol` 场景改回正式 `excludes` 仍能复现拒绝。
6. ~~TUI 选择器回调层没有进程级证据~~ → **已补，并修掉一个真 bug**（
   [TASK158](TASK158-TUI选择器回调的进程级证据.md)）。补证据时发现 `/vendor`（无参）在真机里
   **根本不打开选择器** —— 它去执行命令打印清单了。根因是三个装饰器的 `Attach` 传播都按具体类型判断
   （`inner is CommandPickerEngine`），TASK078 在透明化层与选择器层之间插入澄清层后链就断了，
   `CommandPickerEngine._shell` 恒为 null、拦截分支永不成立。改成按能力传播（`IShellAttachable`）后
   修复；单测 3 条 + 探针两场景 11 条（屏幕 / 服务端 / 磁盘三处独立事实互相印证）。

## 9. 回归数字（2026-11-30，含 TASK157 与 excludes 修复）

| 项目 | 结果 |
|------|------|
| Host.Tests | 1489 全绿 |
| Guard.Config.Tests（含切换服务 21 条、端点来源 7 条、profile 解析 17 条） | 1389 全绿 |
| Composition.Tests（含协议判定 7 条、effort 通道 3 条、`/vendor` 输出 14 条） | 1196 全绿 |
| Llm.Tests | 624 全绿 |
| NativeTui.Host.Tests | 186 全绿 |
| StyleGate | 1822，与 HEAD 基线逐项相同（S1:123 / S2:9 / S3:1667 / S5:3 / S6:20） |
| 探针 | `switch` / `roundtrip` / `effort` / `protocol` / `endpoint` 五场景 PASS；`task150_set_model_probe.py` 7/7 |
| 门禁 | ExplicitOrder / RegistrationOrder / ToolParamNames / HonestyChecklist / NodeFactoryCoverage / NodeConsistency / ToolGroupNodes / ToolNodes 全过 |

