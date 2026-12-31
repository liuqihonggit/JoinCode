namespace McpClient;

/// <summary>
/// MCP 长时任务跟随（tasks/* 方法，2025-11-25 协议）— 对齐 Claude Code MCP tasks：
/// 服务器把 tools/call 作为任务返回（result 带 <c>task</c> 对象）时，轮询 <c>tasks/get</c> 直到终态，
/// 再用 <c>tasks/result</c> 取最终工具结果；<c>failed</c> / <c>cancelled</c> / 超时返回错误结果。
/// </summary>
public static class McpTaskFollow {
    /// <summary>任务完成状态值。</summary>
    public const string Completed = "completed";

    /// <summary>任务失败状态值。</summary>
    public const string Failed = "failed";

    /// <summary>任务取消状态值。</summary>
    public const string Cancelled = "cancelled";

    /// <summary>从 tools/call 结果里读任务 id（<c>result.task.taskId</c>）；不是任务结果返回 null。</summary>
    /// <param name="result">JSON-RPC 响应的 result 元素。</param>
    /// <returns>任务 id 或 null。</returns>
    public static string? TryReadTaskId(JsonElement? result) {
        if (result is not { ValueKind: JsonValueKind.Object } root)
            return null;
        if (!root.TryGetProperty("task", out var task) || task.ValueKind != JsonValueKind.Object)
            return null;
        if (!task.TryGetProperty("taskId", out var id) || id.ValueKind != JsonValueKind.String)
            return null;
        var value = id.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    /// <summary>从 tools/call 结果里读轮询间隔（<c>result.task.pollInterval</c> 毫秒）；缺省或非法取 fallback。</summary>
    /// <param name="result">JSON-RPC 响应的 result 元素。</param>
    /// <param name="fallbackMs">缺省轮询间隔（毫秒）。</param>
    /// <returns>轮询间隔（毫秒）。</returns>
    public static int ReadPollIntervalMs(JsonElement? result, int fallbackMs) {
        if (result is not { ValueKind: JsonValueKind.Object } root)
            return fallbackMs;
        if (!root.TryGetProperty("task", out var task) || task.ValueKind != JsonValueKind.Object)
            return fallbackMs;
        if (!task.TryGetProperty("pollInterval", out var interval) || interval.ValueKind != JsonValueKind.Number)
            return fallbackMs;
        if (!interval.TryGetInt32(out var value) || value <= 0)
            return fallbackMs;
        return Math.Min(value, 60000);
    }

    /// <summary>读 tasks/get 结果里的 status 字段（working / input_required / completed / failed / cancelled）。</summary>
    /// <param name="taskResult">tasks/get 的 result 元素。</param>
    /// <returns>状态字符串；无法读取时为空串。</returns>
    public static string ReadStatus(JsonElement? taskResult) {
        if (taskResult is not { ValueKind: JsonValueKind.Object } root)
            return string.Empty;
        if (!root.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.String)
            return string.Empty;
        return status.GetString() ?? string.Empty;
    }

    /// <summary>
    /// 跟随一个 MCP 任务直到终态，返回最终工具结果。
    /// </summary>
    /// <param name="taskId">任务 id。</param>
    /// <param name="pollGapMs">轮询间隔（毫秒）。</param>
    /// <param name="totalCapMs">最长等待（毫秒；≤0 取 10 分钟）。</param>
    /// <param name="sendAsync">发送 tasks/* 请求（方法 + taskId → JSON-RPC 响应）。</param>
    /// <param name="delayAsync">等待间隔（测试可注入假延迟）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>最终工具结果（失败 / 取消 / 超时为错误结果）。</returns>
    public static async Task<ToolResult> FollowAsync(
        string taskId,
        int pollGapMs,
        int totalCapMs,
        Func<McpMethod, string, CancellationToken, Task<JsonRpcResponse>> sendAsync,
        Func<TimeSpan, CancellationToken, Task> delayAsync,
        CancellationToken cancellationToken) {
        var waitMs = totalCapMs > 0 ? totalCapMs : 600000;
        var deadline = DateTime.UtcNow.AddMilliseconds(waitMs);
        var step = TimeSpan.FromMilliseconds(pollGapMs > 0 ? pollGapMs : 1000);

        while (true) {
            var query = await sendAsync(McpMethod.TasksGet, taskId, cancellationToken).ConfigureAwait(false);
            if (query.Error != null)
                return Error($"MCP 任务 {taskId} 查询失败: {query.Error.Message}");

            var status = ReadStatus(query.Result);
            if (status == Completed)
                return await ReadFinalAsync(taskId, sendAsync, cancellationToken).ConfigureAwait(false);
            if (status is Failed or Cancelled)
                return Error($"MCP 任务 {taskId} 未完成: {status}");
            if (DateTime.UtcNow >= deadline)
                return Error($"MCP 任务 {taskId} 超时未完成（最后状态: {(status.Length == 0 ? "unknown" : status)}）");

            await delayAsync(step, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<ToolResult> ReadFinalAsync(
        string taskId,
        Func<McpMethod, string, CancellationToken, Task<JsonRpcResponse>> sendAsync,
        CancellationToken cancellationToken) {
        var final = await sendAsync(McpMethod.TasksResult, taskId, cancellationToken).ConfigureAwait(false);
        if (final.Error != null)
            return Error($"MCP 任务 {taskId} 取结果失败: {final.Error.Message}");
        var result = final.DeserializeResult(McpClientJsonContext.Default.ToolResult);
        return result ?? Error($"Error: MCP 任务 {taskId} 返回空结果");
    }

    private static ToolResult Error(string message) =>
        new() {
            IsError = true,
            Content = [new ToolContent { Type = ToolContentType.Text, Text = message }]
        };
}
