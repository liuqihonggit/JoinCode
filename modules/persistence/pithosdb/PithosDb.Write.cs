namespace PithosDB.Core;

public sealed partial class PithosDb {
    /// A MemTable flush (and possible compaction) is triggered when the buffer
    /// exceeds <see cref="PithosOptions.MemTableSizeThreshold"/>.
    /// </summary>
    public void Put(byte[] key, byte[] value)
    {
        var stored = _options.EnableTtl ? ValueCodec.Encode(value) : value;
        ExecuteWrite(() =>
        {
            var view = Volatile.Read(ref _view);
            _wal?.AppendPut(key, stored);
            view.ActiveMemTable.Put(key, stored);
            MaybeFlushMemTable(view);
        });
    }

    /// <summary>
    /// Inserts or updates <paramref name="key"/> with <paramref name="value"/>, expiring
    /// it after <paramref name="ttl"/> elapses. The entry becomes invisible to reads as
    /// soon as the TTL expires and is physically removed during the next compaction.
    /// Requires <see cref="PithosOptions.EnableTtl"/> to be <see langword="true"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <see cref="PithosOptions.EnableTtl"/> is <see langword="false"/>.
    /// </exception>
    public void Put(byte[] key, byte[] value, TimeSpan ttl)
    {
        if (!_options.EnableTtl)
            throw new InvalidOperationException(
                "TTL writes require PithosOptions.EnableTtl = true.");

        var stored = ValueCodec.EncodeWithExpiry(value, DateTimeOffset.UtcNow.Add(ttl));
        ExecuteWrite(() =>
        {
            var view = Volatile.Read(ref _view);
            _wal?.AppendPut(key, stored);
            view.ActiveMemTable.Put(key, stored);
            MaybeFlushMemTable(view);
        });
    }

    /// <summary>
    /// Applies all operations in <paramref name="batch"/> atomically. The entire
    /// batch is written to the WAL as a single CRC-guarded record before any
    /// MemTable mutation occurs, so either every operation survives a crash or none do.
    /// </summary>
    public void Write(WriteBatch batch)
    {
        if (batch.Operations.Count == 0) return;
        ExecuteWrite(() => ApplyBatch(Volatile.Read(ref _view), batch));
    }

    // Encodes, WAL-appends, and MemTable-applies a batch. Caller runs on the writer thread.
    private void ApplyBatch(DbView view, WriteBatch batch)
    {
        if (batch.Operations.Count == 0) return;

        var operations = batch.Operations;
        var encoded = new List<(WalEntryType Type, byte[] Key, byte[]? Value)>(operations.Count);
        for (int i = 0; i < operations.Count; i++)
        {
            var op = operations[i];
            if (op.Type != WalEntryType.Put)
            {
                encoded.Add((op.Type, op.Key, op.Value));
                continue;
            }
            var putValue = op.Value ?? throw new InvalidOperationException("WAL Put 条目缺少 value");
            if (op.Ttl.HasValue)
            {
                if (!_options.EnableTtl)
                    throw new InvalidOperationException(
                        "TTL batch entries require PithosOptions.EnableTtl = true.");
                encoded.Add((op.Type, op.Key,
                    ValueCodec.EncodeWithExpiry(putValue, DateTimeOffset.UtcNow.Add(op.Ttl.Value))));
            }
            else
            {
                encoded.Add((op.Type, op.Key,
                    _options.EnableTtl ? ValueCodec.Encode(putValue) : putValue));
            }
        }

        _wal?.AppendBatch(encoded);
        foreach (var (type, key, value) in encoded)
        {
            if (type == WalEntryType.Put) view.ActiveMemTable.Put(key, value ?? throw new InvalidOperationException("WAL Put 条目缺少 value"));
            else view.ActiveMemTable.Delete(key);
        }
        MaybeFlushMemTable(view);
    }

