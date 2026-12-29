namespace JoinCode.ChatCommands;

/// <summary>
/// /skills 命令 — 查看可用技能（内置技能 + 用户技能 + 自定义命令），支持列表浏览与详情查看。
/// <para>报错先浮顶：无效技能文件的加载错误先于技能列表输出，避免技能静默消失；未知技能名给出相近建议。</para>
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Skills, Description = "查看可用技能（内置 / 用户技能与自定义命令）", Usage = "/skills [list|info <skill-name>|--tag <标签>|--tags]", Category = ChatCommandCategory.Tools, IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "操作：list(列出技能) 或 info(查看技能详情)；--tag <标签> 按标签筛选（可重复表示同时具备），--tags 查看标签词表", Enum = new[] { "list", "info" })]
[ChatCommandArg("skill-name", Type = "string", Description = "技能名称,仅在 action=info 时使用")]
public sealed class SkillsCommand : IChatCommand {
    /// <summary>命令名称</summary>
    public string Name => ChatCommandNameEnumConstants.Skills;
    /// <summary>命令描述</summary>
    public string Description => "查看可用技能（内置 / 用户技能与自定义命令）";
    /// <summary>命令用法</summary>
    public string Usage => "/skills [list|info <skill-name>|--tag <标签>|--tags]";
    /// <summary>命令别名</summary>
    public string[] Aliases => new[] { "skill" };
    /// <summary>参数提示</summary>
    public string ArgumentHint => "[list|info <skill-name>|--tag <标签>|--tags]";
    /// <summary>是否隐藏命令</summary>
    public bool IsHidden => false;

