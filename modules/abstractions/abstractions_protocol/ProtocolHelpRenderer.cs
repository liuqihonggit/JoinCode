namespace JoinCode.Abstractions.Protocol;

/// <summary>帮助文本渲染格式 — Text（终端）/ Markdown / Man（手册页）。</summary>
public enum HelpFormat {
    /// <summary>终端纯文本（与改造前逐字一致）。</summary>
    Text,

    /// <summary>Markdown。</summary>
    Markdown,

    /// <summary>man 手册语法。</summary>
    Man,
}

/// <summary>
/// 协议帮助渲染器（ADR 0271 / TASK424 P3）— 只从 <see cref="JccProtocol"/> 投影出子命令/环境变量/退出码/参数/示例的帮助文本，
/// 是 <c>--help</c> 各主题的唯一渲染来源；改 jcc.yaml 一处，所有格式与主题同步变化。
/// </summary>
public static class ProtocolHelpRenderer {
    /// <summary>解析帮助格式文本（text/md/markdown/man，忽略大小写）。</summary>
    public static bool TryParseFormat(string? text, out HelpFormat format) {
        format = HelpFormat.Text;
        var value = (text ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length == 0 || value == "text") return true;
        if (value is "md" or "markdown") { format = HelpFormat.Markdown; return true; }
        if (value == "man") { format = HelpFormat.Man; return true; }
        return false;
    }

    /// <summary>读取子命令目录条目（主命令与别名，按 YAML 顺序）。</summary>
    public static SubCommandEntry[] SubCommandEntries(JccProtocol protocol) {
        var list = new List<SubCommandEntry>();
        foreach (var command in protocol.Root.SubCommands ?? []) {
            var examples = command.Examples ?? [];
            var example = examples.Length > 0 ? examples[0].CommandLine.Value : null;
            list.Add(new SubCommandEntry(
                command.Name, command.Summary, command.Category ?? "其他", example, false, null, command.Deprecated == true));
            foreach (var alias in command.Aliases ?? [])
                list.Add(new SubCommandEntry(alias.Name, alias.Summary, command.Category ?? "其他", null, true, command.Name, false));
        }
        return list.ToArray();
    }

    /// <summary>命令是否自行处理 --help（从协议 selfHelp 投影）。</summary>
    public static bool IsSelfHelpCommand(JccProtocol protocol, string name) {
        foreach (var node in protocol.Root.SubCommands ?? []) {
            if (string.Equals(node.Name, name, StringComparison.OrdinalIgnoreCase))
                return node.SelfHelp == true;
        }
        return false;
    }

    /// <summary>子命令帮助文本（topic 为空=分类概览；分类名=分类列表；命令名=命令详情）。</summary>
    public static string RenderSubCommands(
        JccProtocol protocol, string? topic, Func<string, bool>? isEnabled, HelpFormat format, string? hint = null) {
        var entries = SubCommandEntries(protocol);
        if (format != HelpFormat.Text)
            return RenderSubCommandsStructured(entries, topic, isEnabled, format);
        var helper = new CatalogHelp(entries, "用 jcc -h <分类> 查看该分类下的命令, 或 jcc -h <命令名> 查看命令详情", "用 jcc -h <命令名> 查看命令详情");
        return string.IsNullOrWhiteSpace(topic)
            ? helper.Categories(isEnabled, hint)
            : helper.Help(topic, isEnabled, hint);
    }

    /// <summary>环境变量帮助文本（category 为空=分类概览；否则该分类的变量列表）。</summary>
    public static string RenderEnvVars(JccProtocol protocol, string? category, string? hint, HelpFormat format) {
        var entries = (protocol.EnvVars ?? [])
            .Where(static e => !string.IsNullOrEmpty(e.Category))
            .Select(static e => new SubCommandEntry(e.Name, e.Summary ?? string.Empty, e.Category ?? string.Empty, null, false, null, false))
            .ToArray();
        if (format != HelpFormat.Text)
            return RenderSubCommandsStructured(entries, category, null, format);
        var helper = new CatalogHelp(entries, "用 jcc -h env <分类> 查看该分类的环境变量", "用 jcc -h env <分类> 查看该分类的环境变量");
        return string.IsNullOrWhiteSpace(category)
            ? helper.Categories(null, hint)
            : helper.ByCategory(category, null, hint);
    }

