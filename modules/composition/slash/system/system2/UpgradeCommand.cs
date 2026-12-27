namespace JoinCode.ChatCommands;

/// <summary>
/// /upgrade 命令 — 对齐 TS upgrade.ts + ADR 0064 自动更新 / ADR 0254 整包更新器
/// 支持参数: check(默认) / force / download / apply / auto
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Upgrade, Description = "检查并执行自升级", Usage = "/upgrade [check|force|download|apply|auto]", Category = ChatCommandCategory.System, ArgumentHint = "[check|force|download|apply|auto]")]
[ChatCommandArg("action", Type = "string", Description = "升级操作", Enum = new[] { "check", "force", "download", "apply", "auto" })]
public sealed class UpgradeCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /upgrade 命令 — 根据子参数分发检查、强制检查、下载、应用、自动更新操作
    /// </summary>
    /// <param name="context">命令执行上下文，包含参数、服务容器、取消令牌等</param>
    /// <returns>命令执行结果（apply 拉起更新器成功后返回 Exit，由宿主退出交给更新器替换并重启）</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetNormalizedArgs(context).ToLowerInvariant();
        if (ChatCommandBase.IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("支持: check, force, download, apply, auto");
            return ChatCommandResult.Continue();
        }

        var upgradeService = context.Services?.GetService<IUpgradeService>();
        var currentVersion = upgradeService?.GetCurrentVersion() ?? GetFallbackVersion();
        TerminalHelper.WriteLine($"当前版本: {currentVersion}");

        if (upgradeService is null) {
            if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
                TerminalHelper.WriteLine("升级服务未初始化");
            }
            TerminalHelper.WriteLine($"请手动访问发布页: {JccEndpointsResolver.ReleasesPageUrl}");
            return ChatCommandResult.Continue();
        }

        switch (args) {
            case "":
            case "check":
                await CheckUpdateAsync(upgradeService, currentVersion, context.CancellationToken).ConfigureAwait(false);
                return ChatCommandResult.Continue();
            case "force":
                await ForceCheckAsync(upgradeService, context.CancellationToken).ConfigureAwait(false);
                return ChatCommandResult.Continue();
            case "download":
                await DownloadUpdateAsync(upgradeService, currentVersion, context.CancellationToken).ConfigureAwait(false);
                return ChatCommandResult.Continue();
            case "apply":
                return await ApplyUpdateAsync(upgradeService, currentVersion, context.CancellationToken).ConfigureAwait(false);
            case "auto":
                return await AutoUpdateAsync(upgradeService, currentVersion, context.CancellationToken).ConfigureAwait(false);
            default:
                TerminalHelper.WriteLine($"未知参数: {args}");
                TerminalHelper.WriteLine("用法: /upgrade [check|force|download|apply|auto]");
                return ChatCommandResult.Continue();
        }
    }

    private static async Task CheckUpdateAsync(IUpgradeService service, Version currentVersion, CancellationToken ct) {
        TerminalHelper.WriteLine("正在检查更新...");
        try {
            var latest = await service.GetLatestVersionAsync(ct).ConfigureAwait(false);
            if (latest is not null) {
                TerminalHelper.WriteLine($"最新版本: {latest}");
                if (latest > currentVersion) {
                    TerminalHelper.WriteLine("有新版本可用! 使用 /upgrade download 下载，/upgrade apply 安装");
                } else {
                    TerminalHelper.WriteLine("已是最新版本");
                }
            } else {
                TerminalHelper.WriteLine("无法获取最新版本信息（未配置更新源，且仓库无公开 Release）");
                TerminalHelper.WriteLine($"请手动访问发布页: {JccEndpointsResolver.ReleasesPageUrl}");
            }
        } catch (Exception ex) {
            ChatCommandBase.HandleError("检查更新", ex);
        }
    }

    private static async Task ForceCheckAsync(IUpgradeService service, CancellationToken ct) {
        TerminalHelper.WriteLine("正在强制检查更新...");
        try {
            var isAvailable = await service.IsUpdateAvailableAsync(ct).ConfigureAwait(false);
            TerminalHelper.WriteLine(isAvailable ? "有新版本可用" : "已是最新版本");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("检查更新", ex);
        }
    }

    private static async Task DownloadUpdateAsync(IUpgradeService service, Version currentVersion, CancellationToken ct) {
        TerminalHelper.WriteLine("正在获取更新信息...");
        try {
            var entry = await service.GetUpdateEntryAsync(ct).ConfigureAwait(false);
            if (entry is null) {
                TerminalHelper.WriteLine("无可用更新或未配置更新源");
                return;
            }
            if (string.IsNullOrWhiteSpace(entry.BundleUrl)) {
                TerminalHelper.WriteLine("当前更新清单未提供整包更新信息（bundleUrl），无法下载");
                TerminalHelper.WriteLine($"请手动访问发布页: {JccEndpointsResolver.ReleasesPageUrl}");
                return;
            }

            TerminalHelper.WriteLine($"发现更新: {currentVersion} → {entry.Version} ({entry.BundleSizeBytes / 1024 / 1024.0:F1} MB)");
            TerminalHelper.WriteLine("正在下载...");

            var result = await service.DownloadBundleAsync(entry, null, ct).ConfigureAwait(false);
            if (result.Success) {
                TerminalHelper.WriteLine($"下载完成: {result.DownloadedPath}");
                TerminalHelper.WriteLine("SHA256 校验通过");
                TerminalHelper.WriteLine("使用 /upgrade apply 安装更新");
            } else {
                TerminalHelper.WriteLine($"下载失败: {result.ErrorMessage}");
            }
        } catch (Exception ex) {
            ChatCommandBase.HandleError("下载更新", ex);
        }
    }

    private static async Task<ChatCommandResult> ApplyUpdateAsync(IUpgradeService service, Version currentVersion, CancellationToken ct) {
        TerminalHelper.WriteLine("正在获取并下载整包更新...");
        try {
            var entry = await service.GetUpdateEntryAsync(ct).ConfigureAwait(false);
            if (entry is null) {
                TerminalHelper.WriteLine("无可用更新或未配置更新源");
                return ChatCommandResult.Continue();
            }
            if (string.IsNullOrWhiteSpace(entry.BundleUrl)) {
                TerminalHelper.WriteLine("当前更新清单未提供整包更新信息（bundleUrl），无法自动更新");
                TerminalHelper.WriteLine($"请手动访问发布页: {JccEndpointsResolver.ReleasesPageUrl}");
                return ChatCommandResult.Continue();
            }

            TerminalHelper.WriteLine($"发现更新: {currentVersion} → {entry.Version} ({entry.BundleSizeBytes / 1024 / 1024.0:F1} MB)");
            TerminalHelper.WriteLine("正在下载完整更新包...");

            var downloadResult = await service.DownloadBundleAsync(entry, null, ct).ConfigureAwait(false);
            if (!downloadResult.Success) {
                TerminalHelper.WriteLine($"下载失败: {downloadResult.ErrorMessage}");
                return ChatCommandResult.Continue();
            }
            if (downloadResult.DownloadedPath is not { } downloadedPath) {
                TerminalHelper.WriteLine("下载结果缺少文件路径");
                return ChatCommandResult.Continue();
            }

            TerminalHelper.WriteLine("下载完成，正在启动更新器并退出，更新完成后将自动重启...");
            var startResult = await service.StartUpdaterAsync(downloadedPath, entry, ct).ConfigureAwait(false);
            if (!startResult.Success) {
                TerminalHelper.WriteLine($"启动更新器失败: {startResult.ErrorMessage}");
                return ChatCommandResult.Continue();
            }
            TerminalHelper.WriteLine("更新器已启动，程序即将退出并在完成替换后自动重启");
            return ChatCommandResult.Exit();
        } catch (Exception ex) {
            ChatCommandBase.HandleError("应用更新", ex);
            return ChatCommandResult.Continue();
        }
    }

    private static async Task<ChatCommandResult> AutoUpdateAsync(IUpgradeService service, Version currentVersion, CancellationToken ct) {
        TerminalHelper.WriteLine("自动更新模式...");
        try {
            var isAvailable = await service.IsUpdateAvailableAsync(ct).ConfigureAwait(false);
            if (!isAvailable) {
                TerminalHelper.WriteLine("已是最新版本");
                return ChatCommandResult.Continue();
            }
            return await ApplyUpdateAsync(service, currentVersion, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            ChatCommandBase.HandleError("自动更新", ex);
            return ChatCommandResult.Continue();
        }
    }

    private static Version GetFallbackVersion() {
        return typeof(UpgradeCommand).Assembly.GetName().Version ?? new Version(0, 1, 0);
    }
}
