namespace JoinCode.Abstractions.Protocol;

/// <summary>协议版本号 — 线上为裸字符串（如 "1.1"）。</summary>
[JsonConverter(typeof(ProtocolVersionJsonConverter))]
public readonly record struct ProtocolVersion(string Value) {
    /// <summary>空版本。</summary>
    public static ProtocolVersion Empty => default;

    /// <summary>是否为空。</summary>
    public bool IsEmpty => string.IsNullOrEmpty(Value);

    /// <summary>从文本构造（空白归一化为空版本）。</summary>
    public static ProtocolVersion From(string? text) =>
        string.IsNullOrWhiteSpace(text) ? Empty : new ProtocolVersion(text.Trim());

    /// <summary>返回版本文本。</summary>
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>ProtocolVersion 的 JSON 转换器 — 裸字符串，非字符串或空值抛错。</summary>
public sealed class ProtocolVersionJsonConverter : StringValueJsonConverter<ProtocolVersion> {
    /// <inheritdoc/>
    protected override ProtocolVersion Parse(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? throw new JsonException("protocolVersion 不能为空")
            : new ProtocolVersion(text.Trim());

    /// <inheritdoc/>
    protected override string Format(ProtocolVersion value) => value.ToString();
}

/// <summary>registry 类型 id — 线上为裸字符串，跨边界 objectId 的类型部分。</summary>
[JsonConverter(typeof(RegistryTypeIdJsonConverter))]
public readonly record struct RegistryTypeId(string Value) {
    /// <summary>空 id。</summary>
    public static RegistryTypeId Empty => default;

    /// <summary>是否为空。</summary>
    public bool IsEmpty => string.IsNullOrEmpty(Value);

    /// <summary>返回 id 文本。</summary>
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>RegistryTypeId 的 JSON 转换器 — 裸字符串，空值抛错。</summary>
public sealed class RegistryTypeIdJsonConverter : StringValueJsonConverter<RegistryTypeId> {
    /// <inheritdoc/>
    protected override RegistryTypeId Parse(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? throw new JsonException("objectTypeId 不能为空")
            : new RegistryTypeId(text.Trim());

    /// <inheritdoc/>
    protected override string Format(RegistryTypeId value) => value.ToString();
}

/// <summary>对象字段类型名 — 线上为裸字符串（标量类型名或另一个 registry 类型 id）。</summary>
[JsonConverter(typeof(FieldTypeJsonConverter))]
public readonly record struct FieldType(string Value) {
    /// <summary>返回类型名文本。</summary>
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>FieldType 的 JSON 转换器 — 裸字符串，空值抛错。</summary>
public sealed class FieldTypeJsonConverter : StringValueJsonConverter<FieldType> {
    /// <inheritdoc/>
    protected override FieldType Parse(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? throw new JsonException("字段 type 不能为空")
            : new FieldType(text.Trim());

    /// <inheritdoc/>
    protected override string Format(FieldType value) => value.ToString();
}
