namespace Guard.Security.Tests;

/// <summary>DSG062 P1-5 / TASK315：Bash 安全规则统一清单严格加载、分层顺序与双向对账测试。</summary>
public class BashSecurityRuleManifestTests {
    private static string LoadDefaultYaml() {
        using var stream = typeof(BashSecurityRuleManifest).Assembly.GetManifestResourceStream(BashSecurityRuleManifest.ResourceName)
            ?? throw new InvalidOperationException("缺少内嵌资源 " + BashSecurityRuleManifest.ResourceName);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public void DefaultManifest_HasPrecheckAndRegexLayersInOrder() {
        var data = BashSecurityRuleManifest.Parse(LoadDefaultYaml(), "test");
        Assert.Equal(6, data.Precheck.Count);
        Assert.Equal(20, data.Regex.Count);
        Assert.Equal("control-characters", data.Precheck[0].Id);
        Assert.Equal("control-characters", data.Regex[0].Id);
        Assert.True(data.Regex.Select(r => r.Order).SequenceEqual(data.Regex.Select(r => r.Order).OrderBy(o => o)));
        Assert.Equal(6, BashPreCheckRegistry.All.Length);
        Assert.Equal(20, BashRegexCheckRegistry.All.Length);
    }

    [Fact]
    public void UnknownCheckId_Throws() {
        var yaml = LoadDefaultYaml().Replace("check_id: ControlCharacters", "check_id: NoSuchRule");
        Assert.Throws<InvalidOperationException>(() => BashSecurityRuleManifest.Parse(yaml, "test"));
    }

    [Fact]
    public void DuplicateOrderWithinLayer_Throws() {
        var yaml = LoadDefaultYaml().Replace("check_id: IncompleteCommands, order: 20", "check_id: IncompleteCommands, order: 10");
        Assert.Throws<InvalidOperationException>(() => BashSecurityRuleManifest.Parse(yaml, "test"));
    }

    [Fact]
    public void UnknownField_Throws() {
        var yaml = LoadDefaultYaml().Replace("message: \"命令包含控制字符\"", "message: \"命令包含控制字符\", bogus: 1");
        Assert.Throws<InvalidOperationException>(() => BashSecurityRuleManifest.Parse(yaml, "test"));
    }

    [Fact]
    public void RegexFail_CarriesRuleIdAndLayer() {
        var result = BashRegexCheckRegistry.All.First(i => i.CheckId == BashSecurityCheckId.ControlCharacters).Validate("echo hi\u0001");
        Assert.False(result.IsSafe);
        Assert.Equal(BashSecurityCheckId.ControlCharacters, result.CheckId);
    }
}