namespace JoinCode.Cli.Display;

/// <summary>写入原始文本（不换行）</summary>
public sealed record WriteRawCmd(string Text) : ConsoleCommand;
