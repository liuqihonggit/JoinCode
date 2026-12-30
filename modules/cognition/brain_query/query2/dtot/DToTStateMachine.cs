namespace Core.Query.DToT;

/// <summary>状态机使用的事实名 — 与 resources/dtot/state_machine.yml 的 outputs 一一对应。</summary>
internal static class DToTFacts {
    /// <summary>用户输入的任务描述。</summary>
    public const string TaskDescription = "task_description";
    /// <summary>任务语义信号（task / non_task）。</summary>
    public const string TaskSignal = "task_signal";
    /// <summary>历史检索命中总数。</summary>
    public const string HistoryHits = "history_hits";
    /// <summary>历史证据摘要文本。</summary>
    public const string HistoryEvidence = "history_evidence";
    /// <summary>命中的历史来源。</summary>
    public const string HistorySources = "history_sources";
    /// <summary>是否新任务。</summary>
    public const string IsNewTask = "is_new_task";
    /// <summary>完成度（fully / partial / absent）。</summary>
    public const string CompletionVerdict = "completion_verdict";
    /// <summary>完成度证据摘要。</summary>
    public const string CompletionEvidence = "completion_evidence";
    /// <summary>用户意图（purpose / defect / requirement_change）。</summary>
    public const string IntentKind = "intent_kind";
    /// <summary>用户对意图追问的原话（缺陷/变更级检索的输入）。</summary>
    public const string IntentAnswer = "intent_answer";
    /// <summary>缺陷/变更描述级代码检索命中数。</summary>
    public const string DefectHits = "defect_hits";
    /// <summary>缺陷/变更描述级代码检索证据。</summary>
    public const string DefectEvidence = "defect_evidence";
    /// <summary>意图判定理由。</summary>
    public const string IntentReason = "intent_reason";
    /// <summary>意图解析是否成功。</summary>
    public const string ParseOk = "parse_ok";
    /// <summary>逐条打勾清单文本。</summary>
    public const string EchoChecklist = "echo_checklist";
    /// <summary>证据是否充分。</summary>
    public const string InfoSufficient = "info_sufficient";
}

/// <summary>
/// D-ToT 确定性状态机执行器 — 按 yml 图跑转移，只认谓词结果，不做模型自由判断。
/// <para>
/// 节点行为由 yml 的 <c>handler</c> 字段派发到 <see cref="DToTNodeHandlers"/>，
/// 本类不再按节点 id 分支：新增节点只改 yml，新行为才加 handler。
/// </para>
/// <para>
/// S3 不弹交互：需要用户回答时处理器返回挂起，由上层把「追问文本」输出后结束本轮；
/// 下一轮把用户输入当作待解析回答继续。
/// </para>
/// </summary>
internal sealed class DToTStateMachine {
    private static readonly int MaxSteps = FeatureFlagCatalog.GetInt("DToTStateMachine.MaxSteps"); // yaml默认 64
    private static readonly TimeSpan SupplementWindow = FeatureFlagCatalog.GetTimeSpan("DToTStateMachine.SupplementWindowMs");

    private readonly DToTGraph _graph;
    private readonly IDToTProbeExecutor _probes;
    private readonly string _clarifyQuestions;
    private readonly DToTTextCatalog _texts;
    private readonly DToTKeywordCatalog _keywords;
    private readonly Func<DateTimeOffset> _clock;

