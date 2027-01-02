namespace JoinCode.App.Protocol;

/// <summary>宿主配置层解析结果 — 层级定义与已解析的物理文件绝对路径（默认层或无项目根时为 null）。</summary>
internal sealed class HostConfigLayerFile {
    /// <summary>协议声明的配置层。</summary>
    public ConfigLayer Layer { get; init; } = new();

    /// <summary>解析后的层文件绝对路径（默认层或无项目根为 null）。</summary>
    public string? File { get; init; }

    /// <summary>跨平台回退层文件绝对路径（主位置不可用时回退；无回退为 null）。</summary>
    public string? FallbackFile { get; init; }
}

/// <summary>宿主单层配置命中的值 — 值文本与 1 起行号。</summary>
internal sealed class HostConfigHit {
    /// <summary>标量值文本。</summary>
    public string Value { get; init; } = "";

    /// <summary>来源行号（1 起）。</summary>
    public int Line { get; init; }
}

/// <summary>
/// 配置空间存储适配器 — 按协议 codingMap.layers 定位 settings 文件，读取 YAML/JSON 键路径并返回行号；
/// 写入只支持简单标量路径（YAML 原位替换/嵌套追加，JSON 走 JsonNode 重写）。
/// </summary>
internal static class ProtocolConfigStore {
    /// <summary>解析层级到物理文件路径（default 层无文件；缺失项目根/用户目录时为 null）。</summary>
    public static HostConfigLayerFile[] ResolveLayers(JccProtocol protocol) {
        var root = FindProjectRoot();
        var home = ResolveHome();
        var layers = protocol.CodingMap.Layers ?? [];
        var list = new List<HostConfigLayerFile>(layers.Length);
        foreach (var layer in layers.OrderBy(static l => l.Rank)) {
            var primary = ResolveLayerFile(layer.Name, layer.Origin, root, home);
            var fallback = layer.FallbackOrigin is null ? null : ResolveLayerFile(layer.Name, layer.FallbackOrigin, root, home);
            list.Add(new HostConfigLayerFile { Layer = layer, File = SelectFile(primary, fallback), FallbackFile = fallback });
        }
        return list.ToArray();
    }

