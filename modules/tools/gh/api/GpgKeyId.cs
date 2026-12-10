namespace McpToolDispatch;

public readonly record struct GpgKeyId {
    public long Value { get; }
    public GpgKeyId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "GpgKeyId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
