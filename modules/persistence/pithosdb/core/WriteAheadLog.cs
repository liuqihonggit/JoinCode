
namespace PithosDB.Core;

/// <summary>Entry type discriminator stored as the first byte of each WAL record.</summary>
public enum WalEntryType : byte { Put = 1, Delete = 2, Batch = 3 }

/// <summary>
/// Append-only binary log that provides crash durability for unflushed MemTable writes.
/// Every <see cref="AppendPut"/>, <see cref="AppendDelete"/>, and <see cref="AppendBatch"/>
/// is written before the corresponding MemTable mutation is applied. Flush behavior is
/// controlled by <see cref="WalSyncMode"/>. On startup, <see cref="Replay"/> re-applies
/// all records to rebuild the MemTable. The log file is deleted and recreated after each
/// successful MemTable flush to SSTable.
/// <para>
/// Record formats (all multi-byte integers are little-endian):
/// <list type="bullet">
/// <item>Put:    <c>[Put(1)][keyLen(4)][key][valLen(4)][value][CRC32(4)]</c></item>
/// <item>Delete: <c>[Delete(1)][keyLen(4)][key][CRC32(4)]</c></item>
/// <item>Batch:  <c>[Batch(1)][payloadLen(4)][payload][CRC32(4)]</c> — CRC covers payload only</item>
/// </list>
/// For Put and Delete the CRC covers all bytes from the type discriminator through the last
/// data byte. A truncated record or CRC mismatch causes <see cref="Replay"/> to stop at
/// that point; earlier records in the same log are unaffected.
/// </para>
/// <para>
/// Performance: append serializes directly into a reusable scratch buffer and writes the
/// whole record in one stream call (no per-record MemoryStream/BinaryWriter); replay
/// reads the log into one buffer and parses records as spans, verifying CRC over the
/// contiguous record bytes (no BinaryReader field reads, no intermediate per-field arrays).
/// </para>
/// </summary>
public sealed class WriteAheadLog : IDisposable
{
    private readonly FileStream _stream;
    private readonly WalSyncMode _syncMode;
    private readonly Timer? _syncTimer;
    private byte[] _scratch = new byte[256];
    private int _disposed;

