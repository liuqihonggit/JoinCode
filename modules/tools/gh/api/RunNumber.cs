namespace McpToolDispatch;

/// <summary>Run 编号(GitHub 人类可读 run_number,非 id)</summary>
public readonly record struct RunNumber {
    public int Value { get; }
    public RunNumber(int value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "RunNumber must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
