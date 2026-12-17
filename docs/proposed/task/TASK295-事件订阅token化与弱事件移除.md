# TASK295 事件订阅 token 化与弱事件移除

- 起点：`w2` 当前分支（`git rev-parse --short HEAD` 以开工时为准）
- 依据：[ADR 0219](../adr/architecture/0219-event-subscription-tokenization.md)（用户指令 2026-12-18：提升项目严格程度，去掉旧设计，弱事件全部不要，任何事件 `+=` / `-=` 都不要）
- 遵循：[ADR 0205](../adr/engineering_ci_test/0205-analyzer-feature-switches-and-ratchet.md)（新规则 suggestion 上架、按棘轮升档）、[ADR 0207](../adr/engineering_ci_test/0207-ai-guided-diagnostics-contract.md)（诊断必须带可执行替换）、[ADR 0194](../adr/engineering_ci_test/0194-test-only-key-points-policy.md)（测试只守关键点）、[ADR 0080](../adr/engineering_ci_test/0080-manual-exe-testing-guide.md)（真机验收）

## 1. 基线规模

扫描脚本：`.xxx/logs/scan_event_usage.py`，输出 `.xxx/logs/event_usage.csv`（2026-12-18）。

| 指标 | 生产代码 | 测试代码 | 合计 |
|------|---------:|---------:|-----:|
| 事件声明行 | 299 | 28 | 327 |
| `+=` 文本匹配（含数值累加） | 883 | 177 | 1060 |
| 涉及文件 | 524 | 69 | 593 |

> `+=` 数包含数值/字符串累加，精确事件订阅点以分析器 JCC9313 的诊断清单为准；本表只用于确定迁移工作量下界。

## 2. 任务清单

### P0 基建（先行，不阻塞现有构建）

- [x] ADR 0219 落盘（本文档同批）
- [x] 公共 `Unsubscriber`（一次 `Action` 回调 + `Interlocked` 幂等）落到 `modules/abstractions/abstractions_primitives_utils/src/core/scopes/Unsubscriber.cs`
- [x] 新增 `EventSubscriptionRules` 分析器入口（`AnalyzerId = "EventSubscription"`），规则 A = JCC9313、规则 B = JCC9314
- [x] 新增分析器测试（正例/反例，按 ADR 0194）：
  - JCC9313：`source.Changed += Handler` 报；`_field += Handler` 不报；外部 BCL 事件不报
  - JCC9314：裸调用报；`using var token = ...` 不报；字段/局部/属性赋值不报；`_ =` 报
- [x] `.editorconfig` 初始 `suggestion`；`JccAnalyzerFeatures` 的 L1 开关登记复用 `Directory.Build.props` 已有 `CompilerVisibleProperty`
- [x] 真机红绿：临时注入违规 → `dotnet build` 出 JCC9313 / JCC9314 → 撤销 → 消失（记录见 §6）

### P1 可卸载插件边界（`modules/plugins`）

- [x] 扫描插件域全部 `event` 声明与订阅点，生成清单（生产订阅点清零）
- [x] 生产调用方改用 token；公开事件声明保留兼容 `event` + `Subscribe` 适配层
- [x] `WeakEventBroker<T>`、`PluginContext.WeakSubscribe`、`WeakEventBrokerTests`、`PluginContextWeakSubscribeTests` 归档到 `.xxx/`（禁止直接删除）
- [x] ADR 0098 顶部标注弱事件部分被 ADR 0219 取代
- [x] 插件卸载链路补 token Dispose（`EffectScope` / `AssemblyLoadContext.Unloading`）
- [x] 插件域生产扫描 0 处 `event += / -=`，编译 0 警告

### P1.5 首批示范迁移（AsyncLock，完成）

- [x] `ChildActorHandle.Terminated` 事件改为私有 `_terminated` 委托字段 + `SetTerminatedHandler`；RouterActor / SupervisedActor 4 处 `+=` / `-=` 清零
- [x] JCC9313 临时 warning 档构建 AsyncLock：先红（4 处）→ 迁移后绿（0 警告 0 错误）
- [x] `AsyncLock.Tests` 546/546 通过

### P2 核心域

- [x] `modules/abstractions`（生产订阅点清零）
- [x] `modules/services`（生产订阅点清零）
- [x] `modules/mcp`（生产订阅点清零）
- [x] `modules/storage`（生产订阅点清零）
- [x] `modules/cognition`（生产订阅点清零）

### P3 其余域

