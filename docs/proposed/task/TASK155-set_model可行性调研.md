# TASK155 — `set_model` 可行性调研（只调研，不动代码）
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 承接 [TASK143](TASK143-SDK控制协议权限模式子集.md) §6.1「`set_model`：换模型需 Rehydrate，单独立项」
> 与 [TASK148](TASK148-SDK输入侧控制面骨架.md) §5.1。
> 基准：`w2` = `origin/main` = `2f23c2b6b`；基准侧源码 `D:\project\claude-code-rust\claude-code-rev-main\src`。

## 1. 要回答的三个问题

1. 基准侧 `set_model` 到底做什么？（协议形状 + 生效语义）
2. 本仓有没有**运行时换模型**的能力（不重建会话，下一轮生效）？
3. 若接 `set_model`，成本与风险是什么？

## 2. 基准侧（取自源码，不自造）

协议（`entrypoints/sdk/controlSchemas.ts:138-147`）：

```ts
SDKControlSetModelRequestSchema = z.object({
  subtype: z.literal('set_model'),
  model: z.string().optional(),   // 可缺省
}).describe('Sets the model to use for subsequent conversation turns.')
```

处理（`cli/print.ts:2933-2944`）：

```ts
} else if (message.request.subtype === 'set_model') {
  const requestedModel = message.request.model ?? 'default'
  const model = requestedModel === 'default' ? getDefaultMainLoopModel() : requestedModel
  activeUserSpecifiedModel = model
  setMainLoopModelOverride(model)
  notifySessionMetadataChanged({ model })
  injectModelSwitchBreadcrumbs(requestedModel, model)
  sendControlResponseSuccess(message)      // 空载荷
}
```

要点：
- **不重建会话**，只设一个「主循环模型 override」，**后续回合生效**；
- `model` 缺省等价于 `"default"`，`default` 解析成供应商默认模型；
- 成功应答是空载荷；还会注入一条「模型切换面包屑」进对话上下文；
- 语义上不校验模型是否存在（由下一次请求的 API 报错兜底）。

## 3. 本仓现状（三层证据）

### 3.1 协议层：bridge 有 `set_model`，但回调是空操作

`modules/services/bridge/messaging/BridgeMessaging.cs:160`：

```csharp
case "set_model": {
    var model = ...;
    handlers.OnSetModel?.Invoke(model);   // 全仓没有任何地方给 OnSetModel 赋值
```

`grep OnSetModel` 只命中 bridge 内部透传与一个断言「默认 null」的测试 —— **CLI 从未接线**。
所以 bridge 协议面的 `set_model` 同样是空操作，和 TASK143 之前 `set_permission_mode` 的处境**不同**
（那个是真有实现，只是 SDK 输入面没接）。

### 3.2 命令层：`/model` 是完整的「应用链」，但只到内存 + 磁盘

`modules/composition/slash/ai/model/ModelCommand.cs::ApplyModelSwitchAsync`（`:227-271`）五步：

1. `IFastModeService.SetPrimaryModel(modelId)` —— 只改 actor 内存字段（`FastModeService.cs:82-85`）
2. `IConfigurationService.SetAsync("model", modelId)` —— 写 settings.json + 内存缓存 + `SettingChanged` 事件
3. Fast Mode 自动关闭（新模型不支持时）
4. Effort 自动降级（max 不支持时）
5. `HonestyNotice.PrintAfterModelSwitchAsync` —— 诚实提示，**内部才调用 `goalEngine.RehydrateAsync`**

> **纠正 TASK143 的表述**：`Rehydrate` 不是「换模型的机制」，而是换模型后「目标台账状态要先恢复、清单只列未完成项」
> 的诚实提示步骤（`modules/composition/slash/ai/model/HonestyNotice.cs:44-49`）。把它当成换模型的前置条件，
> 会让这个任务看起来比实际更不可行。

### 3.3 请求层：模型读的是 `ProviderConfig.ModelId`，且无人运行时改它

`modules/llm/core/adapters/llm/query_services/openai/OpenAIQueryService.cs:274`：

```csharp
var modelId = Config.ModelId;                       // Config 是构造时注入的 ProviderConfig 引用
if (settings?.FastMode == true && !string.IsNullOrEmpty(settings.FastModelId))
    modelId = settings.FastModelId;                  // 只有「快速模式」会覆盖
```

- `ProviderConfig.ModelId` 是 `{ get; set; }`（可变），理论上改它下一轮就生效；
- 但**全仓没有运行时写 `Provider.ModelId` 的代码**（`grep "Provider.ModelId ="` 为空，
  `VendorCommand` 是构造新配置而非改旧实例）；
- `ConfigurationService.SetAsync` 只更新自己的内存缓存 + 磁盘，**不回写 `WorkflowConfig.Provider`**；
- `ISettingsChangeApplier`（配置热重载）只有接口和测试，**没有生产实现**；
- `grep IFastModeService` 在 `modules/llm`、`modules/cognition` 下**零命中** —— 请求层完全不认识主模型状态。

三条合起来：`/model` 改的是「内存态 + 磁盘」，**下一轮请求读的是另一个源**。按代码推导，运行时切换
对后续请求不生效（下次启动才生效）。

### 3.4 实测（`task148_interrupt_probe.py --scenario model-switch`）

