namespace Tools.Handlers;

/// <summary>
/// 进程内工具重试失败台账（DSG064 §13.3 P7）— 按 <c>WaitKey</c>（缺省 <c>tool:&lt;name&gt;</c>）记录瞬态失败 / 耗尽 / 成功。
/// <para>
/// 目的：AI 在「重试耗尽后想再试一次」或「准备调大重试上限」前，能从文案里直接看到该目标之前失败过几次、
/// 上次尝试了几次，得到可操作的建议（<c>_retry_max_attempts=5</c> / <c>_retry="none"</c>），而不是盲猜。
/// 有界：窗口 <c>ToolTaskRetry.LedgerWindowMs</c>、上限 <c>ToolTaskRetry.LedgerMaxEntries</c>；仅进程内，不落盘。
/// 并发模型：不可变条目 + <see cref="ConcurrentDictionary{TKey,TValue}"/> CAS（ADR 并发规范禁显式锁）。
/// </para>
/// </summary>
public sealed class ToolRetryLedger : IToolRetryLedger {
    private sealed record LedgerEntry(
        int FailureStreak, int ExhaustedCount, int LastAttempts, string? LastError, DateTimeOffset UpdatedAt);

    private readonly ConcurrentDictionary<string, LedgerEntry> _entries = new(StringComparer.Ordinal);

    private static TimeSpan Window => TimeSpan.FromMilliseconds(Math.Max(1000, FeatureFlagCatalog.GetInt("ToolTaskRetry.LedgerWindowMs")));

    private static int MaxEntries => Math.Max(8, FeatureFlagCatalog.GetInt("ToolTaskRetry.LedgerMaxEntries"));

    /// <inheritdoc />
    public void RecordTransientFailure(string? waitKey, string toolName, string errorCode) {
        var now = DateTimeOffset.UtcNow;
        var key = KeyOf(waitKey, toolName);
        _entries.AddOrUpdate(
            key,
            _ => new LedgerEntry(1, 0, 0, errorCode, now),
            (_, current) => {
                var live = IsLive(current, now) ? current : null;
                return new LedgerEntry(
                    (live?.FailureStreak ?? 0) + 1, live?.ExhaustedCount ?? 0, live?.LastAttempts ?? 0, errorCode, now);
            });
        Trim(now);
    }

    /// <inheritdoc />
    public void RecordRetryExhausted(string? waitKey, string toolName, int attempts, string lastError) {
        var now = DateTimeOffset.UtcNow;
        var key = KeyOf(waitKey, toolName);
        var shortened = Shorten(lastError);
        _entries.AddOrUpdate(
            key,
            _ => new LedgerEntry(1, 1, Math.Max(1, attempts), shortened, now),
            (_, current) => {
                var live = IsLive(current, now) ? current : null;
                return new LedgerEntry(
                    (live?.FailureStreak ?? 0) + 1, (live?.ExhaustedCount ?? 0) + 1, Math.Max(1, attempts), shortened, now);
            });
        Trim(now);
    }

    /// <inheritdoc />
    public void RecordSuccess(string? waitKey, string toolName) => _entries.TryRemove(KeyOf(waitKey, toolName), out _);

    /// <inheritdoc />
    public bool TryGetAdvice(string? waitKey, string toolName, [NotNullWhen(true)] out ToolRetryAdvice? advice) {
        var now = DateTimeOffset.UtcNow;
        var key = KeyOf(waitKey, toolName);
        if (!_entries.TryGetValue(key, out var entry) || !IsLive(entry, now)) {
            _entries.TryRemove(key, out _);
            advice = null;
            return false;
        }
        advice = entry.ExhaustedCount > 0 ? BuildExhaustedAdvice(entry) : BuildTransientAdvice(entry);
        return true;
    }

    private static ToolRetryAdvice BuildExhaustedAdvice(LedgerEntry entry) {
        var text = $"该目标此前已因瞬态失败耗尽重试 {entry.ExhaustedCount} 次（最近：已尝试 {entry.LastAttempts} 次，{entry.LastError}）。"
            + $"本次默认仍会自动重试；如需更稳可带 {ToolCallProtocol.RetryMaxAttemptsKey}=5（1~{ToolCallProtocol.MaxOverrideAttempts}）提高本次上限，"
            + $"或带 {ToolCallProtocol.RetryKey}=\"{ToolCallProtocol.RetryNone}\" 只试一次。";
        return new ToolRetryAdvice(entry.FailureStreak, entry.ExhaustedCount, entry.LastAttempts, entry.LastError, text);
    }

    private static ToolRetryAdvice BuildTransientAdvice(LedgerEntry entry) {
        var text = $"该目标最近发生 {entry.FailureStreak} 次瞬态失败（最近：{entry.LastError}），托管层会继续自动重试；"
            + $"也可带 {ToolCallProtocol.RetryKey}=\"{ToolCallProtocol.RetryNone}\" 关闭本次重试。";
        return new ToolRetryAdvice(entry.FailureStreak, 0, entry.LastAttempts, entry.LastError, text);
    }

    private static bool IsLive(LedgerEntry entry, DateTimeOffset now) => now - entry.UpdatedAt <= Window;

    private void Trim(DateTimeOffset now) {
        if (_entries.Count <= MaxEntries) return;
        var window = Window;
        foreach (var pair in _entries) {
            if (now - pair.Value.UpdatedAt > window)
                _entries.TryRemove(pair.Key, out _);
        }
        while (_entries.Count > MaxEntries) {
            string? oldestKey = null;
            var oldestAt = DateTimeOffset.MaxValue;
            foreach (var pair in _entries) {
                if (pair.Value.UpdatedAt >= oldestAt) continue;
                oldestAt = pair.Value.UpdatedAt;
                oldestKey = pair.Key;
            }
            if (oldestKey is null || !_entries.TryRemove(oldestKey, out _)) break;
        }
    }

    private static string KeyOf(string? waitKey, string toolName) =>
        string.IsNullOrWhiteSpace(waitKey) ? "tool:" + toolName : waitKey;

    private static string Shorten(string? error) {
        if (string.IsNullOrWhiteSpace(error)) return "未知错误";
        var singleLine = error.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length <= 80 ? singleLine : singleLine[..80] + "…";
    }
}