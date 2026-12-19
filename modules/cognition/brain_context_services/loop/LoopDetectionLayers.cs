namespace Core.Context;

/// <summary>循环检测评估模式。</summary>
internal enum LoopEvaluationMode {
    /// <summary>累积输出检测（不含 Shannon 熵）</summary>
    Detect,
    /// <summary>文本响应检测（含 Shannon 熵）</summary>
    TextLoop,
    /// <summary>工具调用序列检测</summary>
    ToolCall,
}

/// <summary>循环检测层输入。</summary>
/// <param name="Mode">评估模式。</param>
/// <param name="Text">待检测文本。</param>
/// <param name="ToolName">工具名称（仅工具调用模式）。</param>
/// <param name="Arguments">工具参数（仅工具调用模式）。</param>
internal sealed record LoopEvaluationInput(
    LoopEvaluationMode Mode,
    string Text,
    string? ToolName = null,
    Dictionary<string, JsonElement>? Arguments = null);

/// <summary>单个检测层命中结果。</summary>
/// <param name="LayerId">配置层 id。</param>
/// <param name="JournalLayer">诊断日志层名。</param>
/// <param name="Reason">干预原因文案。</param>
/// <param name="JournalMessage">诊断日志消息。</param>
/// <param name="TriggerCount">触发计数。</param>
/// <param name="CurrentEntropy">当前熵（Shannon 层）。</param>
/// <param name="TextSnippet">诊断文本片段。</param>
/// <param name="TextDetection">Detect 模式下的原始检测结果。</param>
internal sealed record LoopLayerHit(
    string LayerId,
    string JournalLayer,
    string Reason,
    string JournalMessage,
    int TriggerCount,
    double? CurrentEntropy = null,
    string? TextSnippet = null,
    LoopDetectionResult? TextDetection = null);

/// <summary>具名循环检测层 — 按配置顺序串行评估，任一命中即停。</summary>
internal interface ILoopDetectionLayer {
    /// <summary>层 id（与 loop_detection.yml 一致）。</summary>
    string Id { get; }

    /// <summary>尝试评估当前输入；命中返回 true 并输出命中详情。</summary>
    /// <param name="input">评估输入。</param>
    /// <param name="hit">命中详情。</param>
    bool TryEvaluate(LoopEvaluationInput input, [NotNullWhen(true)] out LoopLayerHit? hit);
}

/// <summary>Layer1：输出文本重复模式检测。</summary>
internal sealed class OutputLoopLayer : ILoopDetectionLayer {
    private readonly OutputLoopDetector _detector;

    /// <summary>构造输出循环层。</summary>
    /// <param name="detector">输出循环检测器。</param>
    public OutputLoopLayer(OutputLoopDetector detector) {
        _detector = detector;
    }

    /// <inheritdoc/>
    public string Id => "output-loop";

    /// <inheritdoc/>
    public bool TryEvaluate(LoopEvaluationInput input, [NotNullWhen(true)] out LoopLayerHit? hit) {
        hit = null;
        if (input.Mode == LoopEvaluationMode.ToolCall || string.IsNullOrEmpty(input.Text)) {
            return false;
        }

        var result = _detector.Detect(input.Text);
        if (!result.IsLoopDetected) {
            return false;
        }

        var reason = $"输出文本循环(重复{result.RepeatCount}次)";
        hit = new LoopLayerHit(
            Id,
            "OutputLoop",
            reason,
            reason,
            result.LoopTriggerCount,
            TextSnippet: result.RepeatedPattern,
            TextDetection: result);
        return true;
    }
}

/// <summary>Layer2：逻辑指纹循环检测。</summary>
internal sealed class LogicFingerprintLayer : ILoopDetectionLayer {
    private readonly LogicFingerprintDetector _detector;

    /// <summary>构造逻辑指纹层。</summary>
    /// <param name="detector">逻辑指纹检测器。</param>
    public LogicFingerprintLayer(LogicFingerprintDetector detector) {
        _detector = detector;
    }

