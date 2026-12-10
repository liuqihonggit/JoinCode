namespace McpToolDispatch;

public readonly record struct ReleaseAssetId {
    public long Value { get; }
    public ReleaseAssetId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "ReleaseAssetId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
