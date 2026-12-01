
namespace Core.Prompts.Sections;

/// <summary>
/// MCP服务器部分 - 关于连接的MCP服务器
/// </summary>
[PromptSection(Name = "mcp_server", IsDynamic = true)]
public static class McpServerSection {
    /// <summary>
    /// 获取 MCP 服务器部分的提示词内容。当无已连接服务器时返回 null
    /// （正文见 resources/prompts/sections/tools/mcp_server.yml）。
    /// </summary>
    /// <returns>MCP 服务器说明文本；若无已连接服务器则返回 null。</returns>
    public static string? GetContent() {
        var servers = PromptConfigSnapshot.Current.McpServers.ToList();

        if (servers.Count == 0) {
            return null;
        }

        var result = new System.Text.StringBuilder();
        result.AppendLine(SectionResources.Block("mcp_server", "title"));
        result.AppendLine();
        result.AppendLine(SectionResources.Block("mcp_server", "source_note"));
        result.AppendLine();

        foreach (var server in servers) {
            result.AppendLine(SectionResources.RenderBlock("mcp_server", "server_name", ("server", server)));
            result.AppendLine(SectionResources.RenderBlock("mcp_server", "server_note", ("server", server)));
            result.AppendLine();
        }

        return result.ToString().TrimEnd();
    }

    /// <summary>
    /// 创建 MCP 服务器 Section 实例（动态内容，每次重新生成）。
    /// </summary>
    /// <returns>MCP 服务器 Section 实例。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Dynamic("mcp_servers", GetContent);
}
