namespace McpClient;

public abstract partial class McpClientBase {
    /// <summary>列出服务器发布的技能（Skills over MCP 扩展 skills/list）；服务器未实现时返回失败。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>技能条目列表操作结果。</returns>
    public async Task<OperationResult<IReadOnlyList<McpServerSkillInfo>>> ListServerSkillsAsync(CancellationToken cancellationToken = default) {
        EnsureConnected();
        var request = new JsonRpcRequest {
            Id = GetNextRequestId(),
            Method = McpMethod.SkillsList.ToValue()
        };

        try {
            var response = await SendRequestWithRetryAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.Error != null)
                return OperationResult<IReadOnlyList<McpServerSkillInfo>>.Fail(response.Error.Message);
            return OperationResult<IReadOnlyList<McpServerSkillInfo>>.Ok(McpServerSkills.ParseList(response.Result));
        } catch (Exception ex) {
            _logger?.LogError(ex, "列出 MCP 服务器技能失败");
            return OperationResult<IReadOnlyList<McpServerSkillInfo>>.Fail(ex.Message);
        }
    }

    /// <summary>读取服务器技能 SKILL.md（resources/read）、校验摘要并转成技能定义，名称限定为 server:skill。</summary>
    /// <param name="serverName">MCP 服务器名称（命名空间前缀）。</param>
    /// <param name="info">skills/list 返回的技能条目。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>技能定义操作结果；校验失败时给出原因。</returns>
    public async Task<OperationResult<SkillDefinition?>> LoadServerSkillAsync(
        string serverName,
        McpServerSkillInfo info,
        CancellationToken cancellationToken = default) {
        if (info is null || string.IsNullOrWhiteSpace(info.Locator))
            return OperationResult<SkillDefinition?>.Fail("技能缺少 skill:// 入口 URI");

        var content = await ReadResourceAsync(info.Locator, cancellationToken).ConfigureAwait(false);
        if (!content.Success)
            return OperationResult<SkillDefinition?>.Fail(content.ErrorMessage ?? "读取 SKILL.md 失败");

        var text = content.GetData()?.Text;
        if (string.IsNullOrWhiteSpace(text))
            return OperationResult<SkillDefinition?>.Fail("SKILL.md 不是文本资源");

        var definition = McpServerSkills.BuildDefinition(serverName, info, text, out var error);
        return definition is null
            ? OperationResult<SkillDefinition?>.Fail(error)
            : OperationResult<SkillDefinition?>.Ok(definition);
    }
}
