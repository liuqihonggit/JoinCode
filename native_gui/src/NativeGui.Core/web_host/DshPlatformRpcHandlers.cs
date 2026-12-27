namespace JoinCode.Gui.WebHost;

/// <summary>
/// credentials / llm / sessionReferenceResolver / 事件回帖 / 待确认 / 权限预设等相关的一元 RPC 处理器。
/// <para>从 <see cref="DshRpcDispatcher"/> 拆出的独立职责，Dispatcher 只保留路由表与构造。</para>
/// </summary>
internal sealed class DshPlatformRpcHandlers {
    private readonly DshHostServices _services;

    /// <summary>构造平台处理器。</summary>
    public DshPlatformRpcHandlers(DshHostServices services) {
        _services = services;
    }

    /// <summary>
    /// loginGuide/catalog：人性化登录引导目录 — 供应商注册网址、默认接入点、
    /// 手改配置文件路径以及当前凭据状态（与 TUI /login 共用内置预设）。
    /// </summary>
    public async Task<DshRpcResult> LoginGuideCatalog(JsonElement args, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.LoginGuideEnabled) {
            return DshRpcResults.Fail("loginGuide/disabled", "登录引导已关闭（JCC_LOGIN_GUIDE=false）");
        }
        var view = await _services.LoginGuide.DescribeAsync(cancellationToken).ConfigureAwait(false);
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(view, DshJsonContext.Default.DshLoginGuideView));
    }

    /// <summary>loginGuide/openEndpointConfig：打开主配置文件供用户手改接入点（路径固定，不接收前端路径）。</summary>
    public DshRpcResult LoginGuideOpenEndpointConfig(JsonElement args) {
        if (!JccFeatureFlags.LoginGuideEnabled) {
            return DshRpcResults.Fail("loginGuide/disabled", "登录引导已关闭（JCC_LOGIN_GUIDE=false）");
        }
        var (ok, message) = _services.LoginGuide.OpenSettingsFile();
        return ok
            ? DshRpcResults.Ok(JsonSerializer.SerializeToElement(message, DshJsonContext.Default.String))
            : DshRpcResults.Fail("loginGuide/rejected", message);
    }

    /// <summary>llm/listProviders：模型目录分组投影（与 session/modelCatalog 同源，TASK058 B2）</summary>
    public DshRpcResult LlmListProviders(JsonElement args) => DshRpcResults.Ok(
        JsonSerializer.SerializeToElement(
            _services.Models.Current.Groups
                .Select(group => new DshProviderInfo { Id = group.Id, Name = group.Name })
                .ToList(),
            DshJsonContext.Default.ListDshProviderInfo));

    /// <summary>
    /// credentials/describe：按引用名批量回状态 — 环境变量优先，其次共享 auth.json；
    /// 可写标记只对当前可路由供应商为真（模型页据此决定显示编辑/删除）。
    /// </summary>
    public async Task<DshRpcResult> CredentialsDescribe(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshCredentialsDescribeArgs);
        if (request is null || request.Refs.Count == 0) {
            return DshRpcResults.Fail("credentials/rejected",
                $"credentials/describe 需要 refs（凭据引用名数组，元素如 DEEPSEEK_API_KEY）；收到 args={Describe(args)}");
        }
        var states = await _services.Credentials.DescribeAsync(request.Refs, cancellationToken);
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(states, DshJsonContext.Default.DictionaryStringDshCredentialState));
    }

    /// <summary>credentials/set：写入供应商密钥（只接受当前供应商路由的引用，未知引用给出可写清单）</summary>
    public async Task<DshRpcResult> CredentialsSet(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshCredentialsSetArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.Ref)) {
            return DshRpcResults.Fail("credentials/rejected",
                $"credentials/set 需要 ref（凭据引用名，如 DEEPSEEK_API_KEY）与 value（明文密钥）；收到 args={Describe(args)}");
        }
        var (ok, message) = await _services.Credentials.SetAsync(request.Ref, request.Value, cancellationToken);
        return ok ? new DshRpcResult { Ok = true } : DshRpcResults.Fail("credentials/rejected", message);
    }

    /// <summary>credentials/unset：移除共享 auth.json 中的密钥（环境变量来源诚实拒绝并指明变量名）</summary>
    public async Task<DshRpcResult> CredentialsUnset(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshCredentialsUnsetArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.Ref)) {
            return DshRpcResults.Fail("credentials/rejected",
                $"credentials/unset 需要 ref（凭据引用名，如 DEEPSEEK_API_KEY）；收到 args={Describe(args)}");
        }
        var (ok, message) = await _services.Credentials.UnsetAsync(request.Ref, cancellationToken);
        return ok ? new DshRpcResult { Ok = true } : DshRpcResults.Fail("credentials/rejected", message);
    }

    /// <summary>llm/discoverModels：按供应商协议拉模型清单（密钥优先用请求体，其次复用已存凭据）</summary>
    public async Task<DshRpcResult> LlmDiscoverModels(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshDiscoverModelsArgs);
        if (request is null) {
            return DshRpcResults.Fail("llm/discoverModels-rejected",
                $"llm/discoverModels 需要 {{settingsNs, request:{{\"baseURL\",\"api\",\"apiKey\",\"provider\"}}}}；收到 args={Describe(args)}");
        }
        return await _services.Discovery.DiscoverAsync(request.Request, cancellationToken);
    }

    /// <summary>
    /// sessionReferenceResolver/candidates：@ 菜单里的会话候选 — 排除发起会话自身，
    /// 查询词匹配标题/会话 ID/工作目录，同工作区优先。会话不存在时返回 context-not-found（前端按空列表降级）。
    /// </summary>
    public async Task<DshRpcResult> SessionReferenceCandidates(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshSessionReferenceCandidatesArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.AgentId)) {
            return DshRpcResults.Fail("sessionReferenceResolver/rejected",
                $"sessionReferenceResolver/candidates 需要 agentId（发起补全的会话）与 query（@ 后已输入的文本，可为空串）；收到 args={Describe(args)}");
        }
        if (!await _services.Sessions.ExistsAsync(request.AgentId, cancellationToken)) {
            return DshRpcResults.Fail("gateway/context-not-found",
                $"会话 {request.AgentId} 不存在（或引擎会话存储尚未就绪），无法解析 @ 会话引用；请先打开一个已存在的会话再输入 @");
        }
        var candidates = await _services.Sessions.ReferenceCandidatesAsync(SessionId.From(request.AgentId), request.Query, cancellationToken);
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(candidates.ToList(), DshJsonContext.Default.ListDshSessionReferenceCandidate));
    }

    /// <summary>
    /// $events/result：前端对 waterfall 帧的回帖（approval 决策等）。
    /// 载荷 {clientId, eventId, outcome}；结算结果对前端不可见（回帖 RPC 只需 ok），
    /// 未知 eventId / clientId 不符幂等返回 ok（bridge 内部记录）。
    /// </summary>
    public async Task<DshRpcResult> EventsResult(JsonElement args, CancellationToken cancellationToken) {
        var body = args.Deserialize(DshJsonContext.Default.DshEventsResultArgs);
        if (body is null || string.IsNullOrEmpty(body.EventId) || body.Outcome is null) {
            return DshRpcResults.Fail("events/result-rejected", $"$events/result 需要 {{clientId, eventId, outcome}} 三字段；收到 args={Describe(args)}");
        }
        await _services.Approvals.SettleAsync(body.ClientId, body.EventId, body.Outcome);
        await _services.Questions.SettleAsync(body.ClientId, body.EventId, body.Outcome);
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(new DshEventsResultValue(), DshJsonContext.Default.DshEventsResultValue));
    }

    /// <summary>
    /// userQuestions/answer：DSH 的「continued（计时等待）问题」续答入口。
    /// 宿主 ask_user_question 是阻塞式调用，答案随 <c>$events/result</c> 直接回给引擎，
    /// 不存在可续答的 continued 队列，因此诚实返回 false（该问题已不可续答）。
    /// 参数缺失时给出三字段引导，避免前端拿着空载荷反复重试。
    /// </summary>
    public static DshRpcResult UserQuestionsAnswer(JsonElement args) {
        var body = args.Deserialize(DshJsonContext.Default.DshUserQuestionsAnswerArgs);
        if (body is null || string.IsNullOrEmpty(body.CallId) || body.Answer is null) {
            return DshRpcResults.Fail("userQuestions/answer-rejected",
                $"userQuestions/answer 需要 {{agentId, callId, answer}} 三字段（answer={{answers:[{{id,selected,custom?}}]}}）；收到 args={Describe(args)}");
        }
        GuiDiag.Log($"[DSH-QUESTION] answer rpc ignored agent={body.AgentId} callId={body.CallId}: host questions settle via $events/result");
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(false, DshJsonContext.Default.Boolean));
    }

    /// <summary>待确认收件箱列表 — 引擎未就绪时返回 available=false 与引导文案。</summary>
    public DshRpcResult PendingConfirmationsList(JsonElement args) => DshRpcResults.Ok(
        JsonSerializer.SerializeToElement(_services.PendingConfirmations.List(), DshJsonContext.Default.DshPendingConfirmationList));

    /// <summary>结算单条待确认票据；ID/决策缺失时给出字段引导。</summary>
    public DshRpcResult PendingConfirmationsResolve(JsonElement args) {
        var request = args.Deserialize(DshJsonContext.Default.DshPendingConfirmationResolveArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.Id) || string.IsNullOrWhiteSpace(request.Decision)) {
            return DshRpcResults.Fail("pendingConfirmations/rejected",
                $"pendingConfirmations/resolve 需要 {{id, decision}}（decision=approve|deny）；收到 args={Describe(args)}");
        }
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(
            _services.PendingConfirmations.Resolve(request.Id, request.Decision),
            DshJsonContext.Default.DshPendingConfirmationResolveResult));
    }

    /// <summary>批量结算全部待确认票据；决策缺失时给出字段引导。</summary>
    public DshRpcResult PendingConfirmationsResolveAll(JsonElement args) {
        var request = args.Deserialize(DshJsonContext.Default.DshPendingConfirmationResolveAllArgs);
        if (request is null || string.IsNullOrWhiteSpace(request.Decision)) {
            return DshRpcResults.Fail("pendingConfirmations/rejected",
                $"pendingConfirmations/resolveAll 需要 decision（approve|deny）；收到 args={Describe(args)}");
        }
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(
            _services.PendingConfirmations.ResolveAll(request.Decision),
            DshJsonContext.Default.DshPendingConfirmationResolveResult));
    }

    /// <summary>
    /// 权限预设目录 — 引擎 <see cref="PermissionMode"/> 枚举为唯一数据源（TASK058 DTO 统一原则）：
    /// 枚举 [EnumValue] 值即前端词汇（plan/auto/ask/bypass/unattended），默认取引擎当前模式，未就绪回退 auto。
    /// </summary>
    public async Task<DshRpcResult> PermissionPresetsCatalog(JsonElement args, CancellationToken cancellationToken) {
        var current = _services.Engine is { } engine
            ? await engine.GetCurrentPermissionModeAsync(cancellationToken)
            : PermissionMode.Auto;
        var options = Enum.GetValues<PermissionMode>()
            .Select(mode => new DshPresetOption { Value = mode.ToValue(), Name = mode.ToValue() })
            .ToList();
        var currentName = current.ToValue();
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(new DshPermissionPresetCatalog {
            Options = options,
            DefaultOptions = options,
            DefaultPreset = options.Any(option => option.Value == currentName) ? currentName : PermissionMode.Auto.ToValue(),
        }, DshJsonContext.Default.DshPermissionPresetCatalog));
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