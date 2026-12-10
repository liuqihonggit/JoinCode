namespace Memdir.Sync;

/// <summary>文件删除命令。</summary>
public sealed record FileDeletedCmd(string FilePath) : ITeamMemorySyncCommand;
