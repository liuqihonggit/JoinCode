namespace Core.DependencyInjection;

/// <summary>
/// 零件目录汇聚点 — 把生成器产出的静态零件目录暴露给装配层与 <c>--dump-nodes</c>。
/// <para>
/// ADR 0178 D1：<c>Composition</c> 拥有最宽编译闭包（它的生成注册里就引用了各域实现类型），
/// 因此零件目录由本程序集持有；<c>Pipelines</c> 只做转发（与 <see cref="NodeFactoryContribution"/> 同构）。
/// </para>
/// <para>
/// 目录由源生成器 <c>PartCatalogGenerator</c> 静态生成，无反射、无运行期扫描。
/// </para>
/// </summary>
public static class PartCatalogContribution {
    /// <summary>本程序集编译闭包内的全部零件描述符（按 Id 序数排序，只读）。</summary>
    public static IReadOnlyList<JoinCode.Abstractions.Parts.PartDescriptor> Parts => PartCatalog_JoinCodeComposition.Create();

    /// <summary>
    /// Service 零件的 Id 清单 — 纯字符串字面量，不构造 <see cref="JoinCode.Abstractions.Parts.PartDescriptor"/>。
    /// <para>
    /// 装配期校验服务清单只关心「Id 在不在目录里」。走 <see cref="Parts"/> 会 materialize 2000+ 个
    /// 描述符（每个都带 <c>typeof</c>，首用会触发大批程序集加载），实测占启动 63ms；
    /// 这份清单取用不足 1ms。放在这里是为了让调用方不必硬编码生成器类名。
    /// </para>
    /// </summary>
    public static IReadOnlyList<string> ServicePartIds => PartCatalog_JoinCodeComposition.ServiceIds();

    private static JoinCode.Abstractions.Parts.IPartCatalog? s_catalog;

    /// <summary>
    /// 以 <see cref="JoinCode.Abstractions.Parts.IPartCatalog"/> 形态暴露同一份目录（按 Id 索引查询）。
    /// <para>
    /// 懒初始化：静态字段初始化器会在类型任何静态成员被访问时连锁触发，
    /// 只查 <see cref="Parts"/> 的调用方不该为一个索引字典付钱。
    /// </para>
    /// </summary>
    public static JoinCode.Abstractions.Parts.IPartCatalog Catalog => s_catalog ??= new Snapshot(Parts);

    /// <summary>按 Id 查找零件；未登记返回 <see langword="false"/>。</summary>
    /// <param name="id">零件 ID。</param>
    /// <param name="descriptor">命中时的描述符；未命中为 <see langword="null"/>。</param>
    /// <returns>是否命中。</returns>
    public static bool TryGet(string id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out JoinCode.Abstractions.Parts.PartDescriptor? descriptor)
        => Catalog.TryGet(id, out descriptor);

    /// <summary>静态目录的只读快照实现 —— 一遍建立索引，之后 O(1) 查询。</summary>
    private sealed class Snapshot : JoinCode.Abstractions.Parts.IPartCatalog {
        private readonly Dictionary<string, JoinCode.Abstractions.Parts.PartDescriptor> _index;

        /// <summary>从静态清单建立索引。</summary>
        /// <param name="parts">生成器产出的零件清单。</param>
        public Snapshot(IReadOnlyList<JoinCode.Abstractions.Parts.PartDescriptor> parts) {
            Parts = parts;
            _index = new Dictionary<string, JoinCode.Abstractions.Parts.PartDescriptor>(parts.Count, StringComparer.Ordinal);
            foreach (var part in parts) _index[part.Id] = part;
        }

        /// <summary>零件清单（只读）。</summary>
        public IReadOnlyList<JoinCode.Abstractions.Parts.PartDescriptor> Parts { get; }

        /// <summary>按 Id 查找零件。</summary>
        /// <param name="id">零件 ID。</param>
        /// <param name="descriptor">命中时的描述符；未命中为 <see langword="null"/>。</param>
        /// <returns>是否命中。</returns>
        public bool TryGet(string id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out JoinCode.Abstractions.Parts.PartDescriptor? descriptor)
            => _index.TryGetValue(id, out descriptor);
    }
}
