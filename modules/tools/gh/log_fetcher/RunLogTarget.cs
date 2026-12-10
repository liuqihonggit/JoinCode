/// <summary>日志流目标 — owner/repo/run/job 与失败模式。</summary>
internal sealed record RunLogTarget(
    string Owner,
    string Repo,
    string RunId,
    string? JobId,
    bool FailedOnly);