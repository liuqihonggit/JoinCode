namespace JoinCode.Abstractions.Tools;

/// <summary>broker 签发给一次 shell/工具链的管道位置与令牌。</summary>
internal sealed record CliAuthorizationSession(string PipeName, string Token);
