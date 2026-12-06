namespace JoinCode.Abstractions.Constants;

/// <summary>
/// 归档（回收）目录名 — 唯一数据源。
///
/// <para>
/// 语义: 删除类操作不直接删，而是把目标移动到<b>同级</b>的这个目录里，文件名追加时间戳与 <c>.del</c> 后缀。
/// 目录名固定为 <c>.xxx</c>，不做用户配置 —— 名字要改就改 <see cref="Name"/> 这一处。
/// </para>
///
/// <para>
/// 为什么集中: 早先各模块各自写死字面量（guard 的提示文案、plan 归档、子代理落盘、目录排除集、
/// facet 缓存……），且历史遗留的旧名与现名并存 —— 目录排除集里排的是旧名，真正的归档目录反而
/// 被索引器扫进去。
/// </para>
///
/// <para>
/// 消费约定: 只允许通过本类的 <see cref="Name"/> / <see cref="ResolveIn"/> / <see cref="IsTrashSegment"/>
/// 取名字，禁止在业务代码里再出现字符串字面量。
/// </para>
///
/// <para>
/// 为什么放在 <c>Abstractions.Primitives.Tools</c>（而不是 Utils 的 constants 目录）:
/// 540 个 cli 节点 exe 按 ADR 0157 v2 的依赖墙只引用这一层（只认 Abstractions.Primitives.Tools，
/// 不引 Infrastructure / 引擎 / Utils）。而 <c>jcc-tool-search</c> 走目录树时要跳过归档目录
/// （search_text/grep 否则会命中已删除文件的内容），它既不能引用 Utils，也不允许自己再写一份
/// <c>.xxx</c> 字面量 —— 于是名字只能落在两边都看得见的最低层。
/// Utils 本就引用 Tools，因此其余消费方（PlanFileStore / FacetCacheService / 三套删除守卫……）
/// 的 using 与行为均不变。
/// </para>
/// </summary>
public static class TrashDirectoryCatalog {
    /// <summary>
    /// 归档目录名 — 全仓唯一一处字面量，改名字只改这里（同步 .gitignore 与文档）。
    /// </summary>
    public const string Name = ".xxx";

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
}
