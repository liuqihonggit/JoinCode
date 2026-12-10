namespace Api.LLM.QueryServices.Nodes;

/// <summary>
/// LLM 协议实现节点 — 一个节点 = 一种 <see cref="ProtocolKind"/> 的实现方式。
/// <para>
/// TASK100 S3：此前供应商注册表在两处各写一遍（<c>ServiceRegistration.EnsureDefaultProvidersRegistered</c>
/// 与 <c>LlmProvidersPlugin.InitializeAsync</c>），同一份 5+1 清单存在两个真相。
/// 抽成节点后只剩 <see cref="LlmProviderNodes.All"/> 一处，两处调用方都从它派生。
/// </para>
/// <para>
/// 为什么是「节点包装」而不是把 QueryService 本身变成 DI 单例：QueryService 按 <c>ProviderConfig</c>
/// 逐次构造（每次请求一份配置），把它变成单例会改动 LLM 构造链这条热路径；包装层则完全不碰。
/// </para>
/// </summary>
public interface IProtocolQueryServiceNode {
    /// <summary>节点 ID（kebab-case，与 profile 声明一致）。</summary>
    string NodeId { get; }

    /// <summary>该节点承载的协议类型。</summary>
    ProtocolKind Kind { get; }

    /// <summary>按供应商配置创建查询服务。</summary>
    /// <param name="config">供应商配置。</param>
    /// <param name="httpClient">HTTP 客户端。</param>
    /// <param name="logger">日志器。</param>
    /// <param name="fileSystem">文件系统抽象。</param>
    /// <param name="resilientExecutor">弹性 HTTP 执行器。</param>
    /// <returns>查询服务实例。</returns>
    IQueryService Create(
        ProviderConfig config,
        HttpClient? httpClient,
        ILogger? logger,
        IFileSystem? fileSystem,
        ResilientHttpExecutor? resilientExecutor);
}