    /// <inheritdoc/>
    public string Id => "logic-fingerprint";

    /// <inheritdoc/>
    public bool TryEvaluate(LoopEvaluationInput input, [NotNullWhen(true)] out LoopLayerHit? hit) {
        hit = null;
        if (input.Mode == LoopEvaluationMode.ToolCall || string.IsNullOrEmpty(input.Text)) {
            return false;
        }

        var result = _detector.Record(input.Text);
        if (!result.IsLoopDetected) {
            return false;
        }

        var reason = input.Mode == LoopEvaluationMode.Detect
            ? $"逻辑指纹循环(指纹={result.Fingerprint},命中{result.HitCount}次)"
            : $"逻辑指纹循环(命中{result.HitCount}次)";
        var detection = input.Mode == LoopEvaluationMode.Detect
            ? new LoopDetectionResult(true, reason, result.HitCount, 0, result.TriggerCount)
            : null;
        hit = new LoopLayerHit(
            Id,
            "LogicFingerprint",
            reason,
            reason,
            result.TriggerCount,
            TextSnippet: input.Mode == LoopEvaluationMode.TextLoop ? input.Text : null,
            TextDetection: detection);
        return true;
    }
}

/// <summary>Layer3：Shannon 信息熵持续下降检测（仅文本循环链）。</summary>
internal sealed class ShannonEntropyLayer : ILoopDetectionLayer {
    private readonly ShannonEntropyDetector _detector;

    /// <summary>构造 Shannon 熵层。</summary>
    /// <param name="detector">Shannon 熵检测器。</param>
    public ShannonEntropyLayer(ShannonEntropyDetector detector) {
        _detector = detector;
    }

    /// <inheritdoc/>
    public string Id => "shannon-entropy";

    /// <inheritdoc/>
    public bool TryEvaluate(LoopEvaluationInput input, [NotNullWhen(true)] out LoopLayerHit? hit) {
        hit = null;
        if (input.Mode != LoopEvaluationMode.TextLoop || string.IsNullOrEmpty(input.Text)) {
            return false;
        }

        var result = _detector.Record(input.Text);
        if (!result.IsLoopDetected) {
            return false;
        }

        var reason = $"信息熵减循环(熵={result.CurrentEntropy:F3},连续下降{result.DeclineStreak}轮)";
        hit = new LoopLayerHit(
            Id,
            "ShannonEntropy",
            reason,
            reason,
            result.TriggerCount,
            CurrentEntropy: result.CurrentEntropy,
            TextSnippet: input.Text);
        return true;
    }
}

/// <summary>工具调用序列层：工具名 + 参数指纹循环检测。</summary>
internal sealed class ToolCallSequenceLayer : ILoopDetectionLayer {
    private readonly ToolCallSequenceDetector _detector;
    private readonly LoopDetectionData _data;

    /// <summary>构造工具调用序列层。</summary>
    /// <param name="detector">工具调用序列检测器。</param>
    /// <param name="data">指纹配置数据。</param>
    public ToolCallSequenceLayer(ToolCallSequenceDetector detector, LoopDetectionData data) {
        _detector = detector;
        _data = data;
    }

    /// <inheritdoc/>
    public string Id => "tool-call-sequence";

    /// <inheritdoc/>
    public bool TryEvaluate(LoopEvaluationInput input, [NotNullWhen(true)] out LoopLayerHit? hit) {
        hit = null;
        if (input.Mode != LoopEvaluationMode.ToolCall || string.IsNullOrEmpty(input.ToolName)) {
            return false;
        }

        var argsFingerprint = InformationEntropyGuardian.BuildArgsFingerprint(input.ToolName, input.Arguments, _data);
        var result = _detector.Record(input.ToolName, argsFingerprint);
        if (!result.IsLoopDetected) {
            return false;
        }

        var reason = result.RepeatedPattern ?? "工具调用序列循环";
        hit = new LoopLayerHit(
            Id,
            "ToolCallSequence",
            reason,
            reason,
            result.TriggerCount);
        return true;
    }
}