    /// <summary>
    /// Deletes <paramref name="key"/> by writing a tombstone. Subsequent
    /// <see cref="TryGet"/> calls for this key return <see langword="false"/>
    /// until a new value is written. The tombstone is physically removed during
    /// compaction.
    /// </summary>
    public void Delete(byte[] key)
    {
        ExecuteWrite(() =>
        {
            var view = Volatile.Read(ref _view);
            _wal?.AppendDelete(key);
            view.ActiveMemTable.Delete(key);
            MaybeFlushMemTable(view);
        });
    }

    /// <summary>
    /// Deletes all live keys in the inclusive range [<paramref name="from"/>,
    /// <paramref name="to"/>] by writing tombstones in a single atomic
    /// <see cref="WriteBatch"/>. Omit either bound for an open-ended range;
    /// omit both to delete every key in the database. Keys inserted concurrently
    /// between the scan and the batch write are not affected.
    /// </summary>
    public void DeleteRange(byte[]? from = null, byte[]? to = null)
    {
        // Phase 1: collect keys without blocking writers.
        List<byte[]> keys;
        using (var scope = BeginRead())
        {
            var scanned = CollectScan(scope.View, from, to);
            keys = new List<byte[]>(scanned.Count);
            for (int i = 0; i < scanned.Count; i++)
                keys.Add(scanned[i].key);
        }

        if (keys.Count == 0) return;

        // Phase 2: write all tombstones atomically.
        var batch = new WriteBatch();
        foreach (var key in keys) batch.Delete(key);
        Write(batch);
    }

    /// <summary>
    /// Atomically reads <paramref name="key"/> and, if its current value equals
    /// <paramref name="expectedValue"/>, replaces it with <paramref name="newValue"/>.
    /// Returns <see langword="true"/> when the swap was applied, <see langword="false"/>
    /// when the current value did not match and no write was performed.
    /// <para>
    /// Pass <see langword="null"/> for <paramref name="expectedValue"/> to match a key
    /// that does not exist or has been deleted — useful for "insert if absent" semantics.
    /// </para>
    /// <para>
    /// The read and the conditional write run as one writer-mailbox operation, so no
    /// concurrent writer can observe an intermediate state.
    /// </para>
    /// </summary>
    public bool CompareAndSwap(byte[] key, byte[]? expectedValue, byte[] newValue) =>
        ExecuteWrite(() =>
        {
            var view = Volatile.Read(ref _view);
            var current = ReadCurrentValue(view, key);
            if (!BytesEqual(current, expectedValue)) return false;

            var stored = _options.EnableTtl ? ValueCodec.Encode(newValue) : newValue;
            _wal?.AppendPut(key, stored);
            view.ActiveMemTable.Put(key, stored);
            MaybeFlushMemTable(view);
            return true;
        });

    // Reads the decoded user value for 'key'. Caller runs on the writer thread.
    private byte[]? ReadCurrentValue(DbView view, byte[] key)
    {
        byte[]? raw;
        if (view.ActiveMemTable.TryGet(key, out raw))
        {
            if (raw is null) return null; // tombstone
            return DecodeAndFilter(key, raw, out var v) ? v : null;
        }
        var levels = view.Levels;
        for (int li = 0; li < levels.Count; li++)
        {
            var level = levels[li];
            for (int i = level.Count - 1; i >= 0; i--)
            {
                if (view.Readers[level[i]].TryGet(key, out raw))
                {
                    if (raw is null) return null; // tombstone
                    return DecodeAndFilter(key, raw, out var v) ? v : null;
                }
            }
        }
        return null;
    }

    private static bool BytesEqual(byte[]? a, byte[]? b)
    {
        if (a is null && b is null) return true;
        if (a is null || b is null) return false;
        return a.AsSpan().SequenceEqual(b.AsSpan());
    }

    // ── Reads ─────────────────────────────────────────────────────────────────

    private ReadScope BeginRead()
    {
        ThrowIfDisposed();
        Interlocked.Increment(ref _activeReads);
        return new ReadScope(this);
    }

