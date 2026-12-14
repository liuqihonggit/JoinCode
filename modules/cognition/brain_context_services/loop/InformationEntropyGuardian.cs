namespace Core.Context;

/// <summary>
/// 信息熵减检测器 — 串行漏斗式纵深防御
/// 检测器按成本从低到高串行运行,任一触发即返回(不跑后续更昂贵的检测器):
///   Layer1: OutputLoopDetector      — 输出文本重复模式（尾部子串重复,最廉价）
///   Layer2: LogicFingerprintDetector — 逻辑指纹循环（前缀+后缀hash,中等）
///   Layer3: ToolCallSequenceDetector — 工具调用序列循环（工具名+参数指纹重复,中等）
///   Layer4: ShannonEntropyDetector   — Shannon信息熵持续下降（字符分布趋于集中,最昂贵）
/// 触发时通过 LoopDiagnosticJournal 记录追踪链，供医生模式回溯分析
/// </summary>
public sealed class InformationEntropyGuardian : ServiceEntity, IOutputLoopDetector, ILoopDetectionStrategy {
    private readonly OutputLoopDetector _outputLoopDetector;
    private readonly LogicFingerprintDetector _logicFingerprintDetector;
    private readonly ToolCallSequenceDetector _toolCallSequenceDetector;
    private readonly ShannonEntropyDetector _shannonEntropyDetector;
    private readonly LoopDiagnosticJournal _journal;
    private readonly ILogger? _logger;

