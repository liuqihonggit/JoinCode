namespace McpToolDispatch;

public readonly record struct SshKeyId {
    public long Value { get; }
    public SshKeyId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "SshKeyId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
