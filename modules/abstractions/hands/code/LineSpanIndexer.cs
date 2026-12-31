
namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 行范围索引器 — 零 GC Span 行遍历构建行范围 + 二分查找定位字符偏移所在行
/// <para>统一 RgEngine/SearchService 两处逐字符相同的行范围构建逻辑</para>
/// </summary>
public static class LineSpanIndexer {
    /// <summary>
    /// 构建行范围列表 — 零分配 Span 遍历，支持 \r\n 和 \n 行尾
    /// </summary>
    /// <param name="content">内容 Span</param>
    /// <param name="ct">取消令牌（可选）</param>
    /// <returns>行范围列表，每项为 (起始偏移, 行长度)</returns>
    public static List<LineCharRange> BuildLineRanges(ReadOnlySpan<char> content, CancellationToken ct = default) {
        if (content.Length == 0)
            return new List<LineCharRange>();
        // Pre-size from the vectorized newline count: exact capacity avoids repeated
        // doubling/growth copies for large files while the extra scan is SIMD-bound.
        var lineRanges = new List<LineCharRange>(content.Count('\n') + 1);
        var pos = 0;
        while (pos < content.Length) {
            ct.ThrowIfCancellationRequested();

            var nlIdx = content.Slice(pos).IndexOf('\n');
            if (nlIdx < 0) {
                lineRanges.Add(new LineCharRange(pos, content.Length - pos));
                break;
            }
            var lineStart = pos;
            var lineLen = nlIdx;
            if (lineLen > 0 && content[lineStart + lineLen - 1] == '\r')
                lineLen--;
            lineRanges.Add(new LineCharRange(lineStart, lineLen));
            pos += nlIdx + 1;
        }
        return lineRanges;
    }

    /// <summary>
    /// 二分查找定位字符偏移所在行号
    /// </summary>
    /// <param name="lineRanges">行范围列表</param>
    /// <param name="charIndex">字符偏移</param>
    /// <returns>行号（0-based），找不到返回 -1</returns>
    public static int FindLineIndex(List<LineCharRange> lineRanges, int charIndex) {
        var lo = 0;
        var hi = lineRanges.Count - 1;
        while (lo <= hi) {
            var mid = lo + ((hi - lo) >> 1);
            var (start, length) = lineRanges[mid];
            if (charIndex < start)
                hi = mid - 1;
            else if (charIndex >= start + length)
                lo = mid + 1;
            else
                return mid;
        }
        return lo < lineRanges.Count ? lo : -1;
    }
}

/// <summary>
/// 行字符范围 — 行起始偏移与行长度（不含行尾换行符）
/// <para>值类型：每行 8 字节内联存储在 List 中，避免大文件逐行堆分配（旧引用类型每行 24+ 字节对象头）。</para>
/// </summary>
/// <param name="Start">行起始字符偏移</param>
/// <param name="Length">行长度(字符数, 已排除 \r 与 \n)</param>
public readonly record struct LineCharRange(int Start, int Length);