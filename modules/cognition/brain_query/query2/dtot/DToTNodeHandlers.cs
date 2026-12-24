namespace Core.Query.DToT;

/// <summary>
/// 单次图运行的共享状态 — 处理器只按协议读写，不持有跨轮全局（跨轮由快照承载）。
/// </summary>
internal sealed class DToTRunState {
    private readonly Dictionary<string, int> _visits = new(StringComparer.Ordinal);

    /// <summary>构造运行状态。</summary>
    /// <param name="facts">事实表（含快照承接的既有事实）。</param>
    /// <param name="evidence">证据集合（含快照承接的既有证据）。</param>
    /// <param name="s3Turns">已用追问轮次。</param>
    /// <param name="pendingAnswer">本轮待解析的用户回答；为空表示没有新回答。</param>
    public DToTRunState(
        Dictionary<string, FactValue> facts,
        List<EvidenceRecord> evidence,
        int s3Turns,
        string? pendingAnswer) {
        Facts = facts;
        Evidence = evidence;
        S3Turns = s3Turns;
        PendingAnswer = pendingAnswer;
    }

    /// <summary>事实表。</summary>
    public Dictionary<string, FactValue> Facts { get; }

    /// <summary>证据集合。</summary>
    public List<EvidenceRecord> Evidence { get; }

    /// <summary>已用追问轮次。</summary>
    public int S3Turns { get; set; }

    /// <summary>本轮待解析的用户回答；处理器读完即置空，避免被下一个追问节点重复消费。</summary>
    public string? PendingAnswer { get; set; }

    /// <summary>本次运行已发生的回边次数（同一节点第二次执行即计一次）。</summary>
    public int BackEdgeCount { get; private set; }

    /// <summary>登记一次节点执行；重复执行同一节点累加回边计数。</summary>
    /// <param name="nodeId">节点 id。</param>
    public void RecordVisit(NodeId nodeId) {
        var count = _visits.TryGetValue(nodeId.Value, out var previous) ? previous + 1 : 1;
        _visits[nodeId.Value] = count;
        if (count > 1) {
            BackEdgeCount++;
        }
    }
}

/// <summary>处理器执行时可见的上下文 — 节点定义 + 运行状态 + 只读服务。</summary>
internal sealed class DToTNodeExecutionContext {
    /// <summary>当前节点定义。</summary>
    public required DToTNode Node { get; init; }

    /// <summary>运行状态。</summary>
    public required DToTRunState State { get; init; }

    /// <summary>确定性探针执行器。</summary>
    public required IDToTProbeExecutor Probes { get; init; }

    /// <summary>用户可见文案目录。</summary>
    public required DToTTextCatalog Texts { get; init; }

    /// <summary>确定性词表。</summary>
    public required DToTKeywordCatalog Keywords { get; init; }

    /// <summary>S3 追问轮次上限。</summary>
    public required int MaxTurnsAtS3 { get; init; }

    /// <summary>S3 追问问题文本（来自 prompts/dtot/clarify_intent.yml 的 questions 块）。</summary>
    public required string ClarifyQuestions { get; init; }
}

/// <summary>节点执行结果 — 要么继续走转移，要么挂起等待用户回答。</summary>
internal readonly record struct DToTNodeOutcome(string? SuspendText) {
    /// <summary>是否挂起。</summary>
    public bool Suspended => SuspendText is not null;

    /// <summary>继续执行转移。</summary>
    public static DToTNodeOutcome Continue { get; } = new(null);

    /// <summary>挂起并输出给定文本。</summary>
    /// <param name="text">追问/提示文本。</param>
    public static DToTNodeOutcome Suspend(string text) => new(text);
}

/// <summary>
/// 节点行为处理器 — 本体里的「行为」由 <see cref="Name"/> 与 yml 节点的 <c>handler</c> 字段关联。
/// <para>
/// 新增节点通常只需在 yml 里复用已有 handler；只有出现新行为时才实现本接口并注册到
/// <see cref="DToTNodeHandlers"/>，状态机本身不再按节点 id 分支。
/// </para>
/// </summary>
internal interface IDToTNodeHandler {
    /// <summary>处理器名（yml 节点 <c>handler</c> 字段的取值）。</summary>
    string Name { get; }

