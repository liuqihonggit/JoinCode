namespace Core.Agents.Meeting;

/// <summary>
/// 一次会议回合的执行结果 — 编排层对外单一出口（JCC10011：公开签名禁元组）。
/// </summary>
public sealed record MeetingTurnResult {
    /// <summary>是否完成了一次有意义回合（发言/沉默/让贤都算成功；无人可点/掉线/失败为 false）。</summary>
    public bool Success { get; init; }

    /// <summary>结果状态码：spoke / silent / yield / no_speaker / offline / failed。</summary>
    public string Status { get; init; } = "failed";

    /// <summary>本轮被点名者。</summary>
    public string? SpeakerId { get; init; }

    /// <summary>解析出的发言选择。</summary>
    public SpeechChoice Choice { get; init; } = SpeechChoice.StaySilent;

    /// <summary>发言正文（Speak 时为内容，Yield 时为转交理由）。</summary>
    public string? Content { get; init; }

    /// <summary>回合信息（轮次/水位/上下文）。</summary>
    public RoundTurn? Turn { get; init; }

    /// <summary>失败原因（成功时为空）。</summary>
    public string? Error { get; init; }

    /// <summary>解析说明（模型是否守格式、是否降级）。</summary>
    public string? Note { get; init; }

    /// <summary>实际输入 token 数。</summary>
    public int PromptTokens { get; init; }

    /// <summary>实际输出 token 数。</summary>
    public int CompletionTokens { get; init; }

    /// <summary>本次实际结算成本（USD）。</summary>
    public decimal ActualCostUsd { get; init; }

    /// <summary>结算后会议总池剩余（USD）。</summary>
    public decimal RemainingUsd { get; init; }

    /// <summary>结算后会议总池已花（USD）。</summary>
    public decimal SpentUsd { get; init; }

    /// <summary>本次是否把该成员判定为掉线。</summary>
    public bool MemberWentOffline { get; init; }

    /// <summary>掉线原因（MemberWentOffline=true 时非空）。</summary>
    public string? OfflineReason { get; init; }

    /// <summary>本次请求使用的模型与端点（便于核对「成员挂的是哪个模型」）。</summary>
    public string? ModelLabel { get; init; }
}

/// <summary>
/// 会议回合执行器（DSG061 编排层零件）— 把「轮盘点名」变成一次**真实**的成员 LLM 调用并结算。
/// <para>
/// 链路：advance 点名 → 成员 ModelRef 投影成 ProviderConfig（<see cref="ConnectionProfile"/>）
/// → 双层额度准入（<see cref="BudgetLedger.Check"/>）→ 预占（Reserve）
/// → <c>IQueryServiceFactory.Create</c> 真实发请求 → 拿 <c>TokenUsage</c> 按实际 token 冲正（Settle）
/// → 解析回复（<see cref="SpeechReplyParser"/>）→ 走既有广播管道发言（<c>SubmitSpeechAsync</c>）。
/// </para>
/// <para>
/// 分层：本类属编排层，**不进 TeamManager**。通讯层仍然只感知消息与点名，额度/模型/掉线逻辑都在这里，
/// 满足 ADR 0204「通讯层与编排层分离」红线。
/// </para>
/// <para>
/// 失败策略：请求失败 → 回滚预占（Cancel）→ 累计连续错误 → 达阈值由 <see cref="PresencePolicy"/>
/// 判掉线；成功发言 → 清零连续错误。错误计数随账本持久化，跨进程不丢。
/// </para>
/// </summary>
public sealed class MeetingTurnRunner {
    /// <summary>默认输入单价（USD / 1K token），沿用 ModelPricingTable 默认值。</summary>
    public static readonly decimal DefaultPromptCostPer1K = FeatureFlagCatalog.GetDecimal("MeetingTurnRunner.DefaultPromptCostPer1K"); // yaml默认 0.01m

    /// <summary>默认输出单价（USD / 1K token），沿用 ModelPricingTable 默认值。</summary>
    public static readonly decimal DefaultCompletionCostPer1K = FeatureFlagCatalog.GetDecimal("MeetingTurnRunner.DefaultCompletionCostPer1K"); // yaml默认 0.03m

