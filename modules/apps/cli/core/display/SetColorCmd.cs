namespace JoinCode.Cli.Display;

/// <summary>设置前景色 — Reply 返回之前的颜色</summary>
public sealed record SetColorCmd(ConsoleColor Color, TaskCompletionSource<ConsoleColor> Reply) : ConsoleCommand;
