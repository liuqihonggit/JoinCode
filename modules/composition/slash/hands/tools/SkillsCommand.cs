namespace JoinCode.ChatCommands;

/// <summary>
/// /skills 命令 — 查看可用技能（自定义命令），支持列表浏览和详情查看
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Skills, Description = "查看可用技能（自定义命令）", Usage = "/skills [list|info <skill-name>]", Category = ChatCommandCategory.Tools, IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "操作：list(列出技能) 或 info(查看技能详情)", Enum = new[] { "list", "info" })]
[ChatCommandArg("skill-name", Type = "string", Description = "技能名称,仅在 action=info 时使用")]
public sealed class SkillsCommand : IChatCommand {
    /// <summary>命令名称</summary>
    public string Name => ChatCommandNameEnumConstants.Skills;
    /// <summary>命令描述</summary>
    public string Description => "查看可用技能（自定义命令）";
    /// <summary>命令用法</summary>
    public string Usage => "/skills [list|info <skill-name>]";
    /// <summary>命令别名</summary>
    public string[] Aliases => new[] { "skill" };
    /// <summary>参数提示</summary>
    public string ArgumentHint => "[list|info <skill-name>]";
    /// <summary>是否隐藏命令</summary>
    public bool IsHidden => false;

    /// <summary>
    /// 异步执行 /skills 命令
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length > 0 && ChatCommandBase.IsHelpFlag(args[0])) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("可用操作: list, info <skill-name>");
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
            ShowSkillInfo(context, args);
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

        // 拼错的子命令不能静默回退成列表：/skills infoo 会看起来执行成功，实际什么也没说明
        if (args.Length > 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知操作: {args[0]}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        await ListSkillsAsync(context).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    /// <summary>
    /// 列出技能（交互式选择器）
    /// 对齐 TS: SkillsMenu — 上下键选择技能+Enter查看详情+Esc取消
    /// </summary>
    private static async Task ListSkillsAsync(ChatCommandContext context) {
        var customCommands = GetCustomCommands(context);

        if (customCommands.Count == 0) {
            TerminalHelper.WriteLine("  当前无自定义技能");
            TerminalHelper.NewLine();
            TerminalHelper.WriteLine("  创建技能:");
            TerminalHelper.WriteLine("    项目级: .jcc/commands/<skill-name>.md");
            TerminalHelper.WriteLine("    用户级: ~/.jcc/commands/<skill-name>.md");
            TerminalHelper.WriteLine("    兼容: .claude/commands、.codex/commands、.trae/commands 同样会被加载");
            return;
        }

        // 交互模式：使用 Selector 组件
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

            // 选择后显示详情
            ShowSkillDetail(result.Selected);
            return;
        }

        // 非交互模式回退：纯文本列表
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

    /// <summary>
    /// 显示技能详情（从选择器选择后调用）
    /// </summary>
    private static void ShowSkillDetail(CustomCommand match) {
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

    private static void ShowSkillInfo(ChatCommandContext context, string[] args) {
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /skills info <skill-name>{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /skills 查看全部可用技能{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var skillName = ChatCommandBase.Unquote(args[1]);
        var customCommands = GetCustomCommands(context);
        var match = customCommands.Find(c =>
            c.FullName.Equals(skillName, StringComparison.OrdinalIgnoreCase) ||
            c.Name.Equals(skillName, StringComparison.OrdinalIgnoreCase));

        if (match is null) {
            TerminalHelper.WriteLine($"未知技能: {skillName}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /skills 查看全部可用技能{AnsiStyleEnumConstants.Reset}");
            return;
        }

        TerminalHelper.WriteLine($"名称: {match.FullName}");
        if (!string.IsNullOrEmpty(match.Description)) {
            TerminalHelper.WriteLine($"描述: {match.Description}");
        }
        TerminalHelper.WriteLine($"来源: {match.SourcePath}");
        TerminalHelper.WriteLine($"禁用模型调用: {(match.DisableModelInvocation ? "是" : "否")}");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("内容预览:");
        var preview = match.Content.Length > 200 ? match.Content.SafeTruncate(200) : match.Content;
        TerminalHelper.WriteLine($"  {preview}");
    }

    private static List<CustomCommand> GetCustomCommands(ChatCommandContext context) {
        var commands = new List<CustomCommand>();
        var registry = context.GetCommandServices().CommandRegistry;
        if (registry is null) return commands;

        foreach (var (_, cmd) in registry.GetAllCommands()) {
            if (cmd is CustomChatCommand customCmd) {
                commands.Add(customCmd.Command);
            }
        }

        return commands;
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