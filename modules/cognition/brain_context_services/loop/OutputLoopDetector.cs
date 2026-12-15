namespace Core.Context;

/// <summary>
/// 输出循环检测器 — 检测累积文本尾部是否存在重复模式循环
/// 通过尾部子串重复次数判定循环，配合冷却期避免重复触发
/// </summary>
public sealed partial class OutputLoopDetector : IOutputLoopDetector {
    private readonly int _windowSize;
    private readonly int _minPatternLength;
    private readonly int _maxPatternLength;
    private readonly int _requiredRepeats;
    private readonly int _checkInterval;
    private readonly int _cooldownChars;
    private int _lastCheckedLength;
    private int _cooldownStartLength;
    private int _loopTriggerCount;
    private bool _inCooldown;

    /// <summary>
    /// 初始化输出循环检测器，指定检测窗口大小、模式长度范围、重复次数阈值、检查间隔和冷却期字符数。
    /// </summary>
    public OutputLoopDetector(
        int? windowSize = null,
        int? minPatternLength = null,
        int? maxPatternLength = null,
        int? requiredRepeats = null,
        int? checkInterval = null,
        int? cooldownChars = null) {
        var effectiveWindowSize = windowSize ?? FeatureFlagCatalog.GetInt("OutputLoopDetector.WindowSize");
        var effectiveMinPatternLength = minPatternLength ?? FeatureFlagCatalog.GetInt("OutputLoopDetector.MinPatternLength");
        var effectiveMaxPatternLength = maxPatternLength ?? FeatureFlagCatalog.GetInt("OutputLoopDetector.MaxPatternLength");
        var effectiveRequiredRepeats = requiredRepeats ?? FeatureFlagCatalog.GetInt("OutputLoopDetector.RequiredRepeats");
        var effectiveCheckInterval = checkInterval ?? FeatureFlagCatalog.GetInt("OutputLoopDetector.CheckInterval");
        var effectiveCooldownChars = cooldownChars ?? FeatureFlagCatalog.GetInt("OutputLoopDetector.CooldownChars");
        ArgumentOutOfRangeException.ThrowIfLessThan(effectiveWindowSize, 100);
        ArgumentOutOfRangeException.ThrowIfLessThan(effectiveMinPatternLength, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(effectiveMinPatternLength, effectiveMaxPatternLength);
        ArgumentOutOfRangeException.ThrowIfLessThan(effectiveRequiredRepeats, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(effectiveCheckInterval, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(effectiveCooldownChars, 0);

        _windowSize = effectiveWindowSize;
        _minPatternLength = effectiveMinPatternLength;
        _maxPatternLength = effectiveMaxPatternLength;
        _requiredRepeats = effectiveRequiredRepeats;
        _checkInterval = effectiveCheckInterval;
        _cooldownChars = effectiveCooldownChars;
    }

    /// <summary>
    /// 检测累积文本尾部是否存在重复模式循环
    /// </summary>
    /// <param name="accumulatedText">累积的输出文本</param>
    /// <returns>循环检测结果，包含是否触发、重复模式、重复次数等</returns>
    public LoopDetectionResult Detect(string accumulatedText) {
        if (string.IsNullOrEmpty(accumulatedText))
            return LoopDetectionResult.NoLoop;

        var len = accumulatedText.Length;
        if (len < _minPatternLength * _requiredRepeats)
            return LoopDetectionResult.NoLoop;

        if (len - _lastCheckedLength < _checkInterval)
            return LoopDetectionResult.NoLoop;

        _lastCheckedLength = len;

        if (_inCooldown) {
            if (len - _cooldownStartLength >= _cooldownChars)
                _inCooldown = false;
            else
                return LoopDetectionResult.NoLoop;
        }

        var tailLen = Math.Min(len, _windowSize);
        var tailStart = len - tailLen;
        var maxCheckablePattern = Math.Min(_maxPatternLength, tailLen / _requiredRepeats);

        for (var patternLen = maxCheckablePattern; patternLen >= _minPatternLength; patternLen--) {
            var patternStart = len - patternLen;
            var pattern = accumulatedText[patternStart..];
            var repeatCount = 1;
            var pos = patternStart;

            while (pos >= patternLen) {
                var prevStart = pos - patternLen;
                if (accumulatedText[prevStart..pos] == pattern) {
                    repeatCount++;
                    pos = prevStart;
                } else {
                    break;
                }
            }

            if (repeatCount >= _requiredRepeats) {
                var loopStartIndex = pos;
                if (loopStartIndex < tailStart)
                    loopStartIndex = tailStart;

                _loopTriggerCount++;
                _cooldownStartLength = len;
                _inCooldown = true;

                return new LoopDetectionResult(
                    true, pattern, repeatCount, loopStartIndex,
                    LoopTriggerCount: _loopTriggerCount);
            }
        }

        return LoopDetectionResult.NoLoop;
    }

    /// <summary>
    /// StringBuilder 重载 — 延迟 ToString() 直到通过检查间隔门控，避免每 token O(n) 拷贝。
    /// </summary>
    public LoopDetectionResult Detect(StringBuilder accumulatedText) {
        var len = accumulatedText.Length;
        if (len < _minPatternLength * _requiredRepeats)
            return LoopDetectionResult.NoLoop;

        if (len - _lastCheckedLength < _checkInterval)
            return LoopDetectionResult.NoLoop;

        return Detect(accumulatedText.ToString());
    }

    /// <summary>
    /// 重置检测器内部状态，用于开始新一轮检测。
    /// </summary>
    public void Reset() {
        _lastCheckedLength = 0;
        _cooldownStartLength = 0;
        _loopTriggerCount = 0;
        _inCooldown = false;
    }

    /// <summary>
    /// 获取当前任务循环触发次数（供漏斗机制和TODO表联动使用）。
    /// </summary>
    public int LoopTriggerCount => _loopTriggerCount;
}