namespace Memdir.Sync;

/// <summary>文件重命名命令。</summary>
public sealed record FileRenamedCmd(string OldPath, string NewPath) : ITeamMemorySyncCommand;
