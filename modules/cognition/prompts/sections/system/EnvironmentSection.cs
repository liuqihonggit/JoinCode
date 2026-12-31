namespace Core.Prompts.Sections;

/// <summary>
/// 环境信息部分 - 动态获取当前开发环境信息
/// </summary>
[PromptSection(Name = "environment", IsDynamic = true)]
public static class EnvironmentSection {
    /// <summary>
    /// 获取环境信息部分的内容。
    /// </summary>
    /// <returns>环境信息文本；文件系统不可用时返回 <c>null</c>。</returns>
    public static string? GetContent() {
        var config = PromptConfigSnapshot.Current;
        var fs = config.FileSystem;
        if (fs is null) return null;

        var additionalInfo = config.AdditionalEnvInfo;
        var now = config.Clock?.GetLocalNow() ?? DateTime.Now;

        // 使用 EnvironmentSnapshot 统一采集环境信息（消除重复）
        var snapshot = EnvironmentSnapshot.CaptureQuick(fs);

        var items = new List<string> {
            BuildDateLine(config.Clock, now),
            SectionResources.RenderBlock("environment", "cwd_line", ("cwd", snapshot.WorkingDirectory ?? string.Empty)),
            SectionResources.RenderBlock("environment", "git_line", ("is_git", snapshot.IsGitRepo ? "是" : "否")),
            SectionResources.RenderBlock("environment", "platform_line", ("platform", snapshot.OsDescription ?? string.Empty)),
        };

        if (snapshot.ConsoleEncoding is not null) {
            var isUtf8 = snapshot.ConsoleEncoding.Equals("utf-8", StringComparison.OrdinalIgnoreCase);
            items.Add(isUtf8
                ? SectionResources.RenderBlock("environment", "encoding_line", ("encoding", snapshot.ConsoleEncoding))
                : SectionResources.RenderBlock("environment", "encoding_warning_line", ("encoding", snapshot.ConsoleEncoding)));
        }

        var devTools = DetectDevTools();
        if (devTools.Count > 0) {
            items.Add(SectionResources.RenderBlock("environment", "tools_line", ("tools", string.Join(", ", devTools))));
        }

        if (!string.IsNullOrWhiteSpace(additionalInfo)) {
            items.Add(XmlTag.Wrap("additional_info", additionalInfo));
        }

        var result = new System.Text.StringBuilder();
        result.AppendLine(SectionResources.Block("environment", "title"));
        result.AppendLine(SectionResources.Block("environment", "intro"));
        result.AppendLine(SectionResources.Block("environment", "open_tag"));
        foreach (var item in items) {
            result.AppendLine($" - {item}");
        }
        result.AppendLine(SectionResources.Block("environment", "close_tag"));

        return result.ToString().TrimEnd();
    }

    /// <summary>
    /// 创建环境信息提示词部分。
    /// </summary>
    /// <returns>动态系统提示词部分。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Dynamic("environment", GetContent);

    /// <summary>
    /// 渲染日期行 — UTC 日历日为唯一写入口径，本地日期按同一时钟的偏移双标注（ADR 0268）。
    /// </summary>
    private static string BuildDateLine(IClockService? clock, DateTime localNow) {
        if (!JccFeatureFlags.UtcDateLineDualEnabled) {
            return SectionResources.RenderBlock("environment", "date_line", ("date", localNow.ToString("yyyy-MM-dd")));
        }

        var utcNow = clock?.GetUtcNow() ?? DateTime.UtcNow;
        var offset = localNow - utcNow;
        return SectionResources.RenderBlock(
            "environment",
            "date_line_utc",
            ("date_utc", utcNow.ToString("yyyy-MM-dd")),
            ("date_local", localNow.ToString("yyyy-MM-dd")),
            ("utc_offset", FormatUtcOffset(offset)));
    }

    /// <summary>
    /// 格式化 UTC 偏移 — 按分钟四舍五入，避免两次时钟读取的微秒差把整点偏移显示成 07:59。
    /// </summary>
    private static string FormatUtcOffset(TimeSpan offset) {
        var totalMinutes = (int)Math.Round(offset.TotalMinutes);
        var sign = totalMinutes < 0 ? '-' : '+';
        var absMinutes = Math.Abs(totalMinutes);
        return $"UTC{sign}{absMinutes / 60:D2}:{absMinutes % 60:D2}";
    }

    /// <summary>
    /// 探测开发工具版本 — 复用第 0 轮环境预检的唯一注册表（EnvironmentRoundZeroProbe）与进程内缓存，
    /// 避免系统提示词与第 0 轮感知卡各起一遍版本进程或版本口径不一致。
    /// </summary>
    private static List<string> DetectDevTools() {
        var timeoutMs = Infrastructure.Diagnostics.RuntimeEventRules.Default.RoundZero.ToolTimeoutMs;
        var facts = Infrastructure.Diagnostics.EnvironmentRoundZeroProbe.Default.ProbeToolsSync(
            Infrastructure.Diagnostics.EnvironmentRoundZeroProbe.DevToolList, timeoutMs);
        var tools = new List<string>();
        string? pythonVersion = null;
        foreach (var fact in facts) {
            if (!fact.Present) continue;
            if (fact.Name == "powershell" && !RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) continue;
            if (fact.Name == "python") pythonVersion = fact.Version;
            // python3 与 python 同版本时不重复列出，节省首轮提示词 token
            if (fact.Name == "python3" && string.Equals(pythonVersion, fact.Version, StringComparison.Ordinal)) continue;
            tools.Add(Infrastructure.Diagnostics.EnvironmentRoundZeroProbe.FormatDisplayLine(fact));
        }
        return tools;
    }
}