namespace McpToolDispatch;

public readonly record struct RepoId {
    public long Value { get; }
    public RepoId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "RepoId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