    /// <summary>发言前对输出的乐观 token 估值（预占用）。</summary>
    public static readonly int DefaultOptimisticOutputTokens = FeatureFlagCatalog.GetInt("MeetingTurnRunner.DefaultOptimisticOutputTokens"); // yaml默认 800

    /// <summary>字符 → token 的保守折算（中文约 1.5-2 字符/token，取 2 使估值偏高更安全）。</summary>
    public static readonly int CharsPerToken = FeatureFlagCatalog.GetInt("MeetingTurnRunner.CharsPerToken"); // yaml默认 2

    /// <summary>提示词里携带的历史发言条数上限。</summary>
    public static readonly int ContextMessageLimit = FeatureFlagCatalog.GetInt("MeetingTurnRunner.ContextMessageLimit"); // yaml默认 10

    private readonly ITeamManager _teamManager;
    private readonly IQueryServiceFactory _queryServiceFactory;
    private readonly Func<string, string?> _apiKeyResolver;
    private readonly Func<string, bool>? _isProtocolEnabled;
    private readonly IClockService _clock;
    private readonly ILogger<MeetingTurnRunner>? _logger;
    /// <summary>在途回合占位（teamId → 占用标记）— 用 CAS 令牌代替锁（JCC4008 禁显式互斥）。</summary>
    private readonly ConcurrentDictionary<string, byte> _inFlight = new(StringComparer.Ordinal);

    /// <summary>
    /// 构造会议回合执行器。
    /// </summary>
    /// <param name="teamManager">团队管理器（通讯层唯一入口）。</param>
    /// <param name="queryServiceFactory">按 ProviderConfig 创建查询服务的工厂（成员级端点靠它生效）。</param>
    /// <param name="apiKeyResolver">环境变量名 → 密钥值；未注入时读进程环境变量（密钥只从环境变量取）。</param>
    /// <param name="isProtocolEnabled">协议是否命中已启用节点；null 表示不做该校验。</param>
    /// <param name="clock">时钟服务。</param>
    /// <param name="logger">日志记录器。</param>
    public MeetingTurnRunner(
        ITeamManager teamManager,
        IQueryServiceFactory queryServiceFactory,
        Func<string, string?>? apiKeyResolver = null,
        Func<string, bool>? isProtocolEnabled = null,
        IClockService? clock = null,
        ILogger<MeetingTurnRunner>? logger = null) {
        _teamManager = teamManager ?? throw new ArgumentNullException(nameof(teamManager));
        _queryServiceFactory = queryServiceFactory ?? throw new ArgumentNullException(nameof(queryServiceFactory));
        _apiKeyResolver = apiKeyResolver ?? Environment.GetEnvironmentVariable;
        _isProtocolEnabled = isProtocolEnabled;
        _clock = clock ?? SystemClockService.Instance;
        _logger = logger;
    }

    /// <summary>
    /// 执行一个会议回合：点名 → 真实请求 → 结算 → 发言落库。
    /// <para>同一团队同时只允许一个回合在飞：抢不到占位直接返回 busy（CAS 令牌，不用锁 — JCC4008）。</para>
    /// </summary>
    /// <param name="teamId">团队 ID。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>回合结果。</returns>
    public async Task<MeetingTurnResult> RunTurnAsync(string teamId, CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(teamId)) {
            return Fail(string.Empty, "team_id 不能为空。请传 meeting_apply 装配出的团队 ID（team_list 可查）。");
        }

        if (!_inFlight.TryAdd(teamId, 0)) {
            return new MeetingTurnResult {
                Success = false,
                Status = "busy",
                Error = $"团队 {teamId} 已有一个回合在飞（正在等模型返回）。请等上一次 team_run_turn 结束后再调。",
            };
        }

