namespace Core.Utils;

/// <summary>
/// 任务等待辅助 — 封装 DisposeAsync 中 await 后台任务带超时的模式,消除重复 try-catch。
/// </summary>
internal static class TaskAwaitHelper {
    /// <summary>
    /// 等待任务完成,超时或取消时静默返回(不抛异常)。
    /// </summary>
    public static async ValueTask AwaitWithTimeout(Task? task, TimeSpan timeout) {
        if (task is null) return;
        try { await task.WaitAsync(timeout).ConfigureAwait(false); } catch (TimeoutException) { TransportDiagnostics.Log("TASK-AWAIT", () => $"等待任务超时 {timeout.TotalSeconds:F1}s,放弃等待"); } catch (OperationCanceledException) { }
    }
}
