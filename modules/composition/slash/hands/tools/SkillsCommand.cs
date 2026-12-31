namespace JoinCode.ChatCommands;

/// <summary>
/// /skills 命令 — 查看可用技能（内置技能 + 用户技能 + 自定义命令），支持列表浏览、详情查看、分页、搜索与标签筛选。
/// <para>报错先浮顶：无效技能文件的加载错误、越界页码、未知参数/标签先于列表输出；未知技能名给出相近建议。</para>
/// <para>规模无上限：列表/词表按页输出（默认 20，上限 200），交互选择器只渲染当前页并支持 n/p 翻页。</para>
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Skills, Description = "查看可用技能（内置 / 用户技能与自定义命令）", Usage = "/skills [list|info <skill-name>|--tags] [--tag <标签>] [--search <关键字>] [--page <页码>] [--page-size <条数>]", Category = ChatCommandCategory.Tools, IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "操作：list(列出技能) 或 info(查看技能详情)；--tags 查看标签词表；--tag/--search/--page/--page-size 可组合筛选分页", Enum = new[] { "list", "info" })]
[ChatCommandArg("skill-name", Type = "string", Description = "技能名称,仅在 action=info 时使用")]
public sealed class SkillsCommand : IChatCommand {
    private const string ListUsage = "/skills [list|info <skill-name>|--tags] [--tag <标签>] [--search <关键字>] [--page <页码>] [--page-size <条数>]";
    private const string ListSubCommandUsage = "/skills list [--tag <标签>] [--search <关键字>] [--page <页码>] [--page-size <条数>]";
    private const string TagsUsage = "/skills --tags [--search <关键字>] [--page <页码>] [--page-size <条数>]";

    /// <summary>命令名称</summary>
    public string Name => ChatCommandNameEnumConstants.Skills;
    /// <summary>命令描述</summary>
    public string Description => "查看可用技能（内置 / 用户技能与自定义命令）";
    /// <summary>命令用法</summary>
    public string Usage => ListUsage;
    /// <summary>命令别名</summary>
    public string[] Aliases => new[] { "skill" };
    /// <summary>参数提示</summary>
    public string ArgumentHint => "[list|info <skill-name>|--tags] [--tag <标签>] [--search <关键字>] [--page <页码>] [--page-size <条数>]";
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

        if (TryWriteSubCommandHelp(args)) {
            return ChatCommandResult.Continue();
        }

        if (args.Length > 0 && args[0].Equals("info", StringComparison.OrdinalIgnoreCase)) {
            return await ExecuteInfoModeAsync(context, args).ConfigureAwait(false);
        }

        if (await TryExecuteListingOrTagsAsync(context, args).ConfigureAwait(false)) {
            return ChatCommandResult.Continue();
        }

        TerminalHelper.WriteLine($"{TerminalColors.Error}未知操作: {args[0]}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
        return ChatCommandResult.Continue();
    }

