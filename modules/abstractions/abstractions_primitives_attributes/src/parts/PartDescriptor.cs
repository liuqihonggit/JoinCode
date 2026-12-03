using JoinCode.Abstractions.Attributes;

namespace JoinCode.Abstractions.Parts;

/// <summary>
/// 零件描述符 — 零件目录（<see cref="IPartCatalog"/>）的唯一元素类型。
/// <para>
/// ADR 0178 D1：任何进入装配来源的实现都必须产出本记录，门禁据「声明 ↔ 目录 ↔ 实现」三方比对；
/// 记录本身是纯数据（不含 DI 容器、不含反射句柄），NativeAOT 友好。
/// </para>
/// <para>
/// P0 冻结：其他并行流（P1–P5）按此签名编码，不得自行改字段或改语义。
/// </para>
/// </summary>
/// <param name="Id">
/// 稳定零件 ID。节点类为 <c>"{consumer}:{nodeId}"</c>（沿用现有关键字，避免迁移期两套 ID）；
/// 服务为 <c>"service/{接口短名}"</c>（无接口时用实现短名）。
/// </param>
/// <param name="Kind">零件种类，决定它参与哪种组合语义。</param>
/// <param name="Contract">
/// 组合契约：<c>middleware</c>/<c>guard</c>/<c>provider</c>/<c>role</c>/<c>capability</c>/<c>command-group</c>/<c>service</c>；
/// 叶子与工具类为 <see langword="null"/>。
/// </param>
/// <param name="ImplementationType">实现类型（AOT 下为 <c>typeof</c> 字面量，编译期确定）。</param>
/// <param name="Lifetime">DI 生命周期；节点类零件按实现注册的生命周期填写，叶子为 <see cref="ServiceLifetime.Singleton"/>。</param>
/// <param name="SourceAssembly">实现类型所在程序集短名。</param>
/// <param name="SourceFile">实现类型源文件路径（诊断定位用，可为空串）。</param>
/// <param name="Consumer">节点类零件所属消费点；服务/叶子为 <see langword="null"/>。</param>
/// <param name="NodeId">节点类零件的节点 ID；服务/叶子为 <see langword="null"/>。</param>
public sealed record PartDescriptor(
    string Id,
    PartKind Kind,
    string? Contract,
    Type ImplementationType,
    ServiceLifetime Lifetime,
    string SourceAssembly,
    string SourceFile,
    string? Consumer,
    string? NodeId
);
