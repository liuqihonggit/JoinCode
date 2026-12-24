namespace Core.Bridge;

/// <summary>
/// 设备信任等级
/// </summary>
public enum DeviceTrustLevel {
    /// <summary>不受信任</summary>
    [EnumValue("none")]
    None = 0,

    /// <summary>基础信任（仅限只读操作）</summary>
    [EnumValue("basic")]
    Basic = 1,

    /// <summary>完全信任（读写操作）</summary>
    [EnumValue("full")]
    Full = 2,
}

/// <summary>
/// 受信任设备条目 - 记录已授权设备信息
/// </summary>
public sealed partial class TrustedDeviceEntry {
    /// <summary>设备唯一标识</summary>
    [JsonPropertyName("deviceId")]
    public required DeviceId DeviceId { get; init; }

    /// <summary>设备名称</summary>
    [JsonPropertyName("deviceName")]
    public required string DeviceName { get; init; }

    /// <summary>公钥指纹（SHA-256）</summary>
    [JsonPropertyName("publicKeyFingerprint")]
    public required string PublicKeyFingerprint { get; init; }

    /// <summary>信任等级</summary>
    [JsonPropertyName("trustLevel")]
    public DeviceTrustLevel TrustLevel { get; init; } = DeviceTrustLevel.Basic;

    /// <summary>信任授予时间（UTC）</summary>
    [JsonPropertyName("trustedAt")]
    public DateTimeOffset TrustedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>最后活跃时间（UTC）</summary>
    [JsonPropertyName("lastSeenAt")]
    public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>是否已撤销</summary>
    [JsonPropertyName("isRevoked")]
    public bool IsRevoked { get; set; }
}

/// <summary>
/// 受信任设备存储接口 - 设备信任管理抽象
/// </summary>
public interface ITrustedDeviceStore : JoinCode.Abstractions.State.IStore {
    /// <summary>添加受信任设备</summary>
    ValueTask<TrustedDeviceEntry> AddAsync(TrustedDeviceEntry entry, CancellationToken ct = default);

    /// <summary>移除受信任设备</summary>
    ValueTask<bool> RemoveAsync(DeviceId deviceId, CancellationToken ct = default);

    /// <summary>获取指定设备</summary>
    ValueTask<TrustedDeviceEntry?> GetAsync(DeviceId deviceId, CancellationToken ct = default);

    /// <summary>获取所有受信任设备 — 零拷贝值视图</summary>
    ValueTask<IEnumerable<TrustedDeviceEntry>> GetAllAsync(CancellationToken ct = default);

    /// <summary>检查设备是否受信任且未撤销</summary>
    ValueTask<bool> IsTrustedAsync(DeviceId deviceId, CancellationToken ct = default);

    /// <summary>撤销设备信任</summary>
    ValueTask<bool> RevokeAsync(DeviceId deviceId, CancellationToken ct = default);
}

/// <summary>
/// 受信任设备存储 - 基于 ConcurrentDictionary 的线程安全内存实现
/// </summary>
public sealed partial class TrustedDeviceStore : ServiceEntity, ITrustedDeviceStore {
    private ImmutableHamT<string, TrustedDeviceEntry> _devices = ImmutableHamT<string, TrustedDeviceEntry>.Empty.WithComparers(StringComparer.Ordinal);
    private readonly ILogger<TrustedDeviceStore>? _logger;

    /// <summary>
    /// 构造受信任设备存储
    /// </summary>
    /// <param name="logger">可选日志记录器</param>
    public TrustedDeviceStore(ILogger<TrustedDeviceStore>? logger = null) {
        _logger = logger;
    }

    /// <inheritdoc />
    public ValueTask<TrustedDeviceEntry> AddAsync(TrustedDeviceEntry entry, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(entry);

        if (entry.DeviceId.IsEmpty)
            throw new ArgumentException("[BRG002] DeviceId 不能为空", nameof(entry));

        var added = false;
        ImmutableInterlocked.Update(ref _devices, d => {
            if (d.ContainsKey(entry.DeviceId.Value)) return d;
            added = true;
            return d.Add(entry.DeviceId.Value, entry);
        });
        if (added) {
            _logger?.LogInformation("[TrustedDevice] 添加设备: {DeviceId} ({DeviceName}), 信任等级: {TrustLevel}",
                entry.DeviceId, entry.DeviceName, entry.TrustLevel);
            return new ValueTask<TrustedDeviceEntry>(entry);
        }

        throw new InvalidOperationException($"[BRG003] 设备已存在: {entry.DeviceId}");
    }

    /// <inheritdoc />
    public ValueTask<bool> RemoveAsync(DeviceId deviceId, CancellationToken ct = default) {
        if (deviceId.IsEmpty)
            throw new ArgumentException("[BRG002] DeviceId 不能为空", nameof(deviceId));

        var removed = false;
        ImmutableInterlocked.Update(ref _devices, d => {
            if (d.ContainsKey(deviceId.Value)) {
                removed = true;
                return d.Remove(deviceId.Value);
            }
            return d;
        });
        if (removed) {
            _logger?.LogInformation("[TrustedDevice] 移除设备: {DeviceId}", deviceId);
        } else {
            _logger?.LogWarning("[TrustedDevice] 设备不存在，无法移除: {DeviceId}", deviceId);
        }

        return new ValueTask<bool>(removed);
    }

    /// <inheritdoc />
    public ValueTask<TrustedDeviceEntry?> GetAsync(DeviceId deviceId, CancellationToken ct = default) {
        if (deviceId.IsEmpty)
            throw new ArgumentException("[BRG002] DeviceId 不能为空", nameof(deviceId));

        Volatile.Read(ref _devices).TryGetValue(deviceId.Value, out var entry);
        return new ValueTask<TrustedDeviceEntry?>(entry);
    }

    /// <inheritdoc />
    public ValueTask<IEnumerable<TrustedDeviceEntry>> GetAllAsync(CancellationToken ct = default) {
        return new ValueTask<IEnumerable<TrustedDeviceEntry>>(Volatile.Read(ref _devices).Values);
    }

    /// <inheritdoc />
    public ValueTask<bool> IsTrustedAsync(DeviceId deviceId, CancellationToken ct = default) {
        if (deviceId.IsEmpty)
            throw new ArgumentException("[BRG002] DeviceId 不能为空", nameof(deviceId));

        var isTrusted = Volatile.Read(ref _devices).TryGetValue(deviceId.Value, out var entry) &&
                        !entry.IsRevoked &&
                        entry.TrustLevel != DeviceTrustLevel.None;

        return new ValueTask<bool>(isTrusted);
    }

    /// <inheritdoc />
    public ValueTask<bool> RevokeAsync(DeviceId deviceId, CancellationToken ct = default) {
        if (deviceId.IsEmpty)
            throw new ArgumentException("[BRG002] DeviceId 不能为空", nameof(deviceId));

        if (!Volatile.Read(ref _devices).TryGetValue(deviceId.Value, out var entry)) {
            _logger?.LogWarning("[TrustedDevice] 设备不存在，无法撤销: {DeviceId}", deviceId);
            return new ValueTask<bool>(false);
        }

        if (entry.IsRevoked) {
            _logger?.LogWarning("[TrustedDevice] 设备已被撤销: {DeviceId}", deviceId);
            return new ValueTask<bool>(false);
        }

        entry.IsRevoked = true;
        _logger?.LogInformation("[TrustedDevice] 撤销设备信任: {DeviceId}", deviceId);
        return new ValueTask<bool>(true);
    }
}