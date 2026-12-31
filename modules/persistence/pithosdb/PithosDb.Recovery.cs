namespace PithosDB.Core;

public sealed partial class PithosDb {
    private void SignalCompaction()
    {
        if (_options.DisableCompaction) return;
        // Bounded capacity 1 with DropWrite: a pending signal already covers this flush.
        _compactionSignal.Writer.TryWrite(true);
    }

    private void CompactionLoop()
    {
        while (true)
        {
            bool signaled;
            try { signaled = _compactionSignal.Reader.WaitToReadAsync(_compactionCts.Token).AsTask().GetAwaiter().GetResult(); }  // style-allow: sync-block — 同步存储 API 契约: PithosDb 对外同步事务与压缩入口
            catch (OperationCanceledException) { return; }
            catch (ChannelClosedException) { return; }

            if (!signaled) return;

            while (_compactionSignal.Reader.TryRead(out _)) { }

            // Drain all pending work before sleeping again. A single
            // CompactIfNeeded pass may make a previously-under-limit level
            // go over its limit (L0→L1 can push L1 over its limit), so we
            // loop until no level needs compaction.
            try
            {
                while (_compactor.CompactIfNeeded()
                       && !_compactionCts.IsCancellationRequested) { }
            }
            catch { /* exceptions must not kill the compaction thread */ }
        }
    }

    /// <summary>
    /// Commits a finished compaction: publishes a new view (merged file added, sources
    /// removed) and rewrites the manifest before any source file is deleted. Runs as one
    /// writer-mailbox operation so it is serialised with flushes and WAL resets.
    /// </summary>
    /// <returns>The shared readers removed from the view; dispose them only after reads drain.</returns>
    internal List<SSTableReader> CommitCompaction(int level, IReadOnlyList<string> sources, string outPath, SSTableReader newReader)
    {
        List<SSTableReader> removed = [];
        EnqueueWriteCore(() =>
        {
            var view = Volatile.Read(ref _view);
            var levels = view.CloneLevels();
            while (levels.Count <= level + 1) levels.Add([]);
            levels[level + 1].Add(outPath);

            var readers = view.CloneReaders();
            readers[outPath] = newReader;

            foreach (var path in sources)
            {
                levels[level].Remove(path);
                if (readers.Remove(path, out var cached))
                    removed.Add(cached);
            }

            Volatile.Write(ref _view, new DbView(levels, readers, view.ActiveMemTable));
            _manifest.Write(levels);
        });
        return removed;
    }

    /// <summary>
    /// Blocks until every in-flight reader has left its read scope. The compactor calls
    /// this before disposing retired readers and deleting source SSTable files.
    /// </summary>
    internal void WaitForReadersToDrain()
    {
        var spinner = new SpinWait();
        while (Volatile.Read(ref _activeReads) != 0)
            spinner.SpinOnce();
    }

    // ── Recovery ──────────────────────────────────────────────────────────────

    private void RecoverFromWal()
    {
        var memTable = Volatile.Read(ref _view).ActiveMemTable;
        foreach (var (type, key, value) in WriteAheadLog.Replay(Path.Combine(_directory, "wal.log")))
        {
            if (type != WalEntryType.Put) {
                memTable.Delete(key);
                continue;
            }
            memTable.Put(key, value ?? throw new InvalidOperationException("WAL Put 条目缺少 value"));
        }
    }