    /// <summary>
    /// 异步执行 /skills 命令
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        if (!JccFeatureFlags.SkillCatalogEnabled) {
            return await ExecuteLegacyAsync(context).ConfigureAwait(false);
        }

        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length > 0 && ChatCommandBase.IsHelpFlag(args[0])) {
            WriteUsage();
            return ChatCommandResult.Continue();
        }

        if (args.Length > 0 && args[0].Equals("info", StringComparison.OrdinalIgnoreCase)) {
            if (args.Length == 2 && ChatCommandBase.IsHelpFlag(args[1])) {
                TerminalHelper.WriteLine("用法: /skills info <skill-name>");
                return ChatCommandResult.Continue();
            }
            if (args.Length > 2) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {args[2]}。用法: /skills info <skill-name>{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }
            await ShowSkillInfoAsync(context, args).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }

        // 无参默认就是列表；显式 list 是用户最自然的写法，不能报未知操作
        if (args.Length > 0 && args[0].Equals("list", StringComparison.OrdinalIgnoreCase)) {
            if (args.Length == 2 && ChatCommandBase.IsHelpFlag(args[1])) {
                TerminalHelper.WriteLine("用法: /skills list");
                return ChatCommandResult.Continue();
            }
            if (args.Length > 1) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {args[1]}。用法: /skills list{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }
            await ListSkillsAsync(context).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }

        if (args.Length > 0 && JccFeatureFlags.SkillTagDiscoveryEnabled && await TryHandleTagCommandAsync(context, args).ConfigureAwait(false)) {
            return ChatCommandResult.Continue();
        }

        // 拼错的子命令不能静默回退成列表：/skills infoo 会看起来执行成功，实际什么也没说明
        if (args.Length > 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知操作: {args[0]}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        await ListSkillsAsync(context).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private void WriteUsage() {
        TerminalHelper.WriteLine($"用法: {Usage}");
        TerminalHelper.WriteLine("可用操作: list, info <skill-name>");
        if (JccFeatureFlags.SkillCatalogEnabled && JccFeatureFlags.SkillTagDiscoveryEnabled) {
            TerminalHelper.WriteLine("按标签: --tag <标签> 筛选（可重复表示同时具备）、--tags 查看标签词表");
        }
    }

    /// <summary>
    /// 列出技能（交互式选择器；非交互回退纯文本）。
    /// <para>顺序固定为：无效技能报错（置顶）→ 技能列表（内置 / 用户 / 自定义命令）。</para>
    /// </summary>
    private static async Task ListSkillsAsync(ChatCommandContext context) {
        var (entries, issues) = await CollectSkillsAsync(context).ConfigureAwait(false);

        WriteLoadIssues(issues);

        if (entries.Count == 0) {
            WriteEmptyGuide();
            return;
        }

        // 交互模式：使用 Selector 组件
        if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            var selector = new Selector<SkillEntry>(
                "可用技能",
                [.. entries],
                e => "/" + e.Name,
                e => e.SearchText(),
                enableSearch: true);

            var result = await selector.ShowAsync(context.CancellationToken).ConfigureAwait(false);

            if (result.Cancelled || result.Selected is null) {
                TerminalHelper.WriteLine("已取消");
                return;
            }

            WriteSkillDetail(result.Selected);
            return;
        }

        // 非交互模式回退：纯文本列表
        TerminalHelper.WriteLine("=== 可用技能 ===\n");

        WriteGroup("内置技能", entries, s => s.Badge == "内置");
        WriteGroup("用户技能", entries, s => s.Badge == "用户");
        WriteGroup("自定义命令", entries, s => s.Badge == "自定义命令");

        TerminalHelper.WriteLine("使用 /skills info <skill-name> 查看详细信息");
    }

    private static void WriteLoadIssues(IReadOnlyList<JoinCode.Abstractions.Models.Skill.SkillLoadIssue> issues) {
        if (issues.Count == 0) return;

        TerminalHelper.WriteLine($"{TerminalColors.Error}⚠ {issues.Count} 个技能文件无法加载（已跳过；修复后重新运行 /skills）:{AnsiStyleEnumConstants.Reset}");
        foreach (var issue in issues) {
            TerminalHelper.WriteLine($"  ✗ {issue.FilePath}");
            foreach (var error in issue.Errors) {
                TerminalHelper.WriteLine($"      - {error}");
            }
        }
        TerminalHelper.WriteLine($"{TerminalColors.Muted}  修复提示: 参考 /skills info skill-creator 的 frontmatter 要求{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.NewLine();
    }

    private static void WriteEmptyGuide() {
        TerminalHelper.WriteLine("  当前无可用技能");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("  创建技能:");
        TerminalHelper.WriteLine("    项目级: .jcc/commands/<skill-name>.md");
        TerminalHelper.WriteLine("    用户级: ~/.jcc/commands/<skill-name>.md");
        TerminalHelper.WriteLine("    兼容: .claude/commands、.codex/commands、.trae/commands 同样会被加载");
        if (JccFeatureFlags.SkillCatalogEnabled) {
            TerminalHelper.WriteLine("  查看写法: /skills info skill-creator");
        }
    }

    private static void WriteGroup(string title, List<SkillEntry> entries, Func<SkillEntry, bool> predicate) {
        var group = entries.Where(predicate).ToList();
        if (group.Count == 0) return;

        TerminalHelper.WriteLine($"  [{title}] ({group.Count})");
        foreach (var entry in group) {
            var desc = string.IsNullOrEmpty(entry.Description) ? string.Empty : $" - {entry.Description}";
            TerminalHelper.WriteLine($"    /{entry.Name}{desc}");
            if (entry.Badge == "用户" && !string.IsNullOrEmpty(entry.SourcePath)) {
                TerminalHelper.WriteLine($"{TerminalColors.Muted}        {entry.SourcePath}{AnsiStyleEnumConstants.Reset}");
            }
        }
        TerminalHelper.NewLine();
    }

    /// <summary>显示技能详情（从选择器选择后调用）</summary>
    private static void WriteSkillDetail(SkillEntry entry) {
        TerminalHelper.WriteLine($"名称: {entry.Name}");
        if (!string.IsNullOrEmpty(entry.Description)) {
            TerminalHelper.WriteLine($"描述: {entry.Description}");
        }
        TerminalHelper.WriteLine($"来源: {entry.SourceLabel()}");
        if (entry.Definition is { } skill) {
            WriteSkillTags(skill);
            if (skill.AllowedTools.Count > 0) TerminalHelper.WriteLine($"允许工具: {string.Join(", ", skill.AllowedTools)}");
            TerminalHelper.WriteLine($"调用: /{entry.Name} 或让模型通过 skill 工具调用");
        }
        if (entry.Custom is { } custom) {
            TerminalHelper.WriteLine($"禁用模型调用: {(custom.DisableModelInvocation ? "是" : "否")}");
        }
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("内容预览:");
        var preview = entry.PreviewContent();
        var shown = preview.Length > 200 ? preview.SafeTruncate(200) : preview;
        TerminalHelper.WriteLine($"  {shown}");
    }

    private static async Task ShowSkillInfoAsync(ChatCommandContext context, string[] args) {
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /skills info <skill-name>{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /skills 查看全部可用技能{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var skillName = ChatCommandBase.Unquote(args[1]);
        var (entries, issues) = await CollectSkillsAsync(context).ConfigureAwait(false);

        WriteLoadIssues(issues);

        var match = entries.FirstOrDefault(e =>
            e.Name.Equals(skillName, StringComparison.OrdinalIgnoreCase) ||
            e.ShortName().Equals(skillName, StringComparison.OrdinalIgnoreCase));

        if (match is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知技能: {skillName}{AnsiStyleEnumConstants.Reset}");
            WriteSuggestions(skillName, entries);
            TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /skills 查看全部可用技能{AnsiStyleEnumConstants.Reset}");
            return;
        }

        WriteSkillDetail(match);
    }

    private static void WriteSuggestions(string skillName, List<SkillEntry> entries) {
        if (!JccFeatureFlags.SkillCatalogSuggestionsEnabled) return;

        var suggestions = JoinCode.Abstractions.Models.Skill.SkillNameSuggester.Suggest(skillName, entries.Select(e => e.Name), max: 3);
        if (suggestions.Count == 0) return;

        TerminalHelper.WriteLine($"{TerminalColors.Muted}你是不是要找: {string.Join("、", suggestions.Select(s => "/" + s))}{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>开态下处理 --tags / --tag；本方法负责时返回 true，否则返回 false 交回原有分支。</summary>
    private static async Task<bool> TryHandleTagCommandAsync(ChatCommandContext context, string[] args) {
        if (args[0].Equals("--tags", StringComparison.OrdinalIgnoreCase)) {
            if (args.Length > 1) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {args[1]}。用法: /skills --tags{AnsiStyleEnumConstants.Reset}");
                return true;
            }
            await ListTagsAsync(context).ConfigureAwait(false);
            return true;
        }

        if (!args[0].Equals("--tag", StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        if (!TryParseTagArgs(args, out var tags, out var error)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{error}{AnsiStyleEnumConstants.Reset}");
            return true;
        }
        await ListByTagAsync(context, tags).ConfigureAwait(false);
        return true;
    }

    private static bool TryParseTagArgs(string[] args, out List<string> tags, out string error) {
        tags = [];
        error = string.Empty;
        for (var i = 0; i < args.Length; i += 2) {
            if (!args[i].Equals("--tag", StringComparison.OrdinalIgnoreCase)) {
                error = $"未知参数: {args[i]}。用法: /skills --tag <标签>";
                return false;
            }
            if (i + 1 >= args.Length) {
                error = "缺少标签名。用法: /skills --tag <标签>";
                return false;
            }
            var normalized = JoinCode.Abstractions.Models.Skill.SkillTagVocabulary.Normalize(ChatCommandBase.Unquote(args[i + 1]));
            if (normalized is null) {
                error = "标签名不能为空。用法: /skills --tag <标签>";
                return false;
            }
            tags.Add(normalized);
        }
        return true;
    }

    private static async Task ListTagsAsync(ChatCommandContext context) {
        var (entries, issues) = await CollectSkillsAsync(context).ConfigureAwait(false);
        WriteLoadIssues(issues);

        var definitions = entries.Select(e => e.Definition).OfType<JoinCode.Abstractions.Models.Skill.SkillDefinition>();
        var vocabulary = JoinCode.Abstractions.Models.Skill.SkillTagVocabulary.Build(definitions);
        if (vocabulary.Count == 0) {
            TerminalHelper.WriteLine("当前没有技能声明标签");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}在 SKILL.md 的 frontmatter 写 tags: 标签1, 标签2；写法参考 /skills info skill-creator{AnsiStyleEnumConstants.Reset}");
            return;
        }

        TerminalHelper.WriteLine("=== 技能标签 ===\n");
        foreach (var item in vocabulary) {
            TerminalHelper.WriteLine($"  {item.Tag} ({item.Count})：{string.Join("、", item.SkillNames)}");
        }
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("使用 /skills --tag <标签> 按标签筛选");
    }

    private static async Task ListByTagAsync(ChatCommandContext context, List<string> requestedTags) {
        var (entries, issues) = await CollectSkillsAsync(context).ConfigureAwait(false);
        WriteLoadIssues(issues);

        var skills = entries.Select(e => e.Definition).OfType<JoinCode.Abstractions.Models.Skill.SkillDefinition>().ToList();
        var vocabularyTags = JoinCode.Abstractions.Models.Skill.SkillTagVocabulary.Build(skills).Select(v => v.Tag).ToList();
        var missing = requestedTags.Where(tag => !vocabularyTags.Contains(tag, StringComparer.Ordinal)).ToList();
        if (missing.Count > 0) {
            WriteUnknownTags(missing, vocabularyTags);
            return;
        }

        var matched = JoinCode.Abstractions.Models.Skill.SkillTagVocabulary.Filter(skills, requestedTags)
            .Select(s => s.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var filtered = entries.Where(e => e.Definition is not null && matched.Contains(e.Definition.Name)).ToList();
        if (filtered.Count == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}没有技能同时带标签: {string.Join("、", requestedTags)}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /skills --tags 查看全部标签{AnsiStyleEnumConstants.Reset}");
            return;
        }

        await ShowFilteredEntriesAsync(context, filtered, string.Join(" + ", requestedTags)).ConfigureAwait(false);
    }

    private static void WriteUnknownTags(IReadOnlyList<string> missing, IReadOnlyList<string> vocabularyTags) {
        foreach (var tag in missing) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知标签: {tag}{AnsiStyleEnumConstants.Reset}");
            if (!JccFeatureFlags.SkillCatalogSuggestionsEnabled) continue;
            var suggestions = JoinCode.Abstractions.Models.Skill.SkillTagVocabulary.Suggest(tag, vocabularyTags, max: 3);
            if (suggestions.Count > 0) {
                TerminalHelper.WriteLine($"{TerminalColors.Muted}你是不是要找: {string.Join("、", suggestions)}{AnsiStyleEnumConstants.Reset}");
            }
        }
        TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /skills --tags 查看全部标签{AnsiStyleEnumConstants.Reset}");
    }

    private static async Task ShowFilteredEntriesAsync(ChatCommandContext context, List<SkillEntry> filtered, string label) {
        if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            var selector = new Selector<SkillEntry>(
                $"按标签筛选: {label}",
                [.. filtered],
                e => "/" + e.Name,
                e => e.Badge + (string.IsNullOrEmpty(e.Description) ? string.Empty : " · " + e.Description),
                enableSearch: true);
            var result = await selector.ShowAsync(context.CancellationToken).ConfigureAwait(false);
            if (result.Cancelled || result.Selected is null) {
                TerminalHelper.WriteLine("已取消");
                return;
            }
            WriteSkillDetail(result.Selected);
            return;
        }

        TerminalHelper.WriteLine($"=== 按标签筛选: {label} ({filtered.Count}) ===\n");
        foreach (var entry in filtered) {
            var desc = string.IsNullOrEmpty(entry.Description) ? string.Empty : $" - {entry.Description}";
            TerminalHelper.WriteLine($"    /{entry.Name}{desc}");
        }
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("使用 /skills info <skill-name> 查看详细信息");
    }

    private static void WriteSkillTags(JoinCode.Abstractions.Models.Skill.SkillDefinition skill) {
        var tags = JoinCode.Abstractions.Models.Skill.SkillTagVocabulary.NormalizeTags(skill.Tags);
        if (tags.Count == 0) return;
        TerminalHelper.WriteLine($"标签: {string.Join(", ", tags)}");
        if (JccFeatureFlags.SkillTagDiscoveryEnabled) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}按标签查找: /skills --tag {tags[0]}{AnsiStyleEnumConstants.Reset}");
        }
    }

    private static async Task<(List<SkillEntry> Entries, List<JoinCode.Abstractions.Models.Skill.SkillLoadIssue> Issues)> CollectSkillsAsync(ChatCommandContext context) {
        var entries = new List<SkillEntry>();
        var issues = new List<JoinCode.Abstractions.Models.Skill.SkillLoadIssue>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var skillService = context.TryGetCommandServices()?.ServiceProvider?.GetService(typeof(ISkillService)) as ISkillService;
        if (skillService is not null) {
            issues.AddRange(skillService.GetLoadIssues());
            var skills = await skillService.GetAvailableSkillsAsync(context.CancellationToken).ConfigureAwait(false);
            foreach (var skill in skills.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)) {
                if (!seen.Add(skill.Name)) continue;
                var isBuiltIn = string.IsNullOrEmpty(skill.SourcePath) || skill.SourcePath.StartsWith("builtin:", StringComparison.Ordinal);
                entries.Add(new SkillEntry(skill.Name, skill.Description, isBuiltIn ? "内置" : "用户", skill.SourcePath, skill, null));
            }
        }

        foreach (var command in GetCustomCommands(context)) {
            if (!seen.Add(command.FullName)) continue;
            entries.Add(new SkillEntry(command.FullName, command.Description, "自定义命令", command.SourcePath, null, command));
        }

        return (entries, issues);
    }

    private static List<CustomCommand> GetCustomCommands(ChatCommandContext context) {
        var commands = new List<CustomCommand>();
        var registry = context.TryGetCommandServices()?.CommandRegistry;
        if (registry is null) return commands;

        foreach (var (_, cmd) in registry.GetAllCommands()) {
            if (cmd is CustomChatCommand customCmd) {
                commands.Add(customCmd.Command);
            }
        }

        return commands;
    }

    private sealed record SkillEntry(
        string Name,
        string Description,
        string Badge,
        string? SourcePath,
        JoinCode.Abstractions.Models.Skill.SkillDefinition? Definition,
        CustomCommand? Custom) {
        /// <summary>短名 — 命名空间前缀（如 ops:deploy）的最后一段。</summary>
        public string ShortName() {
            var colon = Name.LastIndexOf(':');
            return colon >= 0 ? Name[(colon + 1)..] : Name;
        }

        /// <summary>来源展示文案 — 内置技能 / 用户技能(路径) / 自定义命令。</summary>
        public string SourceLabel() {
            if (Badge == "内置") return "内置技能";
            if (!string.IsNullOrEmpty(SourcePath)) return $"{Badge}技能 ({SourcePath})";
            return Badge;
        }

        /// <summary>内容预览 — 技能取第一个步骤的提示词，自定义命令取命令正文。</summary>
        public string PreviewContent() {
            var prompt = Definition?.Steps.Count > 0 ? Definition.Steps[0].Prompt : null;
            if (!string.IsNullOrEmpty(prompt)) return prompt;
            return Custom?.Content ?? Description;
        }

        /// <summary>搜索文本 — 徽章 + 描述 + 标签（标签发现开关开启时）；供选择器关键字过滤。</summary>
        public string SearchText() {
            var tags = JccFeatureFlags.SkillTagDiscoveryEnabled ? Definition?.Tags : null;
            return JoinCode.Abstractions.Models.Skill.SkillTagVocabulary.BuildSearchText(Badge, Description, tags);
        }
    }

    /// <summary>开关关闭时的旧行为 — 仅列出自定义命令（保留做关态二值验收对照）。</summary>
    private async Task<ChatCommandResult> ExecuteLegacyAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length > 0 && ChatCommandBase.IsHelpFlag(args[0])) {
            WriteUsage();
            return ChatCommandResult.Continue();
        }

        if (args.Length > 0 && args[0].Equals("info", StringComparison.OrdinalIgnoreCase)) {
            if (args.Length == 2 && ChatCommandBase.IsHelpFlag(args[1])) {
                TerminalHelper.WriteLine("用法: /skills info <skill-name>");
                return ChatCommandResult.Continue();
            }
            if (args.Length > 2) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {args[2]}。用法: /skills info <skill-name>{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }
            LegacyShowSkillInfo(context, args);
            return ChatCommandResult.Continue();
        }

        if (args.Length > 0 && args[0].Equals("list", StringComparison.OrdinalIgnoreCase)) {
            if (args.Length == 2 && ChatCommandBase.IsHelpFlag(args[1])) {
                TerminalHelper.WriteLine("用法: /skills list");
                return ChatCommandResult.Continue();
            }
            if (args.Length > 1) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {args[1]}。用法: /skills list{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }
            await LegacyListAsync(context).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }

        if (args.Length > 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知操作: {args[0]}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        await LegacyListAsync(context).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private static async Task LegacyListAsync(ChatCommandContext context) {
        var customCommands = GetCustomCommands(context);

        if (customCommands.Count == 0) {
            WriteEmptyGuide();
            return;
        }

        if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            var selector = new Selector<CustomCommand>(
                "可用技能",
                [.. customCommands],
                c => "/" + c.FullName,
                c => c.Description,
                enableSearch: true);

            var result = await selector.ShowAsync(context.CancellationToken).ConfigureAwait(false);

            if (result.Cancelled || result.Selected is null) {
                TerminalHelper.WriteLine("已取消");
                return;
            }

            LegacyShowDetail(result.Selected);
            return;
        }

        TerminalHelper.WriteLine("=== 可用技能 ===\n");

        var grouped = GroupBySource(customCommands);
        foreach (var (source, commands) in grouped) {
            TerminalHelper.WriteLine($"  [{source}]");
            foreach (var cmd in commands) {
                var desc = string.IsNullOrEmpty(cmd.Description) ? "" : $" - {cmd.Description}";
                TerminalHelper.WriteLine($"    /{cmd.FullName}{desc}");
            }
            TerminalHelper.NewLine();
        }

        TerminalHelper.WriteLine("使用 /skills info <skill-name> 查看详细信息");
    }

    private static void LegacyShowDetail(CustomCommand match) {
        TerminalHelper.WriteLine($"名称: {match.FullName}");
        if (!string.IsNullOrEmpty(match.Description))
            TerminalHelper.WriteLine($"描述: {match.Description}");
        TerminalHelper.WriteLine($"来源: {match.SourcePath}");
        TerminalHelper.WriteLine($"禁用模型调用: {(match.DisableModelInvocation ? "是" : "否")}");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("内容预览:");
        var preview = match.Content.Length > 200 ? match.Content.SafeTruncate(200) : match.Content;
        TerminalHelper.WriteLine($"  {preview}");
    }

    private static void LegacyShowSkillInfo(ChatCommandContext context, string[] args) {
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /skills info <skill-name>{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /skills 查看全部可用技能{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var skillName = ChatCommandBase.Unquote(args[1]);
        var match = GetCustomCommands(context).Find(c =>
            c.FullName.Equals(skillName, StringComparison.OrdinalIgnoreCase) ||
            c.Name.Equals(skillName, StringComparison.OrdinalIgnoreCase));

        if (match is null) {
            TerminalHelper.WriteLine($"未知技能: {skillName}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /skills 查看全部可用技能{AnsiStyleEnumConstants.Reset}");
            return;
        }

        LegacyShowDetail(match);
    }

    private static List<(string Source, List<CustomCommand> Commands)> GroupBySource(List<CustomCommand> commands) {
        var groups = new Dictionary<string, List<CustomCommand>>(StringComparer.OrdinalIgnoreCase);

        foreach (var cmd in commands) {
            var source = ClassifySource(cmd.SourcePath);
            if (!groups.TryGetValue(source, out var list)) {
                list = [];
                groups[source] = list;
            }
            list.Add(cmd);
        }

        return groups
            .OrderBy(g => g.Key)
            .Select(g => (g.Key, g.Value))
            .ToList();
    }

    private static string ClassifySource(string sourcePath) {
        if (string.IsNullOrEmpty(sourcePath)) return "unknown";

        var span = sourcePath.AsSpan();

        if (span.Contains(".trae".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            span.Contains(AppDataConstants.AppDataFolder.AsSpan(), StringComparison.OrdinalIgnoreCase)) {
            if (span.Contains("commands".AsSpan(), StringComparison.OrdinalIgnoreCase)) {
                return IsInUserProfile(sourcePath) ? "用户级" : "项目级";
            }
        }

        if (span.Contains(".claude".AsSpan(), StringComparison.OrdinalIgnoreCase)) {
            return IsInUserProfile(sourcePath) ? "用户级 (claude)" : "项目级 (claude)";
        }

        if (span.Contains(".codex".AsSpan(), StringComparison.OrdinalIgnoreCase)) {
            return IsInUserProfile(sourcePath) ? "用户级 (codex)" : "项目级 (codex)";
        }

        return "其他";
    }

    private static bool IsInUserProfile(string path) {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return path.StartsWith(userProfile, StringComparison.OrdinalIgnoreCase);
    }
}
