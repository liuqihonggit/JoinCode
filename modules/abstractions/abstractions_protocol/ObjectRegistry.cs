namespace JoinCode.Abstractions.Protocol;

/// <summary>对象空间（registry）— 可被 objectId 引用的强类型实体声明。</summary>
public sealed class ObjectRegistry {
    /// <summary>可被 objectId 引用的类型列表。</summary>
    public RegistryType[] Types { get; init; } = [];
}

/// <summary>对象类型声明 — 类型 id、摘要、字段与可执行操作。</summary>
public sealed class RegistryType {
    /// <summary>类型 id（跨边界 objectId 的类型部分）。</summary>
    public RegistryTypeId TypeId { get; init; }

    /// <summary>一句话摘要。</summary>
    public string Summary { get; init; } = "";

    /// <summary>生成对象摘要（--list 展示）所用的字段名（可选；声明时必须是本类型字段之一）。</summary>
    public string? SummaryField { get; init; }

    /// <summary>字段列表。</summary>
    public ObjectField[] Fields { get; init; } = [];

    /// <summary>可执行操作（create / delete / list 等）。</summary>
    public string[] Operations { get; init; } = [];
}

/// <summary>对象字段声明。</summary>
public sealed class ObjectField {
    /// <summary>字段名。</summary>
    public string Name { get; init; } = "";

    /// <summary>字段类型名（标量类型名或另一个 registry 类型 id）。</summary>
    public FieldType Type { get; init; }

    /// <summary>是否指向另一个 objectId 引用。</summary>
    public bool IsRef { get; init; }

    /// <summary>可选摘要。</summary>
    public string? Summary { get; init; }
}
