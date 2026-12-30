namespace Core.Utils;

/// <summary>
/// 全双工 Actor 基类 — 输入 Channel + 输出 Channel。
/// <para>外部通过 Tell 发送命令，通过 OutputAsync 拉取输出。</para>
/// <para>Actor 通过 TryPublish 主动推送消息，无需等待外部请求。</para>
/// <para>输入/输出 Channel 均有界(默认容量 DefaultChannelCapacity),输入有水位线+超时,输出满策略可配置(默认 DropOldest)。</para>
/// <para>派生类定义命令类型并实现 <see cref="Handle"/>,所有可变状态由 Consumer 线程独占访问,无需锁。</para>
/// <para>线程安全保证:命令按 FIFO 顺序串行处理;多生产者通过 Tell/TrySend 投递。</para>
/// <para>异常容错:单条命令异常不会终止 Consumer 循环,通过 OnConsumerError 回调通知子类。</para>
/// <para>背压:通过 <see cref="ActorBackpressure"/> 配置有界容量、水位线告警、发送超时,防止 OOM 和永久阻塞。</para>
/// </summary>
/// <typeparam name="TCommand">命令类型 — 建议用 record 或 sealed class,实现标记接口以约束合法命令</typeparam>
/// <typeparam name="TOut">输出消息类型 — 建议用 record 或 sealed class</typeparam>
public abstract class ActorBase<TCommand, TOut> : IActor<TCommand>, IActorTell<TCommand>, IActorOutput<TOut>, IActorLifecycle {
    private readonly ActorRuntime<TCommand, TOut> _runtime;
    private int _disposed;
    private readonly ILogger? _logger;

    private static readonly AsyncLocal<ImmutableDag<string>?> _askWaitGraph = new();

    /// <summary>背压重试最大次数</summary>
    public static readonly int BackpressureMaxRetries = FeatureFlagCatalog.GetInt("ActorBase.BackpressureMaxRetries"); // yaml默认 16

    /// <summary>有效重试次数 — 优先用背压配置,无配置时用默认常量(P1-1: 可配置化)</summary>
    private int EffectiveMaxRetries => _runtime.Backpressure?.MaxRetries ?? BackpressureMaxRetries;

    /// <summary>默认通道容量 — 无显式背压配置时使用,统一有界防 OOM</summary>
    public static readonly int DefaultChannelCapacity = FeatureFlagCatalog.GetInt("ActorBase.DefaultChannelCapacity"); // yaml默认 2048

    /// <summary>
    /// 构造 Actor — 有界输入/输出通道(默认容量 DefaultChannelCapacity)。
    /// </summary>
    protected ActorBase()
        : this(backpressure: null, outputCapacity: null, logger: null, idempotencyStore: null) {
    }

    /// <summary>
    /// 构造 Actor — 有界输入通道，有界输出通道(默认容量 DefaultChannelCapacity)。
    /// </summary>
    /// <param name="boundedCapacity">有界输入通道容量(null 为默认容量 DefaultChannelCapacity)</param>
    /// <param name="fullMode">有界通道满时策略</param>
    /// <param name="logger">日志记录器(null=静默)</param>
    protected ActorBase(int? boundedCapacity, BoundedChannelFullMode fullMode = BoundedChannelFullMode.Wait, ILogger? logger = null)
        : this(backpressure: boundedCapacity is null ? null : new ActorBackpressure(boundedCapacity.Value, fullMode), outputCapacity: null, logger: logger, idempotencyStore: null) {
    }

    /// <summary>
    /// 构造 Actor — 完整背压配置。
    /// </summary>
    /// <param name="backpressure">输入背压配置(null=默认有界容量 DefaultChannelCapacity,无水位线,无超时)</param>
    /// <param name="outputCapacity">输出通道容量(null=默认容量 DefaultChannelCapacity)</param>
    /// <param name="outputFullMode">输出通道满策略(默认 DropOldest — 丢弃最老消息腾位置;DropWrite — 丢弃新消息触发 OutputMessageDropped 事件)</param>
    /// <param name="logger">日志记录器(null=静默,不记录审计日志)</param>
    /// <param name="idempotencyStore">幂等去重存储(null=不启用,构造注入后只读不可修改)</param>
    /// <param name="useLongRunning">Consumer 是否用 LongRunning 专用线程(true=专用线程不占线程池,适合少量长驻Actor;false=线程池调度,适合大量短生命周期Actor)</param>
    protected ActorBase(ActorBackpressure? backpressure = null, int? outputCapacity = null, BoundedChannelFullMode outputFullMode = BoundedChannelFullMode.DropOldest, ILogger? logger = null, IIdempotencyStore? idempotencyStore = null, bool useLongRunning = true) {
        Id = $"{GetType().Name}-{Guid.NewGuid():N}"[..8];
        _logger = logger;
        IdempotencyStore = idempotencyStore;
        var cts = new CancellationTokenSource();
        var inputChannel = CreateInputChannel(backpressure);
        var outputChannel = CreateOutputChannel(outputCapacity, outputFullMode);
        var retryEngine = new MessageRetryEngine<TCommand>(
            retryQueueCapacity: backpressure?.RetryQueueCapacity ?? 1024,
            maxRetries: backpressure?.MaxRetries ?? BackpressureMaxRetries,
            inputWriter: inputChannel.Writer,
            actorId: ActorId.From(Id),
            logger: logger,
            shutdownCt: cts.Token,
            onSendFailed: RaiseSendFailed,
            onEnqueuedToInput: CheckInputWatermark);
        _runtime = new ActorRuntime<TCommand, TOut> {
            InputChannel = inputChannel,
            OutputChannel = outputChannel,
            Backpressure = backpressure,
            WatermarkMonitor = backpressure is null ? null : new WatermarkMonitor(backpressure),
            IdempotencyGate = new IdempotencyGate(idempotencyStore),
            WaitGraphTracker = new AskWaitGraphTracker(_askWaitGraph),
            RetryEngine = retryEngine,
            InFlightTracker = new FireAndForgetTracker(),
            Cts = cts,
        };
        Context = new ActorContextImpl(this);
        Timers = new ActorTimers<TCommand>(this);
        // cmd => Tell(cmd) 捕获 this,但延迟执行 — Unstash 在 Handle 中调用时输入通道已初始化完成
        _messageStash = new ActorMessageStash<TCommand>(cmd => Tell(cmd));
        PreStart();
        var taskOptions = (useLongRunning ? TaskCreationOptions.LongRunning : TaskCreationOptions.None) | TaskCreationOptions.DenyChildAttach;
        _runtime.ConsumerTask = Task.Factory.StartNew(
            ConsumeLoopAsync,
            CancellationToken.None,
            taskOptions,
            TaskScheduler.Default).Unwrap();
        _runtime.RetryEngine.Start();
    }