    private void RecoverSSTables()
    {
        var log = _options.DiagnosticLog;
        DeleteEmptySstFiles(log);

        var levels = new List<List<string>>();
        var readers = new Dictionary<string, SSTableReader>(StringComparer.Ordinal);

        if (_manifest.TryRead(out var manifestLevels))
        {
            for (int i = 0; i < manifestLevels.Count; i++)
            {
                while (levels.Count <= i) levels.Add([]);
                foreach (var path in manifestLevels[i])
                {
                    if (!File.Exists(path)) continue;
                    if (new FileInfo(path).Length == 0) continue;
                    levels[i].Add(path);
                    readers[path] = SSTableReader.Open(path, _blockCache);
                }
            }

            var knownFiles = new HashSet<string>(
                manifestLevels.SelectMany(l => l).Select(p => Path.GetFullPath(p)),
                StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.GetFiles(_directory, "*.sst"))
            {
                if (!knownFiles.Contains(Path.GetFullPath(path)))
                {
                    log?.Invoke($"[PithosDB.RecoverSSTables] deleting orphaned SST file not in manifest: {path}");
                    File.Delete(path);
                }
            }
        }
        else
        {
            foreach (var path in Directory.GetFiles(_directory, "*.sst").OrderBy(File.GetCreationTimeUtc))
            {
                if (new FileInfo(path).Length == 0) continue;
                var name = Path.GetFileNameWithoutExtension(path);
                var sep = name.IndexOf('_');
                if (sep < 2 || !name.StartsWith('L')) continue;
                if (!int.TryParse(name[1..sep], out int level)) continue;

                while (levels.Count <= level) levels.Add([]);
                levels[level].Add(path);
                readers[path] = SSTableReader.Open(path, _blockCache);
            }

            if (levels.Count > 0)
                _manifest.Write(levels);
        }

        var activeMemTable = Volatile.Read(ref _view).ActiveMemTable;
        Volatile.Write(ref _view, new DbView(levels, readers, activeMemTable));
    }

    private void DeleteEmptySstFiles(Action<string>? log)
    {
        var sstFiles = Directory.GetFiles(_directory, "*.sst");
        foreach (var path in sstFiles)
        {
            if (new FileInfo(path).Length == 0)
            {
                log?.Invoke($"[PithosDB.RecoverSSTables] deleting empty SST file: {path}");
                try { File.Delete(path); } catch { }
            }
        }
    }

    // ── Stats ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns a point-in-time <see cref="DbStats"/> snapshot: MemTable usage,
    /// per-level SSTable file counts and on-disk sizes, block cache occupancy,
    /// and WAL size. The snapshot is captured from the published view without
    /// blocking writers; the call is fast for typical level counts but does perform
    /// one <see cref="FileInfo"/> lookup per SSTable file.
    /// </summary>
    public DbStats GetStats()
    {
        using var scope = BeginRead();
        var view = scope.View;

        var fileCounts = view.Levels.Select(l => l.Count).ToList();
        var diskSizes  = view.Levels
            .Select(l => l.Sum(p => File.Exists(p) ? new FileInfo(p).Length : 0L))
            .ToList();

        long walSize = -1;
        if (!_options.InMemory)
        {
            var walPath = Path.Combine(_directory, "wal.log");
            walSize = File.Exists(walPath) ? new FileInfo(walPath).Length : 0L;
        }

        return new DbStats
        {
            MemTableSizeBytes        = view.ActiveMemTable.SizeBytes,
            MemTableEntryCount       = view.ActiveMemTable.Count,
            LevelCount               = view.Levels.Count,
            FileCountPerLevel        = fileCounts,
            DiskSizeBytesPerLevel    = diskSizes,
            TotalSstFileCount        = fileCounts.Sum(),
            TotalSstDiskSizeBytes    = diskSizes.Sum(),
            BlockCacheCurrentSizeBytes = _blockCache?.CurrentSizeBytes ?? -1L,
            BlockCacheMaxSizeBytes     = _blockCache is not null ? _options.BlockCacheSizeBytes.Value : -1L,
            WalSizeBytes             = walSize,
        };
    }

    /// <summary>
    /// Asynchronously returns a <see cref="DbStats"/> snapshot.
    /// </summary>
    public Task<DbStats> GetStatsAsync(CancellationToken cancellationToken = default)
        => Task.Run(GetStats, cancellationToken);

    // ── Transactions ──────────────────────────────────────────────────────────

    /// <summary>
    /// Begins a new optimistic <see cref="Transaction"/>. A point-in-time
    /// <see cref="Snapshot"/> is taken at this moment to provide consistent reads
    /// throughout the transaction's lifetime. Dispose or <see cref="Transaction.Rollback"/>
    /// the returned transaction if it is not committed.
    /// </summary>
    public Transaction BeginTransaction()
    {
        ThrowIfDisposed();
        return new Transaction(this, GetSnapshot());
    }

    // Validates the read set and applies the write batch atomically as one
    // writer-mailbox operation. Returns false (without applying any writes) on conflict.
    internal bool TryCommitTransaction(
        Snapshot snapshot,
        IReadOnlyCollection<byte[]> readKeys,
        WriteBatch batch) =>
        ExecuteWrite(() =>
        {
            var view = Volatile.Read(ref _view);
            foreach (var key in readKeys)
            {
                var current = ReadCurrentValue(view, key);
                snapshot.TryGet(key, out var snapVal);
                if (!BytesEqual(current, snapVal)) return false;
            }
            ApplyBatch(view, batch);
            return true;
        });

