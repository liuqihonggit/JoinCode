namespace Core.Plugins;

internal sealed record ReloadPluginAndWaitCmd(string PluginName, string FilePath, ReloadReason Reason, TaskCompletionSource Tcs) : IPluginReloadCommand;
