namespace JoinCode.ChatCommands;

/// <summary>
/// /help 命令 — 默认展示常用命令精简总览（一屏可见），"/help all" 输出完整分类列表，
/// 指定命令名时输出参数与示例详情，未知命令名时按描述关键词搜索（如 /help 登录）。
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Help, Description = "显示常用命令、搜索关键词或查看命令帮助", Usage = "/help [命令|关键词|all [页码]]", Category = ChatCommandCategory.Info, Aliases = ["?"], ExposeToMcp = true, IsAvailableWithoutLogin = true, ArgumentHint = "[命令|关键词|all [页码]]", Examples = ["/help", "/help model", "/help 登录", "/help all", "/help all 2"])]
public sealed class HelpCommand : ChatCommandBase {
    /// <summary>默认总览的常用命令顺序（按真实使用链路排列，仅展示当前注册表中存在的命令）。</summary>
    private static readonly string[] FeaturedCommandNames = [
        "login", "status", "model", "vendor",
        "plan", "permissions", "config",
        "compact", "resume", "clear",
        "help", "exit",
    ];

    /// <summary>执行 /help 命令 — 无参展示常用命令总览，all 展示完整分类列表，其他参数展示单命令详情或按关键词搜索。</summary>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var query = GetNormalizedArgs(context).TrimStart('/').Trim();
        if (ChatCommandBase.IsHelpFlag(query)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /help  |  /help model  |  /help 登录  |  /help all 2");
            return ChatCommandResult.Continue();
        }

        var services = context.GetCommandServices();
        if (services.CommandRegistry is null) {
            TerminalHelper.WriteLine("命令注册表不可用。");
            return ChatCommandResult.Continue();
        }