    /// <summary>
    /// Opens or creates the WAL file at <paramref name="path"/> in append mode.
    /// </summary>
    /// <param name="path">Path to the WAL file.</param>
    /// <param name="syncMode">
    /// Controls when data is flushed to the OS write buffer.
    /// <see cref="WalSyncMode.Full"/> (default) flushes after every record.
    /// <see cref="WalSyncMode.Periodic"/> flushes on a background timer.
    /// <see cref="WalSyncMode.None"/> never flushes explicitly.
    /// </param>
    /// <param name="syncIntervalMs">
    /// Background flush interval in milliseconds. Only used when
    /// <paramref name="syncMode"/> is <see cref="WalSyncMode.Periodic"/>.
    /// </param>
    /// <remarks>
    /// 工厂方法（ADR 0129）：FileStream 打开可能抛 IOException，若后续 Timer
    /// 构造失败，已打开的 FileStream 在 catch 中释放，避免半构造化泄漏。
    /// </remarks>
    public static WriteAheadLog Open(string path, WalSyncMode syncMode = WalSyncMode.Full, int syncIntervalMs = 200)
    {
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        Timer? syncTimer = null;
        try
        {
            if (syncMode == WalSyncMode.Periodic)
                syncTimer = new Timer(_ => { try { stream.Flush(); } catch { } },
                    null, syncIntervalMs, syncIntervalMs);
            return new WriteAheadLog(stream, syncMode, syncTimer);
        }
        catch
        {
            syncTimer?.Dispose();
            stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 私有构造函数 — 仅字段赋值，不执行任何可能抛异常的 IO（ADR 0129）。
    /// </summary>
    private WriteAheadLog(FileStream stream, WalSyncMode syncMode, Timer? syncTimer)
    {
        _stream = stream;
        _syncMode = syncMode;
        _syncTimer = syncTimer;
    }

    private Span<byte> EnsureScratch(int required)
    {
        if (_scratch.Length < required)
        {
            int newSize = Math.Max(required, _scratch.Length * 2);
            _scratch = new byte[newSize];
        }
        return _scratch.AsSpan();
    }

    /// <summary>
    /// Appends a CRC32-guarded PUT record and flushes to disk.
    /// Format: <c>[Put(1)][keyLen(4)][key][valLen(4)][value][CRC32(4)]</c>
    /// </summary>
    public void AppendPut(byte[] key, byte[] value)
    {
        int total = 1 + 4 + key.Length + 4 + value.Length + 4;
        var buf = EnsureScratch(total);
        int pos = 0;
        buf[pos++] = (byte)WalEntryType.Put;
        BinaryPrimitives.WriteInt32LittleEndian(buf.Slice(pos, 4), key.Length);
        pos += 4;
        key.CopyTo(buf.Slice(pos, key.Length));
        pos += key.Length;
        BinaryPrimitives.WriteInt32LittleEndian(buf.Slice(pos, 4), value.Length);
        pos += 4;
        value.CopyTo(buf.Slice(pos, value.Length));
        pos += value.Length;
        uint crc = Crc32.HashToUInt32(buf[..pos]);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(pos, 4), crc);
        _stream.Write(buf[..total]);
        if (_syncMode == WalSyncMode.Full) _stream.Flush();
    }

    /// <summary>
    /// Appends a CRC32-guarded DELETE record and flushes to disk.
    /// Format: <c>[Delete(1)][keyLen(4)][key][CRC32(4)]</c>
    /// </summary>
    public void AppendDelete(byte[] key)
    {
        int total = 1 + 4 + key.Length + 4;
        var buf = EnsureScratch(total);
        int pos = 0;
        buf[pos++] = (byte)WalEntryType.Delete;
        BinaryPrimitives.WriteInt32LittleEndian(buf.Slice(pos, 4), key.Length);
        pos += 4;
        key.CopyTo(buf.Slice(pos, key.Length));
        pos += key.Length;
        uint crc = Crc32.HashToUInt32(buf[..pos]);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(pos, 4), crc);
        _stream.Write(buf[..total]);
        if (_syncMode == WalSyncMode.Full) _stream.Flush();
    }

