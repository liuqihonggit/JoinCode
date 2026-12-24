namespace JoinCode.Gui.WebHost;

/// <summary>
/// 一轮对话的执行器（ADR 0143 M2-c2）：校验 <c>session/prompt</c> 请求 → 立即落用户消息事件 →
/// 后台跑自有引擎并把结果落成助手消息事件。事件经 <see cref="DshSessionStreamHub"/> 推给已打开的
/// <c>session/follow</c> 连接；同一会话同时只允许一轮。
/// </summary>
internal sealed class DshTurnRunner {
    private const int Step = 1;

    private readonly DshHostServices _services;

    /// <summary>会话 → 待跑队列（mode=queue：上一轮进行中时把新输入排队，轮次结束后按序执行）</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Collections.Concurrent.ConcurrentQueue<PendingPrompt>> _pending = new(StringComparer.Ordinal);
    private readonly DshSerialMailbox _queueActor = new();

    /// <summary>唤醒目标（ADR 0171）— 按会话登记给引擎的投递层，懒建一次</summary>
    private IAgentWakeTarget? _wakeTarget;

    /// <summary>构造执行器</summary>
    /// <param name="services">宿主服务容器</param>
    internal DshTurnRunner(DshHostServices services) => _services = services;

    /// <summary>
    /// 受理一条用户输入：成功后立即返回（本轮在后台跑），失败返回可执行的引导错误。
    /// </summary>
    /// <param name="request">prompt 参数</param>
    /// <param name="cancellationToken">受理阶段的取消令牌</param>
    /// <returns>失败时的错误码与引导文案；受理成功返回 null</returns>
    internal async Task<(string Code, string Message)?> StartAsync(DshSessionPromptArgs request, CancellationToken cancellationToken) {
        if (_services.Engine is not { } engine) {
            return ("session/not-ready", "引擎仍在组装中，稍后重试；若长时间未就绪查看 dumps/startup_timing.log");
        }
        if (request.Content.Any(part => part.Type != "text")) {
            return ("session/rejected", "session/prompt 目前只支持文本输入；图片与文件请先在输入框里移除，等 M2-c3 接入附件后重试");
        }
        var text = string.Concat(request.Content.Select(part => part.Text));
        if (string.IsNullOrWhiteSpace(text)) {
            return ("session/rejected", "session/prompt 需要非空文本内容；在输入框里输入文字后重试");
        }
        if (await _services.Sessions.SnapshotAsync(request.SessionId, cancellationToken) is not { } snapshot) {
            return ("session/unknown", $"会话 {request.SessionId} 不在磁盘上；先用 session/create 建会话，或从侧栏选一个已有会话");
        }
        RegisterWakeTarget(engine, request.SessionId);
        _services.Streams.Observe(request.SessionId, snapshot.Cursor, MaxTurn(snapshot.Records));
        if (_services.Streams.TryBeginTurn(request.SessionId) is not { } turn) {
            // 轮内注入（B11）：轮次运行中不排队、不开新轮，直接投递到引擎邮箱（DSH agent.steer）
            if (string.Equals(request.Mode, "steer", StringComparison.Ordinal)) {
                return TrySteer(engine, request.SessionId, text);
            }
            if (string.Equals(request.Mode, "queue", StringComparison.Ordinal)) {
                await QueueWhileBusyAsync(engine, request, text).ConfigureAwait(false);
                return null;
            }
            return ("session/busy", $"会话 {request.SessionId} 上一轮仍在生成；等它结束（接口完成/停止）后再发送。选项：①轮内注入请在请求里带 mode=steer；②排队等下一轮请用 mode=queue；③停止当前轮用 session/cancel");
        }
        await BeginTurnAsync(engine, request.SessionId, NewPending(request.RequestId, text), turn);
        return null;
    }

