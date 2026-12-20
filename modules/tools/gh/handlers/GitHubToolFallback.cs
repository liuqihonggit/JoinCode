namespace McpToolDispatch;

/// <summary>
/// GitHub 工具解析降级助手 — 保持原有回退返回值不变，同时输出结构化诊断与模型可见降级标记。
/// <para>诊断行始终写 Diag；模型可见标记通过调用级 <see cref="AsyncLocal{T}"/> 作用域收集，
/// 由 <see cref="GitHubToolFallbackScope.Complete"/> 或 <see cref="DecorateOutput"/> 追加到最终文本，
/// 不改变 summarizer 直接调用返回原始 JSON 的既有契约（DSG067 / ADR 0232）。</para>
/// </summary>
internal static class GitHubToolFallback {
    private static readonly AsyncLocal<List<GitHubDegradation>?> ActiveRecords = new();

    /// <summary>开始一次调用级降级收集作用域（可嵌套，Dispose 恢复外层）。</summary>
    /// <returns>作用域句柄。</returns>
    internal static GitHubToolFallbackScope BeginScope() => new(ActiveRecords.Value);

    /// <summary>把当前作用域已收集的降级标记追加到输出末尾；无记录时逐字符原样返回。</summary>
    /// <param name="output">工具输出文本。</param>
    /// <returns>可能带模型可见降级标记的输出。</returns>
    internal static string DecorateOutput(string output) {
        var records = ActiveRecords.Value;
        return records is null || records.Count == 0 ? output : AppendMarker(output, records);
    }

    /// <summary>记录一次降级并原样返回 JSON（解析失败回退原始响应）。</summary>
    /// <param name="operation">发生降级的操作名。</param>
    /// <param name="json">原始 JSON 文本。</param>
    /// <param name="ex">捕获到的异常。</param>
    /// <returns>原样返回 <paramref name="json"/>。</returns>
    internal static string RawJson(string operation, string json, Exception ex) {
        Record(operation, "raw-json", ex);
        return json;
    }

    /// <summary>输出结构化降级诊断行（op/category/error/reason）并记入当前调用作用域。</summary>
    /// <param name="operation">操作名。</param>
    /// <param name="category">降级分类（raw-json/empty/null/ignore/raw-body）。</param>
    /// <param name="ex">捕获到的异常。</param>
    internal static void Record(string operation, string category, Exception ex) {
        Diag.WriteLine($"[GH-TOOL] degraded op={operation} category={category} error={ex.GetType().Name} reason={ex.Message}");
        ActiveRecords.Value?.Add(new GitHubDegradation(operation, category, ex.GetType().Name, ex.Message));
    }

    private static string AppendMarker(string output, IEnumerable<GitHubDegradation> records) {
        var details = records
            .Select(static r => $"{r.Operation}/{r.Category} error={r.Error} reason={r.Reason}")
            .Distinct(StringComparer.Ordinal);
        return output + "\n\n[⚠ 工具降级] GitHub 响应解析或筛选失败，以上为回退后的原始内容（" +
               string.Join("; ", details) +
               "）。请按原始文本理解，勿当作正常汇总。";
    }

    /// <summary>一次 GitHub 工具调用内的降级收集作用域。</summary>
    internal sealed class GitHubToolFallbackScope : IDisposable {
        private readonly List<GitHubDegradation>? _previous;
        private readonly List<GitHubDegradation> _records = [];
        private bool _disposed;

        internal GitHubToolFallbackScope(List<GitHubDegradation>? previous) {
            _previous = previous;
            ActiveRecords.Value = _records;
        }

        /// <summary>若本作用域收集到降级，在输出末尾追加模型可见标记并清空记录（避免外层重复追加）。</summary>
        /// <param name="output">待装饰输出。</param>
        /// <returns>装饰后的输出。</returns>
        internal string Complete(string output) {
            if (_records.Count == 0)
                return output;
            var decorated = AppendMarker(output, _records);
            _records.Clear();
            return decorated;
        }

        /// <inheritdoc />
        public void Dispose() {
            if (_disposed)
                return;
            _disposed = true;
            ActiveRecords.Value = _previous;
        }
    }

    /// <summary>一次解析降级记录 — 供模型可见标记带出操作、分类、异常类型与原因。</summary>
    internal sealed record GitHubDegradation(string Operation, string Category, string Error, string Reason);
}