    // ── Snapshot ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Creates a point-in-time <see cref="Snapshot"/> of the database. The snapshot
    /// reflects the exact state at the moment this method is called and remains
    /// consistent regardless of subsequent writes or compactions. Dispose the snapshot
    /// when finished to release its file handles.
    /// <para>
    /// The snapshot opens independent <see cref="Storage.SSTableReader"/> instances so
    /// it does not share file handles with the live database. On Linux, open handles
    /// keep file inodes alive after compaction removes them; on Windows, compaction
    /// deletions silently fail and orphaned files are cleaned up on the next database
    /// open.
    /// </para>
    /// </summary>
    public Snapshot GetSnapshot()
    {
        using var scope = BeginRead();
        var view = scope.View;

        // Copy the MemTable into an independent sorted dictionary.
        var mem = new SortedDictionary<byte[], byte[]?>(ByteArrayComparer.Instance);
        foreach (var kv in view.ActiveMemTable.GetSortedEntries())
            mem[kv.Key] = kv.Value;

        // Capture the level structure and open dedicated readers for each SSTable.
        // These readers are independent of the shared cache so the snapshot remains
        // readable even after compaction recycles the shared cache entries.
        var levelPaths = view.Levels.Select(l => new List<string>(l)).ToList();
        var readers = new Dictionary<string, SSTableReader>(StringComparer.Ordinal);
        foreach (var path in levelPaths.SelectMany(l => l))
            readers[path] = SSTableReader.Open(path);

        return new Snapshot(mem, levelPaths, readers, _options);
    }

    // ── In-memory factory ─────────────────────────────────────────────────────

    /// <summary>
    /// Creates an in-memory <see cref="PithosDb"/> that stores no data on disk.
    /// No directory is required; data is lost when the instance is disposed.
    /// Useful for unit testing and ephemeral workloads.
    /// </summary>
    /// <param name="options">
    /// Optional tuning options. <see cref="PithosOptions.InMemory"/> is forced to
    /// <see langword="true"/>; disk-related settings (block cache, compression, etc.)
    /// are ignored. Pass <see langword="null"/> to use defaults.
    /// </param>
    public static PithosDb OpenInMemory(PithosOptions? options = null)
    {
        if (options is not null && !options.InMemory)
            throw new ArgumentException(
                $"Options passed to {nameof(OpenInMemory)} must have {nameof(PithosOptions.InMemory)} = true.",
                nameof(options));

        return Open(":memory:", options ?? new PithosOptions { InMemory = true });
    }

    // ── Async API ──────────────────────────────────────────────────────────────
    //
    // The synchronous API blocks the calling thread on the writer mailbox. Each async
    // method offloads its synchronous counterpart to the thread pool via Task.Run so
    // callers' threads are freed while WAL fsyncs and SSTable reads are in progress —
    // the primary value for ASP.NET and other async-first hosts.

    /// <summary>
    /// Asynchronously inserts or updates <paramref name="key"/> with <paramref name="value"/>.
    /// </summary>
    public Task PutAsync(byte[] key, byte[] value, CancellationToken cancellationToken = default)
        => Task.Run(() => Put(key, value), cancellationToken);

    /// <summary>
    /// Asynchronously inserts or updates <paramref name="key"/> with <paramref name="value"/>,
    /// expiring after <paramref name="ttl"/> elapses.
    /// Requires <see cref="PithosOptions.EnableTtl"/> to be <see langword="true"/>.
    /// </summary>
    public Task PutAsync(byte[] key, byte[] value, TimeSpan ttl, CancellationToken cancellationToken = default)
        => Task.Run(() => Put(key, value, ttl), cancellationToken);

    /// <summary>
    /// Asynchronously looks up <paramref name="key"/>. Returns the value, or
    /// <see langword="null"/> if the key does not exist, has been deleted, has expired,
    /// or is excluded by the compaction filter.
    /// </summary>
    public Task<byte[]?> GetAsync(byte[] key, CancellationToken cancellationToken = default)
        => Task.Run<byte[]?>(() => TryGet(key, out var v) ? v : null, cancellationToken);

