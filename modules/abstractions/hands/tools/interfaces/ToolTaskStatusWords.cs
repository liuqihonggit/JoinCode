namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 托管任务状态与耗时的统一展示口径（ADR 0173）。
/// <para>三个面（<c>shell_background_list</c> / <c>tool_task_list</c> / GUI 运行面板）说的是同一件事，
/// 各写一份的后果已经出现过：同一条任务在面板上是 <c>killed</c>，在工具输出里是 <c>Abandoned</c>，
/// 模型据此判断"这是失败还是被用户停掉"时没有任何依据。词表只在这里定义一次。</para>
/// </summary>
public static class ToolTaskStatusWords {
    /// <summary>
    /// 状态 → 列表/面板词（DSH job 词表 <c>running/completed/failed/killed</c>）。
    /// <para><see cref="ToolTaskStatus.Cancelled"/> 与 <see cref="ToolTaskStatus.Abandoned"/> 都映射为
    /// <c>killed</c>：对读者而言区别只是"谁停的"，对"还会不会有结果"的判断是同一个答案 —— 不会。</para>
    /// </summary>
    /// <param name="status">任务状态。</param>
    /// <returns>小写状态词。</returns>
    public static string Panel(ToolTaskStatus status) => status switch {
        ToolTaskStatus.Running => "running",
        ToolTaskStatus.Completed => "completed",
        ToolTaskStatus.Failed => "failed",
        _ => "killed",
    };

    /// <summary>耗时短格式（<c>850ms</c> / <c>3s</c> / <c>1m30s</c> / <c>3h0m</c>）— 列表与面板 Detail 共用。</summary>
    /// <param name="elapsed">已运行时长。</param>
    /// <returns>短格式文本。</returns>
    public static string Elapsed(TimeSpan elapsed) =>
        elapsed.TotalSeconds < 1
            ? $"{elapsed.Milliseconds}ms"
            : elapsed.TotalSeconds < 60
                ? $"{elapsed.TotalSeconds:F0}s"
                : elapsed.TotalMinutes < 60
                    ? $"{(int)elapsed.TotalMinutes}m{elapsed.Seconds}s"
                    // 小时级必须折成小时：睡眠常以小时计，"180m0s" 让用户自己换算，正好违背了
                    // 这行文字存在的目的（让人一眼看懂"这段时间没算进预算"）
                    : $"{(int)elapsed.TotalHours}h{elapsed.Minutes}m";
}
