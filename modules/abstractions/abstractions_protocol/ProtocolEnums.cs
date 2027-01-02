namespace JoinCode.Abstractions.Protocol;

/// <summary>协议值类型 — 参数与配置项共用的取值类型集合（线上为原始成员名）。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProtocolValueType>))]
public enum ProtocolValueType {
    /// <summary>字符串。</summary>
    [JsonStringEnumMemberName("String")] String,

    /// <summary>整数。</summary>
    [JsonStringEnumMemberName("Int")] Int,

    /// <summary>布尔。</summary>
    [JsonStringEnumMemberName("Bool")] Bool,

    /// <summary>浮点数。</summary>
    [JsonStringEnumMemberName("Float")] Float,

    /// <summary>枚举（必须提供 enumValues）。</summary>
    [JsonStringEnumMemberName("Enum")] EnumType,

    /// <summary>objectId 引用（必须提供 objectTypeId）。</summary>
    [JsonStringEnumMemberName("ObjectRef")] ObjectRef,
}

/// <summary>参数约束种类。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ConstraintKind>))]
public enum ConstraintKind {
    /// <summary>参数互斥。</summary>
    [JsonStringEnumMemberName("mutuallyExclusive")] MutuallyExclusive,

    /// <summary>依赖：第一个参数要求其余参数同时出现。</summary>
    [JsonStringEnumMemberName("requires")] Requires,

    /// <summary>至少出现其一。</summary>
    [JsonStringEnumMemberName("atLeastOne")] AtLeastOne,
}

/// <summary>动态候选源的输出解析方式。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DynamicParser>))]
public enum DynamicParser {
    /// <summary>按行切分。</summary>
    [JsonStringEnumMemberName("lines")] Lines,

    /// <summary>JSON 数组。</summary>
    [JsonStringEnumMemberName("json")] Json,

    /// <summary>CSV 首列。</summary>
    [JsonStringEnumMemberName("csv")] Csv,

    /// <summary>objectId 列表（配合 objectTypeId）。</summary>
    [JsonStringEnumMemberName("objectIds")] ObjectIds,
}
