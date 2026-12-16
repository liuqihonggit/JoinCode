namespace Core.Query.Perception;

/// <summary>
/// 单个句柄的提示记账 — 间隔提示与阈值升级的唯一判定点（ADR 0217）。
/// <para>只记录“已经提示过什么”，不持有任何后台句柄，不参与执行权。</para>
/// </summary>
internal sealed class PerceptionNoticeLedger {
    private sealed class Entry {
        /// <summary>上次提示时的活跃时长。</summary>
        public TimeSpan LastActive { get; set; }

        /// <summary>上次提示的墙钟时刻。</summary>
        public DateTimeOffset LastRenderedAt { get; set; }

        /// <summary>是否已越过首次告警阈值。</summary>
        public bool Warned { get; set; }
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>
    /// 判断一个运行中句柄本轮是否需要提示。
    /// </summary>
    /// <param name="handle">运行中句柄。</param>
    /// <param name="renotify">重复提示间隔（活跃时长优先）。</param>
    /// <param name="warning">首次告警阈值（活跃时长）。</param>
    /// <param name="now">当前时刻（墙钟兜底）。</param>
    /// <returns>需要提示返回 true。</returns>
    public bool ShouldRender(PerceptionHandle handle, TimeSpan renotify, TimeSpan warning, DateTimeOffset now) {
        if (!_entries.TryGetValue(handle.HandleId, out var entry)) {
            return true;
        }

        if (handle.ActiveElapsed >= warning && !entry.Warned) {
            return true;
        }

        if (handle.ActiveElapsed > entry.LastActive && handle.ActiveElapsed - entry.LastActive >= renotify) {
            return true;
        }

        return now - entry.LastRenderedAt >= renotify;
    }

    /// <summary>
    /// 记录一组句柄已经提示过。
    /// </summary>
    /// <param name="handles">已渲染句柄。</param>
    /// <param name="warning">告警阈值。</param>
    /// <param name="now">当前时刻。</param>
    public void Mark(IEnumerable<PerceptionHandle> handles, TimeSpan warning, DateTimeOffset now) {
        foreach (var handle in handles) {
            if (!_entries.TryGetValue(handle.HandleId, out var entry)) {
                entry = new Entry();
                _entries[handle.HandleId] = entry;
            }

            entry.LastActive = handle.ActiveElapsed;
            entry.LastRenderedAt = now;
            if (handle.ActiveElapsed >= warning) {
                entry.Warned = true;
            }
        }
    }

    /// <summary>
    /// 清掉已不在运行中的句柄记账 — 防止句柄 ID 复用把旧计时带到新实例。
    /// </summary>
    /// <param name="handles">当前运行中句柄。</param>
    public void RetainOnly(IEnumerable<PerceptionHandle> handles) {
        var alive = new HashSet<string>(handles.Select(handle => handle.HandleId), StringComparer.Ordinal);
        foreach (var key in _entries.Keys.Where(key => !alive.Contains(key)).ToList()) {
            _entries.Remove(key);
        }
    }
}