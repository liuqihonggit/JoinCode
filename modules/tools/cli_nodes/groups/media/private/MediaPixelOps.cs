namespace JoinCode.CliNode.Media;

/// <summary>
/// 媒体节点像素核 — 纯静态、无状态、无 IO：截图差异比较 / 多帧稳定轮廓 / DIB 翻转。
/// <para>独立于命令层的原因：可脱离 CliNodeRunner 单独编译对拍与基准，命令层只做参数解析与结果拼装。</para>
/// <para>语义与原逐像素实现逐位一致（已按每种输入与旧实现做像素级对拍），SIMD 只改变计算方式。</para>
/// </summary>
internal static class MediaPixelOps {
    // ==================== screenshot_diff ====================

    /// <summary>逐像素比较两张截图左上角重叠区域（宽 w、高 h），返回差异像素数。</summary>
    /// <param name="baselinePixels">基线图像素（RGBA，行跨度 baselineWidth*4）。</param>
    /// <param name="baselineWidth">基线图宽度（可与 w 不同，此时只比较重叠区）。</param>
    /// <param name="currentPixels">当前图像素（RGBA，行跨度 currentWidth*4）。</param>
    /// <param name="currentWidth">当前图宽度。</param>
    /// <param name="w">比较区域宽度。</param>
    /// <param name="h">比较区域高度。</param>
    /// <param name="threshold">阈值：仅比较 R/G/B，max(|dr|,|dg|,|db|) 严格大于它才算差异。</param>
    /// <param name="cellSize">差异网格边长（像素）。</param>
    /// <param name="cellCounts">差异网格计数（cellCols*cellRows，行主序），每个差异像素累加一次。</param>
    /// <param name="diffPixels">差异图输出（w*h*4）；为 null 时不写。差异像素写 (255,0,0,255)，其余写当前图 RGB + alpha=255。</param>
    internal static long ScreenshotDiff(
        byte[] baselinePixels, int baselineWidth,
        byte[] currentPixels, int currentWidth,
        int w, int h, int threshold, int cellSize, int[] cellCounts, byte[]? diffPixels) {
        var cellCols = (w + cellSize - 1) / cellSize;
        if (!Avx2.IsSupported || w < 8) {
            long scalarDiff = 0;
            for (var y = 0; y < h; y++) {
                for (var x = 0; x < w; x++) {
                    var ia = (y * baselineWidth + x) * 4;
                    var ib = (y * currentWidth + x) * 4;
                    var dr = Math.Abs(baselinePixels[ia] - currentPixels[ib]);
                    var dg = Math.Abs(baselinePixels[ia + 1] - currentPixels[ib + 1]);
                    var db = Math.Abs(baselinePixels[ia + 2] - currentPixels[ib + 2]);
                    var isDiff = Math.Max(dr, Math.Max(dg, db)) > threshold;
                    if (isDiff) {
                        scalarDiff++;
                        cellCounts[(y / cellSize) * cellCols + x / cellSize]++;
                    }
                    if (diffPixels is not null) {
                        var id = (y * w + x) * 4;
                        diffPixels[id] = isDiff ? (byte)255 : currentPixels[ib];
                        diffPixels[id + 1] = isDiff ? (byte)0 : currentPixels[ib + 1];
                        diffPixels[id + 2] = isDiff ? (byte)0 : currentPixels[ib + 2];
                        diffPixels[id + 3] = 255;
                    }
                }
            }
            return scalarDiff;
        }

        var rgbMask = ReplicatePixel(255, 255, 255, 0);
        var alphaMask = ReplicatePixel(0, 0, 0, 255);
        var red = ReplicatePixel(255, 0, 0, 255);
        var thrVec = Vector256.Create((byte)threshold);
        var rot1 = RotateBytesMask(1);
        var rot2 = RotateBytesMask(2);
        var zero = Vector256<byte>.Zero;
        long diffTotal = 0;
        for (var y = 0; y < h; y++) {
            var cellRow = (y / cellSize) * cellCols;
            var rowBase = y * baselineWidth * 4;
            var rowCur = y * currentWidth * 4;
            var rowDiff = y * w * 4;
            for (var cx = 0; cx < cellCols; cx++) {
                var x0 = cx * cellSize;
                var x1 = Math.Min(w, x0 + cellSize);
                var count = 0;
                var x = x0;
                // 每次 8 像素 = 32 字节：通道差绝对值（饱和减法双向或）→ 忽略 alpha → 每像素 4 字节取最大 → 与阈值饱和相减
                for (; x + 8 <= x1; x += 8) {
                    var a = Vector256.LoadUnsafe(ref baselinePixels[rowBase + x * 4]);
                    var b = Vector256.LoadUnsafe(ref currentPixels[rowCur + x * 4]);
                    var d = Avx2.And(Avx2.Or(Avx2.SubtractSaturate(a, b), Avx2.SubtractSaturate(b, a)), rgbMask);
                    var t = Avx2.Max(d, Avx2.Shuffle(d, rot1));
                    t = Avx2.Max(t, Avx2.Shuffle(t, rot2));
                    var over = Avx2.SubtractSaturate(t, thrVec);
                    // over 是 0..255 的差值本身，movemask 只取每字节最高位，先归一成 0xFF/0x00 掩码再数每像素第 0 字节。
                    var diffMask = Avx2.AndNot(Avx2.CompareEqual(over, zero), Vector256<byte>.AllBitsSet);
                    count += BitOperations.PopCount((uint)Avx2.MoveMask(diffMask) & 0x11111111u);
                    if (diffPixels is not null) {
                        var cur = Avx2.Or(b, alphaMask);
                        var blended = Avx2.Or(Avx2.And(diffMask, red), Avx2.AndNot(diffMask, cur));
                        blended.StoreUnsafe(ref diffPixels[rowDiff + x * 4]);
                    }
                }
                // 尾部不足 8 像素（或格内末尾）标量处理，保持与原实现逐像素一致
                for (; x < x1; x++) {
                    var ia = rowBase + x * 4;
                    var ib = rowCur + x * 4;
                    var dr = Math.Abs(baselinePixels[ia] - currentPixels[ib]);
                    var dg = Math.Abs(baselinePixels[ia + 1] - currentPixels[ib + 1]);
                    var db = Math.Abs(baselinePixels[ia + 2] - currentPixels[ib + 2]);
                    var isDiff = Math.Max(dr, Math.Max(dg, db)) > threshold;
                    if (isDiff) count++;
                    if (diffPixels is not null) {
                        var id = rowDiff + x * 4;
                        diffPixels[id] = isDiff ? (byte)255 : currentPixels[ib];
                        diffPixels[id + 1] = isDiff ? (byte)0 : currentPixels[ib + 1];
                        diffPixels[id + 2] = isDiff ? (byte)0 : currentPixels[ib + 2];
                        diffPixels[id + 3] = 255;
                    }
                }
                if (count != 0) cellCounts[cellRow + cx] += count;
                diffTotal += count;
            }
        }
        return diffTotal;
    }

