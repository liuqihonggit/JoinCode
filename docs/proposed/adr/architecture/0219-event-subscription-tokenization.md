# 0219. 事件订阅 token 化 — 禁止 `event += / -=`，统一 Set / Subscribe 凭证

> 状态：proposed（生产档 JCC9313/JCC9314 已升 error 并合并；P4 测试路径观察档与真机 jcc.exe 验收完成后转 implemented，见 [TASK295](../../task/TASK295-事件订阅token化与弱事件移除.md)）
> 日期：2026-12-18
> 决策者：项目负责人（用户指令 2026-12-18：提升项目严格程度，去掉之前的设计，弱事件全部不要，任何事件 `+=` / `-=` 都不要）
> 相关：[ADR 0098](../../../implemented/adr/architecture/0098-plugin-system-fusion-actor-effectscope.md)（弱事件部分被本文取代）· [ADR 0205](../../../implemented/adr/engineering_ci_test/0205-analyzer-feature-switches-and-ratchet.md)（分析器开关与严格度棘轮）· [ADR 0207](../../../implemented/adr/engineering_ci_test/0207-ai-guided-diagnostics-contract.md)（AI 引导式诊断）· [ADR 0194](../../../implemented/adr/engineering_ci_test/0194-test-only-key-points-policy.md)（只守关键点）· [ADR 0080](../../../implemented/adr/engineering_ci_test/0080-manual-exe-testing-guide.md)（真机验收）

## 行为流程图

```mermaid
flowchart TD
    A["开发者写出事件订阅<br/>obj.Event += Handler / obj.Event -= Handler"] --> B{"事件声明来自哪里？"}
    B -->|"本解决方案源码"| C["JCC9313<br/>禁止 event 订阅语法"]
    B -->|"BCL / 第三方框架"| D["只在 FrameworkEventAdapter 适配器层订阅<br/>业务代码使用适配器返回的 token"]
    C --> E{"消费者数量？"}
    E -->|"单个（覆盖语义）"| F["SetXxxHandler(handler)<br/>私有委托字段 = handler"]
    E -->|"多个（多播）"| G["SubscribeXxx(handler)<br/>返回 IDisposable 凭证"]
    G --> H{"凭证是否被持有？"}
    H -->|"字段 / 局部 / 属性 / using"| I["合法：Dispose 即取消"]
    H -->|"裸调用 / `_ =` / 丢弃"| J["JCC9314<br/>订阅凭证不得丢弃"]
    F --> K["触发点：_xxx?.Invoke(...)"]
    I --> K
    D --> K
    J --> L["编译失败：按诊断引导改成 Set / Subscribe 写法"]
    L --> A
    K --> M["终态：本解决方案源码 0 处 event += / -=<br/>0 个 C# event 声明（框架接口实现除外）"]
```

### 施工点（用户遇到什么 → 触发哪个动作）

| # | 用户遇到 | 施工点 | 动作 |
|---|---------|--------|------|
| 1 | 要给某类型增加通知能力 | 事件声明 | 删除 `event` 关键字，改私有委托字段 + `SetXxxHandler` / `SubscribeXxx`；触发处改 `_xxx?.Invoke(...)` |
| 2 | 只有一个消费者且要覆盖旧回调 | `SetXxxHandler` | 直接赋值委托字段，重复调用覆盖 |
| 3 | 多个消费者同时监听 | `SubscribeXxx` | 委托字段 `+=` 追加，返回 `IDisposable`；`Dispose` 时 `-=` |
| 4 | 调用 `SubscribeXxx` | 返回值 | 必须赋给字段/局部/属性，或 `using var token = ...`；不得裸调用或 `_ =` |
| 5 | 订阅 BCL / 第三方事件 | `FrameworkEventAdapter` | 只在适配器层用原生 `+=`，业务代码拿 token；适配器处 `#pragma warning disable JCC9313` 并注释原因 |
| 6 | 插件 / ALC 卸载 | 宿主卸载钩子 | 统一 Dispose 插件持有的 token（`PluginContext` 的 EffectScope / `AssemblyLoadContext.Unloading`） |
| 7 | 写业务代码但改不动框架事件 | 诊断报错 | 按 `JCC9313` / `JCC9314` 描述里的替换代码修复；禁止用 `SuppressMessage` 代替适配器 |

