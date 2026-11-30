namespace JoinCode.Security.Tests.Permission;

/// <summary>
/// TASK070 P1-P2/DSG046 — 权限规则串解析器测试（Parse/Format 双向往返 + 前缀匹配 + 命令提取）。
/// 规则串三形态（对齐 TS permissionRuleParser.ts）："Bash" 工具级 / "WebFetch(domain:x)" 精确 / "Bash(npm run:*)" 前缀。
/// </summary>
public sealed class PermissionRuleParserTests {
    [Theory]
    [InlineData("Bash", "Bash", null, false)]
    [InlineData("WebFetch(domain:example.com)", "WebFetch", "domain:example.com", false)]
    [InlineData("Bash(npm run:*)", "Bash", "npm run", true)]
    public void Parse_AllThreeForms_DecodesCorrectly(string ruleValue, string toolName, string? content, bool isPrefix) {
        var parsed = PermissionRuleParser.Parse(ruleValue);

        Assert.NotNull(parsed);
        Assert.Equal((toolName, content, isPrefix), (parsed.ToolName, parsed.Content, parsed.IsPrefix));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("(noTool)")]
    public void Parse_InvalidValue_ReturnsNull(string? ruleValue) {
        Assert.Null(PermissionRuleParser.Parse(ruleValue));
    }

    [Fact]
    public void Format_RoundTrip_WithParse_IsConsistent() {
        // Parse(Format(x)) == x — 双向同一实现（禁止双向维护契约）
        Assert.Equal("Bash", PermissionRuleParser.Format("Bash"));
        Assert.Equal("WebFetch(domain:example.com)", PermissionRuleParser.Format("WebFetch", "domain:example.com"));
        Assert.Equal("Bash(npm run:*)", PermissionRuleParser.Format("Bash", "npm run", isPrefix: true));

        var parsed = PermissionRuleParser.Parse(PermissionRuleParser.Format("Bash", "npm run", isPrefix: true));
        Assert.NotNull(parsed);
        Assert.Equal(("Bash", "npm run", true), (parsed.ToolName, parsed.Content, parsed.IsPrefix));
    }

    [Theory]
    [InlineData("npm run", true, "npm run build", true)]
    [InlineData("npm run", true, "npm run", true)]
    [InlineData("npm run", true, "npmtest", false)]
    [InlineData("npm run", true, null, false)]
    [InlineData("git status", false, "git status", true)]
    [InlineData("git status", false, "git status --short", false)]
    [InlineData("git status", false, "", false)]
    public void MatchesContent_PrefixAndExact_Semantics(string ruleContent, bool isPrefix, string? command, bool expected) {
        Assert.Equal(expected, PermissionRuleParser.MatchesContent(ruleContent, isPrefix, command));
    }

    [Fact]
    public void ExtractCommand_CommandField_ReturnsTrimmed() {
        var arguments = new Dictionary<string, JsonElement> {
            ["command"] = JsonDocument.Parse("\"  npm run build  \"").RootElement.Clone(),
        };

        Assert.Equal("npm run build", PermissionRuleParser.ExtractCommand(arguments));
    }

    [Fact]
    public void ExtractCommand_MissingOrNonString_ReturnsNull() {
        Assert.Null(PermissionRuleParser.ExtractCommand(new Dictionary<string, JsonElement>()));
        Assert.Null(PermissionRuleParser.ExtractCommand(new Dictionary<string, JsonElement> {
            ["path"] = JsonDocument.Parse("\"a.cs\"").RootElement.Clone(),
        }));
        Assert.Null(PermissionRuleParser.ExtractCommand(null));
    }

    /// <summary>TASK158 — 规则内容判定唯一入口：工具级 / 命令前缀 / 命令精确 / WebFetch 域名，其余 fail-closed。</summary>
    [Theory]
    [InlineData(null, null, true)] // 工具级 — 不依赖参数
    [InlineData(null, "npm run build", true)] // 工具级 — 任意 command
    [InlineData("npm run:*", "npm run build", true)] // 命令前缀命中
    [InlineData("npm run:*", "rm -rf /", false)] // 命令前缀未命中
    [InlineData("npm run:*", null, false)] // 前缀但无 command
    [InlineData("git status", "git status", true)] // 命令精确命中
    [InlineData("git status", "git status --short", false)] // 命令精确未命中
    [InlineData("domain:example.com", null, false)] // 无 command/url 无法判定
    public void MatchesArguments_CommandRules(string? ruleContent, string? command, bool expected) {
        var arguments = command is null
            ? new Dictionary<string, JsonElement>()
            : new Dictionary<string, JsonElement> { ["command"] = JsonDocument.Parse($"\"{command}\"").RootElement.Clone() };

        Assert.Equal(expected, PermissionRuleParser.MatchesArguments(ruleContent, arguments));
    }

    /// <summary>TASK158 — WebFetch 域名规则只按 URL 主机精确命中，不能退化为整工具放行。</summary>
    [Theory]
    [InlineData("domain:example.com", "https://example.com/a", true)]
    [InlineData("domain:example.com", "https://EXAMPLE.com/a", true)]
    [InlineData("domain:example.com", "https://evil.com/a", false)]
    [InlineData("domain:example.com", "not-a-url", false)]
    [InlineData("unknown:value", "https://example.com/a", false)]
    public void MatchesArguments_WebFetchDomainRule(string ruleContent, string url, bool expected) {
        var arguments = new Dictionary<string, JsonElement> { ["url"] = JsonDocument.Parse($"\"{url}\"").RootElement.Clone() };

        Assert.Equal(expected, PermissionRuleParser.MatchesArguments(ruleContent, arguments));
    }

    [Fact]
    public void ExtractWebFetchRuleContent_ValidUrl_ReturnsDomain() {
        var arguments = new Dictionary<string, JsonElement> {
            ["url"] = JsonDocument.Parse("\"https://example.com/path?q=1\"").RootElement.Clone(),
        };

        Assert.Equal("domain:example.com", PermissionRuleParser.ExtractWebFetchRuleContent(arguments));
    }

    [Fact]
    public void ExtractWebFetchRuleContent_MissingOrInvalid_ReturnsNull() {
        Assert.Null(PermissionRuleParser.ExtractWebFetchRuleContent(null));
        Assert.Null(PermissionRuleParser.ExtractWebFetchRuleContent(new Dictionary<string, JsonElement>()));
        Assert.Null(PermissionRuleParser.ExtractWebFetchRuleContent(new Dictionary<string, JsonElement> {
            ["url"] = JsonDocument.Parse("\"not-a-url\"").RootElement.Clone(),
        }));
    }
}
