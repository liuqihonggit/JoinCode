namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 实体基类 — 所有有生命周期的实体派生此类
/// 共同属性：ObjectId + SessionId + CreatedAt + StartedAt + CompletedAt + LifecycleState + 惰性释放 + 回收判定
/// 加一个共同属性只改此处，不需要改所有子类
/// SessionId 为所属会话 ObjectId；未显式指定且无 SessionContext 时回退为自身 ObjectId（自身即会话根）
/// </summary>
public abstract class Entity : IAsyncDisposable, ICloneableEntity {
    /// <summary>获取对象标识。</summary>
    public ObjectId ObjectId { get; }
    /// <summary>所属会话 ObjectId — 未显式指定时回退为自身 ObjectId，所有 Entity 不跨会话</summary>
    public ObjectId SessionId { get; }
    /// <summary>是否由当前实体自建并持有的临时会话作用域 — 释放时若为空则一并回收，避免遗留空 Scope。</summary>
    internal bool OwnsSessionScope { get; }
    /// <summary>获取序列标识。</summary>
    public long Id => ObjectId.SequenceId;
    /// <summary>获取唯一标识。</summary>
    public string UniqueId => ObjectId.UniqueId;
    /// <summary>获取显示名称。</summary>
    public string DisplayName => ObjectId.DisplayName;
    /// <summary>获取创建时间。</summary>
    public DateTime CreatedAt { get; }
    /// <summary>获取或设置开始时间。</summary>
    public DateTime? StartedAt { get; set; }
    /// <summary>获取或设置完成时间。</summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>
    /// 生命周期状态 — Created → Active → Suspended → Completed → Persisted → Disposed
    /// </summary>
    public EntityLifecycle LifecycleState { get; set; } = EntityLifecycle.Created;

    /// <summary>
    /// 超时时刻 — 超过此时刻未完成则触发超时事件，null 表示不超时
    /// </summary>
    public DateTime? TimeoutAt { get; init; }

    /// <summary>
    /// 最后活跃时刻 — 用于超时判定和泄漏检测，每次 Touch() 刷新
    /// </summary>
    public DateTime LastActivityAt { get; set; }

    /// <summary>
    /// 是否已持久化 — 回收前提条件，MarkPersisted() 设置
    /// </summary>
    public bool IsPersisted { get; private set; }

    /// <summary>
    /// 关联的链路追踪ID — 构造时自动捕获 Activity.Current?.TraceId
    /// </summary>
    public TraceId? TraceId { get; }

    private bool _disposed;

    protected Entity(ObjectType type, ObjectId sessionId = default, string? displayName = null, bool registerToSessionRouter = true, string? customUniqueId = null)
        : this(customUniqueId is not null
                ? new ObjectId(type, customUniqueId, displayName)
                : new ObjectId(type, displayName),
            sessionId, registerToSessionRouter) {
    }

    /// <summary>按既有 ObjectId 还原实体（持久化/协议对象桥接回灌用，保留类型、序列号与唯一标识）。</summary>
    /// <param name="objectId">已存在的对象标识。</param>
    /// <param name="sessionId">所属会话 ObjectId；为空时回退为自身或会话上下文。</param>
    /// <param name="registerToSessionRouter">是否同时注册到会话作用域。</param>
    protected Entity(ObjectId objectId, ObjectId sessionId = default, bool registerToSessionRouter = true) {
        ObjectId = objectId;
        var contextSessionId = SessionContext.Current;
        SessionId = !sessionId.IsEmpty ? sessionId : (contextSessionId ?? ObjectId);
        OwnsSessionScope = registerToSessionRouter && sessionId.IsEmpty && contextSessionId is null;
        CreatedAt = DateTime.UtcNow;
        LastActivityAt = CreatedAt;
        TraceId = System.Diagnostics.Activity.Current is { } activity
            ? TraceId.From(activity.TraceId.ToString())
            : null;
        EntityResolver.Register(this, registerToSessionRouter);
    }

    /// <summary>
    /// 惰性释放 — 只有持久化服务确认消息全部写入后才调用
    /// 任务完成不释放，持久化完消息后才 Dispose
    /// <para>子类覆写时先释放自己的资源，再调 base.Dispose() 完成生命周期注销</para>
    /// </summary>
    public virtual void Dispose() {
        if (_disposed) return;
        _disposed = true;
        LifecycleState = EntityLifecycle.Disposed;
        EntityResolver.Unregister(this);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// 异步释放 — 默认委托给 Dispose()，需要真正异步清理的子类覆写此方法
    /// <para>子类覆写时先 await 异步释放自己的资源，再调 await base.DisposeAsync() 完成生命周期注销</para>
    /// </summary>
    public virtual ValueTask DisposeAsync() {
        Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// 回收判定 — 默认: LifecycleState==Persisted 且 CompletedAt!=null
    /// 子类可覆写增加额外条件（如 Agent 检查 Status!=Running）
    /// </summary>
    public virtual bool CanReclaim() {
        return LifecycleState == EntityLifecycle.Persisted && CompletedAt.HasValue;
    }

    /// <summary>
    /// 标记已持久化 — 持久化服务确认数据全部写入后调用
    /// </summary>
    public void MarkPersisted() {
        IsPersisted = true;
        if (LifecycleState == EntityLifecycle.Completed) {
            LifecycleState = EntityLifecycle.Persisted;
        }
    }

    /// <summary>
    /// 刷新最后活跃时刻 — 每次 Entity 有操作时调用
    /// </summary>
    public void Touch() {
        LastActivityAt = DateTime.UtcNow;
    }

    /// <summary>
    /// 是否已超时 — TimeoutAt 有值且当前时间已超过
    /// </summary>
    public bool IsTimedOut => TimeoutAt.HasValue && DateTime.UtcNow > TimeoutAt.Value;

    /// <summary>
    /// 跨会话深拷贝 — 默认抛 NotSupportedException, 需要跨会话的派生类 override
    /// </summary>
    public virtual Entity Clone(CloneContext context)
        => throw new NotSupportedException($"{GetType().Name} 不支持跨会话克隆, 如需跨会话传递请 override Clone");
}