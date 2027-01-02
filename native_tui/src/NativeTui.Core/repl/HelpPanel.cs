namespace NativeTui.Core.Repl;

/// <summary>
/// 快捷键帮助面板（S6 任务 5 — 空闲态 '?' 弹出，对齐基准 PromptInputHelpMenu 核心键位清单汉化）：
/// 顶边框 + 标题行（permission 色，对齐其他对话框形态）+ 键位行序列（键名 + 两空格 + 中文描述，整行 dim）；
/// 渲染位置 = 输入框上方（基准 PromptInput 上方同位）；Esc/'?' 关闭（ReplShell 分派）。
/// 纯静态清单 — 键位与 ReplShell 分派表同步维护（本项目实际存在键位，基准未实现键位不列）。
/// TASK418：面板高度 = 边框 1 + Lines 行数（ReplView 经 <see cref="Height"/> 消费，布局链一致）。
/// TASK423：HelpPanel.WrapLongLines=1（默认）时键位行按面板可用显示列宽折行，高度随宽度派生（Render 与
/// <see cref="HeightFor"/> 严格同源）；=0 回退旧静态 Lines.Length+1 行、单行右缘裁剪。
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
        "pageup/pagedown 翻页历史 · shift+pageup/pagedown 翻页",
        "shift+↑  消息导航 · enter  展开分组 · c  复制全文",
        "鼠标  滚轮翻页 · 点击展开工具/思考/蜂群节点 · 点击打开链接与源码 · 拖拽复制",
        "ctrl+o  详细转录 · ctrl+l  刷新界面",
        "shift+tab  切换权限模式",
        "ctrl+c  打断或退出 · ctrl+d  退出（再按确认）",
        "esc  打断 · 有输入时清空",
    ];

    /// <summary>TASK423 — 长键位说明折行开关（HelpPanel.WrapLongLines，1 = 折行并按宽度派生高度；0 = 旧静态单行裁剪）。
    /// 读取属性（非缓存字段），运行期环境变量覆盖可即时生效。</summary>
    internal static bool WrapLongLines => TuiParams.GetInt("HelpPanel.WrapLongLines") != 0;

    /// <summary>面板行数（旧兼容静态口径 — 既有调用方按 80 宽布局消费：折行开 = <see cref="HeightFor"/>(80)，
    /// 折行关 = 旧 Lines.Length + 1）。新布局链请按主列宽度消费 <see cref="HeightFor"/>，不要复用本静态口径。</summary>
    public static int Height => WrapLongLines ? HeightFor(80) : Lines.Length + 1;

    /// <summary>按面板宽度测高 — 与 <see cref="Render"/> 同源：边框 1 + 标题 1 + 各键位行折行后行数；
    /// 可用列宽 = 帧宽 - 正文左缩进 2 - 2×DialogPaddingX（宽字符按 2 列计，折行复用 <see cref="TranscriptLines.Wrap"/>）。</summary>
    public static int HeightFor(int width)
    {
        if (!WrapLongLines)
        {
            return Lines.Length + 1;
        }

        var available = AvailableBodyWidth(width);
        var bodyRows = 0;
        for (var i = 1; i < Lines.Length; i++)
        {
            bodyRows += TranscriptLines.Wrap(Lines[i], available).Count();
        }

        return 2 + bodyRows;
    }

    /// <summary>正文可用显示列宽（帧宽扣除正文固定左缩进 2 与左右 DialogPaddingX；宽度防御钳 1）。</summary>
    private static int AvailableBodyWidth(int width) =>
        Math.Max(1, width - 2 - 2 * TuiSpacing.DialogPaddingX);

    /// <summary>渲染帮助面板 — 顶边框 + 标题行（permission 色）+ 逐行 dim 键位文本。
    /// TASK422：键位行及标题行整体内缩 <see cref="TuiSpacing.DialogPaddingX"/> 列，右界同步收窄；pad=0 逐字节回退旧布局。
    /// TASK423：折行开时正文按可用宽度软折（续行同正文左缩进），行数与 <see cref="HeightFor"/> 同源；
    /// 折行关时逐行单行、右缘裁剪（旧行为）。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        var pad = TuiSpacing.DialogPaddingX;
        MessageRenderer.RenderPermissionBorder(screen, frame with { Y = frame.Y, Height = 1 }, theme);
        MessageRenderer.RenderModelTitle(screen, frame with { Y = frame.Y + 1, Height = 1 }, theme, Lines[0]);
        var dim = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true }));
        if (!WrapLongLines)
        {
            for (var i = 1; i < Lines.Length && i + 1 < frame.Height; i++)
            {
                screen.WriteText(frame.Y + i + 1, frame.X + 2 + pad, Lines[i], dim, frame.Right - pad);
            }

            return;
        }

        var available = AvailableBodyWidth(frame.Width);
        var row = frame.Y + 2;
        for (var i = 1; i < Lines.Length; i++)
        {
            foreach (var wrapped in TranscriptLines.Wrap(Lines[i], available))
            {
                if (row >= frame.Y + frame.Height)
                {
                    break;
                }

                screen.WriteText(row, frame.X + 2 + pad, wrapped, dim, frame.Right - pad);
                row++;
            }
        }
    }
}
