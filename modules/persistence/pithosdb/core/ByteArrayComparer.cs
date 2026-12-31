namespace PithosDB.Core;

/// <summary>
/// Byte-lexicographic comparer for <see cref="T:byte[]"/> keys. Implements both
/// <see cref="IComparer{T}"/> (for sorted collections) and
/// <see cref="IEqualityComparer{T}"/> (for hash-based collections such as
/// <see cref="System.Collections.Generic.Dictionary{TKey,TValue}"/> and
/// <see cref="System.Collections.Generic.HashSet{T}"/>).
/// </summary>
public sealed class ByteArrayComparer : IComparer<byte[]>, IEqualityComparer<byte[]>
{
    /// <summary>Shared singleton instance.</summary>
    public static readonly ByteArrayComparer Instance = new();

    /// <inheritdoc/>
    public int Compare(byte[]? x, byte[]? y)
    {
        if (x is null && y is null) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        return x.AsSpan().SequenceCompareTo(y.AsSpan());
    }

    /// <inheritdoc/>
    public bool Equals(byte[]? x, byte[]? y) => Compare(x, y) == 0;

    /// <inheritdoc/>
    public int GetHashCode(byte[] obj)
    {
        // Fast 64-bit FNV-1a over 8/4/1-byte lanes with an avalanche finalizer.
        // HashCode.AddBytes' randomized Marvin path costs several multiplies per word
        // and dominates MemTable probing; equality/ordering is still SequenceCompareTo.
        ReadOnlySpan<byte> data = obj;
        ulong hash = 14695981039346656037UL;
        int i = 0;
        for (; i + 8 <= data.Length; i += 8)
        {
            hash ^= BinaryPrimitives.ReadUInt64LittleEndian(data[i..]);
            hash *= 1099511628211UL;
        }
        if (i + 4 <= data.Length)
        {
            hash ^= BinaryPrimitives.ReadUInt32LittleEndian(data[i..]);
            hash *= 1099511628211UL;
            i += 4;
        }
        for (; i < data.Length; i++)
        {
            hash ^= data[i];
            hash *= 1099511628211UL;
        }
        hash ^= (ulong)data.Length;
        hash ^= hash >> 33;
        hash *= 0xff51afd7ed558ccdUL;
        hash ^= hash >> 33;
        return (int)(hash ^ (hash >> 32));
    }
}
