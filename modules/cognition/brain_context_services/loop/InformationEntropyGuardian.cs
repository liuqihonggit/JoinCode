namespace Core.Context;

/// <summary>
/// 信息熵减检测器 — 具名有序层链 + 串行漏斗式纵深防御
/// 层顺序由 <c>loop_detection.yml</c> 单一真相驱动，任一层触发即返回（不跑后续更昂贵的层）：
///   detect-chain: output-loop → logic-fingerprint
///   text-loop-chain: output-loop → logic-fingerprint → shannon-entropy
///   tool-call-chain: tool-call-sequence
/// 触发时通过 LoopDiagnosticJournal 记录追踪链，供医生模式回溯分析
/// </summary>
public sealed class InformationEntropyGuardian : ServiceEntity, IOutputLoopDetector, ILoopDetectionStrategy {
    private readonly OutputLoopDetector _outputLoopDetector;
    private readonly LogicFingerprintDetector _logicFingerprintDetector;
    private readonly ToolCallSequenceDetector _toolCallSequenceDetector;
    private readonly ShannonEntropyDetector _shannonEntropyDetector;
    private readonly LoopDiagnosticJournal _journal;
    private readonly ILogger? _logger;
    private readonly LoopDetectionData _data;
    private readonly FrozenDictionary<string, ILoopDetectionLayer> _layers;
    private readonly IReadOnlyList<ILoopDetectionLayer> _detectChain;
    private readonly IReadOnlyList<ILoopDetectionLayer> _textLoopChain;
    private readonly IReadOnlyList<ILoopDetectionLayer> _toolCallChain;

    private global::JoinCode.Abstractions.Ids.SessionId _sessionId = global::JoinCode.Abstractions.Ids.SessionId.Empty;
    private int _conversationTurn;
    private int _toolCallCount;
    private int _lastSbCheckLength;

    /// <summary>
    /// 初始化信息熵减检测器，可注入各层检测器实例和日志簿，未提供则按选项构造默认实现
    /// </summary>
    /// <param name="options">循环干预选项，null 时使用默认值</param>
    /// <param name="outputLoopDetector">输出循环检测器实例，null 时按选项构造</param>
    /// <param name="logicFingerprintDetector">逻辑指纹检测器实例，null 时按选项构造</param>
    /// <param name="toolCallSequenceDetector">工具调用序列检测器实例，null 时按选项构造</param>
    /// <param name="shannonEntropyDetector">Shannon 熵检测器实例，null 时按选项构造</param>
    /// <param name="journal">循环诊断日志簿实例，null 时构造默认实现</param>
    /// <param name="logger">可选日志记录器</param>
    public InformationEntropyGuardian(
        LoopInterventionOptions? options = null,
        OutputLoopDetector? outputLoopDetector = null,
        LogicFingerprintDetector? logicFingerprintDetector = null,
        ToolCallSequenceDetector? toolCallSequenceDetector = null,
        ShannonEntropyDetector? shannonEntropyDetector = null,
        LoopDiagnosticJournal? journal = null,
        ILogger? logger = null)
        : this(LoopDetectionData.Default, options, outputLoopDetector, logicFingerprintDetector, toolCallSequenceDetector, shannonEntropyDetector, journal, logger) {
    }

    /// <summary>测试用构造 — 可注入自定义层链与指纹配置数据。</summary>
    internal InformationEntropyGuardian(
        LoopDetectionData data,
        LoopInterventionOptions? options = null,
        OutputLoopDetector? outputLoopDetector = null,
        LogicFingerprintDetector? logicFingerprintDetector = null,
        ToolCallSequenceDetector? toolCallSequenceDetector = null,
        ShannonEntropyDetector? shannonEntropyDetector = null,
        LoopDiagnosticJournal? journal = null,
        ILogger? logger = null) {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        var opts = options ?? new LoopInterventionOptions();

        var ol = opts.OutputLoop;
        _outputLoopDetector = outputLoopDetector ?? new OutputLoopDetector(
            ol.WindowSize, ol.MinPatternLength, ol.MaxPatternLength,
            ol.RequiredRepeats, ol.CheckInterval, ol.CooldownChars);

        var lf = opts.LogicFingerprint;
        _logicFingerprintDetector = logicFingerprintDetector ?? new LogicFingerprintDetector(
            lf.FingerprintPrefixLen, lf.FingerprintSuffixLen, lf.WindowSize, lf.HitThreshold);

        var tc = opts.ToolCallSequence;
        _toolCallSequenceDetector = toolCallSequenceDetector ?? new ToolCallSequenceDetector(
            tc.WindowSize, tc.MinPatternLength, tc.RequiredRepeats);

        var se = opts.ShannonEntropy;
        _shannonEntropyDetector = shannonEntropyDetector ?? new ShannonEntropyDetector(
            se.WindowSize, se.DeclineThreshold, se.MinEntropyDelta, se.ConfirmationWindow);

        _journal = journal ?? new LoopDiagnosticJournal(logger: logger);
        _logger = logger;

        ILoopDetectionLayer[] layers = [
            new OutputLoopLayer(_outputLoopDetector),
            new LogicFingerprintLayer(_logicFingerprintDetector),
            new ShannonEntropyLayer(_shannonEntropyDetector),
            new ToolCallSequenceLayer(_toolCallSequenceDetector, _data),
        ];
        _layers = layers.ToFrozenDictionary(static layer => layer.Id, StringComparer.Ordinal);
        _detectChain = ResolveChain(data.DetectChain);
        _textLoopChain = ResolveChain(data.TextLoopChain);
        _toolCallChain = ResolveChain(data.ToolCallChain);
    }

