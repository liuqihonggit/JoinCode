namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 宿主任意工具执行的集中授权入口 — <c>jcc mcp_call</c> / <c>jcc tool call</c> 的 host 路径共用。
/// <para>没有授权会话（用户直接在终端调用）时放行，由宿主既有权限管线处理；
/// 有会话（agent shell 内）时只允许当前 agent 工具域内的工具，封住 mcp_call 绕过。</para>
/// </summary>
public static class CliHostToolAuthorization {
    /// <summary>宿主任意工具执行的集中授权入口。</summary>
    /// <param name="toolName">协议工具名。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>授权判定。</returns>
    public static Task<CliAuthorizationDecision> AuthorizeAsync(
        string toolName,
        CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        var pipeName = Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.PipeVariable);
        var token = Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.TokenVariable);
        if (string.IsNullOrWhiteSpace(pipeName) || string.IsNullOrWhiteSpace(token)) {
            return Task.FromResult(CliAuthorizationDecision.Allow("Host.Manual"));
        }
        return CliToolAuthorizationClient.AuthorizeHostToolAsync(pipeName, token, toolName, cancellationToken);
    }

    /// <summary>
    /// 读取当前 agent 的工具域快照 — tree/find/help 用它裁剪发现结果。
    /// <para>没有会话或 broker 不可达时返回 null（不裁剪）：发现是只读辅助，执行门禁仍独立生效。</para>
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>工具域快照；无会话时 null。</returns>
    public static Task<CliToolScopeSnapshot?> GetScopeAsync(CancellationToken cancellationToken = default) {
        var pipeName = Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.PipeVariable);
        var token = Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.TokenVariable);
        if (string.IsNullOrWhiteSpace(pipeName) || string.IsNullOrWhiteSpace(token)) {
            return Task.FromResult<CliToolScopeSnapshot?>(null);
        }
        return CliToolAuthorizationClient.GetScopeSnapshotAsync(
            new CliAuthorizationSession(pipeName, token),
            cancellationToken);
    }
}
