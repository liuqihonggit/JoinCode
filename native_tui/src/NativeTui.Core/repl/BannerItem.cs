namespace NativeTui.Core.Repl;

/// <summary>
/// 启动 banner — 字标 + 信息列：
/// 字标是像素位图经半块编码的「JCC」（3 行；每字符上下两个半格 = 6 像素高），只用全块与上下半块
/// 三种字形 — 象限块（▐▛▜ 之类）在 conhost 默认字体下拼不严会碎成色块，这里不用。
/// 行色自上而下沿 <see cref="Theme.LogoGradient"/> 插值（对齐终端同类字标的行渐变惯例）；
/// 不支持渐变或主题未配色时回退单色 <see cref="Theme.ClawdBody"/>。
/// + gap 2 + 信息列三行（bold "jcc" + dim "v{version}" / dim 模型·计费 / dim cwd）。
/// 信息字段可写 — bridge 模式收到引擎 session_info 事件后原地更新（模型未设置为"当前模型未设置"）。
/// 消息列表首项（TASK417 — 启动状态/诊断行改为其后的次项，字标上方不再压任何启动行）；内容恒 3 行（窄屏截断不折行，对齐基准 truncate 语义），TASK422 起底部按 <see cref="TuiSpacing.BannerBottomGap"/> 预留留白行。
/// TASK418：信息列前置图标（P-04/C-28 InfoIcons）、可选圆角欢迎卡片框（P-04/C-28 CardBorder，高度 +2，窄屏/高度不足退化）。
/// </summary>
public sealed class BannerItem(string version, string model, string billing, string cwd) : IScrollItem
{
    /// <summary>banner 标题（产品 CLI 名）。</summary>
    private const string Title = "jcc";

    /// <summary>字标像素图 — 每个字母 5 列 × 6 行，'#' 为着色像素；字距 1 列。</summary>
    private static readonly string[] WordmarkBitmap =
    [
        "##### ##### #####",
        "    # #   # #   #",
        "    # #     #    ",
        "    # #     #    ",
        "#   # #   # #   #",
        " ##   ###   ###  ",
    ];

    /// <summary>字标行（半块编码后，3 行 × 17 列）。</summary>
    private static readonly string[] WordmarkRows = EncodeHalfBlocks(WordmarkBitmap);

    /// <summary>旧 clawd 图形占位宽度（最宽行 9 列）。</summary>
    private const int ClassicWidth = 9;

    /// <summary>logo 与信息列间距（基准 Box row gap=2）。</summary>
    private const int Gap = 2;

    /// <summary>信息列最小宽度：不足则不画 logo 右侧的信息列（整行留给字标，避免互相截断）。</summary>
    private const int MinInfoWidth = 28;

    /// <summary>信息列图标列宽（图标 1 列 + 1 空格；TASK418 InfoIcons 开时计入让位阈值）。</summary>
    private static readonly int IconColWidth = 2;

    /// <summary>版本行图标（TASK418 P-04 信息列前置图标，风格对齐 Figures 既有符号集）。</summary>
    private static readonly string VersionIcon = "✱";

    /// <summary>模型行图标。</summary>
    private static readonly string ModelIcon = "◆";

    /// <summary>工作目录行图标。</summary>
    private static readonly string CwdIcon = "▸";

    /// <summary>信息列前置图标启用（TASK418 BannerItem.InfoIcons：1 = 图标列；0 = 纯文本旧位置）。</summary>
    private static bool InfoIconsEnabled => TuiParams.GetInt("BannerItem.InfoIcons") == 1;

    /// <summary>圆角欢迎卡片框启用（TASK418 BannerItem.CardBorder：1 = 外包圆角描边卡片，高度 +2；0 = 现有 3 行裸字标）。</summary>
    private static bool CardBorderEnabled => TuiParams.GetInt("BannerItem.CardBorder") == 1;

    /// <summary>引擎版本（bridge 模式由 session_info 更新，初始为 TUI 程序集版本占位）。</summary>
    public string Version { get; set; } = version;

    /// <summary>模型名（引擎未设置时为"当前模型未设置"）。</summary>
    public string Model { get; set; } = model;

