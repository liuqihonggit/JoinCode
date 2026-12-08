namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 生命周期/引擎服务（partial；行为已迁入 LifecycleController）。</summary>
public sealed partial class ReplShell
{
    private readonly LifecycleController _lifecycle;
    internal void AttachEngineServices(
        IReadOnlyList<CommandSuggestion>? commands,
        string? themeName,
        CommandUsageMemory? commandUsage,
        string? statusLineTemplate,
        string? defaultShell = null,
        bool vimMode = false) => _lifecycle.AttachEngineServices(commands, themeName, commandUsage, statusLineTemplate, defaultShell, vimMode);
    public void SeedHistory(IEnumerable<string> entries) => _lifecycle.SeedHistory(entries);
    internal void SeedContent() => _lifecycle.SeedContent();
    private void RestoreInterruptedInput() => _lifecycle.RestoreInterruptedInput();
    internal void HandleEscape() => _lifecycle.HandleEscape();
}
