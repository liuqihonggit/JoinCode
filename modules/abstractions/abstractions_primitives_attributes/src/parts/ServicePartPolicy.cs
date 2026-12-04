namespace JoinCode.Abstractions.Parts;

/// <summary>
/// 服务零件策略 — YAML 服务清单的**唯一**消费点。
/// <para>
/// ADR 0178 D5：服务零件由 services/*.yaml 清单声明（ADR 0180），默认全开，YAML 只写例外。
/// 生成器把每条注册包成 <c>if (ServicePartPolicy.IsEnabled(partId))</c> + 生命周期分支，
/// 于是「禁用、覆盖生命周期」不需要改一行 C#；未加载时全部为 true —— 测试宿主与旧入口零改动。
/// </para>
/// <para>
/// 为什么状态是静态的：注册发生在 <c>IServiceCollection</c> 构建期，生成代码散布在 30+ 程序集，
/// 逐个透传一个策略实例会把签名污染到每一处 <c>Add*AutoRegisteredServices</c>。
/// 静态单例 + 「未加载=全开」的默认值把风险收在最小面。
/// </para>
/// <para>
/// 并发模型：四张映射打包成一个不可变快照，加载时用 CAS 整体替换（JCC4008 零锁红线）。
/// 读方只会看到某一代完整的快照，不会出现「Entries 已更新、Disabled 还是旧的」撕裂状态。
/// </para>
/// </summary>
public static class ServicePartPolicy {
    private sealed record Snapshot(
        FrozenDictionary<string, ServicePartEntry> Entries,
        FrozenSet<string> Disabled,
        FrozenDictionary<string, global::JoinCode.Abstractions.Attributes.ServiceLifetime> Lifetimes,
        bool DefaultEnabled,
        bool Loaded) {
        internal static readonly Snapshot Empty = new(
            FrozenDictionary<string, ServicePartEntry>.Empty,
            FrozenSet<string>.Empty,
            FrozenDictionary<string, global::JoinCode.Abstractions.Attributes.ServiceLifetime>.Empty,
            DefaultEnabled: true,
            Loaded: false);
    }

    private static Snapshot _snapshot = Snapshot.Empty;

    /// <summary>是否已加载清单（未加载时 <see cref="IsEnabled"/> 恒 <see langword="true"/>）。</summary>
    public static bool IsLoaded => Volatile.Read(ref _snapshot).Loaded;

    /// <summary>已加载条目的数量（含 enabled=true 的显式声明）。</summary>
    public static int LoadedCount => Volatile.Read(ref _snapshot).Entries.Count;

    /// <summary>被禁用条目的数量。</summary>
    public static int DisabledCount => Volatile.Read(ref _snapshot).Disabled.Count;

    /// <summary>生命周期覆盖数量。</summary>
    public static int LifetimeOverrideCount => Volatile.Read(ref _snapshot).Lifetimes.Count;

    /// <summary>加载一份服务零件清单（可多次调用；后加载者覆盖同 ID 条目）。</summary>
    /// <param name="document">清单文档。</param>
    /// <exception cref="InvalidOperationException">
    /// schema 非法、同文档内同一 ID 出现且配置不一致、生命周期取值非法、显式禁用却没有 <c>reason</c>。
    /// 消息带 <see cref="PartDiagTags.Compose"/> 前缀与来源文件名 —— 启动期 fail-closed，绝不静默吞掉。
    /// </exception>
    public static void Load(ServicePartDocument document) {
        if (document is null) throw new ArgumentNullException(nameof(document));
        LoadMany([document]);
    }

