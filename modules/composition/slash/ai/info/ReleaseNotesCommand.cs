
namespace JoinCode.ChatCommands;

/// <summary>
/// /release-notes 命令 — 查看版本发布说明
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.ReleaseNotes, Description = "查看版本发布说明", Usage = "/release-notes [version]", Category = ChatCommandCategory.Info, ArgumentHint = "[version]", IsHidden = true)]
[ChatCommandArg("version", Type = "string", Description = "要查看的版本号,省略则显示最近 5 个版本的发布说明")]
public sealed class ReleaseNotesCommand : ChatCommandBase {
    /// <summary>
    /// 执行发布说明命令,从发布说明服务获取最近 5 个版本并输出到终端
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数与取消令牌</param>
    /// <returns>表示命令执行结果的任务,始终返回 Continue 以继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var version = ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context));
        if (ChatCommandBase.IsHelpFlag(version)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("省略版本号时显示最近 5 个版本的发布说明");
            return ChatCommandResult.Continue();
        }
        var releaseNotesService = ChatCommandBase.GetService<IReleaseNotesService>(context);
        var currentVersion = typeof(ReleaseNotesCommand).Assembly.GetName().Version?.ToString() ?? "unknown";

        TerminalHelper.WriteLine($"发布说明 (当前版本: {currentVersion})");
        TerminalHelper.NewLine();

        if (releaseNotesService is null) {
            WriteServiceUnavailable(version);
            return ChatCommandResult.Continue();
        }

        try {
            var releases = await releaseNotesService.GetRecentReleasesAsync(5, context.CancellationToken).ConfigureAwait(false);

            if (releases.Count == 0) {
                TerminalHelper.WriteLine("暂无发布说明数据");
                TerminalHelper.WriteLine($"请访问发布说明页面: {JccEndpointsResolver.ReleasesPageUrl}");
                return ChatCommandResult.Continue();
            }

            // 指定版本时按可用数据过滤 —— 旧实现直接忽略参数，/release-notes 9.9.9 会展示无关版本
            var visible = FilterReleases(releases, version, out var notFound);
            if (notFound) return ChatCommandResult.Continue();

            foreach (var release in visible) WriteReleaseNotes(release);
        } catch (Exception ex) {
            ChatCommandBase.HandleError("获取发布说明", ex);
            TerminalHelper.WriteLine($"请访问发布说明页面: {JccEndpointsResolver.ReleasesPageUrl}");
        }

        return ChatCommandResult.Continue();
    }

    private static void WriteServiceUnavailable(string version) {
        if (!string.IsNullOrEmpty(version))
            TerminalHelper.WriteLine($"查看版本 {version} 的发布说明");

        if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            TerminalHelper.WriteLine("发布说明服务未初始化");
        }
        TerminalHelper.WriteLine($"请访问发布说明页面: {JccEndpointsResolver.ReleasesPageUrl}");
    }

    private static IReadOnlyList<ReleaseInfo> FilterReleases(IReadOnlyList<ReleaseInfo> releases, string version, out bool notFound) {
        notFound = false;
        if (string.IsNullOrEmpty(version)) return releases;

        var normalized = version.TrimStart('v', 'V');
        var visible = releases
            .Where(r => string.Equals(r.Version.TrimStart('v', 'V'), normalized, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (visible.Count > 0) return visible;

        notFound = true;
        TerminalHelper.WriteLine($"未找到版本 {version} 的发布说明（仅能查询最近 {releases.Count} 个版本）");
        TerminalHelper.WriteLine($"可用版本: {string.Join(", ", releases.Select(r => r.Version))}");
        TerminalHelper.WriteLine($"请访问发布说明页面: {JccEndpointsResolver.ReleasesPageUrl}");
        return visible;
    }

    private static void WriteReleaseNotes(ReleaseInfo release) {
        TerminalHelper.WriteLine($"版本 {release.Version}:");
        var lines = release.Notes.Split('\n');
        foreach (var line in lines) {
            var trimmed = line.Trim();
            if (!string.IsNullOrEmpty(trimmed))
                TerminalHelper.WriteLine($"  · {trimmed}");
        }
        TerminalHelper.WriteLine($"  发布于: {release.PublishedAt:yyyy-MM-dd}");
        TerminalHelper.NewLine();
    }
}