        try {
            return await RunTurnCoreAsync(teamId, cancellationToken).ConfigureAwait(false);
        } finally {
            _inFlight.TryRemove(teamId, out _);
        }
    }

    private async Task<MeetingTurnResult> RunTurnCoreAsync(string teamId, CancellationToken cancellationToken) {
        var advance = await _teamManager.AdvanceRoundAsync(teamId, cancellationToken, JccFeatureFlags.TeamWaterline).ConfigureAwait(false);
        if (!advance.Success) return Fail(string.Empty, advance.ErrorMessage ?? "推进轮盘失败");
        var turn = advance.Data;
        if (turn is null || string.IsNullOrWhiteSpace(turn.SpeakerId)) {
            return new MeetingTurnResult {
                Success = false, Status = "no_speaker",
                Error = "没有可点名的在线成员。请检查成员是否都被标记掉线（team_get_budget 可看状态）。",
                Turn = turn,
            };
        }
        var speakerId = turn.SpeakerId;
        var setup = await ResolveSpeakerSetupAsync(teamId, speakerId, cancellationToken).ConfigureAwait(false);
        if (setup.Error is not null) return setup.Error;
        if (setup.Team is null || setup.Member is null || setup.Config is null) return Fail(speakerId, "成员模型画像解析失败");
        var team = setup.Team;
        var member = setup.Member;
        var config = setup.Config;
        var modelLabel = setup.ModelLabel;
        var admission = await AdmitAndReserveBudgetAsync(teamId, team, member, turn, speakerId, modelLabel, cancellationToken).ConfigureAwait(false);
        if (admission.Blocked is not null) return admission.Blocked;
        var call = await CallAndSettleAsync(teamId, config, admission.Prompt, speakerId, turn, admission.Reserved, modelLabel, cancellationToken).ConfigureAwait(false);
        if (call.Failure is not null) return call.Failure;
        return await SubmitSpeechAndBuildResultAsync(teamId, speakerId, turn, call.ReplyText, call.Usage, call.Settled, modelLabel, cancellationToken).ConfigureAwait(false);
    }

    private sealed class SpeakerSetup {
        internal TeamInfo? Team;
        internal TeamMemberInfo? Member;
        internal ProviderConfig? Config;
        internal string ModelLabel = string.Empty;
        internal MeetingTurnResult? Error;
    }

    private sealed class BudgetAdmission {
        internal string Prompt = string.Empty;
        internal MeetingBudget Reserved = new();
        internal MeetingTurnResult? Blocked;
    }

    private sealed class TurnCallResult {
        internal string? ReplyText;
        internal TokenUsage Usage = new();
        internal MeetingBudget Settled = new();
        internal MeetingTurnResult? Failure;
    }

    private async Task<SpeakerSetup> ResolveSpeakerSetupAsync(string teamId, string speakerId, CancellationToken cancellationToken) {
        var team = await _teamManager.GetTeamAsync(teamId, cancellationToken).ConfigureAwait(false);
        var member = team?.MemberDetails.FirstOrDefault(m => string.Equals(m.AgentId, speakerId, StringComparison.Ordinal));
        if (member is null) {
            return new SpeakerSetup { Error = Fail(speakerId, $"被点名者 {speakerId} 不在团队 {teamId} 的成员表中。请核对 meeting.json 的成员 id。") };
        }
        var modelRef = member.Model;
        var projection = ConnectionProfile.Project(modelRef, _apiKeyResolver);
        var config = projection.Config;
        if (!projection.Success || config is null) {
            return new SpeakerSetup { Error = Fail(speakerId, projection.Error ?? "成员模型画像投影失败（原因未知）") };
        }
        if (ProtocolKindExtensions.FromValue(config.Protocol) is null) {
            return new SpeakerSetup { Error = Fail(speakerId,
                $"成员 {speakerId} 的 provider '{config.Protocol}' 不是已知协议。" +
                "请改用 openai-compatible / anthropic / azure / agnes 之一（meeting.json 的 provider 字段）。") };
        }
        if (_isProtocolEnabled is not null && !_isProtocolEnabled(config.Protocol)) {
            return new SpeakerSetup { Error = Fail(speakerId,
                $"成员 {speakerId} 的 provider '{config.Protocol}' 未命中已启用的 llm-providers 节点。" +
                "请在 profile 的 llm-providers 里启用该协议，或把 meeting.json 的 provider 改成已启用的值。") };
        }
        var modelLabel = $"{config.Protocol}/{config.ModelId}" +
                         (string.IsNullOrWhiteSpace(config.Endpoint) ? "（全局端点）" : $" @ {config.Endpoint}");
        return new SpeakerSetup { Team = team, Member = member, Config = config, ModelLabel = modelLabel };
    }

    private async Task<BudgetAdmission> AdmitAndReserveBudgetAsync(string teamId, TeamInfo? team, TeamMemberInfo member, RoundTurn turn, string speakerId, string modelLabel, CancellationToken cancellationToken) {
        var budget = await _teamManager.GetBudgetAsync(teamId, cancellationToken).ConfigureAwait(false);
        var prompt = BuildPrompt(teamId, team, member, turn, budget);
        var estimatedPromptTokens = EstimateTokens(prompt);
        var estimatedCost = BudgetLedger.EstimateCostUsd(estimatedPromptTokens, DefaultOptimisticOutputTokens, DefaultPromptCostPer1K, DefaultCompletionCostPer1K);
        var decision = BudgetLedger.Check(budget, speakerId, member.Model?.QuotaUsd, estimatedCost);
        if (!decision.Allowed) {
            var verdict = PresencePolicy.Decide(decision, budget.ErrorsOf(speakerId));
            var marked = BudgetLedger.MarkOffline(budget, speakerId, verdict.Status, verdict.Reason, _clock.GetUtcNow());
            await _teamManager.UpdateBudgetAsync(teamId, marked, [speakerId], cancellationToken).ConfigureAwait(false);
            return new BudgetAdmission { Blocked = new MeetingTurnResult {
                Success = false, Status = "offline", SpeakerId = speakerId, Turn = turn, Error = verdict.Reason,
                MemberWentOffline = verdict.ShouldGoOffline, OfflineReason = verdict.Reason,
                RemainingUsd = marked.RemainingUsd, SpentUsd = marked.SpentUsd, ModelLabel = modelLabel,
            } };
        }
        var reserved = BudgetLedger.Reserve(budget, speakerId, estimatedCost);
        await _teamManager.UpdateBudgetAsync(teamId, reserved, null, cancellationToken).ConfigureAwait(false);
        return new BudgetAdmission { Prompt = prompt, Reserved = reserved };
    }

    private async Task<TurnCallResult> CallAndSettleAsync(string teamId, ProviderConfig config, string prompt, string speakerId, RoundTurn turn, MeetingBudget reserved, string modelLabel, CancellationToken cancellationToken) {
        string? replyText;
        TokenUsage usage;
        try {
            var service = _queryServiceFactory.Create(config, logger: _logger);
            var messages = new MessageList();
            messages.AddUserMessage(prompt);
            var options = new ChatOptions { Temperature = 0.7f, MaxTokens = DefaultOptimisticOutputTokens * 2 };
            var replies = await service.GetApiMessageContentsAsync(messages, options, null, cancellationToken).ConfigureAwait(false);
            if (replies.Count == 0) {
                return new TurnCallResult { Failure = await FailWithoutReplyAsync(teamId, speakerId, turn, reserved, modelLabel, cancellationToken).ConfigureAwait(false) };
            }
            var last = replies[replies.Count - 1];
            replyText = last.Content;
            usage = ReadUsage(last);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return new TurnCallResult { Failure = await FailRequestAsync(teamId, speakerId, turn, reserved, modelLabel, ex, cancellationToken).ConfigureAwait(false) };
        }
        var settled = BudgetLedger.Settle(reserved, speakerId, usage.PromptTokens, usage.CompletionTokens, DefaultPromptCostPer1K, DefaultCompletionCostPer1K);
        settled = BudgetLedger.ResetErrors(settled, speakerId);
        await _teamManager.UpdateBudgetAsync(teamId, settled, null, cancellationToken).ConfigureAwait(false);
        return new TurnCallResult { ReplyText = replyText, Usage = usage, Settled = settled };
    }

    private async Task<MeetingTurnResult> SubmitSpeechAndBuildResultAsync(string teamId, string speakerId, RoundTurn turn, string? replyText, TokenUsage usage, MeetingBudget settled, string modelLabel, CancellationToken cancellationToken) {
        var draft = SpeechReplyParser.Parse(replyText);
        var submitted = await _teamManager.SubmitSpeechAsync(teamId, speakerId, draft.Choice, draft.Content, cancellationToken).ConfigureAwait(false);
        if (!submitted.Success) {
            return new MeetingTurnResult {
                Success = false, Status = "failed", SpeakerId = speakerId, Choice = draft.Choice, Content = draft.Content,
                Turn = turn, Note = draft.Note, Error = submitted.ErrorMessage ?? "发言投递失败（费用已按实际 token 结算）",
                PromptTokens = usage.PromptTokens, CompletionTokens = usage.CompletionTokens,
                ActualCostUsd = BudgetLedger.EstimateCostUsd(usage.PromptTokens, usage.CompletionTokens, DefaultPromptCostPer1K, DefaultCompletionCostPer1K),
                RemainingUsd = settled.RemainingUsd, SpentUsd = settled.SpentUsd, ModelLabel = modelLabel,
            };
        }
        var status = draft.Choice switch { SpeechChoice.Speak => "spoke", SpeechChoice.Yield => "yield", _ => "silent" };
        return new MeetingTurnResult {
            Success = true, Status = status, SpeakerId = speakerId, Choice = draft.Choice, Content = draft.Content,
            Turn = turn, Note = draft.Note, PromptTokens = usage.PromptTokens, CompletionTokens = usage.CompletionTokens,
            ActualCostUsd = BudgetLedger.EstimateCostUsd(usage.PromptTokens, usage.CompletionTokens, DefaultPromptCostPer1K, DefaultCompletionCostPer1K),
            RemainingUsd = settled.RemainingUsd, SpentUsd = settled.SpentUsd, ModelLabel = modelLabel,
        };
    }

    /// <summary>组装提示词：水位/轮次 + 预算简报 + 最近发言 + 三选项协议。</summary>
    private static string BuildPrompt(
        string teamId, TeamInfo? team, TeamMemberInfo member, RoundTurn turn, MeetingBudget budget) {
        var briefMembers = (team?.MemberDetails ?? [])
            .Select(m => new BriefMember {
                AgentId = m.AgentId,
                Role = m.Role,
                QuotaUsd = m.Model?.QuotaUsd,
                IsActive = m.IsActive,
                Status = budget.OfflineOf(m.AgentId)?.Status ?? PresenceStatus.Active,
                OfflineReason = budget.OfflineOf(m.AgentId)?.Reason,
            })
            .ToArray();
        var brief = MeetingBrief.Build(budget, briefMembers);

        var recent = (turn.Context ?? [])
            .Where(m => !string.IsNullOrWhiteSpace(m.Content))
            .TakeLast(ContextMessageLimit)
            .Select(m => new MeetingPromptLine { SenderId = m.SenderId, Content = m.Content })
            .ToArray();

        return MeetingTurnPrompt.Build(new MeetingTurnPromptInput {
            SpeakerId = member.AgentId,
            Round = turn.Round,
            Waterline = turn.Waterline,
            WaterlineThreshold = turn.WaterlineThreshold,
            TeamId = teamId,
            MeetingName = team?.TeamName,
            BriefLines = brief.Lines,
            RecentMessages = recent,
        });
    }

    /// <summary>空回复（HTTP 成功但无内容）按失败处理：回滚预占并累计错误。</summary>
    private async Task<MeetingTurnResult> FailWithoutReplyAsync(
        string teamId, string speakerId, RoundTurn turn, MeetingBudget reserved, string modelLabel,
        CancellationToken cancellationToken) {
        var rolled = BudgetLedger.Cancel(reserved, speakerId);
        rolled = BudgetLedger.RegisterError(rolled, speakerId);
        var verdict = PresencePolicy.Decide(new BudgetDecision { Allowed = true }, rolled.ErrorsOf(speakerId));
        if (verdict.ShouldGoOffline) {
            rolled = BudgetLedger.MarkOffline(rolled, speakerId, verdict.Status, verdict.Reason, _clock.GetUtcNow());
        }
        var offlineIds = verdict.ShouldGoOffline ? new[] { speakerId } : null;
        await _teamManager.UpdateBudgetAsync(teamId, rolled, offlineIds, cancellationToken).ConfigureAwait(false);
        return new MeetingTurnResult {
            Success = false,
            Status = verdict.ShouldGoOffline ? "offline" : "failed",
            SpeakerId = speakerId,
            Turn = turn,
            Error = "模型返回空内容（HTTP 成功但 content 为空）。端点可能只回了空行，或反代吞了正文。",
            PromptTokens = 0,
            CompletionTokens = 0,
            RemainingUsd = rolled.RemainingUsd,
            SpentUsd = rolled.SpentUsd,
            MemberWentOffline = verdict.ShouldGoOffline,
            OfflineReason = verdict.ShouldGoOffline ? verdict.Reason : null,
            ModelLabel = modelLabel,
        };
    }

    /// <summary>请求异常：回滚预占、累计连续错误、达阈值判掉线（如实报告错误类型）。</summary>
    private async Task<MeetingTurnResult> FailRequestAsync(
        string teamId, string speakerId, RoundTurn turn, MeetingBudget reserved, string modelLabel,
        Exception ex, CancellationToken cancellationToken) {
        var rolled = BudgetLedger.Cancel(reserved, speakerId);
        rolled = BudgetLedger.RegisterError(rolled, speakerId);
        var verdict = PresencePolicy.Decide(new BudgetDecision { Allowed = true }, rolled.ErrorsOf(speakerId));
        if (verdict.ShouldGoOffline) {
            rolled = BudgetLedger.MarkOffline(rolled, speakerId, verdict.Status, verdict.Reason, _clock.GetUtcNow());
        }
        var offlineIds = verdict.ShouldGoOffline ? new[] { speakerId } : null;
        await _teamManager.UpdateBudgetAsync(teamId, rolled, offlineIds, cancellationToken).ConfigureAwait(false);

        _logger?.LogWarning(ex, "[MEETING-TURN] 成员 {Speaker} 请求失败（连续错误 {Errors}）", speakerId, rolled.ErrorsOf(speakerId));

        var reason = $"请求成员 {speakerId} 的模型失败（{modelLabel}）：{ex.GetType().Name}: {ex.Message}。" +
                     "请核对该成员的 endpoint 可连通、api_key_env 对应的环境变量已设置。";
        return new MeetingTurnResult {
            Success = false,
            Status = verdict.ShouldGoOffline ? "offline" : "failed",
            SpeakerId = speakerId,
            Turn = turn,
            Error = reason,
            RemainingUsd = rolled.RemainingUsd,
            SpentUsd = rolled.SpentUsd,
            MemberWentOffline = verdict.ShouldGoOffline,
            OfflineReason = verdict.ShouldGoOffline ? verdict.Reason : null,
            ModelLabel = modelLabel,
        };
    }

    /// <summary>按字符数估算 token 数（向上取整，估值偏高更安全）。</summary>
    /// <param name="text">待估算文本。</param>
    /// <returns>估算 token 数。</returns>
    public static int EstimateTokens(string? text) {
        if (string.IsNullOrEmpty(text)) return 0;
        return (int)Math.Ceiling(text.Length / (double)CharsPerToken);
    }

    /// <summary>
    /// 读取真实 usage —— 查询服务把 usage 放在 <c>metadata["Usage"]</c>（对齐 TS 的缓存分析口径），
    /// <see cref="ApiMessage.TokenUsage"/> 通常为空；两个来源都认，避免「花了钱却记 0」。
    /// </summary>
    /// <param name="message">模型返回的消息。</param>
    /// <returns>token 用量；无数据时返回 <see cref="TokenUsage.Empty"/>。</returns>
    internal static TokenUsage ReadUsage(ApiMessage message) {
        if (message.TokenUsage is { } direct) return direct;
        if (!message.Metadata.TryGetValue("Usage", out var element) || element.ValueKind != JsonValueKind.Object) {
            return TokenUsage.Empty;
        }
        // OpenAI 用 prompt_tokens/completion_tokens；Anthropic 用 input_tokens/output_tokens。
        return new TokenUsage(
            ReadInt(element, "prompt_tokens", "promptTokens", "input_tokens"),
            ReadInt(element, "completion_tokens", "completionTokens", "output_tokens"));
    }

    private static int ReadInt(JsonElement element, string name, string altName, string thirdName) {
        foreach (var candidate in new[] { name, altName, thirdName }) {
            if (element.TryGetProperty(candidate, out var value)
                && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out var parsed)) {
                return parsed;
            }
        }
        return 0;
    }

    private static MeetingTurnResult Fail(string speakerId, string error) => new() {
        Success = false,
        Status = "failed",
        SpeakerId = string.IsNullOrWhiteSpace(speakerId) ? null : speakerId,
        Error = error,
    };
}
