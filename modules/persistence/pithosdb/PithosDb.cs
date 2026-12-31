





namespace PithosDB.Core;

/// <summary>
/// Embedded key-value store backed by an LSM-tree. Writes are buffered in a
/// <see cref="MemTable"/>, durably recorded in a <see cref="WriteAheadLog"/>,
/// and periodically flushed to immutable <see cref="SSTableWriter">SSTables</see>
/// on disk.
/// <para>
/// Concurrency model (lock-free):
/// <list type="bullet">
/// <item>All mutations are serialised by a single-writer mailbox
/// (<see cref="Channel{T}"/> → dedicated writer thread), which preserves WAL ordering,
/// compare-and-swap atomicity and transaction commit atomicity without holding a lock.</item>
/// <item>Readers capture the current immutable <c>DbView</c> (level listing + shared
/// readers + active MemTable) with one volatile read and never block; flush and
/// compaction publish a brand-new view instead of mutating the old one.</item>
/// <item>Flush swaps the active MemTable instead of clearing it, so readers that
/// captured the previous view keep seeing a complete dataset.</item>
/// <item>Retired SSTable readers and files are reclaimed only after every in-flight
/// reader has drained (active-reader epoch), so compaction never frees memory or files
/// still referenced by a read.</item>
/// </list>
/// </para>
/// </summary>
public sealed partial class PithosDb : IDisposable
{
    private readonly string _directory;
    private readonly PithosOptions _options;
    private readonly LeveledCompactor _compactor;
    private readonly IBlockCache? _blockCache;
    private readonly Manifest _manifest;

    /// <summary>
    /// Immutable state snapshot: level listing, one shared reader per SSTable, and the
    /// active MemTable. Never mutated after publication — writers build a new instance
    /// and publish it with <see cref="Volatile.Write{T}(ref T, T)"/>.
    /// </summary>
    private sealed class DbView
    {
        public List<List<string>> Levels { get; }
        public Dictionary<string, SSTableReader> Readers { get; }
        public MemTable ActiveMemTable { get; }

        public DbView(List<List<string>> levels, Dictionary<string, SSTableReader> readers, MemTable activeMemTable)
        {
            Levels = levels;
            Readers = readers;
            ActiveMemTable = activeMemTable;
        }

        public List<List<string>> CloneLevels() => Levels.Select(level => new List<string>(level)).ToList();

        public Dictionary<string, SSTableReader> CloneReaders() => new(Readers, StringComparer.Ordinal);
    }

    /// <summary>
    /// Read-epoch guard — readers increment the epoch before capturing the view and
    /// decrement it when the operation completes. The compactor waits for the epoch to
    /// drain before disposing retired readers or deleting source SSTables.
    /// </summary>
    private readonly struct ReadScope : IDisposable
    {
        private readonly PithosDb _db;
        public DbView View { get; }

        public ReadScope(PithosDb db)
        {
            _db = db;
            View = Volatile.Read(ref db._view);
        }

        public void Dispose() => Interlocked.Decrement(ref _db._activeReads);
    }

    private DbView _view;
    private int _activeReads;

    // Single-writer mailbox — every mutation and every view publication runs on the
    // writer thread, in FIFO order. This replaces the former ReaderWriterLockSlim.
    // style-allow: unbounded — 写邮箱由任意读线程投递,有界会阻塞读线程等待写线程导致锁反转
    private readonly Channel<Action> _writeQueue = Channel.CreateUnbounded<Action>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private Thread? _writerThread;

