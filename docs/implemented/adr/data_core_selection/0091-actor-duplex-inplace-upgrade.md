# 0091. Actor 全双工改造 — 直接改 ActorBase（无后向兼容）

> 根因：原计划新建 DuplexActorBase<TIn, TOut> 保持 ActorBase 不变。用户决策：项目不需要后向兼容，直接改 ActorBase 为双工，大修大改。
> 触发条件：涉及「Actor 全双工改造 — 直接改 ActorBase（无后向兼容）」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口；目录地图与场景索引见该文件）

- 状态：accepted
- 日期：2026-09-08
- 决策者：用户
- 关联 ADR：[0074](../persistence_actor/0074-actor-supervisor-tree.md)、[0052](../security_concurrency/0052-asynclock-unified-mutex-file-access.md)

## 背景

原计划新建 `DuplexActorBase<TIn, TOut>` 保持 `ActorBase` 不变。用户决策：项目不需要后向兼容，直接改 `ActorBase` 为双工，大修大改。

## 决策

### 决策1：直接改 `ActorBase<TCommand>` → `ActorBase<TCommand, TOut>`

**选择**：
```csharp
// 旧：单工
public abstract class ActorBase<TCommand> : IAsyncDisposable

// 新：双工
public abstract class ActorBase<TCommand, TOut> : IAsyncDisposable
```

**理由**：
- 项目无后向兼容需求（AGENTS.md 基础规范1）
- 避免两套基类（ActorBase + DuplexActorBase）的维护负担
- 所有 Actor 统一双工能力，消除"是否需要双工"的决策负担
- `Unit` 类型用于不需要输出的 Actor（如 PersistencePipeline）

**放弃的替代方案：新建 `DuplexActorBase<TIn, TOut>`**
- 保持 `ActorBase<TCommand>` 不变，新增 `DuplexActorBase` 继承
- 双 Channel 设计（输入有界 + 输出无界）、`IAsyncEnumerable<TOut>` 输出流、输入有背压输出无背压
- 放弃原因：两套基类维护负担，项目无后向兼容需求

### 决策2：双 Channel + IAsyncEnumerable 输出

双 Channel（输入有界 + 输出无界）、`IAsyncEnumerable<TOut>` 输出流、输入有背压输出无背压、`IAgentOutputChannelManager` 集成。

### 决策3：OutputCount 用 Interlocked 计数器

**选择**：
```csharp
private int _outputCount;

protected bool TryPublish(TOut msg)
{
    if (_outputChannel.Writer.TryWrite(msg))
    {
        Interlocked.Increment(ref _outputCount);
        return true;
    }
    return false;
}

public async IAsyncEnumerable<TOut> OutputAsync(...)
{
    await foreach (var item in _outputChannel.Reader.ReadAllAsync(ct))
    {
        Interlocked.Decrement(ref _outputCount);
        yield return item;
    }
}
```

**理由**：
- .NET 10 的 `PartitionedUnboundedChannel.Reader.Count` 抛 `NotSupportedException`
- 用 `Interlocked` 计数器避免依赖 `Reader.Count`
- `OutputAsync` 改为自定义迭代器以 hook 递减

## 改造范围

| Actor | 改造 | 状态 |
|-------|------|------|
| `ActorBase<TCommand, TOut>` | 核心双工改造 | ✅ 完成 |
| `StreamingToolExecutorActor` | `ActorBase<IToolCommand, StreamingToolResult>` | ✅ 完成 |
| `McpRequestRegistryActor` | 双工 + 注释恢复 | ✅ 完成 |
| `PersistencePipeline` | `ActorBase<PersistRequest, Unit>` | ✅ 完成 |
| `GatewayActor` | 双工适配 | ✅ 完成 |
| `RouterActor` | 双工适配 | ✅ 完成 |
| `SupervisedActor` | 双工适配 | ✅ 完成 |
| `PersistentMailbox` | 双工适配 | ✅ 完成 |
| `PriorityMailbox` | 双工适配 | ✅ 完成 |
| `BuildQueueRouter` | 双工适配 | ✅ 完成 |

## 替代方案

1. **新建 ActorBaseDuplex 继承 ActorBase**：保留旧 ActorBase 不变。放弃：两套基类增加维护成本，且项目不需要后向兼容（AGENTS.md 明确"无后向兼容"）
2. **装饰器模式包装**：外层 DuplexAdapter 包装 ActorBase。放弃：装饰器无法改变 protected 方法签名，且 Channel 双向访问需改基类
3. **partial class 扩展**：同文件 partial 分离双工逻辑。放弃：partial 仍修改同一类，无隔离价值

## 后果

- 正面：Actor 全双工统一，Channel 读写分离；所有 Actor 类型（Router/Supervised/Persistent/Priority/BuildQueue）已适配；零编译警告
- 负面：无后向兼容，所有 Actor 消费方需同步改造；原方案文档已归档到 .xxx/
- 中性：Unit 类型新增（无输出 Actor 用），ActorBase.cs 直接修改

## 验证

- [x] 全解决方案编译通过（0 警告 0 错误）
- [x] AsyncLock 106 个测试通过
- [x] Brain.Context 785 个测试通过
- [x] Infra.IO 148 个测试通过
- [x] Mcp 209 个测试通过
- [x] AOT 兼容（无 dynamic、无反射 emit）

## 参考

- `0091-actor-duplex-upgrade.md` — 原方案（已归档到 .xxx/）
- `foundation/AsyncLock/src/ActorBase.cs` — 改造后实现
- `foundation/AsyncLock/src/Unit.cs` — Unit 类型（无输出 Actor 用）
