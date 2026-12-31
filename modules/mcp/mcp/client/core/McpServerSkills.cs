namespace McpClient;

/// <summary>
/// MCP 服务器技能（Skills over MCP，SEP-2640）— 解析 skills/list 结果、server:skill 命名、
/// SKILL.md 大小与 sha256 摘要校验、转成技能定义；纯函数，无 IO。
/// </summary>
public static class McpServerSkills {
    /// <summary>技能入口文件名 — 技能目录内的 SKILL.md。</summary>
    public const string SkillMarkdownFile = "SKILL.md";

    /// <summary>解析 skills/list 结果里的技能条目（name/description 可来自条目或 frontmatter，files 带 path/size/sha256）。</summary>
    /// <param name="result">JSON-RPC 响应的 result 元素。</param>
    /// <returns>技能条目列表；无 skills 数组或格式不符时为空。</returns>
    public static IReadOnlyList<McpServerSkillInfo> ParseList(JsonElement? result) {
        var skills = new List<McpServerSkillInfo>();
        if (result is not { ValueKind: JsonValueKind.Object } root)
            return skills;
        if (!root.TryGetProperty("skills", out var array) || array.ValueKind != JsonValueKind.Array)
            return skills;
        foreach (var item in array.EnumerateArray()) {
            var info = ParseEntry(item);
            if (info is not null)
                skills.Add(info);
        }
        return skills;
    }

    /// <summary>服务器技能在 / 菜单与 /skills 里的限定名 — server:skill。</summary>
    /// <param name="serverName">MCP 服务器名称。</param>
    /// <param name="skillName">服务器内技能名。</param>
    /// <returns>限定名。</returns>
    public static string Qualify(string serverName, string skillName) => $"{serverName}:{skillName}";

    /// <summary>校验文本字节数是否与清单声明一致（声明 0 表示不校验）。</summary>
    /// <param name="byteExtent">清单声明字节数。</param>
    /// <param name="text">文本内容。</param>
    /// <returns>一致或未声明返回 true。</returns>
    public static bool SizeMatches(long byteExtent, string text)
        => byteExtent <= 0 || Encoding.UTF8.GetByteCount(text) == byteExtent;

