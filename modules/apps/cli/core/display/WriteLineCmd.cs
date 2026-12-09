namespace JoinCode.Cli.Display;

/// <summary>写入一行</summary>
public sealed record WriteLineCmd(string? Text) : ConsoleCommand;
