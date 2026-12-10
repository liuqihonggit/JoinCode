namespace Core.Bridge;

internal sealed record GetStateCmd(CancellationToken Ct, TaskCompletionSource<BridgeClientState> Tcs) : IBridgeCommand;
