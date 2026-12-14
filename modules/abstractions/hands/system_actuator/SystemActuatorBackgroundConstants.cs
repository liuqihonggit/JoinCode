namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 系统执行器后台化常量
/// </summary>
public static class SystemActuatorBackgroundConstants {
    /// <summary>
    /// 后台化预算（15s）— Assistant 模式下命令运行超过此时间自动转后台
    /// </summary>
    public static readonly int AssistantBlockingBudgetMs = FeatureFlagCatalog.GetInt("SystemActuatorBackgroundConstants.AssistantBlockingBudgetMs"); // yaml默认 15_000

    /// <summary>
    /// 前台注册阈值（2s）— 命令运行超过此时间才注册为前台任务
    /// </summary>
    public static readonly int ProgressThresholdMs = FeatureFlagCatalog.GetInt("SystemActuatorBackgroundConstants.ProgressThresholdMs"); // yaml默认 2_000

    /// <summary>
    /// 判断命令是否允许自动后台化
    /// </summary>
    public static bool IsAutoBackgroundAllowed(string command) {
        var trimmed = command.TrimStart();
        var spaceIndex = trimmed.IndexOf(' ');
        var baseCmd = spaceIndex > 0 ? trimmed[..spaceIndex] : trimmed;
        baseCmd = Path.GetFileNameWithoutExtension(baseCmd);
        return !DisallowedAutoBackgroundCommands.Contains(baseCmd);
    }

    /// <summary>
    /// 禁止自动后台化的命令 — Bash: sleep; PowerShell: start-sleep, sleep
    /// </summary>
    internal static readonly FrozenSet<string> DisallowedAutoBackgroundCommands = new[] { SystemToolName.Sleep.ToValue(), "start-sleep" }
        .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
}
