namespace Memdir.Services;

    /// <summary>会话功能使用标记。</summary>
    internal sealed record SessionFeatureFlags(
        bool UsesTaskAgent,
        bool UsesMcp,
        bool UsesWebSearch,
        bool UsesWebFetch);