    /// <summary>
    /// 唤醒空闲会话（ADR 0171）：没有在途轮次时开一轮，把文本作为该轮输入。
    /// <para>轮次在跑时返回 false —— 后台事件的轮内消费由 steer 邮箱 / 步首排空承担，这里不重复投递。</para>
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="text">作为该轮输入的文本（通常是后台完成通知）</param>
    /// <returns>已开出新一轮返回 true；有在途轮次或引擎未就绪返回 false</returns>
    internal bool TryWake(string sessionId, string text) {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        if (_services.Engine is not { } engine)
            return false;
        if (_services.Streams.TryBeginTurn(sessionId) is not { } turn)
            return false;

        _ = BeginTurnAsync(engine, sessionId, NewPending(RequestId.From($"wake-{Guid.NewGuid():N}"), text), turn);
        return true;
    }

    /// <summary>把本会话登记到唤醒目标注册表 — 后台完成事件据此按会话寻址（ADR 0171）</summary>
    /// <param name="engine">引擎会话</param>
    /// <param name="sessionId">会话 ID</param>
    private void RegisterWakeTarget(Hosting.IJccChatSession engine, string sessionId) {
        if (engine.WakeTargets is not { } registry)
            return;
        _wakeTarget ??= new DshAgentWakeTarget(this, _services.Streams);
        registry.Register(SessionId.From(sessionId), _wakeTarget);
    }

    /// <summary>
    /// 本轮进行中的排队受理：入队后**自己再拉一次**。
    /// <para>
    /// 竞态：判定 busy 之后、真正入队之前，本轮可能刚好收尾 —— 收尾侧的
    /// <see cref="StartQueued"/> 已经拉过一遍空队列，若入队后不再自拉，这一项就永远悬着
    /// （现象：mode=queue 的输入消失，直到下一条输入才被带出来）。
    /// 本轮仍在跑时自拉是无害的：队首留在队列里，等收尾再拉。
    /// </para>
    /// </summary>
    /// <param name="engine">引擎会话</param>
    /// <param name="request">prompt 参数</param>
    /// <param name="text">已校验文本</param>
    private async Task QueueWhileBusyAsync(Hosting.IJccChatSession engine, DshSessionPromptArgs request, string text) {
        if (QueueEnqueueGate is { } gate) {
            await gate().ConfigureAwait(false);
        }
        Queue(request.SessionId, NewPending(request.RequestId, text));
        StartQueued(engine, request.SessionId);
    }

    /// <summary>
    /// 投递轮内注入（轮次运行中）。引擎未装配邮箱时诚实拒绝并引导（不静默丢弃、不改排队语义）。
    /// </summary>
    /// <param name="engine">引擎会话</param>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="text">已校验文本</param>
    /// <returns>失败时的错误码与引导文案；受理成功返回 null</returns>
    private static (string Code, string Message)? TrySteer(Hosting.IJccChatSession engine, string sessionId, string text) =>
        engine.TrySteerInput(sessionId, text)
            ? null
            : ("session/steer-unavailable",
                $"会话 {sessionId} 的引擎未装配轮内注入邮箱（ISteerInputMailbox）；请重启宿主。当前输入未被丢弃：改用 mode=queue 会在本轮结束后顺序执行");

    /// <summary>落用户消息并启动后台轮次（开启/排队复用）</summary>
    /// <param name="engine">引擎会话</param>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="prompt">已校验的输入</param>
    /// <param name="turn">轮次占用</param>
    private async Task BeginTurnAsync(Hosting.IJccChatSession engine, string sessionId, PendingPrompt prompt, (int Turn, CancellationToken Token) turn) {
        _services.Goals.IncrementRounds(sessionId);
        await PublishPlanModeAsync(engine, sessionId);
        await _services.Streams.PublishAsync(sessionId, "turn/start", new DshTurnStartData { Turn = turn.Turn });
        await _services.Streams.PublishAsync(sessionId, "step/start", new DshStepData { Turn = turn.Turn, Step = Step });
        await _services.Streams.PublishAsync(sessionId, "user/message", new DshWireMessage {
            Id = $"{sessionId}:{turn.Turn}:user",
            Role = "user",
            Content = [new DshWireContentBlock { Text = prompt.Text }],
            Source = new DshWireMessageSource { Kind = "user", RpcId = prompt.RequestId.Value },
        }, surfaceOp: "append");
        _ = RunTurnAsync(engine, sessionId, prompt.Text, turn.Turn, turn.Token);
    }

