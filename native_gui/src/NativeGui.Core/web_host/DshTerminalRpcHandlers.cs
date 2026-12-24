namespace JoinCode.Gui.WebHost;

/// <summary>
/// job/kill 与 terminal/* 侧栏终端的一元 RPC 处理器。
/// <para>从 <see cref="DshRpcDispatcher"/> 拆出的独立职责，Dispatcher 只保留路由表与构造。</para>
/// </summary>
internal sealed class DshTerminalRpcHandlers {
    private readonly DshHostServices _services;

    /// <summary>构造终端处理器。</summary>
    public DshTerminalRpcHandlers(DshHostServices services) {
        _services = services;
    }

    /// <summary>
    /// job/kill：停止一个后台任务（TASK066 C2）。任务已结束返回 <c>already-finished</c>；
    /// 运行中则委托引擎 <c>StopBackgroundAgentAsync</c>，受理后返回 <c>requested</c>。
    /// </summary>
    public async Task<DshRpcResult> JobKill(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshJobKillArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId) || string.IsNullOrWhiteSpace(request.JobId)) {
            return DshRpcResults.Fail("job/rejected", $"job/kill 需要 {{sessionId, jobId}}；收到 args={Describe(args)}");
        }
        var (outcome, error) = await _services.Jobs.KillAsync(request.SessionId, request.JobId, cancellationToken);
        if (error is not null) {
            return DshRpcResults.Fail(error.Code, error.Message);
        }
        return outcome is { } value
            ? DshRpcResults.Ok(JsonSerializer.SerializeToElement(new DshJobKillResult { Outcome = value }, DshJsonContext.Default.DshJobKillResult))
            : DshRpcResults.Fail("job/unavailable", $"停止任务 {request.JobId} 未返回结果；请刷新任务列表确认任务状态");
    }

    /// <summary>terminal/environment：会话工作目录 + 终端限制</summary>
    public Task<DshRpcResult> TerminalEnvironment(JsonElement args, CancellationToken cancellationToken) =>
        TerminalAsync(async () => {
            var request = args.Deserialize(DshJsonContext.Default.DshTerminalAgentArgs);
            var sessionId = RequireSession(request?.AgentId, "terminal/environment");
            return JsonSerializer.SerializeToElement(
                await _services.Terminals.EnvironmentAsync(sessionId, cancellationToken),
                DshJsonContext.Default.DshTerminalEnvironmentResult);
        });

    /// <summary>terminal/shells：已安装 shell 清单（默认在最前）</summary>
    public DshRpcResult TerminalShells(JsonElement args) =>
        TerminalSync(() => {
            var request = args.Deserialize(DshJsonContext.Default.DshTerminalAgentArgs);
            RequireSession(request?.AgentId, "terminal/shells");
            return JsonSerializer.SerializeToElement(
                _services.Terminals.Shells().ToArray(), DshJsonContext.Default.DshTerminalShellProfileArray);
        });

    /// <summary>terminal/list：该会话保留的终端</summary>
    public DshRpcResult TerminalList(JsonElement args) =>
        TerminalSync(() => {
            var request = args.Deserialize(DshJsonContext.Default.DshTerminalListArgs);
            var sessionId = RequireSession(request?.SessionId, "terminal/list");
            return JsonSerializer.SerializeToElement(
                _services.Terminals.List(sessionId).ToArray(), DshJsonContext.Default.DshTerminalInfoArray);
        });

    /// <summary>terminal/create：创建或幂等返回终端</summary>
    public Task<DshRpcResult> TerminalCreate(JsonElement args, CancellationToken cancellationToken) =>
        TerminalAsync(async () => {
            var create = args.Deserialize(DshJsonContext.Default.DshTerminalCreateArgs);
            var sessionId = RequireSession(create?.AgentId, "terminal/create");
            var request = create?.Request;
            if (request is null || string.IsNullOrWhiteSpace(request.Id)) {
                throw new DshTerminalException("terminal/rejected",
                    "terminal/create 缺少 request.id（前端生成的终端标识）；请刷新页面重新打开终端面板");
            }
            return JsonSerializer.SerializeToElement(
                await _services.Terminals.CreateAsync(sessionId, request, cancellationToken),
                DshJsonContext.Default.DshTerminalInfo);
        });

    /// <summary>terminal/write：写入原始输入（仅当前 attachment）</summary>
    public DshRpcResult TerminalWrite(JsonElement args) =>
        TerminalSync(() => {
            var request = args.Deserialize(DshJsonContext.Default.DshTerminalWriteArgs);
            var sessionId = RequireSession(request?.AgentId, "terminal/write");
            var terminalId = RequireTerminalId(request?.Id, "terminal/write");
            var attachmentId = RequireAttachment(request?.AttachmentId, "terminal/write");
            _services.Terminals.Write(sessionId, terminalId, attachmentId, request?.Data ?? "");
            return JsonSerializer.SerializeToElement<object?>(null, DshJsonContext.Default.Object);
        });

    /// <summary>terminal/resize：调整 PTY 尺寸（仅当前 attachment）</summary>
    public DshRpcResult TerminalResize(JsonElement args) =>
        TerminalSync(() => {
            var request = args.Deserialize(DshJsonContext.Default.DshTerminalResizeArgs);
            var sessionId = RequireSession(request?.AgentId, "terminal/resize");
            var terminalId = RequireTerminalId(request?.Id, "terminal/resize");
            var attachmentId = RequireAttachment(request?.AttachmentId, "terminal/resize");
            _services.Terminals.Resize(sessionId, terminalId, attachmentId, request?.Cols ?? 0, request?.Rows ?? 0);
            return JsonSerializer.SerializeToElement<object?>(null, DshJsonContext.Default.Object);
        });

    /// <summary>terminal/rename：改显示标题</summary>
    public DshRpcResult TerminalRename(JsonElement args) =>
        TerminalSync(() => {
            var request = args.Deserialize(DshJsonContext.Default.DshTerminalIdArgs);
            var sessionId = RequireSession(request?.AgentId, "terminal/rename");
            var terminalId = RequireTerminalId(request?.Id, "terminal/rename");
            _services.Terminals.Rename(sessionId, terminalId, request?.Title ?? "");
            return JsonSerializer.SerializeToElement<object?>(null, DshJsonContext.Default.Object);
        });

    /// <summary>terminal/close：终止进程并移除终端（幂等）</summary>
    public Task<DshRpcResult> TerminalClose(JsonElement args, CancellationToken cancellationToken) =>
        TerminalAsync(async () => {
            var request = args.Deserialize(DshJsonContext.Default.DshTerminalIdArgs);
            var sessionId = RequireSession(request?.AgentId, "terminal/close");
            var terminalId = RequireTerminalId(request?.Id, "terminal/close");
            await _services.Terminals.CloseAsync(sessionId, terminalId).ConfigureAwait(false);
            return JsonSerializer.SerializeToElement<object?>(null, DshJsonContext.Default.Object);
        });

    /// <summary>终端处理器包装：把服务层异常映射成稳定错误码（单 try-catch）</summary>
    private async Task<DshRpcResult> TerminalAsync(Func<Task<JsonElement>> action) {
        try {
            return DshRpcResults.Ok(await action());
        } catch (DshTerminalException ex) {
            return DshRpcResults.Fail(ex.Code, ex.Message);
        } catch (PlatformNotSupportedException ex) {
            return DshRpcResults.Fail("terminal/unavailable", ex.Message);
        } catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException) {
            GuiDiag.Log($"[DSH-TERMINAL] {ex.GetType().Name}: {ex.Message}");
            return DshRpcResults.Fail("terminal/unavailable", $"终端操作失败：{ex.Message}；请关闭该终端后重新打开");
        }
    }

    /// <summary>同步终端处理器包装</summary>
    private DshRpcResult TerminalSync(Func<JsonElement> action) => TerminalAsync(() => Task.FromResult(action())).GetAwaiter().GetResult();  // style-allow: sync-block — RPC 同步分发契约: 终端同步入口等待串行执行

    /// <summary>校验会话 ID（缺失 → 引导错误）</summary>
    private static string RequireSession(string? sessionId, string method) =>
        string.IsNullOrWhiteSpace(sessionId)
            ? throw new DshTerminalException("terminal/rejected", $"{method} 缺少 agentId/sessionId；请先选择一个会话再使用终端")
            : sessionId;

    /// <summary>校验终端 ID（返回非空值）</summary>
    private static string RequireTerminalId(string? id, string method) {
        if (string.IsNullOrWhiteSpace(id)) {
            throw new DshTerminalException("terminal/rejected", $"{method} 缺少 id（终端标识）；请刷新终端列表后重试");
        }
        return id;
    }

    /// <summary>校验 attachment ID（返回非空值）</summary>
    private static string RequireAttachment(AttachmentId? attachmentId, string method) {
        if (attachmentId is null || attachmentId.Value.IsEmpty) {
            throw new DshTerminalException("terminal/rejected", $"{method} 缺少 attachmentId；请重新打开终端面板以建立可写连接");
        }
        return attachmentId.Value.Value;
    }

    /// <summary>把收到的 args 原样摘出（截断），供拒绝提示里指认到底传了什么</summary>
    private static string Describe(JsonElement args) {
        if (args.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) {
            return "(空)";
        }
        var raw = args.GetRawText();
        return raw.Length <= 200 ? raw : raw[..200] + "…";
    }
}