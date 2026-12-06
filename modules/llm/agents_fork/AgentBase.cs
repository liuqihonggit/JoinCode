
namespace Core.Agents.Coordinator;

/// <summary>
/// Agent 抽象基类 — 持有 LLM 对话循环、生命周期控制、任务/上下文/预算/输出
/// 子类（CoordinatorAgent、ExecutorAgent、ReasoningAgent）继承此类，自动获得对话能力
/// 压缩管线在阶段2 通过 IChatContextManager 内聚到此
/// </summary>
public class AgentBase : Entity, IAgent {
    /// <summary>LLM 查询引擎，用于发起对话请求</summary>
    protected readonly IQueryEngine _queryEngine;

    /// <summary>LLM 查询引擎（只读消费面 — 提示词透明化读取本轮 kernel 工具清单，TASK145）。</summary>
    public IQueryEngine QueryEngine => _queryEngine;
    /// <summary>日志记录器（可选），为 null 时不记录日志</summary>
    protected readonly ILogger? _logger;
    /// <summary>时钟服务，用于获取当前时间（便于测试注入）</summary>
    protected readonly IClockService _clock;
    /// <summary>上下文消息列表，累积对话上下文</summary>
    protected readonly List<string> _context;
    /// <summary>取消令牌源，控制 Agent 执行的取消</summary>
    protected readonly CancellationTokenSource _cts;
    /// <summary>暂停门闩 — 暂停时置位，恢复/超时解除；不发信号量，纯任务完成源</summary>
    private TaskCompletionSource? _pauseGate;
    /// <summary>暂停最长等待 — 超时自动恢复执行，避免无人恢复时永久卡住</summary>
    private static readonly TimeSpan PauseWaitTimeout = TimeSpan.FromSeconds(5);
    /// <summary>上次缓存安全参数（可选），用于 LLM 缓存复用</summary>
    protected JoinCode.Abstractions.LLM.Chat.CacheSafeParams? _lastCacheSafeParams;

    // === 身份（ObjectId/UniqueId/CreatedAt 继承自 Entity）===
    /// <summary>智能体名称</summary>
    public string Name { get; }
    /// <summary>智能体角色</summary>
    public AgentRole Role { get; }
    /// <summary>执行器变体</summary>
    public ExecutorVariant? Variant { get; }
    /// <summary>父智能体 ObjectId</summary>
    public ObjectId? ParentObjectId { get; init; }

    // === 任务 ===
    /// <summary>任务描述</summary>
    public string Task { get; }
    /// <summary>
    /// 当前用户输入 — 主代理每轮对话前设置，优先于 Task 作为 prompt
    /// 子代理不设置（用 Task）
    /// </summary>
    public string? CurrentInput { get; set; }
    /// <summary>子代理选项</summary>
    public SubAgentOptions Options { get; }
    /// <summary>子代理上下文</summary>
    public SubAgentContext? Context { get; }
    /// <summary>任务执行状态</summary>
    public TaskExecutionStatus Status { get; set; }
    /// <summary>任务执行状态（别名，对齐命名）</summary>
    public TaskExecutionStatus State { get; set; }
    /// <summary>取消令牌源</summary>
    public CancellationTokenSource? CancellationTokenSource { get; set; }

    // === 上下文 ===
    /// <summary>聊天历史消息列表</summary>
    public MessageList ChatHistory { get; } = new();
    /// <summary>是否使用全新上下文（不继承父代理历史）</summary>
    public bool FreshContext { get; init; }

    // === 配置 ===
    /// <summary>系统提示词</summary>
    public string? SystemPrompt { get; init; }
    /// <summary>额外指令</summary>
    public string? Instruction { get; set; }

    // === 预算（不可变配置，创建时设定）===
    /// <summary>Agent 预算值对象 — Token 预算上限等预算约束</summary>
    public AgentBudget Budget { get; init; }

    // === Goal绑定 ===
    /// <summary>Goal 标识</summary>
    public string? GoalId { get; init; }
    /// <summary>图节点标识</summary>
    public string? GraphNodeId { get; init; }

    // === 输出（可变运行时累计）===
    /// <summary>Agent 输出值对象 — 已用 Token、完成轮数、执行输出、错误消息、路由</summary>
    public AgentOutput Output { get; }

    /// <summary>执行计数器，记录 Agent 已执行的对话轮数</summary>
    protected int _executionCount;

    /// <summary>
    /// 对话上下文管理器 — 每个 Agent 实例独立持有，包含压缩管线
    /// null 表示使用裸 MessageList（兼容旧行为），非 null 表示通过 ContextManager 管理对话
    /// 子类继承 AgentBase 自动获得此字段和压缩能力
    /// </summary>
    protected IChatContextManager? ContextManager;

