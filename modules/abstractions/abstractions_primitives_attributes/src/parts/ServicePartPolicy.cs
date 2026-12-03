namespace JoinCode.Abstractions.Parts;

/// <summary>
/// 服务零件策略 — YAML 服务清单的**唯一**消费点。
/// <para>
/// ADR 0178 D5：服务零件（965 处 <c>[Register]</c>）默认全开，YAML 只写例外。
/// 生成器把每条注册包成 <c>if (ServicePartPolicy.IsEnabled(partId))</c> + 生命周期分支，
/// 于是「禁用、覆盖生命周期」不需要改一行 C#；未加载时全部为 true —— 测试宿主与旧入口零改动。
/// </para>
/// <para>
/// 为什么状态是静态的：注册发生在 <c>IServiceCollection</c> 构建期，生成代码散布在 30+ 程序集，
/// 逐个透传一个策略实例会把签名污染到每一处 <c>Add*AutoRegisteredServices</c>。
/// 静态单例 + 「未加载=全开」的默认值把风险收在最小面。
/// </para>
/// </summary>
public static class ServicePartPolicy {
    private static readonly object Gate = new();
    private static readonly Dictionary<string, ServicePartEntry> Entries = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Disabled = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, global::JoinCode.Abstractions.Attributes.ServiceLifetime> Lifetimes = new(StringComparer.Ordinal);
    private static bool _defaultEnabled = true;
    private static int _overrideCount;

    /// <summary>是否已加载清单（未加载时 <see cref="IsEnabled"/> 恒 <see langword="true"/>）。</summary>
    public static bool IsLoaded { get; private set; }

    /// <summary>已加载条目的数量（含 enabled=true 的显式声明）。</summary>
    public static int LoadedCount { get; private set; }

    /// <summary>被禁用条目的数量。</summary>
    public static int DisabledCount => Disabled.Count;

    /// <summary>生命周期覆盖数量。</summary>
    public static int LifetimeOverrideCount => _overrideCount;

    /// <summary>加载一份服务零件清单（可多次调用；后加载者覆盖同 ID 条目）。</summary>
    /// <param name="document">清单文档。</param>
    /// <exception cref="InvalidOperationException">
    /// schema 非法、同文档内 ID 重复、生命周期取值非法、显式禁用却没有 <c>reason</c>。
    /// 消息带 <see cref="PartDiagTags.Compose"/> 前缀与来源文件名 —— 启动期 fail-closed，绝不静默吞掉。
    /// </exception>
    public static void Load(ServicePartDocument document) {
        if (document is null) throw new ArgumentNullException(nameof(document));

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var parsed = new List<(ServicePartEntry Entry, global::JoinCode.Abstractions.Attributes.ServiceLifetime? Lifetime)>(document.Parts.Count);
        foreach (var entry in document.Parts) {
            if (string.IsNullOrWhiteSpace(entry.Id)) {
                throw new InvalidOperationException(
                    $"{PartDiagTags.Compose} 服务零件配置缺少 id（{document.Source}）。形如 `- id: service/IFileSystem`。");
            }

            if (!seen.Add(entry.Id)) {
                throw new InvalidOperationException(
                    $"{PartDiagTags.Compose} 服务零件 '{entry.Id}' 在同一份配置里出现两次（{document.Source}）。" +
                    "同一零件只能有一条配置，否则生效值取决于行序。");
            }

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

            parsed.Add((entry, ParseLifetime(entry.Id, entry.Lifetime, document.Source)));
        }

        lock (Gate) {
            if (document.DefaultEnabled is { } flag) _defaultEnabled = flag;
            foreach (var (entry, lifetime) in parsed) {
                Entries[entry.Id] = entry;
                if (entry.Enabled == false) Disabled.Add(entry.Id);
                else Disabled.Remove(entry.Id);

                if (lifetime is { } value) {
                    if (!Lifetimes.ContainsKey(entry.Id)) _overrideCount++;
                    Lifetimes[entry.Id] = value;
                } else if (Lifetimes.Remove(entry.Id)) {
                    _overrideCount--;
                }
            }

            LoadedCount = Entries.Count;
            IsLoaded = true;
        }
    }

    /// <summary>某个服务零件是否启用（未加载 / 未列出 → <see langword="true"/>）。</summary>
    /// <param name="partId">零件 ID，形如 <c>service/IFileSystem</c>。</param>
    /// <returns>启用返回 <see langword="true"/>。</returns>
    public static bool IsEnabled(string partId) {
        if (!IsLoaded || string.IsNullOrEmpty(partId)) return true;
        lock (Gate) {
            if (Entries.TryGetValue(partId, out var entry) && entry.Enabled is { } flag) return flag;
            return _defaultEnabled;
        }
    }

    /// <summary>是否被显式禁用（与 <see cref="IsEnabled"/> 分开，便于给出「为什么没有它」的错误）。</summary>
    /// <param name="partId">零件 ID。</param>
    /// <returns>显式禁用返回 <see langword="true"/>。</returns>
    public static bool IsExplicitlyDisabled(string partId) {
        if (!IsLoaded || string.IsNullOrEmpty(partId)) return false;
        lock (Gate) return Disabled.Contains(partId);
    }

    /// <summary>生命周期覆盖（<see langword="null"/> 表示沿用 <c>[Register]</c> 声明）。</summary>
    /// <param name="partId">零件 ID。</param>
    /// <returns>覆盖值或 <see langword="null"/>。</returns>
    public static global::JoinCode.Abstractions.Attributes.ServiceLifetime? LifetimeOverride(string partId) {
        if (!IsLoaded || string.IsNullOrEmpty(partId)) return null;
        lock (Gate) return Lifetimes.TryGetValue(partId, out var lifetime) ? lifetime : null;
    }

    /// <summary>取出某条配置的禁用原因（供启动失败消息与诊断使用）。</summary>
    /// <param name="partId">零件 ID。</param>
    /// <returns>原因或 <see langword="null"/>。</returns>
    public static string? ReasonOf(string partId) {
        if (!IsLoaded || string.IsNullOrEmpty(partId)) return null;
        lock (Gate) return Entries.TryGetValue(partId, out var entry) ? entry.Reason : null;
    }

    /// <summary>列出「被实际注册过但没有任何 YAML 分类」的零件 —— 未分类数只减不增的度量口径。</summary>
    /// <param name="allPartIds">待比对的全部零件 ID。</param>
    /// <returns>未分类的 ID 列表（排序后）。</returns>
    public static IReadOnlyList<string> Unclassified(IEnumerable<string> allPartIds) {
        ArgumentNullException.ThrowIfNull(allPartIds);
        var result = new List<string>();
        lock (Gate) {
            foreach (var id in allPartIds) {
                if (!Entries.ContainsKey(id)) result.Add(id);
            }
        }
        result.Sort(StringComparer.Ordinal);
        return result;
    }

    /// <summary>重置策略（仅测试与大版本切换使用；生产启动路径不调用）。</summary>
    public static void Reset() {
        lock (Gate) {
            Entries.Clear();
            Disabled.Clear();
            Lifetimes.Clear();
            _defaultEnabled = true;
            _overrideCount = 0;
            LoadedCount = 0;
            IsLoaded = false;
        }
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
