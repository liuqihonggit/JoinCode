namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 后台事件提示文本 — 生产点（引擎泵 / 宿主会话 / 工具通知）共用同一份措辞，
/// 避免同一种事件在不同通道里对主代理说两套话（ADR 0172）
/// </summary>
public static class BackgroundEventTexts {
    /// <summary>
    /// 睡眠/挂起缺口的人读时长（<c>3小时12分钟</c> / <c>42分钟</c> / <c>30秒</c>）— 旁白与摘要共用（ADR 0177）
    /// </summary>
    /// <param name="gap">检测到的时间缺口</param>
    /// <returns>中文时长文本</returns>
    public static string SleepGap(TimeSpan gap) {
        var totalMinutes = (int)gap.TotalMinutes;
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        if (hours > 0)
            return $"{hours}小时{minutes}分钟";
        if (minutes > 0)
            return $"{minutes}分钟";
        return $"{(int)gap.TotalSeconds}秒";
    }

    /// <summary>
    /// 检测到睡眠/挂起后对用户的旁白（ADR 0177 需求⑤）
    /// <para>
    /// 必须由 TUI 与 GUI 共用同一份措辞：用户看到"任务已运行 3 小时"时的疑问是同一个，
    /// 两个界面给两套说法只会让人更不敢信。
    /// </para>
    /// </summary>
    /// <param name="gap">被剔除的时间缺口</param>
    /// <returns>旁白文本</returns>
    public static string SuspendedNotice(TimeSpan gap) =>
        $"检测到系统睡眠/挂起 {SleepGap(gap)}：这段时间已从后台任务活跃计时中剔除，正在运行的任务不会因睡眠被判超时。";

    /// <summary>
    /// 用户在前台手动关闭了后台任务 — 主代理必须据此更新计划，而不是继续等一个不会出结果的任务
    /// </summary>
    /// <param name="kind">任务类别（fork / teammate / subagent / shell）</param>
    /// <param name="taskId">任务标识</param>
    /// <returns>注入文本</returns>
    public static string UserCancelled(string kind, TaskId taskId) =>
        $"""
        <background-cancelled by="user" kind="{kind}" task_id="{taskId}">
        用户已在前台手动关闭该后台任务，它不会再产生结果。
        请更新计划：不要继续等它，也不要假设它已完成；需要结果就重新发起。
        </background-cancelled>
        """;

    /// <summary>
    /// 子代理越过提示阈值仍无人决策 — 只说"还在跑"，并把继续/暂停/终止三条路交给主代理（ADR 0172）
    /// <para>
    /// 措辞里必须写"仍在运行"：说成"已终止"会诱导主代理重跑，
    /// 而子代理已做的调研/改动重跑等于清零。
    /// </para>
    /// </summary>
    /// <param name="agentId">子代理 ID</param>
    /// <param name="description">任务描述</param>
    /// <param name="elapsed">已运行时长</param>
    /// <returns>注入文本</returns>
    public static string SubAgentExpired(AgentId agentId, string description, TimeSpan elapsed) =>
        $"""
        <subagent-expired agent_id="{agentId}">
        子代理 "{description}" 已运行 {Duration(elapsed)}，越过提示阈值但**仍在运行**。
        执行层不会自动终止它，决定权在你：继续等（什么都不用做）/ 暂停（subagent_control action="pause" id="{agentId}"）/ 终止（subagent_control action="stop" id="{agentId}"）。
        </subagent-expired>
        """;