    /// <summary>
    /// Asynchronously deletes <paramref name="key"/> by writing a tombstone.
    /// </summary>
    public Task DeleteAsync(byte[] key, CancellationToken cancellationToken = default)
        => Task.Run(() => Delete(key), cancellationToken);

    /// <summary>
    /// Asynchronously deletes all live keys in the inclusive range
    /// [<paramref name="from"/>, <paramref name="to"/>].
    /// </summary>
    public Task DeleteRangeAsync(byte[]? from = null, byte[]? to = null, CancellationToken cancellationToken = default)
        => Task.Run(() => DeleteRange(from, to), cancellationToken);

    /// <summary>
    /// Asynchronously performs a compare-and-swap on <paramref name="key"/>.
    /// Returns <see langword="true"/> when the swap was applied.
    /// </summary>
    public Task<bool> CompareAndSwapAsync(byte[] key, byte[]? expectedValue, byte[] newValue,
        CancellationToken cancellationToken = default)
        => Task.Run(() => CompareAndSwap(key, expectedValue, newValue), cancellationToken);

    /// <summary>
    /// Asynchronously applies all operations in <paramref name="batch"/> atomically.
    /// </summary>
    public Task WriteAsync(WriteBatch batch, CancellationToken cancellationToken = default)
        => Task.Run(() => Write(batch), cancellationToken);

    /// <summary>
    /// Asynchronously returns all live key-value pairs whose keys begin with
    /// <paramref name="prefix"/>, in sorted order.
    /// </summary>
    public async IAsyncEnumerable<(byte[] key, byte[] value)> ScanPrefixAsync(
        byte[] prefix,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var results = await Task.Run(() => ScanPrefix(prefix).ToList(), cancellationToken)
                                .ConfigureAwait(false);
        foreach (var entry in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return entry;
        }
    }

    /// <summary>
    /// Asynchronously streams all live key-value pairs in the inclusive range
    /// [<paramref name="from"/>, <paramref name="to"/>] in descending key order.
    /// Omit either bound for an open-ended scan; omit both for a full reverse scan.
    /// </summary>
    public async IAsyncEnumerable<(byte[] key, byte[] value)> ScanDescendingAsync(
        byte[]? from = null,
        byte[]? to = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var results = await Task.Run(() => ScanDescending(from, to).ToList(), cancellationToken)
                                .ConfigureAwait(false);
        foreach (var entry in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return entry;
        }
    }

    /// <summary>
    /// Asynchronously streams all live key-value pairs whose keys fall within the
    /// inclusive range [<paramref name="from"/>, <paramref name="to"/>], in sorted order.
    /// Omit either bound for an open-ended scan; omit both for a full scan.
    /// </summary>
    public async IAsyncEnumerable<(byte[] key, byte[] value)> ScanAsync(
        byte[]? from = null,
        byte[]? to = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var results = await Task.Run(() => Scan(from, to).ToList(), cancellationToken)
                                .ConfigureAwait(false);
        foreach (var entry in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return entry;
        }
    }

    /// <summary>
    /// Stops the background compaction and writer threads, flushes the active MemTable,
    /// closes the WAL, waits for in-flight readers to drain, then disposes all cached
    /// SSTable readers. Any compaction already in progress is allowed to finish first.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        // Stop compaction first — it may be mid-merge but will finish the current job
        // before seeing the cancellation.
        _compactionCts.Cancel();
        _compactionSignal.Writer.TryComplete();
        _compactionThread?.Join();
        _compactionCts.Dispose();

        // Drain whatever writes are still queued, then flush once more and stop the
        // writer thread. FlushForShutdown 失败不阻止后续资源释放（WAL/SST readers）。
        if (_writerThread is not null)
        {
            EnqueueWriteCore(FlushForShutdownSafe);
            _writeQueue.Writer.TryComplete();
            _writerThread.Join();
        }

        WaitForReadersToDrain();

        _wal?.Dispose();
        foreach (var reader in Volatile.Read(ref _view).Readers.Values)
        {
            try { reader.Dispose(); } catch { }
        }
    }

    private void FlushForShutdownSafe()
    {
        try { FlushForShutdown(); }
        catch (Exception ex) { _options.DiagnosticLog?.Invoke($"[PithosDB.Dispose] FlushForShutdown failed: {ex.Message}"); }
    }

}
