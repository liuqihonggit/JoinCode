namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 当前运行进程的 profile 暴露上下文 — 由 <c>ProfileManager</c> 在启动与切换 profile 时写入，
/// 供没有 DI 注入 profile 的层（provider 的 tools 字段、CLI 命令）解析 <see cref="EffectiveTools"/>。
/// </summary>
public static class ToolExposureContext {
    private static volatile string s_profileName = "base";
    private static volatile IReadOnlyList<string>? s_enabledGroups;

    /// <summary>当前活跃 profile 名（默认 base）。</summary>
    public static string ProfileName => s_profileName;

    /// <summary>当前 profile 已启用的 tool-groups；null 表示全开。</summary>
    public static IReadOnlyList<string>? EnabledGroups => s_enabledGroups;

    /// <summary>更新当前 profile 暴露上下文（由 ProfileManager 调用）。</summary>
    /// <param name="profileName">profile 名。</param>
    /// <param name="enabledGroups">已启用工具组 id；null 表示全开。</param>
    public static void Set(string profileName, IReadOnlyList<string>? enabledGroups) {
        if (!string.IsNullOrWhiteSpace(profileName))
            s_profileName = profileName;
        s_enabledGroups = enabledGroups;
    }
}