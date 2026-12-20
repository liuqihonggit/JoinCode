namespace JoinCode.CliCommands;

/// <summary>
/// 斜杠命令直调执行器 — jcc slash_call &lt;cmd&gt; &lt;argsJson&gt;
/// <para>ADR: 0069 — 全量暴露，所有斜杠命令都可直调，通过 ISlashCommandRegistry 路由。</para>
/// </summary>
internal static class SlashCallExecutor {
    /// <summary>执行斜杠命令直调：解析命令名与参数 JSON，通过注册表路由到对应命令并执行。</summary>
    public static async Task<int?> ExecuteAsync(string[] args, CancellationToken ct) {
        var unknownError = FlatSubCommandRouter.DetectUnknownOptions(args, CliArgCliOptionConstants.AllOptionNames, ToolCallArgCliOptionConstants.AllOptionNames);
        if (unknownError is not null) {
            TerminalHelper.WriteError(unknownError);
            return 1;
        }
        var cmdName = FlatSubCommandRouter.GetPositional(args, 0);
        if (string.IsNullOrEmpty(cmdName)) {
            WriteSlashCallUsage();
            return 1;
        }
        var (parsedName, inlineArgs) = SplitInlineArgs(cmdName);
        cmdName = JoinCode.Abstractions.Tools.CliArgNormalizer.NormalizeNodeName(parsedName);
        if (!AuthorizeResumeOption(args)) return 1;
        var argsJson = await ResolveArgsJsonAsync(args, inlineArgs, ct).ConfigureAwait(false);
        if (argsJson is null) return 1;
        return await McpCliCommand.WithHostAsync(
            services => ExecuteWithServicesAsync(services, cmdName, argsJson, args, ct), ct: ct).ConfigureAwait(false);
    }

    private static void WriteSlashCallUsage() {
        TerminalHelper.WriteError("用法: jcc slash_call <cmd> [key=value ... | <argsJson> | --args-file <path> | --args-stdin]");
        TerminalHelper.WriteError("示例: jcc slash_call compact level=2");
        TerminalHelper.WriteError("示例: jcc slash_call compact '{\"level\":2}'");
    }

    private static (string Name, string? InlineArgs) SplitInlineArgs(string raw) {
        // 用户会连参数一起粘进来（jcc slash_call "/statusline off" / "/add-dir D:/other"）：
        // 必须先按首个空格切出内联参数，再归一化命令名——否则 NormalizeNodeName 会把整串当路径取末段。
        var spaceIndex = raw.IndexOf(' ', StringComparison.Ordinal);
        return spaceIndex > 0 ? (raw[..spaceIndex], raw[(spaceIndex + 1)..].Trim()) : (raw, null);
    }

    private static bool AuthorizeResumeOption(string[] args) {
        if (FlatSubCommandRouter.GetOptionValue(args, "--resume") is null && FlatSubCommandRouter.GetOptionValue(args, "-r") is null) return true;
        var resumeDecision = CliBaseToolAuthorization.Authorize(CliLauncherPolicyCatalog.SlashCall, CliLauncherPolicyCatalog.Resume);
        if (resumeDecision.Allowed) return true;
        TerminalHelper.WriteError("[CLI-AUTH] denied");
        TerminalHelper.WriteError($"launcher: jcc slash_call --resume");
        TerminalHelper.WriteError($"layer: {resumeDecision.Layer}");
        TerminalHelper.WriteError($"reason: {resumeDecision.Reason}");
        return false;
    }

