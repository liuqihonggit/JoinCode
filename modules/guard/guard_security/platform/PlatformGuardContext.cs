namespace Core.Security.Platform;

/// <summary>
/// 平台护栏评估上下文 — 命令文本 + 工作目录。
/// <para>工作目录用于把相对路径按壳层语义折叠到绝对路径后再命中受保护目录。</para>
/// </summary>
/// <param name="Command">待评估的完整命令文本。</param>
/// <param name="WorkingDirectory">命令工作目录（可为空；为空时相对路径只做词法归一）。</param>
public sealed record PlatformGuardContext(
    string Command,
    string WorkingDirectory = "");