        var parts = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 0 && parts[0].Equals("all", StringComparison.OrdinalIgnoreCase)) {
            var page = 1;
            if (parts.Length > 2 || (parts.Length == 2 && (!int.TryParse(parts[1], out page) || page < 1))) {
                const string message = "用法: /help [命令|关键词|all [页码]]";
                ChatCommandErrorTelemetry.RecordMessage("help", message);
                TerminalHelper.WriteLine($"{TerminalColors.Error}{message}{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }

            await ShowAllCommandsAsync(context, services.CommandRegistry, page).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }

        if (query.Length > 0) {
            return ShowCommandHelp(services.CommandRegistry, query);
        }

        ShowOverview(services.CommandRegistry);
        return ChatCommandResult.Continue();
    }

    /// <summary>无参总览 — 一屏内展示高频命令，避免全量列表在 TUI 中落到屏尾隐藏常用命令。</summary>
    private static void ShowOverview(ChatCommandRegistry registry) {
        var commands = registry.GetCommandInfos().Where(c => !c.IsHidden).ToList();
        if (commands.Count == 0) {
            TerminalHelper.WriteLine("暂无可用命令。");
            return;
        }

        var byName = commands.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        var featured = new List<ChatCommandInfo>();
        foreach (var name in FeaturedCommandNames) {
            if (byName.TryGetValue(name, out var info)) {
                featured.Add(info);
            }
        }

        if (featured.Count == 0) {
            featured = commands.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Take(12).ToList();
        }

        TerminalHelper.WriteLine("常用命令（按使用顺序）:");
        // 总览只列命令名 + 一句话描述；长 Usage（如 /login 的多形态参数）留给 /help <命令>，
        // 否则列宽被单个命令撑爆，窄终端会换行错位。
        var maxNameWidth = featured.Max(c => DisplayWidth($"/{c.Name}"));
        var nameColumnWidth = Math.Max(16, maxNameWidth + 2);
        foreach (var cmd in featured) {
            var name = $"/{cmd.Name}";
            var description = cmd.Description ?? string.Empty;
            TerminalHelper.WriteLine($"  {PadToDisplayWidth(name, nameColumnWidth)}{description}");
        }

        TerminalHelper.WriteLine();
        TerminalHelper.WriteLine($"{TerminalColors.Muted}查看全部 {commands.Count} 个命令: /help all{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"{TerminalColors.Muted}查看单条命令详情: /help <命令>{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"{TerminalColors.Muted}不知道命令名可按描述搜索: /help <关键词>（如 /help 登录）{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>完整分类列表（/help all [页码]）— 按页切片避免长列表淹没屏幕，保留 TabPanel 分类输出。</summary>
    private static async Task ShowAllCommandsAsync(ChatCommandContext context, ChatCommandRegistry registry, int page) {
        var commands = registry.GetCommandInfos().Where(c => !c.IsHidden).ToList();
        if (commands.Count == 0) {
            TerminalHelper.WriteLine("暂无可用命令。");
            return;
        }

        var pageSize = FeatureFlagCatalog.GetInt("HelpCommand.AllPageSize"); // yaml默认 20
        var categories = CategorizeCommands(commands);
        var totalPages = Math.Max(1, (commands.Count + pageSize - 1) / pageSize);
        if (page > totalPages) {
            var pageError = $"页码超出范围: 第 {page} 页不存在（共 {totalPages} 页）";
            ChatCommandErrorTelemetry.RecordMessage("help", pageError);
            TerminalHelper.WriteLine($"{TerminalColors.Error}{pageError}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var pageItems = categories
            .SelectMany(group => group.Commands.Select(cmd => (group.Category, Command: cmd)))
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();
        var pageCategories = pageItems
            .GroupBy(item => item.Category)
            .Select(group => new CommandCategoryGroup(group.Key, group.Select(item => item.Command).ToList()))
            .ToList();
        var pageCommands = pageItems.Select(item => item.Command).ToList();

        TerminalHelper.WriteLine($"全部命令（第 {page}/{totalPages} 页，共 {commands.Count} 条）:");
        TerminalHelper.WriteLine();

        // 列宽按显示宽度（CJK 占 2 列）全局对齐；两端都夹住 —— 上限 44 防长用法把描述挤出屏，
        // 上限「终端宽 - 2」防整行超过终端宽度被硬折行（/goal /falv 的用法曾把描述挤到续行尾）
        var contentLimit = Math.Max(40, TerminalHelper.GetWidth() - 2);
        var maxUsageWidth = pageCommands.Max(c => DisplayWidth(c.Usage ?? string.Empty));
        var usageColumnWidth = Math.Min(Math.Max(24, maxUsageWidth + 2), Math.Min(44, Math.Max(24, contentLimit - 12)));

        var panel = BuildCommandsTabPanel(pageCategories, usageColumnWidth, contentLimit);

        await panel.ShowAsync(context.CancellationToken).ConfigureAwait(false);
        TerminalHelper.WriteLine();
        WritePageHints(page, totalPages);
    }

    private static TabPanel BuildCommandsTabPanel(
        List<CommandCategoryGroup> pageCategories,
        int usageColumnWidth,
        int contentLimit) {
        var tabs = pageCategories.Select(c => c.Category.ToValue()).ToArray();
        return new TabPanel(tabs, tabIndex => {
            var cat = pageCategories[tabIndex];
            var sb = new StringBuilder();
            foreach (var cmd in cat.Commands) {
                var usage = string.IsNullOrEmpty(cmd.Usage) ? $"/{cmd.Name}" : cmd.Usage;
                var description = cmd.Description ?? string.Empty;
                if (DisplayWidth(usage) > usageColumnWidth - 2) {
                    // 超长用法独占一行，描述另起缩进行 — 否则终端按宽度硬折，描述被粘到续行尾部
                    sb.AppendLine($"  {Elide(usage, contentLimit - 2)}");
                    if (description.Length > 0) {
                        sb.AppendLine($"      {description}");
                    }

                    continue;
                }

                sb.AppendLine($"  {PadToDisplayWidth(usage, usageColumnWidth)}{description}");
            }

            // TabPanel 会在内容后补空行 → 这里去掉尾部换行，避免两段之间出现两个空行
            return sb.ToString().TrimEnd();
        });
    }

    private static void WritePageHints(int page, int totalPages) {
        if (totalPages > 1) {
            var hints = new List<string>();
            if (page > 1) {
                hints.Add($"上一页: /help all {page - 1}");
            }
            if (page < totalPages) {
                hints.Add($"下一页: /help all {page + 1}");
            }
            TerminalHelper.WriteLine($"{TerminalColors.Muted}{string.Join(" · ", hints)}{AnsiStyleEnumConstants.Reset}");
        }
        TerminalHelper.WriteLine($"{TerminalColors.Muted}查看单条命令详情: /help <命令>（含别名与参数格式）{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>按显示宽度截断并加省略号（保留前缀语义 — 未截断时原样返回）。</summary>
    private static string Elide(string text, int maxWidth) {
        if (maxWidth <= 1 || DisplayWidth(text) <= maxWidth) {
            return text;
        }

        var sb = new StringBuilder();
        var width = 0;
        foreach (var ch in text) {
            var charWidth = CharWidth(ch);
            if (width + charWidth > maxWidth - 1) {
                break;
            }

            sb.Append(ch);
            width += charWidth;
        }

        return sb.Append('…').ToString();
    }

    /// <summary>
    /// 展示单个命令详情；未命中时给出最接近的命令建议，不打印整页帮助。
    /// </summary>
    private static ChatCommandResult ShowCommandHelp(ChatCommandRegistry registry, string query) {
        var parts = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1) {
            const string message = "用法: /help [命令|关键词|all [页码]]";
            ChatCommandErrorTelemetry.RecordMessage("help", message);
            TerminalHelper.WriteLine($"{TerminalColors.Error}{message}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var name = parts[0];
        var info = registry.GetCommandInfos()
            .Where(c => !c.IsHidden)
            .FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)
                || c.Aliases.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase)));
        if (info is null) {
            if (TryShowKeywordMatches(registry, name)) {
                return ChatCommandResult.Continue();
            }

            WriteCommandNotFound(registry, name);
            return ChatCommandResult.Continue();
        }

        PrintCommandDetails(info);
        return ChatCommandResult.Continue();
    }

    private static void WriteCommandNotFound(ChatCommandRegistry registry, string name) {
        var notFound = $"未找到命令: {name}";
        ChatCommandErrorTelemetry.RecordMessage("help", notFound);
        TerminalHelper.WriteLine($"{TerminalColors.Error}{notFound}{AnsiStyleEnumConstants.Reset}");
        if (registry.TrySuggestClosestCommandName(name, out var suggestion)) {
            TerminalHelper.WriteLine($"你是不是要找 /{suggestion}？输入 /help {suggestion} 查看用法。");
        } else {
            TerminalHelper.WriteLine("输入 /help 查看常用命令，或 /help all 查看全部命令。");
        }
        // DSG069：自定义命令靠目录约定，不靠配置键 —— 未命中时直接告诉用户去哪建文件
        if (ExtensionPointRegistry.Get("commands") is { } commandsPoint)
            TerminalHelper.WriteLine($"自定义命令：在 {ExtensionPointRegistry.DisplayPath(commandsPoint)} 新建 Markdown 文件（文件名即命令名）。");
    }

    private static void PrintCommandDetails(ChatCommandInfo info) {
        TerminalHelper.WriteLine($"命令: /{info.Name}");
        TerminalHelper.WriteLine($"分类: {info.Category.ToValue()}");
        TerminalHelper.WriteLine($"描述: {info.Description}");
        TerminalHelper.WriteLine($"用法: {info.Usage}");
        if (info.Arguments is { Count: > 0 } arguments) {
            TerminalHelper.WriteLine("参数:");
            foreach (var arg in arguments) {
                var type = string.IsNullOrWhiteSpace(arg.ItemsType) ? arg.Type : $"{arg.Type}<{arg.ItemsType}>";
                var required = arg.Required ? "必填" : "可选";
                var defaultText = string.IsNullOrWhiteSpace(arg.Default) ? string.Empty : $"，默认: {arg.Default}";
                TerminalHelper.WriteLine($"  {arg.Name} ({type}，{required}{defaultText}) {arg.Description}");
                if (arg.Enum is { Length: > 0 }) {
                    TerminalHelper.WriteLine($"    可选值: {string.Join(", ", arg.Enum)}");
                }
                if (!string.IsNullOrWhiteSpace(arg.ItemsDescription)) {
                    TerminalHelper.WriteLine($"    元素: {arg.ItemsDescription}");
                }
            }
        } else if (!string.IsNullOrWhiteSpace(info.ArgumentHint)
            && !string.Equals(info.ArgumentHint, info.Usage, StringComparison.Ordinal)) {
            TerminalHelper.WriteLine($"参数: {info.ArgumentHint}");
        }

        if (info.Examples is { Count: > 0 } examples) {
            TerminalHelper.WriteLine("示例:");
            foreach (var example in examples) {
                TerminalHelper.WriteLine($"  {example}");
            }
        }

        if (info.Aliases.Length > 0) {
            TerminalHelper.WriteLine($"别名: {string.Join("、", info.Aliases.Select(a => "/" + a))}");
        }
    }

    /// <summary>按描述关键词搜索命令（中文新手不知道英文命令名时可用）；返回是否命中至少一条。</summary>
    private static bool TryShowKeywordMatches(ChatCommandRegistry registry, string keyword) {
        var matches = registry.GetCommandInfos()
            .Where(c => !c.IsHidden)
            .Where(c => (c.Description?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)
                || c.Aliases.Any(a => a.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (matches.Count == 0) {
            return false;
        }

        TerminalHelper.WriteLine($"没有名为「{keyword}」的命令，按描述匹配到 {matches.Count} 条:");
        var shown = matches.Take(12).ToList();
        var nameColumnWidth = Math.Max(16, shown.Max(c => DisplayWidth($"/{c.Name}")) + 2);
        foreach (var cmd in shown) {
            var description = Elide(cmd.Description ?? string.Empty, Math.Max(16, TerminalHelper.GetWidth() - nameColumnWidth - 4));
            TerminalHelper.WriteLine($"  {PadToDisplayWidth($"/{cmd.Name}", nameColumnWidth)}{description}");
        }

        if (matches.Count > 12) {
            TerminalHelper.WriteLine($"  …还有 {matches.Count - 12} 条，请输入更精确的关键词或使用 /help all");
        }

        TerminalHelper.WriteLine();
        TerminalHelper.WriteLine($"{TerminalColors.Muted}查看命令详情: /help <命令>{AnsiStyleEnumConstants.Reset}");
        return true;
    }

    /// <summary>按显示宽度右侧补空格 — C# PadRight 按字符数计宽，中文宽字符会错位。</summary>
    private static string PadToDisplayWidth(string text, int targetWidth) {
        var padding = targetWidth - DisplayWidth(text);
        return padding > 0 ? text + new string(' ', padding) : text + " ";
    }

    private static int DisplayWidth(string text) {
        var width = 0;
        foreach (var ch in text) {
            width += CharWidth(ch);
        }

        return width;
    }

    private static int CharWidth(char ch) =>
        ch >= 0x1100 && (ch <= 0x115F
            || ch >= 0x2E80 && ch <= 0xA4CF
            || ch >= 0xAC00 && ch <= 0xD7A3
            || ch >= 0xF900 && ch <= 0xFAFF
            || ch >= 0xFE30 && ch <= 0xFE4F
            || ch >= 0xFF00 && ch <= 0xFF60
            || ch >= 0xFFE0 && ch <= 0xFFE6
            || ch >= 0x4E00 && ch <= 0x9FFF
            || ch >= 0x3000 && ch <= 0x303F)
            ? 2 : 1;

    /// <summary>
    /// 使用 ChatCommandInfo.Category 分组 — 特性解耦，每个命令自己声明分类
    /// </summary>
    private static List<CommandCategoryGroup> CategorizeCommands(List<ChatCommandInfo> commands) {
        // 按分类枚举顺序分组，保持一致的展示顺序
        var groups = new Dictionary<ChatCommandCategory, List<ChatCommandInfo>>();

        foreach (var cmd in commands.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)) {
            if (!groups.TryGetValue(cmd.Category, out var list)) {
                list = [];
                groups[cmd.Category] = list;
            }
            list.Add(cmd);
        }

        // 按枚举定义顺序输出（会话→模型→代码→...→其他）
        var result = new List<CommandCategoryGroup>();
        foreach (var cat in Enum.GetValues<ChatCommandCategory>()) {
            if (groups.TryGetValue(cat, out var cmds) && cmds.Count > 0) {
                result.Add(new CommandCategoryGroup(cat, cmds));
            }
        }

        return result;
    }

    private sealed record CommandCategoryGroup(ChatCommandCategory Category, List<ChatCommandInfo> Commands);
}