    /// <summary>
    /// 构造状态机。
    /// </summary>
    /// <param name="graph">已校验的图。</param>
    /// <param name="probes">确定性探针执行器。</param>
    /// <param name="clarifyQuestions">S3 追问文本（来自 clarify_intent.yml 的 questions 块）。</param>
    /// <param name="texts">用户可见文案；为空时用内嵌默认。</param>
    /// <param name="keywords">确定性词表；为空时用内嵌默认。</param>
    /// <param name="clock">时钟（测试可注入）。</param>
    public DToTStateMachine(
        DToTGraph graph,
        IDToTProbeExecutor probes,
        string clarifyQuestions,
        DToTTextCatalog? texts = null,
        DToTKeywordCatalog? keywords = null,
        Func<DateTimeOffset>? clock = null) {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _probes = probes ?? throw new ArgumentNullException(nameof(probes));
        _clarifyQuestions = clarifyQuestions;
        _texts = texts ?? DToTTextCatalog.Default;
        _keywords = keywords ?? DToTKeywordCatalog.Default;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// 跑一次图。
    /// </summary>
    /// <param name="sessionId">会话 id（写入快照）。</param>
    /// <param name="stateId">状态 id（快照文件名）。</param>
    /// <param name="userInput">本轮用户输入。</param>
    /// <param name="resumeSnapshot">S3 待续快照；为空表示从 entry 开始。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>运行结果（终态 + 快照）。</returns>
    public async Task<DToTRunResult> RunAsync(
        SessionId sessionId,
        DToTStateId stateId,
        string userInput,
        DToTStateSnapshot? resumeSnapshot,
        CancellationToken ct) {
        ArgumentException.ThrowIfNullOrEmpty(sessionId.Value, nameof(sessionId));
        ArgumentException.ThrowIfNullOrEmpty(stateId.Value, nameof(stateId));
        ArgumentNullException.ThrowIfNull(userInput);
        ct.ThrowIfCancellationRequested();
        var trimmedInput = userInput.Trim();
        if (TryBuildDirectionChoiceResult(sessionId, stateId, trimmedInput, resumeSnapshot) is { } directionResult)
            return directionResult;
        var clarifyResume = resumeSnapshot is not null && IsUserInteractionNode(resumeSnapshot.CurrentNodeId);
        var supplement = resumeSnapshot is not null && !clarifyResume && IsSupplement(resumeSnapshot, userInput);
        var carryFacts = clarifyResume || supplement;
        var facts = BuildInitialFacts(resumeSnapshot, userInput, carryFacts, supplement);
        var evidence = carryFacts && resumeSnapshot is not null
            ? new List<EvidenceRecord>(resumeSnapshot.Evidence)
            : new List<EvidenceRecord>();
        var s3Turns = clarifyResume && resumeSnapshot is not null ? resumeSnapshot.S3Turns : 0;
        var state = new DToTRunState(facts, evidence, s3Turns, clarifyResume ? userInput : null);
        var currentNodeId = clarifyResume && resumeSnapshot is not null ? resumeSnapshot.CurrentNodeId.Value : _graph.Entry;
        var lastNodeId = currentNodeId;
        for (var step = 0; step < MaxSteps; step++) {
            ct.ThrowIfCancellationRequested();
            if (!_graph.Nodes.TryGetValue(currentNodeId, out var node)) return CreateFailOpenResult(sessionId, stateId, NodeId.From(lastNodeId), state);
            lastNodeId = node.Id;
            if (!DToTNodeHandlers.TryGet(node.Handler, out var handler)) {
                Diag.WriteLine($"[DTOT-HANDLER] 节点 '{node.Id}' 的 handler '{node.Handler}' 未注册 → 放行");
                return CreateFailOpenResult(sessionId, stateId, NodeId.From(node.Id), state);
            }
            state.RecordVisit(NodeId.From(node.Id));
            var outcome = await ExecuteNodeAsync(handler, node, state, ct).ConfigureAwait(false);
            if (outcome.Suspended) return new DToTRunResult(DToTTerminal.Suspended, NodeId.From(node.Id), outcome.SuspendText, CreateSnapshot(sessionId, stateId, NodeId.From(node.Id), state));
            var transition = node.Transitions.FirstOrDefault(candidate => DToTPredicateEvaluator.Evaluate(candidate.When, state.Facts));
            if (transition is null) return CreateFailOpenResult(sessionId, stateId, NodeId.From(node.Id), state);
            if (transition.To == DToTReservedTargets.Pass) return new DToTRunResult(DToTTerminal.Pass, null, null, CreateSnapshot(sessionId, stateId, NodeId.From(node.Id), state));
            if (transition.To == DToTReservedTargets.ShortCircuitEcho) return new DToTRunResult(DToTTerminal.ShortCircuitEcho, null, BuildEchoText(state.Facts), CreateSnapshot(sessionId, stateId, NodeId.From(node.Id), state));
            if (transition.To == DToTReservedTargets.FailOpen) return CreateFailOpenResult(sessionId, stateId, NodeId.From(node.Id), state);
            currentNodeId = transition.To;
        }
        return CreateFailOpenResult(sessionId, stateId, NodeId.From(lastNodeId), state);
    }

    private DToTRunResult? TryBuildDirectionChoiceResult(SessionId sessionId, DToTStateId stateId, string trimmedInput, DToTStateSnapshot? resumeSnapshot) {
        if (resumeSnapshot is null || DToTTaskSignalDetector.IsTask(trimmedInput, _keywords) || !DToTDirectionChoice.IsDirectionChoice(trimmedInput, _keywords)) return null;
        Diag.WriteLine("[DTOT-DIRECTION] 方向确认输入（非任务补充）→ 保留上下文直接放行");
        return new DToTRunResult(DToTTerminal.Pass, null, null, new DToTStateSnapshot(
            sessionId, stateId, NodeId.From(_graph.Entry),
            new Dictionary<string, FactValue>(resumeSnapshot.Facts, StringComparer.Ordinal),
            new List<EvidenceRecord>(resumeSnapshot.Evidence),
            new List<DirectionChange>(resumeSnapshot.DirectionChanges), 0, _clock()));
    }

    private Dictionary<string, FactValue> BuildInitialFacts(DToTStateSnapshot? resumeSnapshot, string userInput, bool carryFacts, bool supplement) {
        var facts = carryFacts && resumeSnapshot is not null
            ? new Dictionary<string, FactValue>(resumeSnapshot.Facts, StringComparer.Ordinal)
            : new Dictionary<string, FactValue>(StringComparer.Ordinal);
        if (supplement && resumeSnapshot is not null) {
            var previous = DToTFactValues.GetString(resumeSnapshot.Facts, DToTFacts.TaskDescription);
            facts[DToTFacts.TaskDescription] = FactValue.FromString($"{previous}\n{_texts.Render("supplement_prefix")}{userInput}");
            foreach (var stale in new[] {
                DToTFacts.TaskSignal, DToTFacts.CompletionVerdict, DToTFacts.CompletionEvidence,
                DToTFacts.IntentKind, DToTFacts.IntentAnswer, DToTFacts.IntentReason, DToTFacts.ParseOk,
                DToTFacts.EchoChecklist, DToTFacts.InfoSufficient, DToTFacts.DefectHits, DToTFacts.DefectEvidence,
            }) facts.Remove(stale);
            Diag.WriteLine("[DTOT-SUPPLEMENT] 承接上一轮快照并追加补充要求");
            facts[DToTFacts.TaskSignal] = FactValue.FromString("task");
        } else if (!facts.ContainsKey(DToTFacts.TaskDescription)) {
            facts[DToTFacts.TaskDescription] = FactValue.FromString(userInput);
        }
        return facts;
    }

    private async Task<DToTNodeOutcome> ExecuteNodeAsync(IDToTNodeHandler handler, DToTNode node, DToTRunState state, CancellationToken ct) =>
        await handler.ExecuteAsync(new DToTNodeExecutionContext {
            Node = node, State = state, Probes = _probes, Texts = _texts, Keywords = _keywords,
            MaxTurnsAtS3 = _graph.Budget.MaxTurnsAtS3, ClarifyQuestions = _clarifyQuestions,
        }, ct).ConfigureAwait(false);

    private DToTRunResult CreateFailOpenResult(SessionId sessionId, DToTStateId stateId, NodeId nodeId, DToTRunState state) =>
        new(DToTTerminal.FailOpen, null, null, CreateSnapshot(sessionId, stateId, nodeId, state));

    private DToTStateSnapshot CreateSnapshot(SessionId sessionId, DToTStateId stateId, NodeId nodeId, DToTRunState state) => new(
        sessionId, stateId, nodeId,
        new Dictionary<string, FactValue>(state.Facts, StringComparer.Ordinal),
        new List<EvidenceRecord>(state.Evidence),
        [],
        state.S3Turns,
        _clock());

    private string BuildEchoText(IReadOnlyDictionary<string, FactValue> facts) =>
        DToTTextComposer.Echo(
            _texts,
            DToTFactValues.GetString(facts, DToTFacts.EchoChecklist),
            DToTFactValues.GetString(facts, DToTFacts.IntentReason));

    /// <summary>该节点是否属于可打断用户的类别（用于跨轮续跑定位）。</summary>
    private bool IsUserInteractionNode(NodeId nodeId) =>
        _graph.Nodes.TryGetValue(nodeId.Value, out var node) && node.Kind == DToTNodeKind.UserInteraction;

    /// <summary>能否把本轮输入当作「中途插入要求」承接上一轮快照（非任务语义 + 30 分钟内 + 已有任务描述）。</summary>
    private bool IsSupplement(DToTStateSnapshot snapshot, string userInput) {
        var trimmed = userInput.Trim();
        if (trimmed.Length < 4 || DToTTaskSignalDetector.IsTask(trimmed, _keywords)) {
            return false;
        }

        if (string.IsNullOrWhiteSpace(DToTFactValues.GetString(snapshot.Facts, DToTFacts.TaskDescription))) {
            return false;
        }

        return snapshot.UpdatedAt >= _clock() - SupplementWindow;
    }
}
