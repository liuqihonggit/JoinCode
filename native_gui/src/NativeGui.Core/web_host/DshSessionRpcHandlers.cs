namespace JoinCode.Gui.WebHost;

/// <summary>
/// session/* 与 sessionReferenceResolver / 队列编辑 / 附件相关的一元 RPC 处理器。
/// <para>从 <see cref="DshRpcDispatcher"/> 拆出的独立职责，Dispatcher 只保留路由表与构造。</para>
/// </summary>
internal sealed class DshSessionRpcHandlers {
    private readonly DshHostServices _services;
    private readonly DshTurnRunner _turns;

    /// <summary>构造会话处理器。</summary>
    public DshSessionRpcHandlers(DshHostServices services, DshTurnRunner turns) {
        _services = services;
        _turns = turns;
    }

    /// <summary>会话列表一次返回的最大条数（前端空 cursor 即从头拉取）</summary>
    private static readonly int SessionListLimit = DshSessionStore.MaxSessions; // 复用 NativeGui.DshSessionStore.MaxSessions（YAML 参数）

    /// <summary>session/list：列出引擎里的会话（引擎未就绪时为空列表）</summary>
    public async Task<DshRpcResult> SessionList(JsonElement args, CancellationToken cancellationToken) {
        var items = await _services.Sessions.ListAsync(SessionListLimit, cancellationToken);
        return Ok(new DshSessionList { Items = [.. items] });
    }