    /// <summary>执行节点行为，写入事实/证据，必要时返回挂起。</summary>
    /// <param name="context">节点执行上下文。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>继续或挂起。</returns>
    Task<DToTNodeOutcome> ExecuteAsync(DToTNodeExecutionContext context, CancellationToken ct);
}

/// <summary>
/// 处理器注册表 — yml 的 <c>handler</c> 名到实现的唯一映射。
/// </summary>
internal static class DToTNodeHandlers {
    /// <summary>接收输入并判定任务语义。</summary>
    public const string Receive = "receive";
    /// <summary>三路历史检索。</summary>
    public const string CheckHistory = "check_history";
    /// <summary>完成度验证。</summary>
    public const string VerifyCompletion = "verify_completion";
    /// <summary>缺陷/变更描述级代码检索。</summary>
    public const string VerifyDefect = "verify_defect";
    /// <summary>意图解析（首次追问）。</summary>
    public const string Clarify = "clarify";
    /// <summary>意图解析（解析失败后的纯问句兜底）。</summary>
    public const string ClarifyRetry = "clarify_retry";
    /// <summary>逐条打勾回显。</summary>
    public const string Echo = "echo";
    /// <summary>路由决策。</summary>
    public const string Dispatch = "dispatch";

    private static readonly FrozenDictionary<string, IDToTNodeHandler> Map = new IDToTNodeHandler[] {
        new ReceiveHandler(),
        new CheckHistoryHandler(),
        new VerifyCompletionHandler(),
        new VerifyDefectHandler(),
        new ClarifyHandler(Clarify, retry: false),
        new ClarifyHandler(ClarifyRetry, retry: true),
        new EchoHandler(),
        new DispatchHandler(),
    }.ToFrozenDictionary(handler => handler.Name, StringComparer.Ordinal);

    /// <summary>按名取处理器。</summary>
    /// <param name="name">yml 声明的 handler 名。</param>
    /// <param name="handler">命中的处理器。</param>
    /// <returns>是否命中。</returns>
    public static bool TryGet(string name, [NotNullWhen(true)] out IDToTNodeHandler? handler) =>
        Map.TryGetValue(name, out handler);

    /// <summary>全部已注册的 handler 名。</summary>
    public static IReadOnlyCollection<string> Names => Map.Keys;

    /// <summary>接收节点 — 判定任务语义（补充要求场景下已由状态机预置为 task）。</summary>
    private sealed class ReceiveHandler : IDToTNodeHandler {
        /// <inheritdoc />
        public string Name => Receive;

        /// <inheritdoc />
        public Task<DToTNodeOutcome> ExecuteAsync(DToTNodeExecutionContext context, CancellationToken ct) {
            ct.ThrowIfCancellationRequested();
            var facts = context.State.Facts;
            var input = DToTFactValues.GetString(facts, DToTFacts.TaskDescription);
            if (!facts.TryGetValue(DToTFacts.TaskSignal, out var preset)
                || !string.Equals(preset.StringValue, "task", StringComparison.Ordinal)) {
                facts[DToTFacts.TaskSignal] = FactValue.FromString(
                    DToTTaskSignalDetector.IsTask(input, context.Keywords) ? "task" : "non_task");
            }
            return Task.FromResult(DToTNodeOutcome.Continue);
        }
    }

    /// <summary>历史检索节点 — 三路并行检索并落证据。</summary>
    private sealed class CheckHistoryHandler : IDToTNodeHandler {
        /// <inheritdoc />
        public string Name => CheckHistory;

        /// <inheritdoc />
        public async Task<DToTNodeOutcome> ExecuteAsync(DToTNodeExecutionContext context, CancellationToken ct) {
            var state = context.State;
            var input = DToTFactValues.GetString(state.Facts, DToTFacts.TaskDescription);
            var history = await context.Probes.SearchHistoryAsync(input, ct).ConfigureAwait(false);
            state.Facts[DToTFacts.HistoryHits] = FactValue.FromInt(history.TotalHits);
            state.Facts[DToTFacts.HistorySources] = FactValue.FromString(history.Sources);
            state.Facts[DToTFacts.HistoryEvidence] = FactValue.FromString(DToTTextComposer.HistoryEvidence(context.Texts, history));
            state.Facts[DToTFacts.IsNewTask] = FactValue.FromBool(history.TotalHits == 0);
            foreach (var hit in history.Hits) {
                state.Evidence.Add(new EvidenceRecord(NodeId.From(context.Node.Id), hit.Source, hit.Query, hit.HitCount, hit.TopRefs));
            }
            Diag.WriteLine($"[DTOT-S1] 三路检索: {string.Join(", ", history.Hits.Select(hit => $"{hit.Source}={hit.HitCount}"))}，is_new_task={history.TotalHits == 0}");
            return DToTNodeOutcome.Continue;
        }
    }

