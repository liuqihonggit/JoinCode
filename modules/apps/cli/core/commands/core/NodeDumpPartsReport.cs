namespace JoinCode.Cli;

/// <summary>
/// `jcc --dump-nodes --json` 的 P0 扩展报告 —— 在 TASK100 的旧字段之上追加零件化字段。
/// <para>
/// 只增不改（TASK165 §4）：<see cref="NodeDumpReportDto"/> 的 <c>nodeCount</c>/<c>consumerCount</c>/
/// <c>consumers</c>/<c>verification</c>/<c>factorySources</c> 五个字段名与语义全部保留 ——
/// 既有门禁（Verify-NodeConsistency.py）读的就是它们，改类型等于把门禁一起弄瞎。
/// </para>
/// </summary>
/// <param name="Schema">报告 schema 版本（本文件为 1）。</param>
/// <param name="NodeCount">NodeRegistry 从编译期工厂 catalog 归纳的节点数（旧字段）。</param>
/// <param name="ConsumerCount">消费点总数（旧字段）。</param>
/// <param name="Consumers">每个 profile 的消费点与节点明细（旧字段）。</param>
/// <param name="Verification">一致性校验结果（旧字段）。</param>
/// <param name="FactorySources">
/// 每个 <c>consumer:nodeId</c> 的工厂来源（旧字段，逐键表）。P0 新增的聚合计数放在
/// <see cref="Parts"/> 的 <c>factorySources</c> 里 —— 顶层同名键已被这张逐键表占用，
/// 改类型会直接破坏既有门禁，故新增计数不抢这个名字。
/// </param>
/// <param name="Parts">零件目录聚合视图。</param>
/// <param name="Parked">停放台账（已登记但明确不参与组合的零件）。</param>
/// <param name="Fragments">profile 分片清单。</param>
internal sealed record NodeDumpExtendedDto(
    int Schema,
    int NodeCount,
    int ConsumerCount,
    NodeDumpConsumerDto[] Consumers,
    NodeDumpVerificationDto Verification,
    IReadOnlyDictionary<string, string> FactorySources,
    NodeDumpPartsDto Parts,
    NodeDumpParkedDto[] Parked,
    NodeDumpFragmentDto[] Fragments
);

/// <summary>零件目录聚合视图。</summary>
/// <param name="NodeCount">节点零件数（= 合并后工厂键数，应与 NodeCount 一致）。</param>
/// <param name="ServiceCount">服务零件数（生成器目录里 Kind=Service 的条目数）。</param>
/// <param name="ByKind">按契约统计的消费点数（与 TASK164 §3 的契约分布同口径）。</param>
/// <param name="FactorySources">工厂来源聚合计数：手写 / 目录 / 两处都有。</param>
/// <param name="Services">
/// 服务零件明细（TASK167 P2）。YAML 服务清单的 ID 以此为准 —— 门禁据此判断
/// 「YAML 里写的 service/IXxx 到底有没有实现」，避免禁用一条不存在的零件却静默成功。
/// </param>
internal sealed record NodeDumpPartsDto(
    int NodeCount,
    int ServiceCount,
    IReadOnlyDictionary<string, int> ByKind,
    NodeDumpFactorySourcesDto FactorySources,
    NodeDumpServiceDto[] Services
);

/// <summary>服务零件明细条目。</summary>
/// <param name="Id">零件 ID（<c>service/{接口短名}</c>，多实现时为 <c>service/{接口}/{实现}</c>）。</param>
/// <param name="Lifetime">[Register] 声明的生命周期。</param>
/// <param name="Implementation">实现类型全名。</param>
/// <param name="File">实现所在源文件名。</param>
internal sealed record NodeDumpServiceDto(string Id, string Lifetime, string Implementation, string File);

/// <summary>工厂来源聚合计数 —— P1 完成后 <c>handwritten</c> 必须为 0。</summary>
/// <param name="Handwritten">只在装配层手写清单里的节点数。</param>
/// <param name="Catalog">只在编译期目录（[NodeFactory] / YAML 绑定）里的节点数。</param>
/// <param name="Both">两处都登记（重复来源，装配层手写优先）。</param>
internal sealed record NodeDumpFactorySourcesDto(int Handwritten, int Catalog, int Both);

/// <summary>停放台账条目。</summary>
/// <param name="Id">零件 ID。</param>
/// <param name="Reason">停放原因。</param>
/// <param name="Adr">决策依据 ADR 编号。</param>
/// <param name="Owner">负责的工作流。</param>
/// <param name="Expires">到期复核条件。</param>
internal sealed record NodeDumpParkedDto(string Id, string Reason, string Adr, string Owner, string Expires);

/// <summary>profile 分片描述。</summary>
/// <param name="Profile">所属 profile 名。</param>
/// <param name="File">分片相对路径。</param>
/// <param name="Consumers">分片内消费点数。</param>
internal sealed record NodeDumpFragmentDto(string Profile, string File, int Consumers);

/// <summary>扩展报告的 AOT 源生成上下文。</summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(NodeDumpExtendedDto))]
internal sealed partial class NodeDumpExtendedJsonContext : JsonSerializerContext;
