namespace JoinCode.Abstractions.Tools;

/// <summary>
/// AI 主动斜杠命令白名单（DSG084）— 来源内嵌资源 <c>resources/config/ai_slash_allowlist.yaml</c>。
/// <para>fail-closed：未登记的命令一律拒绝；白名单只决定「允许 AI 调用」，执行仍走活会话
/// <c>SlashCommandRunner</c> 与 slash 策略鉴权。</para>
/// </summary>
public static class AiSlashAllowlist {
    private const string ResourceName = "JoinCode.CliNodes.ai_slash_allowlist.yaml";
    private static readonly Lazy<FrozenSet<string>> s_commands = new(Load);

    /// <summary>允许的命令集合（规范化为去掉前导斜杠的小写名）。</summary>
    public static IReadOnlySet<string> Commands => s_commands.Value;

    /// <summary>判断命令是否在白名单内；空值/未登记返回 false。</summary>
    /// <param name="command">命令名（可带前导 <c>/</c>）。</param>
    /// <returns>允许返回 true。</returns>
    public static bool IsAllowed(string? command) {
        var normalized = Normalize(command);
        return normalized.Length > 0 && s_commands.Value.Contains(normalized);
    }

    /// <summary>规范化命令名 — 去空白、去前导斜杠、转小写。</summary>
    /// <param name="raw">原始命令名。</param>
    /// <returns>规范化结果。</returns>
    public static string Normalize(string? raw) {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var text = raw.Trim();
        while (text.StartsWith('/')) text = text[1..];
        return text.ToLowerInvariant();
    }

    private static FrozenSet<string> Load() {
        var assembly = typeof(AiSlashAllowlist).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"未找到内嵌资源 '{ResourceName}'，请检查 csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var text = reader.ReadToEnd();
        var result = new HashSet<string>(StringComparer.Ordinal);
        var inCommands = false;
        foreach (var rawLine in text.Split('\n')) {
            var line = rawLine.TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            if (!char.IsWhiteSpace(line[0])) {
                inCommands = trimmed.StartsWith("commands:", StringComparison.Ordinal);
                continue;
            }
            if (!inCommands) continue;
            if (!trimmed.StartsWith("- ", StringComparison.Ordinal)) continue;
            var value = Normalize(trimmed[2..]);
            if (value.Length > 0) result.Add(value);
        }
        return result.ToFrozenSet(StringComparer.Ordinal);
    }
}
