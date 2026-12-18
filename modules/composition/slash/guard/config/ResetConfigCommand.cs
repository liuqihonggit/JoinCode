
namespace JoinCode.ChatCommands;

/// <summary>
/// /reset-config 命令 — 重置配置文件到默认状态
/// 支持按范围重置:all(全部)、auth(认证)、settings(设置)、trust(信任)、onboarding(引导)
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.ResetConfig, Description = "重置配置文件到默认状态（需确认；非交互加 --yes）", Usage = "/reset-config [all|auth|settings|trust|onboarding] [--yes]", Category = ChatCommandCategory.Config, ArgumentHint = "[all|auth|settings|trust|onboarding] [--yes]")]
[ChatCommandArg("scope", Type = "string", Description = "重置范围: all=全部配置, auth=登录凭据, settings=设置项, trust=信任目录, onboarding=首次引导状态", Enum = new[] { "all", "auth", "settings", "trust", "onboarding" }, Default = "all")]
public sealed class ResetConfigCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /reset-config 命令 — 根据范围参数重置对应配置文件
    /// 未指定范围时默认重置全部配置
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>命令执行结果,始终返回 Continue 表示继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var rawArgs = ChatCommandBase.GetNormalizedArgs(context).Trim();
        if (ChatCommandBase.IsHelpFlag(rawArgs)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("重置范围: all, auth, settings, trust, onboarding；非交互场景需加 --yes");
            return ChatCommandResult.Continue();
        }
        // TASK214 — 破坏性操作先确认：TUI/交互 CLI 走 context.Confirm；非交互（管道/MCP）无回答通道时
        // 明确拒绝并给 --yes 逃逸口，不再"一条命令静默清空 auth.yml + 删 onboarding 标记"。
        var force = rawArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(token => token.Equals("--yes", StringComparison.OrdinalIgnoreCase));
        var args = string.Join(' ', rawArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(token => !token.Equals("--yes", StringComparison.OrdinalIgnoreCase))).ToLowerInvariant();

        // 先校验范围再弹确认：旧实现让 /reset-config bogus 先问「确认重置 bogus 配置？」，
        // 用户在交互界面确认后才发现选项不存在，破坏性操作不应该走到确认这一步。
        var scope = string.IsNullOrEmpty(args) ? "all" : args;
        if (scope is not ("all" or "auth" or "settings" or "trust" or "onboarding")) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {args}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("可用选项: all, auth, settings, trust, onboarding");
            return ChatCommandResult.Continue();
        }

        if (!force) {
            var scopeText = scope == "all"
                ? "全部配置（auth / settings / trust / onboarding）"
                : $"{scope} 配置";
            var confirmed = context.Confirm?.Invoke($"确认重置 {scopeText}？此操作不可撤销。") ?? false;
            if (!confirmed) {
                TerminalHelper.WriteLine($"已取消 — 配置未改动。非交互场景需显式确认: /reset-config {scope} --yes");
                return ChatCommandResult.Continue();
            }
        }

        var fs = context.GetCommandServices().FileSystem;
        // 路径走 AppDataPaths 唯一数据源 — 尊重 JCC_APP_DATA_FOLDER 覆盖（E2E 隔离目录），
        // 不再硬编码 UserProfile/.jcc（否则测试会重置真实用户配置）。
        var jccDir = AppDataConstants.Paths.JccDirectory;

        if (scope == "all") {
            await ResetAllAsync(jccDir, fs, context.CancellationToken).ConfigureAwait(false);
        } else {
            switch (scope) {
                case "auth":
                await ResetAuthAsync(jccDir, fs, context.CancellationToken).ConfigureAwait(false);
                break;
                case "settings":
                await ResetSettingsAsync(jccDir, fs, context.CancellationToken).ConfigureAwait(false);
                break;
                case "trust":
                await ResetTrustAsync(jccDir, fs, context.CancellationToken).ConfigureAwait(false);
                break;
                case "onboarding":
                await ResetOnboardingAsync(jccDir, fs, context.CancellationToken).ConfigureAwait(false);
                break;
            }
        }

        return ChatCommandResult.Continue();
    }

    private static async Task ResetAllAsync(string jccDir, IFileSystem fs, CancellationToken ct) {
        TerminalHelper.WriteLine("重置所有配置文件...");
        TerminalHelper.NewLine();

        await ResetAuthAsync(jccDir, fs, ct).ConfigureAwait(false);
        await ResetSettingsAsync(jccDir, fs, ct).ConfigureAwait(false);
        await ResetTrustAsync(jccDir, fs, ct).ConfigureAwait(false);
        await ResetOnboardingAsync(jccDir, fs, ct).ConfigureAwait(false);

        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"{TerminalColors.Success}✓ 所有配置已重置{AnsiStyleEnumConstants.Reset}");
    }

    private static async Task ResetAuthAsync(string jccDir, IFileSystem fs, CancellationToken ct) {
        var authFile = Path.Combine(jccDir, AppDataConstants.AuthFileName);
        var legacyAuthFile = ConfigTextFormat.LegacyJsonPath(authFile);
        var reset = false;
        if (fs.FileExists(authFile)) {
            await fs.WriteAllTextAsync(authFile, "{}", ct).ConfigureAwait(false);
            reset = true;
        }
        if (fs.FileExists(legacyAuthFile)) {
            await fs.WriteAllTextAsync(legacyAuthFile, "{}", ct).ConfigureAwait(false);
            reset = true;
        }

        TerminalHelper.WriteLine(reset ? "  ✓ auth.yml 已清空" : "  · auth.yml 不存在");
    }

    private static async Task ResetSettingsAsync(string jccDir, IFileSystem fs, CancellationToken ct) {
        try {
            var hubConfig = await FetchHubConfigDefaultAsync(ct).ConfigureAwait(false);
            await Core.Configuration.SettingsLoader.BuildHubDrivenConfigTreeAsync(fs, jccDir, hubConfig, ct).ConfigureAwait(false);
            TerminalHelper.WriteLine("  ✓ 配置已从 Hub 重置 (settings.yml + current/)");
        } catch (Exception ex) {
            TerminalHelper.WriteLine($"  ✗ 配置重置失败: {ChatCommandBase.FormatUserError(ex)}");
            TerminalHelper.WriteLine("    请确认 jcchub.exe 已启动后重试");
        }
    }

    /// <summary>
    /// 从 Hub /config/default 获取供应商配置 — Hub 不可达时抛异常
    /// </summary>
    private static async Task<HubConfigDefaultResponse> FetchHubConfigDefaultAsync(CancellationToken ct) {
        using var client = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("ResetConfigCommand.TimeoutMs") };
        var response = await client.GetAsync("http://localhost:3457/config/default", ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Hub /config/default 返回 {response.StatusCode}，请确认 jcchub.exe 已启动");

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var configDefault = RelaxedJsonSerializer.Deserialize(json, HubConfigJsonContext.Default.HubConfigDefaultResponse);
        if (configDefault is null || configDefault.Vendor.Count == 0)
            throw new InvalidOperationException("Hub /config/default 返回空配置");

        return configDefault;
    }

    private static async Task ResetTrustAsync(string jccDir, IFileSystem fs, CancellationToken ct) {
        var trustFile = Path.Combine(jccDir, AppDataConstants.TrustedFoldersFileName);
        if (fs.FileExists(trustFile)) {
            await fs.WriteAllTextAsync(trustFile, "{\"folders\":[]}", ct).ConfigureAwait(false);
            TerminalHelper.WriteLine("  ✓ trusted_folders.json 已清空");
        } else {
            TerminalHelper.WriteLine("  · trusted_folders.json 不存在");
        }
    }

    private static async Task ResetOnboardingAsync(string jccDir, IFileSystem fs, CancellationToken ct) {
        var onboardingFile = Path.Combine(jccDir, "onboarding_complete.json");
        if (fs.FileExists(onboardingFile)) {
            fs.DeleteFile(onboardingFile);
            TerminalHelper.WriteLine("  ✓ onboarding_complete.json 已删除");
        } else {
            TerminalHelper.WriteLine("  · onboarding_complete.json 不存在");
        }
    }
}