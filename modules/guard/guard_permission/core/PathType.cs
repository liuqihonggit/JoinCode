namespace Core.Configuration;

/// <summary>
/// 路径类型
/// </summary>
public enum PathType {
    /// <summary>包含匹配 — 路径包含模式串</summary>
    [EnumValue("contains")] Contains,
    /// <summary>前缀匹配 — 路径以模式开头</summary>
    [EnumValue("startsWith")] StartsWith,
    /// <summary>特殊文件夹 — 系统特殊文件夹路径</summary>
    [EnumValue("specialFolder")] SpecialFolder
}