    // ==================== temporal_stable_contour ====================

    /// <summary>多帧稳定轮廓：与首帧 R/G/B 差全部 ≤ threshold 的像素为稳定像素，写黑 (0,0,0,255)；其余写白 (255,255,255,255)。</summary>
    /// <param name="basePixels">首帧像素（RGBA）。</param>
    /// <param name="frames">其余同尺寸帧的像素（尺寸不同的帧调用方已过滤，与原实现 continue 语义一致）。</param>
    /// <param name="width">图宽。</param>
    /// <param name="height">图高。</param>
    /// <param name="threshold">阈值（可为任意 int：&lt;0 全不稳定、≥255 全稳定；无其它帧时全稳定）。</param>
    /// <param name="stable">输出稳定轮廓像素（width*height*4），全量覆盖。</param>
    /// <returns>稳定像素数。</returns>
    internal static int TemporalStableContour(byte[] basePixels, IReadOnlyList<byte[]> frames, int width, int height, int threshold, byte[] stable) {
        var pixelCount = width * height;
        if (frames.Count == 0 || threshold >= 255) {
            for (var i = 0; i < stable.Length; i += 4) {
                stable[i] = 0; stable[i + 1] = 0; stable[i + 2] = 0; stable[i + 3] = 255;
            }
            return pixelCount;
        }
        if (threshold < 0) {
            Array.Fill(stable, (byte)255);
            return 0;
        }
        if (Avx2.IsSupported && width >= 8 && (long)pixelCount * frames.Count >= 200_000 && height >= 8) {
            // 行间完全独立：每行写 stable 的互不相交区间，行计数汇总后求和。
            var rowCounts = new int[height];
            Parallel.For(0, height, y => rowCounts[y] = StableRow(basePixels, frames, width, y, threshold, stable));
            var total = 0;
            for (var y = 0; y < height; y++) total += rowCounts[y];
            return total;
        }
        var count = 0;
        for (var y = 0; y < height; y++) count += StableRow(basePixels, frames, width, y, threshold, stable);
        return count;
    }