    /// <summary>session/prompt：把用户输入交给自有引擎执行（受理即返回，事件走 session/follow 流）</summary>
    public async Task<DshRpcResult> SessionPrompt(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionPromptArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("session/rejected", $"session/prompt 缺少 sessionId；收到 args={Describe(args)}");
        }
        return await _turns.StartAsync(request, cancellationToken) is { } error
            ? DshRpcResults.Fail(error.Code, error.Message)
            : Ok(new DshSessionPromptValue());
    }

    /// <summary>session/cancel：停止该会话正在进行的生成（无轮次在跑也回 accepted，前端不区分）</summary>
    public DshRpcResult SessionCancel(JsonElement args, CancellationToken cancellationToken) {
        if (args.ValueKind != JsonValueKind.Object) {
            return DshRpcResults.Fail("session/rejected", $"session/cancel 需要 request.sessionId 参数；收到 args={Describe(args)}");
        }
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionCancelArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("session/rejected", $"session/cancel 缺少 sessionId；收到 args={Describe(args)}");
        }
        if (_services.Streams.Cancel(request.SessionId)) {
            GuiDiag.Log($"[DSH-WEB] cancel requested session={request.SessionId}");
        }
        return Ok(new DshSessionCancelResult());
    }

    /// <summary>session/rename：改会话标题（写引擎 custom-title）</summary>
    public async Task<DshRpcResult> SessionRename(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionRenameArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("session/rejected", $"session/rename 缺少 sessionId；收到 args={Describe(args)}");
        }
        if (string.IsNullOrWhiteSpace(request.Title)) {
            return DshRpcResults.Fail("session/rejected", $"session/rename 缺少 title（sessionId={request.SessionId}）");
        }
        return await _services.Sessions.RenameAsync(request.SessionId, request.Title, cancellationToken) is { } renamed
            ? Ok(new DshSessionRenameResult { Title = renamed.Title, Seq = renamed.Seq })
            : DshRpcResults.Fail("session/not-found", $"session/rename 找不到会话：{request.SessionId}（引擎会话目录 ~/.jcc/sessions）");
    }

    /// <summary>
    /// session/create：在自有引擎里建会话实体（meta + 空 transcript），归入工作区后返回会话 ID。
    /// 参数按契约二选一：<c>workspaceId</c>（取工作区路径）或 <c>cwd</c>；都省略时用进程工作目录。
    /// </summary>
    public async Task<DshRpcResult> SessionCreate(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionCreateArgs)?.Request;
        var projectPath = await ResolveSessionCwdAsync(request, cancellationToken);
        if (projectPath is null) {
            return DshRpcResults.Fail("session/rejected",
                $"session/create 的 workspaceId 不存在：{request?.WorkspaceId}；请先调用 workspace/create 或改用 cwd 参数；收到 args={Describe(args)}");
        }
        var catalog = _services.Models.Current;
        var created = await _services.Sessions.CreateAsync(
            request?.SessionId,
            projectPath,
            catalog.Default.Provider,
            catalog.Default.Model,
            cancellationToken);
        if (created is not { } session) {
            return DshRpcResults.Fail("session/not-ready", "session/create 需要引擎会话存储就绪；当前引擎尚未 attach，请稍后重试");
        }
        if (request is { WorkspaceId: { IsEmpty: false } }
            && await _services.Workspaces.AttachSessionAsync(request.WorkspaceId.Value, session.SessionId, cancellationToken) is null) {
            GuiDiag.Log($"[DSH-WEB] session/create 会话 {session.SessionId} 未能登记到工作区 {request.WorkspaceId}");
        }
        var agentPreset = string.IsNullOrWhiteSpace(request?.AgentPreset) ? session.AgentPreset : request.AgentPreset;
        return Ok(new DshSessionCreateResult { SessionId = session.SessionId, AgentPreset = agentPreset });
    }

    /// <summary>解析会话所属工作目录：workspaceId 优先，其次 cwd，最后进程工作目录</summary>
    private async Task<string?> ResolveSessionCwdAsync(DshSessionCreateArgs? request, CancellationToken cancellationToken) {
        if (request is { WorkspaceId: { IsEmpty: false } }) {
            return (await _services.Workspaces.FindAsync(request.WorkspaceId.Value, cancellationToken))?.Path;
        }
        return !string.IsNullOrWhiteSpace(request?.Cwd) ? request.Cwd : Environment.CurrentDirectory;
    }

    /// <summary>session/projections：单个会话的投影快照（会话不存在返回 null）</summary>
    public async Task<DshRpcResult> SessionProjections(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionProjectionsArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("session/rejected", $"session/projections 缺少 sessionId；收到 args={Describe(args)}");
        }
        var snapshot = await _services.Sessions.ProjectionsAsync(request.SessionId, cancellationToken);
        return snapshot is null ? OkNull() : Ok(snapshot);
    }

    /// <summary>session/page：向上翻页取更早的历史记录</summary>
    public async Task<DshRpcResult> SessionPage(JsonElement args, CancellationToken cancellationToken) {
        if (args.ValueKind != JsonValueKind.Object) {
            return DshRpcResults.Fail("session/rejected", $"session/page 需要 request.address 参数；收到 args={Describe(args)}");
        }
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionPageArgs)?.Request;
        if (request?.Address is not { Kind: "session" } address || string.IsNullOrWhiteSpace(address.SessionId)) {
            return DshRpcResults.Fail("session/rejected", $"session/page 需要 request.address.sessionId（kind=session）；收到 args={Describe(args)}");
        }
        var page = await _services.Sessions.PageAsync(request, cancellationToken, _services.Streams);
        return page is null
            ? DshRpcResults.Fail("session/not-found", $"会话 {address.SessionId} 不在磁盘上；从侧栏重新选择会话后重试")
            : Ok(page);
    }

    /// <summary>session/modelCatalog：自有引擎的供应商/模型目录</summary>
    public DshRpcResult SessionModelCatalog(JsonElement args) => Ok(_services.Models.Current);

    /// <summary>
    /// session/selectModel：切换会话模型（TASK058 B2）。供应商变化时先 <c>SetVendorAsync</c>
    /// （引擎重置默认模型并持久化）再 <c>SetModelAsync</c> 覆盖；reasoningEffort 按引擎枚举值解析，
    /// 未知值忽略不报错。响应回显实际生效的供应商/模型。
    /// </summary>
    public async Task<DshRpcResult> SessionSelectModel(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionSelectModelArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("session/rejected", $"session/selectModel 需要 {{sessionId, provider, model}}（reasoningEffort 可选）；收到 args={Describe(args)}");
        }
        if (string.IsNullOrWhiteSpace(request.Provider) || string.IsNullOrWhiteSpace(request.Model)) {
            return DshRpcResults.Fail("session/rejected", $"session/selectModel 的 provider 与 model 均为必填；收到 provider={request.Provider} model={request.Model}");
        }
        if (_services.Engine is not { } engine) {
            return DshRpcResults.Fail("session/not-ready", "引擎仍在组装中，稍后重试；若长时间未就绪查看 dumps/startup_timing.log");
        }
        if (!string.Equals(engine.CurrentVendor, request.Provider, StringComparison.OrdinalIgnoreCase)) {
            await engine.SetVendorAsync(request.Provider, cancellationToken);
        }
        await engine.SetModelAsync(request.Model, cancellationToken);
        if (request.ReasoningEffort is { } effort && EffortLevelExtensions.FromValue(effort) is { } level) {
            await engine.SetEffortLevelAsync(level, cancellationToken);
        }
        // 模型是应用级状态：目录 default 与会话投影 next 都要刷新，否则模型按钮仍显示旧值
        _services.Models.AttachEngine(engine.CurrentVendor, engine.CurrentModelId, engine.VendorModelMap);
        _services.Sessions.SetCurrentModelSelection(engine.CurrentVendor, engine.CurrentModelId);
        foreach (var openSessionId in _services.Streams.OpenSessionIds()) {
            await _services.PublishModelSelectionProjectionAsync(openSessionId, cancellationToken).ConfigureAwait(false);
        }
        return Ok(new DshSessionSelectModelResult {
            Selected = new DshModelChoice {
                Provider = engine.CurrentVendor,
                Model = engine.CurrentModelId,
                ReasoningEffort = request.ReasoningEffort,
            },
        });
    }

    /// <summary>
    /// session/fork：分叉会话（TASK058 B7）。复制源会话 meta/转录/journal 到新 ID（v1 全量复制，
    /// atSeq 截断为深化项）；源会话不受影响。未知会话返回引导错误。
    /// </summary>
    public async Task<DshRpcResult> SessionFork(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionForkArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("session/rejected", $"session/fork 需要 {{sessionId, atSeq?}}；收到 args={Describe(args)}");
        }
        if (!_services.Sessions.IsReady) {
            return DshRpcResults.Fail("session/not-ready", "会话存储尚未就绪（引擎仍在组装中），稍后重试即可");
        }
        var newId = await _services.Sessions.ForkAsync(SessionId.From(request.SessionId), _services.Journal, cancellationToken);
        return newId is null
            ? DshRpcResults.Fail("session/unknown", $"会话 {request.SessionId} 不在磁盘上（~/.jcc/sessions/{request.SessionId}/transcript.json 不存在）；从侧栏选择一个已有会话再分叉")
            : Ok(new DshSessionForkResult { SessionId = newId });
    }

    /// <summary>session/search：按字面量搜索会话消息内容（最多 20 条，第 21 条置 hasMore）</summary>
    public async Task<DshRpcResult> SessionSearch(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionSearchArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.Query)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"session/search 需要 request.query 且不能为空白；收到 args={Describe(args)}。请传用户输入的明文搜索词（例如 {{request:{{query:\"排序\"}}}}）。");
        }
        var (items, hasMore) = await _services.Sessions.SearchAsync(request.Query, cancellationToken);
        return Ok(new DshSessionSearchResult { Items = [.. items], HasMore = hasMore });
    }

    /// <summary>session/openWorkspacePath：资源管理器打开/选中路径（仅桌面可用处理器）</summary>
    public Task<DshRpcResult> SessionOpenWorkspacePath(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshOpenWorkspacePathArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.Path)) {
            return Task.FromResult(DshRpcResults.Fail("gateway/bad-request",
                $"session/openWorkspacePath 需要 request.path（绝对路径）；收到 args={Describe(args)}。可先调 session/workspacePathApplications 查询可用打开方式。"));
        }
        cancellationToken.ThrowIfCancellationRequested();
        var (opened, error) = DshWorkspacePathService.Open(_services.FileSystem, request.Path, request.Action, request.Application);
        return Task.FromResult(opened
            ? Ok(new DshOpenWorkspacePathResult())
            : DshRpcResults.Fail("gateway/bad-request", error ?? "session/openWorkspacePath 打开路径失败；请改用 workspaceFiles/read 预览。"));
    }

    /// <summary>session/workspacePathApplications：列出路径可用的打开方式（资源管理器）</summary>
    public Task<DshRpcResult> SessionWorkspacePathApplications(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshWorkspacePathAppsArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.Path)) {
            return Task.FromResult(DshRpcResults.Fail("gateway/bad-request",
                $"session/workspacePathApplications 需要 request.path（绝对路径）；收到 args={Describe(args)}。"));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Ok(DshWorkspacePathService.ListApplications(_services.FileSystem, request.Path)));
    }

    /// <summary>
    /// session/updateQueue：排队项编辑（TASK058 P2-B3 + B11）。edit=重写文本，remove=移除，
    /// steer=把排队项**升级为轮内注入**（出队 → 投递引擎邮箱，DSH `action.kind==='steer'` 语义）。
    /// 项不存在返回 session/queue-item-not-found；轮次未运行或引擎未装配邮箱返回
    /// session/steer-unavailable（此时该消息**仍留在队列**，不会丢）。
    /// </summary>
    public Task<DshRpcResult> SessionUpdateQueue(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshUpdateQueueArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)
            || string.IsNullOrWhiteSpace(request.ItemId) || request.Action is null) {
            return Task.FromResult(DshRpcResults.Fail("session/rejected",
                $"session/updateQueue 需要 {{sessionId, itemId, action:{{kind, content?}}}}；收到 args={Describe(args)}"));
        }
        if (string.Equals(request.Action.Kind, "steer", StringComparison.Ordinal)) {
            return Task.FromResult(SteerQueueItem(request.SessionId, request.ItemId));
        }
        if (string.Equals(request.Action.Kind, "remove", StringComparison.Ordinal)) {
            return Task.FromResult(_turns.TryRemoveQueueItem(request.SessionId, request.ItemId)
                ? Ok(new DshQueueAcceptedResult())
                : DshRpcResults.Fail("session/queue-item-not-found",
                    $"队列项 {request.ItemId} 不在队列中（可能已被下一轮 claim）；刷新队列后重试"));
        }
        if (string.Equals(request.Action.Kind, "edit", StringComparison.Ordinal)) {
            var text = string.Concat(request.Action.Content?.Select(part => part.Text ?? "") ?? []);
            if (string.IsNullOrWhiteSpace(text)) {
                return Task.FromResult(DshRpcResults.Fail("session/rejected", "edit 的 content 需要非空文本"));
            }
            return Task.FromResult(_turns.TryEditQueueItem(request.SessionId, request.ItemId, text)
                ? Ok(new DshQueueAcceptedResult())
                : DshRpcResults.Fail("session/queue-item-not-found",
                    $"队列项 {request.ItemId} 不在队列中（可能已被下一轮 claim）；刷新队列后重试"));
        }
        return Task.FromResult(DshRpcResults.Fail("session/rejected",
            $"updateQueue 的 action.kind 必须是 edit/remove/steer 之一；收到 {request.Action.Kind}"));
    }

    /// <summary>
    /// 把排队项升级为轮内注入：先确认项还在、轮次在跑、引擎能收，再出队并投递。
    /// 顺序保证失败路径**不动队列**（消息不丢，前端可继续 edit/remove/等下一轮）。
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="itemId">排队项句柄</param>
    private DshRpcResult SteerQueueItem(string sessionId, string itemId) {
        if (_services.Engine is not { } engine) {
            return DshRpcResults.Fail("session/not-ready", "引擎仍在组装中，稍后重试；若长时间未就绪查看 dumps/startup_timing.log");
        }
        var item = _turns.ListQueue(sessionId).FirstOrDefault(entry => string.Equals(entry.ItemId, itemId, StringComparison.Ordinal));
        if (item is null) {
            return DshRpcResults.Fail("session/queue-item-not-found",
                $"队列项 {itemId} 不在队列中（可能已被下一轮 claim）；刷新队列后重试");
        }
        if (_services.Streams.RunningTurn(sessionId) == 0) {
            return DshRpcResults.Fail("session/steer-unavailable",
                $"会话 {sessionId} 当前没有运行中的轮次，轮内注入无处投放；该消息仍在队列，可用 remove 取消或等下一轮自动执行");
        }
        if (!engine.TrySteerInput(sessionId, item.Text)) {
            return DshRpcResults.Fail("session/steer-unavailable",
                $"会话 {sessionId} 的引擎未装配轮内注入邮箱（ISteerInputMailbox）；请重启宿主。该消息仍在队列，将在本轮结束后顺序执行");
        }
        _turns.TryRemoveQueueItem(sessionId, itemId);
        return Ok(new DshQueueAcceptedResult());
    }

    /// <summary>session/attachment：读附件（元数据 + base64 数据，前端聊天内图片渲染）</summary>
    public async Task<DshRpcResult> SessionAttachment(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshSessionAttachmentArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId) || request.AttachmentId.IsEmpty) {
            return DshRpcResults.Fail("session/attachment-not-found",
                $"session/attachment 需要 {{sessionId, attachmentId}}；收到 args={Describe(args)}");
        }
        return await _services.Attachments.ReadAsync(request.SessionId, request.AttachmentId, cancellationToken);
    }

    /// <summary>会话队列快照透传（updateQueue 响应与测试消费；internal 接缝）</summary>
    public IReadOnlyList<DshTurnRunner.QueueItem> ListQueue(string sessionId) => _turns.ListQueue(sessionId);

    private static DshRpcResult Ok(DshSessionList value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSessionList));

    private static DshRpcResult Ok(DshSessionPromptValue value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSessionPromptValue));

    private static DshRpcResult Ok(DshSessionCancelResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSessionCancelResult));

    private static DshRpcResult Ok(DshSessionRenameResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSessionRenameResult));

    private static DshRpcResult Ok(DshSessionCreateResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSessionCreateResult));

    private static DshRpcResult Ok(DshSessionProjectionSnapshot value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSessionProjectionSnapshot));

    private static DshRpcResult Ok(DshSessionPageResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSessionPageResult));

    private static DshRpcResult Ok(DshModelCatalog value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshModelCatalog));

    private static DshRpcResult Ok(DshSessionSelectModelResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSessionSelectModelResult));

    private static DshRpcResult Ok(DshSessionForkResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSessionForkResult));

    private static DshRpcResult Ok(DshSessionSearchResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSessionSearchResult));

    private static DshRpcResult Ok(DshOpenWorkspacePathResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshOpenWorkspacePathResult));

    private static DshRpcResult Ok(IReadOnlyList<DshWorkspacePathApp> value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value.ToList(), DshJsonContext.Default.ListDshWorkspacePathApp));

    private static DshRpcResult Ok(DshQueueAcceptedResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshQueueAcceptedResult));

    private static DshRpcResult OkNull() =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement<object?>(null, DshJsonContext.Default.Object));

    /// <summary>把收到的 args 原样摘出（截断），供拒绝提示里指认到底传了什么</summary>
    private static string Describe(JsonElement args) {
        if (args.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) {
            return "(空)";
        }
        var raw = args.GetRawText();
        return raw.Length <= 200 ? raw : raw[..200] + "…";
    }
}