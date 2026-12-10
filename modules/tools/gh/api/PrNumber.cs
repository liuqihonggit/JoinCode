namespace McpToolDispatch;

/// <summary>PR/Issue 编号(GitHub 人类可读编号,非 node_id)</summary>
public readonly record struct PrNumber {
    public int Value { get; }
    public PrNumber(int value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "PrNumber must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