    // Background compaction wake signal — bounded channel (capacity 1, drop-write)
    // replaces the former SemaphoreSlim(0,1) + SemaphoreFullException probe.
    private readonly Channel<bool> _compactionSignal = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false,
        });
    private readonly CancellationTokenSource _compactionCts = new();
    private Thread? _compactionThread;

    private WriteAheadLog? _wal;
    private int _disposed;

    /// <summary>
    /// Opens or creates a database in <paramref name="directory"/>. Any unflushed
    /// WAL entries are replayed and existing SSTable files are recovered into the
    /// level structure before the instance is returned.
    /// </summary>
    /// <param name="directory">Path to the database directory. Created if it does not exist.</param>
    /// <param name="options">
    /// Tuning options. Pass <see langword="null"/> or omit to use <see cref="PithosOptions.Default"/>.
    /// </param>
    /// <remarks>
    /// 工厂方法（ADR 0129）：所有资源（blockCache/manifest/wal）在工厂内逐步创建，
    /// 任一失败时释放已分配资源；RecoverFromWal/RecoverSSTables/后台线程在对象构造后执行，
    /// 失败时 db.Dispose() 释放全部。构造函数仅做字段赋值，禁止半构造化。
    /// </remarks>
    public static PithosDb Open(string directory, PithosOptions? options = null)
    {
        options = options ?? PithosOptions.Default;
        options.Validate();

        if (!options.InMemory)
            Directory.CreateDirectory(directory);

        PithosDb? db = null;
        IBlockCache? blockCache = null;
        Manifest? manifest = null;
        WriteAheadLog? wal = null;
        try
        {
            blockCache = options.BlockCacheSizeBytes.IsZero
                ? null
                : options.BlockCacheKind == BlockCacheKind.S3Fifo
                    ? new S3FifoBlockCache(options.BlockCacheSizeBytes.Value)
                    : new LruBlockCache(options.BlockCacheSizeBytes.Value);
            manifest = new Manifest(directory);
            if (!options.InMemory)
                wal = WriteAheadLog.Open(Path.Combine(directory, "wal.log"), options.WalSyncMode, options.WalSyncIntervalMs);

            db = new PithosDb(directory, options, blockCache, manifest, wal);

            if (!options.InMemory)
            {
                db.RecoverFromWal();
                db.RecoverSSTables();
            }

            db.StartBackgroundThreads();

            // Trigger an initial check in case recovered levels already need compaction.
            if (!options.InMemory) db.SignalCompaction();

            return db;
        }
        catch
        {
            db?.Dispose();
            if (db is null)
            {
                wal?.Dispose();
                (blockCache as IDisposable)?.Dispose();
            }
            throw;
        }
    }

    /// <summary>
    /// 私有构造函数 — 仅字段赋值，不执行任何可能抛异常的 IO 或恢复逻辑（ADR 0129）。
    /// </summary>
    private PithosDb(string directory, PithosOptions options, IBlockCache? blockCache, Manifest manifest, WriteAheadLog? wal)
    {
        _directory = directory;
        _options = options;
        _blockCache = blockCache;
        _manifest = manifest;
        _wal = wal;
        _view = new DbView([], new Dictionary<string, SSTableReader>(StringComparer.Ordinal), new MemTable());
        _compactor = new LeveledCompactor(directory, options, this, blockCache);
    }

    /// <summary>
    /// 释放后访问守卫 — 所有公共增删改查方法入口调用，防止 Dispose 后操作已释放的 WAL/MemTable/SST readers。
    /// </summary>
    /// <exception cref="ObjectDisposedException">实例已 Dispose。</exception>
    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(PithosDb));
    }

    /// <summary>
    /// Current level listing (immutable by convention after publication). Used by the
    /// compactor to decide which level needs work.
    /// </summary>
    internal List<List<string>> CurrentLevels => Volatile.Read(ref _view).Levels;

    // ── Write mailbox ─────────────────────────────────────────────────────────

    private void ExecuteWrite(Action action)
    {
        ThrowIfDisposed();
        EnqueueWriteCore(action);
    }

    private T ExecuteWrite<T>(Func<T> action)
    {
        ThrowIfDisposed();
        return EnqueueWriteCore(action);
    }

    /// <summary>
    /// Enqueues a mutation on the writer thread and blocks until it completes — the
    /// public synchronous API keeps its blocking contract while all serialisation
    /// happens on the mailbox (no lock, no monitor).
    /// </summary>
    private void EnqueueWriteCore(Action action) =>
        EnqueueWriteCore(() => { action(); return true; });

    private T EnqueueWriteCore<T>(Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var enqueued = _writeQueue.Writer.TryWrite(() =>
        {
            try { completion.TrySetResult(action()); }
            catch (Exception ex) { completion.TrySetException(ex); }
        });

        if (!enqueued)
            throw new ObjectDisposedException(nameof(PithosDb));

        return completion.Task.GetAwaiter().GetResult();  // style-allow: sync-block — 同步存储 API 契约: PithosDb 对外同步事务与压缩入口
    }

    private void StartBackgroundThreads()
    {
        _writerThread = new Thread(WriterLoop) { IsBackground = true, Name = "PithosDB-Writer" };
        _writerThread.Start();

        if (_options.InMemory || _options.DisableCompaction) return;

        _compactionThread = new Thread(CompactionLoop) { IsBackground = true, Name = "PithosDB-Compaction" };
        _compactionThread.Start();
    }

    private void WriterLoop()
    {
        while (true)
        {
            bool hasWork;
            try { hasWork = _writeQueue.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult(); }  // style-allow: sync-block — 同步存储 API 契约: PithosDb 对外同步事务与压缩入口
            catch (ChannelClosedException) { return; }

            if (!hasWork) return;

            while (_writeQueue.Reader.TryRead(out var operation))
            {
                try { operation(); }
                catch { /* the operation reports failures through its completion source */ }
            }
        }
    }

    // ── Writes ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Inserts or updates <paramref name="key"/> with <paramref name="value"/>.
    /// The write is appended to the WAL before being applied to the MemTable.
}
