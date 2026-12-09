namespace JoinCode.Cli.Display;

/// <summary>读取一行 — Reply 在 Actor 处理时完成</summary>
public sealed record ReadLineCmd(TaskCompletionSource<string> Reply) : ConsoleCommand;
