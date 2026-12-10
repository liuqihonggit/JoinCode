namespace Core.Plugins;

internal sealed record StartWatchingCmd(string PluginDirectory, CancellationToken Ct, TaskCompletionSource Tcs) : IPluginReloadCommand;