    private string _sessionId = "";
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
        ILogger? logger = null) {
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
    }

    /// <summary>
    /// 设置当前会话上下文 — 供 QueryLoopMiddleware 在每轮开始时调用
    /// </summary>
    public void SetContext(string sessionId, int conversationTurn, int toolCallCount) {
        _sessionId = sessionId;
        _conversationTurn = conversationTurn;
        _toolCallCount = toolCallCount;
    }

    /// <summary>
    /// IOutputLoopDetector.Detect — 串行漏斗: OutputLoop(廉价)→LogicFingerprint(中等),任一触发即返回
    /// 注意：ShannonEntropy 不参与 Detect，因为 Detect 传入的是累积文本（不断增长），熵趋势无意义
    /// </summary>
    public LoopDetectionResult Detect(string accumulatedText) {
        if (string.IsNullOrEmpty(accumulatedText))
            return LoopDetectionResult.NoLoop;

        _journal.Record("guardian_detect", _sessionId, _conversationTurn, _toolCallCount,
            new Dictionary<string, string> { ["text_len"] = accumulatedText.Length.ToString() });

        var outputResult = _outputLoopDetector.Detect(accumulatedText);
        if (outputResult.IsLoopDetected) {
            _logger?.LogWarning("[InformationEntropyGuardian] OutputLoop 检测触发: 重复{Count}次, 模式长度={Len}",
                outputResult.RepeatCount, outputResult.RepeatedPattern?.Length ?? 0);
            _journal.OnLoopDetected(
                "OutputLoop", _sessionId, _conversationTurn, _toolCallCount,
                outputResult.LoopTriggerCount,
                $"输出文本循环(重复{outputResult.RepeatCount}次)",
                textSnippet: outputResult.RepeatedPattern);
            return outputResult;
        }

        var fpResult = _logicFingerprintDetector.Record(accumulatedText);
        if (fpResult.IsLoopDetected) {
            _logger?.LogWarning("[InformationEntropyGuardian] LogicFingerprint 检测触发: 指纹={FP}, 命中{Count}次",
                fpResult.Fingerprint, fpResult.HitCount);
            _journal.OnLoopDetected(
                "LogicFingerprint", _sessionId, _conversationTurn, _toolCallCount,
                fpResult.TriggerCount,
                $"逻辑指纹循环(指纹={fpResult.Fingerprint},命中{fpResult.HitCount}次)");
            return new LoopDetectionResult(
                true,
                $"逻辑指纹循环(指纹={fpResult.Fingerprint},命中{fpResult.HitCount}次)",
                fpResult.HitCount,
                0,
                fpResult.TriggerCount);
        }

        return LoopDetectionResult.NoLoop;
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
    /// ILoopDetectionStrategy.TryGetTextLoop — 串行漏斗: OutputLoop(廉价)→LogicFingerprint(中等)→ShannonEntropy(昂贵)
    /// 前面触发就不跑后续更昂贵的检测器,降低平均检测成本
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

        var outputResult = _outputLoopDetector.Detect(text);
        if (outputResult.IsLoopDetected) {
            _logger?.LogWarning("[InformationEntropyGuardian] TryGetTextLoop: OutputLoop 触发: 重复{Count}次",
                outputResult.RepeatCount);
            _journal.OnLoopDetected(
                "OutputLoop", _sessionId, _conversationTurn, _toolCallCount,
                outputResult.LoopTriggerCount,
                $"输出文本循环(重复{outputResult.RepeatCount}次)",
                textSnippet: outputResult.RepeatedPattern);
            result = new LoopInterventionResult(
                outputResult.LoopTriggerCount,
                0,
                $"输出文本循环(重复{outputResult.RepeatCount}次)");
            return true;
        }

        var fpResult = _logicFingerprintDetector.Record(text);
        if (fpResult.IsLoopDetected) {
            _logger?.LogWarning("[InformationEntropyGuardian] TryGetTextLoop: LogicFingerprint 触发: 指纹={FP}, 命中{Count}次",
                fpResult.Fingerprint, fpResult.HitCount);
            _journal.OnLoopDetected(
                "LogicFingerprint", _sessionId, _conversationTurn, _toolCallCount,
                fpResult.TriggerCount,
                $"逻辑指纹循环(命中{fpResult.HitCount}次)",
                textSnippet: text);
            result = new LoopInterventionResult(
                fpResult.TriggerCount,
                0,
                $"逻辑指纹循环(命中{fpResult.HitCount}次)");
            return true;
        }

        var entropyResult = _shannonEntropyDetector.Record(text);
        if (entropyResult.IsLoopDetected) {
            _logger?.LogWarning("[InformationEntropyGuardian] TryGetTextLoop: ShannonEntropy 触发: 熵={Entropy:F3}, 连续下降{Streak}轮",
                entropyResult.CurrentEntropy, entropyResult.DeclineStreak);
            _journal.OnLoopDetected(
                "ShannonEntropy", _sessionId, _conversationTurn, _toolCallCount,
                entropyResult.TriggerCount,
                $"信息熵减循环(熵={entropyResult.CurrentEntropy:F3},连续下降{entropyResult.DeclineStreak}轮)",
                entropy: entropyResult.CurrentEntropy,
                textSnippet: text);
            result = new LoopInterventionResult(
                entropyResult.TriggerCount,
                0,
                $"信息熵减循环(熵={entropyResult.CurrentEntropy:F3},连续下降{entropyResult.DeclineStreak}轮)");
            return true;
        }

        return false;
    }

    /// <summary>
    /// ILoopDetectionStrategy.TryGetToolCallLoop — 运行 ToolCallSequence 检测
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <param name="arguments">工具参数</param>
    /// <param name="result">检测到循环时的干预结果</param>
    /// <returns>检测到循环返回 true</returns>
    public bool TryGetToolCallLoop(string toolName, Dictionary<string, JsonElement>? arguments, [NotNullWhen(true)] out LoopInterventionResult? result) {
        result = null;
        _journal.Record("guardian_check_tool", _sessionId, _conversationTurn, _toolCallCount,
            new Dictionary<string, string> { ["tool_name"] = toolName });

        var argsFingerprint = BuildArgsFingerprint(toolName, arguments);
        var seqResult = _toolCallSequenceDetector.Record(toolName, argsFingerprint);

        if (seqResult.IsLoopDetected) {
            _logger?.LogWarning("[InformationEntropyGuardian] TryGetToolCallLoop: ToolCallSequence 触发: {Pattern}, 重复{Count}次, 参数匹配={ArgsMatch}",
                seqResult.RepeatedPattern, seqResult.RepeatCount, seqResult.ArgsMatched);
            _journal.OnLoopDetected(
                "ToolCallSequence", _sessionId, _conversationTurn, _toolCallCount,
                seqResult.TriggerCount,
                seqResult.RepeatedPattern ?? "工具调用序列循环");
            result = new LoopInterventionResult(
                seqResult.TriggerCount,
                0,
                seqResult.RepeatedPattern ?? "工具调用序列循环");
            return true;
        }

        return false;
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
    /// 从工具调用参数中提取指纹 — 取关键参数值拼接
    /// 格式: "toolName(key1=val1,key2=val2)"
    /// </summary>
    internal static string? BuildArgsFingerprint(string toolName, Dictionary<string, JsonElement>? arguments) {
        if (arguments is null || arguments.Count == 0)
            return null;

        var keys = new[] { "file_path", "path", "pattern", "query", "command", "directory", "url", "name", "id" };

        var parts = new List<string>();
        foreach (var key in keys) {
            if (arguments.TryGetValue(key, out var value)) {
                var str = value.ValueKind == JsonValueKind.String
                    ? value.GetString() ?? ""
                    : value.GetRawText();
                if (str.Length > 50)
                    str = (char.IsLowSurrogate(str[50]) && char.IsHighSurrogate(str[49]) ? str[..49] : str[..50]) + "...";
                parts.Add($"{key}={str}");
            }
        }

        if (parts.Count == 0) {
            foreach (var kvp in arguments.Take(2)) {
                var str = kvp.Value.ValueKind == JsonValueKind.String
                    ? kvp.Value.GetString() ?? ""
                    : kvp.Value.GetRawText();
                if (str.Length > 50)
                    str = (char.IsLowSurrogate(str[50]) && char.IsHighSurrogate(str[49]) ? str[..49] : str[..50]) + "...";
                parts.Add($"{kvp.Key}={str}");
            }
        }

        return parts.Count > 0 ? $"{toolName}({string.Join(",", parts)})" : null;
    }
}