    private IReadOnlyList<ILoopDetectionLayer> ResolveChain(IReadOnlyList<string> layerIds) {
        var chain = new ILoopDetectionLayer[layerIds.Count];
        for (var i = 0; i < layerIds.Count; i++) {
            var id = layerIds[i];
            if (!_layers.TryGetValue(id, out var layer)) {
                throw new InvalidOperationException($"[LOOP-CONFIG] 未知检测层 '{id}'");
            }
            chain[i] = layer;
        }
        return chain;
    }

    /// <summary>
    /// 设置当前会话上下文 — 供 QueryLoopMiddleware 在每轮开始时调用
    /// </summary>
    public void SetContext(SessionId sessionId, int conversationTurn, int toolCallCount) {
        _sessionId = sessionId;
        _conversationTurn = conversationTurn;
        _toolCallCount = toolCallCount;
    }

    /// <summary>
    /// IOutputLoopDetector.Detect — 按 detect-chain 串行评估，任一命中即返回
    /// 注意：ShannonEntropy 不参与 Detect，因为 Detect 传入的是累积文本（不断增长），熵趋势无意义
    /// </summary>
    public LoopDetectionResult Detect(string accumulatedText) {
        if (string.IsNullOrEmpty(accumulatedText))
            return LoopDetectionResult.NoLoop;

        _journal.Record("guardian_detect", _sessionId, _conversationTurn, _toolCallCount,
            new Dictionary<string, string> { ["text_len"] = accumulatedText.Length.ToString() });

        var hit = FindHit(_detectChain, new LoopEvaluationInput(LoopEvaluationMode.Detect, accumulatedText));
        if (hit is null)
            return LoopDetectionResult.NoLoop;

        _logger?.LogWarning("[InformationEntropyGuardian] {Layer} 检测触发: {Reason}", hit.LayerId, hit.Reason);
        _journal.OnLoopDetected(
            hit.JournalLayer, _sessionId, _conversationTurn, _toolCallCount,
            hit.TriggerCount,
            hit.JournalMessage,
            textSnippet: hit.TextSnippet);
        return hit.TextDetection ?? new LoopDetectionResult(true, hit.Reason, hit.TriggerCount, 0, hit.TriggerCount);
    }

    /// <summary>
    /// StringBuilder 重载 — 延迟 ToString() 直到通过最小长度和检查间隔门控。
    /// 避免每 token 对累积文本执行 O(n) 的 StringBuilder.ToString()。
    /// </summary>
    public LoopDetectionResult Detect(StringBuilder accumulatedText) {
        var len = accumulatedText.Length;
        if (len < MinDetectionLength)
            return LoopDetectionResult.NoLoop;

        if (len - _lastSbCheckLength < SbCheckInterval)
            return LoopDetectionResult.NoLoop;

        _lastSbCheckLength = len;
        return Detect(accumulatedText.ToString());
    }

    private static readonly int MinDetectionLength = FeatureFlagCatalog.GetInt("InformationEntropyGuardian.MinDetectionLength"); // yaml默认 100
    private static readonly int SbCheckInterval = FeatureFlagCatalog.GetInt("InformationEntropyGuardian.SbCheckInterval"); // yaml默认 50