    /// <summary>供应商（引擎上报时 banner 第二行显示 "{vendor}/{model}"；空退化无前缀）。</summary>
    public string Vendor { get; set; } = string.Empty;

    /// <summary>计费方式（登录态可用时展示；未登录时由 <see cref="LoggedIn"/> 切换为中性状态）。</summary>
    public string Billing { get; set; } = billing;

    /// <summary>登录态（bridge 模式由 session_info 更新 — 未登录时首屏不再给出「按量计费」的可用性暗示）。</summary>
    public bool LoggedIn { get; set; } = true;

    /// <summary>引擎工作目录（bridge 模式由 session_info 更新）。</summary>
    public string Cwd { get; set; } = cwd;

    /// <summary>内容高度 = 上留白 + 内容行数 + 底部留白行数；CardBorder 档外包圆角框再加 2 行（顶/底边框），窄宽（< 4 列）或卡片退化时回到 3 行。底部留白读 <see cref="TuiSpacing.BannerBottomGap"/>（0 = 旧高度）；留白行只占位不画字符，frame 高度不足时与上留白同样让位。</summary>
    public int MeasureHeight(int width)
    {
        var contentHeight = CardBorderEnabled && width >= 4 ? 5 : 3;
        return TopMargin + contentHeight + TuiSpacing.BannerBottomGap;
    }

    /// <summary>banner 上留白行数（<c>JCC_NO_BANNER_MARGIN</c> 设置时为 0）。</summary>
    private static int TopMargin => TuiDisplayFlags.BannerMarginEnabled ? 1 : 0;

    /// <summary>把「像素行对」编码成半块字符：上=▀ 下=▄ 上下皆有=█ 皆无=空格。
    /// 位图行宽允许参差（按最宽行右侧补空）— 位图靠人眼对齐，少一个尾随空格不应让启动崩溃。</summary>
    internal static string[] EncodeHalfBlocks(string[] bitmap)
    {
        var height = bitmap.Length;
        var width = bitmap.Max(static line => line.Length);
        var rows = new string[(height + 1) / 2];
        for (var r = 0; r < height / 2; r++)
        {
            var chars = new char[width];
            for (var c = 0; c < width; c++)
            {
                var top = Pixel(bitmap, r * 2, c);
                var bottom = Pixel(bitmap, r * 2 + 1, c);
                chars[c] = (top, bottom) switch
                {
                    (true, true) => '█',
                    (true, false) => '▀',
                    (false, true) => '▄',
                    _ => ' ',
                };
            }

            rows[r] = new string(chars);
        }

        return rows;
    }

    private static bool Pixel(string[] bitmap, int row, int col) =>
        row < bitmap.Length && col < bitmap[row].Length && bitmap[row][col] == '#';

    /// <summary>字标行色：沿主题色标线性插值出与行数等长的色表；关闭渐变或色标不足两色时全行回退单色。</summary>
    internal static Color[] LogoRowColors(Theme theme, int rows)
    {
        var stops = TuiDisplayFlags.LogoGradientEnabled ? theme.LogoGradient : null;
        var single = new Color[rows];
        if (stops is null || stops.Count < 2)
        {
            Array.Fill(single, theme.ClawdBody);
            return single;
        }

        for (var r = 0; r < rows; r++)
        {
            var t = rows == 1 ? 0d : (double)r / (rows - 1);
            var scaled = t * (stops.Count - 1);
            var index = Math.Min((int)scaled, stops.Count - 2);
            var from = stops[index];
            var to = stops[index + 1];
            var frac = scaled - index;
            single[r] = Color.FromRgb(
                (int)Math.Round(from.R + (to.R - from.R) * frac),
                (int)Math.Round(from.G + (to.G - from.G) * frac),
                (int)Math.Round(from.B + (to.B - from.B) * frac));
        }

        return single;
    }

    /// <summary>渲染三行：字标段 + gap + 信息列；CardBorder 档先画圆角卡片框，内容内缩 1 列。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        if (frame.Height <= 0)
        {
            return;
        }

        // 上留白行：高度不足以完整显示时优先保内容（留白让位）
        var top = frame.Height < TopMargin + 3 ? 0 : TopMargin;
        frame = frame with { Y = frame.Y + top, Height = frame.Height - top };

