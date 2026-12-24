namespace Core.Agents.Coordinator.Core.Messaging;

/// <summary>
/// Agent 输出 channel 管理器实现 — 单一汇聚 Channel&lt;AgentOutputChunk&gt;
/// 所有 Agent 的流式输出写入同一个 channel，前台通过 ReadAllAsync 拉取
/// /switch 命令通过 AgentOutputDisplayMode 过滤，不匹配的 chunk 跳过不显示
/// </summary>
public sealed partial class AgentOutputChannelManager : ServiceEntity, JoinCode.Abstractions.Interfaces.IAgentOutputChannelManager {
    private readonly System.Threading.Channels.Channel<JoinCode.Abstractions.Interfaces.AgentOutputChunk> _outputChannel =
        System.Threading.Channels.Channel.CreateBounded<JoinCode.Abstractions.Interfaces.AgentOutputChunk>(new BoundedChannelOptions(1024) {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    private volatile ImmutableHamT<AgentId, string?> _activeAgents = ImmutableHamT<AgentId, string?>.Empty;
    private AgentId? _displayModeTarget;
    private readonly ILogger? _logger;

    /// <summary>
    /// 构造 Agent 输出 channel 管理器实例
    /// </summary>
    /// <param name="logger">可选日志记录器</param>
    public AgentOutputChannelManager(ILogger? logger = null) {
        _logger = logger;
    }

    /// <summary>
    /// 注册 Agent
    /// </summary>
    public void Register(AgentId agentId, string? displayName) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId.Value);
        SetActiveAgent(agentId, displayName);
    }

    /// <summary>
    /// 注销 Agent
    /// </summary>
    public void Unregister(AgentId agentId) {
        TryRemoveActiveAgent(agentId, out _);
    }

    /// <summary>
    /// 向输出 channel 写入 chunk
    /// </summary>
    public void Write(AgentId agentId, string? agentName, string content, JoinCode.Abstractions.Interfaces.AgentOutputChunkType type) {
        if (string.IsNullOrEmpty(content)) return;
        _outputChannel.Writer.TryWrite(new JoinCode.Abstractions.Interfaces.AgentOutputChunk {
            AgentId = agentId,
            AgentName = agentName,
            Content = content,
            Type = type
        });
    }

    /// <summary>
    /// 从输出 channel 拉取所有 chunk
    /// </summary>
    public async IAsyncEnumerable<JoinCode.Abstractions.Interfaces.AgentOutputChunk> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken) {
        await foreach (var chunk in _outputChannel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false)) {
            yield return chunk;
        }
    }

    /// <summary>
    /// 获取所有活跃 Agent 列表
    /// </summary>
    public IReadOnlyList<JoinCode.Abstractions.Interfaces.AgentOutputInfo> GetActiveAgents() {
        return _activeAgents.Select(kv => new JoinCode.Abstractions.Interfaces.AgentOutputInfo {
            AgentId = kv.Key,
            DisplayName = kv.Value
        }).ToList();
    }

    /// <summary>
    /// 设置输出显示模式
    /// </summary>
    public void SetDisplayMode(AgentId? targetAgentId) {
        _displayModeTarget = targetAgentId;
    }

    /// <summary>
    /// 获取当前显示模式
    /// </summary>
    public AgentId? GetDisplayMode() => _displayModeTarget;

    /// <summary>
    /// 判断指定 Agent 的输出是否应显示
    /// </summary>
    public bool ShouldDisplay(AgentId agentId) {
        var target = _displayModeTarget;
        return target is null || string.Equals(target.Value.Value, agentId.Value, StringComparison.OrdinalIgnoreCase);
    }

    private void SetActiveAgent(AgentId key, string? value) {
        var current = _activeAgents;
        while (true) {
            var updated = current.SetItem(key, value);
            if (Interlocked.CompareExchange(ref _activeAgents, updated, current) == current) return;
            current = _activeAgents;
        }
    }

    private bool TryRemoveActiveAgent(AgentId key, out string? value) {
        value = null;
        var current = _activeAgents;
        while (current.ContainsKey(key)) {
            value = current[key];
            var updated = current.Remove(key);
            if (Interlocked.CompareExchange(ref _activeAgents, updated, current) == current) return true;
            current = _activeAgents;
        }
        return false;
    }

    /// <summary>释放 — 完成 Channel（幂等）</summary>
    public override void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _outputChannel.Writer.TryComplete();
        base.Dispose();
    }

    private int _disposed;
}