    /// <summary>
    /// ILoopDetectionStrategy.TryGetTextLoop — 按 text-loop-chain 串行评估，命中即返回干预结果
    /// </summary>
    /// <param name="text">响应文本</param>
    /// <param name="result">检测到循环时的干预结果</param>
    /// <returns>检测到循环返回 true</returns>
    public bool TryGetTextLoop(string text, [NotNullWhen(true)] out LoopInterventionResult? result) {
        result = null;
        if (string.IsNullOrEmpty(text))
            return false;

        _journal.Record("guardian_check_text", _sessionId, _conversationTurn, _toolCallCount,
            new Dictionary<string, string> { ["text_len"] = text.Length.ToString() });

        var hit = FindHit(_textLoopChain, new LoopEvaluationInput(LoopEvaluationMode.TextLoop, text));
        if (hit is null)
            return false;

        _logger?.LogWarning("[InformationEntropyGuardian] TryGetTextLoop: {Layer} 触发: {Reason}", hit.LayerId, hit.Reason);
        _journal.OnLoopDetected(
            hit.JournalLayer, _sessionId, _conversationTurn, _toolCallCount,
            hit.TriggerCount,
            hit.JournalMessage,
            entropy: hit.CurrentEntropy,
            textSnippet: hit.TextSnippet);
        result = new LoopInterventionResult(hit.TriggerCount, 0, hit.Reason);
        return true;
    }

    /// <summary>
    /// ILoopDetectionStrategy.TryGetToolCallLoop — 按 tool-call-chain 评估
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <param name="arguments">工具参数</param>
    /// <param name="result">检测到循环时的干预结果</param>
    /// <returns>检测到循环返回 true</returns>
    public bool TryGetToolCallLoop(string toolName, Dictionary<string, JsonElement>? arguments, [NotNullWhen(true)] out LoopInterventionResult? result) {
        result = null;
        _journal.Record("guardian_check_tool", _sessionId, _conversationTurn, _toolCallCount,
            new Dictionary<string, string> { ["tool_name"] = toolName });

        var hit = FindHit(_toolCallChain, new LoopEvaluationInput(LoopEvaluationMode.ToolCall, string.Empty, toolName, arguments));
        if (hit is null)
            return false;

        _logger?.LogWarning("[InformationEntropyGuardian] TryGetToolCallLoop: {Layer} 触发: {Reason}", hit.LayerId, hit.Reason);
        _journal.OnLoopDetected(
            hit.JournalLayer, _sessionId, _conversationTurn, _toolCallCount,
            hit.TriggerCount,
            hit.JournalMessage);
        result = new LoopInterventionResult(hit.TriggerCount, 0, hit.Reason);
        return true;
    }

    private static LoopLayerHit? FindHit(IReadOnlyList<ILoopDetectionLayer> chain, LoopEvaluationInput input) {
        for (var i = 0; i < chain.Count; i++) {
            if (chain[i].TryEvaluate(input, out var hit))
                return hit;
        }
        return null;
    }

    /// <summary>
    /// 重置所有检测器内部状态
    /// </summary>
    public void Reset() {
        _outputLoopDetector.Reset();
        _logicFingerprintDetector.Reset();
        _toolCallSequenceDetector.Reset();
        _shannonEntropyDetector.Reset();
        _journal.Reset();
        _lastSbCheckLength = 0;
    }

    /// <summary>
    /// 当前输出循环触发次数
    /// </summary>
    public int LoopTriggerCount => _outputLoopDetector.LoopTriggerCount;

    /// <summary>
    /// 获取诊断日志簿 — 供 DiagnosticLogRecorder 写入 loop_anomaly 条目
    /// </summary>
    public LoopDiagnosticJournal Journal => _journal;

    /// <summary>
    /// 从工具调用参数中提取指纹 — 使用默认配置的 key 顺序与截断长度
    /// 格式: "toolName(key1=val1,key2=val2)"
    /// </summary>
    internal static string? BuildArgsFingerprint(string toolName, Dictionary<string, JsonElement>? arguments)
        => BuildArgsFingerprint(toolName, arguments, LoopDetectionData.Default);

    /// <summary>
    /// 从工具调用参数中提取指纹 — key 顺序、fallback 数量与截断长度由配置驱动
    /// </summary>
    internal static string? BuildArgsFingerprint(string toolName, Dictionary<string, JsonElement>? arguments, LoopDetectionData data) {
        if (arguments is null || arguments.Count == 0)
            return null;

        var parts = new List<string>();
        foreach (var key in data.ArgsKeyOrder) {
            if (arguments.TryGetValue(key, out var value)) {
                AddArgPart(parts, key, value, data.ArgsValueMaxLength);
            }
        }

        if (parts.Count == 0) {
            foreach (var kvp in arguments.Take(data.ArgsFallbackCount)) {
                AddArgPart(parts, kvp.Key, kvp.Value, data.ArgsValueMaxLength);
            }
        }

        return parts.Count > 0 ? $"{toolName}({string.Join(",", parts)})" : null;
    }

    private static void AddArgPart(List<string> parts, string key, JsonElement value, int maxLength) {
        var str = value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : value.GetRawText();
        if (str.Length > maxLength) {
            str = (char.IsLowSurrogate(str[maxLength]) && char.IsHighSurrogate(str[maxLength - 1])
                ? str[..(maxLength - 1)]
                : str[..maxLength]) + "...";
        }
        parts.Add($"{key}={str}");
    }
}