        var card = CardBorderEnabled && frame.Width >= 4 && frame.Height >= 5;
        var innerX = frame.X;
        var innerRight = frame.Right;
        if (card)
        {
            var borderStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.PromptBorder });
            BorderPainter.DrawFull(screen, frame, borderStyle);
            innerX = frame.X + 1;
            innerRight = frame.Right - 1;
        }

        var style = TuiDisplayFlags.BannerStyle;
        var logoWidth = style == BannerLogoStyle.Wordmark ? WordmarkRows[0].Length : style == BannerLogoStyle.Classic ? ClassicWidth : 0;
        var iconCol = InfoIconsEnabled ? IconColWidth : 0;
        // logo 左 + 信息列右；总宽放不下「 logo + 间距 + 最小信息列（含图标列）」时 logo 让位 —
        // 版本/模型/目录比图形更有用，且 banner 高度恒 3，信息列无法折到 logo 下方（窄屏不重叠、不截断）。
        var showLogo = logoWidth > 0 && frame.Width >= logoWidth + Gap + MinInfoWidth + iconCol;
        var infoLeft = innerX + (showLogo ? logoWidth + Gap : 0);
        var contentTop = frame.Y + (card ? 1 : 0);

        if (showLogo)
        {
            RenderLogo(screen, innerX, contentTop, innerRight, theme, style == BannerLogoStyle.Classic);
        }

        RenderInfo(screen, contentTop, infoLeft, innerRight, iconCol, theme);
    }

    private void RenderLogo(Screen screen, int x, int y, int right, Theme theme, bool classic)
    {
        if (classic)
        {
            var body = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.ClawdBody });
            var bodyOnBg = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.ClawdBody, Background = theme.ClawdBackground });
            screen.WriteText(y, x, " ▐", body, right);
            screen.WriteText(y, x + 2, "▛███▜", bodyOnBg, right);
            screen.WriteText(y, x + 7, "▌", body, right);
            screen.WriteText(y + 1, x, "▝▜", body, right);
            screen.WriteText(y + 1, x + 2, "█████", bodyOnBg, right);
            screen.WriteText(y + 1, x + 7, "▛▘", body, right);
            screen.WriteText(y + 2, x, "  ▘▘ ▝▝  ", body, right);
            return;
        }

        var colors = LogoRowColors(theme, WordmarkRows.Length);
        for (var i = 0; i < WordmarkRows.Length; i++)
        {
            var logoStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = colors[i], Bold = true });
            screen.WriteText(y + i, x, WordmarkRows[i], logoStyle, right);
        }
    }

    private void RenderInfo(Screen screen, int row, int left, int infoRight, int iconCol, Theme theme)
    {
        var bold = screen.Styles.GetOrAdd(TuiTypography.Display(new TextStyle { Bold = true }, theme));
        var dim = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true }));
        if (iconCol > 0)
        {
            screen.WriteText(row, left, VersionIcon, dim, infoRight);
            screen.WriteText(row + 1, left, ModelIcon, dim, infoRight);
            screen.WriteText(row + 2, left, CwdIcon, dim, infoRight);
        }

        var textLeft = left + iconCol;
        // 信息列：bold 名 + 默认空格 + dim 版本 / dim 供应商/模型·计费 / dim cwd
        var col = screen.WriteText(row, textLeft, Title, bold, infoRight);
        col = screen.WriteText(row, col, " ", 0, infoRight);
        screen.WriteText(row, col, $"v{Version}", dim, infoRight);
        var vendorPrefix = Vendor.Length > 0 ? $"{Vendor}/" : string.Empty;
        // 未登录时不可显示「按量计费」——同一屏 footer 已提示未登录，两句相反信号会让用户误以为能用。
        // 完整原因在启动 SystemNotice、短提示在 footer，这里只做中性状态陈述，不重复长文案。
        var availability = LoggedIn ? Billing : "未登录";
        screen.WriteText(row + 1, textLeft, $"{vendorPrefix}{Model} · {availability}", dim, infoRight);
        screen.WriteText(row + 2, textLeft, Cwd, dim, infoRight);
    }
}
