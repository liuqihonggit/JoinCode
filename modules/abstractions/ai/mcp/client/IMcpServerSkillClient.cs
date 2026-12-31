namespace JoinCode.Abstractions.Mcp.Client;

/// <summary>MCP 服务器技能条目（Skills over MCP 扩展，SEP-2640）— skills/list 返回的技能名、描述、入口 URI 与文件清单。</summary>
/// <param name="Name">技能名（服务器内唯一）。</param>
/// <param name="Description">一句话描述（模型据此判断何时加载）。</param>
/// <param name="Locator">技能入口 URI（skill://&lt;name&gt;/SKILL.md）。</param>
/// <param name="Files">技能文件清单（含字节数与 sha256 摘要）。</param>
public sealed record McpServerSkillInfo(
    string Name,
    string Description,
    string Locator,
    IReadOnlyList<McpServerSkillFile> Files);

/// <summary>MCP 服务器技能文件 — 技能目录内相对文件、字节数与 sha256 摘要。</summary>
/// <param name="RelativeFile">技能目录内相对文件（如 SKILL.md）。</param>
/// <param name="ByteExtent">文件字节数；0 表示清单未声明。</param>
/// <param name="Fingerprint">sha256 摘要（可带 sha256: 前缀）。</param>
public sealed record McpServerSkillFile(
    string RelativeFile,
    long ByteExtent,
    string Fingerprint);

/// <summary>MCP 服务器技能客户端能力 — 服务器通过 skills/list 发布技能，客户端读取 skill://…/SKILL.md 并校验摘要后转成技能定义。</summary>
public interface IMcpServerSkillClient {
    /// <summary>列出服务器发布的技能（skills/list）；服务器未实现该扩展时返回失败。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>技能条目列表操作结果。</returns>
    Task<OperationResult<IReadOnlyList<McpServerSkillInfo>>> ListServerSkillsAsync(CancellationToken cancellationToken = default);

    /// <summary>读取服务器技能 SKILL.md、校验摘要并转成技能定义，名称限定为 server:skill。</summary>
    /// <param name="serverName">MCP 服务器名称（命名空间前缀）。</param>
    /// <param name="info">skills/list 返回的技能条目。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>技能定义操作结果；校验失败时给出原因。</returns>
    Task<OperationResult<SkillDefinition?>> LoadServerSkillAsync(string serverName, McpServerSkillInfo info, CancellationToken cancellationToken = default);
}
