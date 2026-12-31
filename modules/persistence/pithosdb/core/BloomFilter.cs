namespace PithosDB.Core;

/// <summary>
/// Probabilistic membership filter using double-hashing over MurmurHash3.
/// <see cref="MightContain"/> never returns a false negative — if a key was
/// <see cref="Add">added</see>, it will always return <see langword="true"/>.
/// False positives are possible at the configured rate (default 1%).
/// Used by <see cref="Storage.SSTableReader"/> to skip disk reads for keys
/// that are definitely not in a given SSTable.
/// <para>In-memory storage is a packed 64-bit word bitset (1 bit per slot) so probes stay cache-resident and allocation-free;
/// <see cref="Serialize"/> and the <see cref="BloomFilter(bool[], int)"/> restore constructor keep the one-byte-per-bit external shape unchanged.</para>
/// </summary>
public sealed class BloomFilter
{
    private readonly ulong[] _words;
    private readonly int _bitCount;
    private readonly int _hashCount;

    /// <summary>
    /// Creates a new filter sized for <paramref name="capacity"/> items at the
    /// given <paramref name="falsePositiveRate"/>.
    /// </summary>
    /// <param name="capacity">Expected number of items to be inserted.</param>
    /// <param name="falsePositiveRate">Target false positive probability (0–1).</param>
    public BloomFilter(int capacity, double falsePositiveRate = 0.01)
    {
        _bitCount = OptimalBitCount(capacity, falsePositiveRate);
        _words = new ulong[(_bitCount + 63) >> 6];
        _hashCount = OptimalHashCount(_bitCount, capacity);
    }

    /// <summary>
    /// Restores a filter from a previously serialized bit array and hash count,
    /// as returned by <see cref="Serialize"/>.
    /// </summary>
    public BloomFilter(bool[] bits, int hashCount)
    {
        _bitCount = bits.Length;
        _words = new ulong[(_bitCount + 63) >> 6];
        for (int i = 0; i < bits.Length; i++)
        {
            if (bits[i]) _words[i >> 6] |= 1UL << (i & 63);
        }
        _hashCount = hashCount;
    }

    /// <summary>
    /// Restores a filter directly from the one-byte-per-bit serialized form (any non-zero byte = set bit)
    /// without materializing an intermediate bool array.
    /// </summary>
    internal BloomFilter(ReadOnlySpan<byte> bitBytes, int probeCount)
    {
        _bitCount = bitBytes.Length;
        _words = new ulong[(_bitCount + 63) >> 6];
        for (int i = 0; i < bitBytes.Length; i++)
        {
            if (bitBytes[i] != 0) _words[i >> 6] |= 1UL << (i & 63);
        }
        _hashCount = probeCount;
    }

    /// <summary>Number of bit slots in this filter.</summary>
    internal int BitCount => _bitCount;

    /// <summary>Number of hash probes per key.</summary>
    internal int ProbeCount => _hashCount;

    /// <summary>Writes the one-byte-per-bit serialized form into <paramref name="destination"/> (each byte 0 or 1).</summary>
    internal void CopyBitsTo(Span<byte> destination)
    {
        var words = _words;
        int bitIndex = 0;
        for (int w = 0; w < words.Length; w++)
        {
            ulong word = words[w];
            int end = Math.Min(64, _bitCount - bitIndex);
            for (int b = 0; b < end; b++)
                destination[bitIndex + b] = (byte)((word >> b) & 1UL);
            bitIndex += end;
        }
    }

    /// <summary>Records <paramref name="key"/> in the filter.</summary>
    public void Add(byte[] key)
    {
        var (h1, h2) = HashPair(key);
        var hashCount = _hashCount;
        var bitCount = (uint)_bitCount;
        var words = _words;
        for (int i = 0; i < hashCount; i++)
        {
            var index = (int)((h1 + (uint)i * h2) % bitCount);
            words[index >> 6] |= 1UL << (index & 63);
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="key"/> might be in the
    /// set, or <see langword="false"/> if it is definitely not. A <see langword="true"/>
    /// result may be a false positive.
    /// </summary>
    public bool MightContain(byte[] key)
    {
        var (h1, h2) = HashPair(key);
        var hashCount = _hashCount;
        var bitCount = (uint)_bitCount;
        var words = _words;
        for (int i = 0; i < hashCount; i++)
        {
            var index = (int)((h1 + (uint)i * h2) % bitCount);
            if ((words[index >> 6] & (1UL << (index & 63))) == 0) return false;
        }
        return true;
    }

    /// <summary>
    /// Returns the internal bit array and hash count needed to reconstruct this
    /// filter via <see cref="BloomFilter(bool[], int)"/>.
    /// </summary>
    public (bool[] bits, int hashCount) Serialize()
    {
        var bits = new bool[_bitCount];
        var words = _words;
        for (int i = 0; i < _bitCount; i++)
        {
            bits[i] = (words[i >> 6] & (1UL << (i & 63))) != 0;
        }
        return (bits, _hashCount);
    }

    private static (uint h1, uint h2) HashPair(byte[] key)
    {
        var h1 = MurmurHash3(key, 0);
        var h2 = MurmurHash3(key, h1);
        return (h1, h2);
    }

    private static uint MurmurHash3(byte[] data, uint seed)
    {
        uint h = seed;
        int i = 0;
        while (i + 4 <= data.Length)
        {
            uint k = BitConverter.ToUInt32(data, i);
            k *= 0xcc9e2d51; k = (k << 15) | (k >> 17); k *= 0x1b873593;
            h ^= k; h = (h << 13) | (h >> 19); h = h * 5 + 0xe6546b64;
            i += 4;
        }
        uint rem = 0;
        switch (data.Length - i)
        {
            case 3: rem ^= (uint)data[i + 2] << 16; goto case 2;
            case 2: rem ^= (uint)data[i + 1] << 8; goto case 1;
            case 1: rem ^= data[i]; rem *= 0xcc9e2d51; rem = (rem << 15) | (rem >> 17); rem *= 0x1b873593; h ^= rem; break;
        }
        h ^= (uint)data.Length;
        h ^= h >> 16; h *= 0x85ebca6b; h ^= h >> 13; h *= 0xc2b2ae35; h ^= h >> 16;
        return h;
    }

    private static int OptimalBitCount(int n, double p) =>
        (int)Math.Ceiling(-n * Math.Log(p) / (Math.Log(2) * Math.Log(2)));

    private static int OptimalHashCount(int m, int n) =>
        Math.Max(1, (int)Math.Round((double)m / n * Math.Log(2)));
}