    private static int StableRow(byte[] basePixels, IReadOnlyList<byte[]> frames, int width, int y, int threshold, byte[] stable) {
        var rowBase = y * width * 4;
        var rowLen = width * 4;
        var raw = stable;
        var count = 0;
        var x = 0;
        if (Avx2.IsSupported && rowLen >= 32) {
            var rgbMask = ReplicatePixel(255, 255, 255, 0);
            var alphaMask = ReplicatePixel(0, 0, 0, 255);
            var thrVec = Vector256.Create((byte)threshold);
            var rot1 = RotateBytesMask(1);
            var rot2 = RotateBytesMask(2);
            var zero = Vector256<byte>.Zero;
            var allOnes = Vector256<byte>.AllBitsSet;
            for (; x + 32 <= rowLen; x += 32) {
                var b = Vector256.LoadUnsafe(ref basePixels[rowBase + x]);
                var maxDiff = zero;
                for (var f = 0; f < frames.Count; f++) {
                    var p = Vector256.LoadUnsafe(ref frames[f][rowBase + x]);
                    var d = Avx2.And(Avx2.Or(Avx2.SubtractSaturate(b, p), Avx2.SubtractSaturate(p, b)), rgbMask);
                    maxDiff = Avx2.Max(maxDiff, d);
                }
                var over = Avx2.SubtractSaturate(maxDiff, thrVec);
                var s = Avx2.CompareEqual(over, zero);
                s = Avx2.And(s, Avx2.Shuffle(s, rot1));
                s = Avx2.And(s, Avx2.Shuffle(s, rot2));
                count += BitOperations.PopCount((uint)Avx2.MoveMask(s) & 0x11111111u);
                // 稳定像素清 RGB 留 alpha=255；不稳定像素全 FF（与白色底一致）。
                var res = Avx2.Or(Avx2.AndNot(s, allOnes), alphaMask);
                res.StoreUnsafe(ref raw[rowBase + x]);
            }
        }
        for (; x < rowLen; x += 4) {
            var stablePixel = true;
            for (var f = 0; f < frames.Count && stablePixel; f++) {
                var p = frames[f];
                for (var c = 0; c < 3; c++) {
                    if (Math.Abs(basePixels[rowBase + x + c] - p[rowBase + x + c]) > threshold) { stablePixel = false; break; }
                }
            }
            if (stablePixel) { raw[rowBase + x] = 0; raw[rowBase + x + 1] = 0; raw[rowBase + x + 2] = 0; count++; }
            else { raw[rowBase + x] = 255; raw[rowBase + x + 1] = 255; raw[rowBase + x + 2] = 255; }
            raw[rowBase + x + 3] = 255;
        }
        return count;
    }

    // ==================== DIB → RGBA ====================

    /// <summary>GDI DIB（32bpp BGRA、自下而上）转 RGBA 自上而下：行倒序 + 通道交换，alpha 固定 255。</summary>
    /// <param name="bgra">DIB 像素（宽*高*4，行 0 为图像最底行）。</param>
    /// <param name="width">宽。</param>
    /// <param name="height">高。</param>
    /// <returns>RGBA 像素（行 0 为图像最顶行）。</returns>
    internal static byte[] BgraToRgbaFlipped(byte[] bgra, int width, int height) {
        var stride = width * 4;
        var rgba = new byte[height * stride];
        if (Avx2.IsSupported && stride >= 32) {
            // pshufb：每像素取 [2,1,0,0x80]（0x80 置 0），再或上 alpha=255。
            var shuffleMask = Vector256.Create(
                Vector128.Create((byte)2, 1, 0, 0x80, 6, 5, 4, 0x80, 10, 9, 8, 0x80, 14, 13, 12, 0x80),
                Vector128.Create((byte)2, 1, 0, 0x80, 6, 5, 4, 0x80, 10, 9, 8, 0x80, 14, 13, 12, 0x80));
            var alpha = ReplicatePixel(0, 0, 0, 255);
            for (var y = 0; y < height; y++) {
                var src = (height - 1 - y) * stride;
                var dst = y * stride;
                var x = 0;
                for (; x + 32 <= stride; x += 32) {
                    var v = Vector256.LoadUnsafe(ref bgra[src + x]);
                    Avx2.Or(Avx2.Shuffle(v, shuffleMask), alpha).StoreUnsafe(ref rgba[dst + x]);
                }
                for (; x < stride; x += 4) SwapBgraToRgba(bgra, src + x, rgba, dst + x);
            }
            return rgba;
        }
        for (var y = 0; y < height; y++) {
            var src = (height - 1 - y) * stride;
            var dst = y * stride;
            for (var x = 0; x < stride; x += 4) SwapBgraToRgba(bgra, src + x, rgba, dst + x);
        }
        return rgba;
    }

    private static void SwapBgraToRgba(byte[] src, int s, byte[] dst, int d) {
        dst[d] = src[s + 2];
        dst[d + 1] = src[s + 1];
        dst[d + 2] = src[s];
        dst[d + 3] = 255;
    }

    // ==================== 公用向量小工具 ====================

    /// <summary>把同一 RGBA 像素复制 8 份铺满 256 位（32 字节 = 8 像素）。</summary>
    private static Vector256<byte> ReplicatePixel(byte r, byte g, byte b, byte a) {
        var lane = Vector128.Create(r, g, b, a, r, g, b, a, r, g, b, a, r, g, b, a);
        return Vector256.Create(lane, lane);
    }

    /// <summary>128 位通道内每 4 字节像素循环右移 k 字节的 pshufb 索引（两个 128 位通道相同）。</summary>
    private static Vector256<byte> RotateBytesMask(int k) {
        Span<byte> idx = stackalloc byte[16];
        for (var i = 0; i < 16; i++) {
            var laneStart = i & ~3;
            var offset = i & 3;
            idx[i] = (byte)(laneStart + ((offset + k) & 3));
        }
        var lane = Vector128.Create(idx);
        return Vector256.Create(lane, lane);
    }
}