### 全开关配置

| 层级 | 开关 | 默认 | 作用 |
|------|------|------|------|
| L0 总开关 | `JccAnalyzers`（MSBuild） | `true` | `false` 时分析器程序集不加载 |
| L1 功能开关 | `JccAnalyzerFeatures`：正向 `EventSubscription` / 排除 `-EventSubscription` | 空 = 全部 | 关闭时 JCC9313 / JCC9314 零注册、零 CPU |
| L2 规则档位 | `.editorconfig`：`dotnet_diagnostic.JCC9313.severity`、`dotnet_diagnostic.JCC9314.severity` | `suggestion`（观察期） | 按 ADR 0205 棘轮逐级升 warning / error |
| 代码级豁免 | `#pragma warning disable JCC9313` + 注释 | 仅 `FrameworkEventAdapter` 适配器层 | 外部 BCL / 第三方事件无法提供 Set / Subscribe |
| 运行时开关 | 无 | — | 纯编译期规则，不引入运行时行为 |

## 背景

代码库现有事件通知统一依赖 C# `event` 的 `+=` / `-=` 语法。2026-12-18 扫描基线（`modules` / `native_gui` / `native_tui` / `test` 生产与测试代码）：

- **327 行事件声明**（生产 299、测试 28）；
- **1060 处 `+=` 文本匹配**（生产 883、测试 177；其中包含数值累加，需按 `IEventSymbol` 语义精确过滤）；
- 已有正向实践：`EventStream.Subscribe<T>` 返回 `IDisposable`、`StoreSelector.Subscribe`、`Store.Subscribe`、`DshSessionStreamHub.Subscribe` 均使用订阅凭证。

`+=` / `-=` 的结构性问题：

1. **遗漏取消订阅**：发布者生命周期长于订阅者时，委托链表强引用订阅者，订阅者无法 GC；匿名 lambda 每次生成新委托，`-=` 匹配不到。
2. **可卸载 DLL 无法安全卸载**：插件程序集中的订阅者被宿主强引用，ALC 卸载后留下悬挂引用。
3. **旧 JCC9308 的配对检查只能事后提示**：它追踪 `+=` 是否有 `-=`，对匿名 lambda、无 `Dispose` 的类、跨程序集场景存在漏报或误报，且规则复杂。
4. **弱事件（`WeakEventBroker`）已证明不适合作为通用方案**：订阅者可能被 GC 无征兆回收、业务逻辑意外中断，且新增 AOT/诊断成本；用户明确要求全部移除。

## 决策

### D1. 禁止本解决方案源码中的一切事件订阅语法

- **规则 A（JCC9313）**：`AssignmentExpressionSyntax` 的 `Kind` 为 `AddAssignmentExpression` / `SubtractAssignmentExpression`，且 `GetSymbolInfo(Left)` 为 `IEventSymbol` → 报诊断。
- **不再按“跨类型”豁免**：同类型内部、事件访问器内部、接口默认实现内部一律禁止。事件声明必须改为私有委托字段 + `Set` / `Subscribe` API，实现体里的 `_handlers += handler` 左侧是字段而非事件，天然合规。
- **外部事件例外**：BCL / 第三方框架（`Process.OutputDataReceived`、`Console.CancelKeyPress`、`WebView2` 等）无法修改，只能在 `FrameworkEventAdapter` 适配器层订阅；适配器是唯一允许 `#pragma warning disable JCC9313` 的位置，必须带注释说明事件来源与 token 释放点。
- 规则成本等级：**语法 + 符号**（先语法快速过滤 `+=` / `-=`，再语义确认 `IEventSymbol`）；挂 `AnalyzerId = "EventSubscription"`，遵循 ADR 0205 的 L0 / L1 / L2 开关。

