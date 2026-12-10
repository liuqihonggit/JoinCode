namespace McpToolDispatch;

/// <summary>GitHub Ruleset ID</summary>
public readonly record struct RulesetId {
    public long Value { get; }
    public RulesetId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "RulesetId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
