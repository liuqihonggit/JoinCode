namespace Core.Configuration;

/// <summary>
/// 更新配置解析 — 优先级：环境变量 &gt; <c>settings.yml</c> 的 <c>update</c> 节点 &gt; 内置默认值（ADR 0063 / 0064 / 0225）
/// </summary>
public static class UpdateSourceConfigResolver {
    /// <summary>
    /// 解析生效的更新配置 — 纯函数，不读磁盘（设置由调用方加载后传入）
    /// </summary>
    /// <param name="settings">已加载的用户设置（可为 null）</param>
    /// <returns>生效的更新源配置</returns>
    public static UpdateSourceConfig Resolve(SettingsJson? settings) {
        var configured = settings?.Update;
        return new UpdateSourceConfig {
            SourceType = Pick(
                Environment.GetEnvironmentVariable(JccEnvVar.UpdateSourceType.ToValue()),
                configured?.SourceType,
                "static"),
            ManifestUrl = PickOrNull(
                Environment.GetEnvironmentVariable(JccEnvVar.UpdateManifestUrl.ToValue()),
                configured?.ManifestUrl),
            Channel = Pick(
                Environment.GetEnvironmentVariable(JccEnvVar.UpdateChannel.ToValue()),
                configured?.Channel,
                "stable"),
            AutoUpdate = configured?.AutoUpdate ?? false,
            CheckOnStartup = configured?.CheckOnStartup ?? true,
            CheckIntervalHours = configured?.CheckIntervalHours ?? 24,
        };
    }

    /// <summary>
    /// 从用户 <c>settings.yml</c> 读取并解析更新配置
    /// </summary>
    /// <param name="fs">文件系统</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>生效的更新源配置</returns>
    public static async Task<UpdateSourceConfig> ResolveAsync(IFileSystem fs, CancellationToken cancellationToken = default) {
        var settings = await ConfigLoader.LoadSettingsJsonAsync(fs, cancellationToken).ConfigureAwait(false);
        return Resolve(settings);
    }

    private static string Pick(string? envValue, string? configValue, string fallback) {
        if (!string.IsNullOrWhiteSpace(envValue)) return envValue;
        if (!string.IsNullOrWhiteSpace(configValue)) return configValue;
        return fallback;
    }

    private static string? PickOrNull(string? envValue, string? configValue) {
        if (!string.IsNullOrWhiteSpace(envValue)) return envValue;
        if (!string.IsNullOrWhiteSpace(configValue)) return configValue;
        return null;
    }
}
