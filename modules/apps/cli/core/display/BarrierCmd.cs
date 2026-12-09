namespace JoinCode.Cli.Display;

/// <summary>排空屏障 — 被处理即说明此前的命令全部完成；用于进程退出前的同步排空</summary>
public sealed record BarrierCmd(TaskCompletionSource<bool> Reply) : ConsoleCommand;
