
namespace PithosDB.Core.Storage;

/// <summary>
/// Writes an immutable, sorted SSTable file from a sequence of key-value entries.
/// <para>
/// File layout:
/// <code>
/// [ data blocks (≤4 KB each) ]  ← each block: [compression:1][payloadLen:4][payload:N][CRC32:4]
/// [ bloom filter section     ]  ← hashCount (int32), bitCount (int32), bits (one byte per bit)
/// [ sparse index section     ]  ← entry count (int32), (keyLen, key, blockOffset)…
/// [ footer (16 bytes)        ]  ← bloomOffset (int64), indexOffset (int64)
/// </code>
/// </para>
/// <para>
/// Performance: entries are streamed once with a running block-size accumulator (no
/// per-entry O(block) re-scan), blocks are serialized into a reusable scratch buffer and
/// emitted with a single stream write per block, and the bloom/index sections are emitted
/// in one buffer each (no per-bit/per-entry BinaryWriter calls, no MemoryStream per block).
/// On-disk bytes are unchanged.
/// </para>
/// </summary>
public sealed class SSTableWriter
{
    private const int BlockSize = 4096;

    // Compression byte values stored in block headers.
    internal const byte CompressionNone = 0;
    internal const byte CompressionLz4  = 1;

    /// <summary>
    /// Writes <paramref name="entries"/> to a new SSTable file at <paramref name="path"/>.
    /// Entries must be supplied in byte-lexicographic key order. The file must not
    /// already exist.
    /// </summary>
    /// <param name="path">Destination file path.</param>
    /// <param name="entries">
    /// Sorted key-value pairs to write. A <see langword="null"/> value encodes a tombstone.
    /// </param>
    /// <param name="bloomFalsePositiveRate">
    /// Target false positive rate for the bloom filter. Defaults to 1%.
    /// </param>
    /// <param name="compression">Block compression algorithm. Defaults to <see cref="CompressionKind.None"/>.</param>
    public static void Write(string path, IEnumerable<KeyValuePair<byte[], byte[]?>> entries,
        double bloomFalsePositiveRate = 0.01, CompressionKind compression = CompressionKind.None)
    {
        // List<T>/arrays already support indexed access and Count — avoid the defensive
        // ToList() copy that previously duplicated the whole flush/compaction entry list.
        if (entries is IReadOnlyList<KeyValuePair<byte[], byte[]?>> entryList)
        {
            WriteIndexed(path, entryList, bloomFalsePositiveRate, compression);
            return;
        }
        WriteStreaming(path, entries, bloomFalsePositiveRate, compression);
    }