    /// <summary>
    /// 把引擎当前权限模式投影为 <c>plan/mode</c> 事件与 <c>session/control</c> 投影帧
    /// （前端计划 chip / 权限选择器，TASK066 C7）。引擎权限模式是应用级状态，Plan 即计划模式；
    /// 期间若引擎模式被外部改变，同步会话投影并补发控制帧；投影失败只记日志，不阻断本轮对话。
    /// </summary>
    private async Task PublishPlanModeAsync(Hosting.IJccChatSession engine, string sessionId) {
        try {
            var mode = await engine.GetCurrentPermissionModeAsync(CancellationToken.None);
            var preset = mode.ToValue();
            var active = mode is PermissionMode.Plan;
            var changed = !string.Equals(_services.Sessions.CurrentPermissionPreset, preset, StringComparison.Ordinal);
            _services.Sessions.SetCurrentPermissionPreset(preset);
            await _services.Streams.EnsureLoadedAsync(sessionId, CancellationToken.None);
            if (_services.Streams.LastPlanMode(sessionId) != active) {
                await _services.Streams.PublishAsync(sessionId, "plan/mode", new DshPlanModeData { Active = active });
            }
            if (changed) {
                await _services.PublishPermissionProjectionAsync(sessionId, preset, CancellationToken.None);
            }
        } catch (Exception ex) {
            GuiDiag.Log($"[DSH-WEB] plan mode publish failed session={sessionId}: {ex.Message}");
        }
    }

    /// <summary>把输入放进会话队列（ItemId = GUID，前端 updateQueue 的行操作句柄）</summary>
    private void Queue(string sessionId, PendingPrompt prompt) =>
        _queueActor.Run(() =>
            _pending.GetOrAdd(sessionId, _ => new System.Collections.Concurrent.ConcurrentQueue<PendingPrompt>()).Enqueue(prompt));

    /// <summary>构造带操作句柄的排队项</summary>
    private static PendingPrompt NewPending(RequestId requestId, string text) =>
        new(Guid.NewGuid().ToString("N"), requestId, text);

    /// <summary>
    /// 测试接缝：<c>mode=queue</c> 判定 busy 之后、真正入队之前的挂起点。
    /// 用于确定性地复现「入队瞬间本轮刚好收尾」的竞态（收尾侧 StartQueued 已拉过空队列），
    /// 避免只靠 sleep 去撞时序。生产路径为 null。
    /// </summary>
    internal Func<Task>? QueueEnqueueGate { get; set; }

    /// <summary>
    /// 拉起队首：本轮空闲则占用一轮并开跑，仍在跑则把这一项留在队列里等收尾再拉。
    /// <para>
    /// 先 peek 再占用、占用成功才出队（而不是「先出队，占不到再塞回去」）——后者在每次
    /// 入队自拉时都会把队首转到队尾，破坏 <c>updateQueue</c> 的入队顺序语义。
    /// </para>
    /// </summary>
    /// <param name="engine">引擎会话</param>
    /// <param name="sessionId">会话 ID</param>
    private void StartQueued(Hosting.IJccChatSession engine, string sessionId) {
        while (true) {
            var head = _queueActor.Run(() =>
                _pending.TryGetValue(sessionId, out var queue) && queue.TryPeek(out var prompt) ? prompt : null);
            if (head is null) {
                return;
            }
            if (_services.Streams.TryBeginTurn(sessionId) is not { } turn) {
                return;
            }
            var dequeued = _queueActor.Run(() => {
                if (!_pending.TryGetValue(sessionId, out var queue) || !queue.TryPeek(out var current)) {
                    return false;
                }
                // 队首在 peek 与出队之间可能被编辑（ItemId 不变）或移除（ItemId 变了）：
                // 只有仍是同一项才出队，避免把已被移除的输入拿去开轮。
                return string.Equals(current.ItemId, head.ItemId, StringComparison.Ordinal) && queue.TryDequeue(out _);
            });
            if (dequeued) {
                _ = BeginTurnAsync(engine, sessionId, head, turn);
                return;
            }
            // 队首已被移除：释放刚占用的轮次，重新取队首（队列已变短，循环必然收敛）。
            _services.Streams.EndTurn(sessionId);
        }
    }

