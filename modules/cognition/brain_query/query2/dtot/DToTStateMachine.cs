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
/// S3 不弹交互：需要用户回答时返回 <see cref="DToTTerminal.Suspended"/>，
/// 由上层把「追问文本」输出后结束本轮；下一轮把用户输入当作 <c>intent_answer</c> 继续。
/// </para>
/// </summary>
internal sealed class DToTStateMachine {
    private const int MaxSteps = 64;

    private readonly DToTGraph _graph;
    private readonly IDToTProbeExecutor _probes;
    private readonly string _clarifyQuestions;
    private readonly Func<DateTimeOffset> _clock;

    /// <summary>
    /// 构造状态机。
    /// </summary>
    /// <param name="graph">已校验的图。</param>
    /// <param name="probes">确定性探针执行器。</param>
    /// <param name="clarifyQuestions">S3 追问文本（来自 clarify_intent.yml 的 questions 块）。</param>
    /// <param name="clock">时钟（测试可注入）。</param>
    public DToTStateMachine(DToTGraph graph, IDToTProbeExecutor probes, string clarifyQuestions, Func<DateTimeOffset>? clock = null) {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _probes = probes ?? throw new ArgumentNullException(nameof(probes));
        _clarifyQuestions = clarifyQuestions;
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
        string sessionId,
        string stateId,
        string userInput,
        DToTStateSnapshot? resumeSnapshot,
        CancellationToken ct) {
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        ArgumentException.ThrowIfNullOrEmpty(stateId);
        ArgumentNullException.ThrowIfNull(userInput);
        ct.ThrowIfCancellationRequested();

        var clarifyResume = resumeSnapshot is not null && IsClarifyNode(resumeSnapshot.CurrentNodeId);
        var supplement = resumeSnapshot is not null && !clarifyResume && IsSupplement(resumeSnapshot, userInput);
        var carryFacts = clarifyResume || supplement;
        var facts = carryFacts && resumeSnapshot is not null
            ? new Dictionary<string, FactValue>(resumeSnapshot.Facts, StringComparer.Ordinal)
            : new Dictionary<string, FactValue>(StringComparer.Ordinal);
        if (supplement && resumeSnapshot is not null) {
            // 中途插入要求：承接上一轮任务描述与证据，把本轮输入作为补充要求追加，而不是从头按新句判定
            var previous = GetString(resumeSnapshot.Facts, DToTFacts.TaskDescription);
            facts[DToTFacts.TaskDescription] = FactValue.FromString($"{previous}\n补充要求: {userInput}");
            foreach (var stale in new[] {
                DToTFacts.TaskSignal, DToTFacts.CompletionVerdict, DToTFacts.CompletionEvidence,
                DToTFacts.IntentKind, DToTFacts.IntentAnswer, DToTFacts.IntentReason, DToTFacts.ParseOk,
                DToTFacts.EchoChecklist, DToTFacts.InfoSufficient, DToTFacts.DefectHits, DToTFacts.DefectEvidence,
            }) {
                facts.Remove(stale);
            }
            Diag.WriteLine("[DTOT-SUPPLEMENT] 承接上一轮快照并追加补充要求");
            // 承接句往往不含动词/代码标记（如「把刚才那个加上吧」），强制按任务处理，不进退化为 non_task
            facts[DToTFacts.TaskSignal] = FactValue.FromString("task");
        } else if (!facts.ContainsKey(DToTFacts.TaskDescription)) {
            facts[DToTFacts.TaskDescription] = FactValue.FromString(userInput);
        }
        var evidence = carryFacts && resumeSnapshot is not null ? new List<EvidenceRecord>(resumeSnapshot.Evidence) : new List<EvidenceRecord>();
        var s3Turns = clarifyResume && resumeSnapshot is not null ? resumeSnapshot.S3Turns : 0;
        var intentAnswer = clarifyResume ? userInput : null;
        var currentNodeId = clarifyResume && resumeSnapshot is not null ? resumeSnapshot.CurrentNodeId : _graph.Entry;
        var lastNodeId = currentNodeId;
        var historyVisits = 0;

        for (var step = 0; step < MaxSteps; step++) {
            ct.ThrowIfCancellationRequested();
            if (!_graph.Nodes.TryGetValue(currentNodeId, out var node)) {
                return FailOpen(lastNodeId);
            }

            lastNodeId = node.Id;

            if (IsClarifyNode(node.Id)) {
                var clarify = await ExecuteClarifyAsync(node, intentAnswer, s3Turns, ct).ConfigureAwait(false);
                intentAnswer = null;
                s3Turns = clarify.S3Turns;
                if (clarify.Suspend) {
                    return Suspended(node.Id, BuildText(node.Id, facts));
                }

                facts[DToTFacts.IntentKind] = FactValue.FromString(ToIntentFact(clarify.Intent));
                facts[DToTFacts.IntentReason] = FactValue.FromString(clarify.Reason);
                facts[DToTFacts.ParseOk] = FactValue.FromBool(clarify.ParseOk);
                if (clarify.Intent is IntentKind.Defect or IntentKind.RequirementChange && !string.IsNullOrWhiteSpace(clarify.Reason)) {
                    facts[DToTFacts.IntentAnswer] = FactValue.FromString(clarify.Reason);
                }
            } else {
                if (node.Id == DToTNodes.CheckHistory) {
                    historyVisits++;
                }
                await ExecuteNodeAsync(node, facts, evidence, historyVisits, ct).ConfigureAwait(false);
            }

            var transition = node.Transitions.FirstOrDefault(candidate => DToTPredicateEvaluator.Evaluate(candidate.When, facts));
            if (transition is null) {
                return FailOpen(node.Id);
            }

            switch (transition.To) {
                case DToTReservedTargets.Pass:
                    return Pass(node.Id);
                case DToTReservedTargets.ShortCircuitEcho:
                    return ShortCircuit(node.Id, facts);
                case DToTReservedTargets.FailOpen:
                    return FailOpen(node.Id);
                default:
                    currentNodeId = transition.To;
                    break;
            }
        }

        return FailOpen(lastNodeId);

        DToTRunResult FailOpen(string nodeId) => new(DToTTerminal.FailOpen, null, null, BuildSnapshot(nodeId));
        DToTRunResult Pass(string nodeId) => new(DToTTerminal.Pass, null, null, BuildSnapshot(nodeId));
        DToTRunResult ShortCircuit(string nodeId, IReadOnlyDictionary<string, FactValue> currentFacts) =>
            new(DToTTerminal.ShortCircuitEcho, null, BuildEchoText(currentFacts), BuildSnapshot(nodeId));
        DToTRunResult Suspended(string nodeId, string text) =>
            new(DToTTerminal.Suspended, nodeId, text, BuildSnapshot(nodeId));
        string BuildText(string nodeId, IReadOnlyDictionary<string, FactValue> currentFacts) =>
            nodeId == DToTNodes.ClarifyFallback
                ? BuildClarifyText(currentFacts, retry: true)
                : BuildClarifyText(currentFacts, retry: false);

        DToTStateSnapshot BuildSnapshot(string nodeId) => new(
            sessionId,
            stateId,
            nodeId,
            new Dictionary<string, FactValue>(facts, StringComparer.Ordinal),
            new List<EvidenceRecord>(evidence),
            [],
            s3Turns,
            _clock());
    }

