namespace NativeTui.Core.Repl;

/// <summary>
/// 工作区右侧分栏渲染器（TASK407）— 在主屏右缘画竖线分隔 + 标签栏 + 内容区 + 底部提示。
/// 内容区支持：文档/代码（行号 + 文本）、图片（真彩色半块字符 ▀ 上/下半像素缩略图）、
/// 子代理转录（预折行文本）。所有颜色走主题/真彩色，不依赖外部图片库。
/// TASK422：面板文本右界内收 1 列（PageGutterX>0 时），左内缩 paneX+1 与分隔竖线不动，主列宽公式不变。
/// </summary>
public static class WorkspaceRenderer
{
    /// <summary>最小分栏总列数（参数 Workspace.MinTotalCols，默认 72 — 80 列标准终端可正常分栏）。</summary>
    public static readonly int MinTotalCols = TuiParams.GetInt("Workspace.MinTotalCols");

    /// <summary>分隔符独占 1 列（参数 Workspace.SeparatorWidth，默认 1）。</summary>
    public static readonly int SeparatorWidth = TuiParams.GetInt("Workspace.SeparatorWidth");

    /// <summary>右侧面板宽度（占总宽约 38%，clamp [28, 72]）。</summary>
    public static int PaneWidthFor(int cols) => Math.Clamp(cols * 38 / 100, 28, 72);

    /// <summary>主对话列宽（总宽 - 分隔符 - 面板宽）。</summary>
    public static int MainWidthFor(int cols) => Math.Max(20, cols - PaneWidthFor(cols) - SeparatorWidth);

    /// <summary>渲染数据所需的可见内容行数（总行数 - 顶部标签/标题 2 行 - 底部提示 1 行）。</summary>
    public static int ContentRowsFor(int totalRows) => Math.Max(1, totalRows - 3);

    /// <summary>图片按半块行数估算的总行数（内容宽决定缩放尺寸 — 必须与渲染时同公式）。</summary>
    public static int ImageRows(WorkspaceImageData image) => 0;

    /// <summary>图片渲染布局（按半块字符等比缩放 — cols 内容列，maxRows 可用半块行）。</summary>
    /// <param name="image">图片。</param>
    /// <param name="cols">可用字符列。</param>
    /// <param name="maxRows">可用字符行（每行 2 像素）。</param>
    public static (int Cols, int Rows) ImageLayout(WorkspaceImageData image, int cols, int maxRows)
    {
        if (image.Width <= 0 || image.Height <= 0 || cols <= 0 || maxRows <= 0)
        {
            return (0, 0);
        }

        // 半块字符宽高比约 1:2（每字符 2px 高）→ 字符行数 = 像素高 / 2。
        var scaleByWidth = (double)cols / image.Width;
        var scaleByHeight = maxRows * 2.0 / image.Height;
        var scale = Math.Min(scaleByWidth, scaleByHeight);
        if (scale <= 0)
        {
            return (0, 0);
        }
        var outCols = Math.Max(1, Math.Min(cols, (int)Math.Round(image.Width * scale)));
        var outPixelRows = Math.Max(2, Math.Min(maxRows * 2, (int)Math.Round(image.Height * scale)));
        var outRows = Math.Max(1, (outPixelRows + 1) / 2);
        return (outCols, outRows);
    }

