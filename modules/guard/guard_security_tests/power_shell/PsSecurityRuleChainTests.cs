namespace Guard.Security.Tests;

/// <summary>DSG062 P1-2 / TASK317：PowerShell 安全检查规则清单严格加载、顺序短路与规则轨迹测试。</summary>
public class PsSecurityRuleChainTests {
    private static string LoadDefaultYaml() {
        using var stream = typeof(PsSecurityChecker).Assembly.GetManifestResourceStream("JoinCode.Guard.ps_security_rules.yml")
            ?? throw new InvalidOperationException("缺少内嵌资源 JoinCode.Guard.ps_security_rules.yml");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public void DefaultRules_LoadAll24_InOrder() {
        Assert.Equal(24, PsSecurityChecker.ParseRuleCountForTest(LoadDefaultYaml(), "test"));
    }

    [Fact]
    public void InvalidParse_ReturnsAsk_WithoutMatchedId() {
        var result = PsSecurityChecker.CommandIsSafe("function {");
        Assert.Equal(PermissionBehavior.Ask, result.Behavior);
        Assert.Null(result.MatchedRuleId);
    }

    [Fact]
    public void DuplicateOrder_Throws() {
        var yaml = LoadDefaultYaml().Replace("add-type: { order: 70, required: true, enabled: true }", "add-type: { order: 10, required: true, enabled: true }");
        Assert.Throws<InvalidOperationException>(() => PsSecurityChecker.ParseRuleCountForTest(yaml, "test"));
    }

    [Fact]
    public void MissingRegisteredRule_Throws() {
        var yaml = LoadDefaultYaml().Replace("  wmi-process-spawn: { order: 240, required: true, enabled: true }", "");
        Assert.Throws<InvalidOperationException>(() => PsSecurityChecker.ParseRuleCountForTest(yaml, "test"));
    }

    [Fact]
    public void UnknownRuleId_Throws() {
        var yaml = LoadDefaultYaml() + "\n  bogus-rule: { order: 999, required: true, enabled: true }";
        Assert.Throws<InvalidOperationException>(() => PsSecurityChecker.ParseRuleCountForTest(yaml, "test"));
    }

    [Fact]
    public void RequiredRuleCannotBeDisabled() {
        var yaml = LoadDefaultYaml().Replace("add-type: { order: 70, required: true, enabled: true }", "add-type: { order: 70, required: true, enabled: false }");
        Assert.Throws<InvalidOperationException>(() => PsSecurityChecker.ParseRuleCountForTest(yaml, "test"));
    }
}