namespace JoinCode.CodeIndex.Analytics;

/// <summary>
/// 图持久化实现 — 将 InMemoryIndexStore 序列化到 IKvStore（LSM-Tree）
/// </summary>
public sealed class GraphPersistence : ServiceEntity, IIndexStore {
    private readonly InMemoryIndexStore _store;
    private readonly IKvStoreLeaseFactory _factory;
    private const int CurrentVersion = 1;
    private static readonly byte[] Magic = System.Text.Encoding.UTF8.GetBytes("CGIDX1");
    private static readonly byte[] KeyCodeIndex = System.Text.Encoding.UTF8.GetBytes("code-index");

    /// <summary>
    /// 构造 GraphPersistence
    /// </summary>
    public GraphPersistence(InMemoryIndexStore store, IKvStoreLeaseFactory factory) {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(factory);
        _store = store;
        _factory = factory;
    }

    /// <summary>索引类型标识。</summary>
    public IndexKind Kind => IndexKind.Symbol;

    /// <summary>当前符号数量。</summary>
    public int Count => _store.GetSnapshot().SymbolsByFqn.Count;

    /// <summary>是否已就绪（有符号即就绪）。</summary>
    public bool IsReady => Count > 0;

    /// <summary>
    /// 将索引存储序列化保存到 IKvStore（LSM-Tree，二进制格式）
    /// </summary>
    public async Task SaveAsync(string directory, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(directory);
        var snap = _store.GetSnapshot();
        var symbols = snap.SymbolsByFqn.Values.ToList();
        var callEdges = snap.CallEdges.ToList();
        var depEdges = snap.DepEdges.ToList();
        var projects = snap.Projects.Values.ToList();
        var projectRefs = snap.ProjectRefs.Values.SelectMany(v => v).ToList();
        var nugetRefs = snap.NuGetRefs.Values.SelectMany(v => v).ToList();
        var fileTracking = snap.FileTracking.Values.Select(e => new FileTrackingInfo {
            FilePath = e.FilePath,
            Hash = e.Hash,
            SymbolCount = e.SymbolCount,
            LastModified = e.LastModified,
        }).ToList();

        await using var ms = new MemoryStream(estimateCapacity(symbols.Count, callEdges.Count, depEdges.Count));
        await using var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8);
        bw.Write(Magic);
        bw.Write(CurrentVersion);
        WriteDateTimeOffset(bw, DateTimeOffset.UtcNow);
        WriteSymbols(bw, symbols, ct);
        WriteCallEdges(bw, callEdges, ct);
        WriteDependencyEdges(bw, depEdges, ct);
        WriteProjects(bw, projects, ct);
        WriteProjectRefs(bw, projectRefs, ct);
        WriteNuGetRefs(bw, nugetRefs, ct);
        WriteFileTracking(bw, fileTracking, ct);
        bw.Flush();
        using var lease = await _factory.AcquireAsync().ConfigureAwait(false);
        await lease.PutAsync(KeyCodeIndex, ms.ToArray(), ct).ConfigureAwait(false);
    }

    private static void WriteSymbols(BinaryWriter bw, List<SymbolInfo> symbols, CancellationToken ct) {
        bw.Write(symbols.Count);
        foreach (var s in symbols) {
            ct.ThrowIfCancellationRequested();
            bw.Write(s.Name);
            bw.Write(s.FullyQualifiedName);
            bw.Write((byte)s.Kind);
            bw.Write(s.FilePath);
            bw.Write(s.StartLine);
            bw.Write(s.EndLine);
            bw.Write(s.StartColumn);
            bw.Write(s.EndColumn);
            WriteNullableString(bw, s.ParentSymbol);
            WriteNullableString(bw, s.Namespace);
            WriteNullableString(bw, s.Accessibility);
        }
    }

    private static void WriteCallEdges(BinaryWriter bw, List<CallEdge> callEdges, CancellationToken ct) {
        bw.Write(callEdges.Count);
        foreach (var e in callEdges) {
            ct.ThrowIfCancellationRequested();
            bw.Write(e.CallerSymbol);
            bw.Write(e.CalleeSymbol);
            bw.Write(e.CallSiteFilePath);
            bw.Write(e.CallSiteLine);
            bw.Write((byte)e.CallKind);
        }
    }

    private static void WriteDependencyEdges(BinaryWriter bw, List<DependencyEdge> depEdges, CancellationToken ct) {
        bw.Write(depEdges.Count);
        foreach (var e in depEdges) {
            ct.ThrowIfCancellationRequested();
            bw.Write(e.SourceSymbol);
            bw.Write(e.TargetSymbol);
            bw.Write((byte)e.DependencyKind);
            WriteNullableString(bw, e.SourceFilePath);
        }
    }

    private static void WriteProjects(BinaryWriter bw, List<ProjectInfo> projects, CancellationToken ct) {
        bw.Write(projects.Count);
        foreach (var p in projects) {
            ct.ThrowIfCancellationRequested();
            bw.Write(p.Name);
            bw.Write(p.FilePath);
            WriteNullableString(bw, p.TargetFramework);
            WriteNullableString(bw, p.OutputType);
            WriteNullableString(bw, p.ProjectGuid);
        }
    }

    private static void WriteProjectRefs(BinaryWriter bw, List<ProjectReferenceEdge> projectRefs, CancellationToken ct) {
        bw.Write(projectRefs.Count);
        foreach (var r in projectRefs) {
            ct.ThrowIfCancellationRequested();
            bw.Write(r.SourceProjectPath);
            bw.Write(r.TargetProjectPath);
        }
    }

    private static void WriteNuGetRefs(BinaryWriter bw, List<NuGetPackageReference> nugetRefs, CancellationToken ct) {
        bw.Write(nugetRefs.Count);
        foreach (var r in nugetRefs) {
            ct.ThrowIfCancellationRequested();
            bw.Write(r.ProjectPath);
            bw.Write(r.PackageName);
            WriteNullableString(bw, r.Version);
        }
    }

    private static void WriteFileTracking(BinaryWriter bw, List<FileTrackingInfo> fileTracking, CancellationToken ct) {
        bw.Write(fileTracking.Count);
        foreach (var ft in fileTracking) {
            ct.ThrowIfCancellationRequested();
            bw.Write(ft.FilePath);
            bw.Write(ft.Hash);
            bw.Write(ft.SymbolCount);
            WriteDateTimeOffset(bw, ft.LastModified);
        }
    }

    /// <summary>
    /// 从 IKvStore 加载并重建索引存储
    /// </summary>
    public async Task<bool> LoadAsync(string directory, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(directory);
        using var lease = await _factory.AcquireAsync().ConfigureAwait(false);
        var bytes = await lease.GetAsync(KeyCodeIndex, ct).ConfigureAwait(false);
        if (bytes is null) return false;
        await using var ms = new MemoryStream(bytes, writable: false);
        using var br = new BinaryReader(ms, System.Text.Encoding.UTF8);
        var magic = br.ReadBytes(Magic.Length);
        if (!magic.SequenceEqual(Magic)) return false;
        var version = br.ReadInt32();
        if (version != CurrentVersion) return false;
        var data = new GraphPersistenceData {
            Version = version,
            SavedAt = ReadDateTimeOffset(br),
            Symbols = ReadSymbols(br),
            CallEdges = ReadCallEdges(br),
            DependencyEdges = ReadDependencyEdges(br),
            Projects = ReadProjects(br),
            ProjectReferences = ReadProjectReferences(br),
            NuGetReferences = ReadNuGetReferences(br),
            FileTracking = ReadFileTracking(br),
        };
        _store.Update(_ => IndexSnapshot.Load(data));
        return true;
    }

    private static List<SymbolInfo> ReadSymbols(BinaryReader br) {
        var count = br.ReadInt32();
        var list = new List<SymbolInfo>(count);
        for (var i = 0; i < count; i++) {
            list.Add(new SymbolInfo {
                Name = br.ReadString(), FullyQualifiedName = br.ReadString(), Kind = (SymbolKind)br.ReadByte(),
                FilePath = br.ReadString(), StartLine = br.ReadInt32(), EndLine = br.ReadInt32(),
                StartColumn = br.ReadInt32(), EndColumn = br.ReadInt32(), ParentSymbol = ReadNullableString(br),
                Namespace = ReadNullableString(br), Accessibility = ReadNullableString(br),
            });
        }
        return list;
    }

    private static List<CallEdge> ReadCallEdges(BinaryReader br) {
        var count = br.ReadInt32();
        var list = new List<CallEdge>(count);
        for (var i = 0; i < count; i++) {
            list.Add(new CallEdge {
                CallerSymbol = br.ReadString(), CalleeSymbol = br.ReadString(), CallSiteFilePath = br.ReadString(),
                CallSiteLine = br.ReadInt32(), CallKind = (CallKind)br.ReadByte(),
            });
        }
        return list;
    }

    private static List<DependencyEdge> ReadDependencyEdges(BinaryReader br) {
        var count = br.ReadInt32();
        var list = new List<DependencyEdge>(count);
        for (var i = 0; i < count; i++) {
            list.Add(new DependencyEdge {
                SourceSymbol = br.ReadString(), TargetSymbol = br.ReadString(),
                DependencyKind = (DependencyKind)br.ReadByte(), SourceFilePath = ReadNullableString(br),
            });
        }
        return list;
    }

    private static List<ProjectInfo> ReadProjects(BinaryReader br) {
        var count = br.ReadInt32();
        var list = new List<ProjectInfo>(count);
        for (var i = 0; i < count; i++) {
            list.Add(new ProjectInfo {
                Name = br.ReadString(), FilePath = br.ReadString(), TargetFramework = ReadNullableString(br),
                OutputType = ReadNullableString(br), ProjectGuid = ReadNullableString(br),
            });
        }
        return list;
    }

    private static List<ProjectReferenceEdge> ReadProjectReferences(BinaryReader br) {
        var count = br.ReadInt32();
        var list = new List<ProjectReferenceEdge>(count);
        for (var i = 0; i < count; i++) {
            list.Add(new ProjectReferenceEdge { SourceProjectPath = br.ReadString(), TargetProjectPath = br.ReadString() });
        }
        return list;
    }

    private static List<NuGetPackageReference> ReadNuGetReferences(BinaryReader br) {
        var count = br.ReadInt32();
        var list = new List<NuGetPackageReference>(count);
        for (var i = 0; i < count; i++) {
            list.Add(new NuGetPackageReference { ProjectPath = br.ReadString(), PackageName = br.ReadString(), Version = ReadNullableString(br) });
        }
        return list;
    }

    private static List<FileTrackingInfo> ReadFileTracking(BinaryReader br) {
        var count = br.ReadInt32();
        var list = new List<FileTrackingInfo>(count);
        for (var i = 0; i < count; i++) {
            list.Add(new FileTrackingInfo { FilePath = br.ReadString(), Hash = br.ReadString(), SymbolCount = br.ReadInt32(), LastModified = ReadDateTimeOffset(br) });
        }
        return list;
    }

    /// <summary>
    /// 检查指定目录是否存在持久化索引文件
    /// </summary>
    public async Task<bool> ExistsAsync(string directory, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(directory);
        using var lease = await _factory.AcquireAsync().ConfigureAwait(false);
        var bytes = await lease.GetAsync(KeyCodeIndex, ct).ConfigureAwait(false);
        return bytes is not null;
    }

    private static void WriteNullableString(BinaryWriter bw, string? s) {
        if (s is null) {
            bw.Write((byte)0);
        } else {
            bw.Write((byte)1);
            bw.Write(s);
        }
    }

    private static string? ReadNullableString(BinaryReader br) {
        return br.ReadByte() == 0 ? null : br.ReadString();
    }

    private static void WriteDateTimeOffset(BinaryWriter bw, DateTimeOffset dto) {
        bw.Write(dto.UtcTicks);
        bw.Write((short)dto.Offset.TotalMinutes);
    }

    private static DateTimeOffset ReadDateTimeOffset(BinaryReader br) {
        var ticks = br.ReadInt64();
        var offsetMinutes = br.ReadInt16();
        return new DateTimeOffset(ticks, TimeSpan.FromMinutes(offsetMinutes));
    }

    private static int estimateCapacity(int symbols, int callEdges, int depEdges) {
        return 16 + symbols * 120 + callEdges * 80 + depEdges * 60;
    }
}