### D2. 订阅凭证不得丢弃

- **规则 B（JCC9314）**：调用本解决方案源码中声明、返回 `IDisposable` 的 `Subscribe` 方法时，返回值必须：
  - 赋给字段 / 局部变量 / 属性；或
  - 作为 `using` 语句 / `using` 声明的资源；或
  - 作为 `return` 值交给上层持有。
- 裸调用、`_ =` 显式丢弃、作为普通实参传给别人（无法证明被持有）→ 报诊断。
- 规则成本等级：**语法 + 符号**；与规则 A 同属 `EventSubscription` 组。

### D3. 统一 API 形态与命名

```csharp
// 单消费者：覆盖语义
private EventHandler<DataEventArgs>? _dataReceived;
public void SetDataReceivedHandler(EventHandler<DataEventArgs>? handler)
    => _dataReceived = handler;
private void RaiseDataReceived(DataEventArgs e) => _dataReceived?.Invoke(this, e);

// 多播：返回取消凭证
public IDisposable SubscribeDataReceived(EventHandler<DataEventArgs> handler) {
    _dataReceived += handler;
    return new Unsubscriber(() => _dataReceived -= handler);
}
```

- `SetXxxHandler`：覆盖语义，方法名带 `Handler` 后缀，参数可空。
- `SubscribeXxx`：多播语义，返回 `IDisposable`，`Dispose` 必须幂等。
- 项目已有多个私有 `SubscriptionDisposable` 重复实现（`StoreSelector` / `Store` / `AppEventBus` / `DshSessionStreamHub`），统一提取为公共 `Unsubscriber`（一次 `Action` 回调 + `Interlocked` 幂等），禁止各类型再内嵌实现。

### D4. JCC9308 归档，由 0219 取代

- 现有 `EventSubscriptionLeakRule`（JCC9308，配对检查路线）与本 ADR 的“语法层根除”路线冲突，且已被本文的 D1 / D2 覆盖。
- 规则与测试移入 `.xxx/` 归档，从 `RuleRegistry` 与 `.editorconfig` 移除；`DSG031` 中关于 JCC9308 的段落同步标注为历史。

### D5. 弱事件全部移除

- 删除 `WeakEventBroker<T>`（`modules/plugins/plugins_contracts/session/WeakEventBroker.cs`）、`PluginContext.WeakSubscribe` 及其测试（按 AGENTS 3.1-1 归档到 `.xxx/`）。
- ADR 0098 的弱事件决策被本文取代；插件边界改用 `Subscribe` token + `EffectScope` / `AssemblyLoadContext.Unloading` 统一释放。
- 禁止新增任何弱引用事件 / `ConditionalWeakTable` 事件方案。

### D6. 分阶段严格度（ADR 0205 棘轮）

| 阶段 | 范围 | 档位 | 完成判据 |
|------|------|------|----------|
| P0 | 基建：ADR 0219 + 规则 A/B + 公共 `Unsubscriber` + 测试 | suggestion | 正/反例测试全绿；真机注入违规出诊断 |
| P1 | 可卸载插件边界（`modules/plugins`） | warning → error | 插件域 0 处 `event += / -=`；ALC 卸载验证 |
| P2 | 核心域（`abstractions` / `services` / `mcp` / `storage` / `cognition`） | warning → error | 每域扫描 0 处，编译 0 警告 |
| P3 | 其余域（`apps` / `perception` / `tools` / `guard` / `composition` / `llm` / `async_primitives` / `collections`） | warning → error | 同上 |
| P4 | UI / 测试 / 全仓收口 | error | `.editorconfig` 全局 error；全仓扫描 0 处 |

### D7. 不做

- 不引入弱事件作为过渡或兜底；
- 不使用 `SuppressMessage` 代替适配器（仅允许 `FrameworkEventAdapter` 的 `#pragma`）；
- 不保留 `event` 关键字作为业务代码跨类通知机制（框架接口实现/外部事件适配器除外）。