    private async Task ExecuteNodeAsync(
        DToTNode node,
        Dictionary<string, FactValue> facts,
        ICollection<EvidenceRecord> evidence,
        int historyVisits,
        CancellationToken ct) {
        switch (node.Id) {
            case DToTNodes.Receive: {
                var input = GetString(facts, DToTFacts.TaskDescription);
                if (!facts.TryGetValue(DToTFacts.TaskSignal, out var preset) || !string.Equals(preset.StringValue, "task", StringComparison.Ordinal)) {
                    facts[DToTFacts.TaskSignal] = FactValue.FromString(DToTTaskSignalDetector.IsTask(input) ? "task" : "non_task");
                }
                break;
            }

            case DToTNodes.CheckHistory: {
                var input = GetString(facts, DToTFacts.TaskDescription);
                var history = await _probes.SearchHistoryAsync(input, ct).ConfigureAwait(false);
                facts[DToTFacts.HistoryHits] = FactValue.FromInt(history.TotalHits);
                facts[DToTFacts.HistorySources] = FactValue.FromString(history.Sources);
                facts[DToTFacts.HistoryEvidence] = FactValue.FromString(BuildHistoryEvidence(history));
                facts[DToTFacts.IsNewTask] = FactValue.FromBool(history.TotalHits == 0);
                foreach (var hit in history.Hits) {
                    evidence.Add(new EvidenceRecord(node.Id, hit.Source, hit.Query, hit.HitCount, hit.TopRefs));
                }
                Diag.WriteLine($"[DTOT-S1] 三路检索: {string.Join(", ", history.Hits.Select(hit => $"{hit.Source}={hit.HitCount}"))}，is_new_task={history.TotalHits == 0}");
                break;
            }

            case DToTNodes.VerifyCompletion: {
                var input = GetString(facts, DToTFacts.TaskDescription);
                var completion = await _probes.VerifyCompletionAsync(input, ct).ConfigureAwait(false);
                facts[DToTFacts.CompletionVerdict] = FactValue.FromString(completion.Verdict.ToString().ToLowerInvariant());
                facts[DToTFacts.CompletionEvidence] = FactValue.FromString(completion.EvidenceText);
                evidence.Add(new EvidenceRecord(node.Id, "code+test", "symbol_grep + test_file_probe", completion.TopRefs.Length, completion.TopRefs));
                Diag.WriteLine($"[DTOT-S2] 完成度={completion.Verdict}: {completion.EvidenceText}");
                break;
            }

            case DToTNodes.VerifyDefect: {
                var answer = GetString(facts, DToTFacts.IntentAnswer);
                var input = string.IsNullOrWhiteSpace(answer) ? GetString(facts, DToTFacts.TaskDescription) : answer;
                var code = await _probes.SearchCodeAsync(input, ct).ConfigureAwait(false);
                facts[DToTFacts.DefectHits] = FactValue.FromInt(code.HitCount);
                facts[DToTFacts.DefectEvidence] = FactValue.FromString(code.EvidenceText);
                evidence.Add(new EvidenceRecord(node.Id, "code", "defect_description_grep", code.TopRefs.Length, code.TopRefs));
                Diag.WriteLine($"[DTOT-S2B] 缺陷/变更相关代码: {code.EvidenceText}");
                break;
            }

            case DToTNodes.Echo: {
                var isNewTask = GetBool(facts, DToTFacts.IsNewTask);
                var hasEvidence = evidence.Any(item => item.TopRefs.Length > 0);
                var checklist = BuildChecklist(facts, evidence);
                // 回边全局只允许 1 次（DSG055 §8.2）：补检索后仍无证据时强制判定信息充分，避免原地打转
                var sufficient = isNewTask || hasEvidence || historyVisits >= 2;
                facts[DToTFacts.EchoChecklist] = FactValue.FromString(checklist);
                facts[DToTFacts.InfoSufficient] = FactValue.FromBool(sufficient);
                Diag.WriteLine($"[DTOT-ECHO] 清单已生成，信息充分={sufficient}（historyVisits={historyVisits}）");
                break;
            }

            case DToTNodes.Dispatch:
                Diag.WriteLine($"[DTOT-S5] 路由: is_new_task={GetBool(facts, DToTFacts.IsNewTask)}, intent={GetString(facts, DToTFacts.IntentKind)}");
                break;

            default:
                break;
        }
    }

