namespace NativeTui.Core.Repl.Keybindings;

/// <summary>
/// 默认键位数据 — 从内嵌 <c>native_tui/resources/default_keybindings.yml</c> 读取。
/// <para>
/// 键位表是数据不是代码：116 条默认绑定由 YAML 唯一声明，<see cref="KeybindingProfile.Default"/>
/// 只负责把「上下文 + 动作 + 键位串」交给 <see cref="KeyChord.Parse"/> 解析。
/// </para>
/// <para>
/// NativeTui.Core 不引用任何域项目，故用 YamlDotNet 表示模型直接解析（AOT 安全）；
/// 解析失败即抛 <see cref="InvalidOperationException"/>（fail-closed），不静默降级。
/// </para>
/// </summary>
internal sealed class KeybindingDefaultData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "NativeTui.Core.default_keybindings.yml";

    private static readonly Lazy<KeybindingDefaultData> SharedLazy =
        new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private KeybindingDefaultData(IReadOnlyList<(KeybindingContext Context, KeybindingAction Action, string Keys)> rows) {
        Rows = rows;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static KeybindingDefaultData Default => SharedLazy.Value;

    /// <summary>默认绑定行（声明顺序保持）。</summary>
    internal IReadOnlyList<(KeybindingContext Context, KeybindingAction Action, string Keys)> Rows { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static KeybindingDefaultData Parse(string yaml, string source) {
        var stream = new YamlStream();
        try {
            stream.Load(new StringReader(yaml ?? string.Empty));
        } catch (YamlException ex) {
            throw Fail(source, ex.Start, $"YAML 语法错误: {ex.Message}");
        }

        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root) {
            throw Fail(source, (Mark?)null, "根节点必须是非空映射");
        }

        var section = TryGetChild(root, "default_bindings") as YamlSequenceNode
            ?? throw Fail(source, root, "缺少必填字段 'default_bindings'");
        if (section.Children.Count == 0) {
            throw Fail(source, section, "'default_bindings' 不能为空");
        }

        var rows = new List<(KeybindingContext Context, KeybindingAction Action, string Keys)>(section.Children.Count);
        foreach (var child in section.Children) {
            if (child is not YamlMappingNode entry) {
                throw Fail(source, child, "default_bindings 的元素必须是映射");
            }

            var contextText = RequireScalar(entry, "context", source);
            var actionText = RequireScalar(entry, "action", source);
            if (!Enum.TryParse<KeybindingContext>(contextText, ignoreCase: false, out var context)) {
                throw Fail(source, entry, $"未知 KeybindingContext: '{contextText}'");
            }
            if (!Enum.TryParse<KeybindingAction>(actionText, ignoreCase: false, out var action)) {
                throw Fail(source, entry, $"未知 KeybindingAction: '{actionText}'");
            }

            var keys = (TryGetChild(entry, "keys") as YamlScalarNode)?.Value;
            if (string.IsNullOrWhiteSpace(keys)) {
                var platformKey = OperatingSystem.IsWindows() ? "keys_windows" : "keys_other";
                keys = (TryGetChild(entry, platformKey) as YamlScalarNode)?.Value;
            }
            if (string.IsNullOrWhiteSpace(keys)) {
                throw Fail(source, entry, $"default_bindings.{contextText}.{actionText} 缺少 keys 或平台键位");
            }
            rows.Add((context, action, keys));
        }

        return new KeybindingDefaultData(rows);
    }

    private static string RequireScalar(YamlMappingNode entry, string key, string source) {
        var value = (TryGetChild(entry, key) as YamlScalarNode)?.Value;
        if (string.IsNullOrWhiteSpace(value)) {
            throw Fail(source, entry, $"default_bindings 条目缺少必填字段 '{key}'");
        }
        return value;
    }

    private static YamlNode? TryGetChild(YamlMappingNode map, string key) {
        foreach (var pair in map.Children) {
            if (pair.Key is YamlScalarNode scalar &&
                string.Equals(scalar.Value, key, StringComparison.Ordinal)) {
                return pair.Value;
            }
        }
        return null;
    }

    private static InvalidOperationException Fail(string source, YamlNode? node, string message) =>
        Fail(source, node?.Start, message);

    private static InvalidOperationException Fail(string source, Mark? mark, string message) {
        var location = mark is { } m && m.Line > 0 ? $":{m.Line}:{m.Column}" : string.Empty;
        return new InvalidOperationException($"[YAML-PARSE] {source}{location} {message}");
    }

    private static KeybindingDefaultData Load() {
        var assembly = typeof(KeybindingDefaultData).Assembly;
        using var resource = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[YAML-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 NativeTui.Core.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(resource, Encoding.UTF8);
        return Parse(reader.ReadToEnd(), ResourceName);
    }
}