    /// <summary>校验文本 sha256 是否与清单摘要一致（摘要为空不校验，忽略 sha256: 前缀与大小写）。</summary>
    /// <param name="fingerprint">清单摘要。</param>
    /// <param name="text">文本内容。</param>
    /// <returns>一致或未声明返回 true。</returns>
    public static bool DigestMatches(string fingerprint, string text) {
        var expected = NormalizeFingerprint(fingerprint);
        if (expected.Length == 0)
            return true;
        var actual = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        return string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>校验单个技能文件 — 字节数与 sha256 摘要都要与清单一致。</summary>
    /// <param name="file">清单里的文件条目。</param>
    /// <param name="text">读取到的文本内容。</param>
    /// <returns>校验通过返回 true。</returns>
    public static bool VerifyFile(McpServerSkillFile file, string text)
        => SizeMatches(file.ByteExtent, text) && DigestMatches(file.Fingerprint, text);

    /// <summary>校验 SKILL.md 并转成技能定义（名称 server:skill，正文为提示词步骤）；失败返回 null 并给出中文原因。</summary>
    /// <param name="serverName">MCP 服务器名称（命名空间前缀）。</param>
    /// <param name="info">skills/list 返回的技能条目。</param>
    /// <param name="markdown">读取到的 SKILL.md 全文。</param>
    /// <param name="error">失败原因；成功为空串。</param>
    /// <returns>技能定义或 null。</returns>
    public static SkillDefinition? BuildDefinition(
        string serverName,
        McpServerSkillInfo info,
        string markdown,
        out string error) {
        error = string.Empty;
        if (info is null || string.IsNullOrWhiteSpace(info.Name)) {
            error = "技能条目缺少名称";
            return null;
        }
        var entryFile = FindEntryFile(info.Files);
        if (entryFile is null) {
            error = $"技能清单缺少 {SkillMarkdownFile}";
            return null;
        }
        if (!SizeMatches(entryFile.ByteExtent, markdown)) {
            error = $"{SkillMarkdownFile} 大小不符（期望 {entryFile.ByteExtent} 字节）";
            return null;
        }
        if (!DigestMatches(entryFile.Fingerprint, markdown)) {
            error = $"{SkillMarkdownFile} 摘要校验失败（sha256 不一致）";
            return null;
        }
        var body = ExtractBody(markdown);
        if (string.IsNullOrWhiteSpace(body)) {
            error = $"{SkillMarkdownFile} 正文为空";
            return null;
        }
        var description = string.IsNullOrWhiteSpace(info.Description) ? info.Name : info.Description;
        return new SkillDefinition {
            Name = Qualify(serverName, info.Name),
            Description = description,
            Version = "1.0",
            Parameters = new Dictionary<string, SkillParameter>(),
            Steps = [new SkillStep { Id = "execute", Type = SkillStepType.Prompt, Prompt = body, Description = description }],
            Tags = new List<string> { "mcp" }.AsReadOnly(),
            Permissions = new List<string> { "mcp.skill.read" }.AsReadOnly(),
            Namespace = $"mcp.{serverName}",
            SourcePath = info.Locator,
            SourceFormat = SkillSourceFormat.Markdown
        };
    }

    private static McpServerSkillInfo? ParseEntry(JsonElement item) {
        if (item.ValueKind != JsonValueKind.Object)
            return null;
        var frontmatter = item.TryGetProperty("frontmatter", out var fm) && fm.ValueKind == JsonValueKind.Object ? fm : default;
        var name = (ReadString(item, "name") ?? ReadString(frontmatter, "name"))?.Trim();
        if (string.IsNullOrWhiteSpace(name))
            return null;
        var description = (ReadString(item, "description") ?? ReadString(frontmatter, "description"))?.Trim() ?? string.Empty;
        var locator = ReadString(item, "uri")?.Trim() ?? string.Empty;
        return new McpServerSkillInfo(name, description, locator, ParseFiles(item));
    }

    private static IReadOnlyList<McpServerSkillFile> ParseFiles(JsonElement item) {
        var files = new List<McpServerSkillFile>();
        if (!item.TryGetProperty("files", out var array) || array.ValueKind != JsonValueKind.Array)
            return files;
        foreach (var entry in array.EnumerateArray()) {
            if (entry.ValueKind != JsonValueKind.Object)
                continue;
            var relative = (ReadString(entry, "path") ?? ReadString(entry, "name"))?.Trim();
            if (string.IsNullOrWhiteSpace(relative))
                continue;
            var extent = entry.TryGetProperty("size", out var sizeElement)
                && sizeElement.ValueKind == JsonValueKind.Number
                && sizeElement.TryGetInt64(out var sizeValue) && sizeValue > 0 ? sizeValue : 0;
            var fingerprint = (ReadString(entry, "sha256") ?? ReadString(entry, "digest"))?.Trim() ?? string.Empty;
            files.Add(new McpServerSkillFile(relative, extent, fingerprint));
        }
        return files;
    }

    private static string? ReadString(JsonElement obj, string key)
        => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static McpServerSkillFile? FindEntryFile(IReadOnlyList<McpServerSkillFile> files)
        => files.FirstOrDefault(f => f.RelativeFile.Equals(SkillMarkdownFile, StringComparison.OrdinalIgnoreCase));

    private static string NormalizeFingerprint(string fingerprint) {
        var trimmed = fingerprint.Trim();
        return trimmed.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? trimmed[7..].Trim() : trimmed;
    }

    private static string ExtractBody(string markdown) {
        if (!markdown.StartsWith("---", StringComparison.Ordinal))
            return markdown.Trim();
        var endIndex = markdown.IndexOf("\n---", 3, StringComparison.Ordinal);
        return endIndex < 0 ? markdown.Trim() : markdown[(endIndex + 4)..].Trim();
    }
}
