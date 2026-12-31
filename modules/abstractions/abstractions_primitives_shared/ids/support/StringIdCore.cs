namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 旧字符串强类型 ID 的统一解析、校验、归一化与生成核心 — 所有 *Id 只委托此处，禁止复制语义实现。
/// </summary>
internal static class StringIdCore {
    /// <summary>只做 null 校验，空串和空白交由后续归一化处理。</summary>
    internal static string RequireNotNull(string value) {
        ArgumentNullException.ThrowIfNull(value);
        return value;
    }

    /// <summary>null 抛 ArgumentNullException，空串抛 ArgumentException。</summary>
    internal static string RequireNotEmpty(string? value, string idName) {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length == 0)
            throw new ArgumentException($"{idName} 不能为空。", nameof(value));
        return value;
    }

    /// <summary>null 抛 ArgumentNullException，空串或空白抛 ArgumentException。</summary>
    internal static string RequireNonWhiteSpace(string? value, string idName) {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"{idName} 不能为空。", nameof(value));
        return value;
    }

    /// <summary>null、空串或空白均抛 ArgumentException。</summary>
    internal static string RequireNonWhiteSpaceOrThrow(string? value, string idName) {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"{idName} 不能为空或空白。", nameof(value));
        return value;
    }

    /// <summary>JSON 边界严格非空白校验 — 非法值抛 JsonException。</summary>
    internal static string RequireJsonNonWhiteSpace(string? value, string idName) {
        if (string.IsNullOrWhiteSpace(value))
            throw new JsonException($"{idName} 不能为空或空白。");
        return value;
    }

    /// <summary>null 归一化为空串，供严格引用类型转换器的统一工厂入口使用。</summary>
    internal static string OrEmpty(string? value) => value ?? string.Empty;

    /// <summary>null、空串与空白归一化为 null，供引用类型边界解析共用。</summary>
    internal static string? NormalizeNonWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>null 与空串归一化为 null，供引用类型边界解析共用。</summary>
    internal static string? NormalizeNonNull(string? value) =>
        string.IsNullOrEmpty(value) ? null : value;

    /// <summary>尝试从非空白字符串创建引用类型 ID。</summary>
    internal static bool TryCreateNonWhiteSpace<T>(string? value, Func<string, T> create, out T? result)
        where T : class {
        var accepted = NormalizeNonWhiteSpace(value);
        if (accepted is null) {
            result = null;
            return false;
        }
        result = create(accepted);
        return true;
    }

    /// <summary>尝试从非空字符串创建引用类型 ID。</summary>
    internal static bool TryCreateNonNull<T>(string? value, Func<string, T> create, out T? result)
        where T : class {
        var accepted = NormalizeNonNull(value);
        if (accepted is null) {
            result = null;
            return false;
        }
        result = create(accepted);
        return true;
    }

    /// <summary>生成 32 位 GUID 十六进制标识。</summary>
    internal static string NewGuidN() => Guid.NewGuid().ToString("N");

    /// <summary>生成 16 位 GUID 十六进制标识。</summary>
    internal static string NewGuidN16() => Guid.NewGuid().ToString("N")[..16];

    /// <summary>生成带查询前缀的 GUID 标识。</summary>
    internal static string NewQueryId() => $"q-{Guid.NewGuid():N}";
}
