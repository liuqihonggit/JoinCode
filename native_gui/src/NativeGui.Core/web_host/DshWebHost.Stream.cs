namespace JoinCode.Gui.WebHost;
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件装配层：UI 宿主绑定与窗口同生命周期（ADR 0219）  // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）

internal sealed partial class DshWebHost {
    /// <summary>WebSocket 流：回发打开帧产生的项，并登记需要持续推送的端点（session/follow）</summary>
    private async Task HandleStreamAsync(HttpListenerContext context) {
        var accepted = await context.AcceptWebSocketAsync(null);
        using var socket = accepted.WebSocket;
        await using var sender = new WebSocketSender(socket);
        var leases = new List<IDisposable>();
        try {
            var buffer = new byte[64 * 1024];
            while (socket.State == WebSocketState.Open && !_lifetime.IsCancellationRequested) {
                var received = await ReceiveTextAsync(socket, buffer);
                if (received is null) {
                    return;
                }
                DshStreamOpen? open;
                try {
                    open = JsonSerializer.Deserialize(received, DshJsonContext.Default.DshStreamOpen);
                } catch (JsonException ex) {
                    GuiDiag.Log($"[DSH-WEB] stream parse failed: {ex.Message}");
                    continue;
                }
                if (open is null || open.Type != "open" || string.IsNullOrEmpty(open.StreamId)) {
                    continue;
                }
                var send = (Func<DshStreamItem, Task>)sender.SendAsync;
                var (opening, lease, ready) = await OpenStreamAsync(open, send, _lifetime.Token);
                if (lease is not null) {
                    leases.Add(lease);
                }
                foreach (var item in opening) {
                    await send(item);
                }
                if (ready is not null) {
                    await ready();
                }
            }
        } finally {
            foreach (var lease in leases) {
                lease.Dispose();
            }
        }
    }

    /// <summary>单连接 WebSocket 发送串行器：所有流项经单写者队列按序写 socket（WebSocket 禁止并发发送）</summary>
    private sealed class WebSocketSender(WebSocket socket) : IAsyncDisposable {
        private readonly DshSerialMailbox _actor = new();

        /// <summary>发送一条流式项（连接已关闭时静默跳过）</summary>
        /// <param name="item">流项</param>
        internal Task SendAsync(DshStreamItem item) =>
            _actor.RunAsync(async () => {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(item, DshJsonContext.Default.DshStreamItem);
                if (socket.State == WebSocketState.Open) {
                    await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);
                }
            });