    /// <summary>后台跑一轮生成：成功落助手消息，停止/失败各自落对应收尾（异常只记日志，不让进程崩）</summary>
    private async Task RunTurnAsync(Hosting.IJccChatSession engine, string sessionId, string text, int turn, CancellationToken cancellationToken) {
        _services.Approvals.SetAgent(sessionId);
        _services.Questions.SetAgent(sessionId);
        var agents = new DshAgentRunTracker($"{sessionId}:{turn}:agents");
        var state = new TurnStreamState();
        DshTurnChangeCollector? changes = null;
        try {
            engine.SwitchSession(sessionId);
            changes = await CreateChangeCollectorAsync(sessionId, cancellationToken).ConfigureAwait(false);
            if (await _services.Sessions.HistoryAsync(sessionId, cancellationToken).ConfigureAwait(false) is { Count: > 0 } history) {
                await engine.LoadHistoryAsync(history, cancellationToken).ConfigureAwait(false);
            }
            GuiDiag.Log($"[DSH-WEB] turn streaming session={sessionId} turn={turn}");
            await foreach (var evt in engine.StreamAsync(text, cancellationToken).ConfigureAwait(false)) {
                state.Events += 1;
                if (state.Events == 1) GuiDiag.Log($"[DSH-WEB] turn first event type={evt.Type} session={sessionId}");
                await HandleStreamEventAsync(evt, sessionId, turn, state, agents, changes, cancellationToken).ConfigureAwait(false);
            }
            await CompleteTurnAsync(engine, sessionId, turn, state, agents, changes).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            GuiDiag.Log($"[DSH-WEB] turn cancelled session={sessionId} turn={turn}");
            await AbandonTurnAsync(sessionId, turn, state, agents, changes, new DshTurnEndReason {
                Kind = "aborted", Reason = new DshTurnEndCancelCause { Kind = "user" },
            }).ConfigureAwait(false);
        } catch (Exception ex) {
            GuiDiag.Log($"[DSH-WEB] turn failed session={sessionId} turn={turn}: {ex.Message}");
            await AbandonTurnAsync(sessionId, turn, state, agents, changes, new DshTurnEndReason {
                Kind = "error", Error = new DshTurnEndError { Code = "UNKNOWN", Message = ex.Message },
            }).ConfigureAwait(false);
        } finally {
            _services.Streams.EndTurnIfCurrent(sessionId, turn);
            if (_services.Engine is { } ready) StartQueued(ready, sessionId);
        }
    }

    private sealed class TurnStreamState {
        internal readonly StringBuilder Content = new();
        internal readonly StringBuilder Thinking = new();
        private readonly Dictionary<string, int> _blockIndexes = new(StringComparer.Ordinal);
        internal TokenUsage? Usage;
        internal int Events;
        internal int Steers;
        internal readonly List<(string CallId, string Name, string Arguments)> Calls = [];
        internal bool Streaming;

        internal int BlockIndex(string family) {
            if (!_blockIndexes.TryGetValue(family, out var index)) {
                index = _blockIndexes.Count;
                _blockIndexes[family] = index;
            }
            return index;
        }
    }

