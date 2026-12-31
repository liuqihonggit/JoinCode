
namespace JoinCode.Abstractions.Models.Ssh;

public sealed class SshSessionConfig {
    /// <summary>获取主机地址。</summary>
    public required string Host { get; init; }
    /// <summary>获取端口。</summary>
    public int Port { get; init; } = 22;
    /// <summary>获取用户名。</summary>
    public required string Username { get; init; }
    /// <summary>获取认证方式。</summary>
    public SshAuthMethod AuthMethod { get; init; } = SshAuthMethod.PrivateKey;

    /// <summary>获取私钥内容（敏感凭据；<see cref="SecretString"/> 仅在真正使用凭据的边界通过 <see cref="SecretString.Reveal"/> 取明文，禁止写入日志、异常消息或用户可见文本）。</summary>
    public SecretString? PrivateKey { get; init; }

    /// <summary>获取私钥口令（敏感凭据；取值与日志约束同 <see cref="PrivateKey"/>）。</summary>
    public SecretString? Passphrase { get; init; }

    /// <summary>获取密码（敏感凭据；取值与日志约束同 <see cref="PrivateKey"/>）。</summary>
    public SecretString? Password { get; init; }

    /// <summary>获取已知主机策略。</summary>
    public SshKnownHostsPolicy KnownHostsPolicy { get; init; } = SshKnownHostsPolicy.AcceptNew;

    /// <summary>获取连接超时时间(毫秒)。</summary>
    public int ConnectionTimeoutMs { get; init; } = FeatureFlagCatalog.GetInt("SshSessionConfig.ConnectionTimeoutMs"); // yaml默认 30000

    /// <summary>获取保活间隔(毫秒)。</summary>
    public int KeepAliveIntervalMs { get; init; } = FeatureFlagCatalog.GetInt("SshSessionConfig.KeepAliveIntervalMs"); // yaml默认 30000

    /// <summary>获取最大重连次数。</summary>
    public int MaxReconnectAttempts { get; init; } = FeatureFlagCatalog.GetInt("SshSessionConfig.MaxReconnectAttempts"); // yaml默认 10

    /// <summary>获取重连延迟(毫秒)。</summary>
    public int ReconnectDelayMs { get; init; } = FeatureFlagCatalog.GetInt("SshSessionConfig.ReconnectDelayMs"); // yaml默认 1000

    /// <summary>获取最大重连延迟(毫秒)。</summary>
    public int MaxReconnectDelayMs { get; init; } = FeatureFlagCatalog.GetInt("SshSessionConfig.MaxReconnectDelayMs"); // yaml默认 30000

    /// <summary>获取是否自动重连。</summary>
    public bool AutoReconnect { get; init; } = true;
}