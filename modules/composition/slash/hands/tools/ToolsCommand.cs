
namespace JoinCode.ChatCommands;

/// <summary>
/// /tools 命令 - 显示可用工具列表及参数（可用关键词过滤）
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Tools, Description = "显示可用工具列表（/tools <关键词> 过滤）", Usage = "/tools [关键词]", Category = ChatCommandCategory.Tools, ArgumentHint = "[关键词]", ExposeToMcp = true, IsAvailableWithoutLogin = true)]
public sealed class ToolsCommand : ChatCommandBase {
    /// <summary>
    /// 异步执行 /tools 命令，显示可用工具列表及参数
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var services = context.GetCommandServices();
        if (services.ToolRegistry is null) {
            TerminalHelper.WriteLine("工具注册表不可用。");
            return ChatCommandResult.Continue();
        }

        var tools = await services.ToolRegistry.GetAllToolInfosAsync(context.CancellationToken).ConfigureAwait(false);

        if (tools.Count == 0) {
            TerminalHelper.WriteLine("没有注册的工具。");
            return ChatCommandResult.Continue();
        }

        // 关键词过滤 — 385 条全量列表（约 65K 字符）在终端里无法检索，
        // 名称/描述任一命中即保留（大小写不敏感），并按命中数给下一步指引
        var filter = GetNormalizedArgs(context).Trim();
        var matched = filter.Length == 0
            ? tools
            : tools.Where(t => Contains(t.Name, filter) || Contains(t.Description, filter)).ToList();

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

        foreach (var tool in matched) {
            TerminalHelper.WriteLine($"  {ObjectSymbol.Gear.ToValue()} {tool.Name}");
            TerminalHelper.WriteLine($"     描述: {tool.Description}");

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

        if (filter.Length == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}提示: /tools <关键词> 可按名称或描述过滤（如 /tools git）{AnsiStyleEnumConstants.Reset}");
        }

        return ChatCommandResult.Continue();
    }

    /// <summary>大小写不敏感包含判断（Null 安全 — 工具描述可能为空）。</summary>
    private static bool Contains(string? text, string filter) =>
        text is not null && text.Contains(filter, StringComparison.OrdinalIgnoreCase);
}