    private async Task HandleStreamEventAsync(ChatStreamEvent evt, string sessionId, int turn, TurnStreamState state, DshAgentRunTracker agents, DshTurnChangeCollector? changes, CancellationToken cancellationToken) {
        if (evt.Type == ChatStreamEventType.Content && !string.IsNullOrEmpty(evt.Content)) {
            state.Content.Append(evt.Content);
            state.Streaming = await StartAssistantStreamAsync(sessionId, turn, state.Streaming).ConfigureAwait(false);
            await _services.Streams.AppendAssistantChunkAsync(sessionId, "text-delta", state.BlockIndex("text"), evt.Content).ConfigureAwait(false);
        } else if (evt.Type == ChatStreamEventType.Thinking && !string.IsNullOrEmpty(evt.ThinkingContent)) {
            state.Thinking.Append(evt.ThinkingContent);
            state.Streaming = await StartAssistantStreamAsync(sessionId, turn, state.Streaming).ConfigureAwait(false);
            await _services.Streams.AppendAssistantChunkAsync(sessionId, "reasoning-delta", state.BlockIndex("reasoning"), evt.ThinkingContent).ConfigureAwait(false);
        } else if (evt.Type == ChatStreamEventType.Complete && evt.Usage is { } turnUsage) {
            state.Usage = turnUsage;
        } else if (evt.Type == ChatStreamEventType.AgentStarted || evt.Type == ChatStreamEventType.AgentFinished) {
            await PublishAgentEventsAsync(sessionId, agents, evt).ConfigureAwait(false);
        } else if (evt.Type == ChatStreamEventType.SystemNotice) {
            await PublishSystemNoticeAsync(sessionId, evt).ConfigureAwait(false);
        } else if (evt.Type == ChatStreamEventType.ToolCallEnd || evt.Type == ChatStreamEventType.ToolCallStart) {
            if (evt.Type == ChatStreamEventType.ToolCallStart) await ObserveChangeAsync(changes, evt, cancellationToken).ConfigureAwait(false);
            await PublishToolCallAsync(sessionId, turn, evt, state.Calls).ConfigureAwait(false);
        } else if (evt.Type == ChatStreamEventType.SteerInput && !string.IsNullOrEmpty(evt.Content)) {
            state.Steers += 1;
            await PublishSteerMessageAsync(sessionId, turn, evt.Content, state.Steers).ConfigureAwait(false);
        }
    }

    private async Task PublishSystemNoticeAsync(string sessionId, ChatStreamEvent evt) {
        GuiDiag.Log($"[DSH-WEB] turn system notice session={sessionId}: {evt.Content}");
        if (string.IsNullOrWhiteSpace(evt.Content)) return;
        await _services.Streams.PublishAsync(sessionId, "session/notice", new DshSessionNoticeData {
            Level = "info", Source = "engine", Text = evt.Content,
        }).ConfigureAwait(false);
    }

    private async Task CompleteTurnAsync(Hosting.IJccChatSession engine, string sessionId, int turn, TurnStreamState state, DshAgentRunTracker agents, DshTurnChangeCollector? changes) {
        GuiDiag.Log($"[DSH-WEB] turn stream done session={sessionId} events={state.Events} chars={state.Content.Length} thinking={state.Thinking.Length}");
        var replySeq = await PublishReplyAsync(sessionId, turn, state.Thinking.Length > 0 ? state.Thinking.ToString() : null, state.Content.ToString(), state.Usage, engine).ConfigureAwait(false);
        if (state.Streaming) {
            await _services.Streams.EndAssistantAttemptAsync(sessionId, replySeq is { } committedSeq
                ? new DshAssistantStreamOutcome { Kind = "committed", EventType = "assistant/message", Seq = committedSeq }
                : new DshAssistantStreamOutcome { Kind = "abandoned" }).ConfigureAwait(false);
        }
        await PublishChangesAsync(sessionId, turn, changes).ConfigureAwait(false);
        await PublishWorkflowRunEndAsync(sessionId, agents, "completed").ConfigureAwait(false);
        await FinishTurnAsync(sessionId, turn, new DshTurnEndReason { Kind = "completed" }).ConfigureAwait(false);
    }

    private async Task AbandonTurnAsync(string sessionId, int turn, TurnStreamState state, DshAgentRunTracker agents, DshTurnChangeCollector? changes, DshTurnEndReason reason) {
        await AbandonAssistantStreamAsync(sessionId, state.Streaming).ConfigureAwait(false);
        await PublishChangesAsync(sessionId, turn, changes).ConfigureAwait(false);
        await PublishWorkflowRunEndAsync(sessionId, agents, reason.Kind).ConfigureAwait(false);
        await FinishTurnAsync(sessionId, turn, reason).ConfigureAwait(false);
    }