    private static string? ResolveLayerFile(string layerName, string? origin, string? projectBase, string? home) {
        if (string.Equals(layerName, "default", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(origin))
            return null;
        if (origin.StartsWith("~/", StringComparison.Ordinal) && home is not null)
            return CombineUnder(home, origin[2..]);
        if (origin.StartsWith("{projectRoot}/", StringComparison.Ordinal) && projectBase is not null)
            return CombineUnder(projectBase, origin["{projectRoot}/".Length..]);
        return Path.IsPathRooted(origin) ? origin : null;
    }

    private static string? SelectFile(string? primary, string? fallback) {
        if (primary is not null && File.Exists(primary)) return primary;
        if (fallback is not null && File.Exists(fallback)) return fallback;
        return primary;
    }

    /// <summary>读取单层文件中的键路径值；文件/键不存在返回 null。</summary>
    public static HostConfigHit? TryRead(string? file, string key) {
        if (string.IsNullOrEmpty(file) || !File.Exists(file))
            return null;
        try {
            var text = File.ReadAllText(file);
            return TryReadText(text, key);
        } catch (IOException) {
            return null;
        } catch (UnauthorizedAccessException) {
            return null;
        }
    }

    /// <summary>从文本按 YAML 解析键路径；标量值附带 1 起行号。</summary>
    public static HostConfigHit? TryReadText(string text, string key) {
        var node = FindNode(text, key);
        if (node is YamlScalarNode value)
            return new HostConfigHit { Value = value.Value ?? string.Empty, Line = (int)node.Start.Line };
        return null;
    }

    private static YamlNode? FindNode(string text, string key) {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        try {
            var stream = new YamlStream();
            using var reader = new StringReader(text);
            stream.Load(reader);
            if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
                return null;
            YamlNode current = root;
            foreach (var part in key.Split('.')) {
                if (current is not YamlMappingNode map)
                    return null;
                YamlNode? next = null;
                foreach (var pair in map.Children) {
                    if (pair.Key is YamlScalarNode scalarKey && string.Equals(scalarKey.Value, part, StringComparison.Ordinal)) {
                        next = pair.Value;
                        break;
                    }
                }
                if (next is null)
                    return null;
                current = next;
            }
            return current;
        } catch (Exception ex) when (ex is YamlDotNet.Core.YamlException or InvalidOperationException) {
            return null;
        }
    }

    /// <summary>写入标量值到目标层文件；返回写入后该键所在行号（1 起）。</summary>
    public static int WriteValue(string file, string key, string normalizedValue, ProtocolValueType type) {
        var directory = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var text = File.Exists(file) ? File.ReadAllText(file) : string.Empty;
        if (IsJsonObject(text))
            WriteJson(file, text, key, normalizedValue, type);
        else
            WriteYaml(file, text, key, normalizedValue, type);
        var hit = TryRead(file, key);
        return hit is null ? 0 : hit.Line;
    }

    private static bool IsJsonObject(string text) {
        foreach (var c in text) {
            if (char.IsWhiteSpace(c)) continue;
            return c == '{';
        }
        return false;
    }

    private static void WriteYaml(string file, string text, string key, string normalizedValue, ProtocolValueType type) {
        var lines = new List<string>(text.Length == 0 ? [] : text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'));
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var parts = key.Split('.');
        var existingNode = FindNode(text, key);
        var existingLine = existingNode is null ? -1 : (int)existingNode.Start.Line - 1;
        var scalar = FormatYamlScalar(normalizedValue, type);
        if (existingLine >= 0 && existingLine < lines.Count) {
            var line = lines[existingLine];
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon >= 0) {
                lines[existingLine] = line[..(colon + 1)] + " " + scalar;
                File.WriteAllText(file, string.Join("\n", lines) + "\n", new System.Text.UTF8Encoding(false));
                return;
            }
        }
        var insertPlans = BuildMissingChain(lines, parts, scalar);
        lines.InsertRange(insertPlans.Index, insertPlans.Lines);
        File.WriteAllText(file, string.Join("\n", lines) + "\n", new System.Text.UTF8Encoding(false));
    }

    private static (int Index, List<string> Lines) BuildMissingChain(List<string> lines, string[] parts, string scalar) {
        for (var depth = parts.Length - 1; depth >= 1; depth--) {
            var parentLine = FindSimplePathLine(lines, parts, depth);
            if (parentLine < 0) continue;
            var parentIndent = IndentOf(lines[parentLine]);
            var end = lines.Count;
            for (var i = parentLine + 1; i < lines.Count; i++) {
                if (string.IsNullOrWhiteSpace(lines[i]) || lines[i].TrimStart().StartsWith('#')) continue;
                if (IndentOf(lines[i]) <= parentIndent) { end = i; break; }
            }
            while (end > parentLine + 1 && string.IsNullOrWhiteSpace(lines[end - 1])) end--;
            var childIndent = parentIndent + 2;
            var block = new List<string>();
            for (var i = depth; i < parts.Length; i++) {
                var indent = new string(' ', childIndent + (i - depth) * 2);
                block.Add(i == parts.Length - 1 ? $"{indent}{parts[i]}: {scalar}" : $"{indent}{parts[i]}:");
            }
            return (end, block);
        }
        var top = new List<string>();
        for (var i = 0; i < parts.Length; i++) {
            var indent = new string(' ', i * 2);
            top.Add(i == parts.Length - 1 ? $"{indent}{parts[i]}: {scalar}" : $"{indent}{parts[i]}:");
        }
        if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
            lines.Add(string.Empty);
        return (lines.Count, top);
    }

    private static int FindSimplePathLine(List<string> lines, string[] parts, int count) {
        var searchFrom = 0;
        var previousIndent = -1;
        var found = -1;
        for (var depth = 0; depth < count; depth++) {
            found = -1;
            for (var i = searchFrom; i < lines.Count; i++) {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
                var indent = IndentOf(line);
                if (depth == 0 ? indent != 0 : indent <= previousIndent) continue;
                if (!line.TrimStart().StartsWith(parts[depth] + ":", StringComparison.Ordinal)) continue;
                found = i;
                previousIndent = indent;
                searchFrom = i + 1;
                break;
            }
            if (found < 0) return -1;
        }
        return found;
    }

    private static int IndentOf(string line) {
        var n = 0;
        while (n < line.Length && line[n] == ' ') n++;
        return n;
    }

    private static string FormatYamlScalar(string value, ProtocolValueType type) {
        if (type is ProtocolValueType.Bool or ProtocolValueType.Int or ProtocolValueType.Float)
            return value;
        var escaped = value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        return "\"" + escaped + "\"";
    }

    private static void WriteJson(string file, string text, string key, string normalizedValue, ProtocolValueType type) {
        var node = string.IsNullOrWhiteSpace(text) ? new JsonObject() : JsonNode.Parse(text) as JsonObject ?? new JsonObject();
        var parts = key.Split('.');
        var current = node;
        for (var i = 0; i < parts.Length - 1; i++) {
            if (current[parts[i]] is not JsonObject next) {
                next = new JsonObject();
                current[parts[i]] = next;
            }
            current = next;
        }
        current[parts[^1]] = ToJsonValue(normalizedValue, type);
        var options = new JsonSerializerOptions { WriteIndented = true, TypeInfoResolver = JccProtocolJsonContext.Default };
        File.WriteAllText(file, node.ToJsonString(options) + "\n", new System.Text.UTF8Encoding(false));
    }

    private static JsonNode ToJsonValue(string value, ProtocolValueType type) => type switch {
        ProtocolValueType.Bool => JsonValue.Create(bool.Parse(value)),
        ProtocolValueType.Int => JsonValue.Create(int.Parse(value, System.Globalization.CultureInfo.InvariantCulture)),
        ProtocolValueType.Float => JsonValue.Create(double.Parse(value, System.Globalization.CultureInfo.InvariantCulture)),
        _ => JsonValue.Create(value),
    };

    private static string CombineUnder(string parent, string relative)
        => Path.GetFullPath(Path.Combine(parent, relative.Replace('/', Path.DirectorySeparatorChar)));

    private static string? ResolveHome() {
        var profile = Environment.GetEnvironmentVariable("USERPROFILE");
        if (!string.IsNullOrEmpty(profile)) return profile;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrEmpty(home) ? null : home;
    }

    private static string? FindProjectRoot() {
        var dir = new DirectoryInfo(Environment.CurrentDirectory);
        while (dir is not null) {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || Directory.Exists(Path.Combine(dir.FullName, ".jcc")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }
}