    /// <summary>
    /// Looks up <paramref name="key"/>, searching the MemTable first, then each
    /// SSTable level from newest to oldest. Returns <see langword="false"/> if
    /// the key does not exist, has been deleted, has expired (TTL), or is filtered
    /// by <see cref="PithosOptions.CompactionFilter"/>. Multiple threads may call
    /// <see cref="TryGet"/> concurrently without blocking each other.
    /// </summary>
    public bool TryGet(byte[] key, out byte[]? value)
    {
        using var scope = BeginRead();
        var view = scope.View;

        byte[]? raw;
        if (view.ActiveMemTable.TryGet(key, out raw))
        {
            if (raw is null) { value = null; return false; } // tombstone
            return DecodeAndFilter(key, raw, out value);
        }

        var levels = view.Levels;
        for (int li = 0; li < levels.Count; li++)
        {
            var level = levels[li];
            for (int i = level.Count - 1; i >= 0; i--)
            {
                if (view.Readers[level[i]].TryGet(key, out raw))
                {
                    if (raw is null) { value = null; return false; } // tombstone
                    return DecodeAndFilter(key, raw, out value);
                }
            }
        }
        value = null;
        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="key"/> exists and has not been
    /// deleted, expired, or excluded by <see cref="PithosOptions.CompactionFilter"/>.
    /// Equivalent to <see cref="TryGet"/> without materialising the value — useful when
    /// only key presence needs to be confirmed.
    /// </summary>
    public bool KeyExists(byte[] key) => TryGet(key, out _);

    /// <summary>
    /// Asynchronously returns <see langword="true"/> if <paramref name="key"/> exists.
    /// </summary>
    public Task<bool> KeyExistsAsync(byte[] key, CancellationToken cancellationToken = default)
        => Task.Run(() => KeyExists(key), cancellationToken);

    /// <summary>
    /// Returns all live key-value pairs whose keys fall within the inclusive range
    /// [<paramref name="from"/>, <paramref name="to"/>], in sorted order. Omit either
    /// bound for an open-ended scan; omit both for a full scan. Expired and filtered
    /// entries are excluded.
    /// </summary>
    public IEnumerable<(byte[] key, byte[] value)> Scan(byte[]? from = null, byte[]? to = null)
    {
        using var scope = BeginRead();
        return CollectScan(scope.View, from, to);
    }

    /// <summary>
    /// Returns an approximate count of live keys in the inclusive range
    /// [<paramref name="from"/>, <paramref name="to"/>]. Omit either bound for an
    /// open-ended range; omit both for the full database.
    /// <para>
    /// The count is exact for keys in the MemTable and a block-level approximation
    /// for keys in SSTables — each SSTable block that overlaps the range contributes
    /// one unit regardless of how many keys it contains. The result may overcount
    /// when the same key exists in both the MemTable and an SSTable (before the next
    /// compaction), and does not reflect tombstones that shadow SSTable values.
    /// Use this for query planning and informational stats, not for exact counts.
    /// </para>
    /// </summary>
    public long ApproximateCount(byte[]? from = null, byte[]? to = null)
    {
        using var scope = BeginRead();
        var view = scope.View;
        var cmp = ByteArrayComparer.Instance;

        long count = 0;

        // Exact live count from the MemTable.
        foreach (var kv in view.ActiveMemTable.GetSortedEntries())
        {
            if (from != null && cmp.Compare(kv.Key, from) < 0) continue;
            if (to   != null && cmp.Compare(kv.Key, to)   > 0) break;
            if (kv.Value != null) count++; // skip tombstones
        }

        // Block-level approximation from SSTables across all levels.
        foreach (var level in view.Levels)
            foreach (var path in level)
                count += view.Readers[path].ApproximateKeyCount(from, to);

        return count;
    }

    /// <summary>
    /// Returns all live key-value pairs whose keys begin with <paramref name="prefix"/>,
    /// in sorted order. An empty prefix matches every key (equivalent to a full scan).
    /// Expired and filtered entries are excluded.
    /// </summary>
    public IEnumerable<(byte[] key, byte[] value)> ScanPrefix(byte[] prefix)
    {
        if (prefix.Length == 0) return Scan();

        byte[]? upper = ComputePrefixUpperBound(prefix);

        using var scope = BeginRead();
        return CollectScan(scope.View, prefix, upper)
            .Where(e => e.key.AsSpan().StartsWith(prefix))
            .ToList();
    }

    // Returns the smallest key that is lexicographically greater than every key
    // starting with 'prefix', used as the inclusive upper bound for a prefix scan.
    // Increments the rightmost non-0xFF byte and truncates everything after it.
    // Returns null when all bytes are 0xFF (prefix spans the entire key space).
    private static byte[]? ComputePrefixUpperBound(byte[] prefix)
    {
        for (int i = prefix.Length - 1; i >= 0; i--)
        {
            if (prefix[i] < 0xFF)
            {
                var upper = prefix[0..(i + 1)];
                upper[i]++;
                return upper;
            }
        }
        return null; // all bytes are 0xFF — no upper bound exists
    }

    /// <summary>
    /// Returns all live key-value pairs in the inclusive range
    /// [<paramref name="from"/>, <paramref name="to"/>] in descending key order.
    /// Omit either bound for an open-ended range; omit both for a full reverse scan.
    /// Expired and filtered entries are excluded.
    /// </summary>
    public IEnumerable<(byte[] key, byte[] value)> ScanDescending(byte[]? from = null, byte[]? to = null)
    {
        using var scope = BeginRead();
        var results = CollectScan(scope.View, from, to);
        results.Reverse();
        return results;
    }

    // Strips the TTL header (when EnableTtl), checks expiry, and applies the
    // compaction filter. Returns false if the entry should be hidden from the caller.
    private bool DecodeAndFilter(byte[] key, byte[] raw, out byte[]? value)
    {
        if (_options.EnableTtl)
        {
            value = ValueCodec.Decode(raw);
            if (value is null) return false; // expired
        }
        else
        {
            value = raw;
        }

        if (_options.CompactionFilter?.ShouldKeep(key, value) == false)
        {
            value = null;
            return false;
        }
        return true;
    }

    private List<(byte[] key, byte[] value)> CollectScan(DbView view, byte[]? from, byte[]? to)
    {
        var comparer = ByteArrayComparer.Instance;

        var enumerators = new List<IEnumerator<KeyValuePair<byte[], byte[]?>>>();
        enumerators.Add(view.ActiveMemTable.GetSortedEntries().GetEnumerator());
        var levels = view.Levels;
        for (int li = 0; li < levels.Count; li++)
        {
            var level = levels[li];
            for (int i = level.Count - 1; i >= 0; i--)
                enumerators.Add(view.Readers[level[i]].ReadAllEntries().GetEnumerator());
        }

        var pq = CreateScanQueue(enumerators);

        var results = new List<(byte[] key, byte[] value)>();
        byte[]? lastKey = null;

        while (pq.Count > 0)
        {
            var (key, value, idx) = pq.Dequeue();

            bool isDuplicate = lastKey is not null && comparer.Compare(lastKey, key) == 0;
            lastKey = key;

            if (enumerators[idx].MoveNext())
            {
                var kv = enumerators[idx].Current;
                pq.Enqueue((kv.Key, kv.Value, idx), (kv.Key, idx));
            }

            if (isDuplicate) continue;
            if (value is null) continue; // tombstone

            if (!TryDecodeScanEntry(key, value, out var userValue)) continue;

            if (from is not null && comparer.Compare(key, from) < 0) continue;
            if (to   is not null && comparer.Compare(key, to)   > 0) break;

            results.Add((key, userValue));
        }

        foreach (var e in enumerators) e.Dispose();
        return results;
    }

    private static PriorityQueue<(byte[] key, byte[]? value, int src), (byte[], int)> CreateScanQueue(
        List<IEnumerator<KeyValuePair<byte[], byte[]?>>> enumerators)
    {
        var comparer = ByteArrayComparer.Instance;
        var pq = new PriorityQueue<(byte[] key, byte[]? value, int src), (byte[], int)>(
            Comparer<(byte[], int)>.Create((a, b) =>
            {
                int c = comparer.Compare(a.Item1, b.Item1);
                return c != 0 ? c : a.Item2.CompareTo(b.Item2);
            }));

        for (int i = 0; i < enumerators.Count; i++)
        {
            if (enumerators[i].MoveNext())
            {
                var kv = enumerators[i].Current;
                pq.Enqueue((kv.Key, kv.Value, i), (kv.Key, i));
            }
        }
        return pq;
    }

    private bool TryDecodeScanEntry(byte[] key, byte[] value, out byte[] userValue)
    {
        if (_options.EnableTtl)
        {
            var decoded = ValueCodec.Decode(value);
            if (decoded is null)
            {
                userValue = Array.Empty<byte>();
                return false; // expired
            }
            userValue = decoded;
        }
        else
        {
            userValue = value;
        }

        return _options.CompactionFilter?.ShouldKeep(key, userValue) != false;
    }

    // ── Flush / compaction ────────────────────────────────────────────────────

    // Runs on the writer thread. Swaps the active MemTable for a fresh one and
    // publishes a new view; the old MemTable stays alive for readers that captured
    // the previous view and is reclaimed by GC once they finish.
    private void MaybeFlushMemTable(DbView view)
    {
        if (_options.InMemory) return;
        if (view.ActiveMemTable.SizeBytes < _options.MemTableSizeThreshold.Value) return;

        FlushActiveMemTable(view);
    }

    private void FlushActiveMemTable(DbView view)
    {
        string sstPath = Path.Combine(_directory, $"L0_{Guid.NewGuid():N}.sst");
        SSTableWriter.Write(sstPath, view.ActiveMemTable.GetSortedEntries(), _options.BloomFilterFalsePositiveRate, _options.Compression);

        var reader = SSTableReader.Open(sstPath, _blockCache);

        var levels = view.CloneLevels();
        if (levels.Count == 0) levels.Add([]);
        levels[0].Add(sstPath);

        var readers = view.CloneReaders();
        readers[sstPath] = reader;

        Volatile.Write(ref _view, new DbView(levels, readers, new MemTable()));

        ResetWal();

        _manifest.Write(levels);
        SignalCompaction();
    }

    /// <summary>
    /// 关闭并重建 WAL 文件。MemTable 已 flush 到 SST 后调用，清空 WAL 避免下次启动重复 replay。
    /// <para>
    /// Windows 上 FileStream.Dispose 后文件句柄释放可能有延迟（防病毒扫描、文件系统缓存），
    /// File.Delete 可能抛 IOException。此时改用截断文件内容代替删除；
    /// 截断也失败则保留原文件，WriteAheadLog.Open 以 Append 模式追加，下次 replay 幂等无碍。
    /// </para>
    /// </summary>
    private void ResetWal()
    {
        var walPath = Path.Combine(_directory, "wal.log");
        _wal?.Dispose();
        try
        {
            File.Delete(walPath);
        }
        catch (IOException)
        {
            try { using var fs = new FileStream(walPath, FileMode.Truncate, FileAccess.Write, FileShare.None); }
            catch { }
        }
        _wal = WriteAheadLog.Open(walPath, _options.WalSyncMode, _options.WalSyncIntervalMs);
    }

    /// <summary>
    /// Unconditionally flushes MemTable to SSTable on shutdown — no threshold check.
    /// <para>Ensures all in-memory writes survive across process restarts. Without this,
    /// unflushed data lives only in WAL; if a prior flush deleted/recreated the WAL,
    /// earlier writes are invisible to the next process.</para>
    /// </summary>
    private void FlushForShutdown()
    {
        if (_options.InMemory) return;

        var view = Volatile.Read(ref _view);
        if (view.ActiveMemTable.SizeBytes == 0) return;

        FlushActiveMemTable(view);
    }

}
