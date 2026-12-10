namespace McpToolDispatch;

/// <summary>GitHub Actions cache ID</summary>
public readonly record struct CacheId {
    public long Value { get; }
    public CacheId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "CacheId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
