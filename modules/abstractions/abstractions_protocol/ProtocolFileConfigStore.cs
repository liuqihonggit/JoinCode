namespace JoinCode.Abstractions.Protocol;

/// <summary>
/// 兄弟 exe 默认配置存储适配 — 纯文本/YAML/JSON 轻量读写（无 YamlDotNet、无反射，AOT 安全）；
/// 仅负责物理文件存取，投影/校验/ diff 由 <see cref="ProtocolConfigRuntime"/> 统一完成。
/// </summary>
public sealed class ProtocolFileConfigStore : IProtocolConfigStore {
    /// <summary>全局默认实例。</summary>
    public static readonly ProtocolFileConfigStore Default = new();

    /// <inheritdoc/>
    public IReadOnlyList<ProtocolConfigLayerFile> ResolveLayers(JccProtocol protocol) {
        var result = new List<ProtocolConfigLayerFile>();
        foreach (var layer in protocol.CodingMap?.Layers ?? []) {
            var primary = ResolveLocation(layer.Origin);
            var fallback = layer.FallbackOrigin is null ? null : ResolveLocation(layer.FallbackOrigin);
            result.Add(new ProtocolConfigLayerFile {
                Layer = layer,
                File = SelectFile(primary, fallback, IsWindowsOnlyLocation(layer.Origin)),
                FallbackFile = fallback,
            });
        }
        return result;
    }

    /// <summary>主位置为 Windows 专有路径（%APPDATA%）时，非 Windows 平台回退到 fallback。</summary>
    private static bool IsWindowsOnlyLocation(string? origin) =>
        !string.IsNullOrWhiteSpace(origin) && origin.StartsWith("%APPDATA%/", StringComparison.Ordinal);

    private static string? SelectFile(string? primary, string? fallback, bool primaryIsWindowsOnly) {
        if (primary is not null && File.Exists(primary)) return primary;
        if (fallback is not null && File.Exists(fallback)) return fallback;
        if (primaryIsWindowsOnly && !OperatingSystem.IsWindows()) return fallback;
        return primary;
    }

    /// <inheritdoc/>
    public ProtocolConfigHit? TryRead(string? file, string key) {
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
            return null;
        try {
            return Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase)
                ? ReadJson(file, key)
                : ReadYaml(file, key);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    /// <inheritdoc/>
    public int WriteValue(string file, string key, string normalizedValue, ProtocolValueType type) {
        return Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase)
            ? WriteJson(file, key, normalizedValue)
            : WriteYaml(file, key, normalizedValue, type);
    }

