namespace JoinCode.Entry;

/// <summary>
/// CLI 启动工作流 — 交互式 Onboarding/信任确认（ADR 0143 表现层留宿主；配置文件初始化已提取至引擎 EngineConfigInitializer）
/// </summary>
internal static class StartupWorkflow {

    internal static async Task<bool> CheckWorkspaceTrustAsync(CommandLineOptions options, IFileSystem fs) {
        var workspacePath = fs.GetCurrentDirectory();
        await using var trustManager = new TrustFolderManager(fs);

        if (trustManager.IsTrusted(workspacePath)) {
            return true;
        }

        if (options.TrustWorkspace) {
            trustManager.Trust(workspacePath);
            return true;
        }

        // 纯 CLI 模式的信任确认 — 循环直到用户输入有效值（y/N），防止无效输入后卡死
        Cli.TerminalHelper.WriteLine($"工作目录 {workspacePath} 尚未被信任。");

        if (!CanPromptForTrust(options)) {
            Cli.TerminalHelper.WriteLine("非交互模式（-p/--non-interactive/CI）不读取 stdin 确认信任；请用 --trust 或把目录加入信任列表后重试。");
            return false;
        }

        Cli.TerminalHelper.WriteRaw("是否信任此目录? (y/N): ");

        while (true) {
            var response = Cli.TerminalHelper.ReadLine();
            var lower = response?.ToLowerInvariant();

            if (lower == "y") {
                trustManager.Trust(workspacePath);
                return true;
            }

            if (lower == "n" || string.IsNullOrEmpty(response)) {
                return false;
            }

            Cli.TerminalHelper.WriteLine("无效输入，请输入 y 或 N。");
            Cli.TerminalHelper.WriteRaw("是否信任此目录? (y/N): ");
        }
    }

    /// <summary>
    /// 是否允许从 stdin 读取交互确认 — 一次性提示词（-p）、--non-interactive、stream-json 与测试环境都不允许，
    /// 否则会阻塞在 ReadLine 上（脚本/Agent 驱动场景表现为静默挂起）。
    /// </summary>
    /// <param name="options">启动选项。</param>
    /// <returns>允许交互确认时返回 <see langword="true"/>。</returns>
    internal static bool CanPromptForTrust(CommandLineOptions options) =>
        !options.IsNonInteractiveMode && !Core.Utils.TestEnvironmentDetector.IsNonInteractive;
}