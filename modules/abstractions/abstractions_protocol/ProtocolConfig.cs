namespace JoinCode.Abstractions.Protocol;

/// <summary>配置值来源 — 层级名、物理文件与行号（默认层无文件与行号）。</summary>
public sealed class ConfigSourceView {
    /// <summary>生效值所在层级名（default/user/pro/local）。</summary>
    public string Layer { get; init; } = "default";

    /// <summary>来源文件绝对路径（默认层为 null）。</summary>
    public string? File { get; init; }

    /// <summary>来源文件行号（1 起；默认层为 null）。</summary>
    public int? Line { get; init; }
}

/// <summary>单个配置项的有效值视图 — 敏感项值已由投影器脱敏。</summary>
public sealed class ConfigEntryView {
    /// <summary>配置 key（点分路径）。</summary>
    public string Key { get; init; } = "";

    /// <summary>取值类型。</summary>
    public ProtocolValueType Type { get; init; }

    /// <summary>一句话摘要。</summary>
    public string Summary { get; init; } = "";

    /// <summary>有效值文本（敏感项为固定脱敏占位，未命中为 null）。</summary>
    public string? Value { get; init; }

    /// <summary>是否敏感项（线名 isSecret）。</summary>
    [JsonPropertyName("isSecret")]
    public bool IsSensitive { get; init; }

    /// <summary>生效值来源。</summary>
    public ConfigSourceView Source { get; init; } = new();

    /// <summary>关联命令（双向关联：命令参数可覆盖或消费本配置）。</summary>
    public string[] RelatedCommands { get; init; } = [];

    /// <summary>编译期绑定目标（C# 配置对象/成员，格式：类型元数据名.成员名；无对应对象时为 null）。</summary>
    public string? Binding { get; init; }
}

/// <summary>`--jcc-config` 列表视图信封。</summary>
public sealed class ConfigListView {
    /// <summary>exe 名（线名 exe）。</summary>
    [JsonPropertyName("exe")]
    public string Name { get; init; } = "";

    /// <summary>配置项视图列表。</summary>
    public ConfigEntryView[] Entries { get; init; } = [];
}

/// <summary>配置层视图 — 层级名、优先级、来源位置与是否可写。</summary>
public sealed class ConfigLayerView {
    /// <summary>层级名。</summary>
    public string Name { get; init; } = "";

    /// <summary>优先级（大者覆盖小者；线名 priority）。</summary>
    [JsonPropertyName("priority")]
    public int Rank { get; init; }

    /// <summary>来源位置描述（线名 location）。</summary>
    [JsonPropertyName("location")]
    public string Origin { get; init; } = "";

    /// <summary>是否可写。</summary>
    public bool Writable { get; init; }
}

/// <summary>`--jcc-config --set` 的写入 diff 结果（敏感项禁止写入，不会出现在此）。</summary>
public sealed class ConfigSetDiff {
    /// <summary>exe 名（线名 exe）。</summary>
    [JsonPropertyName("exe")]
    public string Name { get; init; } = "";

    /// <summary>配置 key。</summary>
    public string Key { get; init; } = "";

    /// <summary>写入层级名。</summary>
    public string Layer { get; init; } = "";

    /// <summary>写入文件绝对路径。</summary>
    public string File { get; init; } = "";

    /// <summary>写入后该行所在行号（1 起）。</summary>
    public int Line { get; init; }

    /// <summary>写入前有效值（未命中为 null）。</summary>
    public string? Before { get; init; }

    /// <summary>写入后有效值。</summary>
    public string? After { get; init; }

    /// <summary>有效值是否发生变化。</summary>
    public bool Changed { get; init; }
}

/// <summary>某层解析到的配置值 — 由宿主按层级文件解析后交给投影器。</summary>
public sealed class ResolvedConfigValue {
    /// <summary>该层命中的原始值文本。</summary>
    public string Value { get; init; } = "";

    /// <summary>层级名。</summary>
    public string Layer { get; init; } = "";

    /// <summary>来源文件绝对路径。</summary>
    public string? File { get; init; }

    /// <summary>来源行号（1 起）。</summary>
    public int? Line { get; init; }
}

/// <summary>
/// 配置空间投影器（TASK424 P5）— 只从协议 <see cref="CodingMap"/> 描述配置项，把宿主解析到的各层值投影为
/// 有效值视图；敏感项值一律替换为 <see cref="RedactedText"/>，绝不泄露原值。
/// </summary>
public static class ProtocolConfigProjector {
    /// <summary>敏感项脱敏占位文本。</summary>
    public const string RedactedText = "***";

    /// <summary>展平配置项（含 children，子项 key 相对父级自动补点分前缀）。</summary>
    public static ConfigEntry[] Flatten(JccProtocol protocol) {
        var list = new List<ConfigEntry>();
        foreach (var entry in protocol.CodingMap.Entries ?? [])
            AddFlattened(list, entry, null);
        return list.ToArray();
    }