    private static async Task<int> ExecuteWithServicesAsync(
        IServiceProvider services, string cmdName, string argsJson, string[] args, CancellationToken ct) {
        var registry = services.GetService<ISlashCommandRegistry>();
        if (registry is null) {
            TerminalHelper.WriteError("斜杠命令注册表未注册");
            return 1;
        }
        // DSG069：canonical snake_case（add_dir）与斜杠原生命令 kebab（add-dir）互为别名。
        var command = registry.GetCommand(cmdName) ?? registry.GetCommand(cmdName.Replace('_', '-'));
        if (command is null) {
            WriteUnknownCommand(cmdName, registry);
            return 1;
        }
        var canonicalName = command.Name.TrimStart('/');
        var authorizationArguments = BuildAuthorizationArguments(argsJson);
        if (authorizationArguments is null) {
            TerminalHelper.WriteError("斜杠命令参数必须是 JSON 对象或 key=value 形式（由 jcc slash_call 的参数格式层拦截）。");
            TerminalHelper.WriteError("正确写法: jcc slash_call compact level=2 或 jcc slash_call compact '{\"level\":2}'");
            return 1;
        }
        if (!await AuthorizeSlashCallAsync(canonicalName, cmdName, authorizationArguments, ct).ConfigureAwait(false)) return 1;
        var resumeSessionId = FlatSubCommandRouter.GetOptionValue(args, "--resume") ?? FlatSubCommandRouter.GetOptionValue(args, "-r");
        if (!ValidateSlashCommandArgs(canonicalName, argsJson)) return 1;
        var context = new ChatCommandContext {
            Arguments = argsJson, CancellationToken = ct, Services = services, SessionId = resumeSessionId ?? string.Empty,
        };
        await command.ExecuteAsync(context).ConfigureAwait(false);
        return 0;
    }

    private static void WriteUnknownCommand(string cmdName, ISlashCommandRegistry registry) {
        var suggestions = LlmJsonHelper.SuggestToolNames(cmdName, registry.GetAllCommands().Keys);
        var hint = suggestions.Count > 0
            ? $"未找到斜杠命令: /{cmdName}。是否想用: {string.Join(", ", suggestions.Select(static s => "/" + s))}?（用 jcc slash_list 查看所有命令）"
            : $"未找到斜杠命令: /{cmdName}（用 jcc slash_list 查看所有命令）";
        TerminalHelper.WriteError(hint);
    }

