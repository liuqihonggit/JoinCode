namespace Memdir.Services;

    /// <summary>会话 Token 用量与错误计数。</summary>
    internal sealed record SessionUsage(long InputTokens, long OutputTokens, int UserInterruptions, int ToolErrors);