    internal static Channel<MessageEnvelope<TCommand>> CreateInputChannel(ActorBackpressure? backpressure) {
        if (backpressure is null || backpressure.Capacity == 0) {
            return Channel.CreateBounded<MessageEnvelope<TCommand>>(new BoundedChannelOptions(DefaultChannelCapacity) {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false
            });
        }

        return Channel.CreateBounded<MessageEnvelope<TCommand>>(new BoundedChannelOptions(backpressure.Capacity) {
            FullMode = backpressure.FullMode,
            SingleReader = true,
            SingleWriter = false
        });
    }

    internal static Channel<TOut> CreateOutputChannel(int? capacity, BoundedChannelFullMode fullMode) {
        var cap = capacity ?? DefaultChannelCapacity;
        return Channel.CreateBounded<TOut>(new BoundedChannelOptions(cap) {
            FullMode = fullMode,
            SingleReader = true,
            SingleWriter = false
        });
    }

    /// <summary>Actor 唯一标识 — 用于日志和监控</summary>
    public string Id { get; }

    /// <summary>Actor 是否已释放(DisposeAsync 已完成)(Akka 对齐)</summary>
    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <summary>
    /// Consumer 任务 — 用于等待 Consumer 退出(Dispose 时)或观察异常。
    /// </summary>
    protected internal Task ConsumerTask => _runtime.ConsumerTask ?? throw new InvalidOperationException("Actor consumer task not started.");

    /// <summary>当前输入邮箱消息总数 — 输入通道 + 重试队列(P0-B: 统一用 Channel 原生 Count,废弃 Interlocked 计数器)</summary>
    public int InputCount => _runtime.InputChannel.Reader.Count + _runtime.RetryEngine.RetryQueueCount;

    /// <summary>输入通道内消息数(不含重试队列)</summary>
    public int InputChannelCount => _runtime.InputChannel.Reader.Count;

    /// <summary>重试队列消息数(入队失败正在重试投递的消息)</summary>
    public int RetryQueueCount => _runtime.RetryEngine.RetryQueueCount;

    /// <summary>当前输出通道消息数 — 用于监控堆积</summary>
    public int OutputCount => _runtime.OutputChannel.Reader.Count;

    /// <summary>Actor 是否忙碌 — 输入队列有待处理消息 或 输出队列有待消费消息(P2-2: 监控指标)</summary>
    public bool IsBusy => InputCount > 0 || OutputCount > 0;

    /// <summary>输入是否达到高水位线</summary>
    public bool IsInputHighWatermark => CheckHighWatermark(_runtime.Backpressure, InputCount);

    /// <summary>输入是否达到危险水位线</summary>
    public bool IsInputCriticalWatermark => CheckCriticalWatermark(_runtime.Backpressure, InputCount);

    /// <summary>判断是否达到高水位线 — 纯函数,不依赖 Actor 状态/时序,供确定性测试</summary>
    /// <param name="bp">背压配置(null=无背压,总返回 false)</param>
    /// <param name="inputCount">当前输入计数</param>
    /// <returns>true=达到高水位线;false=无背压或未达到</returns>
    internal static bool CheckHighWatermark(ActorBackpressure? bp, int inputCount)
        => bp is not null && inputCount >= bp.EffectiveHighWatermark;

    /// <summary>判断是否达到危险水位线 — 纯函数,不依赖 Actor 状态/时序,供确定性测试</summary>
    /// <param name="bp">背压配置(null=无背压,总返回 false)</param>
    /// <param name="inputCount">当前输入计数</param>
    /// <returns>true=达到危险水位线;false=无背压或未达到</returns>
    internal static bool CheckCriticalWatermark(ActorBackpressure? bp, int inputCount)
        => bp is not null && inputCount >= bp.EffectiveCriticalWatermark;

    /// <summary>输入背压水位事件</summary>
    public event EventHandler<BackpressureEventArgs>? InputWatermarkReached;

