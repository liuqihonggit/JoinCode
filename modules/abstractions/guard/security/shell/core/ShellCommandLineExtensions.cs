namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// CommandLine 到结构化 <see cref="ShellCommand"/> 的解析桥 — 复用既有 <see cref="ShellCommand.Parse"/>，不另写一套解析。
/// </summary>
public static class ShellCommandLineExtensions {
    /// <summary>把命令文本解析为结构化 ShellCommand；空命令或空白由 <see cref="ShellCommand.Parse"/> 拒绝。</summary>
    /// <param name="command">强类型命令文本。</param>
    public static ShellCommand ToShellCommand(this CommandLine command) => ShellCommand.Parse(command.Value);
}
