using System.Diagnostics.CodeAnalysis;

namespace JoinCode.Abstractions.Parts;

/// <summary>
/// 零件目录 — 编译期生成、运行期只读的零件清单。
/// <para>
/// ADR 0178 D1：目录是「实现侧」的唯一登记处；YAML 是「组合侧」的唯一声明处。
/// 两侧由门禁做三方比对（声明 ↔ 目录 ↔ 实现），任何一方缺失都在启动/CI 阶段失败，不静默少一块功能。
/// </para>
/// <para>
/// P0 冻结说明：签名沿用 TASK164 §2，仅把 <c>descriptor</c> 标注为
/// <see cref="NotNullWhenAttribute"/> 可空输出 —— 这是可空引用类型下表达「TryGet 未命中」的唯一无抑制写法，
/// 调用方写法（<c>if (catalog.TryGet(id, out var part))</c>）完全不变。
/// </para>
/// </summary>
public interface IPartCatalog {
    /// <summary>全部零件（顺序稳定：按 <see cref="PartDescriptor.Id"/> 序数排序）。</summary>
    IReadOnlyList<PartDescriptor> Parts { get; }

    /// <summary>按零件 ID 查找。</summary>
    /// <param name="id">零件 ID（见 <see cref="PartDescriptor.Id"/>）。</param>
    /// <param name="descriptor">命中时的描述符；未命中为 <see langword="null"/>。</param>
    /// <returns>是否命中。</returns>
    bool TryGet(string id, [NotNullWhen(true)] out PartDescriptor? descriptor);
}
