namespace Core.Bridge;

internal sealed record StartCmd(CancellationToken Ct, TaskCompletionSource Tcs) : IBridgeCommand;
