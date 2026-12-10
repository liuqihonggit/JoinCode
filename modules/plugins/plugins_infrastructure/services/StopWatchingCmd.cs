namespace Core.Plugins;

internal sealed record StopWatchingCmd(CancellationToken Ct, TaskCompletionSource Tcs) : IPluginReloadCommand;
