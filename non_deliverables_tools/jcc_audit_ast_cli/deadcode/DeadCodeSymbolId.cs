namespace JccAuditCli;

/// <summary>
/// 跨编译符号稳定键（优先 XML doc id，缺失时按声明签名回退）。
/// </summary>
internal static class DeadCodeSymbolId {
    /// <summary>归一化方法符号（归约扩展方法 + 原始定义）。</summary>
    /// <param name="method">方法符号。</param>
    /// <returns>归一化符号。</returns>
    public static IMethodSymbol Normalize(IMethodSymbol method) {
        var reduced = method.ReducedFrom ?? method;
        return reduced.OriginalDefinition;
    }

    /// <summary>取方法稳定键。</summary>
    /// <param name="method">方法符号。</param>
    /// <returns>稳定键；局部函数等无键符号返回 null。</returns>
    public static string? ForMethod(IMethodSymbol? method) {
        if (method is null) return null;
        var normalized = Normalize(method);
        var docId = normalized.GetDocumentationCommentId();
        if (!string.IsNullOrEmpty(docId)) return docId;
        var typeKey = ForTypeKey(normalized.ContainingType);
        if (typeKey is null) return null;
        var parameterTypes = normalized.Parameters.Select(
            p => p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
        return $"M:{typeKey}.{normalized.MetadataName}`{normalized.Arity}({string.Join(",", parameterTypes)})";
    }

    /// <summary>取类型稳定键（去掉 T: 前缀的 doc id 或显示名）。</summary>
    /// <param name="type">类型符号。</param>
    /// <returns>稳定键。</returns>
    public static string? ForTypeKey(INamedTypeSymbol? type) {
        if (type is null) return null;
        var original = type.OriginalDefinition;
        var docId = original.GetDocumentationCommentId();
        if (!string.IsNullOrEmpty(docId)) {
            return docId.StartsWith("T:", StringComparison.Ordinal) ? docId[2..] : docId;
        }
        return original.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
            .Replace("global::", string.Empty, StringComparison.Ordinal);
    }

    /// <summary>取类型显示名（不含泛型参数细节，用于根清单匹配）。</summary>
    /// <param name="type">类型符号。</param>
    /// <returns>显示名。</returns>
    public static string? ForTypeDisplay(INamedTypeSymbol? type) =>
        type?.OriginalDefinition.ToDisplayString();
}