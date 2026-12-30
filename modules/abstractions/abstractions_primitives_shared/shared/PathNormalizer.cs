namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 路径归一化工具 — 统一处理路径分隔符(\ /)、尾分隔符、叶子名提取
/// 替代散落各处的私有 NormalizePath 方法,确保全项目路径处理一致
/// <para>落于 contractual 层（abstractions_primitives_shared），供 <c>values/FilePath</c> 等 L0 值对象复用；
/// 原在 abstractions_primitives_utils（该工程引用本工程，方向为 utils→shared，不能反向引用）。</para>
/// </summary>
public static class PathNormalizer {
    /// <summary>
    /// 去除路径首尾空白和尾部分隔符(\ /),不解析为绝对路径
    /// </summary>
    public static string TrimTrailingSeparators(string path) {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;
        return path.Trim().TrimEnd('/', '\\');
    }

    /// <summary>
    /// 获取叶子名(文件/目录名),跨 \ / 分隔符,先去尾分隔符再取
    /// <para>不依赖 Path.GetFileName — Linux 上 Path.GetFileName 不识别 \ 分隔符</para>
    /// </summary>
    public static string GetLeafName(string path) {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;
        var trimmed = path.TrimEnd('/', '\\');
        var lastSep = Math.Max(trimmed.LastIndexOf('/'), trimmed.LastIndexOf('\\'));
        return lastSep >= 0 ? trimmed[(lastSep + 1)..] : trimmed;
    }

    /// <summary>
    /// 归一化路径:Trim + 统一分隔符为平台分隔符 + 去尾分隔符
    /// <para>不依赖 Path.GetFullPath — Linux 上 GetFullPath 不识别 \ 分隔符,且会引入工作目录副作用</para>
    /// </summary>
    public static string Normalize(string path) {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;
        var sep = System.IO.Path.DirectorySeparatorChar;
        var span = path.AsSpan().Trim();
        if (span.IsEmpty) return string.Empty;

        var end = span.Length;
        while (end > 0 && (span[end - 1] == '\\' || span[end - 1] == '/'))
            end--;
        if (end == 0) return string.Empty;
        var effective = span[..end];

        var needsReplace = false;
        for (var i = 0; i < effective.Length; i++) {
            if (effective[i] == '\\' || effective[i] == '/') { needsReplace = true; break; }
        }
        if (!needsReplace) return effective.ToString();

        var len = effective.Length;
        if (len <= 512) {
            Span<char> buf = stackalloc char[len];
            for (var i = 0; i < len; i++) {
                var c = effective[i];
                buf[i] = (c == '\\' || c == '/') ? sep : c;
            }
            return new string(buf);
        }
        var heapBuf = new char[len];
        for (var i = 0; i < len; i++) {
            var c = effective[i];
            heapBuf[i] = (c == '\\' || c == '/') ? sep : c;
        }
        return new string(heapBuf);
    }

    /// <summary>
    /// 归一化后 Ordinal 比对(大小写敏感)
    /// </summary>
    public static bool EqualsOrdinal(string? a, string? b)
        => string.Equals(Normalize(a ?? string.Empty), Normalize(b ?? string.Empty), StringComparison.Ordinal);

    /// <summary>
    /// 归一化后 OrdinalIgnoreCase 比对(大小写不敏感)
    /// </summary>
    public static bool EqualsIgnoreCase(string? a, string? b)
        => string.Equals(Normalize(a ?? string.Empty), Normalize(b ?? string.Empty), StringComparison.OrdinalIgnoreCase);
}
