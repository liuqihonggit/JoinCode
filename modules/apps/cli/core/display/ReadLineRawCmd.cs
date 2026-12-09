namespace JoinCode.Cli.Display;

/// <summary>读取一行（保留 null EOF 语义）— Reply 在 Actor 处理时完成</summary>
public sealed record ReadLineRawCmd(TaskCompletionSource<string?> Reply) : ConsoleCommand;