    /// <summary>
    /// 一次加载多份清单 —— 语义与逐份调用 <see cref="Load"/> 一致（后者覆盖前者），但只重建一次快照。
    /// <para>
    /// 为什么需要这个方法：<see cref="Merge"/> 每次都要把「之前的全部条目」复制进新字典再冻结，
    /// 逐份加载 N 个文件就是 N 次全量重建（O(N²)）。装配期一次读 43 份清单，实测 30ms 里有 27ms
    /// 花在重复冻结上；合并成一批只需一次。
    /// </para>
    /// </summary>
    /// <param name="documents">清单文档序列（按覆盖优先级排列，后者胜出）。</param>
    /// <exception cref="InvalidOperationException">任一文档非法时的校验失败（与 <see cref="Load"/> 同）。</exception>
    public static void LoadMany(IReadOnlyList<ServicePartDocument> documents) {
        ArgumentNullException.ThrowIfNull(documents);

        var parsed = new List<(ServicePartEntry Entry, global::JoinCode.Abstractions.Attributes.ServiceLifetime? Lifetime)>();
        bool? defaultEnabled = null;

        foreach (var document in documents) {
            if (document is null) throw new ArgumentNullException(nameof(documents));

            var seen = new Dictionary<string, ServicePartEntry>(StringComparer.Ordinal);
            foreach (var entry in document.Parts) {
                if (string.IsNullOrWhiteSpace(entry.Id)) {
                    throw new InvalidOperationException(
                        $"{PartDiagTags.Compose} 服务零件配置缺少 id（{document.Source}）。形如 `- id: service/IFileSystem`。");
                }

                // 同 id 多实现是合法声明（ADR 0180 §2.2）：一个零件 ID 对应多个实现条目。
                // 只有配置不一致才报错 —— 那时生效值取决于行序，属于真冲突。
                if (seen.TryGetValue(entry.Id, out var previous)) {
                    if (!SameConfig(previous, entry)) {
                        throw new InvalidOperationException(
                            $"{PartDiagTags.Compose} 服务零件 '{entry.Id}' 在同一份配置里出现多次且配置不同（{document.Source}）。" +
                            "同 id 多实现允许重复条目，但 enabled / lifetime / reason 必须一致，否则生效值取决于行序。");
                    }
                    continue;
                }
                seen[entry.Id] = entry;

                if (!IsKnownPartIdShape(entry.Id)) {
                    throw new InvalidOperationException(
                        $"{PartDiagTags.Compose} 服务零件 ID '{entry.Id}' 不合法（{document.Source}）：" +
                        "必须是 `service/{接口短名}`（服务零件）或 `consumer:node`（节点零件）。");
                }

                if (entry.Enabled == false && string.IsNullOrWhiteSpace(entry.Reason)) {
                    throw new InvalidOperationException(
                        $"{PartDiagTags.Compose} 服务零件 '{entry.Id}' 被禁用但没有写 reason（{document.Source}）。" +
                        "禁用一个服务等于删掉一块功能，必须交代原因，否则与「忘了注册」无法区分。");
                }

                // 批内不按 seen 去重：后一份文档的同 id 条目要覆盖前一份，所以这里照收，
                // 覆盖语义交给 Merge 的顺序写入。
                parsed.Add((entry, ParseLifetime(entry.Id, entry.Lifetime, document.Source)));
            }

            // 「最后一份声明了 default 的文档」胜出 —— 与逐份 Load 的先后覆盖语义一致。
            if (document.DefaultEnabled is { } value) defaultEnabled = value;
        }

        // 即使一份条目都没有也要落一次快照：Loaded 标志与 default 声明本身是有效载荷
        // （逐份 Load 时代，空清单同样会把 Loaded 置 true）。
        if (documents.Count == 0) return;

        // CAS 更新：把四张映射整体换成新一代不可变快照，读方永远拿到自洽组合。
        while (true) {
            var current = Volatile.Read(ref _snapshot);
            var next = Merge(current, parsed, defaultEnabled);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _snapshot, next, current), current)) return;
        }
    }

    /// <summary>同 id 的多条声明是否配置一致（两侧都为 <see langword="null"/> 视为一致）。</summary>
    private static bool SameConfig(ServicePartEntry left, ServicePartEntry right) =>
        left.Enabled == right.Enabled
        && string.Equals(NormalizeLifetime(left.Lifetime), NormalizeLifetime(right.Lifetime), StringComparison.Ordinal)
        && string.Equals(left.Reason, right.Reason, StringComparison.Ordinal);

    /// <summary>生命周期文本归一：空白视为未写，其余按小写比较。</summary>
    private static string? NormalizeLifetime(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

    /// <summary>某个服务零件是否启用（未加载 / 未列出 → <see langword="true"/>）。</summary>
    /// <param name="partId">零件 ID，形如 <c>service/IFileSystem</c>。</param>
    /// <returns>启用返回 <see langword="true"/>。</returns>
    public static bool IsEnabled(string partId) {
        if (string.IsNullOrEmpty(partId)) return true;
        var snapshot = Volatile.Read(ref _snapshot);
        if (!snapshot.Loaded) return true;
        if (snapshot.Entries.TryGetValue(partId, out var entry) && entry.Enabled is { } flag) return flag;
        return snapshot.DefaultEnabled;
    }

    /// <summary>是否被显式禁用（与 <see cref="IsEnabled"/> 分开，便于给出「为什么没有它」的错误）。</summary>
    /// <param name="partId">零件 ID。</param>
    /// <returns>显式禁用返回 <see langword="true"/>。</returns>
    public static bool IsExplicitlyDisabled(string partId) {
        if (string.IsNullOrEmpty(partId)) return false;
        var snapshot = Volatile.Read(ref _snapshot);
        return snapshot.Loaded && snapshot.Disabled.Contains(partId);
    }

    /// <summary>生命周期覆盖（<see langword="null"/> 表示沿用 <c>清单声明</c> 声明）。</summary>
    /// <param name="partId">零件 ID。</param>
    /// <returns>覆盖值或 <see langword="null"/>。</returns>
    public static global::JoinCode.Abstractions.Attributes.ServiceLifetime? LifetimeOverride(string partId) {
        if (string.IsNullOrEmpty(partId)) return null;
        var snapshot = Volatile.Read(ref _snapshot);
        return snapshot.Loaded && snapshot.Lifetimes.TryGetValue(partId, out var lifetime) ? lifetime : null;
    }

    /// <summary>取出某条配置的禁用原因（供启动失败消息与诊断使用）。</summary>
    /// <param name="partId">零件 ID。</param>
    /// <returns>原因或 <see langword="null"/>。</returns>
    public static string? ReasonOf(string partId) {
        if (string.IsNullOrEmpty(partId)) return null;
        var snapshot = Volatile.Read(ref _snapshot);
        return snapshot.Loaded && snapshot.Entries.TryGetValue(partId, out var entry) ? entry.Reason : null;
    }

    /// <summary>重置策略（仅测试与大版本切换使用；生产启动路径不调用）。</summary>
    public static void Reset() => Volatile.Write(ref _snapshot, Snapshot.Empty);

    private static Snapshot Merge(
        Snapshot current,
        List<(ServicePartEntry Entry, global::JoinCode.Abstractions.Attributes.ServiceLifetime? Lifetime)> parsed,
        bool? defaultEnabled) {
        var entries = new Dictionary<string, ServicePartEntry>(current.Entries, StringComparer.Ordinal);
        var disabled = new HashSet<string>(current.Disabled, StringComparer.Ordinal);
        var lifetimes = new Dictionary<string, global::JoinCode.Abstractions.Attributes.ServiceLifetime>(current.Lifetimes, StringComparer.Ordinal);

        foreach (var (entry, lifetime) in parsed) {
            entries[entry.Id] = entry;
            if (entry.Enabled == false) disabled.Add(entry.Id);
            else disabled.Remove(entry.Id);

            if (lifetime is { } value) lifetimes[entry.Id] = value;
            else lifetimes.Remove(entry.Id);
        }

        return new Snapshot(
            entries.ToFrozenDictionary(StringComparer.Ordinal),
            disabled.ToFrozenSet(StringComparer.Ordinal),
            lifetimes.ToFrozenDictionary(StringComparer.Ordinal),
            defaultEnabled ?? current.DefaultEnabled,
            Loaded: true);
    }

    private static bool IsKnownPartIdShape(string id) {
        if (id.StartsWith("service/", StringComparison.Ordinal)) return id.Length > "service/".Length;
        var separator = id.IndexOf(':');
        return separator > 0 && separator < id.Length - 1;
    }

    private static global::JoinCode.Abstractions.Attributes.ServiceLifetime? ParseLifetime(string id, string? lifetime, string source) {
        if (string.IsNullOrWhiteSpace(lifetime)) return null;
        return lifetime.Trim().ToLowerInvariant() switch {
            "singleton" => global::JoinCode.Abstractions.Attributes.ServiceLifetime.Singleton,
            "scoped" => global::JoinCode.Abstractions.Attributes.ServiceLifetime.Scoped,
            "transient" => global::JoinCode.Abstractions.Attributes.ServiceLifetime.Transient,
            _ => throw new InvalidOperationException(
                $"{PartDiagTags.Compose} 服务零件 '{id}' 的 lifetime='{lifetime}' 非法（{source}）。" +
                "合法值: singleton | scoped | transient。")
        };
    }
}