    /// <summary>
    /// 收尾一轮：**先**结清审批审计对（挂起确认结算 + 断流补写排空），**再**落 <c>turn/end</c>。
    /// 顺序不可颠倒：DSH 要求 <c>approval/asked</c>/<c>approval/decided</c> 必须被开放轮次包住
    /// （<c>invariant.js</c> 判定 outside an open turn 即错），取消/失败路径同样适用。
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="turn">轮次号</param>
    /// <param name="reason">轮次结束原因</param>
    private async Task FinishTurnAsync(string sessionId, int turn, DshTurnEndReason reason) {
        await _services.Approvals.CloseTurnAsync(sessionId);
        await _services.Questions.CloseTurnAsync(sessionId);
        await EndTurnAsync(sessionId, turn, reason);
    }

    /// <summary>发布子代理事件族（agent start/end → tool-workflow，TASK058 B6）</summary>
    private async Task PublishAgentEventsAsync(string sessionId, DshAgentRunTracker agents, ChatStreamEvent evt) {
        var events = evt.Type == ChatStreamEventType.AgentStarted
            ? agents.OnAgentStarted(evt)
            : agents.OnAgentFinished(evt);
        foreach (var workflowEvent in events) {
            await PublishWorkflowEventAsync(sessionId, workflowEvent);
        }
    }

    /// <summary>发布 run-end 收尾（无成员时 tracker 返回 null，跳过）</summary>
    private async Task PublishWorkflowRunEndAsync(string sessionId, DshAgentRunTracker agents, string stopReason) {
        if (agents.BuildRunEnd(stopReason) is { } runEnd) {
            await PublishWorkflowEventAsync(sessionId, runEnd);
        }
    }

    /// <summary>落一条 workflow 事件（data 已是树，直接进事件流）</summary>
    private async Task PublishWorkflowEventAsync(string sessionId, DshAgentRunTracker.WorkflowEvent workflowEvent) {
        await _services.Streams.PublishAsync(sessionId, workflowEvent.Type, workflowEvent.Data);
    }

    /// <summary>落一次工具调用或工具结果事件（callId 缺失时按序号补齐，保证调用与结果可配对）</summary>
    private async Task PublishToolCallAsync(string sessionId, int turn, ChatStreamEvent evt, List<(string CallId, string Name, string Arguments)> calls) {
        var callId = evt.ToolCallId is { IsEmpty: false } ? evt.ToolCallId.Value : $"{sessionId}:{turn}:tool:{calls.Count + 1}";
        var name = evt.ToolName ?? "tool";
        if (evt.Type == ChatStreamEventType.ToolCallStart) {
            var arguments = evt.ToolArguments ?? evt.Content ?? "";
            calls.Add((callId, name, arguments));
            await _services.Streams.PublishAsync(sessionId, "tool/call", new DshToolCallData {
                Turn = turn,
                Step = Step,
                CallId = callId,
                Name = name,
                Arguments = arguments,
            });
            return;
        }
        var text = evt.ToolResultText ?? evt.Content ?? "";
        await _services.Streams.PublishAsync(sessionId, "tool/result", new DshToolResultData {
            Turn = turn,
            Step = Step,
            Message = new DshWireMessage {
                Id = $"{callId}:result",
                Role = "tool",
                ToolCallId = ToolCallId.From(callId),
                IsError = evt.IsToolError,
                Content = [new DshWireContentBlock { Text = text }],
                Source = new DshWireMessageSource { Kind = "tool", CallId = callId },
            },
        }, surfaceOp: "append");
    }

    /// <summary>建本轮改动收集器（会话无 cwd 时退化为宿主当前目录；读 meta 失败不阻断对话）</summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="cancellationToken">取消令牌</param>
    private async Task<DshTurnChangeCollector> CreateChangeCollectorAsync(string sessionId, CancellationToken cancellationToken) {
        string? cwd = null;
        try {
            cwd = await _services.Sessions.GetSessionCwdAsync(sessionId, cancellationToken);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            GuiDiag.Log($"[DSH-WEB] changes cwd lookup failed session={sessionId}: {ex.Message}");
        }
        return new DshTurnChangeCollector(_services.FileSystem, cwd);
    }

