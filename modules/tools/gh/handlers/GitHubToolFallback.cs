namespace McpToolDispatch;

/// <summary>
/// GitHub 工具解析降级诊断助手 — 在保持原有回退返回值不变的前提下，把静默降级转为结构化诊断行。
/// </summary>
internal static class GitHubToolFallback {
    /// <summary>记录一次降级并原样返回 JSON（解析失败回退原始响应）。</summary>
    /// <param name="operation">发生降级的操作名。</param>
    /// <param name="json">原始 JSON 文本。</param>
    /// <param name="ex">捕获到的异常。</param>
    /// <returns>原样返回 <paramref name="json"/>。</returns>
    internal static string RawJson(string operation, string json, Exception ex) {
        Record(operation, "raw-json", ex);
        return json;
    }

    /// <summary>输出结构化降级诊断行（op/category/error/reason）。</summary>
    /// <param name="operation">操作名。</param>
    /// <param name="category">降级分类（raw-json/empty/null/ignore/raw-body）。</param>
    /// <param name="ex">捕获到的异常。</param>
    internal static void Record(string operation, string category, Exception ex) {
        Diag.WriteLine($"[GH-TOOL] degraded op={operation} category={category} error={ex.GetType().Name} reason={ex.Message}");
    }
}