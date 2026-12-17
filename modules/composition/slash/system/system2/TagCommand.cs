
namespace JoinCode.ChatCommands;

/// <summary>
/// /tag 命令 — 为当前会话添加或管理标签
/// 通过 ISessionTagService 执行 add、remove、list 操作
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Tag, Description = "为当前会话添加或管理标签", Usage = "/tag [add|remove|list] [tag_name]", Category = ChatCommandCategory.System, ArgumentHint = "[add|remove|list] [tag]", IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "标签操作", Enum = new[] { "add", "remove", "list" })]
[ChatCommandArg("tag_name", Type = "string", Description = "标签名称")]
public sealed class TagCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /tag 命令 — 根据子操作分发添加、移除、列出标签
    /// </summary>
    /// <param name="context">命令执行上下文，包含参数、会话 ID 等</param>
    /// <returns>命令执行结果（始终为 Continue，表示不中断主对话流）</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetNormalizedArgs(context);
        var tagService = context.GetCommandServices().SessionTagService;

        if (ChatCommandBase.IsHelpFlag(args)) {
            PrintUsage();
            return ChatCommandResult.Continue();
        }

        if (tagService is not null) {
            await tagService.InitializeAsync(context.CancellationToken).ConfigureAwait(false);
        }

        if (string.IsNullOrEmpty(args)) {
            return await ListTagsAsync(context, tagService).ConfigureAwait(false);
        }

        // /tag list 是只读子命令，必须先把 list 摘出来，避免 "list extra" 被当作
        // 未知操作，也避免后续 add/remove 整串吞参。
        if (ChatCommandBase.TryTakeSubCommand(args, "list", out var listArgs)) {
            if (!string.IsNullOrEmpty(listArgs)) {
                TerminalHelper.WriteLine("用法: /tag list");
                return ChatCommandResult.Continue();
            }
            return await ListTagsAsync(context, tagService).ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "add", out var tagName)) {
            return await HandleTagMutationAsync(context, tagService, tagName, "add").ConfigureAwait(false);
        }

        if (ChatCommandBase.TryTakeSubCommand(args, "remove", out var tagToRemove)) {
            return await HandleTagMutationAsync(context, tagService, tagToRemove, "remove").ConfigureAwait(false);
        }

        if (tagService is null) {
            return await HandleMissingService().ConfigureAwait(false);
        }

        TerminalHelper.WriteLine($"未知操作: {args}");
        TerminalHelper.WriteLine("支持: add, remove, list");
        return ChatCommandResult.Continue();
    }

    private static Task<ChatCommandResult> HandleTagMutationAsync(ChatCommandContext context, ISessionTagService? tagService, string? tagName, string action) {
        tagName = tagName is null ? null : ChatCommandBase.Unquote(tagName);
        if (ChatCommandBase.IsHelpFlag(tagName)) {
            PrintUsage();
            return Task.FromResult(ChatCommandResult.Continue());
        }
        if (!string.IsNullOrEmpty(tagName) && tagName.StartsWith("-", StringComparison.Ordinal)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {tagName}。用法: /tag {action} <tag_name>{AnsiStyleEnumConstants.Reset}");
            return Task.FromResult(ChatCommandResult.Continue());
        }
        if (string.IsNullOrEmpty(tagName)) {
            TerminalHelper.WriteLine($"用法: /tag {action} <tag_name>");
            return Task.FromResult(ChatCommandResult.Continue());
        }
        if (tagService is null) {
            return HandleMissingService();
        }

        if (action == "add") {
            var added = tagService.AddTag(context.SessionId, tagName);
            TerminalHelper.WriteLine(added ? $"已添加标签: {tagName}" : $"标签已存在: {tagName}");
        } else {
            var removed = tagService.RemoveTag(context.SessionId, tagName);
            TerminalHelper.WriteLine(removed ? $"已移除标签: {tagName}" : $"标签不存在: {tagName}");
        }

        return Task.FromResult(ChatCommandResult.Continue());
    }

    private static Task<ChatCommandResult> HandleMissingService() {
        if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            TerminalHelper.WriteLine("会话标签服务未初始化");
        }
        return Task.FromResult(ChatCommandResult.Continue());
    }

    private static void PrintUsage() {
        TerminalHelper.WriteLine("用法: /tag [add|remove|list] [tag_name]");
        TerminalHelper.WriteLine("子命令: add <tag_name> 添加标签 · remove <tag_name> 移除标签 · list 列出标签");
    }

    private static Task<ChatCommandResult> ListTagsAsync(ChatCommandContext context, ISessionTagService? tagService) {
        TerminalHelper.WriteLine("会话标签:");

        if (tagService is null) {
            TerminalHelper.WriteLine("  会话标签服务未初始化");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        var tags = tagService.GetTags(context.SessionId);
        if (!tags.Any()) {
            TerminalHelper.WriteLine("  (暂无标签)");
        } else {
            foreach (var tag in tags) {
                TerminalHelper.WriteLine($"  #{tag}");
            }
        }

        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("使用 /tag add <name> 添加标签");
        TerminalHelper.WriteLine("使用 /tag remove <name> 移除标签");
        return Task.FromResult(ChatCommandResult.Continue());
    }
}