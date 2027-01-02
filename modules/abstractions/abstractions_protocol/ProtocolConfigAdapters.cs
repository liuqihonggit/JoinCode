namespace JoinCode.Abstractions.Protocol;

/// <summary>配置层解析结果 — 层级定义与已解析的物理文件绝对路径（默认层或无项目根时为 null）。</summary>
public sealed class ProtocolConfigLayerFile {
    /// <summary>协议声明的配置层。</summary>
    public ConfigLayer Layer { get; init; } = new();

    /// <summary>解析后的层文件绝对路径（默认层或无项目根为 null）。</summary>
    public string? File { get; init; }

    /// <summary>跨平台回退层文件绝对路径（主位置不可用时回退；无回退为 null）。</summary>
    public string? FallbackFile { get; init; }
}

/// <summary>单层配置命中的值 — 值文本与 1 起行号。</summary>
public sealed class ProtocolConfigHit {
    /// <summary>标量值文本。</summary>
    public string Value { get; init; } = "";

    /// <summary>来源行号（1 起）。</summary>
    public int Line { get; init; }
}

/// <summary>
/// 配置存储适配 — 宿主与兄弟 exe 各自把协议 <c>codingMap.layers</c> 解析到真实文件并读写键路径；
/// 投影/校验/ diff 由 <see cref="ProtocolConfigRuntime"/> 统一完成，适配只负责物理存取。
/// </summary>
public interface IProtocolConfigStore {
    /// <summary>把协议层级声明解析为物理文件路径（按优先级从低到高返回）。</summary>
    IReadOnlyList<ProtocolConfigLayerFile> ResolveLayers(JccProtocol protocol);

    /// <summary>读取单层文件中的键路径值；文件/键不存在返回 null。</summary>
    ProtocolConfigHit? TryRead(string? file, string key);

    /// <summary>写入标量值到目标层文件；返回写入后该键所在行号（1 起）。</summary>
    int WriteValue(string file, string key, string normalizedValue, ProtocolValueType type);
}