    /// <summary>
    /// 用户输入转发队列 — 子代理运行期间用户追加的输入，每轮 LLM 调用前主动 TryDrain 消费
    /// null 表示不支持用户转发（默认）；由 ForkSpawnMiddleware 在创建子代理后注入
    /// </summary>
    public JoinCode.Abstractions.Interfaces.IAgentInputForwardQueue? InputForwardQueue { get; set; }

    /// <summary>
    /// T5.0: 契约变更通知队列 — 每轮 LLM 调用前消费，收到 ContractChanged 后通知 Worker 已同步主干
    /// 外部（MailboxPoller/AgentCoordinator）负责往队列里塞通知，AgentBase.DrainPendingUserInputs 消费
    /// null 表示未接入契约变更通知（默认）
    /// </summary>
    public ConcurrentQueue<string> ContractChangeNotifications { get; set; } = new();

    /// <summary>steer 打断信号（TASK063 — CoordinatorMessage.InterruptAndSend 路由触发）：
    /// volatile 标记，ExecuteStreamAsync chunk 循环每次迭代检查 — 置位后跳出当前流尽快收尾
    ///（收尾补发 Complete 兜底，转发消息在下轮开头 TryDrain 消费）；轮结束自动复位。</summary>
    private volatile bool _steerRequested;

    /// <summary>
    /// 延迟邮件服务 — 每轮 LLM 调用前消费到期延迟邮件, 注入 ChatHistory
    /// null 表示未接入延迟邮件(默认); 由 ForkSpawnMiddleware 注入
    /// </summary>
    public JoinCode.Abstractions.Interfaces.IDeferredMailService? DeferredMailService { get; set; }

    /// <summary>
    /// 输出 channel 管理器 — AgentBase.ExecuteStreamAsync 中统一写入，前台拉取显示
    /// null 表示不支持输出 channel（默认）；由 AgentServiceImpl 在创建子代理后注入
    /// 主代理和子代理都通过此属性统一输出，在父类 AgentBase 上一处实现
    /// </summary>
    public JoinCode.Abstractions.Interfaces.IAgentOutputChannelManager? OutputChannelManager { get; set; }

    /// <summary>
    /// 重试感知通知器（TASK070 E2/DSG046 — 可选回调，BuildChatOptions 透传为 QueryOptions.OnRetry，
    /// QueryEngine 指数退避重试前触发；主代理路径由 SessionController 绑定 consumer.OnRetry 上屏，
    /// 子代理不绑定 = 静默重试旧行为。settable 属性 — 会话组装期绑定，避免构造参数扩散）。
    /// </summary>
    public Action<QueryRetryNotification>? RetryNotifier { get; set; }

    /// <summary>
    /// 步首注入器（主代理路径）— 后台通知等轮内输入写入查询实时历史；BuildChatOptions 透传为 QueryOptions.OnIterationStart。
    /// </summary>
    public Func<MessageList, CancellationToken, Task>? IterationStartInjector { get; set; }

    /// <summary>
    /// 本轮执行后的完整查询消息列表 — 主代理路径供 SessionController 回写工具轮次（含 assistant tool_call / tool result）。
    /// 仅在 ExecuteStreamAsync 完成后有值；查询异常/提前退出时为最后已产生的增量。
    /// </summary>
    public MessageList? LastTurnChatHistory { get; private set; }

    /// <summary>
    /// 本轮查询的基线消息数 — 回写增量从该索引之后开始（跳过 QueryEngine 重新加入的当前用户消息）。
    /// </summary>
    public int LastTurnBaseCount { get; private set; }

    /// <summary>
    /// 是否存在待处理轮内输入 — BuildChatOptions 透传为 QueryOptions.HasPendingIterationInput，阻止收尾丢掉后台回调。
    /// </summary>
    public Func<bool>? HasPendingIterationInput { get; set; }