    private Task<ClarifyOutcome> ExecuteClarifyAsync(DToTNode node, string? answer, int turns, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        if (answer is not null) {
            var intent = DToTIntentParser.Parse(answer);
            if (intent != IntentKind.Unknown) {
                return Task.FromResult(new ClarifyOutcome(false, turns, intent, answer));
            }

            Diag.WriteLine($"[DTOT-S3] 意图解析失败: {answer}");
            if (node.Id == DToTNodes.ClarifyFallback) {
                return Task.FromResult(turns >= _graph.Budget.MaxTurnsAtS3
                    ? new ClarifyOutcome(false, turns, IntentKind.Purpose, "回答无法识别，按 purpose 处理")
                    : new ClarifyOutcome(true, turns + 1, IntentKind.Unknown, string.Empty));
            }

            // 第一次无法识别：转入 fallback 纯问句节点（由转移 parse_ok=false 驱动）
            return Task.FromResult(new ClarifyOutcome(false, turns, IntentKind.Unknown, answer, ParseOk: false));
        }

        if (turns >= _graph.Budget.MaxTurnsAtS3) {
            return Task.FromResult(new ClarifyOutcome(false, turns, IntentKind.Purpose, "追问次数已用尽，按 purpose 处理"));
        }

        return Task.FromResult(new ClarifyOutcome(true, turns + 1, IntentKind.Unknown, string.Empty));
    }

