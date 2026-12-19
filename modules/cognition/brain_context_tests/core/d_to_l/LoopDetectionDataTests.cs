namespace Core.Context;

/// <summary>
/// TASK319 P2-1：loop_detection.yml 层链顺序、指纹键表与严格 fail-fast 解析测试。
/// </summary>
public sealed class LoopDetectionDataTests {
    [Fact]
    public void Default_HasExpectedChainsAndFingerprintKeys() {
        var data = LoopDetectionData.Default;

        Assert.Equal(["output-loop", "logic-fingerprint"], data.DetectChain);
        Assert.Equal(["output-loop", "logic-fingerprint", "shannon-entropy"], data.TextLoopChain);
        Assert.Equal(["tool-call-sequence"], data.ToolCallChain);
        Assert.Equal("file_path", data.ArgsKeyOrder[0]);
        Assert.Equal(9, data.ArgsKeyOrder.Count);
        Assert.Equal(2, data.ArgsFallbackCount);
        Assert.Equal(50, data.ArgsValueMaxLength);
    }

    [Fact]
    public void Parse_UnknownTopLevelField_Throws() {
        var ex = Assert.Throws<InvalidOperationException>(() => LoopDetectionData.Parse(MinimalYaml() + "\nextra: 1\n", "test"));
        Assert.Contains("未知字段", ex.Message);
    }

    [Fact]
    public void Parse_UnknownLayerId_Throws() {
        var yaml = MinimalYaml().Replace("- logic-fingerprint", "- magic-layer");
        var ex = Assert.Throws<InvalidOperationException>(() => LoopDetectionData.Parse(yaml, "test"));
        Assert.Contains("magic-layer", ex.Message);
    }

    [Fact]
    public void Parse_DuplicateLayerId_Throws() {
        var yaml = MinimalYaml().Replace("  text-loop:\n    - output-loop", "  text-loop:\n    - output-loop\n    - output-loop");
        var ex = Assert.Throws<InvalidOperationException>(() => LoopDetectionData.Parse(yaml, "test"));
        Assert.Contains("重复", ex.Message);
    }

    [Fact]
    public void Parse_DetectChainWithShannon_Throws() {
        var yaml = MinimalYaml().Replace("  detect:\n    - output-loop\n    - logic-fingerprint", "  detect:\n    - output-loop\n    - shannon-entropy");
        var ex = Assert.Throws<InvalidOperationException>(() => LoopDetectionData.Parse(yaml, "test"));
        Assert.Contains("shannon-entropy", ex.Message);
    }

    [Fact]
    public void Parse_MissingArgsFingerprint_Throws() {
        var yaml = """
            schema_version: 1
            chains:
              detect:
                - output-loop
              text-loop:
                - output-loop
              tool-call:
                - tool-call-sequence
            """;
        var ex = Assert.Throws<InvalidOperationException>(() => LoopDetectionData.Parse(yaml, "test"));
        Assert.Contains("args_fingerprint", ex.Message);
    }

    [Fact]
    public void Parse_DuplicateFingerprintKey_Throws() {
        var yaml = MinimalYaml().Replace("    - file_path\n    - path", "    - file_path\n    - file_path");
        var ex = Assert.Throws<InvalidOperationException>(() => LoopDetectionData.Parse(yaml, "test"));
        Assert.Contains("重复", ex.Message);
    }

    private static string MinimalYaml() => """
        schema_version: 1
        chains:
          detect:
            - output-loop
            - logic-fingerprint
          text-loop:
            - output-loop
            - logic-fingerprint
            - shannon-entropy
          tool-call:
            - tool-call-sequence
        args_fingerprint:
          keys:
            - file_path
            - path
          fallback_keys: 2
          value_max_length: 50
        """.Replace("\r\n", "\n", StringComparison.Ordinal);
}