    /// <summary>订阅输入背压水位事件 — 返回取消凭证（ADR 0219）。</summary>
    public IDisposable SubscribeInputWatermarkReached(EventHandler<BackpressureEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：ActorBase 对外事件暂保留，内部统一以 token 订阅
        InputWatermarkReached += handler;
        return new ActorSubscriptionDisposable(() => InputWatermarkReached -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>背压重试失败事件 — 16次重试后消息仍未能入队时触发(不丢弃,外部可计入死信队列)</summary>
    public event EventHandler<BackpressureSendFailedEventArgs<TCommand>>? SendFailed;

    /// <summary>订阅背压重试失败事件 — 返回取消凭证（ADR 0219）。</summary>
    public IDisposable SubscribeSendFailed(EventHandler<BackpressureSendFailedEventArgs<TCommand>> handler) {
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        SendFailed += handler;
        return new ActorSubscriptionDisposable(() => SendFailed -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>输出通道满丢弃消息事件 — TryPublish 写入失败时触发(FullMode=DropWrite 且通道满,或通道已完成)</summary>
    public event EventHandler<OutputDroppedEventArgs<TOut>>? OutputMessageDropped;

    /// <summary>订阅输出丢弃事件 — 返回取消凭证（ADR 0219）。</summary>
    public IDisposable SubscribeOutputMessageDropped(EventHandler<OutputDroppedEventArgs<TOut>> handler) {
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        OutputMessageDropped += handler;
        return new ActorSubscriptionDisposable(() => OutputMessageDropped -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>未处理消息事件 — Handle 中调 Unhandled(msg) 时触发(Akka 对齐)</summary>
    public event EventHandler<UnhandledMessage>? UnhandledMessage;

    /// <summary>订阅未处理消息事件 — 返回取消凭证（ADR 0219）。</summary>
    public IDisposable SubscribeUnhandledMessage(EventHandler<UnhandledMessage> handler) {
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313
        UnhandledMessage += handler;
        return new ActorSubscriptionDisposable(() => UnhandledMessage -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>
    /// 向 Actor 同步发送命令 — Tell 模式(射后不理,不阻塞调用方)。
    /// <para>TryWrite(非阻塞),通道满时后台重试(16次+指数退避+换流水号),射后不理不阻塞Actor消费循环。</para>
    /// <para>16次重试失败触发 <see cref="SendFailed"/> 事件(不丢弃,外部可计入死信队列)。</para>
    /// <para>背压信号通过 <see cref="ReceiveBackpressureSignal"/> 接收,重试时消费延迟信号。</para>
    /// <para><b>⚠️ Tell vs Ask</b>:此方法是 Tell(只保证消息入队,不保证 Consumer 已处理)。</para>
    /// <para><b>⚠️ Dispose/DisposeAsync 路径禁止用 Ask</b>(线程池饥饿时 await tcs.Task 死锁)。</para>
    /// <para><b>⚠️ FIFO 不保证</b>:消息入队失败进入重试队列后,可能晚于后续成功入队的消息被消费,命令顺序不保证严格 FIFO。</para>
    /// </summary>
    /// <param name="cmd">命令实例</param>
    /// <param name="sender">发送者引用(null=无 sender,Actor 间通信时传入回复目标,Handle 中通过 <see cref="Sender"/> 获取)</param>
    /// <exception cref="ObjectDisposedException">Actor 已释放</exception>
    public void Tell(TCommand cmd, object? sender = null) {
        ThrowIfDisposed();

        var envelope = new MessageEnvelope<TCommand>(cmd, sender);
        if (_runtime.InputChannel.Writer.TryWrite(envelope)) {
            CheckInputWatermark();
            return;
        }
        if (!_runtime.RetryEngine.TryEnqueue(new RetryEntry<TCommand>(cmd, 1, sender))) {
            _logger?.LogWarning("[Actor:{ActorId}] 重试队列满,首次入队失败,触发SendFailed", Id);
            RaiseSendFailed(cmd, 0);
        }
    }

    /// <summary>触发 SendFailed 事件 — 逐个调用handler,一个异常不阻断其余(P0-C: 事件多播异常隔离)</summary>
    private void RaiseSendFailed(TCommand command, int retryCount) {
        RaiseEvent(SendFailed, this, new BackpressureSendFailedEventArgs<TCommand>(command, retryCount), "SendFailed");
    }

    /// <summary>安全触发事件 — 逐个调用handler,每个独立try-catch,一个handler异常不影响其余</summary>
    private void RaiseEvent<TArgs>(EventHandler<TArgs>? handler, object sender, TArgs args, string eventName) {
        if (handler is null) return;
        foreach (var h in handler.GetInvocationList()) {
            try {
                ((EventHandler<TArgs>)h)(sender, args);
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "[Actor:{ActorId}] {EventName} 订阅者异常忽略", Id, eventName);
            }
        }
    }

    /// <summary>
    /// 尝试将重试条目回写到重试队列 — 超过最大重试次数或重试队列满时触发 SendFailed。
    /// 返回 true 表示成功回写,false 表示失败(已触发 SendFailed)。
    /// </summary>
    /// <param name="entry">待回写的重试条目</param>
    internal bool TryRequeueRetryEntry(RetryEntry<TCommand> entry) => _runtime.RetryEngine.TryRequeue(entry);

    /// <summary>
    /// 直接触发 SendFailed 事件 — 供测试确定性验证事件多播异常隔离(P0-C)。
    /// <para>消除 RunLoopAsync 后台消费时序依赖:测试无需占位 retry queue + 背压信号抢跑,直接调此方法验证多播。</para>
    /// </summary>
    /// <param name="command">触发 SendFailed 的命令</param>
    /// <param name="retryCount">重试次数</param>
    internal void RaiseSendFailedForTest(TCommand command, int retryCount = 0) => RaiseSendFailed(command, retryCount);

    /// <summary>重试队列 — 供测试直接写入构造边界条件(内部接口,转发至 MessageRetryEngine)</summary>
    internal Channel<RetryEntry<TCommand>> RetryQueueInternal => _runtime.RetryEngine.RetryQueue;

    /// <summary>
    /// 接收远程背压信号 — 写入延迟信号队列,供重试时消费
    /// </summary>
    /// <param name="suggestedDelay">建议延迟时间</param>
    public void ReceiveBackpressureSignal(TimeSpan suggestedDelay) => _runtime.RetryEngine.ReceiveBackpressureSignal(suggestedDelay);

    /// <summary>
    /// 向 Actor 同步尝试发送命令 — Tell 模式(发消息即走)，<b>保证严格 FIFO</b>。
    /// <para>通道已关闭、已释放或(有界通道)已满时返回 false。</para>
    /// <para><b>⚠️ Dispose 路径首选</b>:DisposeAsync 中用 TrySend 发清理命令,不阻塞等待 Consumer,避免线程池饥饿死锁。</para>
    /// <para><b>与 <see cref="Tell"/> 区别</b>:Tell 入队失败进重试队列(不保证FIFO);TrySend 入队失败返回false(保证FIFO,调用方自行处理)。</para>
    /// </summary>
    /// <param name="cmd">命令实例</param>
    /// <param name="sender">发送者引用(null=无 sender)</param>
    /// <returns>true 表示已入队,false 表示未入队</returns>
    public bool TrySend(TCommand cmd, object? sender = null) {
        if (Volatile.Read(ref _disposed) != 0) return false;
        var written = _runtime.InputChannel.Writer.TryWrite(new MessageEnvelope<TCommand>(cmd, sender));
        if (written) {
            CheckInputWatermark();
        }
        return written;
    }

    /// <summary>
    /// TrySend 的语义别名 — 强调严格 FIFO 保证(P1-4)。
    /// <para>入队失败直接返回 false,不进重试队列,不丢消息(调用方自行重试或计入死信)。</para>
    /// <para>适合需要严格命令顺序的场景(如状态机、事务序列)。</para>
    /// </summary>
    /// <param name="cmd">命令实例</param>
    /// <param name="sender">发送者引用(null=无 sender)</param>
    /// <returns>true 表示已入队,false 表示未入队</returns>
    public bool TryTell(TCommand cmd, object? sender = null) => TrySend(cmd, sender);

    /// <summary>
    /// Actor 主动推送消息到输出 Channel — 外部通过 OutputAsync 拉取。
    /// <para>输出通道满(FullMode=DropWrite)或通道已完成时返回 false 并触发 <see cref="OutputMessageDropped"/> 事件。</para>
    /// <para>FullMode=DropOldest 时 TryWrite 总返回 true(丢弃最老消息腾位置,静默不触发事件)。</para>
    /// </summary>
    /// <param name="msg">输出消息</param>
    /// <returns>true 表示已写入,false 表示被丢弃(通道满或已完成)</returns>
    protected bool TryPublish(TOut msg) {
        if (Volatile.Read(ref _disposed) != 0) return false;
        var ok = _runtime.OutputChannel.Writer.TryWrite(msg);
        if (!ok) {
            RaiseEvent(OutputMessageDropped, this, new OutputDroppedEventArgs<TOut>(msg), nameof(OutputMessageDropped));
            _logger?.LogWarning("[Actor:{ActorId}] TryPublish 消息被丢弃", Id);
        }
        return ok;
    }

    /// <summary>TryPublish 内部接口 — 供测试直接调用,不依赖 Consumer 调度时序</summary>
    internal bool TryPublishInternal(TOut msg) => TryPublish(msg);

    /// <summary>
    /// 注册 in-flight 任务 — 子类 Handle 里 fire-and-forget 启动的任务应通过此方法注册。
    /// <para>DisposeAsync 在 Consumer 退出后自动等待所有注册的 in-flight 任务完成,确保资源真正释放。</para>
    /// <para>ADR 0155 — 统一 FireAndForgetTracker / in-flight 守卫基础设施（docs/implemented/adr/security_concurrency/0155-unified-fire-and-forget-infrastructure.md）。</para>
    /// </summary>
    /// <param name="task">fire-and-forget 启动的任务引用</param>
    protected void RegisterInFlight(Task task) {
        // 不调 ThrowIfDisposed — Dispose 与 Handle 存在竞态:Dispose 设 _disposed=1 后,
        // Handle 里的 RegisterInFlight 若抛异常则任务不入队列,Dispose 的 WhenAll 空集合立即完成(CI #691 根因)。
        // 任务已 fire-and-forget 启动,必须入队让 Dispose 等待,否则泄漏。
        // 安全保证:RegisterInFlight 仅在 Handle 内调用,Handle 在 Consumer 线程串行执行,
        // Consumer 退出(await _runtime.ConsumerTask)前所有 RegisterInFlight 已完成,Dispose 的 ToArray 必包含全部 in-flight 任务。
        _runtime.InFlightTracker.RegisterExistingTask(task);
    }

    /// <summary>in-flight 任务当前数 — 供测试验证清理有效性(DSG033 方案B)</summary>
    internal int InFlightCountForTest => _runtime.InFlightTracker.Count;

    /// <summary>
    /// 外部拉取输出流 — 阻塞式 IAsyncEnumerable。
    /// </summary>
    public async IAsyncEnumerable<TOut> OutputAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default) {
        await foreach (var item in _runtime.OutputChannel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false)) {
            yield return item;
        }
    }

    private void CheckInputWatermark() {
        if (_runtime.WatermarkMonitor is null) return;
        if (_runtime.WatermarkMonitor.Check(InputCount, GetType().Name, out var args) && args is not null) {
            RaiseEvent(InputWatermarkReached, this, args, "InputWatermarkReached");
        }
    }

    /// <summary>
    /// 标记消息未处理 — 子类在 Handle 中遇到不认识的消息时调用,触发 <see cref="UnhandledMessage"/> 事件(Akka 对齐)。
    /// <para>语义:Actor 收到消息但无法处理,通知外部用于调试或日志。</para>
    /// </summary>
    /// <param name="message">未处理的消息</param>
    protected void Unhandled(object message) {
        RaiseEvent(UnhandledMessage, this, new UnhandledMessage(message, Sender, ActorId.From(Id)), nameof(UnhandledMessage));
    }

    /// <summary>
    /// 子类实现命令处理逻辑 — 由 Consumer 线程串行同步调用,此方法内访问实例可变状态无需锁。
    /// <para><b>⚠️ 同步 Handle 铁律</b>:</para>
    /// <para>1. <b>禁止 async/await</b> — 签名为 void,编译器无法阻止 async lambda,但运行时会破坏 Consumer 串行不变量</para>
    /// <para>2. <b>禁止阻塞 I/O</b> — 同步文件/网络 I/O 会卡死 Consumer 线程,所有 I/O 委托给 I/O Actor(Tell)</para>
    /// <para>3. <b>fire-and-forget 必须回投</b> — Task.Run 中异步操作完成后必须 Self.Tell 回投结果,不得直接修改状态</para>
    /// <para>4. <b>禁止返回 Task</b> — 异步 Handle 会导致 ConsumeLoop 提前消费下一条命令,破坏 FIFO 顺序</para>
    /// <para>违反以上任一规约将导致:命令乱序、状态竞态、Consumer 死锁。参见 ADR 0118。</para>
    /// </summary>
    /// <param name="command">待处理命令</param>
    /// <param name="ct">取消令牌(Actor 释放时触发取消)</param>
    protected abstract void Handle(TCommand command, CancellationToken ct);

    /// <summary>行为栈 — Become/BecomeStacked/UnbecomeStacked 管理(Akka 对齐)</summary>
    private readonly ActorBehaviorStack<TCommand> _behaviorStack = new();

    /// <summary>
    /// 替换当前行为(不入栈) — UnbecomeStacked 不会恢复到此行为之前的状态。
    /// <para>适合不可逆状态转换(如初始化→运行态)。</para>
    /// <para>⚠️ 仅在 Handle/行为内调用(Consumer 线程),禁止跨线程调用。</para>
    /// </summary>
    /// <param name="receive">新行为委托</param>
    protected void Become(ActorReceive<TCommand> receive) => _behaviorStack.Become(receive);

    /// <summary>
    /// 压入新行为(入栈) — UnbecomeStacked 弹出恢复上一个行为。
    /// <para>可逆状态转换(如临时进入处理态后恢复)。</para>
    /// <para>⚠️ 仅在 Handle/行为内调用(Consumer 线程),禁止跨线程调用。</para>
    /// </summary>
    /// <param name="receive">新行为委托</param>
    protected void BecomeStacked(ActorReceive<TCommand> receive) => _behaviorStack.BecomeStacked(receive);

    /// <summary>
    /// 弹出行为 — 恢复到上一个 BecomeStacked 之前的行为。
    /// <para>栈空时无操作(保持当前行为)。</para>
    /// <para>⚠️ 仅在 Handle/行为内调用(Consumer 线程),禁止跨线程调用。</para>
    /// </summary>
    protected void UnbecomeStacked() => _behaviorStack.UnbecomeStacked();

    /// <summary>当前消息的发送者 — AsyncLocal 跨 await 流转,Handle 中获取 Tell 时传入的 sender(Akka 对齐)</summary>
    private readonly AsyncLocal<object?> _currentSender = new();

    /// <summary>
    /// 当前消息的发送者 — 在 Handle/行为中调用,获取 Tell 时传入的 sender 引用(Akka 对齐)。
    /// <para>null 表示无 sender(外部 Tell 未传 sender)。</para>
    /// </summary>
    protected object? Sender => _currentSender.Value;

    /// <summary>
    /// Actor 上下文 — 封装 Self/Sender/IsDisposed 统一入口(Akka 对齐)。
    /// <para>在 Handle 中通过 <c>Context.Sender</c> 访问当前消息发送者。</para>
    /// </summary>
    protected IActorContext Context { get; }

    /// <summary>
    /// Actor 定时器 — 绑定到生命周期的定时器,Dispose 时自动取消所有(Akka 对齐)。
    /// </summary>
    protected ActorTimers<TCommand> Timers { get; }

    private sealed class ActorContextImpl(ActorBase<TCommand, TOut> actor) : IActorContext {
        /// <summary>自身 Actor Id</summary>
        public string Self => actor.Id;
        /// <summary>当前消息发送者</summary>
        public object? Sender => actor._currentSender.Value;
        /// <summary>Actor 是否已释放</summary>
        public bool IsDisposed => actor.IsDisposed;
    }

    /// <summary>ReceiveTimeout 配置 — 0=不启用,>0=超时 tick 数(Akka 对齐)</summary>
    private long _receiveTimeoutTicks;

    /// <summary>
    /// 设置空闲超时 — 在指定时间内无消息则触发 <see cref="OnReceiveTimeout"/>(Akka 对齐)。
    /// <para>收到任何消息后重置计时器。<c>TimeSpan.Zero</c> 或负值取消超时。</para>
    /// <para>⚠️ 仅在 Handle/构造函数中调用(Consumer 线程),禁止跨线程调用。</para>
    /// </summary>
    /// <param name="timeout">空闲超时阈值(Zero/负值=取消)</param>
    protected void SetReceiveTimeout(TimeSpan timeout) {
        Interlocked.Exchange(ref _receiveTimeoutTicks, timeout <= TimeSpan.Zero ? 0 : timeout.Ticks);
    }

    /// <summary>
    /// 空闲超时回调 — 设置 <see cref="SetReceiveTimeout"/> 后,指定时间内无消息时调用(Akka 对齐)。
    /// <para>在 Consumer 线程调用,子类可重写处理超时(如发心跳、清理资源)。</para>
    /// </summary>
    protected virtual void OnReceiveTimeout() { }

    /// <summary>消息暂存队列 — Stash/Unstash/UnstashAll 管理(Akka 对齐)</summary>
    private readonly ActorMessageStash<TCommand> _messageStash;

    /// <summary>
    /// 暂存当前消息 — 存入内部队列,稍后 Unstash 取出处理(Akka 对齐)。
    /// <para>⚠️ 仅在 Handle/行为内调用(Consumer 线程),Stash 后通常 return 不处理当前消息。</para>
    /// </summary>
    protected void Stash() => _messageStash.Stash();

    /// <summary>
    /// 取出一条暂存消息 — FIFO 顺序 Tell 回自己,进入 Channel 尾部(Akka 对齐)。
    /// <para>⚠️ 仅在 Handle/行为内调用(Consumer 线程)。</para>
    /// </summary>
    protected void Unstash() => _messageStash.Unstash();

    /// <summary>
    /// 取出所有暂存消息 — FIFO 顺序 Tell 回自己(Akka 对齐)。
    /// <para>⚠️ 仅在 Handle/行为内调用(Consumer 线程)。</para>
    /// </summary>
    protected void UnstashAll() => _messageStash.UnstashAll();

    /// <summary>Actor 启动前调用(构造函数末尾,Consumer 启动前)— 初始化资源(DSG033 S2)</summary>
    protected virtual void PreStart() { }

    /// <summary>Actor 停止后调用(DisposeAsync 中 Consumer 退出后)— 释放资源(DSG033 S2)</summary>
    protected virtual void PostStop() { }

    /// <summary>Actor 停止后异步释放(DisposeAsync 中 Consumer 退出后,PostStop 之后)— 异步资源释放(DSG033 S2)</summary>
    protected virtual ValueTask PostStopAsync() => ValueTask.CompletedTask;

    /// <summary>
    /// Consumer 处理单条命令异常的回调 — 默认忽略,子类可重写以记录日志或计数。
    /// <para>此方法在 Consumer 线程内调用,不应抛异常(抛出会被吞掉)。</para>
    /// </summary>
    /// <param name="ex">命令处理异常</param>
    protected virtual void OnConsumerError(Exception ex) { }

    /// <summary>
    /// 幂等去重存储 — 双 Tell 协议的 Consumer 端幂等守卫。
    /// <para>设置后,ConsumeLoop 对实现 <see cref="IRequestCommand"/> 的命令检查缓存:</para>
    /// <para>命中 → 调用 <see cref="IRequestCommand.TryRestoreFromCache"/> 恢复结果(调用命令自带 OnSuccess 回调) → 跳过 Handle</para>
    /// <para>未命中 → 执行 Handle(派生类自行 TryRegister 缓存结果)</para>
    /// <para>null=不启用幂等去重(默认)。派生类在构造函数中设置。</para>
    /// </summary>
    protected IIdempotencyStore? IdempotencyStore { get; private set; }

    private async Task ConsumeLoopAsync() {
        using var actorScope = AsyncFlowIdentity.EnterActorScope(ActorId.From(Id));
        try {
            while (true) {
                var ticks = Interlocked.Read(ref _receiveTimeoutTicks);
                if (ticks > 0) {
                    var t = TimeSpan.FromTicks(ticks);
                    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_runtime.Cts.Token);
                    linkedCts.CancelAfter(t);
                    bool hasData;
                    try {
                        hasData = await _runtime.InputChannel.Reader.WaitToReadAsync(linkedCts.Token).ConfigureAwait(false);
                    } catch (OperationCanceledException) when (linkedCts.IsCancellationRequested && !_runtime.Cts.IsCancellationRequested) {
                        try { OnReceiveTimeout(); } catch (Exception ex) { HandleConsumerErrorSafe(ex); }
                        continue;
                    }
                    if (!hasData) break;
                } else {
                    if (!await _runtime.InputChannel.Reader.WaitToReadAsync(_runtime.Cts.Token).ConfigureAwait(false)) break;
                }
                while (_runtime.InputChannel.Reader.TryRead(out var envelope)) {
                    _currentSender.Value = envelope.Sender;
                    if (!ProcessSingleCommand(envelope.Command, _runtime.Cts.Token)) return;
                }
            }
        } catch (OperationCanceledException) { }
    }

    /// <summary>
    /// 处理单条命令 — 幂等守卫+Handle+异常处理,供测试直接调用(不依赖 Consumer 调度时序)。
    /// <para>确定性验证入口:测试直接调用此方法处理单条命令,无需启动 Consumer 循环/无需 Tell+等待调度。</para>
    /// <para>时序分离:ConsumeLoopAsync 只负责循环编排(时序),本方法负责单条命令处理(确定性)。</para>
    /// </summary>
    /// <param name="cmd">待处理命令</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>true=已处理(或幂等跳过);false=Actor 关闭需退出循环</returns>
    internal bool ProcessSingleCommand(TCommand cmd, CancellationToken ct) {
        CheckInputWatermark();

        if (cmd is IPoisonPill) {
            TriggerPoisonPillStop();
            return false;
        }

        if (cmd is IIdentify identify) {
            if (Sender is ActorIdentify.ReplyChannel channel) {
                channel.Reply(new ActorIdentity(identify.CorrelationId, this));
            }
            return true;
        }

        try {
            OnBeforeProcessCommand();
            if (_runtime.IdempotencyGate.TryRestore(cmd)) {
                return true;
            }
            _messageStash.SetCurrent(cmd);
            var behavior = _behaviorStack.Current;
            if (behavior is not null) {
                behavior(cmd, ct);
            } else {
                Handle(cmd, ct);
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            return false;
        } catch (Exception ex) {
            HandleConsumerErrorSafe(ex);
        }
        return true;
    }

    /// <summary>处理命令前检查 — 子类可重写以加前置守卫(如 DeathPact:watch 的子终止后抛异常)</summary>
    protected virtual void OnBeforeProcessCommand() { }

    /// <summary>安全调用 OnConsumerError — 回调异常吞掉记日志(不传播,不中断 Consumer)</summary>
    private void HandleConsumerErrorSafe(Exception ex) {
        try {
            OnConsumerError(ex);
        } catch (Exception innerEx) {
            _logger?.LogError(innerEx, "[Actor:{ActorId}] OnConsumerError 异常忽略", Id);
        }
    }

    /// <summary>判断背压信号是否需要延迟重试 — 纯函数,不依赖 Actor 状态/时序,供确定性测试</summary>
    /// <param name="suggestedDelay">背压信号建议延迟</param>
    /// <returns>true=需要延迟(正延迟);false=立即重试(零或负延迟)</returns>
    internal static bool ShouldDelayRetry(TimeSpan suggestedDelay) => suggestedDelay > TimeSpan.Zero;

    /// <summary>
    /// 标准背压回调 — 根据水位层级计算延迟并异步重试发送命令。
    /// <para><b>层级策略</b>:</para>
    /// <para>Critical: 延迟 signal.SuggestedDelay(100ms×超出量,上限1s)后重试</para>
    /// <para>High: 延迟 signal.SuggestedDelay(50ms)后重试</para>
    /// <para>Normal: 立即重试(恢复生产)</para>
    /// <para>回调在 Consumer 线程执行,重试通过 fire-and-forget 异步调度,不阻塞 Consumer。</para>
    /// </summary>
    /// <param name="resend">重试委托 — 延迟后调用,重新发送命令(如 TrySend(cmd))</param>
    /// <param name="logger">日志记录器(null=静默,resend 异常时记录)</param>
    /// <param name="ct">取消令牌(Actor 释放时取消延迟重试,避免 Dispose 后残留后台任务)</param>
    /// <returns>标准背压回调,可直接作为命令的 OnBackpressure 参数</returns>
    public static Action<BackpressureSignal> CreateBackpressureHandler(Action resend, ILogger? logger = null, CancellationToken ct = default) {
        var capturedFlow = AsyncFlowIdentity.Capture();
        var capturedWaitGraph = _askWaitGraph.Value;

        return signal => {
            if (ShouldDelayRetry(signal.SuggestedDelay)) {
                _ = FireAndForgetTask<Unit>.Run(async _ => {
                    try {
                        using var flowScope = AsyncFlowIdentity.Restore(capturedFlow);
                        _askWaitGraph.Value = capturedWaitGraph;
                        await Task.Delay(signal.SuggestedDelay, ct).ConfigureAwait(false);
                        resend();
                    } catch (OperationCanceledException) {
                    } catch (Exception ex) {
                        logger?.LogWarning(ex, "CreateBackpressureHandler resend 异常忽略");
                    }
                }, "backpressure-retry",
                ex => logger?.LogWarning(ex, "CreateBackpressureHandler resend 异常忽略"));
            } else {
                try {
                    using var flowScope = AsyncFlowIdentity.Restore(capturedFlow);
                    _askWaitGraph.Value = capturedWaitGraph;
                    resend();
                } catch (Exception ex) { logger?.LogWarning(ex, "CreateBackpressureHandler resend 异常忽略"); }
            }
        };
    }

    private void ThrowIfDisposed() {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(GetType().Name);
    }

    /// <summary>
    /// Ask 模式等待回复 — 内置死锁检测(超时抛 <see cref="ActorAskDeadlockException"/>) + 等待图环检测(防循环 Ask 死锁)。
    /// <para><b>⚠️ Ask vs Tell</b>:Ask = 发消息等回复(阻塞当前线程);Tell = 发消息即走(fire-and-forget)。</para>
    /// <para><b>死锁风险</b>:Ask 依赖 Consumer 被调度,Consumer 无法运行 → tcs 永不完成 → 死锁。</para>
    /// <para>此方法加超时守卫,超时抛带诊断信息的异常,避免永久挂死。</para>
    /// <para><b>等待图环检测</b>:通过线程ID自动识别调用方Actor,记入等待图,检测到环(A等B且B等A)抛 <see cref="ActorCyclicAskException"/>。</para>
    /// <para><b>规则</b>:Dispose/DisposeAsync 路径禁止用 Ask(改用 Tell/TrySend);查询路径用 Ask 但必须经此方法加超时。</para>
    /// </summary>
    /// <typeparam name="T">回复类型</typeparam>
    /// <param name="tcs">回复源(由调用方创建,命令发送后传入)</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="timeoutMs">超时(默认10s,超时抛死锁诊断异常)</param>
    /// <exception cref="ActorAskDeadlockException">Ask 超时 — 可能线程池饥饿导致 Consumer 无法调度</exception>
    /// <exception cref="ActorCyclicAskException">等待图检测到环 — 循环 Ask 死锁</exception>
    protected async Task<T> AskAwait<T>(TaskCompletionSource<T> tcs, CancellationToken ct = default, int? timeoutMs = null) {
        var effectiveTimeoutMs = timeoutMs ?? FeatureFlagCatalog.GetInt("ActorBase.AskTimeoutMs");
        using var waitScope = EnterWaitGraph(TryGetCallerActorId());
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(effectiveTimeoutMs);
        try {
            return await tcs.Task.WaitAsync(linkedCts.Token).ConfigureAwait(false);
        } catch (OperationCanceledException) when (IsTimeoutCancellation(ct)) {
            throw CreateAskDeadlockException(GetType().Name, effectiveTimeoutMs);
        }
    }

    /// <summary>
    /// Ask 模式等待回复(无返回值) — 内置死锁检测 + 等待图环检测,非泛型重载
    /// </summary>
    protected async Task AskAwait(TaskCompletionSource tcs, CancellationToken ct = default, int? timeoutMs = null) {
        var effectiveTimeoutMs = timeoutMs ?? FeatureFlagCatalog.GetInt("ActorBase.AskTimeoutMs");
        using var waitScope = EnterWaitGraph(TryGetCallerActorId());
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(effectiveTimeoutMs);
        try {
            await tcs.Task.WaitAsync(linkedCts.Token).ConfigureAwait(false);
        } catch (OperationCanceledException) when (IsTimeoutCancellation(ct)) {
            throw CreateAskDeadlockException(GetType().Name, effectiveTimeoutMs);
        }
    }

    /// <summary>计算指数退避延迟(ms) — 100×2^attempt,上限5000,attempt>10 钳制为10防溢出</summary>
    /// <param name="attempt">当前重试次数(0基)</param>
    /// <returns>退避延迟(ms): attempt=0→100, 1→200, 2→400, ..., ≥10→5000(上限)</returns>
    internal static int ComputeBackoffDelayMs(int attempt) {
        var baseDelayMs = FeatureFlagCatalog.GetInt("ActorBase.BackoffBaseDelayMs");
        var maxDelayMs = FeatureFlagCatalog.GetInt("ActorBase.BackoffMaxDelayMs");
        var maxExponent = FeatureFlagCatalog.GetInt("ActorBase.BackoffMaxExponent");
        if (attempt < 0) return baseDelayMs;
        var clamped = Math.Min(attempt, maxExponent);
        return Math.Min(baseDelayMs * (1 << clamped), maxDelayMs);
    }

    /// <summary>计算总超时(ms) — singleTimeoutMs × (maxRetries+1),用于诊断异常消息</summary>
    /// <para>用 long 计算后钳制到 int.MaxValue,防止 int 乘法溢出(如 singleTimeoutMs=int.MaxValue, maxRetries=1)。</para>
    internal static int ComputeTotalTimeoutMs(int singleTimeoutMs, int maxRetries) {
        var total = (long)singleTimeoutMs * ((long)maxRetries + 1);
        return total > int.MaxValue ? int.MaxValue : (int)total;
    }

    /// <summary>判断命令是否幂等 — 实现 IIdempotent 标记接口</summary>
    internal static bool IsIdempotentCommand(TCommand cmd) => cmd is IIdempotent;

    /// <summary>判断取消是否由超时触发(而非外部取消令牌) — OperationCanceledException 捕获时调用</summary>
    /// <param name="externalCt">外部取消令牌(非 linkedCts)</param>
    /// <returns>true=超时触发(外部令牌未取消);false=外部取消触发</returns>
    internal static bool IsTimeoutCancellation(CancellationToken externalCt) => !externalCt.IsCancellationRequested;

    /// <summary>创建 Ask 死锁异常 — 封装诊断信息构造,供 AskAwait/AskWithRetryAsync 统一调用</summary>
    internal static ActorAskDeadlockException CreateAskDeadlockException(string actorName, int timeoutMs)
        => new(actorName, timeoutMs);

    /// <summary>
    /// Ask 重试模式等待回复 — 内置重试16次+指数退避+全图环检测+幂等支持。
    /// <para><b>与 AskAwait 区别</b>:此方法接收命令工厂委托,内部重试时重新发送命令;AskAwait 只等待已有 tcs。</para>
    /// <para><b>重试策略</b>:单次超时 <paramref name="singleTimeoutMs"/>,超时后指数退避(100ms×2^attempt),最多重试 <paramref name="maxRetries"/> 次。</para>
    /// <para><b>幂等</b>:命令实现 <see cref="IIdempotent"/> 标记接口时,重试安全(无副作用);非幂等命令重试由调用方确保安全。</para>
    /// <para><b>全图环检测</b>:DFS 遍历等待图,检测间接环(A→B→C→A),不仅检测直接环。</para>
    /// <para><b>总超时</b> = singleTimeoutMs × (maxRetries+1) + 退避总和,超过抛 <see cref="ActorAskDeadlockException"/>。</para>
    /// </summary>
    /// <typeparam name="T">回复类型</typeparam>
    /// <param name="commandFactory">命令工厂 — 接收新 TCS,返回命令实例(每次重试创建新 TCS 和新命令)</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="singleTimeoutMs">单次超时(默认10s,每次重试等待此超时)</param>
    /// <param name="maxRetries">最大重试次数(默认16,总尝试=maxRetries+1)</param>
    /// <param name="allowNonIdempotentRetry">false=非IIdempotent命令重试直接抛异常;true=仅打日志(默认)</param>
    /// <exception cref="ActorAskDeadlockException">重试耗尽仍超时 — 可能线程池饥饿或 Consumer 阻塞</exception>
    /// <exception cref="ActorCyclicAskException">等待图检测到环(含间接环) — 循环 Ask 死锁</exception>
    /// <exception cref="InvalidOperationException">allowNonIdempotentRetry=false 且命令未实现 IIdempotent</exception>
    protected async Task<T> AskWithRetryAsync<T>(
        Func<TaskCompletionSource<T>, TCommand> commandFactory,
        CancellationToken ct = default,
        int? singleTimeoutMs = null,
        int? maxRetries = null,
        bool allowNonIdempotentRetry = true) {
        var effectiveSingleTimeoutMs = singleTimeoutMs ?? FeatureFlagCatalog.GetInt("ActorBase.RetrySingleTimeoutMs");
        var effectiveMaxRetries = maxRetries ?? FeatureFlagCatalog.GetInt("ActorBase.RetryMaxRetries");
        using var waitScope = EnterWaitGraph(TryGetCallerActorId());
        for (var attempt = 0; attempt <= effectiveMaxRetries; attempt++) {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cmd = commandFactory(tcs);
            var cmdType = cmd?.GetType().Name ?? "null";
            if (!allowNonIdempotentRetry && !IsIdempotentCommand(cmd)) {
                throw new InvalidOperationException($"AskWithRetryAsync: 命令 {cmdType} 未实现 IIdempotent，不允许重试");
            }
            if (!IsIdempotentCommand(cmd)) {
                _logger?.LogWarning("[Actor:{ActorId}] AskWithRetryAsync 使用非幂等命令 {CmdType}, 重试可能产生重复副作用", Id, cmdType);
            }
            if (!TrySend(cmd)) {
                if (attempt >= effectiveMaxRetries)
                    throw CreateAskDeadlockException(GetType().Name, ComputeTotalTimeoutMs(effectiveSingleTimeoutMs, effectiveMaxRetries));
                var delayMs = ComputeBackoffDelayMs(attempt);
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
                continue;
            }
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linkedCts.CancelAfter(effectiveSingleTimeoutMs);
            try {
                return await tcs.Task.WaitAsync(linkedCts.Token).ConfigureAwait(false);
            } catch (OperationCanceledException) when (IsTimeoutCancellation(ct)) {
                if (attempt >= effectiveMaxRetries)
                    throw CreateAskDeadlockException(GetType().Name, ComputeTotalTimeoutMs(effectiveSingleTimeoutMs, effectiveMaxRetries));
                var delayMs = ComputeBackoffDelayMs(attempt);
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
            }
        }
        throw CreateAskDeadlockException(GetType().Name, ComputeTotalTimeoutMs(effectiveSingleTimeoutMs, effectiveMaxRetries));
    }

    /// <summary>
    /// Ask 重试模式等待回复(无返回值)— 内置重试16次+指数退避+全图环检测,非泛型重载。
    /// </summary>
    /// <param name="commandFactory">命令工厂 — 接收新 TCS,返回命令实例</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="singleTimeoutMs">单次超时(默认10s)</param>
    /// <param name="maxRetries">最大重试次数(默认16)</param>
    /// <param name="allowNonIdempotentRetry">false=非IIdempotent命令重试直接抛异常;true=仅打日志(默认)</param>
    protected async Task AskWithRetryAsync(
        Func<TaskCompletionSource, TCommand> commandFactory,
        CancellationToken ct = default,
        int? singleTimeoutMs = null,
        int? maxRetries = null,
        bool allowNonIdempotentRetry = true) {
        var effectiveSingleTimeoutMs = singleTimeoutMs ?? FeatureFlagCatalog.GetInt("ActorBase.RetrySingleTimeoutMs");
        var effectiveMaxRetries = maxRetries ?? FeatureFlagCatalog.GetInt("ActorBase.RetryMaxRetries");
        using var waitScope = EnterWaitGraph(TryGetCallerActorId());
        for (var attempt = 0; attempt <= effectiveMaxRetries; attempt++) {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var cmd = commandFactory(tcs);
            var cmdType = cmd?.GetType().Name ?? "null";
            if (!allowNonIdempotentRetry && !IsIdempotentCommand(cmd)) {
                throw new InvalidOperationException($"AskWithRetryAsync: 命令 {cmdType} 未实现 IIdempotent，不允许重试");
            }
            if (!IsIdempotentCommand(cmd)) {
                _logger?.LogWarning("[Actor:{ActorId}] AskWithRetryAsync 使用非幂等命令 {CmdType}, 重试可能产生重复副作用", Id, cmdType);
            }
            if (!TrySend(cmd)) {
                if (attempt >= effectiveMaxRetries)
                    throw CreateAskDeadlockException(GetType().Name, ComputeTotalTimeoutMs(effectiveSingleTimeoutMs, effectiveMaxRetries));
                var delayMs = ComputeBackoffDelayMs(attempt);
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
                continue;
            }
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linkedCts.CancelAfter(effectiveSingleTimeoutMs);
            try {
                await tcs.Task.WaitAsync(linkedCts.Token).ConfigureAwait(false);
                return;
            } catch (OperationCanceledException) when (IsTimeoutCancellation(ct)) {
                if (attempt >= effectiveMaxRetries)
                    throw CreateAskDeadlockException(GetType().Name, ComputeTotalTimeoutMs(effectiveSingleTimeoutMs, effectiveMaxRetries));
                var delayMs = ComputeBackoffDelayMs(attempt);
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
            }
        }
        throw CreateAskDeadlockException(GetType().Name, ComputeTotalTimeoutMs(effectiveSingleTimeoutMs, effectiveMaxRetries));
    }

    /// <summary>
    /// 进入等待图作用域 — 在当前异步流的调用链本地图加边 callerId→Id,检测环,返回 scope(Dispose 恢复父图)。
    /// <para>等待图用 AsyncLocal 存储调用链本地图,避免全局静态图跨调用链污染/并发覆盖(Bug1 修复)。</para>
    /// <para>每次创建新 ImmutableDag 副本(从父图无锁快照复制),各异步流独立不竞态(P1-3 修复)。</para>
    /// <para>callerId 为 null 或等于自身时返回 null(无需加边)。</para>
    /// <para><b>⚠️ AsyncLocal 局限</b>:等待图依赖 AsyncLocal 上下文流动,跨裸线程/Task.Run 调用会丢失上下文,</para>
    /// <para>等待图断裂无法检测跨线程循环 Ask 死锁。Ask 调用链必须在同一异步流上下文内调用。</para>
    /// </summary>
    private AskWaitGraphTracker.WaitGraphScope? EnterWaitGraph(ActorId? callerId) {
        return _runtime.WaitGraphTracker.EnterScope(callerId, ActorId.From(Id));
    }

    private ActorId? TryGetCallerActorId() => AsyncFlowIdentity.CurrentActorId;

    /// <summary>
    /// PoisonPill 触发停止 — 取消 Consumer + 完成通道,fire-and-forget 触发 DisposeAsync 做完整清理(Akka 对齐)。
    /// <para>在 Consumer 线程内调用,不能 await 自己的 DisposeAsync(死锁),用 fire-and-forget。</para>
    /// <para>DisposeAsync 在 ThreadPool 线程 await _runtime.ConsumerTask,等 Consumer 退出后继续清理(in-flight/PostStop/CTS)。</para>
    /// </summary>
    private void TriggerPoisonPillStop() {
        _runtime.Cts.Cancel();
        _runtime.InputChannel.Writer.TryComplete();
        _runtime.OutputChannel.Writer.TryComplete();
        _runtime.RetryEngine.Complete();
        _ = DisposeAsync().AsTask();
    }

    /// <summary>
    /// 释放 Actor — 取消 Consumer、完成通道,等待 Consumer 真正退出后等待所有 in-flight 任务,最后释放 CTS。
    /// <para>Consumer 用 LongRunning 专用线程运行(不占线程池),Dispose await 不会导致线程池饥饿死锁。</para>
    /// <para>设计理由:fire-and-forget 会掩盖 Consumer 未完成清理的问题,改回 await 确保资源真正释放。</para>
    /// <para>in-flight 守卫:子类 Handle 里通过 <see cref="RegisterInFlight"/> 注册的任务,在 Consumer 退出后统一等待(ADR 0155)。</para>
    /// </summary>
    public virtual async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Timers.CancelAll();
        _runtime.Cts.Cancel();
        _runtime.InputChannel.Writer.TryComplete();
        _runtime.OutputChannel.Writer.TryComplete();
        _runtime.RetryEngine.Complete();
        try {
            var consumerTask = _runtime.ConsumerTask
                ?? throw new InvalidOperationException("Actor consumer task not started.");
            await consumerTask.ConfigureAwait(false);
        } catch (OperationCanceledException) { }
        try {
            await _runtime.RetryEngine.WaitForCompletionAsync().ConfigureAwait(false);
        } catch (OperationCanceledException) { }
        try {
            await _runtime.InFlightTracker.DisposeAsync().ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[Actor:{ActorId}] in-flight 任务异常忽略,继续释放 CTS", Id);
        }
        PostStop();
        await PostStopAsync().ConfigureAwait(false);
        _runtime.Cts.Dispose();
    }
}
