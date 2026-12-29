
namespace JoinCode.ChatCommands;

/// <summary>
/// /tools 命令 - 显示可用工具列表及参数（可用关键词过滤）
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Tools, Description = "显示可用工具列表（/tools <关键词> 过滤）", Usage = "/tools [关键词]", Category = ChatCommandCategory.Tools, ArgumentHint = "[关键词]", ExposeToMcp = true, IsAvailableWithoutLogin = true)]
public sealed class ToolsCommand : ChatCommandBase {
    /// <summary>超过这个命中数就只列名称 — 401 个工具的完整参数是 2400+ 行，终端会被冲掉。</summary>
    private const int DetailLimit = 12;

    /// <summary>带关键词时最多列多少个名字 — 401 个里凭关键词挑出来的，40 个名字（约 14 行）还读得下去。</summary>
    private const int FilteredNameLimit = 40;

    /// <summary>分组概览只列「至少有这么多工具」的前缀 — 单工具前缀拼进来只会变成噪音。</summary>
    private const int GroupOverviewMinSize = 2;

    /// <summary>分组概览每行几组 — 三列在 80 列终端里不会折行。</summary>
    private const int GroupColumns = 3;

    /// <summary>分组概览的单元格宽度（含留白）。</summary>
    private const int GroupCellWidth = 22;

    /// <summary>
    /// 异步执行 /tools 命令，显示可用工具列表及参数
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var filter = ChatCommandBase.Unquote(GetNormalizedArgs(context)).Trim();
        if (ChatCommandBase.IsHelpFlag(filter)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /tools  |  /tools git  |  /tools read_file");
            return ChatCommandResult.Continue();
        }
        var services = context.GetCommandServices();
        if (services.ToolRegistry is null) {
            TerminalHelper.WriteLine("工具注册表不可用。");
            TerminalHelper.WriteLine("正确写法: 在 jcc 会话内运行 /tools；离线查看可发现的工具目录: jcc tool tree（或 jcc tool find <关键词>）。");
            return ChatCommandResult.Continue();
        }

        var tools = await services.ToolRegistry.GetAllToolInfosAsync(context.CancellationToken).ConfigureAwait(false);
        if (tools.Count == 0) {
            TerminalHelper.WriteLine("没有注册的工具。");
            TerminalHelper.WriteLine("正确写法: 确认当前会话已加载工具后重试；离线查看可发现的工具目录: jcc tool tree。");
            return ChatCommandResult.Continue();
        }

        var matched = FilterTools(tools, filter, out var descriptionOnly);
        if (matched.Count == 0) {
            TerminalHelper.WriteLine($"没有名称或描述匹配「{filter}」的工具。");
            TerminalHelper.WriteLine($"共 {tools.Count} 个工具，输入 /tools 查看全部。");
            return ChatCommandResult.Continue();
        }

        TerminalHelper.NewLine();
        TerminalHelper.WriteLine(filter.Length == 0
            ? $"=== 可用工具 ({tools.Count}) ==="
            : $"=== 匹配「{filter}」的工具 ({matched.Count} / {tools.Count}) ===");
        TerminalHelper.NewLine();

