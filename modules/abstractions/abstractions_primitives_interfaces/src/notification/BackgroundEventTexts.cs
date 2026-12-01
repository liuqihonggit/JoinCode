namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 后台事件提示文本 — 生产点（引擎泵 / 宿主会话 / 工具通知）共用同一份措辞，
/// 避免同一种事件在不同通道里对主代理说两套话（ADR 0172）
/// </summary>
public static class BackgroundEventTexts {
    /// <summary>
    /// 用户在前台手动关闭了后台任务 — 主代理必须据此更新计划，而不是继续等一个不会出结果的任务
    /// </summary>
    /// <param name="kind">任务类别（fork / teammate / subagent / shell）</param>
    /// <param name="taskId">任务标识</param>
    /// <returns>注入文本</returns>
    public static string UserCancelled(string kind, string taskId) =>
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
    public static string SubAgentExpired(string agentId, string description, TimeSpan elapsed) =>
        $"""
        <subagent-expired agent_id="{agentId}">
        子代理 "{description}" 已运行 {FormatDuration(elapsed)}，越过提示阈值但**仍在运行**。
        执行层不会自动终止它，决定权在你：继续等（什么都不用做）/ 暂停（subagent_control action="pause" id="{agentId}"）/ 终止（subagent_control action="stop" id="{agentId}"）。
        </subagent-expired>
        """;

    /// <summary>时长格式化 — 与工具到期提示保持同一口径（分秒）</summary>
    /// <param name="duration">时长</param>
    /// <returns>如 <c>15m30s</c></returns>
    private static string FormatDuration(TimeSpan duration) =>
        duration.TotalHours >= 1
            ? $"{(int)duration.TotalHours}h{duration.Minutes}m"
            : duration.TotalMinutes >= 1
                ? $"{(int)duration.TotalMinutes}m{duration.Seconds}s"
                : $"{duration.Seconds}s";
}
