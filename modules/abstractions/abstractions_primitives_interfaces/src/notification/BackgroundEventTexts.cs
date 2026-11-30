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
}
