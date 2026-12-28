namespace JoinCode.Gui.WebHost;

/// <summary>配置中心单条公开键视图（ADR 0262，来自共享 <c>UserConfigCatalog</c>）。</summary>
internal sealed class DshConfigEntry {
    /// <summary>配置键名。</summary>
    public required string Key { get; init; }
    /// <summary>值类型（boolean / string）。</summary>
    public required string Type { get; init; }
    /// <summary>面向用户的说明。</summary>
    public required string Description { get; init; }
    /// <summary>可选值；空数组表示自由输入。</summary>
    public required List<string> Options { get; init; }
    /// <summary>当前值；null 表示未设置。</summary>
    public string? CurrentValue { get; init; }
    /// <summary>真实配置文件绝对路径。</summary>
    public required string FilePath { get; init; }
    /// <summary>文件内字段路径。</summary>
    public required string FieldPath { get; init; }
}

/// <summary><c>config/catalog</c> 响应视图。</summary>
internal sealed class DshConfigCatalogView {
    /// <summary>总开关状态。</summary>
    public required bool Enabled { get; init; }
    /// <summary>打开配置文件子开关状态。</summary>
    public required bool OpenDocumentEnabled { get; init; }
    /// <summary>真实主配置文件绝对路径（settings.yml）。</summary>
    public required string FilePath { get; init; }
    /// <summary>公开配置键清单。</summary>
    public required List<DshConfigEntry> Entries { get; init; }
}

/// <summary><c>config/set</c> 与 <c>config/remove</c> 参数。</summary>
internal sealed class DshConfigKeyArgs {
    /// <summary>配置键名。</summary>
    public string? Key { get; init; }
    /// <summary>待写入值（仅 set 使用）。</summary>
    public string? Value { get; init; }
}
