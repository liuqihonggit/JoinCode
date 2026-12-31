namespace Core.Bridge;

/// <summary>
/// 工作密钥生命周期状态 — 归纳 IsRevoked/IsRotated 两个 bool 的隐式约束
/// <para>Active: 可用; Revoked: 已撤销; Rotated: 已轮换(被新密钥替代); Expired: 已过期</para>
/// </summary>
public enum SecretLifecycle {
    /// <summary>活跃 — 未撤销未轮换</summary>
    [EnumValue("active")] Active,
    /// <summary>已撤销 — 不可轮换不可验证</summary>
    [EnumValue("revoked")] Revoked,
    /// <summary>已轮换 — 被新密钥替代</summary>
    [EnumValue("rotated")] Rotated,
    /// <summary>已过期 — 超过 ExpiresAt</summary>
    [EnumValue("expired")] Expired,
}

/// <summary>
/// 工作密钥条目 - 记录加密的 API 密钥或工作秘密
/// </summary>
public sealed partial class WorkSecretEntry {
    /// <summary>密钥唯一标识</summary>
    [JsonPropertyName("secretId")]
    public required SecretId SecretId { get; init; }

    /// <summary>密钥名称（可读标识）</summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>加密后的密钥值（Base64 编码的 AES-GCM 密文）</summary>
    [JsonPropertyName("encryptedValue")]
    public required string EncryptedValue { get; init; }