    /// <summary>工具调用开始时快照目标文件（失败只记日志，不影响工具事件与对话）</summary>
    /// <param name="collector">本轮收集器（未建立时跳过）</param>
    /// <param name="evt">工具调用开始事件</param>
    /// <param name="cancellationToken">取消令牌</param>
    private static async Task ObserveChangeAsync(DshTurnChangeCollector? collector, ChatStreamEvent evt, CancellationToken cancellationToken) {
        if (collector is null) {
            return;
        }
        try {
            await collector.ObserveAsync(evt.ToolName ?? "", evt.ToolArguments ?? evt.Content ?? "", cancellationToken);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            GuiDiag.Log($"[DSH-WEB] changes observe failed tool={evt.ToolName}: {ex.Message}");
        }
    }

    /// <summary>
    /// 收尾前发布 <c>workspace/changes</c>：摘要先落 <see cref="DshWorkspaceChangesStore"/> 再推送
    /// （前端收到事件立即按 seq 读 summary）。无净改动或收集失败时不发事件。
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="turn">轮次号</param>
    /// <param name="collector">本轮收集器（未建立时跳过）</param>
    private async Task PublishChangesAsync(string sessionId, int turn, DshTurnChangeCollector? collector) {
        if (collector is null) {
            return;
        }
        try {
            if (await collector.CollectAsync(turn, CancellationToken.None) is not { } summary) {
                return;
            }
            await _services.Streams.PublishAsync(
                sessionId,
                "workspace/changes",
                new DshWorkspaceChangesData { Turn = turn },
                onAllocated: seq => _services.Changes.Record(sessionId, seq, summary));
        } catch (Exception ex) {
            GuiDiag.Log($"[DSH-WEB] changes publish failed session={sessionId} turn={turn}: {ex.Message}");
        }
    }

    /// <summary>首条 delta 时开启助手流尝试（已开启则原样返回）</summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="turn">轮次号</param>
    /// <param name="streaming">当前是否已开启</param>
    /// <returns>开启后的状态（恒为 true）</returns>
    private async Task<bool> StartAssistantStreamAsync(string sessionId, int turn, bool streaming) {
        if (streaming) {
            return true;
        }
        await _services.Streams.StartAssistantAttemptAsync(sessionId, turn, Step);
        return true;
    }

    /// <summary>取消/失败时作废进行中的助手流（前端丢弃半截气泡，等下一轮重建）</summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="streaming">本轮是否开启过助手流</param>
    private async Task AbandonAssistantStreamAsync(string sessionId, bool streaming) {
        if (!streaming) {
            return;
        }
        await _services.Streams.EndAssistantAttemptAsync(sessionId, new DshAssistantStreamOutcome { Kind = "abandoned" });
    }

    /// <summary>落助手回复事件（空块序列不落，避免空气泡；思考/正文/用量经投影单点翻译，TASK058 B4）</summary>
    /// <returns>该事件的序号（无内容未落盘时返回 null，供结算帧引用）</returns>
    private async Task<long?> PublishReplyAsync(string sessionId, int turn, string? thinking, string reply, TokenUsage? usage, Hosting.IJccChatSession engine) {
        var (content, mappedUsage) = DshAssistantReplyProjection.Project(thinking, reply, usage);
        if (content.Count == 0) {
            return null;
        }
        return await _services.Streams.PublishAsync(sessionId, "assistant/message", new DshAssistantMessageData {
            Turn = turn,
            Step = Step,
            Message = new DshWireMessage {
                Id = $"{sessionId}:{turn}:assistant",
                Role = "assistant",
                Content = content,
                Source = new DshWireMessageSource {
                    Kind = "model",
                    Provider = engine.CurrentVendor,
                    Model = engine.CurrentModelId,
                },
            },
            Usage = mappedUsage,
        }, surfaceOp: "append");
    }

