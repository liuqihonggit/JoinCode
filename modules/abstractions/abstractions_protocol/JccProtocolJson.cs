namespace JoinCode.Abstractions.Protocol;

/// <summary>协议模型 JSON 序列化/反序列化统一入口 — 走源码生成上下文，AOT 安全。</summary>
public static class JccProtocolJson {
    /// <summary>从内置 JSON 文本反序列化协议模型。</summary>
    public static JccProtocol Parse(string text) {
        var protocol = RelaxedJsonSerializer.Deserialize<JccProtocol>(text, JccProtocolJsonContext.Default);
        return protocol ?? throw new InvalidOperationException("JCC 协议 JSON 反序列化为空");
    }

    /// <summary>把协议模型序列化为 JSON 文本（真实中文、camelCase、缩进）。</summary>
    public static string Serialize(JccProtocol protocol) =>
        RelaxedJsonSerializer.Serialize(protocol, JccProtocolJsonContext.Default);

    /// <summary>把配置列表视图序列化为 JSON 文本。</summary>
    public static string Serialize(ConfigListView view) =>
        RelaxedJsonSerializer.Serialize(view, JccProtocolJsonContext.Default);

    /// <summary>把配置写入 diff 序列化为 JSON 文本。</summary>
    public static string Serialize(ConfigSetDiff diff) =>
        RelaxedJsonSerializer.Serialize(diff, JccProtocolJsonContext.Default);

    /// <summary>把对象列表视图序列化为 JSON 文本。</summary>
    public static string Serialize(ObjectListView view) =>
        RelaxedJsonSerializer.Serialize(view, JccProtocolJsonContext.Default);

    /// <summary>把对象详情视图序列化为 JSON 文本。</summary>
    public static string Serialize(ObjectDetailView view) =>
        RelaxedJsonSerializer.Serialize(view, JccProtocolJsonContext.Default);

    /// <summary>把对象创建结果序列化为 JSON 文本。</summary>
    public static string Serialize(ObjectCreateResult result) =>
        RelaxedJsonSerializer.Serialize(result, JccProtocolJsonContext.Default);

    /// <summary>把对象更新结果序列化为 JSON 文本。</summary>
    public static string Serialize(ObjectUpdateResult result) =>
        RelaxedJsonSerializer.Serialize(result, JccProtocolJsonContext.Default);

    /// <summary>把对象删除结果序列化为 JSON 文本。</summary>
    public static string Serialize(ObjectDeleteResult result) =>
        RelaxedJsonSerializer.Serialize(result, JccProtocolJsonContext.Default);

    /// <summary>把对象存储文件序列化为 JSON 文本。</summary>
    public static string Serialize(ProtocolObjectStoreFile store) =>
        RelaxedJsonSerializer.Serialize(store, JccProtocolJsonContext.Default);

    /// <summary>把跨 exe 发现列表视图序列化为 JSON 文本。</summary>
    public static string Serialize(DiscoveryListView view) =>
        RelaxedJsonSerializer.Serialize(view, JccProtocolJsonContext.Default);

    /// <summary>从 JSON 文本解析对象存储文件（为空或非法返回 null）。</summary>
    public static ProtocolObjectStoreFile? ParseObjectStore(string text) =>
        RelaxedJsonSerializer.Deserialize<ProtocolObjectStoreFile>(text, JccProtocolJsonContext.Default);
}