流程：第一轮对话 → 发 `/model gpt-4o` → 第三轮对话，抓服务端收到的请求体 `model` 字段。

```
[probe] 请求 model 序列 = ['gpt-4o-mini', 'gpt-4o-mini']
[probe] 运行时切模型未生效（期望：首轮 gpt-4o-mini → /model gpt-4o → 末轮 gpt-4o）
```

**证据边界（必须如实记录）**：本轮实验环境里命令侧的「当前供应商」解析为 `sensenova`
（`/model` 把 `vendor.sensenova.model` 写成了 `gpt-4o`），而请求侧由 `JCC_VENDOR=openai` 驱动 ——
命令写到了 A 供应商、请求走的是 B 供应商。因此**这条实测不能单独证明「同供应商下也不生效」**。
它能证明的是：`/model` 的写入路径与请求读取路径是两套配置入口，天然容易分叉。

真正支撑结论的是 §3.3 的静态证据（无运行时写入点 + 请求层不认识 FastModeService），
实测只是旁证。要拿到「同供应商下」的判决性证据，需要一条能在 CLI 里切供应商再切模型的实验路径 ——
列为后续验证项，不作为本轮结论依据。

## 4. 结论

### Q1 基准侧 `set_model` 做什么
一次模型 override + 元数据通知 + 面包屑，后续回合生效，不重建会话，成功空载荷。

### Q2 本仓有没有运行时换模型能力
**没有打通。** 有「设置模型」的动作（`/model`、`FastModeService`、settings.json），
但请求层读的是另一个源（`ProviderConfig.ModelId`），两者之间没有同步点。
`bridge` 的 `set_model` 回调也是空的。**这不是「差一个 handler」，是差一条能力。**

### Q3 接入成本与风险
协议与 handler 极轻（TASK148 的骨架已把它降到「注册一个 handler」），
真正的工作量在**让运行时换模型真正生效**，两种方案：

| 方案 | 做法 | 成本 | 风险 |
|------|------|------|------|
| **A（推荐）** | 请求构造时读权威模型：`CreateRequest` 的 `Config.ModelId` 改成「先问模型选择服务，再回落 Config」；`set_model` handler 调同一应用链（内存+持久化+降级+诚实提示） | 中：动 `QueryServiceBase`/`OpenAIQueryService`/`AnthropicQueryService`/`ResponsesQueryService` 四个协议实现，需全仓编译 + 单发/TUI/bridge 三入口回归 | 影响所有请求路径；模型不存在时必须在 handler 回 error，不能假装成功 |
| **B** | `set_model` handler 重建 query service / provider | 高 | 等于重建会话，与基准语义不符（基准明确「subsequent turns」，不重建） |

方案 A 的额外必须项：
1. `default` → 供应商默认模型（`IModelCatalog.GetDefaultModelForProvider`，`/model default` 已有同款逻辑）；
2. 模型未注册（GRD016）→ 回 `control_response.error`（不能 success，否则下一轮请求必炸）；
3. 能力降级（fast/effort）+ 诚实提示（含 goal Rehydrate）复用 `/model` 的链，不要重写；
4. 面包屑注入（基准会往对话里插一条切换记录）—— 本仓对应物要单独确认，否则上下文里缺一条解释。

## 5. 建议的下一步

1. 先做**能力**：一个 `IModelSelectionService`（或在现有 `IFastModeService` 上加消费约定），
   让四个 QueryService 每轮读它；单测锁「切换后下一轮请求用新模型」。
2. capability 打通后再接 `set_model` handler（协议层几乎零成本）。
3. 补一条「同供应商下 /model → 下一轮请求」的真机证据，替换 §3.4 的旁证。

## 6. 本轮不做

- 不改任何生产代码（本轮是调研）。
- 不接 `set_model`（能力未打通前接就是自造协议：客户端以为切了，实际没切）。
- 不处理 `set_max_thinking_tokens` / `initialize` / 多模态（同属「能力先行」类）。

## 7. 落点回填（TASK150 已完成）

调研的两条判断在实现里被证实，且改动面比预期更小：

1. **不需要新增 `IModelSelectionService`**，也不必改四个 QueryService —— `IQueryService` 持有的
   `ProviderConfig` 就是 `WorkflowConfig.Provider` 同一实例（`ServiceRegistration.Kernel.cs:15`），
   而 `ProviderConfig.ModelId` 是可变属性。于是「能力」这件事收敛成一处：`FastModeService.SetPrimaryModel`
   在调用线程原地写回该实例。
2. **顺带发现并修正**：`/vendor` 走的是 `config with { Provider = ... }`（造新对象），
   所以切供应商对请求也从未生效；已与 TUI 同口径改为原地改（端点/协议仍是 init-only，需重启，见 TASK150 §6.1）。
3. 真机证据已按 §5.3 补上：服务端观测到的请求模型序列
   `['gpt-4o-mini', 'gpt-4o', 'gpt-4o', 'gpt-5.6-sol']`，替换了 §3.4 的旁证。

实现与验收见 [TASK150](TASK150-运行时换模型与set_model接入.md)。方案 A 的三条「额外必须项」
里，第 1、2 条已完成（default 解析、未注册拒绝）；第 3、4 条记录为残余缺口（§6.2–§6.4）。
