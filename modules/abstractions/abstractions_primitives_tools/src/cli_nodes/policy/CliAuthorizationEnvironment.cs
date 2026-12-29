namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 分组 exe 与 jcc 共享的 CLI 授权环境变量名。
/// <para>变量只携带 broker 管道名与随机会话令牌；权限真相始终在 jcc 宿主的 broker 内。</para>
/// </summary>
public static class CliAuthorizationEnvironment {
    /// <summary>本机授权 broker 管道名。</summary>
    public const string PipeVariable = "JCC_CLI_AUTH_PIPE";

    /// <summary>本次 shell/工具调用的随机会话令牌。</summary>
    public const string TokenVariable = "JCC_CLI_AUTH_TOKEN";

    /// <summary>可选审计落盘路径（JSONL）；未设置时不写审计。审计失败不影响授权判定。</summary>
    public const string AuditLogVariable = "JCC_CLI_AUDIT_LOG";

    /// <summary>显式允许 agent shell 嵌套启动新的 jcc 会话（默认拒绝，防止绕过父 broker 工具域）。</summary>
    public const string AllowNestedLaunchVariable = "JCC_ALLOW_NESTED_LAUNCH";

    /// <summary>当前 agent 会话标识（供子进程 CLI 动态入口 <c>jcc tool call slash_call|recall_map</c> 定位活会话/索引）。</summary>
    public const string SessionVariable = "JCC_SESSION_ID";

    /// <summary>宿主进程启动工作目录（子进程跨目录执行时仍把 slash_call 待执行项写回活会话队列所在根）。</summary>
    public const string WorkspaceRootVariable = "JCC_AGENT_CWD";
}
