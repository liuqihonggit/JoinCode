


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
/// </summary>
public sealed class WriteAheadLog : IDisposable
{
    private readonly FileStream _stream;
    private readonly BinaryWriter _writer;
    private readonly WalSyncMode _syncMode;
    private readonly Timer? _syncTimer;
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
    /// 工厂方法（ADR 0129）：FileStream 打开可能抛 IOException，若后续 BinaryWriter/Timer
    /// 构造失败，已打开的 FileStream 在 catch 中释放，避免半构造化泄漏。
    /// </remarks>
    public static WriteAheadLog Open(string path, WalSyncMode syncMode = WalSyncMode.Full, int syncIntervalMs = 200)
    {
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        Timer? syncTimer = null;
        try
        {
            var writer = new BinaryWriter(stream);
            if (syncMode == WalSyncMode.Periodic)
                syncTimer = new Timer(_ => { try { stream.Flush(); } catch { } },
                    null, syncIntervalMs, syncIntervalMs);
            return new WriteAheadLog(stream, writer, syncMode, syncTimer);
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
    private WriteAheadLog(FileStream stream, BinaryWriter writer, WalSyncMode syncMode, Timer? syncTimer)
    {
        _stream = stream;
        _writer = writer;
        _syncMode = syncMode;
        _syncTimer = syncTimer;
    }

    /// <summary>
    /// Appends a CRC32-guarded PUT record and flushes to disk.
    /// Format: <c>[Put(1)][keyLen(4)][key][valLen(4)][value][CRC32(4)]</c>
    /// </summary>
    public void AppendPut(byte[] key, byte[] value)
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            bw.Write((byte)WalEntryType.Put);
            bw.Write(key.Length);
            bw.Write(key);
            bw.Write(value.Length);
            bw.Write(value);
        }
        WriteRecordWithCrc(ms);
    }

    /// <summary>
    /// Appends a CRC32-guarded DELETE record and flushes to disk.
    /// Format: <c>[Delete(1)][keyLen(4)][key][CRC32(4)]</c>
    /// </summary>
    public void AppendDelete(byte[] key)
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            bw.Write((byte)WalEntryType.Delete);
            bw.Write(key.Length);
            bw.Write(key);
        }
        WriteRecordWithCrc(ms);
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
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            foreach (var (type, key, value) in operations)
            {
                bw.Write((byte)type);
                bw.Write(key.Length);
                bw.Write(key);
                if (type == WalEntryType.Put)
                {
                    var putPayload = value ?? throw new InvalidOperationException("WAL Put 缺少 value");
                    bw.Write(putPayload.Length);
                    bw.Write(putPayload);
                }
            }
        }

        var payload = ms.GetBuffer().AsSpan(0, (int)ms.Length);
        _writer.Write((byte)WalEntryType.Batch);
        _writer.Write((int)ms.Length);
        _writer.Write(payload);
        _writer.Write(Crc32.HashToUInt32(payload));
        if (_syncMode == WalSyncMode.Full) _stream.Flush();
    }

    private void WriteRecordWithCrc(MemoryStream ms)
    {
        var record = ms.GetBuffer().AsSpan(0, (int)ms.Length);
        _writer.Write(record);
        _writer.Write(Crc32.HashToUInt32(record));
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

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new BinaryReader(stream);

        while (stream.Position < stream.Length)
        {
            if (stream.Length - stream.Position < 1) yield break;
            byte typeByte = reader.ReadByte();
            var type = (WalEntryType)typeByte;

            if (type == WalEntryType.Batch)
            {
                // CRC covers payload bytes only (excludes type byte and length field).
                if (stream.Length - stream.Position < 4) yield break;
                int payloadLen = reader.ReadInt32();
                // 负数长度必须单独挡：`剩余 < 负数` 恒为 false，会让 ReadBytes 抛
                // ArgumentOutOfRangeException，把「尾记录写坏」升级成「进程起不来」。
                if (payloadLen < 0 || stream.Length - stream.Position < payloadLen + 4L) yield break;
                var payload = reader.ReadBytes(payloadLen);
                uint storedCrc = reader.ReadUInt32();
                if (Crc32.HashToUInt32(payload) != storedCrc) yield break;
                var (batchEntries, batchValid) = DecodeBatchPayload(payload);
                foreach (var entry in batchEntries) yield return entry;
                if (!batchValid) yield break;
            }
            else
            {
                if (!TryReadSingleRecord(stream, reader, typeByte, type, out var key, out var value)) yield break;
                yield return (type, key, value);
            }
        }
    }

    private static (List<(WalEntryType type, byte[] key, byte[]? value)> Entries, bool Valid) DecodeBatchPayload(byte[] payload) {
        var entries = new List<(WalEntryType type, byte[] key, byte[]? value)>();
        using var ms = new MemoryStream(payload);
        using var batchReader = new BinaryReader(ms);
        while (ms.Position < ms.Length)
        {
            // 批量段内部同样要挡负长度与越界：段内字节来自磁盘，不能当作可信输入。
            if (ms.Length - ms.Position < 5) return (entries, false);
            var opType = (WalEntryType)batchReader.ReadByte();
            int bKeyLen = batchReader.ReadInt32();
            if (bKeyLen < 0 || ms.Length - ms.Position < bKeyLen) return (entries, false);
            var bKey = batchReader.ReadBytes(bKeyLen);
            if (opType == WalEntryType.Put)
            {
                if (ms.Length - ms.Position < 4) return (entries, false);
                int bValLen = batchReader.ReadInt32();
                if (bValLen < 0 || ms.Length - ms.Position < bValLen) return (entries, false);
                entries.Add((opType, bKey, batchReader.ReadBytes(bValLen)));
            }
            else
            {
                entries.Add((opType, bKey, null));
            }
        }
        return (entries, true);
    }

    private static bool TryReadSingleRecord(
        FileStream stream, BinaryReader reader, byte typeByte, WalEntryType type,
        out byte[] key, out byte[]? value) {
        key = [];
        value = null;
        // Put / Delete: CRC covers type byte through last data byte.
        // Accumulate bytes incrementally as we read each field.
        var crc = new Crc32();
        Span<byte> typeBuf = stackalloc byte[1] { typeByte };
        crc.Append(typeBuf);

        if (stream.Length - stream.Position < 4) return false;
        var keyLenBytes = reader.ReadBytes(4);
        int keyLen = BinaryPrimitives.ReadInt32LittleEndian(keyLenBytes);
        crc.Append(keyLenBytes);
        if (keyLen < 0 || stream.Length - stream.Position < keyLen) return false;
        key = reader.ReadBytes(keyLen);
        crc.Append(key);

        if (type == WalEntryType.Put)
        {
            if (stream.Length - stream.Position < 4) return false;
            var valLenBytes = reader.ReadBytes(4);
            int valLen = BinaryPrimitives.ReadInt32LittleEndian(valLenBytes);
            crc.Append(valLenBytes);
            if (valLen < 0 || stream.Length - stream.Position < valLen) return false;
            value = reader.ReadBytes(valLen);
            crc.Append(value);
        }

        if (stream.Length - stream.Position < 4) return false;
        uint storedCrc = reader.ReadUInt32();
        return crc.GetCurrentHashAsUInt32() == storedCrc;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        // Stop the periodic timer before flushing so it doesn't race with Dispose.
        _syncTimer?.Dispose();
        // Final flush ensures any buffered writes reach the OS before we close.
        try { _stream.Flush(); } catch (ObjectDisposedException) { }
        _writer.Dispose();
        _stream.Dispose();
    }
}