    /// <summary>
    /// Appends a BATCH record containing all <paramref name="operations"/> in a single
    /// CRC32-guarded write, then flushes to disk.
    /// Format: <c>[Batch(1)][payloadLen(4)][payload][CRC32(4)]</c> — CRC covers payload only.
    /// On replay, a missing or mismatched CRC causes the record (and all subsequent records)
    /// to be silently dropped, preserving atomicity.
    /// </summary>
    internal void AppendBatch(List<(WalEntryType Type, byte[] Key, byte[]? Value)> operations)
    {
        int payloadLen = 0;
        foreach (var (type, key, value) in operations)
        {
            payloadLen += 1 + 4 + key.Length;
            if (type == WalEntryType.Put)
            {
                var putPayload = value ?? throw new InvalidOperationException("WAL Put 缺少 value");
                payloadLen += 4 + putPayload.Length;
            }
        }

        int total = 1 + 4 + payloadLen + 4;
        var buf = EnsureScratch(total);
        buf[0] = (byte)WalEntryType.Batch;
        BinaryPrimitives.WriteInt32LittleEndian(buf.Slice(1, 4), payloadLen);
        int pos = 5;
        foreach (var (type, key, value) in operations)
        {
            buf[pos++] = (byte)type;
            BinaryPrimitives.WriteInt32LittleEndian(buf.Slice(pos, 4), key.Length);
            pos += 4;
            key.CopyTo(buf.Slice(pos, key.Length));
            pos += key.Length;
            if (type == WalEntryType.Put)
            {
                var putPayload = value ?? throw new InvalidOperationException("WAL Put 缺少 value");
                BinaryPrimitives.WriteInt32LittleEndian(buf.Slice(pos, 4), putPayload.Length);
                pos += 4;
                putPayload.CopyTo(buf.Slice(pos, putPayload.Length));
                pos += putPayload.Length;
            }
        }
        uint crc = Crc32.HashToUInt32(buf.Slice(5, payloadLen));
        BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(pos, 4), crc);
        _stream.Write(buf[..total]);
        if (_syncMode == WalSyncMode.Full) _stream.Flush();
    }

    /// <summary>
    /// Replays all records from the WAL file at <paramref name="path"/>.
    /// Returns an empty sequence if the file does not exist.
    /// <para>
    /// Partial trailing records and CRC mismatches cause replay to stop silently at that
    /// point — earlier records are unaffected. This guarantees that a crash mid-write
    /// never produces a partially-applied record on recovery.
    /// </para>
    /// </summary>
    public static IEnumerable<(WalEntryType type, byte[] key, byte[]? value)> Replay(string path)
    {
        if (!File.Exists(path)) yield break;

        byte[] data;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            long length = stream.Length;
            if (length == 0) yield break;
            data = new byte[length];
            stream.ReadExactly(data);
        }

        int total = data.Length;
        int pos = 0;
        while (pos < total)
        {
            byte typeByte = data[pos];
            if (typeByte == (byte)WalEntryType.Batch)
            {
                if (total - pos < 5) yield break;
                int payloadLen = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos + 1, 4));
                // 负数长度必须单独挡：`剩余 < 负数` 恒为 false，会让切片越界。
                if (payloadLen < 0 || total - pos - 5 < payloadLen + 4) yield break;
                int payloadStart = pos + 5;
                int payloadEnd = payloadStart + payloadLen;
                uint storedBatchCrc = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(payloadEnd, 4));
                if (Crc32.HashToUInt32(data.AsSpan(payloadStart, payloadLen)) != storedBatchCrc) yield break;
                pos = payloadEnd + 4;

                int bpos = payloadStart;
                bool batchValid = true;
                while (bpos < payloadEnd)
                {
                    // 批量段内部同样要挡负长度与越界：段内字节来自磁盘，不能当作可信输入。
                    if (payloadEnd - bpos < 5) { batchValid = false; break; }
                    var opType = (WalEntryType)data[bpos];
                    int bKeyLen = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(bpos + 1, 4));
                    bpos += 5;
                    if (bKeyLen < 0 || payloadEnd - bpos < bKeyLen) { batchValid = false; break; }
                    var bKey = data.AsSpan(bpos, bKeyLen).ToArray();
                    bpos += bKeyLen;
                    byte[]? bValue = null;
                    if (opType == WalEntryType.Put)
                    {
                        if (payloadEnd - bpos < 4) { batchValid = false; break; }
                        int bValLen = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(bpos, 4));
                        bpos += 4;
                        if (bValLen < 0 || payloadEnd - bpos < bValLen) { batchValid = false; break; }
                        bValue = data.AsSpan(bpos, bValLen).ToArray();
                        bpos += bValLen;
                    }
                    yield return (opType, bKey, bValue);
                }
                if (!batchValid) yield break;
                continue;
            }

            // Put / Delete: CRC covers type byte through last data byte.
            var type = (WalEntryType)typeByte;
            int recordStart = pos;
            if (total - pos - 1 < 4) yield break;
            int keyLen = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos + 1, 4));
            int keyStart = pos + 5;
            if (keyLen < 0 || total - keyStart < keyLen) yield break;
            var key = data.AsSpan(keyStart, keyLen).ToArray();
            int p = keyStart + keyLen;
            byte[]? value = null;
            if (type == WalEntryType.Put)
            {
                if (total - p < 4) yield break;
                int valLen = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p, 4));
                p += 4;
                if (valLen < 0 || total - p < valLen) yield break;
                value = data.AsSpan(p, valLen).ToArray();
                p += valLen;
            }
            if (total - p < 4) yield break;
            uint storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p, 4));
            if (Crc32.HashToUInt32(data.AsSpan(recordStart, p - recordStart)) != storedCrc) yield break;
            pos = p + 4;
            yield return (type, key, value);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        // Stop the periodic timer before flushing so it doesn't race with Dispose.
        _syncTimer?.Dispose();
        // Final flush ensures any buffered writes reach the OS before we close.
        try { _stream.Flush(); } catch (ObjectDisposedException) { }
        _stream.Dispose();
    }
}
