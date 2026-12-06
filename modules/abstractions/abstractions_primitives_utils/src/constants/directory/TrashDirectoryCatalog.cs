namespace JoinCode.Abstractions.Constants;

/// <summary>
/// 归档（回收）目录名 — 唯一数据源。
///
/// <para>
/// 语义: 删除类操作不直接删，而是把目标移动到<b>同级</b>的这个目录里，文件名追加时间戳与 <c>.del</c> 后缀。
/// 该目录名属于<b>用户偏好</b>而非代码常量，用户可在 settings.json 的 <c>current.trashDir</c> 覆盖；
/// 未配置时落到 <see cref="DefaultName"/>。
/// </para>
///
/// <para>
/// 为什么集中: 早先各模块各自写死字面量（guard 的提示文案、plan 归档、子代理落盘、目录排除集、
/// facet 缓存……），改一个名字要全仓搜索，且历史遗留的旧名与现名并存 —— 目录排除集里排的是旧名，
/// 真正的归档目录反而被索引器扫进去。
/// </para>
///
/// 消费约定: 只允许通过本类的 <see cref="Name"/> / <see cref="ResolveIn"/> / <see cref="IsTrashSegment"/>
/// 取名字，禁止在业务代码里再出现字符串字面量。
/// </summary>
public static class TrashDirectoryCatalog {
    /// <summary>
    /// 未配置时使用的目录名 — 全仓唯一一处字面量，改默认值只改这里。
    /// </summary>
    public const string DefaultName = ".xxx";

    private static string _name = DefaultName;

    /// <summary>
    /// 当前生效的归档目录名（不含路径分隔符）。
    /// </summary>
    public static string Name => Volatile.Read(ref _name);

    /// <summary>
    /// 应用用户配置 — 启动装配时调用一次；传 null/空/非法值则回落到 <see cref="DefaultName"/>。
    /// </summary>
    /// <param name="configured">settings.json 中的配置值</param>
    /// <returns>实际生效的名字</returns>
    public static string Configure(string? configured) {
        var next = Normalize(configured) ?? DefaultName;
        if (!string.Equals(Volatile.Read(ref _name), next, StringComparison.Ordinal)) {
            Volatile.Write(ref _name, next);
            ExcludedDirectoryCatalog.RebuildForTrashDirectory();
        }
        return next;
    }

    /// <summary>
    /// 在指定目录下解析归档子目录路径 — 归档永远与目标同级，不跨盘、不落到用户主目录。
    /// </summary>
    /// <param name="directory">目标文件所在目录</param>
    public static string ResolveIn(string directory) => Path.Combine(directory, Name);

    /// <summary>
    /// 判断路径段是否为归档目录（用于排除集与路径守卫，OrdinalIgnoreCase）。
    /// </summary>
    public static bool IsTrashSegment(ReadOnlySpan<char> segment)
        => !segment.IsEmpty && segment.Equals(Name.AsSpan(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 校验并规范化配置值 — 只接受纯目录名，拒绝空值、相对路径片段与已含分隔符的值。
    /// </summary>
    private static string? Normalize(string? configured) {
        if (string.IsNullOrWhiteSpace(configured)) return null;

        var trimmed = configured.Trim();
        if (trimmed is "." or "..") return null;
        if (trimmed.AsSpan().IndexOfAny(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) >= 0) return null;
        if (trimmed.Contains(':', StringComparison.Ordinal)) return null;
        return trimmed;
    }
}