    /// <summary>配置空间帮助（与 --jcc-config 同源：同一份 codingMap layers/entries）。</summary>
    public static string RenderConfig(JccProtocol protocol, HelpFormat format) {
        var layers = (protocol.CodingMap.Layers ?? []).OrderBy(static l => l.Rank).ToArray();
        var entries = ProtocolConfigProjector.Flatten(protocol);
        var sb = new StringBuilder(1024);
        if (format == HelpFormat.Markdown) sb.AppendLine("## 配置空间（codingMap）").AppendLine();
        if (format == HelpFormat.Man) sb.AppendLine(".SH CONFIG").AppendLine();
        sb.AppendLine(format == HelpFormat.Text ? "配置层级（优先级低→高）:" : "配置层级（优先级低→高）:");
        foreach (var layer in layers) {
            var mode = layer.Writable ? "可写" : "只读";
            if (format == HelpFormat.Text)
                sb.AppendLine($"  {layer.Name,-10} priority={layer.Rank} {mode} {layer.Origin}");
            else
                sb.AppendLine($"- `{layer.Name}` priority={layer.Rank} {mode} {layer.Origin}");
        }
        sb.AppendLine();
        sb.AppendLine("配置项:");
        foreach (var entry in entries) {
            var secret = entry.IsSensitive ? " [敏感]" : "";
            var related = entry.RelatedCommands is { Length: > 0 } ? $" 关联命令: {string.Join(",", entry.RelatedCommands)}" : "";
            var typeName = entry.Type == ProtocolValueType.EnumType ? "Enum" : entry.Type.ToString();
            if (format == HelpFormat.Text)
                sb.AppendLine($"  {entry.Key,-34} {typeName,-8} {entry.Summary}{secret}{related}");
            else
                sb.AppendLine($"- `{entry.Key}` ({typeName}) — {entry.Summary}{secret}{related}");
        }
        return sb.ToString();
    }

    /// <summary>退出码帮助文本（按分类列出退出码与含义）。</summary>
    public static string RenderExitCodes(JccProtocol protocol, string? category, string? hint, HelpFormat format) {
        var entries = (protocol.ExitCodes ?? [])
            .Select(static e => new SubCommandEntry(
                e.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                e.Summary, e.Category ?? "退出码", null, false, null, false))
            .ToArray();
        if (format != HelpFormat.Text)
            return RenderSubCommandsStructured(entries, category, null, format);
        var helper = new CatalogHelp(entries, "用 jcc -h exit 查看退出码", "用 jcc -h exit 查看退出码");
        return helper.ByCategory(category ?? "退出码", null, hint);
    }

