namespace Core.Tests.Security;

/// <summary>DSG062 P2-3 / TASK317：Auto 模式分类规则链顺序、规则 id 与严格 YAML 测试。</summary>
public class AutoModeRuleManifestTests {
    private static string LoadDefaultYaml() {
        using var stream = typeof(AutoModeRuleManifest).Assembly.GetManifestResourceStream(AutoModeRuleManifest.ResourceName)
            ?? throw new InvalidOperationException("缺少内嵌资源 " + AutoModeRuleManifest.ResourceName);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public void DefaultManifest_HasSevenRulesInPriorityOrder() {
        var rules = AutoModeRuleManifest.Parse(LoadDefaultYaml(), "test");
        Assert.Equal(["read-only", "delete-preview", "dangerous-command", "sensitive-tool", "sensitive-path", "safe-write", "default-medium"], rules);
    }

    [Fact]
    public async Task ReadOperation_StopsAtReadOnlyRule_WithRuleId() {
        await using var classifier = new AutoModeClassifier();
        var result = await classifier.ClassifyAsync(new ClassificationRequest {
            ToolName = "read",
            Parameters = [],
            OperationType = OperationType.Read,
        });
        Assert.Equal(SecurityAction.AutoApprove, result.Action);
        Assert.Equal("read-only", result.RuleId);
        Assert.Equal(["read-only"], result.RuleTrace);
    }

    [Fact]
    public async Task UnknownOperation_FallsToDefaultMedium_FailClosed() {
        await using var classifier = new AutoModeClassifier();
        var result = await classifier.ClassifyAsync(new ClassificationRequest {
            ToolName = "no_such_tool",
            Parameters = [],
            OperationType = OperationType.Auto,
        });
        Assert.Equal(SecurityAction.RequireConfirmation, result.Action);
        Assert.Equal("default-medium", result.RuleId);
    }

    [Fact]
    public void MissingOrUnknownRule_Throws() {
        var missing = LoadDefaultYaml().Replace("  - { id: default-medium, order: 70, enabled: true }", "");
        Assert.Throws<InvalidOperationException>(() => AutoModeRuleManifest.Parse(missing, "test"));
        var unknown = LoadDefaultYaml() + "\n  - { id: bogus, order: 80, enabled: true }";
        Assert.Throws<InvalidOperationException>(() => AutoModeRuleManifest.Parse(unknown, "test"));
    }
}