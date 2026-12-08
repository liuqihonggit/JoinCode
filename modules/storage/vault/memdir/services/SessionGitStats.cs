namespace Memdir.Services;

    /// <summary>会话 Git 统计。</summary>
    internal sealed record SessionGitStats(
        int GitCommits,
        int GitPushes,
        int LinesAdded,
        int LinesRemoved,
        HashSet<string> ModifiedFiles);