    /// <summary>全局参数帮助（Markdown / Man；Text 仍由参数生成器渲染以保持旧版式）。</summary>
    public static string RenderOptions(JccProtocol protocol, HelpFormat format, string? category = null) {
        var options = (protocol.Root.Parameters ?? [])
            .Where(static p => p.Early != true)
            .Where(p => category is null || string.Equals(p.Category ?? "其他", category, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var sb = new StringBuilder();
        if (format == HelpFormat.Man) {
            sb.AppendLine(".SH OPTIONS");
            foreach (var p in options) {
                var flag = string.IsNullOrEmpty(p.ShortName) ? p.Name : p.ShortName + ", " + p.Name;
                sb.AppendLine(".TP");
                sb.AppendLine(".B " + flag);
                sb.AppendLine(EscapeMan(p.Summary));
            }
            return sb.ToString();
        }
        sb.AppendLine("## 全局参数");
        sb.AppendLine();
        foreach (var group in options.GroupBy(static p => p.Category ?? "其他").OrderBy(static g => g.Key, StringComparer.Ordinal)) {
            sb.AppendLine("### " + group.Key);
            sb.AppendLine();
            sb.AppendLine("| 参数 | 类型 | 说明 | 环境变量 | 示例 |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var p in group) {
                var flag = string.IsNullOrEmpty(p.ShortName) ? p.Name : p.ShortName + ", " + p.Name;
                sb.AppendLine("| `" + flag + "` | " + p.Type + " | " + EscapeCell(p.Summary) + " | "
                    + EscapeCell(p.EnvironmentBinding ?? "—") + " | " + EscapeCell(p.Example ?? "—") + " |");
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>示例帮助（Markdown / Man）。</summary>
    public static string RenderExamples(JccProtocol protocol, HelpFormat format) {
        var examples = new List<(string Description, string Text)>();
        foreach (var example in protocol.Root.Examples ?? [])
            examples.Add((example.Description, example.CommandLine.Value));
        foreach (var p in protocol.Root.Parameters ?? []) {
            if (!string.IsNullOrEmpty(p.Example))
                examples.Add((p.Summary, p.Example ?? string.Empty));
        }
        var sb = new StringBuilder();
        if (format == HelpFormat.Man) {
            sb.AppendLine(".SH EXAMPLES");
            foreach (var (description, text) in examples) {
                sb.AppendLine(".TP");
                sb.AppendLine(".B " + EscapeMan(description));
                sb.AppendLine(".nf");
                sb.AppendLine(EscapeMan(text));
                sb.AppendLine(".fi");
            }
            return sb.ToString();
        }
        sb.AppendLine("## 使用示例");
        sb.AppendLine();
        foreach (var (description, text) in examples)
            sb.AppendLine("- " + description + ": `" + text + "`");
        sb.AppendLine();
        return sb.ToString();
    }

    /// <summary>帮助概览（Text / Markdown / Man）。Text 供兄弟 exe 根 `--help` 直接投影。</summary>
    public static string RenderOverview(JccProtocol protocol, HelpFormat format) {
        if (format == HelpFormat.Text)
            return RenderTextOverview(protocol);
        var sb = new StringBuilder();
        if (format == HelpFormat.Man) {
            sb.AppendLine(".TH " + EscapeMan(protocol.Exe.Name.ToUpperInvariant()) + " 1");
            sb.AppendLine(".SH NAME");
            sb.AppendLine(EscapeMan(protocol.Exe.Name + " \\- " + protocol.Exe.Summary));
            sb.AppendLine(".SH SYNOPSIS");
            sb.AppendLine(".B " + EscapeMan(protocol.Exe.Name));
            sb.AppendLine("[options] [command]");
            sb.AppendLine(RenderOptions(protocol, HelpFormat.Man).TrimEnd());
            sb.AppendLine(".SH COMMANDS");
            foreach (var entry in SubCommandEntries(protocol).Where(static e => !e.IsAlias))
                sb.AppendLine(".TP\n.B " + EscapeMan(entry.Name) + "\n" + EscapeMan(entry.Description));
            sb.AppendLine(".SH ENVIRONMENT");
            foreach (var env in (protocol.EnvVars ?? []).Where(static e => !string.IsNullOrEmpty(e.Category)))
                sb.AppendLine(".TP\n.B " + EscapeMan(env.Name) + "\n" + EscapeMan(env.Summary ?? string.Empty));
            sb.AppendLine(".SH EXIT STATUS");
            foreach (var code in protocol.ExitCodes ?? [])
                sb.AppendLine(".TP\n.B " + code.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n" + EscapeMan(code.Summary));
            AppendConfigSection(sb, protocol, HelpFormat.Man);
            return sb.ToString();
        }
        sb.AppendLine("# " + protocol.Exe.Name + " — " + protocol.Exe.Summary);
        sb.AppendLine();
        sb.AppendLine("用法: `" + protocol.Exe.Name + " [选项] [子命令] [参数]`");
        sb.AppendLine();
        sb.AppendLine(RenderOptions(protocol, HelpFormat.Markdown).TrimEnd());
        sb.AppendLine();
        sb.AppendLine("## 子命令");
        sb.AppendLine();
        foreach (var group in SubCommandEntries(protocol).Where(static e => !e.IsAlias).GroupBy(static e => e.Category).OrderBy(static g => g.Key)) {
            sb.AppendLine("### " + group.Key);
            sb.AppendLine();
            foreach (var entry in group)
                sb.AppendLine("- `" + entry.Name + "` — " + entry.Description);
            sb.AppendLine();
        }
        sb.AppendLine("## 环境变量");
        sb.AppendLine();
        foreach (var env in (protocol.EnvVars ?? []).Where(static e => !string.IsNullOrEmpty(e.Category)).GroupBy(static e => e.Category ?? string.Empty).OrderBy(static g => g.Key)) {
            sb.AppendLine("### " + env.Key);
            sb.AppendLine();
            foreach (var item in env)
                sb.AppendLine("- `" + item.Name + "` — " + (item.Summary ?? string.Empty));
            sb.AppendLine();
        }
        sb.AppendLine("## 退出码");
        sb.AppendLine();
        sb.AppendLine("| 退出码 | 含义 |");
        sb.AppendLine("|---|---|");
        foreach (var code in protocol.ExitCodes ?? [])
            sb.AppendLine("| " + code.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + " | " + EscapeCell(code.Summary) + " |");
        sb.AppendLine();
        AppendConfigSection(sb, protocol, HelpFormat.Markdown);
        return sb.ToString();
    }

    /// <summary>按路由渲染命令子树概览；根返回概览；协议中命中的节点（含无参叶子）统一走协议渲染；未知路由在查找阶段返回 null 交回旧帮助。</summary>
    public static string? RenderCommand(JccProtocol protocol, string? route, HelpFormat format) {
        var segments = (route ?? string.Empty)
            .Split([' ', '\t', '/', '.'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var node = protocol.Root;
        var path = new List<string>();
        var start = segments.Length > 0 && string.Equals(segments[0], protocol.Root.Name, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        for (var i = start; i < segments.Length; i++) {
            var child = FindSubCommand(node, segments[i]);
            if (child is null)
                return null;
            node = child;
            path.Add(child.Name);
        }
        if (node == protocol.Root)
            return RenderOverview(protocol, format);
        var displayName = protocol.Exe.Name + " " + string.Join(" ", path);
        return format switch {
            HelpFormat.Man => RenderManCommand(node, displayName),
            HelpFormat.Markdown => RenderMarkdownCommand(node, displayName),
            _ => RenderTextCommand(node, displayName),
        };
    }

    private static CommandNode? FindSubCommand(CommandNode node, string segment) {
        foreach (var child in node.SubCommands ?? []) {
            if (string.Equals(child.Name, segment, StringComparison.OrdinalIgnoreCase)
                || string.Equals(child.Id, segment, StringComparison.OrdinalIgnoreCase))
                return child;
            foreach (var alias in child.Aliases ?? []) {
                if (string.Equals(alias.Name, segment, StringComparison.OrdinalIgnoreCase))
                    return child;
            }
        }
        return null;
    }

    private static string RenderTextCommand(CommandNode node, string displayName, string? displaySummary = null) {
        var sb = new StringBuilder(1024);
        sb.AppendLine(displayName + " — " + (displaySummary ?? node.Summary));
        sb.AppendLine();
        var hasSubCommands = (node.SubCommands ?? []).Length > 0;
        sb.AppendLine("用法: " + displayName + " [选项]" + (hasSubCommands ? " [子命令]" : ""));

        var options = (node.Parameters ?? []).Where(static p => p.Early != true).ToArray();
        if (options.Length > 0) {
            sb.AppendLine();
            sb.AppendLine("选项:");
            var rows = options.Select(static p => (Flag: FormatTextFlag(p), Summary: FormatTextSummary(p))).ToArray();
            var width = rows.Max(static r => r.Flag.Length);
            foreach (var (flag, summary) in rows)
                sb.AppendLine("  " + flag.PadRight(width) + "  " + summary);
        }

        var subCommands = (node.SubCommands ?? []).Where(static c => c.Deprecated != true).ToArray();
        if (subCommands.Length > 0) {
            sb.AppendLine();
            sb.AppendLine("子命令:");
            var width = subCommands.Max(static c => c.Name.Length);
            foreach (var command in subCommands) {
                var aliases = command.Aliases is { Length: > 0 }
                    ? " (" + string.Join(", ", command.Aliases.Select(static a => a.Name)) + ")"
                    : "";
                sb.AppendLine("  " + (command.Name + aliases).PadRight(width + aliases.Length) + "  " + command.Summary);
            }
        }

        var examples = node.Examples ?? [];
        if (examples.Length > 0) {
            sb.AppendLine();
            sb.AppendLine("示例:");
            foreach (var example in examples)
                sb.AppendLine("  " + example.Description + ": " + example.CommandLine.Value);
        }
        return sb.ToString();
    }

    private static string RenderMarkdownCommand(CommandNode node, string displayName) {
        var sb = new StringBuilder(1024);
        sb.AppendLine("# " + displayName + " — " + node.Summary);
        sb.AppendLine();
        var hasSubCommands = (node.SubCommands ?? []).Length > 0;
        sb.AppendLine("用法: `" + displayName + " [选项]" + (hasSubCommands ? " [子命令]" : "") + "`");
        sb.AppendLine();
        var options = (node.Parameters ?? []).Where(static p => p.Early != true).ToArray();
        if (options.Length > 0) {
            sb.AppendLine("## 选项");
            sb.AppendLine();
            sb.AppendLine("| 参数 | 类型 | 说明 |");
            sb.AppendLine("|---|---|---|");
            foreach (var p in options) {
                var flag = string.IsNullOrEmpty(p.ShortName) ? p.Name : p.ShortName + ", " + p.Name;
                sb.AppendLine("| `" + flag + "` | " + TypeLabel(p.Type) + " | " + EscapeCell(p.Summary) + " |");
            }
            sb.AppendLine();
        }
        var subCommands = (node.SubCommands ?? []).Where(static c => c.Deprecated != true).ToArray();
        if (subCommands.Length > 0) {
            sb.AppendLine("## 子命令");
            sb.AppendLine();
            foreach (var command in subCommands) {
                var aliases = command.Aliases is { Length: > 0 }
                    ? "（别名: " + string.Join(", ", command.Aliases.Select(static a => "`" + a.Name + "`")) + "）"
                    : "";
                sb.AppendLine("- `" + command.Name + "` — " + command.Summary + aliases);
            }
            sb.AppendLine();
        }
        var examples = node.Examples ?? [];
        if (examples.Length > 0) {
            sb.AppendLine("## 示例");
            sb.AppendLine();
            foreach (var example in examples)
                sb.AppendLine("- " + example.Description + ": `" + example.CommandLine.Value + "`");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string RenderManCommand(CommandNode node, string displayName) {
        var sb = new StringBuilder(1024);
        sb.AppendLine(".TH " + EscapeMan(displayName.ToUpperInvariant()) + " 1");
        sb.AppendLine(".SH NAME");
        sb.AppendLine(EscapeMan(displayName + " \\- " + node.Summary));
        sb.AppendLine(".SH SYNOPSIS");
        sb.AppendLine(".B " + EscapeMan(displayName) + " [options]" + ((node.SubCommands ?? []).Length > 0 ? " [command]" : ""));
        var options = (node.Parameters ?? []).Where(static p => p.Early != true).ToArray();
        if (options.Length > 0) {
            sb.AppendLine(".SH OPTIONS");
            foreach (var p in options) {
                var flag = string.IsNullOrEmpty(p.ShortName) ? p.Name : p.ShortName + ", " + p.Name;
                sb.AppendLine(".TP");
                sb.AppendLine(".B " + EscapeMan(flag));
                sb.AppendLine(EscapeMan(FormatTextSummary(p)));
            }
        }
        var subCommands = (node.SubCommands ?? []).Where(static c => c.Deprecated != true).ToArray();
        if (subCommands.Length > 0) {
            sb.AppendLine(".SH COMMANDS");
            foreach (var command in subCommands)
                sb.AppendLine(".TP\n.B " + EscapeMan(command.Name) + "\n" + EscapeMan(command.Summary));
        }
        var examples = node.Examples ?? [];
        if (examples.Length > 0) {
            sb.AppendLine(".SH EXAMPLES");
            foreach (var example in examples) {
                sb.AppendLine(".TP");
                sb.AppendLine(".B " + EscapeMan(example.Description));
                sb.AppendLine(".nf");
                sb.AppendLine(EscapeMan(example.CommandLine.Value));
                sb.AppendLine(".fi");
            }
        }
        return sb.ToString();
    }

    private static string RenderTextOverview(JccProtocol protocol) {
        var body = RenderTextCommand(protocol.Root, protocol.Exe.Name, protocol.Exe.Summary);
        if (!HasConfigEntries(protocol))
            return body;
        return body.TrimEnd() + Environment.NewLine + Environment.NewLine + RenderConfig(protocol, HelpFormat.Text);
    }

    /// <summary>协议是否登记了配置项（无配置的 exe 根帮助不输出空配置章节）。</summary>
    private static bool HasConfigEntries(JccProtocol protocol) =>
        ProtocolConfigProjector.Flatten(protocol).Length > 0;

    /// <summary>有配置项时向概览追加同源配置章节（Markdown / Man）；无配置不追加。</summary>
    private static void AppendConfigSection(StringBuilder sb, JccProtocol protocol, HelpFormat format) {
        if (!HasConfigEntries(protocol))
            return;
        sb.AppendLine(RenderConfig(protocol, format).TrimEnd());
        sb.AppendLine();
    }

    private static string FormatTextFlag(Parameter parameter) {
        var flag = string.IsNullOrEmpty(parameter.ShortName) ? parameter.Name : parameter.ShortName + ", " + parameter.Name;
        if (parameter.Type != ProtocolValueType.Bool)
            flag += " <" + TypeLabel(parameter.Type) + ">";
        if (parameter.Required)
            flag += " [必填]";
        if (parameter.Repeatable)
            flag += " [可重复]";
        return flag;
    }

    private static string FormatTextSummary(Parameter parameter) {
        var summary = parameter.Summary;
        if (parameter.EnumValues is { Length: > 0 })
            summary += " 可选: " + string.Join("/", parameter.EnumValues);
        if (!string.IsNullOrEmpty(parameter.DefaultValue))
            summary += "（默认: " + parameter.DefaultValue + "）";
        return summary;
    }

    private static string TypeLabel(ProtocolValueType type) => type switch {
        ProtocolValueType.String => "string",
        ProtocolValueType.Int => "int",
        ProtocolValueType.Bool => "bool",
        ProtocolValueType.Float => "float",
        ProtocolValueType.EnumType => "enum",
        ProtocolValueType.ObjectRef => "objectId",
        _ => type.ToString(),
    };

    private static string RenderSubCommandsStructured(
        SubCommandEntry[] entries, string? topic, Func<string, bool>? isEnabled, HelpFormat format) {
        var sb = new StringBuilder();
        var trimmed = topic?.Trim() ?? string.Empty;
        var byName = entries.ToDictionary(static e => e.Name, StringComparer.OrdinalIgnoreCase);
        if (trimmed.Length > 0 && byName.TryGetValue(trimmed, out var one)) {
            if (format == HelpFormat.Man) {
                sb.AppendLine(".SH " + EscapeMan(one.Name.ToUpperInvariant()));
                sb.AppendLine(EscapeMan(one.Description));
                if (one.IsAlias && one.AliasOf is not null) sb.AppendLine("别名 of: " + EscapeMan(one.AliasOf));
                if (one.Example is not null) sb.AppendLine(".nf\n" + EscapeMan(one.Example) + "\n.fi");
            } else {
                sb.AppendLine("## `" + one.Name + "` — " + one.Description);
                if (one.IsDeprecated) sb.AppendLine();
                if (one.IsDeprecated) sb.AppendLine("> 已废弃");
                if (one.IsAlias && one.AliasOf is not null) sb.AppendLine("别名 of: `" + one.AliasOf + "`");
                if (one.Example is not null) {
                    sb.AppendLine();
                    sb.AppendLine("```");
                    sb.AppendLine(one.Example);
                    sb.AppendLine("```");
                }
            }
            return sb.ToString();
        }
        var category = trimmed.Length > 0 && entries.Any(e => string.Equals(e.Category, trimmed, StringComparison.OrdinalIgnoreCase))
            ? trimmed : null;
        var visible = entries.Where(e => !e.IsAlias && (isEnabled is null || isEnabled(e.Name))).ToArray();
        if (format == HelpFormat.Man) {
            sb.AppendLine(".SH COMMANDS");
            foreach (var e in visible.Where(e => category is null || string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase)))
                sb.AppendLine(".TP\n.B " + EscapeMan(e.Name) + "\n" + EscapeMan(e.Description));
        } else {
            sb.AppendLine(category is null ? "## 子命令分类" : "## " + category);
            sb.AppendLine();
            foreach (var e in visible.Where(e => category is null || string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase))) {
                if (category is null) sb.AppendLine("- **" + e.Category + "**: " + e.Name);
                else sb.AppendLine("- `" + e.Name + "` — " + e.Description);
            }
        }
        return sb.ToString();
    }

    private static string EscapeCell(string text) => text.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");

    private static string EscapeMan(string text) => text.Replace("\\", "\\\\").Replace("-", "\\-");

    /// <summary>子命令/环境变量/退出码通用目录条目。</summary>
    public sealed record SubCommandEntry(
        string Name, string Description, string Category, string? Example, bool IsAlias, string? AliasOf, bool IsDeprecated);

    /// <summary>旧版 Text 布局兼容目录渲染（与改造前生成器输出逐字一致）。</summary>
    private sealed class CatalogHelp {
        private readonly SubCommandEntry[] _entries;
        private readonly Dictionary<string, SubCommandEntry> _byCommand;
        private readonly string _defaultCategoriesHint;
        private readonly string _defaultCategoryHint;

        public CatalogHelp(SubCommandEntry[] entries, string defaultCategoriesHint, string defaultCategoryHint) {
            _entries = entries;
            _byCommand = entries.ToDictionary(static e => e.Name, StringComparer.OrdinalIgnoreCase);
            _defaultCategoriesHint = defaultCategoriesHint;
            _defaultCategoryHint = defaultCategoryHint;
        }

        private static bool IsVisible(SubCommandEntry e, Func<string, bool>? isEnabled)
            => isEnabled is null || isEnabled(e.IsAlias ? (e.AliasOf ?? e.Name) : e.Name);

        public string Categories(Func<string, bool>? isEnabled, string? hint = null) {
            var sb = new StringBuilder(1024);
            foreach (var cat in _entries.Where(e => !e.IsAlias && IsVisible(e, isEnabled)).GroupBy(e => e.Category).OrderBy(g => g.Key))
                sb.AppendLine($"  {cat.Key} ({cat.Count()} 个)");
            sb.AppendLine();
            sb.Append(hint ?? _defaultCategoriesHint);
            return sb.ToString();
        }

        public string ByCategory(string category, Func<string, bool>? isEnabled, string? hint) {
            var entries = _entries
                .Where(e => !e.IsAlias && IsVisible(e, isEnabled) && string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (entries.Count == 0)
                return $"未知分类: {category}\n\n可用分类:\n{Categories(isEnabled, hint)}";
            var sb = new StringBuilder(2048);
            sb.AppendLine($"{category}:");
            sb.AppendLine();
            foreach (var e in entries) {
                var dep = e.IsDeprecated ? " [已废弃]" : "";
                sb.AppendLine($"  {e.Name,-30} {e.Description}{dep}");
            }
            sb.AppendLine();
            sb.Append(hint ?? _defaultCategoryHint);
            return sb.ToString();
        }

        public string ByCommand(string name, Func<string, bool>? isEnabled) {
            if (!_byCommand.TryGetValue(name, out var entry))
                return $"未知命令: {name}\n\n可用分类:\n{Categories(isEnabled)}";
            if (!IsVisible(entry, isEnabled))
                return $"命令 '{entry.Name}' 未在当前 profile 启用（cli-commands 消费点未声明该节点）\n\n可用分类:\n{Categories(isEnabled)}";
            var sb = new StringBuilder(512);
            sb.AppendLine($"{entry.Name} — {entry.Description}");
            if (entry.IsDeprecated) sb.AppendLine("[已废弃]");
            if (entry.IsAlias && entry.AliasOf is not null) sb.AppendLine($"别名 of: {entry.AliasOf}");
            if (entry.Example is not null) {
                sb.AppendLine();
                sb.AppendLine("示例:");
                sb.AppendLine($"  {entry.Example}");
            }
            return sb.ToString();
        }

        public string Help(string topic, Func<string, bool>? isEnabled, string? hint) {
            var trimmed = topic.Trim();
            if (_entries.Any(e => string.Equals(e.Category, trimmed, StringComparison.OrdinalIgnoreCase) && IsVisible(e, isEnabled)))
                return ByCategory(trimmed, isEnabled, hint);
            return ByCommand(trimmed, isEnabled);
        }
    }
}