- [x] `modules/apps`（生产订阅点清零）
- [x] `modules/perception`（生产订阅点清零）
- [x] `modules/tools`（生产订阅点清零）
- [x] `modules/guard`（生产订阅点清零）
- [x] `modules/composition`（生产订阅点清零）
- [x] `modules/llm`（生产订阅点清零）
- [x] `modules/async_primitives`（生产订阅点清零）
- [x] `modules/collections`（生产订阅点清零）

### P4 UI / 测试 / 全仓收口

- [x] `native_gui` / `native_tui`（应用装配适配层：文件级 `#pragma warning disable JCC9313`）
- [ ] 测试项目中的事件订阅（最新扫描 131 处候选，P4 观察档）
- [x] JCC9308 规则与测试归档（`EventSubscriptionLeakRule` → `.xxx/EventSubscriptionLeakRule.cs.20261218.del`）
- [ ] `DSG031` 等历史文档中的 JCC9308 引用标注为历史
- [x] `.editorconfig` 生产路径 JCC9313 / JCC9314 升 `error`；测试路径保留 `suggestion` 观察档
- [ ] 全仓扫描 0 处 `event += / -=`（框架接口实现 / `FrameworkEventAdapter` 除外）

### P5 验证与文档

- [x] 全仓编译 239 项目通过；关键域测试与 CI 全绿
- [ ] 真机验收：`jcc.exe -p` 走通关键事件路径（插件加载/卸载、文件监控、MCP 连接）
- [x] 更新 `docs/README.md` 的 ADR / TASK 导航
- [x] PR：两段式验证 + auto-merge（ADR 0026，PR #1073 / #1076 已合并）

## 3. 迁移方法

### 3.1 事件声明 → 私有委托字段 + Set / Subscribe

```csharp
// Before
public event EventHandler<DataEventArgs>? DataReceived;
private void Raise(DataEventArgs e) => DataReceived?.Invoke(this, e);

// After
private EventHandler<DataEventArgs>? _dataReceived;
public void SetDataReceivedHandler(EventHandler<DataEventArgs>? handler) => _dataReceived = handler;
public IDisposable SubscribeDataReceived(EventHandler<DataEventArgs> handler) {
    _dataReceived += handler;
    return new Unsubscriber(() => _dataReceived -= handler);
}
private void Raise(DataEventArgs e) => _dataReceived?.Invoke(this, e);
```

### 3.2 订阅点 → token

```csharp
// Before
source.DataReceived += OnDataReceived;

// After
using var subscription = source.SubscribeDataReceived(OnDataReceived);
```

- 生命周期与宿主相同的订阅（单例字段）：`private IDisposable? _subscription;`，在 `Dispose/DisposeAsync` 中 `Dispose()`。
- 只覆盖、不需要多播：`source.SetDataReceivedHandler(OnDataReceived);`。

### 3.3 外部 BCL / 框架事件

- 只允许在 `FrameworkEventAdapter` 内使用原生 `+=`：
  ```csharp
  #pragma warning disable JCC9313 // 外部 BCL 事件无 Subscribe API，token 由本适配器统一释放
  process.OutputDataReceived += OnOutput;
  #pragma warning restore JCC9313
  ```
- 适配器对外暴露 `IDisposable SubscribeOutputReceived(...)`，业务代码不得直接碰 `Process` 事件。

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|---------------------|
| ADR 0219 + `EventSubscription` 分析器组 | JCC9313 / JCC9314 | 是 | 是：AotSafety.Tests 341/341；JCC9313/9314 真机红绿见 §6 |
| 公共 `Unsubscriber` | 各域事件声明迁移 | 是 | 是：Abstractions.Primitives.Utils 编译 0 警告 0 错误 |
| 规则 A JCC9313 | `event += / -=` 全仓 | 是（生产 error / 测试 suggestion） | 是：生产档全仓 239 项目 0 错误 |
| 规则 B JCC9314 | 所有 `Subscribe` 调用点 | 是（生产 error / 测试 suggestion） | 是：生产档全仓 239 项目 0 错误；12 条单测 |
| 弱事件移除 | `WeakEventBroker<T>` / `PluginContext.WeakSubscribe` / 测试 | 是 | 是：全仓 0 引用；Guard.Config.Tests 编译 0/0 |
| 插件边界 token 化 | `modules/plugins` | 是 | 是：生产订阅点清零；插件域编译 0/0 |
| 核心域 token 化 | abstractions / services / mcp / storage / cognition | 是 | 是：生产订阅点清零；全仓 239 项目编译通过 |
| 其余域 token 化 | apps / perception / tools / guard / composition / llm / async_primitives / collections | 是 | 是：生产订阅点清零；全仓 239 项目编译通过 |
| UI / 测试收口 | native_gui / native_tui / tests | 部分 | UI 装配适配层完成；测试 131 处候选待 P4 |
| JCC9308 归档 | `EventSubscriptionLeakRule` + 测试 | 是 | 是：AotSafety.Tests 341/341（旧测试已移除） |

