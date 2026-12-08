namespace Memdir.Services;

    /// <summary>会话扫描基础信息。</summary>
    internal sealed record SessionBasics(
        string SessionId,
        DateTime CreationTimeUtc,
        double DurationMinutes,
        int UserMessageCount,
        int AssistantMessageCount);