    /// <summary>完成度验证节点 — 代码/测试存在性与判定。</summary>
    private sealed class VerifyCompletionHandler : IDToTNodeHandler {
        /// <inheritdoc />
        public string Name => VerifyCompletion;

        /// <inheritdoc />
        public async Task<DToTNodeOutcome> ExecuteAsync(DToTNodeExecutionContext context, CancellationToken ct) {
            var state = context.State;
            var input = DToTFactValues.GetString(state.Facts, DToTFacts.TaskDescription);
            var completion = await context.Probes.VerifyCompletionAsync(input, ct).ConfigureAwait(false);
            state.Facts[DToTFacts.CompletionVerdict] = FactValue.FromString(completion.Verdict.ToString().ToLowerInvariant());
            state.Facts[DToTFacts.CompletionEvidence] = FactValue.FromString(completion.EvidenceText);
            state.Evidence.Add(new EvidenceRecord(
                NodeId.From(context.Node.Id), "code+test", "symbol_grep + test_file_probe", completion.TopRefs.Length, completion.TopRefs));
            Diag.WriteLine($"[DTOT-S2] 完成度={completion.Verdict}: {completion.EvidenceText}");
            return DToTNodeOutcome.Continue;
        }
    }

    /// <summary>缺陷/变更级检索节点 — 用缺陷描述做代码检索（2b/2c 的「搜索代码」一半）。</summary>
    private sealed class VerifyDefectHandler : IDToTNodeHandler {
        /// <inheritdoc />
        public string Name => VerifyDefect;

        /// <inheritdoc />
        public async Task<DToTNodeOutcome> ExecuteAsync(DToTNodeExecutionContext context, CancellationToken ct) {
            var state = context.State;
            var answer = DToTFactValues.GetString(state.Facts, DToTFacts.IntentAnswer);
            var input = string.IsNullOrWhiteSpace(answer)
                ? DToTFactValues.GetString(state.Facts, DToTFacts.TaskDescription)
                : answer;
            var code = await context.Probes.SearchCodeAsync(input, ct).ConfigureAwait(false);
            state.Facts[DToTFacts.DefectHits] = FactValue.FromInt(code.HitCount);
            state.Facts[DToTFacts.DefectEvidence] = FactValue.FromString(code.EvidenceText);
            state.Evidence.Add(new EvidenceRecord(
                NodeId.From(context.Node.Id), "code", "defect_description_grep", code.TopRefs.Length, code.TopRefs));
            Diag.WriteLine($"[DTOT-S2B] 缺陷/变更相关代码: {code.EvidenceText}");
            return DToTNodeOutcome.Continue;
        }
    }

    /// <summary>意图解析节点 — 序号/关键词解析，必要时挂起追问；<c>retry</c> 控制兜底问句。</summary>
    private sealed class ClarifyHandler(string name, bool retry) : IDToTNodeHandler {
        /// <inheritdoc />
        public string Name => name;