    /// <summary>渲染工作区（屏幕右缘 — 左侧分隔列 + 右侧面板）。</summary>
    /// <param name="screen">目标屏。</param>
    /// <param name="theme">主题。</param>
    /// <param name="mainWidth">主对话列宽（分隔符位于此列）。</param>
    /// <param name="data">工作区投影数据。</param>
    public static void Render(Screen screen, Theme theme, int mainWidth, WorkspaceScreenData data)
    {
        var paneWidth = screen.Cols - mainWidth - SeparatorWidth;
        if (paneWidth <= 0 || screen.Rows <= 0)
        {
            return;
        }

        var paneX = mainWidth + SeparatorWidth;
        var separatorStyle = screen.Styles.GetOrAdd(new TextStyle { Dim = true, Foreground = theme.Subtle });
        var paneStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Text });
        for (var row = 0; row < screen.Rows; row++)
        {
            screen.WriteText(row, mainWidth, "│", separatorStyle, mainWidth + 1);
            // 满高铺底色（避免主屏内容透出）
            screen.WriteText(row, paneX, new string(' ', paneWidth), paneStyle, screen.Cols);
        }

        var bold = screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle { Bold = true, Foreground = theme.Text }));
        var dim = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true, Foreground = theme.Subtle }));
        var normal = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Text });
        var headerRow = 0;
        var titleRow = 1;
        var footerRow = screen.Rows - 1;
        var contentRow = 2;
        var contentRows = Math.Max(1, footerRow - contentRow);
        // TASK422 — 面板文本右界内收 1 列：PageGutterX>0 时右缘不贴终端边；0 时回退旧 right = Cols-1。
        var right = screen.Cols - 1 - (TuiSpacing.PageGutterX > 0 ? 1 : 0);

        // 标签栏
        var tabText = string.Join("  ", data.Tabs.Select((tab, index) => index == data.ActiveIndex ? $"[{tab}]" : $" {tab} "));
        screen.WriteText(headerRow, paneX + 1, tabText, bold, right);

        // 标题行
        var kindLabel = data.Kind switch
        {
            WorkspaceTabKind.Code => "代码",
            WorkspaceTabKind.Image => "图片",
            WorkspaceTabKind.Subagent => "子代理转录",
            _ => "文档",
        };
        var titleInfo = data.Image is { } image
            ? $"{data.Title} · {kindLabel} {image.Width}x{image.Height}"
            : $"{data.Title} · {kindLabel}";
        screen.WriteText(titleRow, paneX + 1, titleInfo, dim, right);
        screen.WriteText(titleRow, paneX, "─", dim, right);

        // 内容
        if (data.Message is { Length: > 0 } message)
        {
            screen.WriteText(contentRow, paneX + 1, message, dim, right);
        }
        else if (data.Kind == WorkspaceTabKind.Image && data.Image is { } img)
        {
            RenderImage(screen, contentRow, paneX + 1, contentRows, paneWidth - 2, data.ScrollOffset, img);
        }
        else
        {
            RenderLines(screen, contentRow, contentRows, paneX + 1, right, data, data.Kind == WorkspaceTabKind.Code, normal, dim);
        }

        // 底部提示
        screen.WriteText(footerRow, paneX + 1, "ctrl+x w 关闭 · ctrl+x n/p 切换 · ctrl+x j/k 滚动", dim, right);
    }

    private static void RenderLines(
        Screen screen,
        int contentRow,
        int contentRows,
        int x,
        int right,
        WorkspaceScreenData data,
        bool showNumbers,
        int normalId,
        int dimId)
    {
        var end = Math.Min(data.Lines.Count, data.ScrollOffset + contentRows);
        for (var lineIndex = data.ScrollOffset; lineIndex < end; lineIndex++)
        {
            var row = contentRow + (lineIndex - data.ScrollOffset);
            var text = data.Lines[lineIndex];
            if (showNumbers)
            {
                var number = $"{lineIndex + 1,3} ";
                var col = screen.WriteText(row, x, number, dimId, right);
                screen.WriteText(row, col, text, normalId, right);
            }
            else
            {
                screen.WriteText(row, x, text, normalId, right);
            }
        }
    }

    private static void RenderImage(
        Screen screen,
        int contentRow,
        int x,
        int contentRows,
        int contentCols,
        int scrollOffset,
        WorkspaceImageData image)
    {
        if (contentCols <= 0 || contentRows <= 0)
        {
            return;
        }

        var (outCols, outCharsRows) = ImageLayout(image, contentCols, contentRows);
        if (outCols <= 0 || outCharsRows <= 0)
        {
            return;
        }

        var topRow = contentRow - scrollOffset;
        for (var charRow = 0; charRow < outCharsRows; charRow++)
        {
            var screenRow = topRow + charRow;
            if (screenRow < contentRow || screenRow >= contentRow + contentRows)
            {
                continue;
            }

            var sy0 = (int)((long)(charRow * 2) * image.Height / (outCharsRows * 2));
            var sy1 = (int)((long)(charRow * 2 + 1) * image.Height / (outCharsRows * 2));
            sy0 = Math.Clamp(sy0, 0, image.Height - 1);
            sy1 = Math.Clamp(sy1, 0, image.Height - 1);
            for (var col = 0; col < outCols; col++)
            {
                var sx = (int)((long)col * image.Width / outCols);
                sx = Math.Clamp(sx, 0, image.Width - 1);
                var top = Pixel(image, sx, sy0);
                var bottom = Pixel(image, sx, sy1);
                var style = screen.Styles.GetOrAdd(new TextStyle
                {
                    Foreground = Color.FromRgb(top.R, top.G, top.B),
                    Background = Color.FromRgb(bottom.R, bottom.G, bottom.B),
                });
                screen.WriteText(screenRow, x + col, "▀", style, x + outCols);
            }
        }
    }

    private static (byte R, byte G, byte B) Pixel(WorkspaceImageData image, int x, int y)
    {
        var index = (y * image.Width + x) * 4;
        if (index < 0 || index + 3 >= image.Rgba.Length)
        {
            return (0, 0, 0);
        }
        return (image.Rgba[index], image.Rgba[index + 1], image.Rgba[index + 2]);
    }
}
