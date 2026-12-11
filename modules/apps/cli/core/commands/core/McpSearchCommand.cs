namespace JoinCode.CliCommands;

/// <summary>
/// mcp_search 元命令 — 搜索 MCP 工具。
/// <para>统一 handler 签名: Task&lt;int?&gt; ExecuteAsync(string[] args, CancellationToken ct)。</para>
/// </summary>
internal static class McpSearchCommand {
    /// <summary>
    /// 执行 mcp_search — &lt;query&gt; [--json]。
    /// </summary>

    public static async Task<int?> ExecuteAsync(string[] args, CancellationToken ct) {
        var unknownError = FlatSubCommandRouter.DetectUnknownOptions(args, CliArgCliOptionConstants.AllOptionNames);
        if (unknownError is not null)
            return FlatSubCommandRouter.WriteUsageError(args, unknownError);
        var query = FlatSubCommandRouter.GetPositional(args, 0);
        if (string.IsNullOrEmpty(query))
            return FlatSubCommandRouter.WriteUsageError(args,
                "用法: jcc mcp_search <query> [--format text]（默认输出 JSON）；示例: jcc mcp_search git；列出全部工具: jcc mcp_list");
        var json = FlatSubCommandRouter.ShouldOutputJson(args);
        return await McpCliCommand.ExecuteSearchAsync(query, json, ct).ConfigureAwait(false);
    }
}