    private static async Task<bool> AuthorizeSlashCallAsync(
        string canonicalName, string cmdName, Dictionary<string, string> authorizationArguments, CancellationToken ct) {
        var pipeName = Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.PipeVariable);
        var authorization = string.IsNullOrWhiteSpace(pipeName)
            ? CliAuthorizationDecision.Allow("Host.Manual")
            : await CliGroupToolAuthorization.AuthorizeAsync("slash", canonicalName, authorizationArguments, ct).ConfigureAwait(false);
        if (authorization.Allowed) return true;
        TerminalHelper.WriteError(
            $"[CLI-AUTH] denied | command: /{cmdName} | layer: {authorization.Layer} | reason: {authorization.Reason}"
            + " | 正确写法: 只调用当前职责范围内的斜杠命令与已声明参数，或改用 jcc tool call slash <命令>");
        return false;
    }

    private static bool ValidateSlashCommandArgs(string canonicalName, string argsJson) {
        var schemaError = SlashCommandArgValidator.Validate(canonicalName, argsJson, new GeneratedSlashCommandSchemaCatalog().GetSchema(canonicalName));
        if (schemaError is null) return true;
        TerminalHelper.WriteError(schemaError);
        return false;
    }

    /// <summary>
    /// 把已解析的参数 JSON 转成授权判定用的扁平字典 — 只取顶层参数名与值摘要，
    /// 供 slash 策略的参数白名单判定；非对象 JSON 返回 null（无法证明参数已登记）。
    /// </summary>
    private static Dictionary<string, string>? BuildAuthorizationArguments(string argsJson) {
        if (string.IsNullOrWhiteSpace(argsJson)) {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
        try {
            using var document = JsonDocument.Parse(argsJson);
            if (document.RootElement.ValueKind is not JsonValueKind.Object) {
                return null;
            }
            var arguments = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject()) {
                arguments[property.Name] = property.Value.ValueKind is JsonValueKind.String
                    ? property.Value.GetString() ?? ""
                    : property.Value.GetRawText();
            }
            return arguments;
        } catch (JsonException) {
            return null;
        }
    }

    /// <summary>
    /// 解析 slash_call 参数为 JSON 字符串 — 支持 key=value / JSON 字符串 / 裸文本 / --args-file / --args-stdin。
    /// <para>仿 mcp_call 的 ExecuteMcpCallAsync 参数分发: 位置参数第二个以 { 开头视为 JSON,否则视为 key=value 数组。</para>
    /// <para>裸文本（不含 '='、不以 { 开头）按斜杠命令的原始参数原样传入——<c>/statusline off</c>、<c>/hooks add X Y</c>
    /// 这类命令的参数本来就是整串文本，强行要求 key=value 会把最自然的写法变成报错。</para>
    /// <para>优先级: key=value / argsJson(位置) > 命令行内联参数 > argsFile > argsStdin(与 mcp_call 一致)。</para>
    /// </summary>
    private static async Task<string?> ResolveArgsJsonAsync(string[] args, string? inlineArgs, CancellationToken ct) {
        var argsFile = FlatSubCommandRouter.GetOptionValue(args, ToolCallArgCliOptionConstants.ArgsFileLongName);
        var argsStdin = FlatSubCommandRouter.HasFlag(args, ToolCallArgCliOptionConstants.ArgsStdinLongName);

        // `--args-file` 写在最后时 GetOptionValue 取不到值，旧实现静默忽略、命令照常空参执行
        if (FlatSubCommandRouter.HasFlag(args, ToolCallArgCliOptionConstants.ArgsFileLongName)
            && string.IsNullOrEmpty(argsFile)) {
            TerminalHelper.WriteError("--args-file 缺少参数值");
            TerminalHelper.WriteError("用法: jcc slash_call <cmd> --args-file <path>");
            return null;
        }

        if (argsStdin) {
            await using var stream = System.Console.OpenStandardInput();
            await using var ms = new System.IO.MemoryStream();
            await stream.CopyToAsync(ms, ct).ConfigureAwait(false);
            var bytes = ms.ToArray();
            var offset = 0;
            while (bytes.Length - offset >= 3 && bytes[offset] == 0xEF && bytes[offset + 1] == 0xBB && bytes[offset + 2] == 0xBF)
                offset += 3;
            return System.Text.Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset);
        }

        if (!string.IsNullOrEmpty(argsFile)) {
            // 直接把 File.ReadAllTextAsync 的异常抛到顶层会显示 .NET 原文
            // （Could not find file …）+「致命错误」，脚本与人都读不懂
            if (!System.IO.File.Exists(argsFile)) {
                TerminalHelper.WriteError($"参数文件不存在: {argsFile}");
                return null;
            }
            try {
                return await System.IO.File.ReadAllTextAsync(argsFile, ct).ConfigureAwait(false);
            } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) {
                TerminalHelper.WriteError($"无法读取参数文件: {argsFile}（{ex.Message}）");
                return null;
            }
        }

        if (!string.IsNullOrEmpty(inlineArgs))
            return BuildRawArgsJson(inlineArgs);

        var allPositional = FlatSubCommandRouter.GetAllPositional(args, 0);
        if (allPositional is null or { Length: <= 1 })
            return string.Empty;

        if (allPositional[1].StartsWith("{"))
            return allPositional[1];

        // 斜杠命令的参数是整串原始文本：不含 '=' 就按原样传，不逼用户写 key=value。
        if (!allPositional[1].Contains('=', StringComparison.Ordinal))
            return BuildRawArgsJson(string.Join(" ", allPositional[1..]));

        return await BuildArgsJsonFromKeyValueAsync(allPositional[1..]).ConfigureAwait(false);
    }

    /// <summary>把裸文本参数包成 <c>{"args": "..."}</c>，让 ChatCommandBase 取值后还原成与 TUI 手输一致的整串。</summary>
    private static string BuildRawArgsJson(string text) {
        var dict = new Dictionary<string, JsonElement> {
            ["args"] = JsonSerializer.SerializeToElement(text, SlashCommandJsonContext.Default.String)
        };
        return JsonSerializer.Serialize(dict, SlashCommandJsonContext.Default.DictionaryStringJsonElement);
    }

    /// <summary>
    /// 将 key=value 键值对数组组装成 JSON 对象字符串。
    /// <para>复用 McpCliCommand.ParseValueToJsonElementAsync 做类型推断(int/double/bool/null/JSON/字符串),</para>
    /// <para>用 Dictionary&lt;string, JsonElement&gt; + JsonSerializer.Serialize 构建 JSON(自动转义 key)。</para>
    /// <para>返回 null 表示格式错误(已输出 Rust 风格报错)。</para>
    /// </summary>
    internal static async Task<string?> BuildArgsJsonFromKeyValueAsync(string[] kvArgs) {
        var dict = new Dictionary<string, JsonElement>();
        foreach (var kv in kvArgs) {
            var eqIdx = kv.IndexOf('=');
            if (eqIdx <= 0 || eqIdx == kv.Length - 1) {
                var detail = eqIdx <= 0 ? "缺少 '=' 分隔符" : "'=' 后面不能为空";
                TerminalHelper.WriteError(CliErrorCatalog.ArgInvalidKeyValueFormat(kv, detail).ToRustStyleString(kv));
                return null;
            }
            var key = kv[..eqIdx];
            var value = kv[(eqIdx + 1)..];
            var element = await McpCliCommand.ParseValueToJsonElementAsync(value, key).ConfigureAwait(false);
            dict[key] = element;
        }
        return JsonSerializer.Serialize(dict, SlashCommandJsonContext.Default.DictionaryStringJsonElement);
    }
}

