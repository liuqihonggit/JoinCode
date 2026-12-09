namespace JoinCode.Cli.Display;

/// <summary>设置光标位置</summary>
public sealed record SetCursorPositionCmd(int Left, int Top) : ConsoleCommand;