    private static void WriteIndexed(string path, IReadOnlyList<KeyValuePair<byte[], byte[]?>> entryList,
        double bloomFalsePositiveRate, CompressionKind compression)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);

        var bloom = new BloomFilter(Math.Max(1, entryList.Count), bloomFalsePositiveRate);
        for (int i = 0; i < entryList.Count; i++)
            bloom.Add(entryList[i].Key);

        var index = new List<(byte[] firstKey, long offset)>();
        var blockBuffer = new List<KeyValuePair<byte[], byte[]?>>();
        byte[] scratch = new byte[BlockSize * 2];
        long blockStart = 0;
        int runningBlockSize = 0;

        for (int i = 0; i < entryList.Count; i++)
        {
            var entry = entryList[i];
            blockBuffer.Add(entry);
            runningBlockSize += entry.Key.Length + (entry.Value?.Length ?? 0) + 9;
            if (runningBlockSize >= BlockSize)
            {
                FlushBlock(stream, blockBuffer, index, ref blockStart, compression, ref scratch);
                runningBlockSize = 0;
            }
        }

        if (blockBuffer.Count > 0)
            FlushBlock(stream, blockBuffer, index, ref blockStart, compression, ref scratch);

        WriteMetadataSections(stream, bloom, index);
    }

    /// <summary>
    /// Single-pass streaming writer for non-indexed entry sequences (e.g. compaction merge
    /// iterators): blocks are written as they arrive and only the keys are retained until
    /// the trailing bloom section is emitted, instead of materializing every key+value pair.
    /// </summary>
    private static void WriteStreaming(string path, IEnumerable<KeyValuePair<byte[], byte[]?>> entries,
        double bloomFalsePositiveRate, CompressionKind compression)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);

        var keys = new List<byte[]>();
        var index = new List<(byte[] firstKey, long offset)>();
        var blockBuffer = new List<KeyValuePair<byte[], byte[]?>>();
        byte[] scratch = new byte[BlockSize * 2];
        long blockStart = 0;
        int runningBlockSize = 0;

        foreach (var entry in entries)
        {
            keys.Add(entry.Key);
            blockBuffer.Add(entry);
            runningBlockSize += entry.Key.Length + (entry.Value?.Length ?? 0) + 9;
            if (runningBlockSize >= BlockSize)
            {
                FlushBlock(stream, blockBuffer, index, ref blockStart, compression, ref scratch);
                runningBlockSize = 0;
            }
        }

        if (blockBuffer.Count > 0)
            FlushBlock(stream, blockBuffer, index, ref blockStart, compression, ref scratch);

        var bloom = new BloomFilter(Math.Max(1, keys.Count), bloomFalsePositiveRate);
        for (int i = 0; i < keys.Count; i++)
            bloom.Add(keys[i]);
        keys.Clear();

        WriteMetadataSections(stream, bloom, index);
    }

    private static void WriteMetadataSections(FileStream stream, BloomFilter bloom, List<(byte[] firstKey, long offset)> index)
    {
        // Bloom filter section: [hashCount:4][bitCount:4][bits:bitCount]
        long bloomOffset = stream.Position;
        int bitCount = bloom.BitCount;
        var bloomBytes = new byte[8 + bitCount];
        BinaryPrimitives.WriteInt32LittleEndian(bloomBytes, bloom.HashCount);
        BinaryPrimitives.WriteInt32LittleEndian(bloomBytes.AsSpan(4), bitCount);
        bloom.CopyBitsTo(bloomBytes.AsSpan(8));
        stream.Write(bloomBytes);

        // Index section: [count:4]{[keyLen:4][key][offset:8]}*
        long indexOffset = stream.Position;
        int indexBytesLen = 4;
        for (int i = 0; i < index.Count; i++)
            indexBytesLen += 4 + index[i].firstKey.Length + 8;
        var indexBytes = new byte[indexBytesLen];
        BinaryPrimitives.WriteInt32LittleEndian(indexBytes, index.Count);
        int ipos = 4;
        for (int i = 0; i < index.Count; i++)
        {
            var (firstKey, offset) = index[i];
            BinaryPrimitives.WriteInt32LittleEndian(indexBytes.AsSpan(ipos), firstKey.Length);
            ipos += 4;
            firstKey.CopyTo(indexBytes.AsSpan(ipos));
            ipos += firstKey.Length;
            BinaryPrimitives.WriteInt64LittleEndian(indexBytes.AsSpan(ipos), offset);
            ipos += 8;
        }
        stream.Write(indexBytes);

        // Footer: bloomOffset then indexOffset (16 bytes total)
        Span<byte> footer = stackalloc byte[16];
        BinaryPrimitives.WriteInt64LittleEndian(footer, bloomOffset);
        BinaryPrimitives.WriteInt64LittleEndian(footer[8..], indexOffset);
        stream.Write(footer);
    }

    private static void FlushBlock(
        FileStream stream,
        List<KeyValuePair<byte[], byte[]?>> entries,
        List<(byte[] firstKey, long offset)> index,
        ref long blockStart,
        CompressionKind compression,
        ref byte[] scratch)
    {
        index.Add((entries[0].Key, blockStart));

        int rawLen = 4;
        for (int i = 0; i < entries.Count; i++)
        {
            var (key, value) = entries[i];
            rawLen += 4 + key.Length + 1 + (value is null ? 0 : 4 + value.Length);
        }

        // Layout in scratch: [compression:1][payloadLen:4][payload:rawLen][CRC32:4]
        int required = 5 + rawLen + 4;
        if (scratch.Length < required)
            scratch = new byte[Math.Max(required, scratch.Length * 2)];

        // Serialize raw block payload starting at offset 5.
        Span<byte> dst = scratch.AsSpan(5, rawLen);
        int p = 0;
        BinaryPrimitives.WriteInt32LittleEndian(dst, entries.Count);
        p += 4;
        for (int i = 0; i < entries.Count; i++)
        {
            var (key, value) = entries[i];
            BinaryPrimitives.WriteInt32LittleEndian(dst.Slice(p, 4), key.Length);
            p += 4;
            key.CopyTo(dst.Slice(p, key.Length));
            p += key.Length;
            dst[p++] = value is null ? (byte)1 : (byte)0;
            if (value is not null)
            {
                BinaryPrimitives.WriteInt32LittleEndian(dst.Slice(p, 4), value.Length);
                p += 4;
                value.CopyTo(dst.Slice(p, value.Length));
                p += value.Length;
            }
        }

        long blockEnd;
        if (compression == CompressionKind.Lz4)
        {
            byte[] payload = LZ4Pickler.Pickle(scratch.AsSpan(5, rawLen));
            scratch[0] = CompressionLz4;
            BinaryPrimitives.WriteInt32LittleEndian(scratch.AsSpan(1, 4), payload.Length);
            var crc = new Crc32();
            crc.Append(scratch.AsSpan(0, 5));
            crc.Append(payload);
            uint checksum = crc.GetCurrentHashAsUInt32();
            BinaryPrimitives.WriteUInt32LittleEndian(scratch.AsSpan(5 + rawLen, 4), checksum);
            stream.Write(scratch.AsSpan(0, 5));
            stream.Write(payload);
            stream.Write(scratch.AsSpan(5 + rawLen, 4));
            blockEnd = blockStart + 1 + 4 + payload.Length + 4;
        }
        else
        {
            scratch[0] = CompressionNone;
            BinaryPrimitives.WriteInt32LittleEndian(scratch.AsSpan(1, 4), rawLen);
            uint checksum = Crc32.HashToUInt32(scratch.AsSpan(0, 5 + rawLen));
            BinaryPrimitives.WriteUInt32LittleEndian(scratch.AsSpan(5 + rawLen, 4), checksum);
            stream.Write(scratch.AsSpan(0, required));
            blockEnd = blockStart + required;
        }

        blockStart = blockEnd;
        entries.Clear();
    }
}
