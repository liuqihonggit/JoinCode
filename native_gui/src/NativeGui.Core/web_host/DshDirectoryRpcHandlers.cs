namespace JoinCode.Gui.WebHost;

/// <summary>
/// directoryPicker / fileReferences / 路径能力相关的一元 RPC 处理器。
/// <para>从 <see cref="DshRpcDispatcher"/> 拆出的独立职责，Dispatcher 只保留路由表与构造。</para>
/// </summary>
internal sealed class DshDirectoryRpcHandlers {
    private readonly DshHostServices _services;

    /// <summary>构造目录与文件引用处理器。</summary>
    public DshDirectoryRpcHandlers(DshHostServices services) {
        _services = services;
    }

    /// <summary>directoryPicker/pick：原生目录选择（返回 null 表示用户取消）</summary>
    public static async Task<DshRpcResult> Pick(JsonElement args, CancellationToken cancellationToken) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(
            await DshDirectoryPicker.PickAsync(cancellationToken),
            DshJsonContext.Default.String));

    /// <summary>directoryPicker/list：浏览宿主目录（path 省略时从主目录开始）</summary>
    public DshRpcResult DirectoryPickerList(JsonElement args) {
        var request = args.ValueKind == JsonValueKind.Object
            ? args.Deserialize(DshJsonContext.Default.DshDirectoryListArgs)
            : null;
        try {
            return DshRpcResults.Ok(JsonSerializer.SerializeToElement(
                _services.DirectoryBrowser.List(request?.Path),
                DshJsonContext.Default.DshDirectoryListing));
        } catch (DshDirectoryBrowserException ex) {
            return DshRpcResults.Fail(ex.Code, ex.Message);
        }
    }

    /// <summary>directoryPicker/createDirectory：在父目录下创建单段子目录</summary>
    public DshRpcResult DirectoryPickerCreateDirectory(JsonElement args) {
        var request = args.ValueKind == JsonValueKind.Object
            ? args.Deserialize(DshJsonContext.Default.DshDirectoryCreateArgs)
            : null;
        if (request is null) {
            return DshRpcResults.Fail("directory-create-failed",
                $"directoryPicker/createDirectory 需要 {{path, name}} 参数（平铺字段）；收到 args={Describe(args)}。");
        }
        try {
            return DshRpcResults.Ok(JsonSerializer.SerializeToElement(
                _services.DirectoryBrowser.CreateDirectory(request.Path, request.Name),
                DshJsonContext.Default.String));
        } catch (DshDirectoryBrowserException ex) {
            return DshRpcResults.Fail(ex.Code, ex.Message);
        }
    }

    /// <summary>fileReferences/list：会话工作目录内的 @ 引用候选（裸词模糊排序，最多 20 条）</summary>
    public async Task<DshRpcResult> FileReferencesList(JsonElement args, CancellationToken cancellationToken) {
        var request = args.ValueKind == JsonValueKind.Object
            ? args.Deserialize(DshJsonContext.Default.DshFileReferencesListArgs)
            : null;
        if (request is null || string.IsNullOrWhiteSpace(request.AgentId)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"fileReferences/list 需要 agentId（会话 ID）与 query 字符串；收到 args={Describe(args)}。query 为空表示列出工作目录根。");
        }
        try {
            var items = await _services.FileReferences.ListAsync(request.AgentId, request.Query ?? "", cancellationToken).ConfigureAwait(false);
            return DshRpcResults.Ok(JsonSerializer.SerializeToElement(items.ToList(), DshJsonContext.Default.ListDshFileReferenceItem));
        } catch (DshFileReferenceException ex) {
            return DshRpcResults.Fail(ex.Code, ex.Message);
        }
    }

    /// <summary>session/canOpenWorkspacePath：宿主是否具备桌面文件管理器打开能力</summary>
    public static DshRpcResult CanOpenWorkspacePath(JsonElement args) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(DshWorkspacePathService.IsSupported, DshJsonContext.Default.Boolean));

    /// <summary>session/initializeDefaultModel：宿主使用本地供应商，没有账号默认模型可写，幂等无操作</summary>
    public static DshRpcResult InitializeDefaultModel(JsonElement args) {
        GuiDiag.Log("[DSH-WEB] initializeDefaultModel: 本地供应商由 settings 决定，无需初始化账号默认模型");
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement<object?>(null, DshJsonContext.Default.Object));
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