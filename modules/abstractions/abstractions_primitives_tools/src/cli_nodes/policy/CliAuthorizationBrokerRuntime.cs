namespace JoinCode.Abstractions.Tools;

/// <summary>jcc 宿主侧的 broker 单例与 shell 环境注入。</summary>
public static class CliAuthorizationBrokerRuntime {
    private static readonly Lazy<CliAuthorizationBroker> Broker = new(() => new CliAuthorizationBroker(enforcePolicyTrust: true));
    private static readonly ConcurrentDictionary<string, CliAuthorizationSession> Sessions = new(StringComparer.Ordinal);

    /// <summary>
    /// 为当前 shell 作用域创建或复用授权会话，返回应注入子进程的环境变量。
    /// </summary>
    /// <param name="agentId">agent 标识。</param>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="allowedTools">允许工具集合；空表示未收紧。</param>
    /// <param name="deniedTools">拒绝工具集合。</param>
    /// <param name="permissionMode">权限模式快照。</param>
    /// <returns>broker 管道名与 token 环境变量。</returns>
    public static IReadOnlyDictionary<string, string> EnsureEnvironment(
        AgentId agentId,
        SessionId sessionId,
        IEnumerable<string> allowedTools,
        IEnumerable<string> deniedTools,
        string? permissionMode) {
        var allowed = allowedTools.Where(static item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var denied = deniedTools.Where(static item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var key = string.Join('\u001f', [agentId, sessionId, permissionMode ?? "", string.Join(',', allowed), string.Join(',', denied)]);
        var session = Sessions.GetOrAdd(key, _ => Broker.Value.CreateSession(new CliAuthorizationScope {
            AgentId = agentId,
            SessionId = sessionId,
            AllowedTools = allowed,
            DeniedTools = denied,
            PermissionMode = permissionMode
        }));
        return new Dictionary<string, string>(StringComparer.Ordinal) {
            [CliAuthorizationEnvironment.PipeVariable] = session.PipeName,
            [CliAuthorizationEnvironment.TokenVariable] = session.Token
        };
    }
}
