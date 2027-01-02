namespace JoinCode.Abstractions.Protocol;

/// <summary>配置空间（codingMap）— 配置项 schema 与来源层级链。</summary>
public sealed class CodingMap {
    /// <summary>配置来源层级（按优先级从低到高）。</summary>
    public ConfigLayer[] Layers { get; init; } = [];

    /// <summary>配置项 schema（可嵌套）。</summary>
    public ConfigEntry[] Entries { get; init; } = [];
}

/// <summary>配置来源层级 — 声明一层来源的位置、优先级与是否可写。</summary>
public sealed class ConfigLayer {
    /// <summary>层级名（default / user / env / cli）。</summary>
    public string Name { get; init; } = "";

    /// <summary>优先级（数值大者覆盖小者）。JSON 名 priority。</summary>
    [JsonPropertyName("priority")]
    public int Rank { get; init; }

    /// <summary>来源位置（如 嵌入默认值 / 配置文件路径 / 环境变量前缀）。JSON 名 location。</summary>
    [JsonPropertyName("location")]
    public string Origin { get; init; } = "";

    /// <summary>跨平台回退位置（主位置在当前平台不存在/不可用时回退；JSON 名 fallbackLocation）。</summary>
    [JsonPropertyName("fallbackLocation")]
    public string? FallbackOrigin { get; init; }

    /// <summary>本层是否可写。</summary>
    public bool Writable { get; init; }
}

/// <summary>配置项 schema — key、类型、默认值、摘要、敏感标记与关联命令。</summary>
public sealed class ConfigEntry {
    /// <summary>配置 key 路径（如 deploy.timeout）。</summary>
    public string Key { get; init; } = "";

    /// <summary>取值类型。</summary>
    public ProtocolValueType Type { get; init; }

    /// <summary>一句话摘要。</summary>
    public string Summary { get; init; } = "";

    /// <summary>可选长描述。</summary>
    public string? Description { get; init; }

    /// <summary>默认值文本。</summary>
    public string? DefaultValue { get; init; }

    /// <summary>枚举取值（type = Enum 时必填，全小写）。</summary>
    public string[] EnumValues { get; init; } = [];

    /// <summary>是否敏感（值脱敏、禁止命令行回写）。JSON 名 isSecret。</summary>
    [JsonPropertyName("isSecret")]
    public bool IsSensitive { get; init; }

    /// <summary>被哪个 key 取代（弃用关系）。</summary>
    public string? DeprecatedBy { get; init; }

    /// <summary>关联命令（参数与配置项双向关联的另一端）。</summary>
    public string[] RelatedCommands { get; init; } = [];

    /// <summary>子配置项（嵌套对象）。</summary>
    public ConfigEntry[] Children { get; init; } = [];

    /// <summary>是否 ObjectRef 类型（读取时返回 objectId 而非展开对象）。</summary>
    public bool IsObjectRef { get; init; }

    /// <summary>ObjectRef 指向的 registry 类型 id。</summary>
    public RegistryTypeId? ObjectTypeId { get; init; }

    /// <summary>
    /// 编译期绑定目标 — 配置 key 对应的 C# 配置对象/成员，格式：类型元数据名.成员名
    /// （如 `JoinCode.Abstractions.Configuration.WorkflowConfig.FileCheckpointingEnabled`）。
    /// 生成器在编译期用 Roslyn 符号分析校验目标存在且类型兼容；无对应 C# 配置对象时为 null。
    /// JSON 名 binding。
    /// </summary>
    public string? Binding { get; init; }
}
