namespace JoinCode.App.Builder;

/// <summary>
/// 引擎配置初始化器 — 确保全局配置文件存在（ADR 0143 从 cli StartupWorkflow 提取的引擎部分）。
/// <para>首次启动自动创建带注释的模板，不覆盖已有文件；必须在 LoadConfigAsync 之前调用。</para>
/// <para>交互式 Onboarding/信任确认留在宿主侧 StartupWorkflow（CLI 表现层）。</para>
/// </summary>
public static class EngineConfigInitializer {
    /// <summary>
    /// 确保全局配置文件存在 — 首次启动时自动创建带注释的模板，不覆盖已有文件
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="modelConfigLoader">模型配置加载器，用于生成默认配置模板的模型 ID；null 时使用回退默认值</param>
    public static async Task EnsureConfigFilesExistAsync(IFileSystem fs, IModelConfigLoader? modelConfigLoader = null) {
        var appDataPath = AppDataConstants.Paths.JccDirectory;
        var settingsPath = System.IO.Path.Combine(appDataPath, AppDataConstants.SettingsFileName);
        var authPath = System.IO.Path.Combine(appDataPath, AppDataConstants.AuthFileName);

        if (!fs.DirectoryExists(appDataPath)) {
            DirectoryHelper.EnsureDirectoryExists(fs, appDataPath);
        }

        // 旧 json 存在时不能新建空 yml —— 否则空 yml 会遮蔽旧配置（ADR 0176 迁移窗口）
        if (!fs.FileExists(settingsPath) && !fs.FileExists(Path.ChangeExtension(settingsPath, ".json"))) {
            await fs.WriteAllTextAsync(settingsPath, BuildDefaultSettingsTemplate(modelConfigLoader)).ConfigureAwait(false);
        }

        if (!fs.FileExists(authPath) && !fs.FileExists(Path.ChangeExtension(authPath, ".json"))) {
            await fs.WriteAllTextAsync(authPath, BuildDefaultAuthTemplate()).ConfigureAwait(false);
        }
    }

    private static string BuildDefaultSettingsTemplate(IModelConfigLoader? modelConfigLoader) {
        return """
            # 配置文件用户格式为 YAML（ADR 0176）；以下为可选项示例，取消注释后生效
            # 供应商与 API Key 不需要在这里配置 —— 在 jcc 里运行 /login <provider> 即可（ADR 0197）
            # 内置预设供应商见 resources/guard/vendor_inferences.yml；自定义端点用 JCC_ENDPOINT

            # 模型 ID，可用 /model 命令切换
            # model: deepseek-flash

            # 推理努力级别: low | medium | high
            # effortLevel: high

            # 快速模式：使用轻量模型处理简单任务
            # fastMode: false

            # 默认 Shell: powershell | bash | cmd
            # defaultShell: powershell

            # 语言: zh-CN | en-US
            # language: zh-CN

            # 自动记忆：自动将重要信息保存到记忆文件
            # autoMemoryEnabled: true
            """;
    }

    private static string BuildDefaultAuthTemplate() {
        return """
            # API Key 存储 — 推荐用 /login <provider> 写入，不必手改本文件
            # 键名为 Provider 名称，值为对应的 API Key
            #
            # 示例:
            # deepseek: your-api-key
            """;
    }
}
