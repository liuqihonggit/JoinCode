namespace JoinCode.Abstractions.Ids;

/// <summary>旧字符串强类型 ID 的生成形态 — 与历史 80 个旧 ID 的公开 API 语义一一对应。</summary>
internal enum StringIdVariant {
    /// <summary>可比较结构体：公开可空构造、空串归一化、仅 null 校验解析、正常 JSON 文案。</summary>
    StructComparable = 0,
    /// <summary>普通结构体：无 IComparable，其余同可比较结构体。</summary>
    StructPlain = 1,
    /// <summary>拒绝空串结构体：公开可空构造归一化空串，但 Parse 对空串抛 ArgumentException。</summary>
    StructRejectEmpty = 2,
    /// <summary>空白敏感结构体：null/空白归一化为空标识，Parse 拒绝空白。</summary>
    StructWhitespace = 3,
    /// <summary>私有构造可比较结构体：空白归一化、From 归一化、Parse 拒绝空白、非字符串 JSON 文案含 null。</summary>
    StructComparableWhitespacePrivateCtor = 4,
    /// <summary>规范化引用类型（GUID N）：空白归一化、TryParse 空白拒绝、New 生成 32 位 GUID。</summary>
    ClassNormalizeNewGuid = 5,
    /// <summary>规范化引用类型（GUID N16）：其余同 GUID N，New 生成 16 位 GUID。</summary>
    ClassNormalizeNewGuid16 = 6,
    /// <summary>规范化引用类型（QueryId）：严格 Parse、TryParse 空白拒绝、New 生成新查询 ID。</summary>
    ClassNormalizeNewQuery = 7,
    /// <summary>规范化引用类型（严格 Parse + GUID N）：Parse 拒绝空白、New 生成 32 位 GUID。</summary>
    ClassNormalizeNewGuidStrictParse = 8,
    /// <summary>工具标识引用类型：仅 null 视为非法，空串归一化为 Empty，无 New。</summary>
    ClassToolId = 9,
    /// <summary>严格 JSON 引用类型：无 Empty/IsEmpty、From 委托 Parse、JSON 空白值抛 JsonException。</summary>
    ClassStrictJson = 10,
}

/// <summary>程序集级旧字符串强类型 ID 生成清单条目 — 由 StringId.Generator 在编译期生成完整公开 API 与统一 JSON 转换器。</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
internal sealed class StringIdDefinitionAttribute : Attribute {
    /// <summary>创建旧 ID 生成清单条目。</summary>
    /// <param name="name">ID 类型名（不含命名空间）。</param>
    /// <param name="variant">生成形态。</param>
    /// <param name="summary">类型级 XML 文档内容。</param>
    public StringIdDefinitionAttribute(string name, StringIdVariant variant, string summary) {
        Name = name;
        Variant = variant;
        Summary = summary;
    }

    /// <summary>获取 ID 类型名。</summary>
    public string Name { get; }

    /// <summary>获取生成形态。</summary>
    public StringIdVariant Variant { get; }

    /// <summary>获取类型级 XML 文档内容。</summary>
    public string Summary { get; }
}
