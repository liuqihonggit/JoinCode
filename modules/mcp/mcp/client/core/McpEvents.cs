namespace McpClient;

/// <summary>MCP 事件（MCP Events 扩展，SEP-3415）— events/list 结果解析；纯函数无 IO。</summary>
public static class McpEvents {
    /// <summary>解析 events/list 结果里的 events 数组（name / description）。</summary>
    /// <param name="result">JSON-RPC 响应的 result 元素。</param>
    /// <returns>事件条目列表；无 events 数组或格式不符时为空。</returns>
    public static IReadOnlyList<McpEventInfo> ParseList(JsonElement? result) {
        var events = new List<McpEventInfo>();
        if (result is not { ValueKind: JsonValueKind.Object } root)
            return events;
        if (!root.TryGetProperty("events", out var array) || array.ValueKind != JsonValueKind.Array)
            return events;
        foreach (var item in array.EnumerateArray()) {
            if (item.ValueKind != JsonValueKind.Object)
                continue;
            var name = item.TryGetProperty("name", out var nameElement) && nameElement.ValueKind == JsonValueKind.String
                ? nameElement.GetString()?.Trim()
                : null;
            if (string.IsNullOrWhiteSpace(name))
                continue;
            var description = item.TryGetProperty("description", out var descriptionElement) && descriptionElement.ValueKind == JsonValueKind.String
                ? descriptionElement.GetString()?.Trim() ?? string.Empty
                : string.Empty;
            events.Add(new McpEventInfo(name, description));
        }
        return events;
    }
}
