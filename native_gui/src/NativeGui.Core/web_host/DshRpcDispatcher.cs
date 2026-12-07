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

    /// <summary>会话列表一次返回的最大条数（前端空 cursor 即从头拉取）</summary>
    private const int SessionListLimit = DshSessionStore.MaxSessions;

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

    /// <summary>llm/listProviders：模型目录分组投影（与 session/modelCatalog 同源，TASK058 B2）</summary>
    private DshRpcResult LlmListProviders(JsonElement args) => Ok(_services.Models.Current.Groups
        .Select(group => new DshProviderInfo { Id = group.Id, Name = group.Name })
        .ToList());

    /// <summary>会话队列快照透传（updateQueue 响应与测试消费；internal 接缝）</summary>
    internal IReadOnlyList<DshTurnRunner.QueueItem> ListQueue(string sessionId) => _turns.ListQueue(sessionId);

    /// <summary>commands/list：引擎斜杠命令目录投影（TASK058 B5 — 引擎 [ChatCommand] 特性为唯一数据源）</summary>
    private DshRpcResult CommandsList(JsonElement args) => Ok(
        (_services.Engine?.GetAvailableSlashCommands() ?? [])
        .Select(DshCommandsProjection.Project)
        .ToList());

    /// <summary>
    /// commands/execute：执行斜杠命令（TASK058 B5）。委托引擎 SlashCommandRunner（与 CLI/TUI 同一链路）；
    /// v1 不支持附件参数。成功与未知命令都带输出文本（前端即时反馈渲染）。
    /// <c>/plan on|off|status</c> 由宿主拦截：对齐 Claude Code 的计划模式语义，映射到引擎
    /// <see cref="PermissionMode.Plan"/> 并同步 plan/permissions 投影（TASK066 C7）。
    /// </summary>
    private async Task<DshRpcResult> CommandsExecute(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshCommandsExecuteArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.AgentId) || string.IsNullOrWhiteSpace(request.Line)) {
            return Fail("commands/rejected", $"commands/execute 需要 {{agentId, line}}；收到 args={Describe(args)}（附件参数暂不支持）");
        }
        if (_services.Engine is not { } engine) {
            return Fail("commands/not-ready", "引擎仍在组装中，稍后重试；若长时间未就绪查看 dumps/startup_timing.log");
        }
        if (TryParsePlanCommand(request.Line, out var planAction)) {
            return await ExecutePlanCommandAsync(planAction, request.AgentId, engine, cancellationToken);
        }
        var output = await engine.ExecuteSlashCommandAsync(request.Line, cancellationToken);
        return Ok(new DshCommandsExecuteResult {
            CommandId = request.Line.Split(' ', 2)[0].TrimStart('/'),
            Result = new DshCommandOutcome { Kind = "success", Text = output },
        });
    }

    /// <summary>
    /// 解析宿主接管的 <c>/plan</c> 动作：裸命令或 on/enter 开启，off/exit 关闭，status 查询。
    /// 其它子参数返回 false，交还引擎 <c>PlanCommand</c>（保留 TUI 自己的计划任务能力）。
    /// </summary>
    /// <param name="line">前端命令行</param>
    /// <param name="action">on / off / status</param>
    private static bool TryParsePlanCommand(string line, out string action) {
        action = "";
        var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !string.Equals(parts[0], "/plan", StringComparison.OrdinalIgnoreCase)) {
            return false;
        }
        if (parts.Length == 1) {
            action = "on";
            return true;
        }
        action = parts[1].ToLowerInvariant() switch {
            "on" or "enter" => "on",
            "off" or "exit" => "off",
            "status" => "status",
            _ => "",
        };
        return action.Length > 0;
    }

    /// <summary>执行宿主接管的一步 <c>/plan</c> 动作（引擎权限模式是应用级状态，作用于全部会话）</summary>
    private async Task<DshRpcResult> ExecutePlanCommandAsync(
        string action,
        string sessionId,
        Hosting.IJccChatSession engine,
        CancellationToken cancellationToken) {
        if (string.Equals(action, "status", StringComparison.Ordinal)) {
            var current = await engine.GetCurrentPermissionModeAsync(cancellationToken);
            var planOn = current is PermissionMode.Plan;
            return Ok(new DshCommandsExecuteResult {
                CommandId = "plan",
                Result = new DshCommandOutcome {
                    Kind = "success",
                    Text = $"计划模式：{(planOn ? "已开启" : "已关闭")}（当前权限预设 {current.ToValue()}）",
                },
            });
        }
        var preset = action == "on" ? PermissionMode.Plan.ToValue() : PermissionMode.Auto.ToValue();
        var (ok, message) = await _services.ApplyPermissionPresetAsync(preset, cancellationToken);
        if (!ok) {
            return Fail("commands/rejected", message);
        }
        return Ok(new DshCommandsExecuteResult {
            CommandId = "plan",
            Result = new DshCommandOutcome {
                Kind = "success",
                Text = action == "on"
                    ? $"计划模式已开启（会话 {sessionId}）：只读分析并给出计划，执行前需退出（/plan off）"
                    : $"计划模式已关闭（会话 {sessionId}，权限预设 {preset}）",
            },
        });
    }

    /// <summary>
    /// credentials/describe：按引用名批量回状态 — 环境变量优先，其次共享 auth.json；
    /// 可写标记只对当前可路由供应商为真（模型页据此决定显示编辑/删除）。
    /// </summary>
    private async Task<DshRpcResult> CredentialsDescribe(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshCredentialsDescribeArgs);
        if (request is null || request.Refs.Count == 0) {
            return Fail("credentials/rejected",
                $"credentials/describe 需要 refs（凭据引用名数组，元素如 DEEPSEEK_API_KEY）；收到 args={Describe(args)}");
        }
        return Ok(await _services.Credentials.DescribeAsync(request.Refs, cancellationToken));
    }

    /// <summary>credentials/set：写入供应商密钥（只接受当前供应商路由的引用，未知引用给出可写清单）</summary>
    private async Task<DshRpcResult> CredentialsSet(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshCredentialsSetArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.Ref)) {
            return Fail("credentials/rejected",
                $"credentials/set 需要 ref（凭据引用名，如 DEEPSEEK_API_KEY）与 value（明文密钥）；收到 args={Describe(args)}");
        }
        var (ok, message) = await _services.Credentials.SetAsync(request.Ref, request.Value, cancellationToken);
        return ok ? OkUndefined() : Fail("credentials/rejected", message);
    }

    /// <summary>credentials/unset：移除共享 auth.json 中的密钥（环境变量来源诚实拒绝并指明变量名）</summary>
    private async Task<DshRpcResult> CredentialsUnset(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshCredentialsUnsetArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.Ref)) {
            return Fail("credentials/rejected",
                $"credentials/unset 需要 ref（凭据引用名，如 DEEPSEEK_API_KEY）；收到 args={Describe(args)}");
        }
        var (ok, message) = await _services.Credentials.UnsetAsync(request.Ref, cancellationToken);
        return ok ? OkUndefined() : Fail("credentials/rejected", message);
    }

    /// <summary>llm/discoverModels：按供应商协议拉模型清单（密钥优先用请求体，其次复用已存凭据）</summary>
    private async Task<DshRpcResult> LlmDiscoverModels(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshDiscoverModelsArgs);
        if (request is null) {
            return Fail("llm/discoverModels-rejected",
                $"llm/discoverModels 需要 {{settingsNs, request:{{\"baseURL\",\"api\",\"apiKey\",\"provider\"}}}}；收到 args={Describe(args)}");
        }
        return await _services.Discovery.DiscoverAsync(request.Request, cancellationToken);
    }

    /// <summary>
    /// sessionReferenceResolver/candidates：@ 菜单里的会话候选 — 排除发起会话自身，
    /// 查询词匹配标题/会话 ID/工作目录，同工作区优先。会话不存在时返回 context-not-found（前端按空列表降级）。
    /// </summary>
    private async Task<DshRpcResult> SessionReferenceCandidates(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshSessionReferenceCandidatesArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.AgentId)) {
            return Fail("sessionReferenceResolver/rejected",
                $"sessionReferenceResolver/candidates 需要 agentId（发起补全的会话）与 query（@ 后已输入的文本，可为空串）；收到 args={Describe(args)}");
        }
        if (!await _services.Sessions.ExistsAsync(request.AgentId, cancellationToken)) {
            return Fail("gateway/context-not-found",
                $"会话 {request.AgentId} 不存在（或引擎会话存储尚未就绪），无法解析 @ 会话引用；请先打开一个已存在的会话再输入 @");
        }
        return Ok(await _services.Sessions.ReferenceCandidatesAsync(request.AgentId, request.Query, cancellationToken));
    }

    /// <summary>
    /// $events/result：前端对 waterfall 帧的回帖（approval 决策等）。
    /// 载荷 {clientId, eventId, outcome}；结算结果对前端不可见（回帖 RPC 只需 ok），
    /// 未知 eventId / clientId 不符幂等返回 ok（bridge 内部记录）。
    /// </summary>
    private async Task<DshRpcResult> EventsResult(JsonElement args, CancellationToken cancellationToken) {
        var body = args.Deserialize(DshJsonContext.Default.DshEventsResultArgs);
        if (body is null || string.IsNullOrEmpty(body.EventId) || body.Outcome is null) {
            return Fail("events/result-rejected", $"$events/result 需要 {{clientId, eventId, outcome}} 三字段；收到 args={Describe(args)}");
        }
        await _services.Approvals.SettleAsync(body.ClientId, body.EventId, body.Outcome);
        await _services.Questions.SettleAsync(body.ClientId, body.EventId, body.Outcome);
        return Ok(new DshEventsResultValue());
    }

    /// <summary>
    /// userQuestions/answer：DSH 的「continued（计时等待）问题」续答入口。
    /// 宿主 ask_user_question 是阻塞式调用，答案随 <c>$events/result</c> 直接回给引擎，
    /// 不存在可续答的 continued 队列，因此诚实返回 false（该问题已不可续答）。
    /// 参数缺失时给出三字段引导，避免前端拿着空载荷反复重试。
    /// </summary>
    private static DshRpcResult UserQuestionsAnswer(JsonElement args) {
        var body = args.Deserialize(DshJsonContext.Default.DshUserQuestionsAnswerArgs);
        if (body is null || string.IsNullOrEmpty(body.CallId) || body.Answer is null) {
            return Fail("userQuestions/answer-rejected",
                $"userQuestions/answer 需要 {{agentId, callId, answer}} 三字段（answer={{answers:[{{id,selected,custom?}}]}}）；收到 args={Describe(args)}");
        }
        GuiDiag.Log($"[DSH-QUESTION] answer rpc ignored agent={body.AgentId} callId={body.CallId}: host questions settle via $events/result");
        return OkBool(false);
    }

    /// <summary>待确认收件箱列表 — 引擎未就绪时返回 available=false 与引导文案。</summary>
    private DshRpcResult PendingConfirmationsList(JsonElement args) => Ok(_services.PendingConfirmations.List());

    /// <summary>结算单条待确认票据；ID/决策缺失时给出字段引导。</summary>
    private DshRpcResult PendingConfirmationsResolve(JsonElement args) {
        var request = args.Deserialize(DshJsonContext.Default.DshPendingConfirmationResolveArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.Id) || string.IsNullOrWhiteSpace(request.Decision)) {
            return Fail("pendingConfirmations/rejected",
                $"pendingConfirmations/resolve 需要 {{id, decision}}（decision=approve|deny）；收到 args={Describe(args)}");
        }
        return Ok(_services.PendingConfirmations.Resolve(request.Id, request.Decision));
    }

    /// <summary>批量结算全部待确认票据；决策缺失时给出字段引导。</summary>
    private DshRpcResult PendingConfirmationsResolveAll(JsonElement args) {
        var request = args.Deserialize(DshJsonContext.Default.DshPendingConfirmationResolveAllArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.Decision)) {
            return Fail("pendingConfirmations/rejected",
                $"pendingConfirmations/resolveAll 需要 decision（approve|deny）；收到 args={Describe(args)}");
        }
        return Ok(_services.PendingConfirmations.ResolveAll(request.Decision));
    }

    /// <summary>
    /// 权限预设目录 — 引擎 <see cref="PermissionMode"/> 枚举为唯一数据源（TASK058 DTO 统一原则）：
    /// 枚举 [EnumValue] 值即前端词汇（plan/auto/ask/bypass/unattended），默认取引擎当前模式，未就绪回退 auto。
    /// </summary>
    private async Task<DshRpcResult> PermissionPresetsCatalog(JsonElement args, CancellationToken cancellationToken) {
        var current = _services.Engine is { } engine
            ? await engine.GetCurrentPermissionModeAsync(cancellationToken)
            : PermissionMode.Auto;
        var options = Enum.GetValues<PermissionMode>()
            .Select(mode => new DshPresetOption { Value = mode.ToValue(), Name = mode.ToValue() })
            .ToList();
        var currentName = current.ToValue();
        return Ok(new DshPermissionPresetCatalog {
            Options = options,
            DefaultOptions = options,
            DefaultPreset = options.Any(option => option.Value == currentName) ? currentName : PermissionMode.Auto.ToValue(),
        });
    }

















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
