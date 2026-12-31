using System.Runtime.InteropServices;

namespace McpToolDispatch;

/// <summary>
/// 错误行多模式匹配器 — SIMD 折叠 ASCII 大写后单趟 SearchValues 多模式搜索，替代原 15 次逐模式 Contains。
/// <para>语义与原短路链一致：命中位按原优先级归并 CiErrorCategory；含非 ASCII 字符的行回退原逐模式实现，保持 OrdinalIgnoreCase 的 Unicode 折叠语义。</para>
/// </summary>
internal static class CiErrorPatternMatcher {
    // 模式位序号（归并阶段仍按原短路链的类别优先级判定）
    private enum PatternBit {
        CsCompile = 0,
        MsbError = 1,
        MsbWarning = 2,
        FailBracket = 3,
        FailedPrefix = 4,
        ErrorMessage = 5,
        StackTrace = 6,
        Assert = 7,
        Failure = 8,
        WasCanceled = 9,
        Cancelling = 10,
        ExceededMax = 11,
        TimedOut = 12,
        ProcessExit = 13,
        ActionsError = 14,
        RuntimeMarker = 15,
    }

    private static readonly int s_maskMsBuild = (1 << (int)PatternBit.MsbError) | (1 << (int)PatternBit.MsbWarning);
    private static readonly int s_maskTestFailureAny = (1 << (int)PatternBit.FailBracket) | (1 << (int)PatternBit.FailedPrefix)
        | (1 << (int)PatternBit.ErrorMessage) | (1 << (int)PatternBit.StackTrace);
    private static readonly int s_maskCancelled = (1 << (int)PatternBit.WasCanceled) | (1 << (int)PatternBit.Cancelling);
    private static readonly int s_timedOutMask = (1 << (int)PatternBit.ExceededMax) | (1 << (int)PatternBit.TimedOut);

    // 行长度 <= 512 时走栈缓冲折叠副本，超出改走 ArrayPool 租借（日志长行极少）
    private static readonly int s_stackBufferChars = 512;

    // 全部小写：与 LowerAscii 折叠后的行同形；常量派生项保持与 CiLogAnalyzer 唯一数据源一致
    private static readonly string[] s_patterns = [
        "error cs",
        "error msb",
        "warning msb",
        "[fail]",
        "  failed ",
        "error message:",
        "stack trace:",
        "assert.",
        "failure",
        "was canceled",
        "cancelling the job",
        "exceeded the maximum",
        "timed out",
        CiLogAnalyzer.ExitCodeMarker.ToLowerInvariant(),
        CiLogAnalyzer.ErrorMarker.ToLowerInvariant(),
        CiLogAnalyzer.DllNotFoundMarker.ToLowerInvariant(),
        CiLogAnalyzer.TypeInitMarker.ToLowerInvariant(),
    ];

    private static readonly SearchValues<string> s_searchValues =
        SearchValues.Create(s_patterns, StringComparison.Ordinal);

    internal static (bool isError, CiErrorCategory category) TryClassify(ReadOnlySpan<char> line) {
        if (line.Length <= s_stackBufferChars) {
            Span<char> buffer = stackalloc char[512];
            return ClassifyLowered(line, buffer[..line.Length]);
        }
        var rented = ArrayPool<char>.Shared.Rent(line.Length);
        try {
            return ClassifyLowered(line, rented.AsSpan(0, line.Length));
        } finally {
            ArrayPool<char>.Shared.Return(rented);
        }
    }

    private static (bool isError, CiErrorCategory category) ClassifyLowered(ReadOnlySpan<char> line, Span<char> lowered) {
        if (!LowerAscii(line, lowered)) return TryClassifyLinear(line);
        var mask = 0;
        var rest = lowered;
        while (true) {
            var idx = rest.IndexOfAny(s_searchValues);
            if (idx < 0) break;
            var tail = rest[idx..];
            if (tail.StartsWith("error cs")) mask |= 1 << (int)PatternBit.CsCompile;
            else if (tail.StartsWith("error msb")) mask |= 1 << (int)PatternBit.MsbError;
            else if (tail.StartsWith("warning msb")) mask |= 1 << (int)PatternBit.MsbWarning;
            else if (tail.StartsWith("[fail]")) mask |= 1 << (int)PatternBit.FailBracket;
            else if (tail.StartsWith("  failed ")) mask |= 1 << (int)PatternBit.FailedPrefix;
            else if (tail.StartsWith("error message:")) mask |= 1 << (int)PatternBit.ErrorMessage;
            else if (tail.StartsWith("stack trace:")) mask |= 1 << (int)PatternBit.StackTrace;
            else if (tail.StartsWith("assert.")) mask |= 1 << (int)PatternBit.Assert;
            else if (tail.StartsWith("failure")) mask |= 1 << (int)PatternBit.Failure;
            else if (tail.StartsWith("was canceled")) mask |= 1 << (int)PatternBit.WasCanceled;
            else if (tail.StartsWith("cancelling the job")) mask |= 1 << (int)PatternBit.Cancelling;
            else if (tail.StartsWith("exceeded the maximum")) mask |= 1 << (int)PatternBit.ExceededMax;
            else if (tail.StartsWith("timed out")) mask |= 1 << (int)PatternBit.TimedOut;
            else if (tail.StartsWith("process completed with exit code")) mask |= 1 << (int)PatternBit.ProcessExit;
            else if (tail.StartsWith("##[error]")) mask |= 1 << (int)PatternBit.ActionsError;
            else if (tail.StartsWith("system.dllnotfoundexception") || tail.StartsWith("system.typeinitializationexception"))
                mask |= 1 << (int)PatternBit.RuntimeMarker;
            rest = rest[(idx + 1)..];
        }
        return ClassifyMask(line, mask);
    }