## 考虑过的替代方案

| 方案 | 放弃原因 |
|------|----------|
| 保留 JCC9308 的配对检查 | 匿名 lambda 无法匹配、无 `Dispose` 类漏报、跨程序集无法覆盖；规则复杂且与 D1 重复 |
| 弱事件（`WeakEventBroker`） | 订阅者可能被 GC 无征兆回收、业务语义不确定；用户明确不要 |
| 只禁止跨类型 `+=`，同类型放行 | 同类型内的静态/长生命周期事件仍会泄漏；无法达到“任何事件 += / -= 都不要”的严格度 |
| 仅代码审查与约定 | 不可强制，随团队规模退化 |
| 一次性全仓迁移后升 error | 299 个生产事件声明 / 数百订阅点，单 PR 风险不可控；按 ADR 0205 棘轮分阶段 |

## 后果

### 正面

- 事件泄漏根因在语法层消除：不存在 `+=`，就不存在“忘了 `-=`”；不存在外部 lambda 订阅，就不存在“取消匹配不到委托实例”。
- 取消订阅绑定在 `IDisposable` 生命周期终点，插件卸载统一释放 token，不依赖逐个记忆 `-=`。
- 规则极简、误报率低；无弱引用运行时开销，订阅者存活期间语义确定。
- 统一 `Set` / `Subscribe` 命名和公共 `Unsubscriber`，降低理解难度。

### 负面 / 缓解

- **公开 API 破坏**：所有公开事件需配套 `Set` / `Subscribe`，调用方同步迁移；按 D6 分阶段。
- **`Set` 是覆盖语义**：多个订阅者必须用 `Subscribe`，不能依赖 `+=` 追加；由命名与诊断引导区分。
- **“自动移除”依赖宿主卸载钩子**：token 不会自动 Dispose，宿主必须在 ALC 卸载 / 插件 Shutdown 统一释放；未提供钩子的宿主需补。
- **外部框架事件例外**：BCL / 第三方事件只能在适配器层订阅；适配器是唯一允许 `#pragma` 的边界，必须逐处注释。
- **分析器视野限制**：单编译单元无法看到跨程序集源码声明；跨程序集订阅由迁移清单 + 扫描脚本兜底（TASK295 §3）。

## 实施

1. `.editorconfig` 将 `JCC9313` / `JCC9314` 初始设为 `suggestion`；P1~P4 按 D6 升档，禁止一次到位。
2. 公共 `Unsubscriber` 落在 `modules/abstractions` 的通用工具位置；由 TASK295 第一批评审确认依赖方向。
3. 存量代码按 D6 顺序迁移；每域迁移前用扫描脚本生成“文件 → 事件声明 → 订阅点”清单，迁移后扫描结果必须为 0。
4. `WeakEventBroker` / `PluginContext.WeakSubscribe` / JCC9308 先归档再替换引用；归档目录 `.xxx/`，禁止直接删除。
5. 验收：分析器正/反例测试 + 临时文件注入违规的 `dotnet build` 红绿 + 每域真机编译/测试 + 插件 ALC 卸载验证。

## 验证

- [ ] JCC9313 正例：`source.Changed += Handler` 报诊断；反例：`private EventHandler? _changed; _changed += Handler;` 不报（字段不是事件）。
- [ ] JCC9314 正例：`publisher.SubscribeXxx(Handler);` 裸调用报诊断；反例：`using var token = publisher.SubscribeXxx(Handler);` 不报。
- [ ] 外部事件豁免：`FrameworkEventAdapter` 内 `process.OutputDataReceived += ...` 带 `#pragma` 不报。
- [ ] 真机红绿：临时文件注入 `event +=` → `dotnet build` 出 `JCC9313` → 撤销后消失（命令与输出原样记录在 TASK295）。
- [ ] 插件域 0 处 `event += / -=`，ALC 卸载后订阅者被回收。
- [ ] 弱事件代码 0 引用，`WeakEventBrokerTests` 已归档。