    /// <summary>
    /// 落一条轮内注入的用户消息（轮内 <c>user/message</c>，<c>surfaceOp=append</c>）：
    /// 与开轮时的首条用户消息同形，前端据此在对话流中插入新的用户气泡（不新开轮次）。
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="turn">轮次号</param>
    /// <param name="text">注入文本</param>
    /// <param name="index">本轮第几条注入（保证消息 ID 唯一）</param>
    private async Task PublishSteerMessageAsync(string sessionId, int turn, string text, int index) {
        await _services.Streams.PublishAsync(sessionId, "user/message", new DshWireMessage {
            Id = $"{sessionId}:{turn}:steer:{index}",
            Role = "user",
            Content = [new DshWireContentBlock { Text = text }],
            Source = new DshWireMessageSource { Kind = "user" },
        }, surfaceOp: "append");
    }

    /// <summary>落步骤结束与轮次结束（先 step/end 再 turn/end；turn/end 与释放占用同事务）</summary>
    private async Task EndTurnAsync(string sessionId, int turn, DshTurnEndReason reason) {
        await _services.Streams.PublishAsync(sessionId, "step/end", new DshStepData { Turn = turn, Step = Step });
        await _services.Streams.PublishTurnEndAsync(sessionId, new DshTurnEndData { Turn = turn, Reason = reason });
    }

    /// <summary>快照事件页里的最大轮次（无事件为 0），用于让新轮次接着历史编号</summary>
    private static int MaxTurn(IReadOnlyList<DshSessionRecord> records) =>
        records
            .Where(record => record.Event.Type == "turn/start")
            .Select(record => record.Event.Data.TryGetProperty("turn", out var turn) && turn.TryGetInt32(out var value) ? value : 0)
            .DefaultIfEmpty(0)
            .Max();

    /// <summary>排队中的一条用户输入</summary>
    /// <param name="RequestId">提交身份（回填 user/message 的 source.rpcId）</param>
    /// <param name="Text">已校验文本</param>
    private sealed record PendingPrompt(string ItemId, RequestId RequestId, string Text);

    /// <summary>队列项快照（ListQueue 供 updateQueue 与测试消费）</summary>
    internal sealed record QueueItem(string ItemId, RequestId RequestId, string Text);

    /// <summary>会话队列快照（按入队顺序）</summary>
    internal IReadOnlyList<QueueItem> ListQueue(string sessionId) =>
        _queueActor.Run<IReadOnlyList<QueueItem>>(() => {
            if (!_pending.TryGetValue(sessionId, out var queue)) {
                return [];
            }
            var snapshot = new List<QueueItem>();
            foreach (var prompt in queue) {
                snapshot.Add(new QueueItem(prompt.ItemId, prompt.RequestId, prompt.Text));
            }
            return snapshot;
        });

    /// <summary>编辑排队项文本（无该项返回 false）</summary>
    internal bool TryEditQueueItem(string sessionId, string itemId, string text) =>
        _queueActor.Run(() => {
            if (!_pending.TryGetValue(sessionId, out var queue)) {
                return false;
            }
            var rewritten = false;
            var rebuilt = new System.Collections.Concurrent.ConcurrentQueue<PendingPrompt>();
            foreach (var prompt in queue) {
                if (string.Equals(prompt.ItemId, itemId, StringComparison.Ordinal)) {
                    rebuilt.Enqueue(prompt with { Text = text });
                    rewritten = true;
                } else {
                    rebuilt.Enqueue(prompt);
                }
            }
            if (!rewritten) {
                return false;
            }
            _pending[sessionId] = rebuilt;
            return true;
        });

    /// <summary>移除排队项（无该项返回 false）</summary>
    internal bool TryRemoveQueueItem(string sessionId, string itemId) =>
        _queueActor.Run(() => {
            if (!_pending.TryGetValue(sessionId, out var queue)) {
                return false;
            }
            var removed = false;
            var rebuilt = new System.Collections.Concurrent.ConcurrentQueue<PendingPrompt>();
            foreach (var prompt in queue) {
                if (string.Equals(prompt.ItemId, itemId, StringComparison.Ordinal)) {
                    removed = true;
                } else {
                    rebuilt.Enqueue(prompt);
                }
            }
            if (!removed) {
                return false;
            }
            _pending[sessionId] = rebuilt;
            return true;
        });
}
