namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 工具执行实体元数据条目 — AOT 安全的 key-value 对，用于回填子类 Entity 特有字段
/// </summary>
public sealed record EntityMetadataEntry {
    /// <summary>获取元数据键名。</summary>
    public required string Key { get; init; }
    /// <summary>获取整数值。</summary>
    public int? IntValue { get; init; }
    /// <summary>获取长整数值。</summary>
    public long? LongValue { get; init; }
    /// <summary>获取字符串值。</summary>
    public string? StringValue { get; init; }
    /// <summary>获取布尔值。</summary>
    public bool? BoolValue { get; init; }

    /// <summary>创建整型元数据条目。</summary>
    /// <param name="key">键名。</param>
    /// <param name="value">整数值。</param>
    public static EntityMetadataEntry Int(string key, int value) => new() { Key = key, IntValue = value };
    /// <summary>创建长整型元数据条目。</summary>
    /// <param name="key">键名。</param>
    /// <param name="value">长整数值。</param>
    public static EntityMetadataEntry Long(string key, long value) => new() { Key = key, LongValue = value };
    /// <summary>创建字符串元数据条目。</summary>
    /// <param name="key">键名。</param>
    /// <param name="value">字符串值。</param>
    public static EntityMetadataEntry String(string key, string value) => new() { Key = key, StringValue = value };
    /// <summary>创建布尔元数据条目。</summary>
    /// <param name="key">键名。</param>
    /// <param name="value">布尔值。</param>
    public static EntityMetadataEntry Bool(string key, bool value) => new() { Key = key, BoolValue = value };
}
