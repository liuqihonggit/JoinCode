namespace JoinCode.Vision.ToolHandlers;

/// <summary>
/// 布局与像素审计工具处理器 — 桌面客户端 UI 闭环（截图对比 / 布局审计 / 圆角测量 / 网格叠加）
/// 提供 4 个 MCP 工具：screenshot_diff / layout_audit / measure_radius / ui_grid_overlay。
/// 与 media CLI 节点本地实现同语义：零 LLM、纯像素与几何计算。
/// </summary>
[McpToolDispatch(ToolCategory.Vision)]
public class LayoutAuditToolHandlers {
    private const int DiffCellSize = 16;
    private const int MaxBoxes = 200;
    private const int MaxAlignClusters = 24;

    private readonly ILogger<LayoutAuditToolHandlers>? _logger;

    /// <param name="logger">可选日志器</param>
    public LayoutAuditToolHandlers(ILogger<LayoutAuditToolHandlers>? logger = null) {
        _logger = logger;
    }

    // ==================== screenshot_diff ====================

    /// <summary>截图对比 — 基线 vs 当前的像素差异、差异占比与变化区域（可选红标差异图）</summary>
    [McpTool("screenshot_diff", "对比基线截图与当前截图的像素差异：返回 diffPixels / mismatchPercent / 按差异像素降序的变化区域 regions，可选红标差异图 base64。用于桌面 UI 微调后的循环验证（先修差异最大区域再重截对比）。", "vision")]
    public Task<ToolResult> ScreenshotDiffAsync(
        [McpToolParameter("基线截图 base64（PNG）", Required = true)] string baselineBase64,
        [McpToolParameter("当前截图 base64（PNG）", Required = true)] string currentBase64,
        [McpToolParameter("单通道差值阈值 0-255（任一通道差 > 阈值记为差异像素），默认 12", Required = false)] int threshold = 12,
        [McpToolParameter("返回的变化区域上限（按差异像素降序），默认 8", Required = false)] int maxRegions = 8,
        [McpToolParameter("是否返回红标差异图 base64，默认 false", Required = false)] bool includeDiffImage = false,
        CancellationToken ct = default) {
        if (string.IsNullOrWhiteSpace(baselineBase64) || string.IsNullOrWhiteSpace(currentBase64))
            return Task.FromResult(ToolResultBuilder.Error().WithText("[VIS500] baselineBase64/currentBase64 不能为空").Build());
        if (threshold < 0 || threshold > 255)
            return Task.FromResult(ToolResultBuilder.Error().WithText("[VIS501] threshold 必须在 0-255 范围内").Build());
        maxRegions = Math.Clamp(maxRegions, 1, 100);

        if (!TryDecodeBitmap(baselineBase64, out var baseline, out var baseError))
            return Task.FromResult(ToolResultBuilder.Error().WithText(baseError).Build());
        using (baseline) {
            if (!TryDecodeBitmap(currentBase64, out var current, out var curError))
                return Task.FromResult(ToolResultBuilder.Error().WithText(curError).Build());
            using (current) {
                var result = ComputeScreenshotDiff(baseline, current, threshold, maxRegions, includeDiffImage);
                var json = RelaxedJsonSerializer.Serialize(result, VisionJsonContext.Default);
                return Task.FromResult(ToolResultBuilder.Success().WithText(json).Build());
            }
        }
    }