        /// <summary>排空待发送项并停止发送器</summary>
        public ValueTask DisposeAsync() => _actor.DisposeAsync();
    }

    /// <summary>把一条会话控制投影帧作为流项发送（session/control）</summary>
    private static Task SendControlAsync(Func<DshStreamItem, Task> send, string streamId, DshSessionControlProjection frame) =>
        send(Item(streamId, JsonSerializer.SerializeToElement(frame, DshJsonContext.Default.DshSessionControlProjection)));

    /// <summary>
    /// 按端点产生初始数据项（$events 就绪、workspace/follow 读真实注册表、session/control 读会话投影）；
    /// <c>session/follow</c> 额外返回一个订阅句柄，宿主把后续事件持续推到该连接。
    /// </summary>
    private async Task<(IReadOnlyList<DshStreamItem> Opening, IDisposable? Lease, Func<Task>? Ready)> OpenStreamAsync(
        DshStreamOpen open, Func<DshStreamItem, Task> send, CancellationToken cancellationToken) {
        GuiDiag.Log($"[DSH-WEB] stream open endpoint={open.Endpoint} id={open.StreamId}");
        switch (open.Endpoint) {
            case "$events":
                return OpenEventsEndpoint(open, send);
            case "workspace/follow": {
                var baseline = await _services.Workspaces.ReadBaselineAsync(cancellationToken);
                return ([Item(open.StreamId, JsonSerializer.SerializeToElement(
                    new DshWorkspaceBaseline { Value = baseline }, DshJsonContext.Default.DshWorkspaceBaseline))], null, null);
            }
            case "session/control": {
                // 先挂控制帧订阅再读基线：期间产生的帧先缓冲，基线发出后按序补发（不漏帧）
                var buffer = new ControlFrameBuffer();
                var lease = _services.Control.Attach(frame =>
                    buffer.AcceptAsync(frame, pending => SendControlAsync(send, open.StreamId, pending)));
                try {
                    var projections = await _services.Sessions.ProjectionsMapAsync(DshSessionStore.MaxSessions, cancellationToken);
                    Func<Task> ready = async () => {
                        foreach (var frame in buffer.StartDelivering()) {
                            await SendControlAsync(send, open.StreamId, frame);
                        }
                    };
                    return ([Item(open.StreamId, JsonSerializer.SerializeToElement(
                        new DshSessionControlBaseline { Value = new DshSessionControlValue { Projections = projections } },
                        DshJsonContext.Default.DshSessionControlBaseline))], lease, ready);
                } catch {
                    lease.Dispose();
                    throw;
                }
            }
            case "session/follow":
                return await OpenSessionAsync(open, send, cancellationToken);
            case "userQuestions/attachWait":
                // 宿主 ask_user_question 是阻塞式调用（无 timed wait），前端仅对 wait.timed 问题才会打开本流。
                // 诚实返回空流：不伪造 remainingMs，避免 UI 误以为还有可续答窗口。
                GuiDiag.Log("[DSH-WEB] userQuestions/attachWait: host has no timed question wait; empty stream");
                return ([], null, null);
            case "workspaceFiles/changes":
                return await OpenWorkspaceFilesChangesAsync(open, send, cancellationToken);
            case "job/list":
                return await OpenJobListAsync(open, send, cancellationToken);
            case "job/follow":
                return await OpenJobFollowAsync(open, send, cancellationToken);
            case "terminal/follow":
                return OpenTerminalFollow(open, send, cancellationToken);
            case "terminal/retain":
                return OpenTerminalRetain(open);
            default:
                GuiDiag.Log($"[DSH-WEB] stream endpoint unimplemented: {open.Endpoint}");
                return ([], null, null);
        }
    }

    private (IReadOnlyList<DshStreamItem> Opening, IDisposable? Lease, Func<Task>? Ready) OpenEventsEndpoint(
        DshStreamOpen open, Func<DshStreamItem, Task> send) {
        // ready 首帧 + 挂接权限确认桥（后续 waterfall 帧走同一条流；连接关闭时 fail-closed 清挂起请求）
        var clientId = ClientId.From(Guid.NewGuid().ToString());
        Func<JsonElement, Task> sendFrame = frame => send(Item(open.StreamId, frame));
        _services.Approvals.Attach(sendFrame, clientId);
        _services.Questions.Attach(sendFrame, clientId);
        // goal/activation-changed 事件桥（TASK058 P2-B5）：activation 翻转即推 waterfall 帧
        void OnGoalChanged(string sessionId, DshGoalDocument goal) {
            _ = sendFrame(JsonSerializer.SerializeToElement(new DshWaterfallFrame {
                Event = "goal/activation-changed",
                EventId = Guid.NewGuid().ToString("N"),
                AgentId = sessionId,
                Request = JsonSerializer.SerializeToElement(new DshGoalActivationChanged {
                    SessionId = sessionId,
                    Goal = new DshGoalActivation { Id = goal.Id, Revision = goal.Revision, Activation = goal.Activation },
                }, DshJsonContext.Default.DshGoalActivationChanged),
            }, DshJsonContext.Default.DshWaterfallFrame)).ContinueWith(
                static t => GuiDiag.Log($"[DSH-GOALS] activation frame send failed: {t.Exception?.Message}"),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
        _services.Goals.GoalChanged += OnGoalChanged;
        return ([Item(open.StreamId, JsonSerializer.SerializeToElement(new DshEventsReady {
            ClientId = clientId,
            Host = new DshHostInfo { Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) },
        }, DshJsonContext.Default.DshEventsReady))], new DetachLease(() => {
            _services.Goals.GoalChanged -= OnGoalChanged;
            _services.Approvals.Detach();
            _services.Questions.Detach();
        }), null);
    }

    /// <summary>
    /// 打开文件变更流（TASK058 P2-B4）：ready 首帧 + 后台泵把 watcher 变更帧推到连接；
    /// 关闭时取消泵并释放 watcher 租约（幂等）。会话/路径非法时发可执行引导错误帧。
    /// </summary>
    private async Task<(IReadOnlyList<DshStreamItem> Opening, IDisposable? Lease, Func<Task>? Ready)> OpenWorkspaceFilesChangesAsync(
        DshStreamOpen open, Func<DshStreamItem, Task> send, CancellationToken cancellationToken) {
        var request = open.Payload?.Args.Deserialize(DshJsonContext.Default.DshWorkspaceFilesArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.WorkspaceFileScopeId)) {
            var raw = open.Payload?.Args.ToString() ?? "<null>";
            return ([Item(open.StreamId, StreamError("workspaceFiles/rejected",
                $"workspaceFiles/changes 需要 {{workspaceFileScopeId, path}}；收到 args={raw[..Math.Min(120, raw.Length)]}"))], null, null);
        }
        var feed = await _services.WorkspaceFiles.CreateChangeFeedAsync(request.WorkspaceFileScopeId, request.Path, cancellationToken);
        if (feed.Error is { } error) {
            return ([Item(open.StreamId, StreamError(error.Error?.Code ?? "workspaceFiles/rejected", error.Error?.Message ?? "变更流打开失败"))], null, null);
        }
        var frames = feed.Frames ?? throw new InvalidOperationException("变更流产物缺帧通道（内部不变量破坏）");
        var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pump = Task.Run(async () => {
            try {
                await foreach (var frame in frames.Reader.ReadAllAsync(pumpCts.Token).ConfigureAwait(false)) {
                    await send(Item(open.StreamId, frame)).ConfigureAwait(false);
                }
            } catch (OperationCanceledException) {
                // 连接关闭/宿主停机 — 泵静默收尾
            } catch (Exception ex) {
                GuiDiag.Log($"[DSH-WEB] changes pump failed: {ex.Message}");
            }
        }, pumpCts.Token);
        return (
            [Item(open.StreamId, JsonSerializer.SerializeToElement(new DshChangeReady(), DshJsonContext.Default.DshChangeReady))],
            new DetachLease(() => {
                pumpCts.Cancel();
                feed.Lease?.Dispose();
                pumpCts.Dispose();
            }),
            null);
    }

    /// <summary>
    /// 打开后台任务花名册流（TASK066 C2）：先推一帧 rows，之后轮询引擎后台代理，
    /// 花名册变化时补推（DSH 侧只在任务注册/状态变化时收到新帧）。
    /// </summary>
    private async Task<(IReadOnlyList<DshStreamItem> Opening, IDisposable? Lease, Func<Task>? Ready)> OpenJobListAsync(
        DshStreamOpen open, Func<DshStreamItem, Task> send, CancellationToken cancellationToken) {
        var request = open.Payload?.Args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshJobListArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return ([Item(open.StreamId, StreamError("job/rejected",
                "job/list 需要 {request:{sessionId}}；请先选择一个会话再打开任务面板"))], null, null);
        }
        var sessionId = request.SessionId;
        var initial = await _services.Jobs.ListAsync(sessionId, cancellationToken);
        var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pump = Task.Run(() => PumpJobRowsAsync(open.StreamId, sessionId, initial, send, pumpCts.Token), pumpCts.Token);
        return (
            [JobRowsItem(open.StreamId, initial)],
            new DetachLease(() => {
                pumpCts.Cancel();
                pumpCts.Dispose();
            }),
            null);
    }

    /// <summary>花名册轮询泵：只在投影变化时推帧（会话切换/引擎未就绪时静默）</summary>
    private async Task PumpJobRowsAsync(
        string streamId, string sessionId, IReadOnlyList<DshJobView> initial,
        Func<DshStreamItem, Task> send, CancellationToken cancellationToken) {
        var previous = JsonSerializer.Serialize(
            new DshJobRowsFrame { Jobs = [.. initial] }, DshJsonContext.Default.DshJobRowsFrame);
        while (!cancellationToken.IsCancellationRequested) {
            try {
                await Task.Delay(JobPollInterval, cancellationToken).ConfigureAwait(false);
                var jobs = await _services.Jobs.ListAsync(sessionId, cancellationToken).ConfigureAwait(false);
                var current = JsonSerializer.Serialize(
                    new DshJobRowsFrame { Jobs = [.. jobs] }, DshJsonContext.Default.DshJobRowsFrame);
                if (!string.Equals(previous, current, StringComparison.Ordinal)) {
                    previous = current;
                    await send(JobRowsItem(streamId, jobs)).ConfigureAwait(false);
                }
            } catch (OperationCanceledException) {
                return;
            } catch (Exception ex) {
                GuiDiag.Log($"[DSH-JOBS] rows pump failed: {ex.Message}");
                return;
            }
        }
    }

    /// <summary>
    /// 打开单个任务的输出跟随流（TASK066 C2）：opened 锚点 → output 增量 → 终态 status 后正常关闭。
    /// 输出由代理活动文本合成，字节游标保证重连从 `from` 续读。
    /// </summary>
    private async Task<(IReadOnlyList<DshStreamItem> Opening, IDisposable? Lease, Func<Task>? Ready)> OpenJobFollowAsync(
        DshStreamOpen open, Func<DshStreamItem, Task> send, CancellationToken cancellationToken) {
        var request = open.Payload?.Args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshJobFollowArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.JobId)) {
            return ([Item(open.StreamId, StreamError("job/rejected",
                "job/follow 需要 {request:{jobId, sessionId?, from?}}；请先在任务列表里选择一个任务"))], null, null);
        }
        var sessionId = request.SessionId ?? "";
        var snapshot = await _services.Jobs.SnapshotAsync(sessionId, request.JobId, cancellationToken);
        if (snapshot is null) {
            return ([Item(open.StreamId, StreamError("job/not-found",
                $"找不到后台任务 {request.JobId}；任务可能已被清理，请刷新任务列表"))], null, null);
        }
        var total = Encoding.UTF8.GetByteCount(snapshot.OutputText);
        var cursor = Math.Clamp(request.From ?? 0, 0, total);
        var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pump = Task.Run(() => PumpJobOutputAsync(
            open.StreamId, sessionId, request.JobId, cursor, snapshot, send, pumpCts.Token), pumpCts.Token);
        return (
            [Item(open.StreamId, JsonSerializer.SerializeToElement(
                new DshJobOpenedFrame { Job = snapshot.View, From = cursor },
                DshJsonContext.Default.DshJobOpenedFrame))],
            new DetachLease(() => {
                pumpCts.Cancel();
                pumpCts.Dispose();
            }),
            null);
    }

    /// <summary>输出跟随泵：按字节游标增量推 output，排空且终态后推 status 并退出</summary>
    private async Task PumpJobOutputAsync(
        string streamId, string sessionId, string jobId, long cursor, DshJobSnapshot initial,
        Func<DshStreamItem, Task> send, CancellationToken cancellationToken) {
        var snapshot = initial;
        while (!cancellationToken.IsCancellationRequested) {
            try {
                var bytes = Encoding.UTF8.GetBytes(snapshot.OutputText);
                if (cursor < bytes.LongLength) {
                    var offset = (int)cursor;
                    var length = bytes.Length - offset;
                    var text = Encoding.UTF8.GetString(bytes, offset, length);
                    await send(Item(streamId, JsonSerializer.SerializeToElement(new DshJobOutputFrame {
                        Chunks = [new DshJobChunk { At = cursor, Text = text, Channel = "log" }],
                        Next = bytes.LongLength,
                    }, DshJsonContext.Default.DshJobOutputFrame))).ConfigureAwait(false);
                    cursor = bytes.LongLength;
                }
                if (snapshot.Terminal) {
                    await send(Item(streamId, JsonSerializer.SerializeToElement(
                        new DshJobStatusFrame { Job = snapshot.View },
                        DshJsonContext.Default.DshJobStatusFrame))).ConfigureAwait(false);
                    return;
                }
                await Task.Delay(JobPollInterval, cancellationToken).ConfigureAwait(false);
                snapshot = await _services.Jobs.SnapshotAsync(sessionId, jobId, cancellationToken).ConfigureAwait(false)
                    ?? snapshot;
            } catch (OperationCanceledException) {
                return;
            } catch (Exception ex) {
                GuiDiag.Log($"[DSH-JOBS] follow pump failed: {ex.Message}");
                return;
            }
        }
    }

    /// <summary>任务花名册帧项</summary>
    private static DshStreamItem JobRowsItem(string streamId, IReadOnlyList<DshJobView> jobs) =>
        Item(streamId, JsonSerializer.SerializeToElement(
            new DshJobRowsFrame { Jobs = [.. jobs] }, DshJsonContext.Default.DshJobRowsFrame));

    /// <summary>后台任务轮询间隔（引擎是拉取式快照；500ms 足够覆盖任务面板刷新）</summary>
    private static readonly TimeSpan JobPollInterval = FeatureFlagCatalog.GetTimeSpan("DshWebHost.JobPollIntervalMs");

    /// <summary>
    /// 打开终端跟随流（TASK066 C3）：snapshot（屏幕基线 + 元数据）→ output/state 增量。
    /// 断开只释放跟随者，PTY 进程继续运行；重新 follow 从最新基线恢复。
    /// </summary>
    private (IReadOnlyList<DshStreamItem> Opening, IDisposable? Lease, Func<Task>? Ready) OpenTerminalFollow(
        DshStreamOpen open, Func<DshStreamItem, Task> send, CancellationToken cancellationToken) {
        var request = open.Payload?.Args.Deserialize(DshJsonContext.Default.DshTerminalFollowArgs);
        if (request is null
            || string.IsNullOrWhiteSpace(request.AgentId)
            || string.IsNullOrWhiteSpace(request.Id)
            || request.AttachmentId.IsEmpty) {
            return ([Item(open.StreamId, StreamError("terminal/rejected",
                "terminal/follow 需要 {agentId, id, attachmentId}；先用 terminal/create 建立终端并保存 attachmentId"))], null, null);
        }
        DshTerminalSnapshotFrame snapshot;
        DshTerminalFollower follower;
        try {
            (snapshot, follower) = _services.Terminals.Follow(request.AgentId, request.Id, request.AttachmentId.Value);
        } catch (DshTerminalException ex) {
            return ([Item(open.StreamId, StreamError(ex.Code, ex.Message))], null, null);
        }
        var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pump = Task.Run(() => PumpTerminalFramesAsync(open.StreamId, follower, send, pumpCts.Token), pumpCts.Token);
        return (
            [Item(open.StreamId, JsonSerializer.SerializeToElement(snapshot, DshJsonContext.Default.DshTerminalSnapshotFrame))],
            new DetachLease(() => {
                pumpCts.Cancel();
                follower.Dispose();
                pumpCts.Dispose();
            }),
            null);
    }

    /// <summary>终端跟随泵：把输出/状态帧转成 DSH 流项；跟随者结束（进程退出）后自然收尾</summary>
    private static async Task PumpTerminalFramesAsync(
        string streamId, DshTerminalFollower follower, Func<DshStreamItem, Task> send, CancellationToken cancellationToken) {
        try {
            await foreach (var frame in follower.Frames.ReadAllAsync(cancellationToken).ConfigureAwait(false)) {
                var value = frame switch {
                    DshTerminalOutputFrame output => JsonSerializer.SerializeToElement(output, DshJsonContext.Default.DshTerminalOutputFrame),
                    DshTerminalStateFrame state => JsonSerializer.SerializeToElement(state, DshJsonContext.Default.DshTerminalStateFrame),
                    _ => throw new InvalidOperationException($"未知终端帧类型 {frame.GetType().Name}"),
                };
                await send(Item(streamId, value)).ConfigureAwait(false);
            }
        } catch (OperationCanceledException) {
            // 连接关闭/宿主停机 — 泵静默收尾
        } catch (Exception ex) {
            GuiDiag.Log($"[DSH-TERMINAL] follow pump failed: {ex.Message}");
        }
    }

    /// <summary>终端保留声明（TASK066 C3）：终端存在即回 retained；进程生命周期与流无关</summary>
    private (IReadOnlyList<DshStreamItem> Opening, IDisposable? Lease, Func<Task>? Ready) OpenTerminalRetain(DshStreamOpen open) {
        var request = open.Payload?.Args.Deserialize(DshJsonContext.Default.DshTerminalRetainArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId) || string.IsNullOrWhiteSpace(request.Id)) {
            return ([Item(open.StreamId, StreamError("terminal/rejected",
                "terminal/retain 需要 {sessionId, id}；请从 terminal/list 取得实际终端 ID"))], null, null);
        }
        try {
            _services.Terminals.Retain(request.SessionId, request.Id);
        } catch (DshTerminalException ex) {
            return ([Item(open.StreamId, StreamError(ex.Code, ex.Message))], null, null);
        }
        return ([Item(open.StreamId, JsonSerializer.SerializeToElement(
            new DshTerminalRetainedFrame(), DshJsonContext.Default.DshTerminalRetainedFrame))], null, null);
    }

    /// <summary>打开会话事件流的首帧：宿主事件日志（或转录投影）→ snapshot + 订阅后续事件；否则给出可执行的引导错误</summary>
    private async Task<(IReadOnlyList<DshStreamItem> Opening, IDisposable? Lease, Func<Task>? Ready)> OpenSessionAsync(
        DshStreamOpen open, Func<DshStreamItem, Task> send, CancellationToken cancellationToken) {
        var sessionId = FollowSessionId(open);
        if (string.IsNullOrWhiteSpace(sessionId)) {
            return ([Item(open.StreamId, StreamError("session/rejected", "打开会话需要 {address:{kind:'session',sessionId:'<会话 ID>'}}；子代理地址暂不支持，请先在侧栏选择普通会话"))], null, null);
        }
        if (!_services.Sessions.IsReady) {
            return ([Item(open.StreamId, StreamError("session/not-ready", "会话存储尚未就绪（引擎仍在组装中），稍后重试即可"))], null, null);
        }
        var snapshot = await _services.Sessions.SnapshotAsync(sessionId, cancellationToken, _services.Streams);
        if (snapshot is null) {
            return ([Item(open.StreamId, StreamError("session/unknown", $"会话 {sessionId} 不在磁盘上（~/.jcc/sessions/{sessionId}/transcript.json 不存在）；用 session/create 建一个新会话，或从侧栏的会话列表里选一个"))], null, null);
        }
        _services.Streams.Observe(sessionId, snapshot.Cursor, MaxTurn(snapshot.Records));
        var follow = FollowRequest(open);
        // 基线必须与订阅在同一把锁里取（ADR 0147）：否则快照与首帧之间可能漏帧 → 前端断流
        var (baseline, lease) = _services.Streams.SubscribeSession(
            sessionId,
            open.StreamId,
            sessionEvent => send(Item(
                open.StreamId,
                JsonSerializer.SerializeToElement(new DshSessionRecord { Event = sessionEvent }, DshJsonContext.Default.DshSessionRecord))),
            follow?.AssistantStream == true
                ? frame => SendAssistantFrameAsync(open.StreamId, send, frame)
                : null,
            snapshot.Cursor);
        snapshot.AssistantStream = baseline;
        return (
            [Item(open.StreamId, JsonSerializer.SerializeToElement(snapshot, DshJsonContext.Default.DshSessionFollowSnapshot))],
            lease,
            async () => {
                // 开场项（快照）已发出：先补发持久事件，再放行缓存的瞬态帧
                await _services.Streams.FlushAsync(open.StreamId);
                await _services.Streams.ActivateAsync(open.StreamId);
                // 启动更新旁白在无会话时被暂存：首个会话流就绪后补发（ADR 0254）
                _ = _services.FlushPendingUpdateNoticeAsync();
            });
    }

    /// <summary>包装一帧 assistant-stream（瞬态通道信封，前端按 type 分流）</summary>
    /// <param name="streamId">前端流身份</param>
    /// <param name="send">底层发送回调</param>
    /// <param name="frame">帧内容</param>
    private static Task SendAssistantFrameAsync(string streamId, Func<DshStreamItem, Task> send, DshAssistantStreamFrame frame) =>
        send(Item(streamId, JsonSerializer.SerializeToElement(new DshAssistantStreamEnvelope {
            Frame = frame,
        }, DshJsonContext.Default.DshAssistantStreamEnvelope)));

    /// <summary>快照事件页里的最大轮次（无事件为 0）</summary>
    private static int MaxTurn(IReadOnlyList<DshSessionRecord> records) =>
        records
            .Where(record => record.Event.Type == "turn/start")
            .Select(record => record.Event.Data.TryGetProperty("turn", out var turn) && turn.TryGetInt32(out var value) ? value : 0)
            .DefaultIfEmpty(0)
            .Max();

    /// <summary>取出 session/follow 请求里的目标会话 ID（非普通会话地址返回 null）</summary>
    /// <param name="open">流打开帧</param>
    /// <returns>会话 ID；地址缺失或非 kind=session 时为 null</returns>
    internal static string? FollowSessionId(DshStreamOpen open) {
        var address = FollowRequest(open)?.Address;
        return address is null || address.Kind != "session" ? null : address.SessionId;
    }

    /// <summary>解出 session/follow 的请求体（args 是 {request:{...}} 信封）</summary>
    /// <param name="open">流打开帧</param>
    private static DshSessionFollowArgs? FollowRequest(DshStreamOpen open) {
        if (open.Payload?.Args is not { ValueKind: JsonValueKind.Object } args) {
            return null;
        }
        return args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionFollowArgs)?.Request;
    }

    /// <summary>构造流式端点失败帧（引导式错误：说明期望参数与下一步可执行动作）</summary>
    private static JsonElement StreamError(string code, string message) =>
        JsonSerializer.SerializeToElement(
            new DshStreamError {
                Error = new DshStreamErrorBody {
                    Code = code,
                    Message = message,
                    Details = JsonSerializer.SerializeToElement(new DshRpcErrorDetails(), DshJsonContext.Default.DshRpcErrorDetails),
                },
            },
            DshJsonContext.Default.DshStreamError);

    private static DshStreamItem Item(string streamId, JsonElement value) => new() { StreamId = streamId, Value = value };

    /// <summary>
    /// session/control 的开场缓冲：基线读取期间收到的投影帧先缓存，基线发出后由
    /// <see cref="StartDelivering"/> 一次性取出补发，之后到达的帧直接下发（不漏帧、不乱序）。
    /// </summary>
    private sealed class ControlFrameBuffer {
        private readonly DshSerialMailbox _actor = new();
        private readonly List<DshSessionControlProjection> _pending = [];
        private bool _delivering;

        /// <summary>接收一帧：开场阶段缓存，开场完成后直接投递</summary>
        internal Task AcceptAsync(DshSessionControlProjection frame, Func<DshSessionControlProjection, Task> deliver) =>
            _actor.RunAsync(async () => {
                if (!_delivering) {
                    _pending.Add(frame);
                    return;
                }
                await deliver(frame);
            });

        /// <summary>结束缓冲并取走待补发帧</summary>
        internal DshSessionControlProjection[] StartDelivering() =>
            _actor.Run(() => {
                _delivering = true;
                var frames = _pending.ToArray();
                _pending.Clear();
                return frames;
            });
    }

    /// <summary>流连接关闭时的清理动作句柄（$events 摘除权限桥通道等）</summary>
    private sealed record DetachLease(Action Detach) : IDisposable {
        /// <summary>执行清理（幂等由被调方保证）</summary>
        public void Dispose() => Detach();
    }

    /// <summary>读取一条完整文本消息（分片聚合），连接关闭/空消息返回 null</summary>
    private static async Task<string?> ReceiveTextAsync(WebSocket socket, byte[] buffer) {
        var builder = new StringBuilder();
        while (true) {
            var result = await socket.ReceiveAsync(buffer, CancellationToken.None);
            if (result.MessageType == WebSocketMessageType.Close) {
                return null;
            }
            builder.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            if (result.EndOfMessage) {
                return builder.ToString();
            }
        }
    }
}
