namespace JccAuditCli;

/// <summary>可达性位图：每节点 1 bit，OR 合并按运行时 SIMD 能力分发。</summary>
internal sealed class DeadCodeBitset {
    private readonly ulong[] _words;

    /// <summary>创建指定容量的位图。</summary>
    /// <param name="bitCount">位数。</param>
    public DeadCodeBitset(int bitCount) {
        BitCount = bitCount;
        _words = new ulong[Math.Max(1, (bitCount + 63) >> 6)];
    }

    /// <summary>获取位图容量（位数）。</summary>
    public int BitCount { get; }

    /// <summary>获取底层字序列（供分层遍历按位扫描）。</summary>
    public ReadOnlySpan<ulong> Words => _words;

    /// <summary>判断位是否已置位。</summary>
    /// <param name="index">位索引。</param>
    /// <returns>是否置位。</returns>
    public bool Contains(int index) =>
        (uint)index < (uint)BitCount && (_words[index >> 6] & (1UL << (index & 63))) != 0;

    /// <summary>置位。</summary>
    /// <param name="index">位索引。</param>
    public void Set(int index) {
        if ((uint)index < (uint)BitCount) _words[index >> 6] |= 1UL << (index & 63);
    }

    /// <summary>仅当位原本为 0 时置位。</summary>
    /// <param name="index">位索引。</param>
    /// <returns>是否为新置位。</returns>
    public bool SetIfNew(int index) {
        if ((uint)index >= (uint)BitCount) return false;
        ref var word = ref _words[index >> 6];
        var mask = 1UL << (index & 63);
        if ((word & mask) != 0) return false;
        word |= mask;
        return true;
    }

    /// <summary>判断位图是否为空。</summary>
    /// <returns>是否为空。</returns>
    public bool IsEmpty() {
        foreach (var word in _words) {
            if (word != 0) return false;
        }
        return true;
    }

    /// <summary>与另一同容量位图做按位 OR。</summary>
    /// <param name="other">另一位图。</param>
    /// <param name="useSimd">是否允许运行时 SIMD 分发。</param>
    public void OrWith(DeadCodeBitset other, bool useSimd) {
        var dst = _words.AsSpan();
        var src = other._words.AsSpan();
        var length = Math.Min(dst.Length, src.Length);
        var index = 0;
        if (useSimd) {
            if (Vector512.IsHardwareAccelerated) index = OrVector512(dst, src, length);
            else if (Vector256.IsHardwareAccelerated) index = OrVector256(dst, src, length);
            else if (Vector128.IsHardwareAccelerated) index = OrVector128(dst, src, length);
        }
        for (; index < length; index++) dst[index] |= src[index];
    }

    private static int OrVector512(Span<ulong> dst, Span<ulong> src, int length) {
        var index = 0;
        while (index + Vector512<ulong>.Count <= length) {
            ref var d = ref dst[index];
            ref var s = ref src[index];
            Vector512.StoreUnsafe(Vector512.LoadUnsafe(ref d) | Vector512.LoadUnsafe(ref s), ref d);
            index += Vector512<ulong>.Count;
        }
        return index;
    }

    private static int OrVector256(Span<ulong> dst, Span<ulong> src, int length) {
        var index = 0;
        while (index + Vector256<ulong>.Count <= length) {
            ref var d = ref dst[index];
            ref var s = ref src[index];
            Vector256.StoreUnsafe(Vector256.LoadUnsafe(ref d) | Vector256.LoadUnsafe(ref s), ref d);
            index += Vector256<ulong>.Count;
        }
        return index;
    }

    private static int OrVector128(Span<ulong> dst, Span<ulong> src, int length) {
        var index = 0;
        while (index + Vector128<ulong>.Count <= length) {
            ref var d = ref dst[index];
            ref var s = ref src[index];
            Vector128.StoreUnsafe(Vector128.LoadUnsafe(ref d) | Vector128.LoadUnsafe(ref s), ref d);
            index += Vector128<ulong>.Count;
        }
        return index;
    }
}