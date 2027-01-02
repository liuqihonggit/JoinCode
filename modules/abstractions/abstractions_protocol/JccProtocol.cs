namespace JoinCode.Abstractions.Protocol;

/// <summary>
/// JCC 统一协议运行时模型 — 单个 exe 的自描述根（ADR 0271）。
/// <para>由构建期从 <c>resources/protocol/&lt;exe&gt;.yaml</c> 生成的内嵌 JSON 反序列化而来；
/// 所有对外出口（<c>--jcc-schema</c> / <c>--jcc-complete</c> / <c>--jcc-config</c> / <c>--jcc-object</c> / <c>--help</c>）
/// 都只从本模型投影，不另写第二份描述。</para>
/// </summary>
public sealed class JccProtocol {
    /// <summary>协议版本号（如 "1.1"）。</summary>
    public ProtocolVersion ProtocolVersion { get; init; }

    /// <summary>exe 元信息与能力声明。</summary>
    public ExeDescriptor Exe { get; init; } = new();

    /// <summary>命令树根节点（递归可迭代）。</summary>
    public CommandNode Root { get; init; } = new();

    /// <summary>配置空间（codingMap）。</summary>
    public CodingMap CodingMap { get; init; } = new();

    /// <summary>对象空间（registry）。</summary>
    public ObjectRegistry Registry { get; init; } = new();
}

/// <summary>exe 元信息 — 名称、版本、摘要与能力声明。</summary>
public sealed class ExeDescriptor {
    /// <summary>exe 名称（如 jcc）。</summary>
    public string Name { get; init; } = "";

    /// <summary>exe 版本（语义化版本）。</summary>
    public SemanticVersion Version { get; init; }

    /// <summary>一句话摘要。</summary>
    public string Summary { get; init; } = "";

    /// <summary>能力声明（如 schema / config-read / config-write / object-create）。</summary>
    public string[] Capabilities { get; init; } = [];
}
