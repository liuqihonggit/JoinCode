namespace NativeTui.Core.Repl;

/// <summary>
/// 命令交互对话框消息项（TASK065 F2）— 斜杠命令 confirm/prompt/readPassword 挂起时插入滚动区：
/// 视觉对齐 PermissionRequestItem（顶边框 permission 色 + bold 标题 + 3 缩进消息行 +
/// Select 数字前缀选项 + Esc 取消提示），confirm 两档（1.Yes / 2.No 焦点 ❯ suggestion）；
/// prompt 形态为输入行（❯ suggestion + 输入缓冲 + 行尾反色光标块）；password 形态回显
/// PasswordMask 等宽遮蔽（TASK065 F2b — 明文仅存协调器数据层，渲染层不落明文）。
/// 消息支持多行（如 /login 供应商列表）— 每行独立渲染并按行数扩展高度，
/// 避免 TUI 中命令执行期输出被捕获到命令结束后才上屏，用户在交互时看不到上下文。
/// 状态源 = CommandDialogCoordinator（消息/焦点/输入缓冲/形态），Begin 时插入 Messages，Complete 时移除。
/// </summary>
public sealed class CommandDialogItem(CommandDialogCoordinator coordinator) : IScrollItem
{
    /// <summary>固定标题（对齐权限对话框 "Tool use" 的领域命名形态 — 中文界面统一中文标题）。</summary>
    private const string Title = "命令";

    /// <summary>confirm 两档选项标签。</summary>
    private static readonly string[] ConfirmOptionLabels = ["确认", "取消"];

    /// <summary>协调器（消息/焦点/输入状态的唯一来源）。</summary>
    public CommandDialogCoordinator Coordinator { get; } = coordinator;

    /// <summary>内容高度 = margin1 + 边框1 + 标题1 + 空行1 + 消息行数 N + 空行1 +
    /// confirm 选项2 + Esc margin1 + Esc1（=N+9）/ prompt 输入1 + Esc margin1 + Esc1（=N+8）。</summary>
    public int MeasureHeight(int width) =>
        (Coordinator.IsPrompt ? 8 : 9) + MessageLineCount(Coordinator.Message);

    /// <summary>渲染：按固定行序绘制（状态由 Coordinator 投影 — 挂起被清除时只画空 margin）。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        var message = Coordinator.Message;
        if (message is null)
        {
            return;
        }

        var row = frame.Y + 1;
        MessageRenderer.RenderPermissionBorder(screen, DialogLayout.RowFrame(frame, row++), theme);
        MessageRenderer.RenderPermissionTitle(screen, DialogLayout.RowFrame(frame, row++), theme, Title);
        row++;
        foreach (var line in SplitMessageLines(message))
        {
            MessageRenderer.RenderPermissionDescription(screen, DialogLayout.RowFrame(frame, row++), theme, line);
        }

        row++;
        if (Coordinator.IsPrompt)
        {
            RenderPromptInputRow(screen, DialogLayout.RowFrame(frame, row++), theme);
        }
        else
        {
            for (var i = 0; i < CommandDialogCoordinator.ConfirmOptionCount; i++)
            {
                MessageRenderer.RenderPermissionOption(screen, DialogLayout.RowFrame(frame, row++), theme, i, ConfirmOptionLabels[i], i == Coordinator.ConfirmFocusIndex);
            }
        }

        row++;
        MessageRenderer.RenderPermissionEscHint(screen, DialogLayout.RowFrame(frame, row), theme);
    }

    /// <summary>消息行数（空消息按 1 行计 — 与既有单行对话框高度兼容）。</summary>
    private static int MessageLineCount(string? message) =>
        Math.Max(1, SplitMessageLines(message).Length);

    /// <summary>消息按换行拆分（统一 CRLF/CR 为 LF），空字符串保留一个空行槽位。</summary>
    private static string[] SplitMessageLines(string? message) =>
        string.IsNullOrEmpty(message)
            ? [string.Empty]
            : message.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    /// <summary>prompt 输入行 — 3 缩进 ❯ suggestion + 输入缓冲 + 行尾反色光标块（输入光标语义）；
    /// 密文形态（TASK065 F2b）回显 PasswordMask 等宽遮蔽 — 长度 1:1 保持，光标块/退格语义不变。</summary>
    private void RenderPromptInputRow(Screen screen, Rect frame, Theme theme)
    {
        var suggestion = screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle { Foreground = theme.Suggestion }));
        var col = screen.WriteText(frame.Y, frame.X, "   ❯ ", suggestion, frame.Right);
        var echo = Coordinator.IsPassword ? PasswordMask.Of(Coordinator.PromptInput) : Coordinator.PromptInput;
        col = screen.WriteText(frame.Y, col, echo, 0, frame.Right);
        if (col < frame.Right)
        {
            var inverse = screen.Styles.GetOrAdd(new TextStyle { Inverse = true });
            screen[frame.Y, col] = new Cell(new Rune(' '), inverse, CellWidth.Default);
        }
    }

    /// <summary>单行 frame（Y 为该渲染行，高度 1）。</summary>
}