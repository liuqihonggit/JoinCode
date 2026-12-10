namespace Memdir.Sync;

/// <summary>文件变更命令。</summary>
public sealed record FileChangedCmd(string FilePath) : ITeamMemorySyncCommand;