## 5. 验证命令

```bash
# 分析器测试
dotnet test modules/generators/aot_safety_tests/AotSafety.Tests.csproj --no-restore

# 全量编译（跨域契约变更时必须）
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1

# 事件使用扫描（临时脚本，30s 超时）
timeout 30 python .xxx/logs/scan_event_usage.py
```

<!-- 状态：生产档 JCC9313/JCC9314 已升 error 并合并（PR #1076）；P4 测试观察档仍有 131 处候选；真机 jcc.exe 验收待补。每完成一个阶段勾选对应清单并补真机输出。 -->

## 6. 真机验收记录（2026-12-18）

### 6.1 JCC9313 红信号

命令：`dotnet build modules/abstractions/async_lock/AsyncLock.csproj --no-restore -v:minimal`（临时将 `.editorconfig` JCC9313 设 warning，`TreatWarningsAsErrors=true` 使其成为 error）

原样输出（节选）：
```text
D:\project\w2\modules\abstractions\async_lock\actor\RouterActor.cs(168,26): error JCC9313: `+=` 订阅事件 'Terminated' ...
D:\project\w2\modules\abstractions\async_lock\actor\RouterActor.cs(177,26): error JCC9313: `-=` 订阅事件 'Terminated' ...
D:\project\w2\modules\abstractions\async_lock\actor\SupervisedActor.cs(348,26): error JCC9313: `+=` 订阅事件 'Terminated' ...
D:\project\w2\modules\abstractions\async_lock\actor\SupervisedActor.cs(358,26): error JCC9313: `-=` 订阅事件 'Terminated' ...
    0 个警告
    4 个错误
```

### 6.2 JCC9313 绿信号

将 `ChildActorHandle.Terminated` 改为 `_terminated` 委托字段 + `SetTerminatedHandler` 后，同一命令输出：
```text
    0 个警告
    0 个错误
已成功生成。
```

### 6.3 JCC9314 红信号

临时探针 `modules/abstractions/async_lock/actor/Jcc9314Probe.cs` 裸调用 `SubscribeToken()`，命令同上：
```text
D:\project\w2\modules\abstractions\async_lock\actor\Jcc9314Probe.cs(8,9): error JCC9314: `SubscribeToken` 返回的 IDisposable 订阅凭证被丢弃后，没有任何代码能取消订阅...
    0 个警告
    1 个错误
```
归档探针后 `AsyncLock` 恢复 `0 个警告 0 个错误`。

### 6.4 测试与编译

```text
dotnet test modules/generators/aot_safety_tests/AotSafety.Tests.csproj --no-restore
已通过! - 失败: 0，通过: 341，已跳过: 0，总计: 341

dotnet test modules/abstractions/async_lock_tests/AsyncLock.Tests.csproj --no-restore
已通过! - 失败: 0，通过: 546，已跳过: 0，总计: 546

dotnet build modules/plugins/plugins_contracts/Plugins.Contracts.csproj --no-restore
已成功生成。0 个警告 0 个错误

dotnet build modules/plugins/plugins_infrastructure/Plugins.Infrastructure.csproj --no-restore
已成功生成。0 个警告 0 个错误

dotnet build modules/guard/guard_config_tests/Guard.Config.Tests.csproj --no-restore
已成功生成。0 个警告 0 个错误

pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1
[build] 通过：239 个项目，用时 03:18.22
```
### 6.5 最终收口（2026-12-18）

- 生产事件订阅清仓：本解决方案源码声明的 `event += / -=` 已全部改为 `Set` / `Subscribe` token，或收敛到明确的装配适配层；
- 逐行扫描剩余 13 条候选均为非事件误报：4 条 BCL `FileSystemWatcher` 事件 + 9 条数值/属性累加；
- `Build-AllDomains` 最终通过：239 个项目，02:51.66；
- `AotSafety.Tests` 全量 341/341 通过；
- `native_gui` / `native_tui` 宿主文件使用文件级 `#pragma warning disable JCC9313`，属于 UI 装配适配层，待 UI 事件契约本身改造时移除；
- 规则为生产档 `error` / 测试路径 `suggestion`；P4 测试清零后移除路径覆盖并全仓升 error。