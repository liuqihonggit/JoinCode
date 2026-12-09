namespace JoinCode.Cli.Display;

/// <summary>读取一个按键 — Reply 在 Actor 处理时完成</summary>
public sealed record ReadKeyCmd(bool Intercept, TaskCompletionSource<ConsoleKeyInfo> Reply) : ConsoleCommand;