    private string BuildClarifyText(IReadOnlyDictionary<string, FactValue> facts, bool retry) {
        var evidence = GetString(facts, DToTFacts.HistoryEvidence);
        var prefix = retry ? "未能识别上一条回复。请直接回复 1 / 2 / 3，或使用 purpose / defect / requirement_change。\n\n" : string.Empty;
        return $"{prefix}{_clarifyQuestions}\n\n当前证据：\n{evidence}";
    }

    private static string BuildHistoryEvidence(DToTHistoryProbeResult history) {
        if (history.Hits.Count == 0) {
            return "关键词为空，未做历史检索";
        }

        var builder = new StringBuilder();
        foreach (var hit in history.Hits) {
            builder.Append("- ").Append(hit.Source).Append(": ").Append(hit.HitCount).Append(" 条命中");
            if (hit.TopRefs.Length > 0) {
                builder.Append("（").Append(string.Join("; ", hit.TopRefs)).Append('）');
            }
            builder.Append('\n');
        }
        return builder.ToString().TrimEnd();
    }

    private static string BuildChecklist(IReadOnlyDictionary<string, FactValue> facts, ICollection<EvidenceRecord> evidence) {
        var builder = new StringBuilder();
        builder.Append("1. 任务是否已实现过：").Append(GetBool(facts, DToTFacts.IsNewTask) ? "❌ 未命中" : "✅ 有历史痕迹").Append('\n');
        var refs = evidence.SelectMany(item => item.TopRefs).Take(3).ToArray();
        if (refs.Length > 0) {
            builder.Append("   证据：").Append(string.Join("; ", refs)).Append('\n');
        }
        builder.Append("2. 完成度：").Append(GetString(facts, DToTFacts.CompletionVerdict, "未检查")).Append('\n');
        builder.Append("3. 用户意图：").Append(GetString(facts, DToTFacts.IntentKind, "未判定"));
        var defectEvidence = GetString(facts, DToTFacts.DefectEvidence);
        if (!string.IsNullOrWhiteSpace(defectEvidence)) {
            builder.Append('\n').Append("4. 缺陷/变更相关代码：").Append(defectEvidence);
        }
        return builder.ToString();
    }

    private static string BuildEchoText(IReadOnlyDictionary<string, FactValue> facts) {
        var checklist = GetString(facts, DToTFacts.EchoChecklist);
        var reason = GetString(facts, DToTFacts.IntentReason);
        var builder = new StringBuilder();
        builder.Append("[D-ToT 前置检查] 该任务已有实现痕迹，本轮未调用模型重新规划。\n\n");
        builder.Append(checklist);
        if (!string.IsNullOrWhiteSpace(reason)) {
            builder.Append("\n依据：").Append(reason);
        }
        builder.Append("\n\n如需继续，请直接说明具体缺陷（defect）或技术要求变更（requirement_change）。");
        return builder.ToString();
    }

    private static bool IsClarifyNode(string nodeId) =>
        string.Equals(nodeId, DToTNodes.ClarifyIntent, StringComparison.Ordinal)
        || string.Equals(nodeId, DToTNodes.ClarifyFallback, StringComparison.Ordinal);

