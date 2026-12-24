namespace JoinCode.ChatCommands;

/// <summary>
/// /session 命令 — 对齐 TS session/
/// TS 使用会话管理窗口，列出/恢复/删除历史会话
/// 对齐内容：list+resume+delete 会话操作
/// 架构差异：TS 有 React 交互式会话选择器，C# 为命令行操作
/// 待办：需要 SessionStore 服务实现会话持久化和恢复
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Session, Description = "管理历史会话", Usage = "/session [list|resume|delete] [id]", Category = ChatCommandCategory.Session, Aliases = ["sessions"], ArgumentHint = "[list|resume|delete]", IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "操作: list=列出历史会话, resume=恢复会话, delete=删除会话", Enum = new[] { "list", "resume", "delete" })]
[ChatCommandArg("id", Type = "string", Description = "会话 ID 或标题关键词（resume/delete 时需要）")]
public sealed class SessionCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /session 命令，根据子操作分发到 list/resume/delete 会话管理逻辑。
    /// </summary>
    /// <param name="context">命令执行上下文。</param>
    /// <returns>命令执行结果。</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length > 0 && ChatCommandBase.IsHelpFlag(args[0])) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("支持: list, resume <id>, delete <id>");
            return ChatCommandResult.Continue();
        }
        var action = args.Length > 0 ? args[0].ToLowerInvariant() : "list";

        switch (action) {
            case CrudActionEnumConstants.List:
            case CrudActionEnumConstants.Ls:
            if (args.Length == 2 && ChatCommandBase.IsHelpFlag(args[1])) {
                TerminalHelper.WriteLine("用法: /session list");
                break;
            }
            if (RejectExtraArguments(args, 1, "用法: /session list")) break;
            await ShowSessionList(context).ConfigureAwait(false);
            break;
            case "resume" or "open":
            var resumeId = args.Length > 1 ? args[1] : null;
            if (resumeId is not null && ChatCommandBase.IsHelpFlag(resumeId)) {
                TerminalHelper.WriteLine("用法: /session resume <id>");
                break;
            }
            if (resumeId is not null && resumeId.StartsWith('-')) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {resumeId}{AnsiStyleEnumConstants.Reset}");
                TerminalHelper.WriteLine("用法: /session resume <id>");
                break;
            }
            if (RejectExtraArguments(args, 2, "用法: /session resume <id>")) break;
            await ResumeSession(context, resumeId).ConfigureAwait(false);
            break;
            case CrudActionEnumConstants.Delete:
            case CrudActionEnumConstants.Rm:
            var deleteId = args.Length > 1 ? args[1] : null;
            if (deleteId is not null && ChatCommandBase.IsHelpFlag(deleteId)) {
                TerminalHelper.WriteLine("用法: /session delete <id>");
                break;
            }
            // 删除不可恢复：多写的 token 不能被静默忽略，否则用户以为删的是整段描述
            if (deleteId is not null && deleteId.StartsWith('-')) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {deleteId}{AnsiStyleEnumConstants.Reset}");
                TerminalHelper.WriteLine("用法: /session delete <id>");
                break;
            }
            if (RejectExtraArguments(args, 2, "用法: /session delete <id>")) break;
            await DeleteSession(context, deleteId).ConfigureAwait(false);
            break;
            default:
            TerminalHelper.WriteLine($"未知操作: {action}");
            TerminalHelper.WriteLine("支持: list, resume, delete");
            break;
        }

        return ChatCommandResult.Continue();
    }

    /// <summary>多余参数直接报错 — 静默忽略会让 /session delete a b 看起来删对了对象。</summary>
    private static bool RejectExtraArguments(string[] args, int consumed, string usage) {
        if (args.Length <= consumed) return false;

        TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', args[consumed..])}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine(usage);
        return true;
    }

    private static async Task ShowSessionList(ChatCommandContext context) {
        await ResumeCommand.ListSessionsAsync(context, showAllProjects: false).ConfigureAwait(false);
    }

    private static async Task ResumeSession(ChatCommandContext context, string? id) {
        if (string.IsNullOrEmpty(id)) {
            TerminalHelper.WriteLine("用法: /session resume <id>");
            return;
        }

        await ResumeCommand.ResumeSessionAsync(SessionId.From(id), context, ResumeEntrypoint.SlashCommandSessionId).ConfigureAwait(false);
    }

    /// <summary>交互宿主（TUI 选择器 / 非管道终端）才需要二次确认；与 ResumeCommand 的宿主判定同源。</summary>
    private static bool ShouldConfirmDelete(ChatCommandContext context) =>
        context.Confirm is not null
        && (context.BeginSessionPicker is not null || !Core.Utils.TestEnvironmentDetector.IsNonInteractive);

    private static async Task DeleteSession(ChatCommandContext context, string? id) {
        if (string.IsNullOrEmpty(id)) {
            TerminalHelper.WriteLine("用法: /session delete <id>");
            return;
        }

        // 删除的是整份会话目录（不可恢复），且当前会话边写边删会破坏 transcript
        if (string.Equals(id, context.SessionId.Value, StringComparison.OrdinalIgnoreCase)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}不能删除当前正在使用的会话，请切换/退出后再删除{AnsiStyleEnumConstants.Reset}");
            return;
        }

        // 交互宿主（TUI 注入选择器 / 终端非管道）删除前确认；管道脚本保持显式 ID 直删
        if (ShouldConfirmDelete(context)) {
            const string prompt = "该会话记录将被永久删除，确定继续吗？";
            var confirmed = context.Confirm is { } confirm
                ? confirm(prompt)
                : await Confirmation.ConfirmAsync(prompt, context.CancellationToken).ConfigureAwait(false);
            if (!confirmed) {
                TerminalHelper.WriteLine($"{TerminalColors.Muted}已取消删除{AnsiStyleEnumConstants.Reset}");
                return;
            }
        }

        var transcriptService = ChatCommandBase.GetService<ITranscriptService>(context, typeof(ITranscriptService));
        if (transcriptService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}ITranscriptService 不可用，无法删除会话{AnsiStyleEnumConstants.Reset}");
            return;
        }

        if (!await transcriptService.TranscriptExistsAsync(SessionId.From(id), context.CancellationToken).ConfigureAwait(false)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}会话不存在: {id}（运行 /session list 查看可用会话）{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var deleted = await transcriptService.DeleteTranscriptAsync(SessionId.From(id), context.CancellationToken).ConfigureAwait(false);
        if (deleted) {
            TerminalHelper.WriteLine($"{TerminalColors.Success}已删除会话: {id}{AnsiStyleEnumConstants.Reset}");
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}删除失败: {id}（会话存在但未删除；设 JCC_DEBUGLOG=1 重跑可看详细日志）{AnsiStyleEnumConstants.Reset}");
        }
    }
}