        /// <inheritdoc />
        public Task<DToTNodeOutcome> ExecuteAsync(DToTNodeExecutionContext context, CancellationToken ct) {
            ct.ThrowIfCancellationRequested();
            var state = context.State;
            var answer = state.PendingAnswer;
            state.PendingAnswer = null;

            if (answer is null) {
                return Task.FromResult(AskOrDefault(context, state));
            }

            var intent = DToTIntentParser.Parse(answer, context.Keywords);
            if (intent != IntentKind.Unknown) {
                Apply(context, intent, answer, parseOk: true);
                return Task.FromResult(DToTNodeOutcome.Continue);
            }

            Diag.WriteLine($"[DTOT-S3] 意图解析失败: {answer}");
            if (!retry) {
                // 首次解析失败：保留原话作为理由，交给 parse_ok=false 转入纯问句兜底节点
                Apply(context, IntentKind.Unknown, answer, parseOk: false);
                return Task.FromResult(DToTNodeOutcome.Continue);
            }

            if (state.S3Turns >= context.MaxTurnsAtS3) {
                Apply(context, IntentKind.Purpose, context.Texts.Get("clarify_unknown_answer"), parseOk: true);
                return Task.FromResult(DToTNodeOutcome.Continue);
            }

            state.S3Turns++;
            return Task.FromResult(DToTNodeOutcome.Suspend(
                DToTTextComposer.Clarify(context.Texts, state.Facts, context.ClarifyQuestions, retry: true)));
        }

        private DToTNodeOutcome AskOrDefault(DToTNodeExecutionContext context, DToTRunState state) {
            if (state.S3Turns >= context.MaxTurnsAtS3) {
                Apply(context, IntentKind.Purpose, context.Texts.Get("clarify_turns_exhausted"), parseOk: true);
                return DToTNodeOutcome.Continue;
            }

            state.S3Turns++;
            return DToTNodeOutcome.Suspend(DToTTextComposer.Clarify(context.Texts, state.Facts, context.ClarifyQuestions, retry));
        }

        private static void Apply(DToTNodeExecutionContext context, IntentKind intent, string reason, bool parseOk) {
            var facts = context.State.Facts;
            facts[DToTFacts.IntentKind] = FactValue.FromString(DToTIntentParser.ToFactValue(intent));
            facts[DToTFacts.IntentReason] = FactValue.FromString(reason);
            facts[DToTFacts.ParseOk] = FactValue.FromBool(parseOk);
            if (intent is IntentKind.Defect or IntentKind.RequirementChange && !string.IsNullOrWhiteSpace(reason)) {
                facts[DToTFacts.IntentAnswer] = FactValue.FromString(reason);
            }
        }
    }

    /// <summary>回显节点 — 渲染逐条打勾清单并判定信息是否充分（回边最多一次）。</summary>
    private sealed class EchoHandler : IDToTNodeHandler {
        /// <inheritdoc />
        public string Name => Echo;

        /// <inheritdoc />
        public Task<DToTNodeOutcome> ExecuteAsync(DToTNodeExecutionContext context, CancellationToken ct) {
            ct.ThrowIfCancellationRequested();
            var state = context.State;
            var isNewTask = DToTFactValues.GetBool(state.Facts, DToTFacts.IsNewTask);
            var hasEvidence = state.Evidence.Any(item => item.TopRefs.Length > 0);
            var checklist = DToTTextComposer.Checklist(context.Texts, state.Facts, state.Evidence);
            // 回边全局只允许 1 次：补检索后仍无证据时强制判定信息充分，避免原地打转
            var sufficient = isNewTask || hasEvidence || state.BackEdgeCount >= 1;
            state.Facts[DToTFacts.EchoChecklist] = FactValue.FromString(checklist);
            state.Facts[DToTFacts.InfoSufficient] = FactValue.FromBool(sufficient);
            Diag.WriteLine($"[DTOT-ECHO] 清单已生成，信息充分={sufficient}（回边={state.BackEdgeCount}）\n{checklist}");
            return Task.FromResult(DToTNodeOutcome.Continue);
        }
    }

    /// <summary>路由节点 — 只记录判定依据，去向由 yml 转移决定。</summary>
    private sealed class DispatchHandler : IDToTNodeHandler {
        /// <inheritdoc />
        public string Name => Dispatch;

        /// <inheritdoc />
        public Task<DToTNodeOutcome> ExecuteAsync(DToTNodeExecutionContext context, CancellationToken ct) {
            ct.ThrowIfCancellationRequested();
            var facts = context.State.Facts;
            Diag.WriteLine($"[DTOT-S5] 路由: is_new_task={DToTFactValues.GetBool(facts, DToTFacts.IsNewTask)}, intent={DToTFactValues.GetString(facts, DToTFacts.IntentKind)}");
            return Task.FromResult(DToTNodeOutcome.Continue);
        }
    }
}