    private static (bool isError, CiErrorCategory category) ClassifyMask(ReadOnlySpan<char> line, int mask) {
        if (mask == 0) return (false, CiErrorCategory.Other);
        // 运行期异常标记大小写敏感：仅在折叠后命中候选时回原行确认
        if ((mask & (1 << (int)PatternBit.RuntimeMarker)) != 0 &&
            (line.Contains(CiLogAnalyzer.DllNotFoundMarker, StringComparison.Ordinal) ||
             line.Contains(CiLogAnalyzer.TypeInitMarker, StringComparison.Ordinal)))
            return (true, CiErrorCategory.RuntimeException);
        if ((mask & (1 << (int)PatternBit.CsCompile)) != 0) return (true, CiErrorCategory.CsCompile);
        if ((mask & s_maskMsBuild) != 0) return (true, CiErrorCategory.MsBuild);
        if ((mask & s_maskTestFailureAny) != 0 ||
            ((mask & (1 << (int)PatternBit.Assert)) != 0 && (mask & (1 << (int)PatternBit.Failure)) != 0))
            return (true, CiErrorCategory.TestFailure);
        if ((mask & s_maskCancelled) != 0) return (true, CiErrorCategory.Cancelled);
        if ((mask & s_timedOutMask) != 0) return (true, CiErrorCategory.Timeout);
        if ((mask & (1 << (int)PatternBit.ProcessExit)) != 0) return (true, CiErrorCategory.ProcessExit);
        if ((mask & (1 << (int)PatternBit.ActionsError)) != 0) return (true, CiErrorCategory.ActionsError);
        return (false, CiErrorCategory.Other);
    }

    /// <summary>SIMD 折叠 ASCII 大写 A-Z → a-z 并写出小写副本；返回 false 表示含非 ASCII 字符（须走线性回退）。</summary>
    private static bool LowerAscii(ReadOnlySpan<char> src, Span<char> dst) {
        var i = 0;
        var hasNonAscii = false;
        if (Vector256.IsHardwareAccelerated) {
            ref var sp = ref MemoryMarshal.GetReference(src);
            ref var dp = ref MemoryMarshal.GetReference(dst);
            var upperA = Vector256.Create((ushort)'A');
            var offset = Vector256.Create((ushort)32);
            var upperSpan = Vector256.Create((ushort)25);
            var highMask = Vector256.Create((ushort)0xFF80);
            var high = Vector256<ushort>.Zero;
            for (; i + 16 <= src.Length; i += 16) {
                ref var s16 = ref Unsafe.As<char, ushort>(ref Unsafe.Add(ref sp, i));
                var v = Vector256.LoadUnsafe(ref s16);
                high = Vector256.BitwiseOr(high, Vector256.BitwiseAnd(v, highMask));
                var lower = Vector256.BitwiseOr(v, offset);
                var isUpper = Vector256.LessThanOrEqual(v - upperA, upperSpan);
                var mapped = Vector256.ConditionalSelect(isUpper, lower, v);
                ref var d16 = ref Unsafe.As<char, ushort>(ref Unsafe.Add(ref dp, i));
                mapped.StoreUnsafe(ref d16);
            }
            hasNonAscii = !Vector256.EqualsAll(high, Vector256<ushort>.Zero);
        }
        for (; i < src.Length; i++) {
            var c = src[i];
            if (c >= 128) hasNonAscii = true;
            dst[i] = (uint)(c - 'A') <= 25 ? (char)(c | 0x20) : c;
        }
        return !hasNonAscii;
    }

    /// <summary>原逐模式短路链 — 非 ASCII 行回退路径，也是语义基准。</summary>
    private static (bool isError, CiErrorCategory category) TryClassifyLinear(ReadOnlySpan<char> line) {
        if (line.Contains(CiLogAnalyzer.DllNotFoundMarker, StringComparison.Ordinal) ||
            line.Contains(CiLogAnalyzer.TypeInitMarker, StringComparison.Ordinal))
            return (true, CiErrorCategory.RuntimeException);
        if (line.Contains("error CS", StringComparison.OrdinalIgnoreCase))
            return (true, CiErrorCategory.CsCompile);
        if (line.Contains("error MSB", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("warning MSB", StringComparison.OrdinalIgnoreCase))
            return (true, CiErrorCategory.MsBuild);
        if (line.Contains("[FAIL]", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("  Failed ", StringComparison.OrdinalIgnoreCase))
            return (true, CiErrorCategory.TestFailure);
        if (line.Contains("Error Message:", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Stack Trace:", StringComparison.OrdinalIgnoreCase))
            return (true, CiErrorCategory.TestFailure);
        if (line.Contains("Assert.", StringComparison.OrdinalIgnoreCase) &&
            line.Contains("Failure", StringComparison.OrdinalIgnoreCase))
            return (true, CiErrorCategory.TestFailure);
        if (line.Contains("was canceled", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Cancelling the job", StringComparison.OrdinalIgnoreCase))
            return (true, CiErrorCategory.Cancelled);
        if (line.Contains("exceeded the maximum", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("timed out", StringComparison.OrdinalIgnoreCase))
            return (true, CiErrorCategory.Timeout);
        if (line.Contains(CiLogAnalyzer.ExitCodeMarker, StringComparison.OrdinalIgnoreCase))
            return (true, CiErrorCategory.ProcessExit);
        if (line.Contains(CiLogAnalyzer.ErrorMarker, StringComparison.OrdinalIgnoreCase))
            return (true, CiErrorCategory.ActionsError);
        return (false, CiErrorCategory.Other);
    }
}
