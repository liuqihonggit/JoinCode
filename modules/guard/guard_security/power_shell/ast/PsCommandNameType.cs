namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// 命令名分类
/// </summary>
public enum PsCommandNameType {
    /// <summary>PS cmdlet（Verb-Noun 格式）</summary>
    [EnumValue("cmdlet")] Cmdlet,
    /// <summary>外部可执行文件（含路径分隔符）</summary>
    [EnumValue("application")] Application,
    /// <summary>未知</summary>
    [EnumValue("unknown")] Unknown,
}
