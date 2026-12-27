// 布局/像素审计本地实现 — 桌面客户端 UI 闭环：截图对比 / 布局审计 / 圆角测量 / 网格叠加。
// 全部纯 BCL 像素与几何计算（BclPng 编解码），不依赖 SkiaSharp / LLM；与宿主 LayoutAuditToolHandlers 同语义。

namespace JoinCode.CliNode.Media;

internal static partial class MediaCommands {
    private const int LayoutDiffCellSize = 16;
    private const int LayoutMaxBoxes = 200;
    private const int LayoutMaxAlignClusters = 24;

    // ==================== screenshot_diff ====================

    private static Task<int> ScreenshotDiffAsync(IReadOnlyDictionary<string, string> o, CancellationToken ct) {
        var baseline = BclPng.Decode(Required(o, "baselineBase64", "screenshot_diff"));
        var current = BclPng.Decode(Required(o, "currentBase64", "screenshot_diff"));
        var threshold = GetInt(o, "threshold", 12);
        if (threshold < 0 || threshold > 255)
            throw new ArgumentException($"screenshot_diff 的 --threshold 必须在 0-255 范围内，收到 {threshold}。正确写法: --threshold 12");
        var maxRegions = Math.Clamp(GetInt(o, "maxRegions", 8), 1, 100);
        var includeDiffImage = GetBool(o, "includeDiffImage", false);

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
            Console.Out.WriteLine(JsonSerializer.Serialize(result, LayoutJsonContext.Default.ScreenshotDiffResult));
            return Task.FromResult(0);
        }

        var cellCols = (w + LayoutDiffCellSize - 1) / LayoutDiffCellSize;
        var cellRows = (h + LayoutDiffCellSize - 1) / LayoutDiffCellSize;
        var cellCounts = new int[cellCols * cellRows];
        long diffPixels = 0;
        RgbaImage? diffImage = null;
        if (includeDiffImage) {
            var pixels = new byte[w * h * 4];
            diffImage = new RgbaImage { Width = w, Height = h, Pixels = pixels };
        }

        for (var y = 0; y < h; y++) {
            for (var x = 0; x < w; x++) {
                var ia = (y * baseline.Width + x) * 4;
                var ib = (y * current.Width + x) * 4;
                var dr = Math.Abs(baseline.Pixels[ia] - current.Pixels[ib]);
                var dg = Math.Abs(baseline.Pixels[ia + 1] - current.Pixels[ib + 1]);
                var db = Math.Abs(baseline.Pixels[ia + 2] - current.Pixels[ib + 2]);
                var isDiff = Math.Max(dr, Math.Max(dg, db)) > threshold;
                if (isDiff) {
                    diffPixels++;
                    cellCounts[(y / LayoutDiffCellSize) * cellCols + x / LayoutDiffCellSize]++;
                }
                if (diffImage is not null) {
                    var id = (y * w + x) * 4;
                    diffImage.Pixels[id] = isDiff ? (byte)255 : current.Pixels[ib];
                    diffImage.Pixels[id + 1] = isDiff ? (byte)0 : current.Pixels[ib + 1];
                    diffImage.Pixels[id + 2] = isDiff ? (byte)0 : current.Pixels[ib + 2];
                    diffImage.Pixels[id + 3] = 255;
                }
            }
        }

        result.DiffPixels = diffPixels;
        result.MismatchPercent = Math.Round(diffPixels * 100.0 / result.TotalPixels, 4);
        result.Regions = CollectDiffRegions(cellCounts, cellCols, cellRows, w, h, maxRegions);
        result.Verdict = !sameSize ? "sizeMismatch" : diffPixels == 0 ? "identical" : "different";
        if (!sameSize)
            result.Note = $"尺寸不一致（基线 {baseline.Width}x{baseline.Height} vs 当前 {current.Width}x{current.Height}）：仅比较左上角重叠区域，先对齐窗口尺寸/DPI/滚动位置再对比";
        if (diffImage is not null)
            result.DiffImageBase64 = BclPng.EncodeBase64(diffImage);