    /// <summary>
    /// 后台工具任务完成 — 必须显式标注"这是此前那次调用的最终结果"，否则模型会当成新事件重复发起（ADR 0173 P5b）。
    /// <para>措辞里的 task_id 是唯一锚点：模型手里那条 Pending 结果与这条回灌靠它对齐。</para>
    /// </summary>
    /// <param name="toolName">工具名。</param>
    /// <param name="taskId">托管句柄。</param>
    /// <param name="elapsed">从启动到结束的时长。</param>
    /// <param name="resultText">最终结果文本（可为空）。</param>
    /// <param name="isError">是否失败。</param>
    /// <param name="agentId">发起这次调用的子代理 ID（主代理发起时为 null）—— 结果入队后由父会话消费时，
    /// 没有这一项父会话就无从判断"这是谁的调用"。</param>
    /// <param name="subject">等待对象主题（DSG058）—— 结果回来时若只有 task_id，多路等待的结论会被对调。</param>
    /// <param name="attempts">实际尝试次数（含首次；托管瞬态重试或看门狗重启都会递增，&gt;1 时标注 attempts/retried）。</param>
    /// <returns>注入文本。</returns>
    public static string ToolTaskCompleted(
        string toolName, TaskId taskId, TimeSpan elapsed, string? resultText, bool isError,
        AgentId? agentId = null, string? subject = null, int attempts = 1) {
        var retried = attempts > 1;
        var retryAttributes = retried ? $" attempts=\"{attempts}\" retried=\"true\"" : string.Empty;
        var retryNote = retried ? $"，已自动重试 {attempts - 1} 次后得到" : string.Empty;
        return $"""
        <tool-task-completed task_id="{taskId}" tool="{toolName}" is_error="{isError.ToString().ToLowerInvariant()}"{retryAttributes}{(string.IsNullOrWhiteSpace(agentId?.Value) ? string.Empty : $" agent_id=\"{agentId}\"")}{(string.IsNullOrWhiteSpace(subject) ? string.Empty : $" subject=\"{EscapeAttribute(subject)}\"")}>
        这是此前 task_id={taskId} 的那次调用的最终结果{(string.IsNullOrWhiteSpace(subject) ? string.Empty : $"（目标：{subject}）")}{retryNote}（用时 {Duration(elapsed)}），**不是新一次调用**，不要重复发起。
        <result>
        {(string.IsNullOrWhiteSpace(resultText) ? "(无文本输出)" : resultText)}
        </result>
        </tool-task-completed>
        """;
    }

    /// <summary>XML 属性最小转义 — 主题来自命令/参数，不能让它把通知结构截断。</summary>
    /// <param name="value">原始文本。</param>
    /// <returns>可安全放进双引号属性的文本。</returns>
    private static string EscapeAttribute(string value) =>
        value.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);

    /// <summary>
    /// 面板里"睡眠"只有到这个量级才值得单独说（ADR 0177）
    /// <para>一个监控 tick（5s）以内的差值只是"墙钟比活跃多走了一点点"的噪声，不是睡眠。
    /// 低于它就不提，否则每条任务都挂着"睡眠 2 秒"，反而让人不信这行字。</para>
    /// </summary>
    public static readonly TimeSpan SleepDisplayThreshold = FeatureFlagCatalog.GetTimeSpan("BackgroundEventTexts.SleepDisplayThresholdMs");

    /// <summary>
    /// 后台任务耗时说明 — 面板/列表/工具输出共用同一句话（ADR 0177）
    /// <para>"已运行 3 小时"和"已运行 10m0s（其中睡眠/挂起 2h50m 未计入）"说的是同一件事，
    /// 但只有后者能解释"为什么它没被超时杀掉"。用户看到的必须是后者。</para>
    /// </summary>
    /// <param name="active">活跃运行时长（不含睡眠）</param>
    /// <param name="suspended">其中睡眠/挂起时长（低于 <see cref="SleepDisplayThreshold"/> 不展示）</param>
    /// <returns>如 <c>已运行 10m0s（其中睡眠/挂起 3h0m 未计入）</c></returns>
    public static string TaskRuntime(TimeSpan active, TimeSpan suspended) =>
        suspended >= SleepDisplayThreshold
            ? $"已运行 {Duration(active)}（其中睡眠/挂起 {Duration(suspended)} 未计入）"
            : $"已运行 {Duration(active)}";

    /// <summary>时长格式化 — 提示文本、工具状态词表与面板 Detail 共用同一口径（秒/分秒/时分）</summary>
    /// <param name="duration">时长</param>
    /// <returns>如 <c>850ms</c> / <c>3s</c> / <c>15m30s</c> / <c>3h0m</c></returns>
    public static string Duration(TimeSpan duration) =>
        duration.TotalSeconds < 1
            ? $"{duration.Milliseconds}ms"
            : duration.TotalHours >= 1
                ? $"{(int)duration.TotalHours}h{duration.Minutes}m"
                : duration.TotalMinutes >= 1
                    ? $"{(int)duration.TotalMinutes}m{duration.Seconds}s"
                    : $"{duration.Seconds}s";
}
