namespace JoinCode.Gui.WebHost;

/// <summary>
/// workspace / workspaceFiles / fileUploads 相关的一元 RPC 处理器。
/// <para>从 <see cref="DshRpcDispatcher"/> 拆出的独立职责，Dispatcher 只保留路由表与构造。</para>
/// </summary>
internal sealed class DshWorkspaceRpcHandlers {
    private readonly DshHostServices _services;

    /// <summary>构造工作区处理器。</summary>
    public DshWorkspaceRpcHandlers(DshHostServices services) {
        _services = services;
    }

    /// <summary>workspace/create：收养一个已存在目录（重复调用返回同一工作区）</summary>
    public async Task<DshRpcResult> WorkspaceCreate(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshWorkspacePathArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.Path)) {
            return DshRpcResults.Fail("workspace/rejected", $"workspace/create 缺少 path 参数（需要已存在的绝对目录路径）；收到 args={Describe(args)}");
        }
        if (!_services.Workspaces.DirectoryExists(request.Path)) {
            return DshRpcResults.Fail("workspace/rejected", $"workspace/create 路径不存在或不是目录：{request.Path}");
        }
        var (workspace, created) = await _services.Workspaces.CreateAsync(request.Path, cancellationToken);
        return Ok(new DshWorkspaceCreateResult { Workspace = workspace, Created = created });
    }

    /// <summary>workspace/rename：改显示名</summary>
    public async Task<DshRpcResult> WorkspaceRename(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshWorkspaceRenameArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.WorkspaceId)) {
            return DshRpcResults.Fail("workspace/rejected", "workspace/rename 缺少 workspaceId");
        }
        if (string.IsNullOrWhiteSpace(request.Title)) {
            return DshRpcResults.Fail("workspace/rejected", $"workspace/rename 缺少 title（workspaceId={request.WorkspaceId}）");
        }
        return await _services.Workspaces.RenameAsync(request.WorkspaceId, request.Title, cancellationToken) is { } workspace
            ? Ok(new DshWorkspaceResult { Workspace = workspace })
            : DshRpcResults.Fail("workspace/not-found", $"workspace/rename 找不到工作区：{request.WorkspaceId}");
    }

    /// <summary>workspace/delete：移除工作区行</summary>
    public async Task<DshRpcResult> WorkspaceDelete(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshWorkspaceIdArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.WorkspaceId)) {
            return DshRpcResults.Fail("workspace/rejected", "workspace/delete 缺少 workspaceId");
        }
        return await _services.Workspaces.DeleteAsync(request.WorkspaceId, cancellationToken)
            ? Ok(new DshWorkspaceDeletedResult())
            : DshRpcResults.Fail("workspace/not-found", $"workspace/delete 找不到工作区：{request.WorkspaceId}");
    }

    /// <summary>workspace/insertBefore：调整工作区顺序，返回完整顺序</summary>
    public async Task<DshRpcResult> WorkspaceInsertBefore(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshWorkspaceInsertBeforeArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.WorkspaceId)) {
            return DshRpcResults.Fail("workspace/rejected", "workspace/insertBefore 缺少 workspaceId");
        }
        return await _services.Workspaces.InsertBeforeAsync(request.WorkspaceId, request.BeforeWorkspaceId, cancellationToken) is { } order
            ? Ok(new DshWorkspaceOrderResult { WorkspaceIds = order })
            : DshRpcResults.Fail("workspace/not-found", $"workspace/insertBefore 找不到工作区：{request.WorkspaceId}");
    }

    /// <summary>workspace/insertSessionBefore：调整工作区内会话顺序</summary>
    public async Task<DshRpcResult> WorkspaceInsertSessionBefore(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshWorkspaceInsertSessionBeforeArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.WorkspaceId) || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("workspace/rejected", "workspace/insertSessionBefore 缺少 workspaceId 或 sessionId");
        }
        return await _services.Workspaces.InsertSessionBeforeAsync(request.WorkspaceId, request.SessionId, request.BeforeSessionId, cancellationToken) is { } workspace
            ? Ok(new DshWorkspaceResult { Workspace = workspace })
            : DshRpcResults.Fail("workspace/not-found", $"workspace/insertSessionBefore 找不到工作区：{request.WorkspaceId}");
    }

    /// <summary>workspace/archiveSession：归档会话，返回完整归档集合</summary>
    public async Task<DshRpcResult> WorkspaceArchiveSession(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionIdArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("workspace/rejected", "workspace/archiveSession 缺少 sessionId");
        }
        return Ok(new DshArchivedResult { ArchivedSessionIds = await _services.Workspaces.ArchiveAsync(request.SessionId, cancellationToken) });
    }

    /// <summary>workspace/unarchiveSession：取消归档，返回完整归档集合</summary>
    public async Task<DshRpcResult> WorkspaceUnarchiveSession(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionIdArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("workspace/rejected", "workspace/unarchiveSession 缺少 sessionId");
        }
        return Ok(new DshArchivedResult { ArchivedSessionIds = await _services.Workspaces.UnarchiveAsync(request.SessionId, cancellationToken) });
    }

    /// <summary>workspace/pinSession：置顶会话，返回完整置顶集合</summary>
    public async Task<DshRpcResult> WorkspacePinSession(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionIdArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("workspace/rejected", "workspace/pinSession 缺少 sessionId");
        }
        return Ok(new DshPinnedResult { PinnedSessionIds = await _services.Workspaces.PinAsync(request.SessionId, cancellationToken) });
    }

    /// <summary>workspace/unpinSession：取消置顶，返回完整置顶集合</summary>
    public async Task<DshRpcResult> WorkspaceUnpinSession(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionIdArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("workspace/rejected", "workspace/unpinSession 缺少 sessionId");
        }
        return Ok(new DshPinnedResult { PinnedSessionIds = await _services.Workspaces.UnpinAsync(request.SessionId, cancellationToken) });
    }

    /// <summary>workspaceFiles 四方法共用参数解析（失败返回稳定引导错误）</summary>
    private DshRpcResult? ParseWorkspaceFilesArgs(JsonElement args, out string sessionId, out string path) {
        var request = args.Deserialize(DshJsonContext.Default.DshWorkspaceFilesArgs);
        sessionId = request?.WorkspaceFileScopeId ?? "";
        path = request?.Path ?? "";
        if (string.IsNullOrWhiteSpace(sessionId)) {
            return DshRpcResults.Fail("workspaceFiles/rejected",
                $"workspaceFiles 方法需要 workspaceFileScopeId（会话 ID）与 path；收到 args={Describe(args)}");
        }
        return null;
    }

    /// <summary>workspaceFiles/list：目录条目（目录在前按名排序）</summary>
    public async Task<DshRpcResult> WorkspaceFilesList(JsonElement args, CancellationToken cancellationToken) {
        var error = ParseWorkspaceFilesArgs(args, out var sessionId, out var path);
        if (error is not null) {
            return error;
        }
        return await _services.WorkspaceFiles.ListAsync(sessionId, path, cancellationToken);
    }

    /// <summary>workspaceFiles/read：读文本（全量 + 行数 + eof）</summary>
    public async Task<DshRpcResult> WorkspaceFilesRead(JsonElement args, CancellationToken cancellationToken) {
        var error = ParseWorkspaceFilesArgs(args, out var sessionId, out var path);
        if (error is not null) {
            return error;
        }
        return await _services.WorkspaceFiles.ReadAsync(sessionId, path, cancellationToken);
    }

    /// <summary>workspaceFiles/readBytes：读字节（base64）</summary>
    public async Task<DshRpcResult> WorkspaceFilesReadBytes(JsonElement args, CancellationToken cancellationToken) {
        var error = ParseWorkspaceFilesArgs(args, out var sessionId, out var path);
        if (error is not null) {
            return error;
        }
        return await _services.WorkspaceFiles.ReadBytesAsync(sessionId, path, cancellationToken);
    }

    /// <summary>workspaceFiles/stat：文件元数据（绝对路径 + version）</summary>
    public async Task<DshRpcResult> WorkspaceFilesStat(JsonElement args, CancellationToken cancellationToken) {
        var error = ParseWorkspaceFilesArgs(args, out var sessionId, out var path);
        if (error is not null) {
            return error;
        }
        return await _services.WorkspaceFiles.StatAsync(sessionId, path, cancellationToken);
    }

    /// <summary>fileUploads/upload：base64 附件 → 魔数校验 → receipt 落盘（TASK058 P2-B2）</summary>
    public async Task<DshRpcResult> FileUploadsUpload(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshFileUploadsUploadArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.AgentId) || request.Request is null
            || string.IsNullOrEmpty(request.Request.Data)) {
            return DshRpcResults.Fail("fileUploads/rejected",
                $"fileUploads/upload 需要 {{agentId, request:{{data, name?}}}}；收到 args={Describe(args)}");
        }
        return await _services.Attachments.UploadAsync(request.AgentId, request.Request.Data, request.Request.Name, cancellationToken);
    }

    private static DshRpcResult Ok(DshWorkspaceCreateResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshWorkspaceCreateResult));

    private static DshRpcResult Ok(DshWorkspaceResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshWorkspaceResult));

    private static DshRpcResult Ok(DshWorkspaceOrderResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshWorkspaceOrderResult));

    private static DshRpcResult Ok(DshWorkspaceDeletedResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshWorkspaceDeletedResult));

    private static DshRpcResult Ok(DshArchivedResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshArchivedResult));

    private static DshRpcResult Ok(DshPinnedResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshPinnedResult));

    /// <summary>把收到的 args 原样摘出（截断），供拒绝提示里指认到底传了什么</summary>
    private static string Describe(JsonElement args) {
        if (args.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) {
            return "(空)";
        }
        var raw = args.GetRawText();
        return raw.Length <= 200 ? raw : raw[..200] + "…";
    }
}