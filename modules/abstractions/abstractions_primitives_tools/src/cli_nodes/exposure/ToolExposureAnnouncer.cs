namespace JoinCode.Abstractions.Tools;

/// <summary>一条待追加的条件工具公告（ADR 0266）— 门控已打开的工具 + 触发锚点 + 有效期。</summary>
/// <param name="ToolId">工具 id。</param>
/// <param name="GroupId">所属 CLI 组 id（渲染 <c>jcc tool call &lt;组&gt; &lt;id&gt;</c> 用；空串表示无组）。</param>
/// <param name="Summary">一句话用途（来自 <c>tool_exposure.yaml</c> 的 <c>summary</c>）。</param>
/// <param name="Params">参数表（来自 <c>tool_exposure.yaml</c> 的 <c>params</c>，追加公告内联展示）。</param>
/// <param name="Gate">生效门控组合。</param>
/// <param name="WindowSeconds">生效窗口秒数。</param>
/// <param name="WindowActive">是否按时间窗口计价（含 <see cref="ToolExposureGate.WithinTimeWindow"/> 且时间窗口子开关打开）。</param>
/// <param name="Anchor">触发锚点（去重令牌与有效期起点）。</param>
/// <param name="ExpiresAt">到期时刻（UTC）；<see cref="WindowActive"/> 为 false 时为 null。</param>
public sealed record ToolExposureAnnouncement(
    string ToolId,
    string GroupId,
    string Summary,
    string Params,
    ToolExposureGate Gate,
    int WindowSeconds,
    bool WindowActive,
    DateTimeOffset Anchor,
    DateTimeOffset? ExpiresAt);

/// <summary>
/// 追加式工具暴露公告（ADR 0266）— 门控工具进「聊天记录」的唯一实现，绝不改 tools 字段。
/// <para>
/// 工作方式：<see cref="Poll(ToolExposureSignal)"/> 求值门控得到当前打开的工具 → 调用方按 <see cref="MarkerToken(ToolExposureAnnouncement)"/>
/// 在聊天记录里去重（同一触发器锚点只公告一次）→ <see cref="Render"/> 生成一条 user 消息追加进聊天记录。
/// 追加即持久化，前缀缓存保持「旧前缀不动 + 尾部追加」；门控关闭/窗口过期只是不再追加，不撤回历史。
/// </para>
/// </summary>
public static class ToolExposureAnnouncer {
    /// <summary>公告消息开头标记（持久化层不得把它当临时投影丢弃）。</summary>
    public const string OpenTag = "<tool-exposure>";

    /// <summary>公告消息结束标记。</summary>
    public const string CloseTag = "</tool-exposure>";

    private static readonly Lazy<IReadOnlyDictionary<string, string>> s_groupOfTool = new(BuildGroupIndex);

    /// <summary>按进程开关与实时信号求值（默认入口）。</summary>
    /// <param name="signal">运行期信号快照。</param>
    /// <returns>当前门控打开的条件工具公告（可能为空）。</returns>
    public static IReadOnlyList<ToolExposureAnnouncement> Poll(ToolExposureSignal signal) =>
        Poll(ToolExposureManifest.LoadDefault(), signal,
            gateEnabled: FeatureFlagCatalog.GetBool(JccFeatureFlag.ToolExposureGate),
            gateOnError: FeatureFlagCatalog.GetBool(JccFeatureFlag.ToolExposureGateOnError),
            gateTimeWindow: FeatureFlagCatalog.GetBool(JccFeatureFlag.ToolExposureGateTimeWindow),
            defaultWindowSeconds: FeatureFlagCatalog.GetInt("ToolExposure.GateWindowSeconds"));

    /// <summary>按显式开关求值（测试/探针可注入）。</summary>
    /// <param name="manifest">暴露登记表。</param>
    /// <param name="signal">运行期信号快照。</param>
    /// <param name="gateEnabled">门控总开关；关闭时永不公告（回退静态暴露）。</param>
    /// <param name="gateOnError">报错条件子开关。</param>
    /// <param name="gateTimeWindow">时间窗口条件子开关。</param>
    /// <param name="defaultWindowSeconds">默认窗口秒数；null 时读参数 <c>ToolExposure.GateWindowSeconds</c>。</param>
    /// <returns>当前门控打开的条件工具公告（按 manifest 声明顺序）。</returns>
    public static IReadOnlyList<ToolExposureAnnouncement> Poll(
        ToolExposureManifest manifest,
        ToolExposureSignal signal,
        bool gateEnabled = true,
        bool gateOnError = true,
        bool gateTimeWindow = true,
        int? defaultWindowSeconds = null) {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(signal);
        if (!gateEnabled)
            return [];

        var defaultSeconds = defaultWindowSeconds ?? FeatureFlagCatalog.GetInt("ToolExposure.GateWindowSeconds");
        var groups = s_groupOfTool.Value;
        var result = new List<ToolExposureAnnouncement>();
        foreach (var spec in manifest.Tools.Values) {
            if (spec.Delivery != ToolExposureDelivery.HistoryAppend)
                continue;
            var item = BuildIfOpen(spec, signal, gateOnError, gateTimeWindow, defaultSeconds,
                groups.GetValueOrDefault(spec.Id, string.Empty));
            if (item is not null) result.Add(item);
        }
        foreach (var spec in manifest.DynamicTools) {
            var item = BuildIfOpen(spec, signal, gateOnError, gateTimeWindow, defaultSeconds, groupId: string.Empty);
            if (item is not null) result.Add(item);
        }
        return result;
    }