/// <summary>斜杠命令 JSON 序列化上下文</summary>
[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
[JsonSerializable(typeof(string))]
internal sealed partial class SlashCommandJsonContext : JsonSerializerContext;

/// <summary>
/// 斜杠命令列表执行器 — jcc slash_list [--category &lt;cat&gt;] [--json]
/// <para>从 GeneratedSlashCommandCatalog 获取命令清单，按分类分组输出。</para>
/// </summary>
internal static class SlashListExecutor {
    /// <summary>列出所有斜杠命令：按分类分组输出，支持 --category 过滤和 --json 结构化输出。</summary>
    public static Task<int?> ExecuteAsync(string[] args, CancellationToken ct) {
        var unknownError = FlatSubCommandRouter.DetectUnknownOptions(args, CliArgCliOptionConstants.AllOptionNames, McpListArgCliOptionConstants.AllOptionNames);
        if (unknownError is not null)
            return Task.FromResult<int?>(FlatSubCommandRouter.WriteUsageError(args, unknownError));
        var category = FlatSubCommandRouter.GetOptionValue(args, JccCliArgEnumConstants.Category);
        var json = FlatSubCommandRouter.ShouldOutputJson(args);

        var catalog = new GeneratedSlashCommandCatalog();
        var byCat = catalog.ByCategory;

        KeyValuePair<string, IReadOnlyList<SlashCommandMetadata>>[] selectedGroups;
        var categoryKey = string.IsNullOrEmpty(category) ? null : ResolveCategoryKey(category, byCat.Keys);
        if (!string.IsNullOrEmpty(category) && categoryKey is null) {
            WriteUnknownCategory(category, byCat.Keys, json);
            return Task.FromResult<int?>(1);
        }
        if (categoryKey is not null) {
            selectedGroups = [new(categoryKey, byCat[categoryKey])];
        } else {
            selectedGroups = byCat.OrderBy(g => g.Key).ToArray();
        }

        var visibleCommands = selectedGroups
            .SelectMany(g => g.Value.Where(c => !c.IsHidden))
            .ToList();

        if (json) {
            var items = visibleCommands.Select(c => new Cli.Output.CliSlashCommandListItem(c.Name, c.Description, c.Usage, c.Category, c.Aliases)).ToList();
            var envelope = Cli.Output.CliOutputEnvelope<System.Collections.Generic.List<Cli.Output.CliSlashCommandListItem>>.Success(items, new Cli.Output.CliOutputMeta { TotalCount = items.Count });
            System.Console.WriteLine(envelope.ToJsonString());
        } else {
            foreach (var g in selectedGroups) {
                var visible = g.Value.Where(c => !c.IsHidden).OrderBy(c => c.Name).ToList();
                if (visible.Count == 0) continue;
                TerminalHelper.WriteLine($"{TerminalColors.Info}{DisplayCategory(g.Key)}{AnsiStyleEnumConstants.Reset} ({visible.Count} 个):");
                foreach (var cmd in visible)
                    TerminalHelper.WriteLine($"  {cmd.Name,-30} {cmd.Description}");
                TerminalHelper.NewLine();
            }
            TerminalHelper.WriteLine($"总计: {visibleCommands.Count} 个命令");
        }

        return Task.FromResult<int?>(0);
    }

    /// <summary>分类显示名 — 目录里存英文键，展示统一用枚举中文值。</summary>
    private static string DisplayCategory(string key) =>
        Enum.TryParse<ChatCommandCategory>(key, ignoreCase: true, out var category) ? category.ToValue() : key;

    /// <summary>分类过滤解析 — 同时接受英文键（Agent）与中文显示名（智能体）。</summary>
    private static string? ResolveCategoryKey(string category, IEnumerable<string> keys) {
        var direct = keys.FirstOrDefault(key => string.Equals(key, category, StringComparison.OrdinalIgnoreCase));
        if (direct is not null) return direct;
        var parsed = ChatCommandCategoryExtensions.FromValue(category);
        if (parsed is null) return null;
        var english = parsed.Value.ToString();
        return keys.FirstOrDefault(key => string.Equals(key, english, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>未知分类 — JSON 模式返回结构化错误，文本模式写 stderr。</summary>
    private static void WriteUnknownCategory(string category, IEnumerable<string> availableKeys, bool json) {
        var available = availableKeys.Select(DisplayCategory).OrderBy(static key => key, StringComparer.OrdinalIgnoreCase);
        var message = $"未知分类: {category}。可用分类: {string.Join(", ", available)}";
        if (json) {
            System.Console.WriteLine(Cli.Output.CliOutputEnvelope.Fail(
                new Cli.Output.CliStructuredError("TOOL_ERROR", message, "用 jcc slash_list 查看全部命令分类")).ToString());
            return;
        }
        TerminalHelper.WriteError(message);
    }
}

/// <summary>
/// 斜杠命令参数 schema 查询执行器 — jcc slash_schema &lt;cmd&gt; [--json]
/// <para>从 GeneratedSlashCommandSchemaCatalog 获取参数 schema，和 mcp_schema 统一 ToolSchema 格式。</para>
/// <para>未声明 [ChatCommandArg] 的命令降级输出 ArgumentHint。</para>
/// </summary>
internal static class SlashSchemaExecutor {
    /// <summary>查询指定斜杠命令的参数 schema：输出结构化参数声明或降级参数提示。</summary>
    public static Task<int?> ExecuteAsync(string[] args, CancellationToken ct) {
        var unknownError = FlatSubCommandRouter.DetectUnknownOptions(args, CliArgCliOptionConstants.AllOptionNames);
        if (unknownError is not null)
            return Task.FromResult<int?>(FlatSubCommandRouter.WriteUsageError(args, unknownError));
        var cmdName = FlatSubCommandRouter.GetPositional(args, 0);
        if (string.IsNullOrEmpty(cmdName))
            return Task.FromResult<int?>(FlatSubCommandRouter.WriteUsageError(args, "用法: jcc slash_schema <cmd> [--format text]（默认输出 JSON）"));

        cmdName = JoinCode.Abstractions.Tools.CliArgNormalizer.NormalizeNodeName(cmdName);
        var json = FlatSubCommandRouter.ShouldOutputJson(args);

        var catalog = new GeneratedSlashCommandSchemaCatalog();
        var entry = catalog.GetEntry(cmdName);

        if (entry is null) {
            var commandCatalog = new GeneratedSlashCommandCatalog();
            var names = commandCatalog.ByCategory.Values
                .SelectMany(static list => list)
                .Select(static metadata => metadata.Name.TrimStart('/'))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            var suggestions = LlmJsonHelper.SuggestToolNames(cmdName, names);
            var suggestionText = suggestions.Count > 0
                ? $"是否想用: {string.Join(", ", suggestions.Select(static suggestion => "/" + suggestion))}?"
                : null;
            var message = suggestionText is null
                ? $"未找到斜杠命令: /{cmdName}"
                : $"未找到斜杠命令: /{cmdName}。{suggestionText}";
            if (json) {
                System.Console.WriteLine(Cli.Output.CliOutputEnvelope.Fail(
                    new Cli.Output.CliStructuredError("TOOL_ERROR", message, "用 jcc slash_list 查看所有命令")).ToString());
            } else {
                TerminalHelper.WriteError($"{message}（用 jcc slash_list 查看所有命令）");
            }
            return Task.FromResult<int?>(1);
        }

        if (entry.Schema is not null) {
            if (json) {
                System.Console.WriteLine(Cli.Output.CliOutputEnvelope<Abstractions.Tools.ToolSchema>.Success(entry.Schema, new Cli.Output.CliOutputMeta { TotalCount = 1 }).ToJsonString());
            } else {
                TerminalHelper.WriteLine($"命令: /{entry.CommandName}");
                TerminalHelper.WriteLine("参数 Schema:");
                System.Console.WriteLine(RelaxedJsonSerializer.Serialize(entry.Schema, ContractsJsonContext.Default));
            }
        } else {
            if (json) {
                System.Console.WriteLine(Cli.Output.CliOutputEnvelope<Cli.Output.CliSlashSchemaHintResult>.Success(new Cli.Output.CliSlashSchemaHintResult(cmdName, null, entry.ArgumentHint)).ToJsonString());
            } else {
                TerminalHelper.WriteLine($"命令: /{entry.CommandName}");
                var hint = !string.IsNullOrEmpty(entry.ArgumentHint)
                    ? $"参数提示: {entry.ArgumentHint}"
                    : "（未声明结构化参数 schema，使用 [ChatCommandArg] 特性声明以启用）";
                TerminalHelper.WriteLine(hint);
            }
        }

        return Task.FromResult<int?>(0);
    }

    /// <summary>分类显示名 — 目录里存英文键，展示统一用枚举中文值。</summary>
    private static string DisplayCategory(string key) =>
        Enum.TryParse<ChatCommandCategory>(key, ignoreCase: true, out var category) ? category.ToValue() : key;

    /// <summary>分类过滤解析 — 同时接受英文键（Agent）与中文显示名（智能体）。</summary>
    private static string? ResolveCategoryKey(string category, IEnumerable<string> keys) {
        var direct = keys.FirstOrDefault(key => string.Equals(key, category, StringComparison.OrdinalIgnoreCase));
        if (direct is not null) return direct;
        var parsed = ChatCommandCategoryExtensions.FromValue(category);
        if (parsed is null) return null;
        var english = parsed.Value.ToString();
        return keys.FirstOrDefault(key => string.Equals(key, english, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>未知分类 — JSON 模式返回结构化错误，文本模式写 stderr。</summary>
    private static void WriteUnknownCategory(string category, IEnumerable<string> availableKeys, bool json) {
        var available = availableKeys.Select(DisplayCategory).OrderBy(static key => key, StringComparer.OrdinalIgnoreCase);
        var message = $"未知分类: {category}。可用分类: {string.Join(", ", available)}";
        if (json) {
            System.Console.WriteLine(Cli.Output.CliOutputEnvelope.Fail(
                new Cli.Output.CliStructuredError("TOOL_ERROR", message, "用 jcc slash_list 查看全部命令分类")).ToString());
            return;
        }
        TerminalHelper.WriteError(message);
    }
}