namespace JoinCode.Abstractions.Protocol;

/// <summary>单个兄弟 exe 的协议发现摘要（JCC 跨 exe 枚举项）。</summary>
public sealed class PeerExeView {
    /// <summary>exe 名称（来自目标 exe 的协议 exe.name）。</summary>
    public string Name { get; init; } = "";

    /// <summary>目标 exe 声明的协议版本（线名 protocolVersion）。</summary>
    [JsonPropertyName("protocolVersion")]
    public string ProtocolLevel { get; init; } = "";

    /// <summary>目标 exe 版本（线名 version）。</summary>
    [JsonPropertyName("version")]
    public string BuildLabel { get; init; } = "";

    /// <summary>一句话摘要。</summary>
    public string Summary { get; init; } = "";

    /// <summary>目标可执行文件路径（线名 path）。</summary>
    [JsonPropertyName("path")]
    public string BinaryFile { get; init; } = "";

    /// <summary>目标 exe 顶层子命令名（线名 commands）。</summary>
    [JsonPropertyName("commands")]
    public string[] Routes { get; init; } = [];

    /// <summary>是否成功读取目标协议。</summary>
    public bool Available { get; init; }

    /// <summary>读取失败时的原因（不泄漏目标内部结构）。</summary>
    public string? Error { get; init; }
}

/// <summary>`jcc --jcc-exes` 跨 exe 发现列表信封。</summary>
public sealed class DiscoveryListView {
    /// <summary>发起发现的 exe 名（线名 exe）。</summary>
    [JsonPropertyName("exe")]
    public string Name { get; init; } = "";

    /// <summary>发现的兄弟 exe 项。</summary>
    public PeerExeView[] Items { get; init; } = [];
}

/// <summary>跨 exe 发现投影 — 从目标协议模型生成统一摘要视图。</summary>
public static class ProtocolDiscoveryProjector {
    /// <summary>列表信封。</summary>
    public static DiscoveryListView Project(JccProtocol host, PeerExeView[] peers) =>
        new() { Name = host.Exe.Name, Items = peers };

    /// <summary>从目标协议模型投影出可用项。</summary>
    public static PeerExeView FromProtocol(JccProtocol protocol, string binaryFile) => new() {
        Name = protocol.Exe.Name,
        ProtocolLevel = protocol.ProtocolVersion.ToString(),
        BuildLabel = protocol.Exe.Version.ToString(),
        Summary = protocol.Exe.Summary,
        BinaryFile = binaryFile,
        Routes = (protocol.Root.SubCommands ?? []).Select(static command => command.Name).ToArray(),
        Available = true,
    };

    /// <summary>不可用项（路径保留，错误为简短原因）。</summary>
    public static PeerExeView Unavailable(string requestedName, string binaryFile, string error) => new() {
        Name = requestedName,
        BinaryFile = binaryFile,
        Available = false,
        Error = error,
    };
}