    private static ToolExposureAnnouncement? BuildIfOpen(
        ToolExposureSpec spec,
        ToolExposureSignal signal,
        bool gateOnError,
        bool gateTimeWindow,
        int defaultSeconds,
        string groupId) {
        if (!ToolExposureGateEvaluator.Evaluate(spec, signal, gateOnError, gateTimeWindow, defaultSeconds))
            return null;

        var windowSeconds = ToolExposureGateEvaluator.ResolveWindowSeconds(spec, defaultSeconds);
        var windowActive = (spec.Gate & ToolExposureGate.WithinTimeWindow) != 0 && gateTimeWindow;
        var anchor = ToolExposureGateEvaluator.ResolveAnchor(spec.Gate, signal);
        return new ToolExposureAnnouncement(
            spec.Id,
            groupId,
            spec.Summary ?? string.Empty,
            spec.Params ?? string.Empty,
            spec.Gate,
            windowSeconds,
            windowActive,
            anchor,
            windowActive ? anchor.AddSeconds(windowSeconds) : null);
    }

    /// <summary>公告去重令牌 — 同一工具同一触发锚点只公告一次（聊天记录里已含该令牌则跳过）。</summary>
    /// <param name="announcement">待公告条目。</param>
    /// <returns>令牌文本。</returns>
    public static string MarkerToken(ToolExposureAnnouncement announcement) {
        ArgumentNullException.ThrowIfNull(announcement);
        return MarkerToken(announcement.ToolId, announcement.Anchor);
    }

    /// <summary>公告去重令牌 — <c>jcc-tool-exposure:&lt;toolId&gt;:&lt;anchorTicks&gt;</c>。</summary>
    /// <param name="toolId">工具 id。</param>
    /// <param name="anchor">触发锚点（UTC）。</param>
    /// <returns>令牌文本。</returns>
    public static string MarkerToken(string toolId, DateTimeOffset anchor) =>
        $"jcc-tool-exposure:{toolId}:{anchor.UtcTicks}";

    /// <summary>渲染一条待追加的聊天记录公告消息（user 角色正文）。</summary>
    /// <param name="announcements">待公告条目（非空）。</param>
    /// <returns>公告正文，首尾带 <see cref="OpenTag"/> / <see cref="CloseTag"/>。</returns>
    public static string Render(IReadOnlyList<ToolExposureAnnouncement> announcements) {
        ArgumentNullException.ThrowIfNull(announcements);
        if (announcements.Count == 0)
            return string.Empty;

        var sb = new StringBuilder(768);
        sb.AppendLine(OpenTag);
        sb.AppendLine("以下条件工具当前可用：它们不在原生 tools 字段中，请用 bash 执行 jcc tool call 调用（参数不确定时在末尾加 --help）。");
        foreach (var item in announcements) {
            var groupPart = string.IsNullOrEmpty(item.GroupId) ? string.Empty : $"（{item.GroupId} 组）";
            sb.Append("- ").Append(item.ToolId).Append(groupPart).Append('：').AppendLine(item.Summary);
            var command = string.IsNullOrEmpty(item.GroupId)
                ? $"jcc tool call {item.ToolId}"
                : $"jcc tool call {item.GroupId} {item.ToolId}";
            if (!string.IsNullOrWhiteSpace(item.Params))
                sb.Append("  参数: ").AppendLine(item.Params);
            sb.Append("  调用: ").Append(command).Append(" --<参数> <值>").AppendLine();
            sb.Append("  触发: ").Append(DescribeGate(item.Gate)).Append("；").AppendLine(DescribeValidity(item));
            sb.Append("  <!-- ").Append(MarkerToken(item)).AppendLine(" -->");
        }
        sb.Append(CloseTag);
        return sb.ToString();
    }

    private static string DescribeGate(ToolExposureGate gate) {
        var parts = new List<string>(3);
        if ((gate & ToolExposureGate.OnError) != 0) parts.Add("报错触发");
        if ((gate & ToolExposureGate.OnContextMapPointer) != 0) parts.Add("上下文地图指针注入");
        if ((gate & ToolExposureGate.OnAiSlashEnabled) != 0) parts.Add("AI 斜杠入口开启");
        return parts.Count == 0 ? "条件触发" : string.Join(" + ", parts);
    }

    private static string DescribeValidity(ToolExposureAnnouncement item) {
        if ((item.Gate & ToolExposureGate.WithinTimeWindow) == 0)
            return "不设时间窗口";
        return item.WindowActive && item.ExpiresAt is { } expiresAt
            ? $"有效期至 {expiresAt.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}（{item.WindowSeconds} 秒窗口，过期后不再公告）"
            : "时间窗口子开关关闭：不设有效期";
    }

    private static IReadOnlyDictionary<string, string> BuildGroupIndex() {
        var index = CliGroupIndex.LoadDefault();
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in index.Groups) {
            foreach (var id in group.ToolIds)
                map[id] = group.Id;
        }
        return map;
    }
}