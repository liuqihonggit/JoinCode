namespace JoinCode.Gui.WebHost;

/// <summary>
/// DSH 一元 RPC 分发（ADR 0143）。启动期方法返回前端所需骨架数据，workspace/* 与 settings/* 已接宿主真实状态；
/// 未实现的方法显式失败（fail-closed + 引导），便于定位与逐方法替换为自有引擎数据。
/// </summary>
internal sealed partial class DshRpcDispatcher {
    /// <summary>一元处理器签名（同步方法用 <see cref="Sync"/> 适配）</summary>
    private delegate Task<DshRpcResult> Handler(JsonElement args, CancellationToken cancellationToken);

    private readonly DshHostServices _services;

    /// <summary>一轮对话执行器（session/prompt）</summary>
    private readonly DshTurnRunner _turns;
    private readonly DshDirectoryRpcHandlers _directory;
    private readonly DshFeedbackRpcHandlers _feedback;
    private readonly DshWorkspaceRpcHandlers _workspace;
    private readonly DshSettingsRpcHandlers _settings;
    private readonly DshGoalRpcHandlers _goals;
    private readonly DshTerminalRpcHandlers _terminal;
    private readonly DshAgentRpcHandlers _agent;
    private readonly DshSessionRpcHandlers _session;
    private readonly DshCommandRpcHandlers _command;
    private readonly DshPlatformRpcHandlers _platform;
    private readonly DshVendorRpcHandlers _vendor;
    private readonly DshConfigRpcHandlers _config;

    /// <summary>会话列表一次返回的最大条数（前端空 cursor 即从头拉取）</summary>
    private static readonly int SessionListLimit = DshSessionStore.MaxSessions; // 复用 NativeGui.DshSessionStore.MaxSessions（YAML 参数）

    /// <summary>Office→PDF 的 generation 令牌（本地宿主没有转换服务，仅给前端一个稳定字符串）</summary>
    private const string OfficePdfGeneration = "local-host-no-office-conversion";

    /// <summary>分发表：方法名 → 处理器（命名函数，便于替换与检索）</summary>
    private readonly FrozenDictionary<string, Handler> _routes;

    /// <summary>构造分发器</summary>
    /// <param name="services">宿主服务容器</param>
    internal DshRpcDispatcher(DshHostServices services) {
        _services = services;
        _turns = new DshTurnRunner(services);
        _session = new DshSessionRpcHandlers(services, _turns);
        _command = new DshCommandRpcHandlers(services);
        _platform = new DshPlatformRpcHandlers(services);
        _vendor = new DshVendorRpcHandlers(services);
        _config = new DshConfigRpcHandlers(services);
        _directory = new DshDirectoryRpcHandlers(services);
        _feedback = new DshFeedbackRpcHandlers(services);
        _workspace = new DshWorkspaceRpcHandlers(services);
        _settings = new DshSettingsRpcHandlers(services);
        _goals = new DshGoalRpcHandlers(services);
        _terminal = new DshTerminalRpcHandlers(services);
        _agent = new DshAgentRpcHandlers(services);
        _routes = BuildRoutes();
    }

    /// <summary>分发一次一元调用；未知方法返回稳定错误码（前端日志可见）</summary>
    internal Task<DshRpcResult> HandleAsync(string method, JsonElement args, CancellationToken cancellationToken = default) =>
        _routes.TryGetValue(method, out var handler)
            ? handler(args, cancellationToken)
            : Task.FromResult(Unrouted(method));

    /// <summary>未注册方法：account/* 给部署级引导，其余给路由表引导</summary>
    private static DshRpcResult Unrouted(string method) =>
        method.StartsWith("account/", StringComparison.Ordinal)
            ? Fail("account/unsupported",
                $"本部署不接入 DeepSeek 平台账号（{method}）；模型鉴权请在 设置→模型 中为供应商保存 API Key，账号登录仅 DSH 桌面客户端提供")
            : Fail("unimplemented", $"宿主尚未实现方法 {method}；请在 DshRpcDispatcher 的路由表注册处理器");

    /// <summary>把同步处理器适配为异步签名</summary>
    private static Handler Sync(Func<JsonElement, DshRpcResult> handler) => (args, _) => Task.FromResult(handler(args));

    /// <summary>会话队列快照透传（updateQueue 响应与测试消费；internal 接缝）</summary>
    internal IReadOnlyList<DshTurnRunner.QueueItem> ListQueue(string sessionId) => _turns.ListQueue(sessionId);

    private static DshRpcResult OkBool(bool value) => Success(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.Boolean));





























    /// <summary>插件管理写路径拒绝：说明本部署没有 profile + 下一步去哪管理</summary>
    private static DshRpcResult PluginManagementRejected(string method) =>
        Fail("plugin-manager/rejected",
            $"宿主未启用插件管理，无法执行 pluginManager/{method}；pluginInventory/list 已返回 managementAvailable=false（本部署没有插件 profile），请改用可执行文件自带的插件清单，或在 DSH 桌面客户端的插件页管理");

    /// <summary>Cordis 面板动作结果：没有动态插件运行时，按严格 schema 回 plugin-missing</summary>
    private static DshCordisPanelActionResult CordisPluginMissing(string action) => new() {
        Ok = false,
        Reason = "plugin-missing",
        Message = $"本地宿主没有 Cordis 动态插件运行时（inventory 为空），无法{action}该插件；如需动态插件请在 DSH 宿主面板中操作",
    };

    /// <summary>Office→PDF 不可用引导：解释为什么 + 可行替代预览方式</summary>
    private static DshRpcResult OfficePdfUnavailable() =>
        Fail("gateway/service-unavailable",
            "本地宿主未接入 Office→PDF 转换服务，docx/pptx 无法转成 PDF 预览；请先用 WPS/LibreOffice 另存为 PDF 后预览，xlsx/csv 可直接用表格预览（不依赖该服务）");

    private static DshRpcResult OkEmptyArray() => Success(JsonSerializer.SerializeToElement(Array.Empty<JsonElement>(), DshJsonContext.Default.JsonElementArray));

    private static DshRpcResult OkNull() => Success(JsonSerializer.SerializeToElement<object?>(null, DshJsonContext.Default.Object));

    /// <summary>成功但无返回值（DSH 的 undefined：wire 上省略 value 键，区别于显式 null 值）</summary>
    private static DshRpcResult OkUndefined() => new() { Ok = true };

    private static DshRpcResult Success(JsonElement value) => DshRpcResults.Ok(value);

    private static DshRpcResult Fail(string code, string message) => DshRpcResults.Fail(code, message);

    /// <summary>把收到的 args 原样摘出（截断），供拒绝提示里指认到底传了什么</summary>
    private static string Describe(JsonElement args) {
        if (args.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) {
            return "(空)";
        }
        var raw = args.GetRawText();
        return raw.Length <= 200 ? raw : raw[..200] + "…";
    }
}
