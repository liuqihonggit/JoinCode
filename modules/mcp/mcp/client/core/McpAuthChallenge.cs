namespace McpClient;

/// <summary>
/// MCP 工具调用中的认证挑战 — 对齐 Claude Code 2.1.349：
/// 服务器在 tools/call 结果里以 <c>_meta["mcp/www_authenticate"]</c>（或 isError 文本 "Authentication required"）
/// 要求登录时识别挑战，并给出可操作的登录提示文案；纯函数无 IO。
/// </summary>
public static class McpAuthChallenge {
    /// <summary>结果 _meta 里的认证挑战键。</summary>
    public const string MetaKey = "mcp/www_authenticate";

    /// <summary>从 tools/call 结果里读取认证挑战 — 命中返回挑战文本，否则 null。</summary>
    /// <param name="result">JSON-RPC 响应的 result 元素。</param>
    /// <returns>挑战文本（可能为空串）或 null。</returns>
    public static string? TryRead(JsonElement? result) {
        if (result is not { ValueKind: JsonValueKind.Object } root)
            return null;
        if (root.TryGetProperty("_meta", out var meta) && meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty(MetaKey, out var challenge))
            return ReadChallenge(challenge);
        if (root.TryGetProperty("isError", out var isError) && isError.ValueKind == JsonValueKind.True && LooksLikeAuthText(root))
            return "Authentication required";
        return null;
    }

    /// <summary>生成给模型 / 用户的登录提示文本。</summary>
    /// <param name="serverName">MCP 服务器名称。</param>
    /// <param name="challenge">挑战文本。</param>
    /// <returns>可操作的中文提示。</returns>
    public static string Describe(string? serverName, string challenge) {
        var name = string.IsNullOrWhiteSpace(serverName) ? "MCP 服务器" : serverName.Trim();
        var detail = string.IsNullOrWhiteSpace(challenge) ? "需要登录" : challenge.Trim();
        return $"{name} 在工具调用中要求认证（{detail}）：请先完成登录或补齐凭据（/mcp status 查看连接状态），然后重试。";
    }

    private static string ReadChallenge(JsonElement challenge) {
        if (challenge.ValueKind == JsonValueKind.String)
            return challenge.GetString() ?? string.Empty;
        if (challenge.ValueKind != JsonValueKind.Array)
            return string.Empty;
        var parts = challenge.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString())
            .Where(text => !string.IsNullOrWhiteSpace(text));
        return string.Join("; ", parts);
    }

    private static bool LooksLikeAuthText(JsonElement root) {
        if (!root.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var item in content.EnumerateArray()) {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("text", out var text)
                && text.ValueKind == JsonValueKind.String
                && (text.GetString() ?? string.Empty).Contains("Authentication required", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