        // 无关键词且工具很多：先给「按前缀分组」的概览 —— 401 个名字平铺列不出来，但「哪几类工具、各多少个」一眼能看完
        if (filter.Length == 0 && tools.Count > DetailLimit) {
            WriteGroupOverview(tools);
            TerminalHelper.NewLine();
            TerminalHelper.WriteLine($"{TerminalColors.Muted}看某组: /tools <前缀>（如 /tools search）；看单个工具参数: /tools <完整工具名>{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        // 命中多时只点名：列表是「有哪些」，参数是「怎么用」，两件事不该挤在同一次输出里
        if (matched.Count > DetailLimit) {
            var truncated = WriteNameList(matched);
            WriteDescriptionOnlyNote(descriptionOnly, filter);
            TerminalHelper.NewLine();
            TerminalHelper.WriteLine(truncated
                ? $"{TerminalColors.Muted}命中较多，加更精确的关键词收窄（如完整工具名）{AnsiStyleEnumConstants.Reset}"
                : $"{TerminalColors.Muted}看参数: /tools <完整工具名>{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        WriteToolDetails(matched);
        WriteDescriptionOnlyNote(descriptionOnly, filter);
        if (filter.Length == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}提示: /tools <关键词> 可按名称或描述过滤（如 /tools git）{AnsiStyleEnumConstants.Reset}");
        }
        return ChatCommandResult.Continue();
    }

    private static IReadOnlyList<ToolInfo> FilterTools(IReadOnlyList<ToolInfo> tools, string filter, out int descriptionOnly) {
        // 关键词过滤 — 385 条全量列表（约 65K 字符）在终端里无法检索，
        // 名称/描述任一命中即保留（大小写不敏感），并按命中数给下一步指引
        var nameMatched = filter.Length == 0
            ? tools
            : tools.Where(t => Contains(t.Name, filter)).ToList();

        // 名称没命中时才退回描述命中 — 否则「/tools search」里会混进 edit/glob 这类只是描述提到搜索的工具
        var matched = filter.Length == 0 || nameMatched.Count > 0
            ? nameMatched
            : tools.Where(t => Contains(t.Description, filter)).ToList();
        descriptionOnly = filter.Length == 0 || nameMatched.Count == 0
            ? 0
            : tools.Count(t => !Contains(t.Name, filter) && Contains(t.Description, filter));
        return matched;
    }

    private static void WriteToolDetails(IEnumerable<ToolInfo> matched) {
        foreach (var tool in matched.OrderBy(static tool => tool.Name, StringComparer.Ordinal)) {
            TerminalHelper.WriteLine($"  {ObjectSymbol.Gear.ToValue()} {tool.Name}");
            TerminalHelper.WriteLine($"     描述: {tool.Description}");
            if (!string.IsNullOrWhiteSpace(tool.ExecutionLabel)) {
                TerminalHelper.WriteLine($"     执行位: {tool.ExecutionLabel}");
            }
            if (!string.IsNullOrWhiteSpace(tool.RetryLabel)) {
                TerminalHelper.WriteLine($"     重试: {tool.RetryLabel}");
            }

            if (tool.InputSchema.Properties.Count > 0) {
                TerminalHelper.WriteLine("     参数:");
                var requiredSet = tool.InputSchema.Required is { Count: > 0 }
                    ? new HashSet<string>(tool.InputSchema.Required)
                    : null;
                foreach (var param in tool.InputSchema.Properties) {
                    var requiredTag = requiredSet is not null && requiredSet.Contains(param.Key) ? "(必需)" : "(可选)";
                    TerminalHelper.WriteLine($"       - {param.Key}: {param.Value.Type} {requiredTag}");
                }
            }
            TerminalHelper.NewLine();
        }
    }

    /// <summary>
    /// 按名称前缀（第一个 <c>-</c>/<c>_</c> 之前）给工具分组，只列够大的组 —— 401 个名字平铺没法读，
    /// 而「search 29、team 21、git 10」这种概览既回答了「有哪些」，也能直接下钻。
    /// </summary>
    /// <param name="tools">全部已注册工具。</param>
    private static void WriteGroupOverview(IReadOnlyList<ToolInfo> tools) {
        var groups = tools
            .GroupBy(static tool => PrefixOf(tool.Name), StringComparer.OrdinalIgnoreCase)
            .Select(static group => (Name: group.Key, Count: group.Count()))
            .OrderByDescending(static group => group.Count)
            .ThenBy(static group => group.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var shown = groups.Where(static group => group.Count >= GroupOverviewMinSize).ToList();
        var singles = groups.Where(static group => group.Count < GroupOverviewMinSize).Sum(static group => group.Count);

        TerminalHelper.WriteLine($"{TerminalColors.Muted}按名称前缀分成 {shown.Count} 组（括号内为工具数）{AnsiStyleEnumConstants.Reset}");
        for (var index = 0; index < shown.Count; index += GroupColumns) {
            var cells = shown.Skip(index).Take(GroupColumns)
                .Select(static group => Fit($"{group.Name}*({group.Count})", GroupCellWidth));
            TerminalHelper.WriteLine($"  {string.Concat(cells).TrimEnd()}");
        }

        if (singles > 0)
            TerminalHelper.WriteLine($"  {TerminalColors.Muted}另有 {singles} 个工具各自成组，用 /tools <关键词> 搜名字或描述{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>取名称前缀 — 分组粒度到第一个分隔符，<c>file_batch_edit</c> 与 <c>file_delete</c> 同组。</summary>
    /// <param name="name">工具名。</param>
    /// <returns>前缀（没有分隔符时就是全名）。</returns>
    private static string PrefixOf(string name) {
        var index = name.IndexOfAny(['-', '_']);
        return index > 0 ? name[..index] : name;
    }

    /// <summary>右侧补空格到固定宽度，最后一列可直接 TrimEnd — 分组概览靠它对齐。</summary>
    /// <param name="text">单元格文本。</param>
    /// <param name="width">目标宽度（字符数）。</param>
    /// <returns>补齐后的单元格（超宽时补两个空格分隔，不截断组名）。</returns>
    private static string Fit(string text, int width) =>
        text.Length >= width ? text + "  " : text.PadRight(width);

    /// <summary>只列工具名，每行若干个 — 几十个名字挤一行同样读不出来。</summary>
    /// <param name="tools">命中的工具（已按数量超过详情阈值）。</param>
    /// <returns>是否因上限被截断（决定尾部提示是「收窄」还是「看参数」）。</returns>
    private static bool WriteNameList(IReadOnlyList<ToolInfo> tools) {
        var ordered = tools.OrderBy(static tool => tool.Name, StringComparer.Ordinal).ToList();
        var shown = ordered.Count <= FilteredNameLimit ? ordered : ordered.Take(FilteredNameLimit).ToList();
        const int perLine = 3;
        for (var index = 0; index < shown.Count; index += perLine) {
            var line = string.Join("  ", shown.Skip(index).Take(perLine).Select(static tool => tool.Name));
            TerminalHelper.WriteLine($"  {line}");
        }

        if (ordered.Count <= shown.Count) return false;

        TerminalHelper.WriteLine($"  … 另有 {ordered.Count - shown.Count} 个未列出（加关键词缩小范围）");
        return true;
    }

    /// <summary>名称没命中、只有描述提到关键词的工具 — 单独一行交代，不混进名称名单。</summary>
    /// <param name="count">被排除的工具数。</param>
    /// <param name="filter">用户输入的关键词。</param>
    private static void WriteDescriptionOnlyNote(int count, string filter) {
        if (count <= 0) return;

        TerminalHelper.WriteLine($"  {TerminalColors.Muted}另有 {count} 个工具只在描述里提到「{filter}」，未列入（按名称过滤；可直接 /tools <完整工具名> 看它）{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>大小写不敏感包含判断（Null 安全 — 工具描述可能为空）。</summary>
    private static bool Contains(string? text, string filter) =>
        text is not null && text.Contains(filter, StringComparison.OrdinalIgnoreCase);
}