    /// <summary>能否把本轮输入当作「中途插入要求」承接上一轮快照（非任务语义 + 30 分钟内 + 已有任务描述）。</summary>
    private bool IsSupplement(DToTStateSnapshot snapshot, string userInput) {
        var trimmed = userInput.Trim();
        if (trimmed.Length < 4 || DToTTaskSignalDetector.IsTask(trimmed)) {
            return false;
        }

        if (string.IsNullOrWhiteSpace(GetString(snapshot.Facts, DToTFacts.TaskDescription))) {
            return false;
        }

        return snapshot.UpdatedAt >= _clock() - SupplementWindow;
    }

    private static readonly TimeSpan SupplementWindow = TimeSpan.FromMinutes(30);

    private static string ToIntentFact(IntentKind intent) => intent switch {
        IntentKind.Purpose => "purpose",
        IntentKind.Defect => "defect",
        IntentKind.RequirementChange => "requirement_change",
        _ => "unknown",
    };

    private static string GetString(IReadOnlyDictionary<string, FactValue> facts, string key, string fallback = "") =>
        facts.TryGetValue(key, out var value) && value.Kind == FactKind.String ? value.StringValue : fallback;

    private static bool GetBool(IReadOnlyDictionary<string, FactValue> facts, string key) =>
        facts.TryGetValue(key, out var value) && value.Kind == FactKind.Bool && value.BoolValue;

    private readonly record struct ClarifyOutcome(bool Suspend, int S3Turns, IntentKind Intent, string Reason, bool ParseOk = true);
}

/// <summary>任务语义的确定性判定 — 动词/代码标记命中即视为任务；不做 LLM 兜底。</summary>
internal static class DToTTaskSignalDetector {
    private static readonly string[] TaskVerbs = [
        "实现", "添加", "新增", "修复", "重构", "迁移", "对齐", "删除", "优化", "支持",
        "改造", "补齐", "补充", "升级", "调整", "替换", "接入", "打通", "集成", "编写",
        "生成", "检查", "排查", "分析", "验证", "部署", "发布", "恢复", "引入",
    ];

    private static readonly string[] CodeMarkers = ["`", "/", ".cs", ".yml", ".yaml", ".json", ".md", "()", "=>", "csproj"];

    /// <summary>判断输入是否具有任务语义。</summary>
    /// <param name="input">用户输入。</param>
    /// <returns>是任务语义时返回 <see langword="true"/>。</returns>
    public static bool IsTask(string input) {
        if (string.IsNullOrWhiteSpace(input) || input.Trim().Length < 4) {
            return false;
        }

        return TaskVerbs.Any(verb => input.Contains(verb, StringComparison.Ordinal))
            || CodeMarkers.Any(marker => input.Contains(marker, StringComparison.Ordinal));
    }
}

/// <summary>把用户对三问的回复解析为意图枚举。</summary>
internal static class DToTIntentParser {
    /// <summary>解析回复。</summary>
    /// <param name="answer">用户回复。</param>
    /// <returns>意图；无法识别返回 <see cref="IntentKind.Unknown"/>。</returns>
    public static IntentKind Parse(string answer) {
        var text = answer.Trim();
        if (text.Length == 0) {
            return IntentKind.Unknown;
        }

        if (text[0] is '1') return IntentKind.Purpose;
        if (text[0] is '2') return IntentKind.Defect;
        if (text[0] is '3') return IntentKind.RequirementChange;

        if (Contains(text, "requirement_change", "需求", "变更", "调整", "扩展", "新增要求")) return IntentKind.RequirementChange;
        if (Contains(text, "defect", "缺陷", "bug", "不对", "错误", "失败", "异常", "修复")) return IntentKind.Defect;
        if (Contains(text, "purpose", "了解", "现状", "验证", "确认", "看看", "解释")) return IntentKind.Purpose;
        return IntentKind.Unknown;
    }

    private static bool Contains(string text, params string[] candidates) =>
        candidates.Any(candidate => text.Contains(candidate, StringComparison.OrdinalIgnoreCase));
}