    private static ScreenshotDiffResult ComputeScreenshotDiff(SKBitmap baseline, SKBitmap current, int threshold, int maxRegions, bool includeDiffImage) {
        var w = Math.Min(baseline.Width, current.Width);
        var h = Math.Min(baseline.Height, current.Height);
        var sameSize = baseline.Width == current.Width && baseline.Height == current.Height;
        var result = new ScreenshotDiffResult {
            SameSize = sameSize,
            Width = w,
            Height = h,
            BaselineWidth = baseline.Width,
            BaselineHeight = baseline.Height,
            CurrentWidth = current.Width,
            CurrentHeight = current.Height,
            TotalPixels = (long)w * h
        };
        if (w <= 0 || h <= 0) {
            result.Verdict = "sizeMismatch";
            result.Note = "有一张图为空（宽或高为 0），无法比较";
            return result;
        }

        var cellCols = (w + DiffCellSize - 1) / DiffCellSize;
        var cellRows = (h + DiffCellSize - 1) / DiffCellSize;
        var cellCounts = new int[cellCols * cellRows];
        long diffPixels = 0;

        var diffBitmap = includeDiffImage ? new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul) : null;
        try {
            for (var y = 0; y < h; y++) {
                for (var x = 0; x < w; x++) {
                    var a = baseline.GetPixel(x, y);
                    var b = current.GetPixel(x, y);
                    var delta = Math.Max(Math.Max(Math.Abs(a.Red - b.Red), Math.Abs(a.Green - b.Green)), Math.Abs(a.Blue - b.Blue));
                    var isDiff = delta > threshold;
                    if (isDiff) {
                        diffPixels++;
                        cellCounts[(y / DiffCellSize) * cellCols + x / DiffCellSize]++;
                    }
                    diffBitmap?.SetPixel(x, y, isDiff ? new SKColor(255, 0, 0) : new SKColor(b.Red, b.Green, b.Blue));
                }
            }

            result.DiffPixels = diffPixels;
            result.MismatchPercent = Math.Round(diffPixels * 100.0 / result.TotalPixels, 4);
            result.Regions = CollectDiffRegions(cellCounts, cellCols, cellRows, w, h, maxRegions);
            result.Verdict = !sameSize ? "sizeMismatch" : diffPixels == 0 ? "identical" : "different";
            if (!sameSize)
                result.Note = $"尺寸不一致（基线 {baseline.Width}x{baseline.Height} vs 当前 {current.Width}x{current.Height}）：仅比较左上角重叠区域，先对齐窗口尺寸/DPI/滚动位置再对比";

            if (diffBitmap is not null) {
                using var image = SKImage.FromBitmap(diffBitmap);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                result.DiffImageBase64 = Convert.ToBase64String(data.ToArray());
            }
        } finally {
            diffBitmap?.Dispose();
        }
        return result;
    }

    private static List<DiffRegion> CollectDiffRegions(int[] cellCounts, int cellCols, int cellRows, int w, int h, int maxRegions) {
        var visited = new bool[cellCounts.Length];
        var regions = new List<DiffRegion>();
        var queue = new Queue<int>();

        for (var start = 0; start < cellCounts.Length; start++) {
            if (cellCounts[start] == 0 || visited[start])
                continue;
            visited[start] = true;
            queue.Enqueue(start);
            int minCx = cellCols, minCy = cellRows, maxCx = -1, maxCy = -1, sum = 0;
            void Enqueue(int nx, int ny) {
                var ni = ny * cellCols + nx;
                if (visited[ni] || cellCounts[ni] == 0) return;
                visited[ni] = true;
                queue.Enqueue(ni);
            }
            while (queue.Count > 0) {
                var idx = queue.Dequeue();
                var cx = idx % cellCols;
                var cy = idx / cellCols;
                sum += cellCounts[idx];
                if (cx < minCx) minCx = cx;
                if (cx > maxCx) maxCx = cx;
                if (cy < minCy) minCy = cy;
                if (cy > maxCy) maxCy = cy;
                if (cx > 0) Enqueue(cx - 1, cy);
                if (cx + 1 < cellCols) Enqueue(cx + 1, cy);
                if (cy > 0) Enqueue(cx, cy - 1);
                if (cy + 1 < cellRows) Enqueue(cx, cy + 1);
            }

            var rx = minCx * DiffCellSize;
            var ry = minCy * DiffCellSize;
            var rw = Math.Min(w, (maxCx + 1) * DiffCellSize) - rx;
            var rh = Math.Min(h, (maxCy + 1) * DiffCellSize) - ry;
            regions.Add(new DiffRegion {
                X = rx,
                Y = ry,
                Width = rw,
                Height = rh,
                DiffPixels = sum,
                MismatchPercent = rw > 0 && rh > 0 ? Math.Round(sum * 100.0 / ((long)rw * rh), 2) : 0
            });
        }

        return regions
            .OrderByDescending(r => r.DiffPixels)
            .ThenBy(r => r.Y)
            .ThenBy(r => r.X)
            .Take(maxRegions)
            .ToList();
    }

    // ==================== layout_audit ====================

    /// <summary>布局审计 — 对元素外接框列表检查 off-grid 偏差、对齐簇与间距贴格</summary>
    [McpTool("layout_audit", "对元素外接框列表做对齐/间距/网格审计：返回 off-grid 偏差、对齐簇(同边/同中线)、间距未贴格问题与 ok 结论。boxesJson 如 [{\"name\":\"标题\",\"x\":24,\"y\":16,\"width\":200,\"height\":32}]（可用 detect_ui_elements 或代码布局读取的矩形）。", "vision")]
    public Task<ToolResult> LayoutAuditAsync(
        [McpToolParameter("元素外接框 JSON 数组：[{\"name\":\"标题\",\"x\":0,\"y\":0,\"width\":100,\"height\":32},...]", Required = true)] string boxesJson,
        [McpToolParameter("设计网格基数（像素），4=4pt 网格 / 8=8pt 网格，默认 8", Required = false)] int gridUnit = 8,
        [McpToolParameter("对齐与网格判定容差（像素），默认 1", Required = false)] int tolerance = 1,
        [McpToolParameter("间距贴格判定容差（像素），默认 1", Required = false)] int gapTolerance = 1,
        [McpToolParameter("间距异常输出上限，默认 30", Required = false)] int maxGaps = 30,
        CancellationToken ct = default) {
        if (string.IsNullOrWhiteSpace(boxesJson))
            return Task.FromResult(ToolResultBuilder.Error().WithText("[VIS510] boxesJson 不能为空").Build());
        if (gridUnit < 1 || gridUnit > 512)
            return Task.FromResult(ToolResultBuilder.Error().WithText("[VIS511] gridUnit 必须在 1-512 范围内").Build());
        if (tolerance < 0 || tolerance > 64 || gapTolerance < 0 || gapTolerance > 64)
            return Task.FromResult(ToolResultBuilder.Error().WithText("[VIS512] tolerance/gapTolerance 必须在 0-64 范围内").Build());
        maxGaps = Math.Clamp(maxGaps, 1, 200);

        List<LayoutBox>? boxes;
        try {
            boxes = RelaxedJsonSerializer.Deserialize(boxesJson, VisionJsonContext.Default.ListLayoutBox);
        } catch (JsonException) {
            return Task.FromResult(ToolResultBuilder.Error().WithText("[VIS513] boxesJson 解析失败：需为 JSON 数组，如 [{\"x\":0,\"y\":0,\"width\":100,\"height\":32}]").Build());
        }
        if (boxes is null || boxes.Count == 0)
            return Task.FromResult(ToolResultBuilder.Error().WithText("[VIS513] boxesJson 解析为空").Build());
        if (boxes.Count > MaxBoxes)
            return Task.FromResult(ToolResultBuilder.Error().WithText($"[VIS514] 盒子数量 {boxes.Count} 超过上限 {MaxBoxes}").Build());
        for (var i = 0; i < boxes.Count; i++) {
            if (boxes[i].Width <= 0 || boxes[i].Height <= 0)
                return Task.FromResult(ToolResultBuilder.Error().WithText($"[VIS515] 第 {i} 个盒子的 width/height 必须为正：{boxes[i].Width}x{boxes[i].Height}").Build());
        }

        var result = AuditLayout(boxes, gridUnit, tolerance, gapTolerance, maxGaps);
        var json = RelaxedJsonSerializer.Serialize(result, VisionJsonContext.Default);
        return Task.FromResult(ToolResultBuilder.Success().WithText(json).Build());
    }

    private static LayoutAuditResult AuditLayout(IReadOnlyList<LayoutBox> boxes, int gridUnit, int tolerance, int gapTolerance, int maxGaps) {
        var names = BuildBoxNames(boxes);
        var result = new LayoutAuditResult { GridUnit = gridUnit, Tolerance = tolerance, BoxCount = boxes.Count };

        // 1) off-grid：只看 left/right/top/bottom 四条边
        for (var i = 0; i < boxes.Count; i++) {
            var b = boxes[i];
            AddGridIssue(result.GridIssues, names[i], "left", b.X, gridUnit, tolerance);
            AddGridIssue(result.GridIssues, names[i], "right", b.X + b.Width, gridUnit, tolerance);
            AddGridIssue(result.GridIssues, names[i], "top", b.Y, gridUnit, tolerance);
            AddGridIssue(result.GridIssues, names[i], "bottom", b.Y + b.Height, gridUnit, tolerance);
        }
        result.OffGridCount = result.GridIssues.Count;

        // 2) 对齐簇：同边或同中线（容差内）≥2 个元素
        AddAlignClusters(result.AlignmentClusters, boxes, names, "left", b => b.X, tolerance);
        AddAlignClusters(result.AlignmentClusters, boxes, names, "right", b => b.X + b.Width, tolerance);
        AddAlignClusters(result.AlignmentClusters, boxes, names, "centerX", b => b.X + b.Width / 2.0, tolerance);
        AddAlignClusters(result.AlignmentClusters, boxes, names, "top", b => b.Y, tolerance);
        AddAlignClusters(result.AlignmentClusters, boxes, names, "bottom", b => b.Y + b.Height, tolerance);
        AddAlignClusters(result.AlignmentClusters, boxes, names, "centerY", b => b.Y + b.Height / 2.0, tolerance);

        // 3) 相邻间距：投影重叠的对，检查间隙是否贴格
        var gapIssues = new List<LayoutGapIssue>();
        var gapCount = CollectGapIssues(boxes, names, gridUnit, gapTolerance, gapIssues);
        result.GapCount = gapCount;
        result.GapIssueCount = gapIssues.Count;
        result.GapIssues = gapIssues
            .OrderByDescending(g => Math.Abs(g.Delta))
            .ThenBy(g => g.Axis, StringComparer.Ordinal)
            .ThenBy(g => g.Gap)
            .Take(maxGaps)
            .ToList();
        result.Ok = result.OffGridCount == 0 && result.GapIssueCount == 0;
        result.Summary = result.Ok
            ? $"通过：{boxes.Count} 个盒子，off-grid 0 处，间距异常 0 处（{gapCount} 对相邻间距均贴 {gridUnit}px 网格）"
            : $"未通过：{boxes.Count} 个盒子，off-grid {result.OffGridCount} 处，间距异常 {result.GapIssueCount} 处 → 先修偏差最大的项";
        return result;
    }

    private static string[] BuildBoxNames(IReadOnlyList<LayoutBox> boxes) {
        var names = new string[boxes.Count];
        for (var i = 0; i < boxes.Count; i++) {
            var name = boxes[i].Name;
            names[i] = string.IsNullOrWhiteSpace(name) ? $"box#{i}" : name.Trim();
        }
        return names;
    }

    private static int CollectGapIssues(IReadOnlyList<LayoutBox> boxes, string[] names, int gridUnit, int gapTolerance, List<LayoutGapIssue> issues) {
        var gapCount = 0;
        for (var i = 0; i < boxes.Count; i++) {
            for (var j = i + 1; j < boxes.Count; j++) {
                var a = boxes[i];
                var b = boxes[j];
                var overlapY = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
                if (overlapY > 0) {
                    var gap = Math.Max(a.X - (b.X + b.Width), b.X - (a.X + a.Width));
                    if (gap >= 0) {
                        gapCount++;
                        AddGapIssue(issues, names[i], names[j], "x", gap, gridUnit, gapTolerance);
                    }
                }
                var overlapX = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
                if (overlapX > 0) {
                    var gap = Math.Max(a.Y - (b.Y + b.Height), b.Y - (a.Y + a.Height));
                    if (gap >= 0) {
                        gapCount++;
                        AddGapIssue(issues, names[i], names[j], "y", gap, gridUnit, gapTolerance);
                    }
                }
            }
        }
        return gapCount;
    }

    private static void AddGridIssue(List<LayoutGridIssue> issues, string name, string edge, int value, int gridUnit, int tolerance) {
        var rem = ((value % gridUnit) + gridUnit) % gridUnit;
        var delta = rem <= gridUnit / 2 ? rem : rem - gridUnit;
        if (Math.Abs(delta) > tolerance)
            issues.Add(new LayoutGridIssue { Name = name, Edge = edge, Value = value, Nearest = value - delta, Delta = delta });
    }

    private static void AddAlignClusters(List<LayoutAlignCluster> clusters, IReadOnlyList<LayoutBox> boxes, string[] names, string axis, Func<LayoutBox, double> selector, int tolerance) {
        var items = boxes
            .Select((b, i) => (Name: names[i], Value: selector(b)))
            .OrderBy(t => t.Value)
            .ThenBy(t => t.Name, StringComparer.Ordinal)
            .ToList();
        var idx = 0;
        while (idx < items.Count) {
            var anchor = items[idx].Value;
            var members = new List<string> { items[idx].Name };
            var next = idx + 1;
            while (next < items.Count && items[next].Value - anchor <= tolerance) {
                members.Add(items[next].Name);
                next++;
            }
            if (members.Count >= 2 && clusters.Count < MaxAlignClusters)
                clusters.Add(new LayoutAlignCluster { Axis = axis, Value = anchor, Members = members });
            idx = next;
        }
    }

    private static void AddGapIssue(List<LayoutGapIssue> issues, string a, string b, string axis, int gap, int gridUnit, int gapTolerance) {
        var rem = ((gap % gridUnit) + gridUnit) % gridUnit;
        var delta = rem <= gridUnit / 2 ? rem : rem - gridUnit;
        if (Math.Abs(delta) > gapTolerance)
            issues.Add(new LayoutGapIssue { A = a, B = b, Axis = axis, Gap = gap, Nearest = gap - delta, Delta = delta });
    }

    // ==================== measure_radius ====================

    /// <summary>圆角测量 — 从截图外接框估算圆角半径（方角=0 / 圆角 / 胶囊）</summary>
    [McpTool("measure_radius", "测量截图里某个外接框的圆角半径：自动区分方角(0)/圆角/胶囊，返回 radiusPx（近似 ±1~2px）与置信度。box 来自 detect_ui_elements 或代码布局；corner 选 tl/tr/bl/br。", "vision")]
    public Task<ToolResult> MeasureRadiusAsync(
        [McpToolParameter("截图 base64（PNG）", Required = true)] string imageBase64,
        [McpToolParameter("外接框左上角 X（像素）", Required = true)] int x,
        [McpToolParameter("外接框左上角 Y（像素）", Required = true)] int y,
        [McpToolParameter("外接框宽度（像素）", Required = true)] int width,
        [McpToolParameter("外接框高度（像素）", Required = true)] int height,
        [McpToolParameter("测量的角：tl/tr/bl/br，默认 tl", Required = false)] string corner = "tl",
        [McpToolParameter("颜色差阈值 0-255，默认 24", Required = false)] int tolerance = 24,
        CancellationToken ct = default) {
        var normalizedCorner = (corner ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedCorner is not ("tl" or "tr" or "bl" or "br"))
            return Task.FromResult(ToolResultBuilder.Error().WithText($"[VIS520] corner 只接受 tl/tr/bl/br，收到 '{corner}'").Build());
        if (tolerance < 0 || tolerance > 255)
            return Task.FromResult(ToolResultBuilder.Error().WithText("[VIS521] tolerance 必须在 0-255 范围内").Build());
        if (width <= 0 || height <= 0)
            return Task.FromResult(ToolResultBuilder.Error().WithText("[VIS521] width/height 必须为正").Build());
        if (!TryDecodeBitmap(imageBase64, out var img, out var decodeError))
            return Task.FromResult(ToolResultBuilder.Error().WithText(decodeError).Build());
        using (img) {
            if (x < 0 || y < 0 || x + width > img.Width || y + height > img.Height)
                return Task.FromResult(ToolResultBuilder.Error().WithText($"[VIS522] 外接框超出图片范围 ({img.Width}x{img.Height})").Build());
            var result = MeasureRadius(img, x, y, width, height, normalizedCorner, tolerance);
            var json = RelaxedJsonSerializer.Serialize(result, VisionJsonContext.Default);
            return Task.FromResult(ToolResultBuilder.Success().WithText(json).Build());
        }
    }

    private static RadiusMeasureResult MeasureRadius(SKBitmap img, int x, int y, int w, int h, string corner, int tolerance) {
        var result = new RadiusMeasureResult { Corner = corner, X = x, Y = y, Width = w, Height = h };
        var right = corner is "tr" or "br";
        var bottom = corner is "bl" or "br";
        var cx = right ? x + w - 1 : x;
        var cy = bottom ? y + h - 1 : y;
        var ox = right ? cx + 1 : cx - 1;
        var oy = bottom ? cy + 1 : cy - 1;
        if (ox < 0 || ox >= img.Width || oy < 0 || oy >= img.Height) {
            result.Note = "外接框角点紧贴图片边缘，取不到框外背景色；请截取包含组件外缘留白的截图，或改用另一角";
            return result;
        }
        var bg = img.GetPixel(ox, oy);
        var hMid = img.GetPixel(right ? x : x + w - 1, y + h / 2);
        var vMid = img.GetPixel(x + w / 2, bottom ? y + h - 1 : y);
        var fg = ColorDelta(hMid, bg) >= ColorDelta(vMid, bg) ? hMid : vMid;
        result.BackgroundColor = ToHex(bg);
        result.ForegroundColor = ToHex(fg);
        if (ColorDelta(img.GetPixel(cx, cy), bg) > tolerance) {
            result.Shape = "square";
            result.RadiusPx = 0;
            result.HorizontalInset = 0;
            result.VerticalInset = 0;
            result.Confidence = "high";
            result.Note = "角点像素与框外背景色不同 → 方角（radius=0）";
            return result;
        }

        var (area, maxDx, maxDy) = FloodCornerArea(img, x, y, w, h, cx, cy, right ? -1 : 1, bottom ? -1 : 1, bg, tolerance);
        result.HorizontalInset = maxDx + 1;
        result.VerticalInset = maxDy + 1;
        if (area > 0.3 * w * h || maxDx >= w - 1 || maxDy >= h - 1) {
            result.Note = "角部背景连通区覆盖了外接框大半（前景未贴住外接框边缘 / 存在内边距 / 与背景同色），无法量测；请把 box 收紧到组件外缘或调低 tolerance";
            return result;
        }

        var radius = (int)Math.Round(Math.Sqrt(area / (1 - Math.PI / 4)));
        result.RadiusPx = radius;
        result.Shape = radius >= Math.Min(w, h) / 2 - 1 ? "pill" : "rounded";
        var extentGap = Math.Max(Math.Abs(radius - result.HorizontalInset), Math.Abs(radius - result.VerticalInset));
        result.Confidence = extentGap <= 2 ? "high" : "medium";
        result.Note = "按角部背景连通面积估算（面积≈r²(1-π/4)），精度约 ±1~2px；DPI 缩放时除以缩放比得逻辑像素";
        return result;
    }

    private static (int Area, int MaxDx, int MaxDy) FloodCornerArea(SKBitmap img, int x, int y, int w, int h, int cx, int cy, int dxSign, int dySign, SKColor bg, int tolerance) {
        var visited = new bool[w * h];
        var queue = new Queue<(int Px, int Py)>();
        visited[(cy - y) * w + (cx - x)] = true;
        queue.Enqueue((cx, cy));
        int area = 0, maxDx = 0, maxDy = 0;
        while (queue.Count > 0) {
            var (px, py) = queue.Dequeue();
            area++;
            var dx = Math.Abs(px - cx);
            var dy = Math.Abs(py - cy);
            if (dx > maxDx) maxDx = dx;
            if (dy > maxDy) maxDy = dy;
            TryEnqueue(px + dxSign, py);
            TryEnqueue(px - dxSign, py);
            TryEnqueue(px, py + dySign);
            TryEnqueue(px, py - dySign);
        }
        return (area, maxDx, maxDy);
        void TryEnqueue(int nx, int ny) {
            if (nx < x || nx >= x + w || ny < y || ny >= y + h) return;
            var li = (ny - y) * w + (nx - x);
            if (visited[li]) return;
            if (ColorDelta(img.GetPixel(nx, ny), bg) > tolerance) return;
            visited[li] = true;
            queue.Enqueue((nx, ny));
        }
    }

    private static int ColorDelta(SKColor a, SKColor b)
        => Math.Max(Math.Max(Math.Abs(a.Red - b.Red), Math.Abs(a.Green - b.Green)), Math.Abs(a.Blue - b.Blue));

    private static string ToHex(SKColor c) => $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}";

    // ==================== ui_grid_overlay ====================

    /// <summary>网格叠加 — 在截图上画固定步长的对齐网格（次线红 / 主线蓝）</summary>
    [McpTool("ui_grid_overlay", "在截图上叠加固定步长的对齐网格线（默认 8px 格），返回叠加后图片 base64。用于肉眼确认元素是否贴格/对齐：次线红色、每 majorEvery 格一条蓝色主线。", "vision")]
    public Task<ToolResult> UiGridOverlayAsync(
        [McpToolParameter("原图 base64（PNG）", Required = true)] string imageBase64,
        [McpToolParameter("网格步长（像素），建议 4 或 8，默认 8", Required = false)] int cell = 8,
        [McpToolParameter("网格原点 X（图片坐标），默认 0", Required = false)] int originX = 0,
        [McpToolParameter("网格原点 Y（图片坐标），默认 0", Required = false)] int originY = 0,
        [McpToolParameter("每 N 格画一条蓝色主线（0=不画主线），默认 8", Required = false)] int majorEvery = 8,
        [McpToolParameter("次线透明度 0-255（主线=alpha+80，上限 255），默认 110", Required = false)] int alpha = 110,
        CancellationToken ct = default) {
        if (cell < 1 || cell > 1024)
            return Task.FromResult(ToolResultBuilder.Error().WithText("[VIS530] cell 必须在 1-1024 范围内").Build());
        if (majorEvery < 0 || majorEvery > 1000)
            return Task.FromResult(ToolResultBuilder.Error().WithText("[VIS531] majorEvery 必须在 0-1000 范围内").Build());
        if (alpha < 0 || alpha > 255)
            return Task.FromResult(ToolResultBuilder.Error().WithText("[VIS532] alpha 必须在 0-255 范围内").Build());
        if (!TryDecodeBitmap(imageBase64, out var src, out var decodeError))
            return Task.FromResult(ToolResultBuilder.Error().WithText(decodeError).Build());
        using (src) {
            var minorAlpha = (byte)alpha;
            var majorAlpha = (byte)Math.Min(255, alpha + 80);
            using var bmp = new SKBitmap(src.Width, src.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using (var canvas = new SKCanvas(bmp)) {
                canvas.Clear(SKColors.Black);
                canvas.DrawBitmap(src, 0, 0, SKSamplingOptions.Default);
                using var minorPaint = new SKPaint { Color = new SKColor(255, 64, 64, minorAlpha), IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
                using var majorPaint = new SKPaint { Color = new SKColor(0, 110, 255, majorAlpha), IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
                DrawGridLines(canvas, src.Width, src.Height, cell, originX, originY, majorEvery, minorPaint, majorPaint, horizontal: false);
                DrawGridLines(canvas, src.Width, src.Height, cell, originX, originY, majorEvery, minorPaint, majorPaint, horizontal: true);
            }
            using var outImage = SKImage.FromBitmap(bmp);
            using var data = outImage.Encode(SKEncodedImageFormat.Png, 100);
            var base64 = Convert.ToBase64String(data.ToArray());
            return Task.FromResult(ToolResultBuilder.Success()
                .WithText($"网格叠加完成：{src.Width}x{src.Height} cell={cell} origin=({originX},{originY}) majorEvery={majorEvery} alpha={alpha}")
                .WithImage(base64, "image/png")
                .Build());
        }
    }

    private static void DrawGridLines(SKCanvas canvas, int width, int height, int cell, int origin, int otherOrigin, int majorEvery, SKPaint minorPaint, SKPaint majorPaint, bool horizontal) {
        var limit = horizontal ? height : width;
        var extent = horizontal ? width : height;
        var start = (int)Math.Floor((0 - (double)origin) / cell);
        while (origin + start * cell < 0) start++;
        var end = (int)Math.Floor((double)(limit - 1 - origin) / cell);
        for (var k = start; k <= end; k++) {
            var pos = origin + k * cell;
            var isMajor = majorEvery > 0 && ((k % majorEvery) + majorEvery) % majorEvery == 0;
            var paint = isMajor ? majorPaint : minorPaint;
            if (horizontal)
                canvas.DrawLine(0, pos, extent, pos, paint);
            else
                canvas.DrawLine(pos, 0, pos, extent, paint);
        }
    }

    // ==================== 公共解码 ====================

    private static bool TryDecodeBitmap(string base64, [NotNullWhen(true)] out SKBitmap? bitmap, out string error) {
        bitmap = null;
        error = string.Empty;
        if (!VisionBase64.TryDecode(base64, out var bytes, out var decodeError)) {
            error = $"[VIS502] {decodeError}";
            return false;
        }
        SKBitmap? decoded;
        try {
            decoded = SKBitmap.Decode(bytes);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            error = "[VIS503] 无法解码图片，请检查 base64 是否为有效 PNG";
            return false;
        }
        if (decoded is null) {
            error = "[VIS503] 无法解码图片，请检查 base64 是否为有效 PNG";
            return false;
        }
        bitmap = decoded;
        return true;
    }
}