    private static string? ResolveLocation(string? origin) {
        if (string.IsNullOrWhiteSpace(origin)) return null;
        if (origin.StartsWith("embedded", StringComparison.OrdinalIgnoreCase)) return null;
        if (origin.StartsWith("~/", StringComparison.Ordinal)) {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.GetFullPath(Path.Combine(home, origin[2..]));
        }
        if (origin.StartsWith("%APPDATA%/", StringComparison.Ordinal)) {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.GetFullPath(Path.Combine(appData, origin[10..]));
        }
        if (origin.StartsWith("{projectRoot}/", StringComparison.Ordinal))
            return Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, origin[14..]));
        return Path.IsPathRooted(origin) ? origin : Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, origin));
    }

    private static ProtocolConfigHit? ReadJson(string file, string key) {
        var root = TryReadRoot(file);
        if (root is null) return null;
        var parts = key.Split('.');
        JsonNode? current = root;
        foreach (var part in parts) {
            if (current is not JsonObject obj || !obj.TryGetPropertyValue(part, out var next))
                return null;
            current = next;
        }
        if (current is null) return null;
        return new ProtocolConfigHit { Value = current.ToString(), Line = 1 };
    }

    private static JsonObject? TryReadRoot(string file) {
        try {
            var node = JsonNode.Parse(File.ReadAllText(file));
            return node as JsonObject;
        } catch (JsonException) {
            return null;
        }
    }

    private static int WriteJson(string file, string key, string normalizedValue) {
        var root = TryReadRoot(file) ?? new JsonObject();
        var parts = key.Split('.');
        var current = root;
        for (var i = 0; i < parts.Length - 1; i++) {
            if (!current.TryGetPropertyValue(parts[i], out var next) || next is not JsonObject nextObj) {
                nextObj = new JsonObject();
                current[parts[i]] = nextObj;
            }
            current = nextObj;
        }
        current[parts[^1]] = normalizedValue;
        File.WriteAllText(file, root.ToJsonString());
        return 1;
    }

    private static ProtocolConfigHit? ReadYaml(string file, string key) {
        var lines = File.ReadAllLines(file);
        return ReadYamlNode(lines, 0, -1, key);
    }

    /// <summary>按最长前缀匹配在 YAML 缩进树下定位节点（节点名本身可含点号，如 hosts.yml 的主机段 github.com）。</summary>
    private static ProtocolConfigHit? ReadYamlNode(string[] lines, int startLine, int parentIndent, string remaining) {
        var bestIdx = -1;
        var bestIndent = -1;
        var bestLen = -1;
        for (var idx = startLine; idx < lines.Length; idx++) {
            var line = lines[idx];
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
            var indent = line.Length - line.TrimStart().Length;
            if (parentIndent >= 0 && indent <= parentIndent) break;
            var trimmed = line.TrimStart();
            var colon = trimmed.IndexOf(':');
            if (colon <= 0) continue;
            var nodeKey = trimmed[..colon].Trim();
            if (string.Equals(remaining, nodeKey, StringComparison.Ordinal)) {
                var raw = trimmed[(colon + 1)..].Trim();
                return new ProtocolConfigHit { Value = UnquoteScalar(raw), Line = idx + 1 };
            }
            if (remaining.StartsWith(nodeKey + ".", StringComparison.Ordinal) && nodeKey.Length > bestLen) {
                bestLen = nodeKey.Length;
                bestIdx = idx;
                bestIndent = indent;
            }
        }
        if (bestIdx < 0) return null;
        var remainder = remaining[(bestLen + 1)..];
        return ReadYamlNode(lines, bestIdx + 1, bestIndent, remainder);
    }

    private static int WriteYaml(string file, string key, string normalizedValue, ProtocolValueType type) {
        var parts = key.Split('.');
        var lines = new List<string>(File.Exists(file) ? File.ReadAllLines(file) : []);
        var existing = FindYamlEntry(lines, key, out var targetLine);
        var quoted = QuoteScalar(normalizedValue, type);
        if (existing) {
            var line = lines[targetLine];
            var trimmed = line.TrimStart();
            var indent = line.Length - trimmed.Length;
            var colon = trimmed.IndexOf(':');
            lines[targetLine] = new string(' ', indent) + trimmed[..colon] + ": " + quoted;
            File.WriteAllLines(file, lines);
            return targetLine + 1;
        }

        var append = new List<string>();
        for (var i = 0; i < parts.Length; i++) {
            var indent = i * 2;
            append.Add(new string(' ', indent) + parts[i] + (i == parts.Length - 1 ? ": " + quoted : ":"));
        }
        if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
            append.Insert(0, string.Empty);
        lines.AddRange(append);
        File.WriteAllLines(file, lines);
        return lines.Count - append.Count + 1;
    }

    /// <summary>按最长前缀匹配在 YAML 缩进树下定位叶子节点（节点名本身可含点号，如 hosts.yml 的 github.com）。</summary>
    private static bool FindYamlEntry(List<string> lines, string key, out int targetLine) {
        targetLine = -1;
        return TryFindEntry(lines, 0, -1, key, out targetLine);
    }

    private static bool TryFindEntry(List<string> lines, int startLine, int parentIndent, string remaining, out int targetLine) {
        targetLine = -1;
        var bestIdx = -1;
        var bestIndent = -1;
        var bestLen = -1;
        for (var idx = startLine; idx < lines.Count; idx++) {
            var line = lines[idx];
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
            var indent = line.Length - line.TrimStart().Length;
            if (parentIndent >= 0 && indent <= parentIndent) break;
            var trimmed = line.TrimStart();
            var colon = trimmed.IndexOf(':');
            if (colon <= 0) continue;
            var nodeKey = trimmed[..colon].Trim();
            if (string.Equals(remaining, nodeKey, StringComparison.Ordinal)) {
                targetLine = idx;
                return true;
            }
            if (remaining.StartsWith(nodeKey + ".", StringComparison.Ordinal) && nodeKey.Length > bestLen) {
                bestLen = nodeKey.Length;
                bestIdx = idx;
                bestIndent = indent;
            }
        }
        if (bestIdx < 0) return false;
        var remainder = remaining[(bestLen + 1)..];
        return TryFindEntry(lines, bestIdx + 1, bestIndent, remainder, out targetLine);
    }

    private static string UnquoteScalar(string raw) {
        if (raw.Length >= 2 && raw.StartsWith('"') && raw.EndsWith('"'))
            return raw[1..^1];
        if (raw.Length >= 2 && raw.StartsWith('\'') && raw.EndsWith('\''))
            return raw[1..^1];
        var comment = raw.IndexOf(" #", StringComparison.Ordinal);
        return comment > 0 ? raw[..comment].Trim() : raw;
    }

    private static string QuoteScalar(string value, ProtocolValueType type) {
        if (type != ProtocolValueType.String)
            return value;
        if (string.IsNullOrEmpty(value) || value.Any(static c => char.IsWhiteSpace(c) || c is ':' or '#' or '[' or ']' or '{' or '}' or ',' or '"'))
            return "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        return value;
    }
}