    private async Task<ChatCommandResult> ExecuteInfoModeAsync(ChatCommandContext context, string[] args) {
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

    private void WriteUsage() {
        TerminalHelper.WriteLine($"用法: {Usage}");
        TerminalHelper.WriteLine("可用操作: list（可组合 --tag/--search/--page/--page-size）、info <skill-name>、--tags");
        if (JccFeatureFlags.SkillTagDiscoveryEnabled) {
            TerminalHelper.WriteLine("按标签: --tag <标签> 筛选（可重复表示同时具备）、--tags 查看标签词表");
        }
        if (JccFeatureFlags.SkillListingPagingEnabled) {
            TerminalHelper.WriteLine($"分页与搜索: 默认每页 {JoinCode.Abstractions.Models.Skill.SkillPager.DefaultPageSize} 条（上限 {JoinCode.Abstractions.Models.Skill.SkillPager.MaxPageSize}）；/skills --page 2、/skills --search <关键字>、/skills --tags --search <关键字>");
            TerminalHelper.WriteLine("搜索关键字可跟多个词（空格分隔，AND），如 /skills --search Word excel");
            TerminalHelper.WriteLine("交互模式: 输入序号选择，n 下一页 / p 上一页，直接输入关键字过滤全部技能");
        }
    }

    private static bool TryWriteSubCommandHelp(string[] args) {
        if (args.Length < 2 || !ChatCommandBase.IsHelpFlag(args[1])) return false;
        if (args[0].Equals("list", StringComparison.OrdinalIgnoreCase)) {
            WriteListSubCommandUsage();
            return true;
        }
        if (args[0].Equals("--tags", StringComparison.OrdinalIgnoreCase)) {
            WriteTagsSubCommandUsage();
            return true;
        }
        return false;
    }

    private static void WriteListSubCommandUsage() {
        TerminalHelper.WriteLine($"用法: {ListSubCommandUsage}");
        if (JccFeatureFlags.SkillTagDiscoveryEnabled) {
            TerminalHelper.WriteLine("选项: --tag <标签>（可重复，同时具备多个标签）；/skills --tags 查看可用标签");
        }
        if (JccFeatureFlags.SkillListingPagingEnabled) {
            TerminalHelper.WriteLine($"选项: --search <关键字>（空格分词 AND）、--page <页码>、--page-size <条数>（1-{JoinCode.Abstractions.Models.Skill.SkillPager.MaxPageSize}，默认 {JoinCode.Abstractions.Models.Skill.SkillPager.DefaultPageSize}）");
            TerminalHelper.WriteLine("示例: /skills list --tag office --search docx --page 2");
        }
    }

    private static void WriteTagsSubCommandUsage() {
        TerminalHelper.WriteLine($"用法: {TagsUsage}");
        TerminalHelper.WriteLine("列出受控标签词表；词表每页与每标签展示数量均有上限，疑似重复标签在词表之前提示");
    }

    private static async Task<bool> TryExecuteListingOrTagsAsync(ChatCommandContext context, string[] args) {
        var tagDiscovery = JccFeatureFlags.SkillTagDiscoveryEnabled;
        var paging = JccFeatureFlags.SkillListingPagingEnabled;
        if (args.Length == 0) {
            await ListSkillsAsync(context, ListingOptions.Empty).ConfigureAwait(false);
            return true;
        }
        if (args[0].Equals("--tags", StringComparison.OrdinalIgnoreCase)) {
            if (!tagDiscovery) return false;
            if (!TryParseListingOptions(args, 1, tagsMode: true, allowTag: tagDiscovery, allowPaging: paging, out var tagOptions, out var tagError)) {
                WriteError(tagError);
                return true;
            }
            await ListTagsAsync(context, tagOptions).ConfigureAwait(false);
            return true;
        }
        var isList = args[0].Equals("list", StringComparison.OrdinalIgnoreCase);
        if (!isList && (!IsOptionToken(args[0]) || !IsOptionAllowed(args[0], tagDiscovery, paging))) return false;
        if (!TryParseListingOptions(args, isList ? 1 : 0, tagsMode: false, allowTag: tagDiscovery, allowPaging: paging, out var options, out var error)) {
            WriteError(error);
            return true;
        }
        await ListSkillsAsync(context, options).ConfigureAwait(false);
        return true;
    }

    private static bool IsOptionToken(string arg) => arg.StartsWith("--", StringComparison.Ordinal);

    private static bool IsOptionAllowed(string arg, bool tagDiscovery, bool paging) {
        if (arg.Equals("--tag", StringComparison.OrdinalIgnoreCase)) return tagDiscovery;
        return arg.Equals("--search", StringComparison.OrdinalIgnoreCase) ||
               arg.Equals("--page", StringComparison.OrdinalIgnoreCase) ||
               arg.Equals("--page-size", StringComparison.OrdinalIgnoreCase)
            ? paging
            : false;
    }

    private static void WriteError(string error)
        => TerminalHelper.WriteLine($"{TerminalColors.Error}{error}{AnsiStyleEnumConstants.Reset}");

    private static bool TryParseListingOptions(string[] args, int startIndex, bool tagsMode, bool allowTag, bool allowPaging, out ListingOptions options, out string error) {
        var builder = new ListingOptionBuilder();
        error = string.Empty;
        var collectingSearch = false;
        for (var i = startIndex; i < args.Length; i++) {
            if (collectingSearch && !args[i].StartsWith("--", StringComparison.Ordinal)) {
                builder.AddKeyword(args[i]);
                continue;
            }
            var isSearchOption = args[i].Equals("--search", StringComparison.OrdinalIgnoreCase);
            if (!TryApplyOption(args, ref i, tagsMode, allowTag, allowPaging, builder, out error)) {
                options = ListingOptions.Empty;
                return false;
            }
            collectingSearch = isSearchOption;
        }
        options = builder.Build();
        return true;
    }

    private static bool TryApplyOption(string[] args, ref int index, bool tagsMode, bool allowTag, bool allowPaging, ListingOptionBuilder builder, out string error) {
        error = string.Empty;
        var option = args[index].ToLowerInvariant();
        if (!option.StartsWith("--", StringComparison.Ordinal)) {
            error = $"未知参数: {args[index]}。用法: {ListUsage}";
            return false;
        }
        if (option is "--search" or "--page" or "--page-size") {
            if (!allowPaging) {
                error = $"未知参数: {args[index]}。用法: {(tagsMode ? TagsUsage : ListUsage)}";
                return false;
            }
            return TryApplyPagingOption(args, ref index, option, builder, out error);
        }
        if (option == "--tag" && !tagsMode && allowTag) {
            return TryApplyTagOption(args, ref index, builder, out error);
        }
        error = $"未知参数: {args[index]}。用法: {(tagsMode ? TagsUsage : ListUsage)}";
        return false;
    }

    private static bool TryApplyTagOption(string[] args, ref int index, ListingOptionBuilder builder, out string error) {
        error = string.Empty;
        if (!TryReadFollowingValue(args, ref index, out var raw)) {
            error = "缺少标签名。用法: /skills --tag <标签>";
            return false;
        }
        var normalized = JoinCode.Abstractions.Models.Skill.SkillTagVocabulary.Normalize(ChatCommandBase.Unquote(raw));
        if (normalized is null) {
            error = "标签名不能为空。用法: /skills --tag <标签>";
            return false;
        }
        builder.AddTag(normalized);
        return true;
    }

    private static bool TryApplyPagingOption(string[] args, ref int index, string option, ListingOptionBuilder builder, out string error) {
        error = string.Empty;
        if (!TryReadFollowingValue(args, ref index, out var value)) {
            error = option == "--search" ? "缺少搜索关键字。用法: /skills --search <关键字>" : $"缺少{OptionDisplayName(option)}。用法: {OptionUsage(option)}";
            return false;
        }
        if (option == "--search") {
            if (string.IsNullOrWhiteSpace(value)) {
                error = "缺少搜索关键字。用法: /skills --search <关键字>";
                return false;
            }
            builder.AddKeyword(value);
            return true;
        }
        if (!int.TryParse(value, out var number) || number < 1) {
            error = option == "--page"
                ? $"页码必须是正整数: {value}。用法: /skills --page <页码>"
                : $"每页条数必须是 1-{JoinCode.Abstractions.Models.Skill.SkillPager.MaxPageSize} 的整数: {value}。用法: /skills --page-size <条数>";
            return false;
        }
        if (option == "--page") {
            builder.Page = number;
            return true;
        }
        if (!JoinCode.Abstractions.Models.Skill.SkillPager.IsValidPageSize(number)) {
            error = $"每页条数必须是 1-{JoinCode.Abstractions.Models.Skill.SkillPager.MaxPageSize} 的整数: {value}。用法: /skills --page-size <条数>";
            return false;
        }
        builder.PageSize = number;
        return true;
    }

    private static string OptionDisplayName(string option) => option == "--page" ? "页码" : "每页条数";

    private static string OptionUsage(string option) => option == "--page" ? "/skills --page <页码>" : "/skills --page-size <条数>";

    private static bool TryReadFollowingValue(string[] args, ref int index, out string value) {
        if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal)) {
            value = string.Empty;
            return false;
        }
        value = args[++index];
        return true;
    }

    /// <summary>
    /// 列出技能（交互式选择器；非交互回退纯文本）。
    /// <para>顺序固定为：无效技能报错（置顶）→ 筛选报错（置顶）→ 分页列表。</para>
    /// </summary>
    private static async Task ListSkillsAsync(ChatCommandContext context, ListingOptions options) {
        var (entries, issues) = await CollectSkillsAsync(context).ConfigureAwait(false);
        WriteLoadIssues(issues);

        if (entries.Count == 0 && options.Tags.Count == 0 && string.IsNullOrWhiteSpace(options.Search)) {
            WriteEmptyGuide();
            return;
        }
        if (!TryFilterEntries(entries, options, out var filtered)) return;
        if (filtered.Count == 0) {
            WriteNoMatch(options, entries);
            return;
        }

        var ordered = OrderForDisplay(filtered);
        var pagingEnabled = JccFeatureFlags.SkillListingPagingEnabled;
        var tagFilter = options.Tags.Count > 0;
        var searchFilter = !string.IsNullOrWhiteSpace(options.Search);

        if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            await ShowSkillsSelectorAsync(context, ordered, options, tagFilter, searchFilter).ConfigureAwait(false);
            return;
        }

        if (pagingEnabled) {
            WriteListingPaged(ordered, options, tagFilter, searchFilter);
        } else {
            WriteListingUnpaged(ordered, options, tagFilter, searchFilter);
        }
    }

    private static bool TryFilterEntries(List<SkillEntry> entries, ListingOptions options, out List<SkillEntry> filtered) {
        filtered = entries;
        if (options.Tags.Count > 0 && !TryApplyTagFilter(entries, options.Tags, out filtered)) return false;
        if (!string.IsNullOrWhiteSpace(options.Search)) {
            var source = filtered.ToArray();
            filtered = [.. JoinCode.Cli.SelectorFilter.Apply(source, e => e.SearchText(), options.Search)];
        }
        return true;
    }

    private static bool TryApplyTagFilter(List<SkillEntry> entries, IReadOnlyList<string> tags, out List<SkillEntry> filtered) {
        filtered = entries;
        var skills = entries.Select(e => e.Definition).OfType<JoinCode.Abstractions.Models.Skill.SkillDefinition>().ToList();
        var vocabularyTags = JoinCode.Abstractions.Models.Skill.SkillTagVocabulary.Build(skills).Select(v => v.Tag).ToList();
        var missing = tags.Where(tag => !vocabularyTags.Contains(tag, StringComparer.Ordinal)).ToList();
        if (missing.Count > 0) {
            WriteUnknownTags(missing, vocabularyTags);
            return false;
        }
        var matched = JoinCode.Abstractions.Models.Skill.SkillTagVocabulary.Filter(skills, tags)
            .Select(s => s.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        filtered = [.. entries.Where(e => e.Definition is not null && matched.Contains(e.Definition.Name))];
        return true;
    }

    private static List<SkillEntry> OrderForDisplay(List<SkillEntry> entries) => [.. entries
        .OrderBy(e => BadgeOrder(e.Badge))
        .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)];

    private static int BadgeOrder(string badge) => badge switch {
        "内置" => 0,
        "用户" => 1,
        _ => 2,
    };

    private static void WriteNoMatch(ListingOptions options, List<SkillEntry> allEntries) {
        var hasTags = options.Tags.Count > 0;
        var hasSearch = !string.IsNullOrWhiteSpace(options.Search);
        if (hasTags && !hasSearch) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}没有技能同时带标签: {string.Join("、", options.Tags)}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /skills --tags 查看全部标签{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (hasTags) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}没有技能同时带标签 {string.Join("、", options.Tags)} 与搜索「{options.Search}」{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /skills --tags 查看全部标签，或去掉 --tag 扩大搜索范围{AnsiStyleEnumConstants.Reset}");
            return;
        }
        TerminalHelper.WriteLine($"{TerminalColors.Error}没有找到匹配「{options.Search}」的技能{AnsiStyleEnumConstants.Reset}");
        if (JccFeatureFlags.SkillCatalogSuggestionsEnabled) {
            var suggestions = JoinCode.Abstractions.Models.Skill.SkillNameSuggester.Suggest(options.Search ?? string.Empty, allEntries.Select(e => e.Name), max: 3);
            if (suggestions.Count > 0) {
                TerminalHelper.WriteLine($"{TerminalColors.Muted}你是不是要找: {string.Join("、", suggestions.Select(s => "/" + s))}{AnsiStyleEnumConstants.Reset}");
            }
        }
        TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /skills 查看全部可用技能{AnsiStyleEnumConstants.Reset}");
    }

    private static void WriteListingUnpaged(List<SkillEntry> ordered, ListingOptions options, bool tagFilter, bool searchFilter) {
        var grouped = !tagFilter && !searchFilter;
        WriteListingHeader(grouped, options, ordered.Count);
        if (grouped) {
            WriteGroupedPage(ordered, ordered);
        } else {
            WriteFlatEntries(ordered);
        }
        TerminalHelper.WriteLine("使用 /skills info <skill-name> 查看详细信息");
    }

    private static void WriteListingPaged(List<SkillEntry> ordered, ListingOptions options, bool tagFilter, bool searchFilter) {
        var pageSize = options.PageSize ?? JoinCode.Abstractions.Models.Skill.SkillPager.DefaultPageSize;
        var page = JoinCode.Abstractions.Models.Skill.SkillPager.Slice(ordered, options.Page, pageSize);
        if (options.Page > page.TotalPages) {
            WritePageOutOfRange(options.Page, page.TotalPages, pageSize, page.TotalCount, "技能", BuildListCommand(options, 1));
            return;
        }
        var grouped = !tagFilter && !searchFilter;
        WriteListingHeader(grouped, options, ordered.Count);
        if (grouped) {
            WriteGroupedPage(ordered, page.Items);
        } else {
            WriteFlatEntries(page.Items);
        }
        TerminalHelper.WriteLine("使用 /skills info <skill-name> 查看详细信息");
        WriteListFooter(options, page, tagFilter);
    }

    private static void WriteListingHeader(bool grouped, ListingOptions options, int total) {
        if (grouped) {
            TerminalHelper.WriteLine("=== 可用技能 ===\n");
            return;
        }
        var tagPart = options.Tags.Count > 0 ? $"按标签筛选: {string.Join(" + ", options.Tags)}" : string.Empty;
        var searchPart = string.IsNullOrWhiteSpace(options.Search) ? string.Empty : $"搜索「{options.Search}」";
        var title = tagPart.Length > 0 && searchPart.Length > 0 ? $"{tagPart} + {searchPart}" : tagPart + searchPart;
        TerminalHelper.WriteLine($"=== {title} ({total}) ===\n");
    }

    private static void WriteFlatEntries(IReadOnlyList<SkillEntry> entries) {
        foreach (var entry in entries) {
            var desc = string.IsNullOrEmpty(entry.Description) ? string.Empty : $" - {entry.Description}";
            TerminalHelper.WriteLine($"    /{entry.Name}{desc}");
        }
        TerminalHelper.NewLine();
    }

    private static void WriteListFooter(ListingOptions options, JoinCode.Abstractions.Models.Skill.SkillPage<SkillEntry> page, bool tagFilter) {
        if (page.TotalPages > 1) {
            var parts = new List<string> { $"第 {page.Page}/{page.TotalPages} 页（共 {page.TotalCount} 条，每页 {page.PageSize} 条）" };
            if (page.HasPrevious) parts.Add($"上一页: {BuildListCommand(options, page.Page - 1)}");
            if (page.HasNext) parts.Add($"下一页: {BuildListCommand(options, page.Page + 1)}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}{string.Join(" · ", parts)}{AnsiStyleEnumConstants.Reset}");
        }
        var hints = new List<string> { "搜索: /skills --search <关键字>" };
        if (JccFeatureFlags.SkillTagDiscoveryEnabled && !tagFilter) hints.Add("按标签: /skills --tag <标签>");
        TerminalHelper.WriteLine($"{TerminalColors.Muted}{string.Join(" · ", hints)}{AnsiStyleEnumConstants.Reset}");
    }

    private static string BuildListCommand(ListingOptions options, int page) {
        var parts = new List<string> { "/skills" };
        parts.AddRange(options.Tags.Select(tag => $"--tag {tag}"));
        if (!string.IsNullOrWhiteSpace(options.Search)) parts.Add($"--search \"{options.Search}\"");
        if (options.PageSize is { } size) parts.Add($"--page-size {size}");
        parts.Add($"--page {page}");
        return string.Join(' ', parts);
    }

    private static void WritePageOutOfRange(int requestedPage, int totalPages, int pageSize, int totalCount, string unit, string firstPageCommand) {
        TerminalHelper.WriteLine($"{TerminalColors.Error}页码超出范围: {requestedPage}（共 {totalPages} 页，共 {totalCount} 个{unit}，每页 {pageSize} 条）{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"{TerminalColors.Muted}有效页码: 1-{totalPages}；使用 {firstPageCommand} 查看第一页{AnsiStyleEnumConstants.Reset}");
    }

    private static async Task ShowSkillsSelectorAsync(ChatCommandContext context, List<SkillEntry> ordered, ListingOptions options, bool tagFilter, bool searchFilter) {
        var title = BuildSelectorTitle(options, tagFilter, searchFilter);
        var pagingEnabled = JccFeatureFlags.SkillListingPagingEnabled;
        var selector = new Selector<SkillEntry>(
            title,
            [.. ordered],
            e => "/" + e.Name,
            e => e.SearchText(),
            enableSearch: true,
            detailSelector: e => e.Badge + (string.IsNullOrEmpty(e.Description) ? string.Empty : " · " + e.Description),
            pageSize: pagingEnabled ? options.PageSize ?? JoinCode.Abstractions.Models.Skill.SkillPager.DefaultPageSize : 0,
            initialPage: pagingEnabled ? options.Page : 1);

        var result = await selector.ShowAsync(context.CancellationToken).ConfigureAwait(false);
        if (result.Cancelled || result.Selected is null) {
            TerminalHelper.WriteLine("已取消");
            return;
        }
        WriteSkillDetail(result.Selected);
    }

    private static string BuildSelectorTitle(ListingOptions options, bool tagFilter, bool searchFilter) {
        var tagPart = tagFilter ? $"按标签筛选: {string.Join(" + ", options.Tags)}" : string.Empty;
        var searchPart = searchFilter ? $"搜索「{options.Search}」" : string.Empty;
        if (tagPart.Length > 0 && searchPart.Length > 0) return $"{tagPart} + {searchPart}";
        if (tagPart.Length > 0) return tagPart;
        return searchPart.Length > 0 ? searchPart : "可用技能";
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
            if (JccFeatureFlags.SkillTagDiscoveryEnabled) {
                TerminalHelper.WriteLine("  标签约定: /skills --tags 查看受控词表（写 tags 前先复用现有标签）");
            }
        }
    }

    private static void WriteGroupedPage(IReadOnlyList<SkillEntry> all, IReadOnlyList<SkillEntry> pageItems) {
        WriteGroup("内置技能", all, pageItems, s => s.Badge == "内置");
        WriteGroup("用户技能", all, pageItems, s => s.Badge == "用户");
        WriteGroup("自定义命令", all, pageItems, s => s.Badge == "自定义命令");
        WriteGroup("MCP 技能", all, pageItems, s => s.Badge == "MCP");
    }

    private static void WriteGroup(string title, IReadOnlyList<SkillEntry> all, IReadOnlyList<SkillEntry> pageItems, Func<SkillEntry, bool> predicate) {
        var total = all.Count(predicate);
        var shown = pageItems.Where(predicate).ToList();
        if (shown.Count == 0) return;

        TerminalHelper.WriteLine($"  [{title}] ({total})");
        foreach (var entry in shown) {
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

    private static async Task ListTagsAsync(ChatCommandContext context, ListingOptions options) {
        var (entries, issues) = await CollectSkillsAsync(context).ConfigureAwait(false);
        WriteLoadIssues(issues);

        var definitions = entries.Select(e => e.Definition).OfType<JoinCode.Abstractions.Models.Skill.SkillDefinition>().ToList();
        var vocabulary = JoinCode.Abstractions.Models.Skill.SkillTagVocabulary.Build(definitions);
        if (vocabulary.Count == 0) {
            TerminalHelper.WriteLine("当前没有技能声明标签");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}在 SKILL.md 的 frontmatter 写 tags: 标签1, 标签2；写法参考 /skills info skill-creator{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var matches = FilterVocabulary(vocabulary, options.Search);
        if (matches.Count == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}没有匹配「{options.Search}」的标签{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /skills --tags 查看全部标签{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var pagingEnabled = JccFeatureFlags.SkillListingPagingEnabled;
        if (pagingEnabled) {
            var pageSize = options.PageSize ?? JoinCode.Abstractions.Models.Skill.SkillPager.DefaultPageSize;
            var page = JoinCode.Abstractions.Models.Skill.SkillPager.Slice(matches, options.Page, pageSize);
            if (options.Page > page.TotalPages) {
                WritePageOutOfRange(options.Page, page.TotalPages, pageSize, page.TotalCount, "标签", BuildTagsCommand(options, 1));
                return;
            }
            WriteMergeSuggestions(vocabulary);
            WriteTagsPage(page.Items, options, page);
            return;
        }

        WriteTagsPage(matches, options, null);
    }

    private static List<JoinCode.Abstractions.Models.Skill.SkillTagCount> FilterVocabulary(
        IReadOnlyList<JoinCode.Abstractions.Models.Skill.SkillTagCount> vocabulary, string? search) {
        if (string.IsNullOrWhiteSpace(search)) return [.. vocabulary];
        return [.. JoinCode.Cli.SelectorFilter.Apply([.. vocabulary], v => v.Tag, search)];
    }

    private static void WriteMergeSuggestions(IReadOnlyList<JoinCode.Abstractions.Models.Skill.SkillTagCount> vocabulary) {
        var suggestions = JoinCode.Abstractions.Models.Skill.SkillTagVocabulary.FindMergeSuggestions(vocabulary);
        if (suggestions.Count == 0) return;

        TerminalHelper.WriteLine($"{TerminalColors.Error}⚠ 疑似重复标签（建议合并，保留使用次数多者）:{AnsiStyleEnumConstants.Reset}");
        foreach (var suggestion in suggestions) {
            TerminalHelper.WriteLine($"  {suggestion.RedundantTag} ({suggestion.RedundantCount}) → {suggestion.PreferredTag}：{suggestion.Reason}");
        }
        TerminalHelper.WriteLine($"{TerminalColors.Muted}  合并方式: 修改对应 SKILL.md 的 tags 后重新加载；重复标签不自动改写{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.NewLine();
    }

    private static void WriteTagsPage(
        IReadOnlyList<JoinCode.Abstractions.Models.Skill.SkillTagCount> items,
        ListingOptions options,
        JoinCode.Abstractions.Models.Skill.SkillPage<JoinCode.Abstractions.Models.Skill.SkillTagCount>? page) {
        TerminalHelper.WriteLine("=== 技能标签 ===\n");
        foreach (var item in items) {
            var names = page is null
                ? string.Join("、", item.SkillNames)
                : JoinCode.Abstractions.Models.Skill.SkillTagVocabulary.FormatSkillNames(item.SkillNames);
            TerminalHelper.WriteLine($"  {item.Tag} ({item.Count})：{names}");
        }
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("使用 /skills --tag <标签> 按标签筛选");
        if (page is null) return;

        if (page.TotalPages > 1) {
            var parts = new List<string> { $"第 {page.Page}/{page.TotalPages} 页（共 {page.TotalCount} 个标签，每页 {page.PageSize} 条）" };
            if (page.HasPrevious) parts.Add($"上一页: {BuildTagsCommand(options, page.Page - 1)}");
            if (page.HasNext) parts.Add($"下一页: {BuildTagsCommand(options, page.Page + 1)}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}{string.Join(" · ", parts)}{AnsiStyleEnumConstants.Reset}");
        }
        if (string.IsNullOrWhiteSpace(options.Search)) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}搜索标签: /skills --tags --search <关键字>{AnsiStyleEnumConstants.Reset}");
        }
    }

    private static string BuildTagsCommand(ListingOptions options, int page) {
        var parts = new List<string> { "/skills --tags" };
        if (!string.IsNullOrWhiteSpace(options.Search)) parts.Add($"--search \"{options.Search}\"");
        if (options.PageSize is { } size) parts.Add($"--page-size {size}");
        parts.Add($"--page {page}");
        return string.Join(' ', parts);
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

        await CollectMcpServerSkillsAsync(context, entries, issues, seen).ConfigureAwait(false);
        return (entries, issues);
    }

    private static async Task CollectMcpServerSkillsAsync(
        ChatCommandContext context,
        List<SkillEntry> entries,
        List<JoinCode.Abstractions.Models.Skill.SkillLoadIssue> issues,
        HashSet<string> seen) {
        if (!JccFeatureFlags.McpServerSkillsEnabled) return;
        if (ResolveMcpRegistry(context) is not { } registry) return;
        try {
            var clients = await registry.GetAllRemoteClientsAsync(context.CancellationToken).ConfigureAwait(false);
            foreach (var (clientId, client) in clients.OrderBy(pair => pair.Key.Value, StringComparer.OrdinalIgnoreCase)) {
                if (client is IMcpServerSkillClient skillClient) {
                    await CollectServerSkillsAsync(clientId.Value, skillClient, context, entries, issues, seen).ConfigureAwait(false);
                }
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[MCP-SKILLS] 读取 MCP 客户端列表失败: {ex.Message}");
        }
    }

    private static async Task CollectServerSkillsAsync(
        string serverName,
        IMcpServerSkillClient skillClient,
        ChatCommandContext context,
        List<SkillEntry> entries,
        List<JoinCode.Abstractions.Models.Skill.SkillLoadIssue> issues,
        HashSet<string> seen) {
        try {
            var listed = await skillClient.ListServerSkillsAsync(context.CancellationToken).ConfigureAwait(false);
            if (!listed.Success) return;
            foreach (var info in listed.GetData().OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)) {
                var qualified = McpServerSkills.Qualify(serverName, info.Name);
                if (!seen.Add(qualified)) continue;
                var definition = await LoadServerSkillDefinitionAsync(serverName, skillClient, info, context, issues).ConfigureAwait(false);
                entries.Add(new SkillEntry(qualified, info.Description, "MCP", info.Locator, definition, null));
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[MCP-SKILLS] 读取服务器 {serverName} 技能失败: {ex.Message}");
        }
    }

    private static async Task<JoinCode.Abstractions.Models.Skill.SkillDefinition?> LoadServerSkillDefinitionAsync(
        string serverName,
        IMcpServerSkillClient skillClient,
        McpServerSkillInfo info,
        ChatCommandContext context,
        List<JoinCode.Abstractions.Models.Skill.SkillLoadIssue> issues) {
        if (!JccFeatureFlags.McpServerSkillsReadEnabled) return null;
        var loaded = await skillClient.LoadServerSkillAsync(serverName, info, context.CancellationToken).ConfigureAwait(false);
        if (loaded.Success) return loaded.GetData();
        issues.Add(new JoinCode.Abstractions.Models.Skill.SkillLoadIssue {
            FilePath = info.Locator,
            Errors = [loaded.ErrorMessage ?? "SKILL.md 读取或校验失败"]
        });
        return null;
    }

    private static IMcpToolRegistry? ResolveMcpRegistry(ChatCommandContext context) {
        if (context.TryGetCommandServices()?.ToolRegistry is IMcpToolRegistry mcpRegistry) return mcpRegistry;
        return ChatCommandBase.GetOptionalService<IMcpToolRegistry>(context, typeof(IMcpToolRegistry));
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

    private sealed record ListingOptions {
        /// <summary>无筛选、第一页、默认页大小的选项。</summary>
        public static ListingOptions Empty { get; } = new();

        /// <summary>按标签筛选（AND，归一化标签）。</summary>
        public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
        /// <summary>搜索关键字（多词 AND）。</summary>
        public string? Search { get; init; }
        /// <summary>页码（从 1 起）。</summary>
        public int Page { get; init; } = 1;
        /// <summary>每页条数；null 使用默认值。</summary>
        public int? PageSize { get; init; }
    }

    private sealed class ListingOptionBuilder {
        private readonly List<string> _tags = [];
        private readonly List<string> _keywords = [];

        /// <summary>当前页码。</summary>
        public int Page { get; set; } = 1;
        /// <summary>当前每页条数；null 使用默认值。</summary>
        public int? PageSize { get; set; }

        /// <summary>追加一个已归一化标签。</summary>
        public void AddTag(string tag) => _tags.Add(tag);

        /// <summary>追加一个搜索关键字片段（最终按空格拼接为 AND）。</summary>
        public void AddKeyword(string keyword) => _keywords.Add(keyword.Trim());

        /// <summary>生成不可变选项。</summary>
        public ListingOptions Build() => new() {
            Tags = [.. _tags],
            Search = _keywords.Count == 0 ? null : string.Join(' ', _keywords),
            Page = Page,
            PageSize = PageSize,
        };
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
            if (Badge == "MCP") return string.IsNullOrEmpty(SourcePath) ? "MCP 服务器技能" : $"MCP 服务器技能 ({SourcePath})";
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