        Console.Out.WriteLine(JsonSerializer.Serialize(result, LayoutJsonContext.Default.ScreenshotDiffResult));
        return Task.FromResult(0);
    }

    private static List<DiffRegion> CollectDiffRegions(int[] cellCounts, int cellCols, int cellRows, int w, int h, int maxRegions) {
        var visited = new bool[cellCounts.Length];
        var regions = new List<DiffRegion>();
        var queue = new Queue<int>();

        for (var start = 0; start < cellCounts.Length; start++) {
            if (cellCounts[start] == 0 || visited[start]) continue;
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
            var rx = minCx * LayoutDiffCellSize;
            var ry = minCy * LayoutDiffCellSize;
            var rw = Math.Min(w, (maxCx + 1) * LayoutDiffCellSize) - rx;
            var rh = Math.Min(h, (maxCy + 1) * LayoutDiffCellSize) - ry;
            regions.Add(new DiffRegion {
                X = rx, Y = ry, Width = rw, Height = rh,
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

    private static Task<int> LayoutAuditAsync(IReadOnlyDictionary<string, string> o, CancellationToken ct) {
        var boxesJson = Required(o, "boxesJson", "layout_audit");
        var gridUnit = GetInt(o, "gridUnit", 8);
        var tolerance = GetInt(o, "tolerance", 1);
        var gapTolerance = GetInt(o, "gapTolerance", 1);
        var maxGaps = Math.Clamp(GetInt(o, "maxGaps", 30), 1, 200);
        if (gridUnit < 1 || gridUnit > 512)
            throw new ArgumentException($"layout_audit 的 --gridUnit 必须在 1-512 范围内，收到 {gridUnit}。正确写法: --gridUnit 8");
        if (tolerance < 0 || tolerance > 64 || gapTolerance < 0 || gapTolerance > 64)
            throw new ArgumentException($"layout_audit 的 --tolerance/--gapTolerance 必须在 0-64 范围内，收到 {tolerance}/{gapTolerance}。正确写法: --tolerance 1");

        List<LayoutBox>? boxes;
        try {
            boxes = JsonSerializer.Deserialize(boxesJson, LayoutJsonContext.Default.ListLayoutBox);
        } catch (JsonException ex) {
            throw new ArgumentException($"layout_audit 的 --boxesJson 不是合法 JSON: {ex.Message}。正确写法: --boxesJson \"[{{\\\"name\\\":\\\"标题\\\",\\\"x\\\":24,\\\"y\\\":16,\\\"width\\\":200,\\\"height\\\":32}}]\"");
        }
        if (boxes is null || boxes.Count == 0)
            throw new ArgumentException("layout_audit 的 --boxesJson 解析为空。正确写法: --boxesJson \"[{\\\"name\\\":\\\"标题\\\",\\\"x\\\":24,\\\"y\\\":16,\\\"width\\\":200,\\\"height\\\":32}]\"");
        if (boxes.Count > LayoutMaxBoxes)
            throw new ArgumentException($"layout_audit 的盒子数量 {boxes.Count} 超过上限 {LayoutMaxBoxes}，请分批审计");
        for (var i = 0; i < boxes.Count; i++) {
            if (boxes[i].Width <= 0 || boxes[i].Height <= 0)
                throw new ArgumentException($"layout_audit 第 {i} 个盒子的 width/height 必须为正：{boxes[i].Width}x{boxes[i].Height}");
        }

        var result = AuditLayout(boxes, gridUnit, tolerance, gapTolerance, maxGaps);
        Console.Out.WriteLine(JsonSerializer.Serialize(result, LayoutJsonContext.Default.LayoutAuditResult));
        return Task.FromResult(0);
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
            if (members.Count >= 2 && clusters.Count < LayoutMaxAlignClusters)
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

    private static Task<int> MeasureRadiusAsync(IReadOnlyDictionary<string, string> o, CancellationToken ct) {
        var img = BclPng.Decode(Required(o, "imageBase64", "measure_radius"));
        var x = RequiredInt(o, "x", "measure_radius");
        var y = RequiredInt(o, "y", "measure_radius");
        var width = RequiredInt(o, "width", "measure_radius");
        var height = RequiredInt(o, "height", "measure_radius");
        var corner = Get(o, "corner", "tl").Trim().ToLowerInvariant();
        if (corner is not ("tl" or "tr" or "bl" or "br"))
            throw new ArgumentException($"measure_radius 的 --corner 只接受 tl/tr/bl/br，收到 '{corner}'。正确写法: --corner tl");
        var tolerance = GetInt(o, "tolerance", 24);
        if (tolerance < 0 || tolerance > 255)
            throw new ArgumentException($"measure_radius 的 --tolerance 必须在 0-255 范围内，收到 {tolerance}。正确写法: --tolerance 24");
        if (width <= 0 || height <= 0)
            throw new ArgumentException($"measure_radius 的 --width/--height 必须为正，收到 {width}x{height}");
        if (x < 0 || y < 0 || x + width > img.Width || y + height > img.Height)
            throw new ArgumentException($"measure_radius 外接框超出图片范围 ({img.Width}x{img.Height})：收到 x={x} y={y} {width}x{height}");

        var result = MeasureRadius(img, x, y, width, height, corner, tolerance);
        Console.Out.WriteLine(JsonSerializer.Serialize(result, LayoutJsonContext.Default.RadiusMeasureResult));
        return Task.FromResult(0);
    }

    private static RadiusMeasureResult MeasureRadius(RgbaImage img, int x, int y, int w, int h, string corner, int tolerance) {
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
        var bg = Pixel(img, ox, oy);
        var hMid = Pixel(img, right ? x : x + w - 1, y + h / 2);
        var vMid = Pixel(img, x + w / 2, bottom ? y + h - 1 : y);
        var fg = ColorDelta(hMid, bg) >= ColorDelta(vMid, bg) ? hMid : vMid;
        result.BackgroundColor = ToHex(bg);
        result.ForegroundColor = ToHex(fg);
        if (ColorDelta(Pixel(img, cx, cy), bg) > tolerance) {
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

    private static (int Area, int MaxDx, int MaxDy) FloodCornerArea(RgbaImage img, int x, int y, int w, int h, int cx, int cy, int dxSign, int dySign, (byte R, byte G, byte B) bg, int tolerance) {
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
            if (ColorDelta(Pixel(img, nx, ny), bg) > tolerance) return;
            visited[li] = true;
            queue.Enqueue((nx, ny));
        }
    }

    private static (byte R, byte G, byte B) Pixel(RgbaImage img, int x, int y) {
        var i = (y * img.Width + x) * 4;
        return (img.Pixels[i], img.Pixels[i + 1], img.Pixels[i + 2]);
    }

    private static int ColorDelta((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
        => Math.Max(Math.Max(Math.Abs(a.R - b.R), Math.Abs(a.G - b.G)), Math.Abs(a.B - b.B));

    private static string ToHex((byte R, byte G, byte B) c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    // ==================== ui_grid_overlay ====================

    private static Task<int> UiGridOverlayAsync(IReadOnlyDictionary<string, string> o, CancellationToken ct) {
        var src = BclPng.Decode(Required(o, "imageBase64", "ui_grid_overlay"));
        var cell = GetInt(o, "cell", 8);
        var originX = GetInt(o, "originX", 0);
        var originY = GetInt(o, "originY", 0);
        var majorEvery = GetInt(o, "majorEvery", 8);
        var alpha = GetInt(o, "alpha", 110);
        if (cell < 1 || cell > 1024)
            throw new ArgumentException($"ui_grid_overlay 的 --cell 必须在 1-1024 范围内，收到 {cell}。正确写法: --cell 8");
        if (majorEvery < 0 || majorEvery > 1000)
            throw new ArgumentException($"ui_grid_overlay 的 --majorEvery 必须在 0-1000 范围内，收到 {majorEvery}。正确写法: --majorEvery 8");
        if (alpha < 0 || alpha > 255)
            throw new ArgumentException($"ui_grid_overlay 的 --alpha 必须在 0-255 范围内，收到 {alpha}。正确写法: --alpha 110");

        var img = new RgbaImage { Width = src.Width, Height = src.Height, Pixels = (byte[])src.Pixels.Clone() };
        var minorAlpha = alpha;
        var majorAlpha = Math.Min(255, alpha + 80);
        DrawOverlayLines(img, cell, originX, majorEvery, minorAlpha, majorAlpha, horizontal: false);
        DrawOverlayLines(img, cell, originY, majorEvery, minorAlpha, majorAlpha, horizontal: true);

        Console.Out.WriteLine(BclPng.EncodeBase64(img));
        return Task.FromResult(0);
    }

    private static void DrawOverlayLines(RgbaImage img, int cell, int origin, int majorEvery, int minorAlpha, int majorAlpha, bool horizontal) {
        var limit = horizontal ? img.Height : img.Width;
        var extent = horizontal ? img.Width : img.Height;
        var start = (int)Math.Floor((0 - (double)origin) / cell);
        while (origin + start * cell < 0) start++;
        var end = (int)Math.Floor((double)(limit - 1 - origin) / cell);
        for (var k = start; k <= end; k++) {
            var pos = origin + k * cell;
            var isMajor = majorEvery > 0 && ((k % majorEvery) + majorEvery) % majorEvery == 0;
            var a = isMajor ? majorAlpha : minorAlpha;
            var (r, g, b) = isMajor ? ((byte)0, (byte)110, (byte)255) : ((byte)255, (byte)64, (byte)64);
            for (var i = 0; i < extent; i++) {
                var x = horizontal ? i : pos;
                var y = horizontal ? pos : i;
                if (x < 0 || y < 0 || x >= img.Width || y >= img.Height) continue;
                var idx = (y * img.Width + x) * 4;
                img.Pixels[idx] = (byte)((img.Pixels[idx] * (255 - a) + r * a + 127) / 255);
                img.Pixels[idx + 1] = (byte)((img.Pixels[idx + 1] * (255 - a) + g * a + 127) / 255);
                img.Pixels[idx + 2] = (byte)((img.Pixels[idx + 2] * (255 - a) + b * a + 127) / 255);
                img.Pixels[idx + 3] = 255;
            }
        }
    }

    // ==================== DTO + AOT JSON 上下文 ====================

    private sealed class LayoutBox {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("x")] public int X { get; set; }
        [JsonPropertyName("y")] public int Y { get; set; }
        [JsonPropertyName("width")] public int Width { get; set; }
        [JsonPropertyName("height")] public int Height { get; set; }
    }

    private sealed class DiffRegion {
        [JsonPropertyName("x")] public int X { get; set; }
        [JsonPropertyName("y")] public int Y { get; set; }
        [JsonPropertyName("width")] public int Width { get; set; }
        [JsonPropertyName("height")] public int Height { get; set; }
        [JsonPropertyName("diffPixels")] public int DiffPixels { get; set; }
        [JsonPropertyName("mismatchPercent")] public double MismatchPercent { get; set; }
    }

    private sealed class ScreenshotDiffResult {
        [JsonPropertyName("sameSize")] public bool SameSize { get; set; }
        [JsonPropertyName("width")] public int Width { get; set; }
        [JsonPropertyName("height")] public int Height { get; set; }
        [JsonPropertyName("baselineWidth")] public int BaselineWidth { get; set; }
        [JsonPropertyName("baselineHeight")] public int BaselineHeight { get; set; }
        [JsonPropertyName("currentWidth")] public int CurrentWidth { get; set; }
        [JsonPropertyName("currentHeight")] public int CurrentHeight { get; set; }
        [JsonPropertyName("totalPixels")] public long TotalPixels { get; set; }
        [JsonPropertyName("diffPixels")] public long DiffPixels { get; set; }
        [JsonPropertyName("mismatchPercent")] public double MismatchPercent { get; set; }
        [JsonPropertyName("verdict")] public string Verdict { get; set; } = string.Empty;
        [JsonPropertyName("regions")] public List<DiffRegion> Regions { get; set; } = [];
        [JsonPropertyName("diffImageBase64")] public string? DiffImageBase64 { get; set; }
        [JsonPropertyName("note")] public string? Note { get; set; }
    }

    private sealed class LayoutGridIssue {
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("edge")] public string Edge { get; set; } = string.Empty;
        [JsonPropertyName("value")] public int Value { get; set; }
        [JsonPropertyName("nearest")] public int Nearest { get; set; }
        [JsonPropertyName("delta")] public int Delta { get; set; }
    }

    private sealed class LayoutAlignCluster {
        [JsonPropertyName("axis")] public string Axis { get; set; } = string.Empty;
        [JsonPropertyName("value")] public double Value { get; set; }
        [JsonPropertyName("members")] public List<string> Members { get; set; } = [];
    }

    private sealed class LayoutGapIssue {
        [JsonPropertyName("a")] public string A { get; set; } = string.Empty;
        [JsonPropertyName("b")] public string B { get; set; } = string.Empty;
        [JsonPropertyName("axis")] public string Axis { get; set; } = string.Empty;
        [JsonPropertyName("gap")] public int Gap { get; set; }
        [JsonPropertyName("nearest")] public int Nearest { get; set; }
        [JsonPropertyName("delta")] public int Delta { get; set; }
    }

    private sealed class LayoutAuditResult {
        [JsonPropertyName("gridUnit")] public int GridUnit { get; set; }
        [JsonPropertyName("tolerance")] public int Tolerance { get; set; }
        [JsonPropertyName("boxCount")] public int BoxCount { get; set; }
        [JsonPropertyName("offGridCount")] public int OffGridCount { get; set; }
        [JsonPropertyName("gridIssues")] public List<LayoutGridIssue> GridIssues { get; set; } = [];
        [JsonPropertyName("alignmentClusters")] public List<LayoutAlignCluster> AlignmentClusters { get; set; } = [];
        [JsonPropertyName("gapCount")] public int GapCount { get; set; }
        [JsonPropertyName("gapIssueCount")] public int GapIssueCount { get; set; }
        [JsonPropertyName("gapIssues")] public List<LayoutGapIssue> GapIssues { get; set; } = [];
        [JsonPropertyName("ok")] public bool Ok { get; set; }
        [JsonPropertyName("summary")] public string Summary { get; set; } = string.Empty;
    }

    private sealed class RadiusMeasureResult {
        [JsonPropertyName("shape")] public string Shape { get; set; } = "unknown";
        [JsonPropertyName("radiusPx")] public int? RadiusPx { get; set; }
        [JsonPropertyName("horizontalInset")] public int HorizontalInset { get; set; } = -1;
        [JsonPropertyName("verticalInset")] public int VerticalInset { get; set; } = -1;
        [JsonPropertyName("confidence")] public string Confidence { get; set; } = "low";
        [JsonPropertyName("corner")] public string Corner { get; set; } = "tl";
        [JsonPropertyName("x")] public int X { get; set; }
        [JsonPropertyName("y")] public int Y { get; set; }
        [JsonPropertyName("width")] public int Width { get; set; }
        [JsonPropertyName("height")] public int Height { get; set; }
        [JsonPropertyName("backgroundColor")] public string? BackgroundColor { get; set; }
        [JsonPropertyName("foregroundColor")] public string? ForegroundColor { get; set; }
        [JsonPropertyName("note")] public string? Note { get; set; }
    }

    [JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip, PropertyNameCaseInsensitive = true, WriteIndented = false)]
    [JsonSerializable(typeof(List<LayoutBox>))]
    [JsonSerializable(typeof(ScreenshotDiffResult))]
    [JsonSerializable(typeof(LayoutAuditResult))]
    [JsonSerializable(typeof(RadiusMeasureResult))]
    private sealed partial class LayoutJsonContext : JsonSerializerContext;
}