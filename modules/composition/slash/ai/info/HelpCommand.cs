namespace JoinCode.ChatCommands;

/// <summary>
/// /help 命令 - 显示所有可用命令帮助；带参数时显示单条命令详情
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Help, Description = "显示可用命令帮助（/help <命令> 查看单条）", Usage = "/help [命令]", Category = ChatCommandCategory.Info, ArgumentHint = "[命令]", Aliases = ["?"], ExposeToMcp = true, IsAvailableWithoutLogin = true)]
public sealed class HelpCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /help 命令 — 带参数时展示该命令详情（用法/别名/参数提示/分类），
    /// 无参数时按分类分组展示所有可用命令的用法和描述,通过 TabPanel 提供分类切换
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>表示命令执行完成的任务,结果为继续会话</returns>
    public override Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var services = context.GetCommandServices();
        if (services.CommandRegistry is null) {
            TerminalHelper.WriteLine("命令注册表不可用。");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        var registry = services.CommandRegistry;

        // /help <命令> — 与 CLI 的 `jcc -h /<命令>` 同一意图，此前参数被静默忽略只能翻全量列表
        var topic = GetNormalizedArgs(context);
        if (topic.Length > 0) {
            ShowCommandDetail(topic, registry.GetCommandInfos().ToList(), registry);
            return Task.FromResult(ChatCommandResult.Continue());
        }

        // IsHidden 命令（/buddy /chrome /mobile 等）只登记不公开，帮助列表不展示
        var commands = registry.GetCommandInfos().Where(c => !c.IsHidden).ToList();

        // 按分类分组 — 直接使用 ChatCommandInfo.Category（特性解耦，无需中央映射表）
        var categories = CategorizeCommands(commands);

        var tabs = categories.Select(c => c.Category.ToValue()).ToArray();

        // 使用列宽按显示宽度（CJK 占 2 列）全局对齐；超长用法（如 /session [...]）独占一列后单空格接描述
        var maxUsageWidth = commands.Count == 0 ? 0 : commands.Max(c => DisplayWidth(c.Usage ?? string.Empty));
        var usageColumnWidth = Math.Min(Math.Max(24, maxUsageWidth + 2), 44);

        var panel = new TabPanel(tabs, tabIndex => {
            var cat = categories[tabIndex];
            var sb = new StringBuilder();
            // 标签页名由 TabPanel 统一渲染，内容不再重复分类表头（无交互宿主拍平输出时会出现双表头）
            foreach (var cmd in cat.Commands) {
                sb.AppendLine($"  {PadToDisplayWidth(cmd.Usage ?? string.Empty, usageColumnWidth)}{cmd.Description}");
            }
            return sb.ToString();
        });

        return panel.ShowAsync(context.CancellationToken)
            .ContinueWith(_ => ChatCommandResult.Continue(), TaskContinuationOptions.ExecuteSynchronously);
    }

    /// <summary>
    /// 单命令详情 — <c>/help &lt;命令&gt;</c>（与 CLI 的 <c>jcc -h /&lt;命令&gt;</c> 同一意图）：
    /// 名/别名均可命中（<c>/help mem</c> → /memory），未知命令给拼写近邻与总入口，不留"参数被忽略"的黑洞。
    /// </summary>
    private static void ShowCommandDetail(string topic, List<ChatCommandInfo> commands, ChatCommandRegistry registry) {
        var name = topic.Trim().TrimStart('/').Trim();
        if (name.Length == 0) {
            TerminalHelper.WriteLine("用法: /help [命令] — 例如 /help model");
            return;
        }

        var info = commands.FirstOrDefault(c =>
            c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
            || c.Aliases.Any(alias => alias.Equals(name, StringComparison.OrdinalIgnoreCase)));
        if (info is null) {
            var hint = registry.TrySuggestClosestCommandName(name, out var suggestion)
                ? $"（是否想输入 /{suggestion}？）"
                : string.Empty;
            TerminalHelper.WriteLine($"{TerminalColors.Error}未找到命令: /{name}{hint}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("输入 /help 查看全部命令");
            return;
        }

        TerminalHelper.WriteLine($"{AnsiStyleEnumConstants.Bold}/{info.Name}{AnsiStyleEnumConstants.Reset}  {info.Description}");
        TerminalHelper.WriteLine($"  分类: {info.Category.ToValue()}");
        TerminalHelper.WriteLine($"  用法: {(string.IsNullOrEmpty(info.Usage) ? $"/{info.Name}" : info.Usage)}");
        if (info.Aliases.Length > 0) {
            TerminalHelper.WriteLine($"  别名: {string.Join("  ", info.Aliases.Select(static alias => $"/{alias}"))}");
        }

        if (!string.IsNullOrEmpty(info.ArgumentHint)) {
            TerminalHelper.WriteLine($"  参数: {info.ArgumentHint}");
        }

        TerminalHelper.WriteLine($"{TerminalColors.Muted}输入 /help 查看全部命令{AnsiStyleEnumConstants.Reset}");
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

        foreach (var cmd in commands) {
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