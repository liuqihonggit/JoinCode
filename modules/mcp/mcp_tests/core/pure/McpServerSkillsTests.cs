namespace Mcp.Tests;

/// <summary>
/// MCP 服务器技能纯函数测试 — 对齐 Claude Code 2.1.332 server:skill：
/// skills/list 解析（name/description/uri/files）、server:skill 限定名、大小与 sha256 摘要校验、SKILL.md 转技能定义。
/// </summary>
[Trait("Category", "Deterministic")]
public sealed class McpServerSkillsTests {
    private const string SkillText = "---\nname: aim\ndescription: 年度目标\n---\n\n按步骤调用工具完成年度目标规划。";
    private const long SkillExtent = 93;
    private const string SkillFingerprint = "sha256:9f4ba606043f9cfd88daa9b3e7d743294231f0a9170267fb711a6386e5b48d2b";
    private const string ListText = """{"skills":[{"uri":"skill://aim/SKILL.md","frontmatter":{"name":"aim","description":"年度目标技能"},"files":[{"path":"SKILL.md","size":93,"sha256":"sha256:9f4ba606043f9cfd88daa9b3e7d743294231f0a9170267fb711a6386e5b48d2b"}]}]}""";

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    [Fact]
    public void ParseList_ReadsFrontmatterAndFiles() {
        var skills = McpClient.McpServerSkills.ParseList(Json(ListText));

        skills.Should().ContainSingle();
        var skill = skills[0];
        skill.Name.Should().Be("aim");
        skill.Description.Should().Be("年度目标技能");
        skill.Locator.Should().Be("skill://aim/SKILL.md");
        skill.Files.Should().ContainSingle();
        skill.Files[0].RelativeFile.Should().Be("SKILL.md");
        skill.Files[0].ByteExtent.Should().Be(SkillExtent);
        skill.Files[0].Fingerprint.Should().Be(SkillFingerprint);
    }

    [Fact]
    public void ParseList_InvalidEntries_AreSkipped() {
        McpClient.McpServerSkills.ParseList(Json("""{"skills":[{"description":"没有名字"},{"name":"ok","description":"d"}]}"""))
            .Should().ContainSingle().Which.Name.Should().Be("ok");
        McpClient.McpServerSkills.ParseList(Json("""{"skills":[]}""")).Should().BeEmpty();
        McpClient.McpServerSkills.ParseList(Json("""{"result":1}""")).Should().BeEmpty();
        McpClient.McpServerSkills.ParseList(null).Should().BeEmpty();
    }

    [Fact]
    public void Qualify_PrefixesServerName() {
        McpClient.McpServerSkills.Qualify("aimyear", "aim").Should().Be("aimyear:aim");
    }

    [Fact]
    public void DigestAndSize_VerifiedAgainstManifest() {
        McpClient.McpServerSkills.DigestMatches(SkillFingerprint, SkillText).Should().BeTrue();
        McpClient.McpServerSkills.DigestMatches(SkillFingerprint[7..].ToUpperInvariant(), SkillText).Should().BeTrue();
        McpClient.McpServerSkills.DigestMatches("sha256:" + new string('0', 64), SkillText).Should().BeFalse();
        McpClient.McpServerSkills.DigestMatches(string.Empty, SkillText).Should().BeTrue();
        McpClient.McpServerSkills.SizeMatches(SkillExtent, SkillText).Should().BeTrue();
        McpClient.McpServerSkills.SizeMatches(SkillExtent + 1, SkillText).Should().BeFalse();
        McpClient.McpServerSkills.SizeMatches(0, SkillText).Should().BeTrue();
        McpClient.McpServerSkills.VerifyFile(new McpServerSkillFile("SKILL.md", SkillExtent, SkillFingerprint), SkillText).Should().BeTrue();
        McpClient.McpServerSkills.VerifyFile(new McpServerSkillFile("SKILL.md", SkillExtent, "sha256:" + new string('0', 64)), SkillText).Should().BeFalse();
    }

    [Fact]
    public void BuildDefinition_ValidManifest_BuildsServerColonSkill() {
        var info = McpClient.McpServerSkills.ParseList(Json(ListText))[0];

        var definition = McpClient.McpServerSkills.BuildDefinition("aimyear", info, SkillText, out var error);

        error.Should().BeEmpty();
        definition.Should().NotBeNull();
        definition!.Name.Should().Be("aimyear:aim");
        definition.Description.Should().Be("年度目标技能");
        definition.Namespace.Should().Be("mcp.aimyear");
        definition.SourcePath.Should().Be("skill://aim/SKILL.md");
        definition.Steps.Should().ContainSingle();
        definition.Steps[0].Prompt.Should().Be("按步骤调用工具完成年度目标规划。");
        definition.Tags.Should().Contain("mcp");
    }

    [Fact]
    public void BuildDefinition_BadManifestOrContent_ReturnsNullWithReason() {
        var info = McpClient.McpServerSkills.ParseList(Json(ListText))[0];

        McpClient.McpServerSkills.BuildDefinition("srv", info, SkillText + "\n篡改", out var sizeError).Should().BeNull();
        sizeError.Should().Contain("大小不符");
        McpClient.McpServerSkills.BuildDefinition("srv", info with { Files = [new McpServerSkillFile("SKILL.md", SkillExtent, "sha256:" + new string('0', 64))] }, SkillText, out var digestError).Should().BeNull();
        digestError.Should().Contain("摘要校验失败");
        McpClient.McpServerSkills.BuildDefinition("srv", info with { Files = [] }, SkillText, out var missingError).Should().BeNull();
        missingError.Should().Contain("缺少 SKILL.md");
        McpClient.McpServerSkills.BuildDefinition("srv", info with { Files = [new McpServerSkillFile("SKILL.md", 0, string.Empty)] }, "---\nname: aim\n---\n", out var emptyError).Should().BeNull();
        emptyError.Should().Contain("正文为空");
    }

    [Fact]
    public void Flags_MasterAndReadSubSwitch_GateByEnvironment() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_MCP_SERVER_SKILLS");
        var prevRead = Environment.GetEnvironmentVariable("JCC_MCP_SERVER_SKILLS_READ");
        try {
            Environment.SetEnvironmentVariable("JCC_MCP_SERVER_SKILLS", "0");
            Environment.SetEnvironmentVariable("JCC_MCP_SERVER_SKILLS_READ", "1");
            JccFeatureFlags.McpServerSkillsEnabled.Should().BeFalse();
            JccFeatureFlags.McpServerSkillsReadEnabled.Should().BeFalse();

            Environment.SetEnvironmentVariable("JCC_MCP_SERVER_SKILLS", "1");
            Environment.SetEnvironmentVariable("JCC_MCP_SERVER_SKILLS_READ", "0");
            JccFeatureFlags.McpServerSkillsEnabled.Should().BeTrue();
            JccFeatureFlags.McpServerSkillsReadEnabled.Should().BeFalse();

            Environment.SetEnvironmentVariable("JCC_MCP_SERVER_SKILLS_READ", "1");
            JccFeatureFlags.McpServerSkillsReadEnabled.Should().BeTrue();
        } finally {
            Environment.SetEnvironmentVariable("JCC_MCP_SERVER_SKILLS", prevMaster);
            Environment.SetEnvironmentVariable("JCC_MCP_SERVER_SKILLS_READ", prevRead);
        }
    }
}
