namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>
/// 缓存 TTL 策略抽象父类 — 按 provider host 匹配，子类只声明各自 host 规则与 TTL。
/// </summary>
internal abstract class CacheTtlPolicyBase {
    /// <summary>策略对应的 vendor 标识。</summary>
    public abstract string Vendor { get; }

    /// <summary>该 vendor 的缓存保留时长。</summary>
    public abstract TimeSpan Ttl { get; }

    /// <summary>判断 host 是否属于当前 vendor。</summary>
    /// <param name="host">小写后的 provider host。</param>
    public abstract bool Matches(string host);
}

/// <summary>DashScope 缓存 TTL 策略。</summary>
internal sealed class DashScopeCacheTtlPolicy : CacheTtlPolicyBase {
    /// <inheritdoc />
    public override string Vendor => "dashscope";

    /// <inheritdoc />
    public override TimeSpan Ttl => CacheTtlResolver.DashScopeTtl;

    /// <inheritdoc />
    public override bool Matches(string host)
        => host == "dashscope.aliyuncs.com"
        || host.EndsWith(".dashscope.aliyuncs.com", StringComparison.Ordinal)
        || host.EndsWith(".maas.aliyuncs.com", StringComparison.Ordinal);
}

/// <summary>DeepSeek 缓存 TTL 策略（与未知 vendor 共用保守默认值）。</summary>
internal sealed class DeepSeekCacheTtlPolicy : CacheTtlPolicyBase {
    /// <inheritdoc />
    public override string Vendor => VendorKind.DeepSeek.ToValue();

    /// <inheritdoc />
    public override TimeSpan Ttl => CacheTtlResolver.DeepSeekDefaultTtl;

    /// <inheritdoc />
    public override bool Matches(string host)
        => host == "api.deepseek.com" || host.EndsWith(".deepseek.com", StringComparison.Ordinal);
}

/// <summary>Anthropic 缓存 TTL 策略。</summary>
internal sealed class AnthropicCacheTtlPolicy : CacheTtlPolicyBase {
    /// <inheritdoc />
    public override string Vendor => VendorKind.Anthropic.ToValue();

    /// <inheritdoc />
    public override TimeSpan Ttl => CacheTtlResolver.AnthropicTtl;

    /// <inheritdoc />
    public override bool Matches(string host)
        => host == "api.anthropic.com" || host.EndsWith(".anthropic.com", StringComparison.Ordinal);
}

/// <summary>缓存 TTL 策略目录 — 子类按声明顺序匹配，未命中回退保守默认值。</summary>
internal static class CacheTtlPolicyCatalog {
    private static readonly CacheTtlPolicyBase[] Policies = [
        new DashScopeCacheTtlPolicy(),
        new DeepSeekCacheTtlPolicy(),
        new AnthropicCacheTtlPolicy(),
    ];

    /// <summary>按 host 查找匹配的缓存策略。</summary>
    /// <param name="host">小写后的 provider host。</param>
    public static CacheTtlPolicyBase? Find(string host) {
        foreach (var policy in Policies) {
            if (policy.Matches(host)) {
                return policy;
            }
        }
        return null;
    }
}