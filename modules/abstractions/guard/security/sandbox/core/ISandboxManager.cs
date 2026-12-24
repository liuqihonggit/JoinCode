namespace JoinCode.Abstractions.Security.Sandbox;

public interface ISandboxManager : IAsyncDisposable {
    /// <summary>获取当前活跃的沙箱提供器。</summary>
    ISandboxProvider? ActiveProvider { get; }
    /// <summary>获取活跃沙箱类型。</summary>
    SandboxType ActiveSandboxType { get; }
    /// <summary>获取是否处于沙箱内。</summary>
    bool IsInSandbox { get; }
    /// <summary>获取当前沙箱信息。</summary>
    SandboxInfo? CurrentSandbox { get; }
    /// <summary>获取当前沙箱标识。</summary>
    SandboxId? CurrentSandboxId { get; }
    /// <summary>获取健康状态。</summary>
    SandboxHealthState HealthState { get; }
    /// <summary>是否存在可执行逐命令包装的提供器（sandbox.enabled 且未进会话沙箱时使用）。</summary>
    bool CanWrapCommand { get; }
    /// <summary>
    /// 沙箱类型是否可用 — O(1) 查询
    /// </summary>
    /// <param name="type">沙箱类型</param>
    /// <returns>可用返回 true</returns>
    bool IsTypeAvailable(SandboxType type);
    /// <summary>
    /// 获取可用沙箱类型的快照拷贝 — 用于枚举/显示
    /// </summary>
    /// <returns>沙箱类型数组快照</returns>
    SandboxType[] GetAvailableTypes();

    /// <summary>进入沙箱。</summary>
    /// <param name="options">沙箱选项。</param>
    /// <param name="ct">取消令牌。</param>
    Task<SandboxInfo> EnterSandboxAsync(SandboxOptions options, CancellationToken ct = default);
    /// <summary>退出当前沙箱。</summary>
    /// <param name="ct">取消令牌。</param>
    Task ExitSandboxAsync(CancellationToken ct = default);
    /// <summary>切换沙箱提供器。</summary>
    /// <param name="type">目标沙箱类型。</param>
    /// <param name="ct">取消令牌。</param>
    Task SwitchProviderAsync(SandboxType type, CancellationToken ct = default);
    /// <summary>获取指定类型的提供器。</summary>
    /// <param name="type">沙箱类型。</param>
    ISandboxProvider? GetProvider(SandboxType type);
    /// <summary>将路径解析为沙箱内路径。</summary>
    /// <param name="path">原始路径。</param>
    string ResolvePath(string path);

    /// <summary>创建新沙箱。</summary>
    /// <param name="type">沙箱类型。</param>
    /// <param name="options">沙箱选项。</param>
    /// <param name="ct">取消令牌。</param>
    Task<SandboxInfo> CreateSandboxAsync(SandboxType type, SandboxOptions options, CancellationToken ct = default);
    /// <summary>销毁指定沙箱。</summary>
    /// <param name="sandboxId">沙箱标识。</param>
    /// <param name="ct">取消令牌。</param>
    Task DestroySandboxAsync(SandboxId sandboxId, CancellationToken ct = default);
    /// <summary>获取指定沙箱信息。</summary>
    /// <param name="sandboxId">沙箱标识。</param>
    SandboxInfo? GetSandboxInfo(SandboxId sandboxId);
    /// <summary>将路径解析为指定沙箱内路径。</summary>
    /// <param name="path">原始路径。</param>
    /// <param name="sandboxId">沙箱标识。</param>
    string ResolvePath(string path, SandboxId sandboxId);

    /// <summary>尝试进入沙箱,失败时回退。</summary>
    /// <param name="options">沙箱选项。</param>
    /// <param name="ct">取消令牌。</param>
    Task<SandboxDegradationResult> TryEnterWithFallbackAsync(SandboxOptions options, CancellationToken ct = default);
    /// <summary>在沙箱中执行命令。</summary>
    /// <param name="command">要执行的命令。</param>
    /// <param name="options">执行选项。</param>
    /// <param name="ct">取消令牌。</param>
    Task<SandboxExecutionResult> ExecuteInSandboxAsync(string command, SandboxExecutionOptions options, CancellationToken ct = default);
    /// <summary>继续执行挂起的沙箱执行。</summary>
    /// <param name="executionId">执行标识。</param>
    /// <param name="action">执行动作。</param>
    /// <param name="ct">取消令牌。</param>
    Task<SandboxExecutionResult> ContinueExecutionAsync(ExecutionId executionId, string action, CancellationToken ct = default);

    /// <summary>
    /// 逐命令沙箱包装 — 选择一个具备真隔离能力的 provider 包装命令；
    /// 无可用 provider 或 provider 不支持包装时返回 false（调用方必须显式降级并告警）。
    /// </summary>
    /// <param name="request">包装请求。</param>
    /// <param name="wrapped">包装结果。</param>
    /// <returns>成功包装返回 true。</returns>
    bool TryWrapCommandForSandbox(SandboxWrapRequest request, [NotNullWhen(true)] out SandboxWrappedCommand? wrapped);

    /// <summary>运行时添加沙箱提供器 — 插件加载时调用(ADR 0098)</summary>
    bool AddProvider(ISandboxProvider provider);

    /// <summary>运行时移除沙箱提供器 — 插件卸载时调用</summary>
    bool RemoveProvider(SandboxType type);
}