    /// <summary>
    /// AgentBase 构造函数 — 子类通过 base(...) 委托
    /// </summary>
    public AgentBase(
        string task,
        SubAgentOptions? options,
        IQueryEngine queryEngine,
        ILogger? logger,
        IClockService? clock = null,
        string? name = null,
        AgentRole role = AgentRole.Executor,
        ExecutorVariant? variant = null,
        ObjectId? parentObjectId = default,
        string? systemPrompt = null,
        string? instruction = null,
        bool freshContext = false,
        int? tokenBudget = null,
        string? goalId = null,
        string? graphNodeId = null,
        ObjectId sessionId = default,
        IChatContextManager? contextManager = null,
        string? customUniqueId = null)
        : base(ObjectType.Agent, sessionId, customUniqueId: customUniqueId) {
        Task = task;
        Name = name ?? UniqueId;
        Role = role;
        Variant = variant;
        ParentObjectId = parentObjectId;
        SystemPrompt = systemPrompt;
        Instruction = instruction;
        FreshContext = freshContext;
        Budget = new AgentBudget(tokenBudget);
        GoalId = goalId;
        GraphNodeId = graphNodeId;
        Options = options ?? new SubAgentOptions();
        _queryEngine = queryEngine;
        _logger = logger;
        _clock = clock ?? SystemClockService.Instance;
        _context = new List<string>();
        _cts = new CancellationTokenSource();
        Status = TaskExecutionStatus.Pending;
        _executionCount = 0;
        ContextManager = contextManager;
        Output = new AgentOutput();
        Context = new SubAgentContext {
            AgentId = UniqueId,
            Role = role,
            Variant = variant,
            Task = task,
            AllowedTools = Options.AllowedTools,
            DeniedTools = Options.DeniedTools,
            SubagentName = Options.SubagentName,
            IsBuiltIn = Options.IsBuiltIn,
            DisplayName = Options.DisplayName,
            PermissionMode = Options.PermissionMode
        };
    }

    /// <summary>
    /// 惰性释放 — 持久化服务确认消息全部写入后才调用
    /// </summary>
    public override void Dispose() {
        _cts.Dispose();
        Interlocked.Exchange(ref _pauseGate, null)?.TrySetResult();
        base.Dispose();
    }

    /// <summary>
    /// 添加上下文信息
    /// </summary>
    public virtual void AddContext(string context) {
        _context.Add(context);
    }

    /// <summary>
    /// 执行Agent任务 — 子类可重写以定制执行逻辑
    /// </summary>

    public virtual async System.Threading.Tasks.Task<SubAgentResult> ExecuteAsync(CancellationToken cancellationToken = default) {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, cancellationToken);
        var linkedToken = linkedCts.Token;

        StartedAt = _clock.GetUtcNow();
        Status = TaskExecutionStatus.Running;
        _executionCount++;

        if (_executionCount > Options.MaxIterations) {
            _logger?.LogWarning("[Agent {AgentId}] 已达最大迭代次数 {MaxIterations},停止执行", UniqueId, Options.MaxIterations);
            CompletedAt = _clock.GetUtcNow();
            Status = TaskExecutionStatus.Completed;
            return new SubAgentResult {
                AgentId = UniqueId,
                IsSuccess = true,
                Output = $"已达最大迭代次数 {Options.MaxIterations}",
                ExecutionTimeMs = 0,
            };
        }

        if (Context is not null) {
            Context.StartedAt = StartedAt;
            Context.Status = AgentStatus.Running;
        }

        using var scope = Context?.EnterScopeWithCwd(Options.WorktreePath);

