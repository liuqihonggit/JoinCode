namespace Core.Plugins;

/// <summary>
/// 插件重载原因 — 文件变更、创建、删除或手动触发
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReloadReason>))]
public enum ReloadReason {
    /// <summary>文件内容变更</summary>
    [EnumValue("fileChanged")]
    FileChanged,
    /// <summary>文件创建</summary>
    [EnumValue("fileCreated")]
    FileCreated,
    /// <summary>文件删除</summary>
    [EnumValue("fileDeleted")]
    FileDeleted,
    /// <summary>手动触发</summary>
    [EnumValue("manual")]
    Manual,
}
