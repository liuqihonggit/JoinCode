namespace NativeTui.Core.Repl;

/// <summary>
/// 快捷键帮助面板（S6 任务 5 — 空闲态 '?' 弹出，对齐基准 PromptInputHelpMenu 核心键位清单汉化）：
/// 顶边框 + 标题行（permission 色，对齐其他对话框形态）+ 键位行序列（键名 + 两空格 + 中文描述，整行 dim）；
/// 渲染位置 = 输入框上方（基准 PromptInput 上方同位）；Esc/'?' 关闭（ReplShell 分派）。
/// 纯静态清单 — 键位与 ReplShell 分派表同步维护（本项目实际存在键位，基准未实现键位不列）。
/// TASK418：面板高度 = 边框 1 + Lines 行数（ReplView 经 <see cref="Height"/> 消费，布局链一致）。
/// </summary>
public sealed class HelpPanel
{
    /// <summary>键位清单（首行 = 标题；其余 = 键位行 — 高度与渲染数据源）。</summary>
    public static readonly string[] Lines =
    [
        "快捷键与交互",
        "?  本面板 · esc 关闭",
        "enter  发送 · tab  命令补全 · /  斜杠命令",
        "shift+enter  输入换行（多行编辑 · ctrl+_ 撤销）",
        "↑ ↓  翻阅输入历史 · ctrl+r  搜索历史",
        "shift+↑  消息导航 · enter  展开分组 · c  复制全文",
        "鼠标  滚轮翻页 · 点击展开工具/思考/蜂群节点 · 点击打开链接与源码 · 拖拽复制",
        "ctrl+o  详细转录 · ctrl+l  刷新界面",
        "shift+tab  切换权限模式",
        "ctrl+c  复制最后回复 · ctrl+d  退出（再按一次确认）",
        "esc  打断 · 有输入时清空",
    ];

    /// <summary>面板行数（高度 — ReplView 布局链消费；边框 1 + Lines 唯一数据源派生）。</summary>
    public static int Height => Lines.Length + 1;

    /// <summary>渲染帮助面板 — 顶边框 + 标题行（permission 色）+ 逐行 dim 键位文本；右缘裁剪走 rightBound。
    /// TASK422：键位行及标题行整体内缩 <see cref="TuiSpacing.DialogPaddingX"/> 列，右界同步收窄；pad=0 逐字节回退旧布局。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        var pad = TuiSpacing.DialogPaddingX;
        MessageRenderer.RenderPermissionBorder(screen, frame with { Y = frame.Y, Height = 1 }, theme);
        MessageRenderer.RenderModelTitle(screen, frame with { Y = frame.Y + 1, Height = 1 }, theme, Lines[0]);
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        for (var i = 1; i < Lines.Length && i + 1 < frame.Height; i++)
        {
            screen.WriteText(frame.Y + i + 1, frame.X + 2 + pad, Lines[i], dim, frame.Right - pad);
        }
    }
}
