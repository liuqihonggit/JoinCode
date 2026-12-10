namespace Core.Bridge;

internal sealed record StopCmd(CancellationToken Ct, TaskCompletionSource Tcs) : IBridgeCommand;