    /// <summary>按 key 查找配置项（大小写敏感，找不到返回 null）。</summary>
    public static ConfigEntry? FindEntry(JccProtocol protocol, string key) {
        foreach (var entry in Flatten(protocol)) {
            if (string.Equals(entry.Key, key, StringComparison.Ordinal))
                return entry;
        }
        return null;
    }

    /// <summary>投影单个配置项视图：resolver 返回最高优先级命中的值；未命中回退默认值层。</summary>
    public static ConfigEntryView ProjectEntry(ConfigEntry entry, Func<ConfigEntry, ResolvedConfigValue?> resolver) {
        var resolved = resolver(entry);
        var raw = resolved is not null ? resolved.Value : entry.DefaultValue;
        var source = resolved is not null
            ? new ConfigSourceView { Layer = resolved.Layer, File = resolved.File, Line = resolved.Line }
            : new ConfigSourceView { Layer = "default" };
        var value = entry.IsSensitive && raw is not null ? RedactedText : raw;
        return new ConfigEntryView {
            Key = entry.Key,
            Type = entry.Type,
            Summary = entry.Summary,
            Value = value,
            IsSensitive = entry.IsSensitive,
            Source = source,
            RelatedCommands = entry.RelatedCommands ?? [],
            Binding = entry.Binding,
        };
    }

    /// <summary>投影完整配置列表视图。</summary>
    public static ConfigListView Project(JccProtocol protocol, Func<ConfigEntry, ResolvedConfigValue?> resolver) {
        var flat = Flatten(protocol);
        var views = new ConfigEntryView[flat.Length];
        for (var i = 0; i < flat.Length; i++)
            views[i] = ProjectEntry(flat[i], resolver);
        return new ConfigListView { Name = protocol.Exe.Name, Entries = views };
    }

    /// <summary>校验并按类型规范化 --set 的文本值（敏感项由调用方先行拒绝）。</summary>
    public static bool TryNormalizeValue(ConfigEntry entry, string raw, out string normalized, out string error) {
        normalized = raw;
        error = "";
        switch (entry.Type) {
            case ProtocolValueType.Bool:
                if (!bool.TryParse(raw, out var b)) {
                    error = $"配置项 '{entry.Key}' 需要布尔值 (true/false): '{raw}'";
                    return false;
                }
                normalized = b ? "true" : "false";
                return true;
            case ProtocolValueType.Int:
                if (!int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n)) {
                    error = $"配置项 '{entry.Key}' 需要整数: '{raw}'";
                    return false;
                }
                normalized = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return true;
            case ProtocolValueType.Float:
                if (!double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) || !double.IsFinite(d)) {
                    error = $"配置项 '{entry.Key}' 需要浮点数: '{raw}'";
                    return false;
                }
                normalized = d.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return true;
            case ProtocolValueType.EnumType:
                if (Array.IndexOf(entry.EnumValues ?? [], raw) < 0) {
                    error = $"配置项 '{entry.Key}' 取值必须是: {string.Join("/", entry.EnumValues ?? [])}";
                    return false;
                }
                normalized = raw;
                return true;
            case ProtocolValueType.ObjectRef:
                if (string.IsNullOrWhiteSpace(raw)) {
                    error = $"配置项 '{entry.Key}' 需要 objectId";
                    return false;
                }
                normalized = raw.Trim();
                return true;
            default:
                return true;
        }
    }

    private static void AddFlattened(List<ConfigEntry> list, ConfigEntry entry, string? prefix) {
        var key = string.IsNullOrEmpty(prefix)
            ? entry.Key
            : entry.Key.StartsWith(prefix + ".", StringComparison.Ordinal) ? entry.Key : prefix + "." + entry.Key;
        if (string.IsNullOrEmpty(prefix) || !string.Equals(key, entry.Key, StringComparison.Ordinal)) {
            list.Add(key == entry.Key ? entry : WithKey(entry, key));
        } else {
            list.Add(entry);
        }
        foreach (var child in entry.Children ?? [])
            AddFlattened(list, child, key);
    }

    private static ConfigEntry WithKey(ConfigEntry entry, string key) => new() {
        Key = key,
        Type = entry.Type,
        Summary = entry.Summary,
        Description = entry.Description,
        DefaultValue = entry.DefaultValue,
        EnumValues = entry.EnumValues,
        IsSensitive = entry.IsSensitive,
        DeprecatedBy = entry.DeprecatedBy,
        RelatedCommands = entry.RelatedCommands,
        Children = entry.Children,
        IsObjectRef = entry.IsObjectRef,
        ObjectTypeId = entry.ObjectTypeId,
        Binding = entry.Binding,
    };
}
