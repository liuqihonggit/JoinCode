namespace Core.Plugins;

internal sealed record ReloadPluginCmd(string PluginName, string FilePath, ReloadReason Reason) : IPluginReloadCommand;