    /// <summary>创建时间（UTC）</summary>
    [JsonPropertyName("createdAt")]
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>过期时间（UTC），null 表示永不过期</summary>
    [JsonPropertyName("expiresAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>是否已撤销</summary>
    [JsonPropertyName("isRevoked")]
    public bool IsRevoked { get; set; }

    /// <summary>是否已轮换（被新密钥替代）</summary>
    [JsonPropertyName("isRotated")]
    public bool IsRotated { get; set; }

    /// <summary>轮换后的新密钥 ID</summary>
    [JsonPropertyName("rotatedToSecretId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SecretId? RotatedToSecretId { get; set; }

    /// <summary>
    /// 生命周期状态 — 归纳 IsRevoked/IsRotated 的计算属性
    /// <para>优先级: Revoked > Rotated > Active（撤销比轮换更"终态"）</para>
    /// </summary>
    [JsonIgnore]
    public SecretLifecycle Lifecycle => IsRevoked ? SecretLifecycle.Revoked
        : IsRotated ? SecretLifecycle.Rotated
        : SecretLifecycle.Active;
}

/// <summary>
/// 工作密钥存储接口 - 密钥管理抽象
/// </summary>
public interface IWorkSecretStore : JoinCode.Abstractions.State.IStore {
    /// <summary>创建新的工作密钥</summary>
    ValueTask<WorkSecretEntry> CreateAsync(string name, string plainValue, DateTimeOffset? expiresAt = null, CancellationToken ct = default);

    /// <summary>获取指定密钥条目</summary>
    ValueTask<WorkSecretEntry?> GetAsync(SecretId secretId, CancellationToken ct = default);

    /// <summary>轮换密钥 - 生成新密钥并标记旧密钥为已轮换</summary>
    ValueTask<WorkSecretEntry> RotateAsync(SecretId secretId, string newPlainValue, DateTimeOffset? expiresAt = null, CancellationToken ct = default);

    /// <summary>撤销密钥</summary>
    ValueTask<bool> RevokeAsync(SecretId secretId, CancellationToken ct = default);

    /// <summary>验证密钥 - 检查未过期、未撤销且值匹配</summary>
    ValueTask<bool> ValidateAsync(SecretId secretId, string plainValue, CancellationToken ct = default);
}

/// <summary>
/// 工作密钥存储 - 基于 ConcurrentDictionary 的线程安全内存实现
/// 使用 AES-GCM 加密密钥值，兼容 NativeAOT
/// </summary>
public sealed partial class WorkSecretStore : ServiceEntity, IWorkSecretStore, IDisposable {
    private ImmutableHamT<string, WorkSecretEntry> _secrets = ImmutableHamT<string, WorkSecretEntry>.Empty.WithComparers(StringComparer.Ordinal);
    private readonly ILogger<WorkSecretStore>? _logger;
    private readonly IClockService _clock;
    private readonly byte[] _encryptionKey;
    private bool _disposed;

    // AES-GCM 常量
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private const int KeySizeBytes = 32; // AES-256

    /// <summary>
    /// 构造工作密钥存储 — 从配置加载加密密钥或生成随机密钥
    /// </summary>
    /// <param name="config">桥接配置 — null 表示使用随机加密密钥</param>
    /// <param name="logger">日志器 — null 表示不记录日志</param>
    /// <param name="clock">时钟服务 — null 使用系统时钟</param>
    public WorkSecretStore(BridgeConfig? config = null, ILogger<WorkSecretStore>? logger = null, IClockService? clock = null) {
        var configuredKey = config?.EncryptionKeyBase64 ?? SecretString.Empty;
        var keyBytes = configuredKey.IsEmpty
            ? RandomNumberGenerator.GetBytes(KeySizeBytes)
            : Convert.FromBase64String(configuredKey.Reveal());

        if (keyBytes.Length != KeySizeBytes)
            throw new ArgumentException($"[BRG004] 加密密钥长度必须为 {KeySizeBytes} 字节", nameof(config));

        _encryptionKey = keyBytes.ToArray(); // 防御性拷贝
        _logger = logger;
        _clock = clock ?? SystemClockService.Instance;
    }

    /// <inheritdoc />
    public ValueTask<WorkSecretEntry> CreateAsync(string name, string plainValue, DateTimeOffset? expiresAt = null, CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(plainValue);

        var secretId = Guid.NewGuid().ToString("N");
        var encryptedValue = Encrypt(plainValue);

        var entry = new WorkSecretEntry {
            SecretId = SecretId.From(secretId),
            Name = name,
            EncryptedValue = encryptedValue,
            ExpiresAt = expiresAt
        };

        var added = false;
        ImmutableInterlocked.Update(ref _secrets, d => {
            if (d.ContainsKey(secretId)) return d;
            added = true;
            return d.Add(secretId, entry);
        });
        if (!added) {
            throw new InvalidOperationException($"[BRG005] 密钥 ID 冲突: {secretId}");
        }

        _logger?.LogInformation("[WorkSecret] 创建密钥: {Name} (ID: {SecretId})", name, secretId);
        return new ValueTask<WorkSecretEntry>(entry);
    }

    /// <inheritdoc />
    public ValueTask<WorkSecretEntry?> GetAsync(SecretId secretId, CancellationToken ct = default) {
        if (secretId.IsEmpty)
            throw new ArgumentException("[BRG005] SecretId 不能为空", nameof(secretId));

        Volatile.Read(ref _secrets).TryGetValue(secretId.Value, out var entry);
        return new ValueTask<WorkSecretEntry?>(entry);
    }

    /// <inheritdoc />
    public ValueTask<WorkSecretEntry> RotateAsync(SecretId secretId, string newPlainValue, DateTimeOffset? expiresAt = null, CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(newPlainValue);

        if (!Volatile.Read(ref _secrets).TryGetValue(secretId.Value, out var oldEntry)) {
            throw new InvalidOperationException($"[BRG006] 密钥不存在: {secretId}");
        }

        if (oldEntry.IsRevoked) {
            throw new InvalidOperationException($"[BRG007] 密钥已撤销，无法轮换: {secretId}");
        }

        // 创建新密钥
        var newSecretId = Guid.NewGuid().ToString("N");
        var encryptedValue = Encrypt(newPlainValue);

        var newEntry = new WorkSecretEntry {
            SecretId = SecretId.From(newSecretId),
            Name = oldEntry.Name,
            EncryptedValue = encryptedValue,
            ExpiresAt = expiresAt ?? oldEntry.ExpiresAt
        };

        var added = false;
        ImmutableInterlocked.Update(ref _secrets, d => {
            if (d.ContainsKey(newSecretId)) return d;
            added = true;
            return d.Add(newSecretId, newEntry);
        });
        if (!added) {
            throw new InvalidOperationException($"[BRG008] 密钥 ID 冲突: {newSecretId}");
        }

        // 标记旧密钥为已轮换
        oldEntry.IsRotated = true;
        oldEntry.RotatedToSecretId = SecretId.From(newSecretId);

        _logger?.LogInformation("[WorkSecret] 轮换密钥: {OldId} -> {NewId}", secretId, newSecretId);
        return new ValueTask<WorkSecretEntry>(newEntry);
    }

    /// <inheritdoc />
    public ValueTask<bool> RevokeAsync(SecretId secretId, CancellationToken ct = default) {
        if (secretId.IsEmpty)
            throw new ArgumentException("[BRG005] SecretId 不能为空", nameof(secretId));

        if (!Volatile.Read(ref _secrets).TryGetValue(secretId.Value, out var entry)) {
            _logger?.LogWarning("[WorkSecret] 密钥不存在，无法撤销: {SecretId}", secretId);
            return new ValueTask<bool>(false);
        }

        if (entry.IsRevoked) {
            _logger?.LogWarning("[WorkSecret] 密钥已被撤销: {SecretId}", secretId);
            return new ValueTask<bool>(false);
        }

        entry.IsRevoked = true;
        _logger?.LogInformation("[WorkSecret] 撤销密钥: {SecretId}", secretId);
        return new ValueTask<bool>(true);
    }

    /// <inheritdoc />
    public ValueTask<bool> ValidateAsync(SecretId secretId, string plainValue, CancellationToken ct = default) {
        if (secretId.IsEmpty)
            throw new ArgumentException("[BRG005] SecretId 不能为空", nameof(secretId));
        ArgumentException.ThrowIfNullOrWhiteSpace(plainValue);

        if (!Volatile.Read(ref _secrets).TryGetValue(secretId.Value, out var entry)) {
            _logger?.LogWarning("[WorkSecret] 密钥不存在: {SecretId}", secretId);
            return new ValueTask<bool>(false);
        }

        // 检查是否已撤销
        if (entry.IsRevoked) {
            _logger?.LogWarning("[WorkSecret] 密钥已撤销: {SecretId}", secretId);
            return new ValueTask<bool>(false);
        }

        // 检查是否已过期
        if (entry.ExpiresAt.HasValue && entry.ExpiresAt.Value < _clock.GetUtcNowOffset()) {
            _logger?.LogWarning("[WorkSecret] 密钥已过期: {SecretId}", secretId);
            return new ValueTask<bool>(false);
        }

        // 解密并比对值
        try {
            var decryptedValue = Decrypt(entry.EncryptedValue);
            var isValid = string.Equals(decryptedValue, plainValue, StringComparison.Ordinal);

            if (!isValid) {
                _logger?.LogWarning("[WorkSecret] 密钥值不匹配: {SecretId}", secretId);
            }

            return new ValueTask<bool>(isValid);
        } catch (Exception ex) {
            _logger?.LogError(ex, "[WorkSecret] 解密失败: {SecretId}", secretId);
            return new ValueTask<bool>(false);
        }
    }

    /// <summary>
    /// 使用 AES-GCM 加密明文
    /// 输出格式: Base64(nonce || tag || ciphertext)
    /// </summary>
    private string Encrypt(string plainText) {
        var plainBytes = Encoding.UTF8.GetBytes(plainText);
        var nonce = new byte[NonceSizeBytes];
        RandomNumberGenerator.Fill(nonce);

        var cipherBytes = new byte[plainBytes.Length];
        var tag = new byte[TagSizeBytes];

        using var aes = new AesGcm(_encryptionKey, TagSizeBytes);
        aes.Encrypt(nonce, plainBytes, cipherBytes, tag);

        // 拼接: nonce(12) + tag(16) + ciphertext
        var result = new byte[NonceSizeBytes + TagSizeBytes + cipherBytes.Length];
        Buffer.BlockCopy(nonce, 0, result, 0, NonceSizeBytes);
        Buffer.BlockCopy(tag, 0, result, NonceSizeBytes, TagSizeBytes);
        Buffer.BlockCopy(cipherBytes, 0, result, NonceSizeBytes + TagSizeBytes, cipherBytes.Length);

        return Convert.ToBase64String(result);
    }

    /// <summary>
    /// 使用 AES-GCM 解密密文
    /// 输入格式: Base64(nonce || tag || ciphertext)
    /// </summary>
    private string Decrypt(string encryptedBase64) {
        var data = Convert.FromBase64String(encryptedBase64);

        if (data.Length < NonceSizeBytes + TagSizeBytes)
            throw new FormatException("[BRG001] 加密数据格式无效：数据过短");

        var nonce = new byte[NonceSizeBytes];
        Buffer.BlockCopy(data, 0, nonce, 0, NonceSizeBytes);

        var tag = new byte[TagSizeBytes];
        Buffer.BlockCopy(data, NonceSizeBytes, tag, 0, TagSizeBytes);

        var cipherBytes = new byte[data.Length - NonceSizeBytes - TagSizeBytes];
        Buffer.BlockCopy(data, NonceSizeBytes + TagSizeBytes, cipherBytes, 0, cipherBytes.Length);

        var plainBytes = new byte[cipherBytes.Length];

        using var aes = new AesGcm(_encryptionKey, TagSizeBytes);
        aes.Decrypt(nonce, cipherBytes, tag, plainBytes);

        return Encoding.UTF8.GetString(plainBytes);
    }

    /// <summary>
    /// 释放资源 — 清零加密密钥
    /// </summary>
    public override void Dispose() {
        if (_disposed) return; _disposed = true;
        Array.Clear(_encryptionKey);
        base.Dispose();
    }
}