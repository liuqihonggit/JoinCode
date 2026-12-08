namespace Memdir.Services;

/// <summary>BuildSessionMeta 输入聚合 — 24 个平铺参数收敛为 6 组。</summary>
internal sealed record SessionMetaInput(
    SessionBasics Basics,
    SessionUsage Usage,
    SessionToolStats ToolStats,
    SessionGitStats GitStats,
    SessionFeatureFlags Features,
    string? FirstPrompt,
    decimal EstimatedCostUsd,
    List<DateTime> UserMessageTimestamps);