        try {
            _logger?.LogInformation(AgentCoordinatorConstants.LogMessages.SubAgentStartExecute, AgentCoordinatorConstants.LogMessages.SubAgentPrefix, UniqueId, _executionCount);

            var prompt = BuildPrompt();

            MessageList chatHistory;
            if (Options.InitialMessageList is not null && Options.InitialMessageList.Count > 0) {
                chatHistory = Options.InitialMessageList;
            } else {
                chatHistory = new MessageList();
                var systemPrompt = SystemPrompt ?? Options.SystemPrompt;
                var systemMessage = string.IsNullOrWhiteSpace(systemPrompt)
                    ? string.Format(AgentCoordinatorConstants.SystemPrompts.SubAgentSystemMessage, Task)
                    : systemPrompt;
                chatHistory.AddSystemMessage(systemMessage);
            }

            DrainPendingUserInputs(chatHistory);

            if (!string.IsNullOrWhiteSpace(Options.InitialPrompt)) {
                chatHistory.AddUserMessage(Options.InitialPrompt);
            }

            // 每轮重注入 criticalSystemReminder — 对齐 TS 原版 re-injected at every user turn
            // 作为 user message 注入到消息流,保持紧迫感(如 verification agent 的 "CRITICAL: VERIFICATION-ONLY")
            if (!string.IsNullOrWhiteSpace(Options.CriticalSystemReminder)) {
                chatHistory.AddUserMessage(Options.CriticalSystemReminder);
            }

            var responseBuilder = new StringBuilder();
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            var queryOptions = BuildChatOptions();

            await foreach (var chunk in _queryEngine.QueryAsync(prompt, chatHistory, queryOptions, linkedToken)) {
                if (Status == TaskExecutionStatus.Paused) {
                    _logger?.LogInformation("[{AgentType} {AgentId}] 进入暂停等待状态", GetType().Name, UniqueId);
                    var pauseStart = _clock.GetUtcNow();

                    try {
                        await WaitWhilePausedAsync(linkedToken).ConfigureAwait(false);

                        var pauseDuration = _clock.GetUtcNow() - pauseStart;
                        _logger?.LogInformation("[{AgentType} {AgentId}] 暂停结束，等待时长 {PauseDurationMs}ms", GetType().Name, UniqueId, pauseDuration.TotalMilliseconds);
                    } catch (TimeoutException) {
                        _logger?.LogWarning("[{AgentType} {AgentId}] 暂停等待超时（5秒），自动恢复执行", GetType().Name, UniqueId);
                        ForceResumeAfterPauseTimeout();
                    }
                }

                if (chunk.Type == AgentStreamChunkType.Content) {
                    responseBuilder.Append(chunk.Content);
                } else if (chunk.Type == AgentStreamChunkType.Complete && chunk.CacheSafeParams is not null) {
                    _lastCacheSafeParams = chunk.CacheSafeParams;
                    if (Context is not null) {
                        Context.CacheSafeParams = chunk.CacheSafeParams;
                    }
                }
            }

            stopwatch.Stop();
            CompletedAt = _clock.GetUtcNow();
            Status = TaskExecutionStatus.Completed;

            if (Context is not null) {
                Context.CompletedAt = CompletedAt;
                Context.Status = AgentStatus.Completed;
            }

            var output = responseBuilder.ToString();
            Output.Text = output;

            _logger?.LogInformation("[Agent {AgentId}] 任务执行完成，耗时{ElapsedMs}ms", UniqueId, stopwatch.ElapsedMilliseconds);

            return new SubAgentResult {
                AgentId = UniqueId,
                IsSuccess = true,
                Output = output,
                ExecutionTimeMs = stopwatch.ElapsedMilliseconds,
                CacheSafeParams = _lastCacheSafeParams
            };
        } catch (OperationCanceledException) {
            CompletedAt = _clock.GetUtcNow();
            Status = TaskExecutionStatus.Cancelled;

            if (Context is not null) {
                Context.CompletedAt = CompletedAt;
                Context.Status = AgentStatus.Stopped;
            }

            throw;
        } catch (Exception ex) {
            CompletedAt = _clock.GetUtcNow();
            Status = TaskExecutionStatus.Failed;
            Output.ErrorMessage = ex.Message;

            if (Context is not null) {
                Context.CompletedAt = CompletedAt;
                Context.Status = AgentStatus.Failed;
            }

            _logger?.LogError(ex, "[Agent {AgentId}] 任务执行失败", UniqueId);

            return new SubAgentResult {
                AgentId = UniqueId,
                IsSuccess = false,
                Output = string.Empty,
                Error = ex.Message
            };
        }
    }

    /// <summary>
    /// 流式执行Agent任务 — 子类可重写以定制流式逻辑
    /// </summary>

    public virtual async IAsyncEnumerable<AgentStreamChunk> ExecuteStreamAsync([EnumeratorCancellation] CancellationToken cancellationToken = default) {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, cancellationToken);
        var linkedToken = linkedCts.Token;

        StartedAt = _clock.GetUtcNow();
        Status = TaskExecutionStatus.Running;
        _executionCount++;
        _steerRequested = false;

        if (_executionCount > Options.MaxIterations) {
            _logger?.LogWarning("[Agent {AgentId}] 已达最大迭代次数 {MaxIterations},停止执行", UniqueId, Options.MaxIterations);
            CompletedAt = _clock.GetUtcNow();
            Status = TaskExecutionStatus.Completed;
            yield return new AgentStreamChunk { Type = AgentStreamChunkType.Complete, Content = $"已达最大迭代次数 {Options.MaxIterations}", AgentId = UniqueId };
            yield break;
        }

        if (Context is not null) {
            Context.StartedAt = StartedAt;
            Context.Status = AgentStatus.Running;
        }

        using var scope = Context?.EnterScopeWithCwd(Options.WorktreePath);

        var prompt = BuildPrompt();

        MessageList chatHistory;
        if (ContextManager is not null) {
            chatHistory = await ContextManager.GetMessageListAsync(linkedToken).ConfigureAwait(false);
            if (chatHistory.Count > 0 && chatHistory[chatHistory.Count - 1].Role == MessageRole.User) {
                chatHistory.RemoveAt(chatHistory.Count - 1);
            }
        } else if (Options.InitialMessageList is not null && Options.InitialMessageList.Count > 0) {
            chatHistory = Options.InitialMessageList;
        } else {
            chatHistory = new MessageList();
            var systemPrompt = SystemPrompt ?? Options.SystemPrompt;
            var systemMessage = string.IsNullOrWhiteSpace(systemPrompt)
                ? string.Format(AgentCoordinatorConstants.SystemPrompts.SubAgentSystemMessage, Task)
                : systemPrompt;
            chatHistory.AddSystemMessage(systemMessage);
        }

        DrainPendingUserInputs(chatHistory);

        if (!string.IsNullOrWhiteSpace(Options.InitialPrompt)) {
            chatHistory.AddUserMessage(Options.InitialPrompt);
        }

        // 每轮重注入 criticalSystemReminder — 对齐 TS 原版 re-injected at every user turn
        if (!string.IsNullOrWhiteSpace(Options.CriticalSystemReminder)) {
            chatHistory.AddUserMessage(Options.CriticalSystemReminder);
        }

        var responseBuilder = new StringBuilder();
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var queryOptions = BuildChatOptions();
        var succeeded = true;
        string? errorMessage = null;
        var sawComplete = false;

        var baseCount = chatHistory.Count;
        var queryStream = queryOptions is not null
            ? _queryEngine.QueryAsync(prompt, chatHistory, queryOptions, linkedToken)
            : _queryEngine.QueryAsync(prompt, chatHistory, linkedToken);

        await foreach (var chunk in queryStream.ConfigureAwait(false)) {
            // TASK063 steer 检查点 — 打断信号置位即跳出当前流（已产出的 chunk 透传收尾，Complete 兜底补发）
            if (_steerRequested) {
                break;
            }

            if (Status == TaskExecutionStatus.Paused) {
                try {
                    await WaitWhilePausedAsync(linkedToken).ConfigureAwait(false);
                } catch (TimeoutException) {
                    ForceResumeAfterPauseTimeout();
                }
            }

            if (chunk.Type == AgentStreamChunkType.Complete)
                sawComplete = true;

            if (chunk.Type == AgentStreamChunkType.Content) {
                responseBuilder.Append(chunk.Content);
            } else if (chunk.Type == AgentStreamChunkType.Complete && chunk.CacheSafeParams is not null) {
                _lastCacheSafeParams = chunk.CacheSafeParams;
                if (Context is not null) {
                    Context.CacheSafeParams = chunk.CacheSafeParams;
                }
            } else if (chunk.Type == AgentStreamChunkType.Error) {
                succeeded = false;
                errorMessage = chunk.Content;
            }

            if (OutputChannelManager is not null && chunk.Type == AgentStreamChunkType.Content && !string.IsNullOrEmpty(chunk.Content)) {
                OutputChannelManager.Write(UniqueId, Options.DisplayName ?? Name, chunk.Content, JoinCode.Abstractions.Interfaces.AgentOutputChunkType.Text);
            }

            yield return new AgentStreamChunk {
                Type = chunk.Type,
                Content = chunk.Content,
                ThinkingContent = chunk.ThinkingContent,
                ToolName = chunk.ToolName,
                ToolCallId = chunk.ToolCallId,
                ToolArguments = chunk.ToolArguments,
                ToolCallNumber = chunk.ToolCallNumber,
                ToolResult = chunk.ToolResult,
                ToolResultText = chunk.ToolResultText,
                IsToolError = chunk.IsToolError,
                StructuredPatch = chunk.StructuredPatch,
                ProgressMessage = chunk.ProgressMessage,
                ProgressType = chunk.ProgressType,
                LoopTriggerCount = chunk.LoopTriggerCount,
                LoopStartIndex = chunk.LoopStartIndex,
                ExecutionTimeMs = chunk.ExecutionTimeMs,
                Usage = chunk.Usage,
                ModelId = chunk.ModelId,
                StopReason = chunk.StopReason,
                TotalTurns = chunk.TotalTurns,
                CostUsd = chunk.CostUsd,
                StructuredOutput = chunk.StructuredOutput,
                AgentId = UniqueId
            };
        }

        LastTurnChatHistory = chatHistory;
        LastTurnBaseCount = baseCount;

        stopwatch.Stop();
        CompletedAt = _clock.GetUtcNow();
        Status = succeeded ? TaskExecutionStatus.Completed : TaskExecutionStatus.Failed;

        if (Context is not null) {
            Context.CompletedAt = CompletedAt;
            Context.Status = succeeded ? AgentStatus.Completed : AgentStatus.Failed;
        }

        var finalOutput = succeeded ? responseBuilder.ToString() : errorMessage;
        if (succeeded) Output.Text = finalOutput;
        else Output.ErrorMessage = errorMessage;

        // 完成信号只发一次（修复双发：QueryEngine 已发 Complete chunk 时不再补发 —
        // 双发致 SessionController onDone 两次 → bridge/TUI 累积式消费者 assistant_message 双上屏；
        // CLI 流式直写无感掩盖此缺陷。sawComplete 覆盖正常路径；异常/提前退出未发时仍兜底补发）
        if (!sawComplete) {
            yield return new AgentStreamChunk {
                Type = AgentStreamChunkType.Complete,
                Content = finalOutput,
                ExecutionTimeMs = stopwatch.ElapsedMilliseconds,
                AgentId = UniqueId
            };
        }
    }

    /// <summary>
    /// 暂停LLM循环 — 子类可重写以扩展暂停逻辑
    /// </summary>
    public virtual void Pause() {
        if (Status != TaskExecutionStatus.Running) {
            return;
        }

        Interlocked.CompareExchange(
            ref _pauseGate,
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            null);
        Status = TaskExecutionStatus.Paused;
        _logger?.LogInformation("[{AgentType} {AgentId}] 任务已暂停，等待恢复信号", GetType().Name, UniqueId);
    }

    /// <summary>
    /// 暂停等待 — 每轮 chunk 检查点阻塞，恢复或超时后返回
    /// </summary>
    private async Task WaitWhilePausedAsync(CancellationToken ct) {
        var gate = Volatile.Read(ref _pauseGate);
        if (gate is null) {
            return;
        }

        await gate.Task.WaitAsync(PauseWaitTimeout, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 暂停等待超时后的自愈 — 回到 Running 并丢弃暂停门闩
    /// </summary>
    private void ForceResumeAfterPauseTimeout() {
        Status = TaskExecutionStatus.Running;
        Interlocked.Exchange(ref _pauseGate, null)?.TrySetResult();
    }

    /// <summary>
    /// 请求打断当前轮（TASK063 steer）— volatile 置位，ExecuteStreamAsync chunk 循环检查点
    /// 尽快跳出（对齐用户语义"@子代理消息必须打断"：不打断则消息躺着等下轮 TryDrain）。
    /// 信号轮结束自动复位；调用方（AgentServiceImpl 邮箱路由）负责消息已入转发队列。
    /// </summary>
    public void RequestSteer() {
        _steerRequested = true;
        _logger?.LogInformation("[Agent {AgentId}] 收到 steer 打断信号，当前轮将尽快收尾", UniqueId);
    }

    /// <summary>
    /// 恢复LLM循环 — 子类可重写以扩展恢复逻辑
    /// </summary>
    public virtual void Resume() {
        if (Status != TaskExecutionStatus.Paused) {
            return;
        }

        Status = TaskExecutionStatus.Running;
        Interlocked.Exchange(ref _pauseGate, null)?.TrySetResult();
        _logger?.LogInformation("[{AgentType} {AgentId}] 任务已恢复，解除暂停门闩", GetType().Name, UniqueId);
    }

    /// <summary>
    /// 取消LLM循环 — 子类可重写以扩展取消逻辑
    /// </summary>
    public virtual void Cancel() {
        _cts.Cancel();
        Status = TaskExecutionStatus.Cancelled;
        _logger?.LogInformation("[Agent {AgentId}] 任务已取消", UniqueId);
    }

    /// <summary>
    /// 重置Agent状态（用于重试）— 子类可重写以扩展重置逻辑
    /// </summary>
    public virtual void Reset() {
        Status = TaskExecutionStatus.Pending;
        StartedAt = null;
        CompletedAt = null;
        _logger?.LogInformation("[Agent {AgentId}] 状态已重置", UniqueId);
    }

    /// <summary>
    /// 消费用户转发输入队列 — 每轮 LLM 调用前调用，将待处理用户输入追加到 ChatHistory
    /// 用户在子代理运行期间发送的消息，由主代理转发到 IAgentInputForwardQueue，子代理主动消费
    /// </summary>
    protected void DrainPendingUserInputs(MessageList chatHistory) {
        var hasTaskInput = false;

        if (InputForwardQueue is not null) {
            var pendingInputs = InputForwardQueue.TryDrain(UniqueId);
            if (pendingInputs.Count > 0) {
                hasTaskInput = true;
                foreach (var input in pendingInputs) {
                    chatHistory.AddUserMessage($"[用户追加输入] {input}");
                }
                _logger?.LogInformation("[Agent {AgentId}] 消费 {Count} 条用户转发输入", UniqueId, pendingInputs.Count);
            }
        }

        // T5.0: 消费契约变更通知 — 收到 ContractChanged 后通知 Worker 停止契约修改，系统将在完成后自动 rebase
        {
            var changeCount = 0;
            while (ContractChangeNotifications.TryDequeue(out var changeContent)) {
                hasTaskInput = true;
                chatHistory.AddUserMessage($"[契约变更通知] 队长已改热文件并 push: {changeContent}。请停止契约修改，继续内部修改。系统将在你完成后自动 rebase 同步主干，保留本地半成品。");
                changeCount++;
            }
            if (changeCount > 0) {
                _logger?.LogInformation("[Agent {AgentId}] 消费 {Count} 条契约变更通知", UniqueId, changeCount);
            }
        }

        // 延迟邮件: 有任务输入时只消费到期邮件(TickTurns), 空闲时立即读取全部(FlushOnTaskEnd)
        if (DeferredMailService is not null) {
            var mails = hasTaskInput
                ? DeferredMailService.TickTurns(UniqueId)
                : DeferredMailService.FlushOnTaskEnd(UniqueId);
            foreach (var mail in mails) {
                chatHistory.AddUserMessage($"[延迟邮件] {mail.Subject}: {mail.Body}");
            }
            if (mails.Count > 0) {
                _logger?.LogInformation("[Agent {AgentId}] 消费 {Count} 封延迟邮件({Mode})", UniqueId, mails.Count, hasTaskInput ? "到期" : "空闲立即");
            }
        }
    }

    /// <summary>
    /// 构建提示词 — 主代理优先用 CurrentInput，子代理用 Task
    /// </summary>
    protected virtual string BuildPrompt() {
        if (!string.IsNullOrEmpty(CurrentInput))
            return CurrentInput;

        var sb = new StringBuilder();
        sb.AppendLine($"任务: {Task}");

        if (_context.Count > 0) {
            sb.AppendLine();
            sb.AppendLine("上下文信息:");
            foreach (var ctx in _context) {
                sb.AppendLine($"- {ctx}");
            }
        }

        if (!string.IsNullOrEmpty(Options.AdditionalInstructions)) {
            sb.AppendLine();
            sb.AppendLine($"额外指令: {Options.AdditionalInstructions}");
        }

        return sb.ToString();
    }

    /// <summary>
    /// 构建聊天选项 — 子类可重写以定制选项
    /// </summary>
    protected virtual QueryOptions? BuildChatOptions() {
        var hasAllowed = Options.AllowedTools is not null && Options.AllowedTools.Count > 0;
        var hasDenied = Options.DeniedTools is not null && Options.DeniedTools.Count > 0;
        var hasCacheSafeParams = Options.CacheSafeParams is not null;
        var hasContentReplacementState = Options.ContentReplacementState is not null;
        var hasModelName = !string.IsNullOrEmpty(Options.ModelName);
        var effortLevel = JoinCode.Abstractions.LLM.EffortLevelHelper.ParseEffortLevel(Options.Effort);
        var hasRetryNotifier = RetryNotifier is not null;
        var hasTokenBudget = Options.TokenBudget is > 0;
        var hasIterationHooks = IterationStartInjector is not null || HasPendingIterationInput is not null;
        // 会话身份不是可选调参：托管工具任务按它归属会话，回来时按它叫醒会话。
        // 不带进去的后果是静默的 —— 任务记到空会话、GUI 面板按会话过滤看不到、完成也不回灌，
        // 主代理于是以为"没东西在跑"而重复发起同一个长跑调用（ADR 0173 §8.7 风险 3）。
        // 向 Context 兜底：spawn 链路（ContextSetupMiddleware）只把会话写进 Context，
        // SubAgentOptions.SessionId 往往为空 —— 只读 Options 会让子代理的托管任务全部落在空会话上。
        var sessionId = !string.IsNullOrEmpty(Options.SessionId) ? Options.SessionId : Context?.SessionId;
        var hasSessionId = !string.IsNullOrEmpty(sessionId);
        // 轮次闸门只作用于主代理（Coordinator）；子代理任务有独立生命周期，过闸门只会浪费轮次
        var requireRoundGate = Role == AgentRole.Coordinator && RoundGatePolicy.IsEnabledForMainAgent();

        if (!hasAllowed && !hasDenied && !hasCacheSafeParams && !hasContentReplacementState && effortLevel is null && !hasModelName && !hasRetryNotifier && !hasTokenBudget && !requireRoundGate && !hasIterationHooks && !hasSessionId)
            return null;

        return new QueryOptions {
            AllowedTools = Options.AllowedTools ?? [],
            DeniedTools = Options.DeniedTools ?? [],
            CacheSafeParams = Options.CacheSafeParams,
            ProgressTracker = Options.ProgressTracker,
            ContentReplacementState = Options.ContentReplacementState,
            SessionId = sessionId,
            EffortLevel = effortLevel,
            ModelId = Options.ModelName,
            OnRetry = RetryNotifier,
            TokenBudget = Options.TokenBudget,
            RequireRoundGate = requireRoundGate,
            OnIterationStart = IterationStartInjector,
            HasPendingIterationInput = HasPendingIterationInput,
        };
    }

    /// <summary>
    /// 生成唯一 Agent Id
    /// </summary>
    public static string GenerateId() => $"agent-{Guid.NewGuid():N}"[..20];

    /// <summary>
    /// 获取当前会话作用域借用句柄 — 通过 SessionContext.AsyncLocal 隐式定位
    /// </summary>
    private static SessionScopeRef? GetCurrentScope() {
        var sessionId = SessionContext.Current;
        if (sessionId is null) return null;
        return SessionRouter.GetScope(sessionId.Value);
    }

    /// <summary>
    /// 获取当前会话的所有主 Agent (Role=Coordinator) — 替代 AgentRegistry.GetMainAgents
    /// </summary>
    public static IReadOnlyList<AgentBase> GetMainAgents() {
        if (GetCurrentScope() is not { } scope) return [];
        return scope.GetAll<AgentBase>().Where(a => a.Role == AgentRole.Coordinator).ToList();
    }

    /// <summary>
    /// 按 ObjectId 获取 Agent — 仅在当前会话作用域内查找, 替代 AgentRegistry.Get
    /// </summary>
    public static AgentBase? GetById(ObjectId id) {
        return GetCurrentScope()?.Resolve<AgentBase>(id);
    }

    /// <summary>
    /// 获取指定主 Agent 的所有子 Agent — 通过 ParentObjectId 过滤, 替代 AgentRegistry.GetSubAgents
    /// </summary>
    public static IReadOnlyList<AgentBase> GetSubAgents(ObjectId mainAgentId) {
        if (GetCurrentScope() is not { } scope) return [];
        return scope.GetAll<AgentBase>().Where(a => a.ParentObjectId == mainAgentId).ToList();
    }

    /// <summary>
    /// 按 GoalId 获取 Agent — 替代 AgentRegistry.GetByGoalId
    /// </summary>
    public static IReadOnlyList<AgentBase> GetByGoalId(string goalId) {
        if (GetCurrentScope() is not { } scope) return [];
        return scope.GetAll<AgentBase>().Where(a => a.GoalId == goalId).ToList();
    }

    /// <summary>
    /// 按状态获取 Agent — 替代 AgentRegistry.GetByStatus
    /// </summary>
    public static IReadOnlyList<AgentBase> GetByStatus(TaskExecutionStatus status) {
        if (GetCurrentScope() is not { } scope) return [];
        return scope.GetAll<AgentBase>().Where(a => a.Status == status).ToList();
    }

    /// <summary>
    /// 暂停当前会话的指定主 Agent 的所有子 Agent
    /// </summary>
    public static void PauseAll(ObjectId mainAgentId) {
        foreach (var agent in GetSubAgents(mainAgentId))
            agent.Pause();
    }

    /// <summary>
    /// 恢复当前会话的指定主 Agent 的所有子 Agent
    /// </summary>
    public static void ResumeAll(ObjectId mainAgentId) {
        foreach (var agent in GetSubAgents(mainAgentId))
            agent.Resume();
    }

    /// <summary>
    /// 取消当前会话的指定主 Agent 的所有子 Agent
    /// </summary>
    public static void CancelAll(ObjectId mainAgentId) {
        foreach (var agent in GetSubAgents(mainAgentId))
            agent.Cancel();
    }

    /// <summary>
    /// 暂停所有会话的所有 Agent — 跨会话操作, 替代 AgentRegistry.PauseGlobal
    /// </summary>
    public static void PauseGlobal() {
        foreach (var scope in SessionRouter.GetAllScopes())
            foreach (var agent in scope.GetAll<AgentBase>())
                agent.Pause();
    }

    /// <summary>
    /// 恢复所有会话的所有 Agent — 跨会话操作, 替代 AgentRegistry.ResumeGlobal
    /// </summary>
    public static void ResumeGlobal() {
        foreach (var scope in SessionRouter.GetAllScopes())
            foreach (var agent in scope.GetAll<AgentBase>())
                agent.Resume();
    }
}