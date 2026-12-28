namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="Core.Configuration.VendorInferencesData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class VendorInferencesDataTests {
    private const string MinimalYaml = """
        vendor_inferences:
          openai:
            protocol: "openai-compatible"
            api_key_env_var: "OPENAI_API_KEY"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = Core.Configuration.VendorInferencesData.Default;
        data.VendorInferences.Should().HaveCount(7);
        data.VendorInferences["openai"].Protocol
            .Should().Be(JoinCode.Abstractions.Configuration.Providers.ProtocolKind.OpenAiCompatible);
        data.VendorInferences["openai"].ApiKeyEnvVar.Should().Be("OPENAI_API_KEY");
        data.VendorInferences["anthropic"].Protocol
            .Should().Be(JoinCode.Abstractions.Configuration.Providers.ProtocolKind.Anthropic);
        data.VendorInferences["azure"].ApiKeyEnvVar.Should().Be("AZURE_OPENAI_API_KEY");
        data.VendorInferences["sensenova"].ApiKeyEnvVar.Should().Be("SENSENOVA_API_KEY");
    }

    /// <summary>内置端点是 /login 免配置可用前提（ADR 0197）— 已核实的四个供应商必须有值，未核实的必须为空。</summary>
    [Theory]
    [InlineData("openai", "https://api.openai.com/v1")]
    [InlineData("anthropic", "https://api.anthropic.com")]
    [InlineData("deepseek", "https://api.deepseek.com")]
    [InlineData("zhipu", "https://open.bigmodel.cn/api/paas/v4")]
    public void Default_Should_Carry_Verified_Endpoints(string vendor, string expectedEndpoint) {
        Core.Configuration.VendorInferencesData.Default.VendorInferences[vendor].DefaultEndpoint
            .Should().Be(expectedEndpoint);
    }

    /// <summary>未核实端点的供应商禁止猜测填值 — 留空由用户配 JCC_ENDPOINT / vendor.&lt;name&gt;.endpoint。</summary>
    [Theory]
    [InlineData("azure")]
    [InlineData("agnes")]
    [InlineData("sensenova")]
    public void Default_Should_Leave_Unverified_Endpoints_Empty(string vendor) {
        Core.Configuration.VendorInferencesData.Default.VendorInferences[vendor].DefaultEndpoint.Should().BeNull();
    }

    [Fact]
    public void Parse_Should_Treat_Missing_Default_Endpoint_As_Null() {
        var data = Core.Configuration.VendorInferencesData.Parse(MinimalYaml, "test");
        data.VendorInferences["openai"].DefaultEndpoint.Should().BeNull();
    }

    [Fact]
    public void Parse_Should_Fail_On_Non_Http_Default_Endpoint() {
        const string yaml = """
            vendor_inferences:
              openai:
                protocol: "openai-compatible"
                api_key_env_var: "OPENAI_API_KEY"
                default_endpoint: "api.openai.com/v1"
            """;

        var act = () => Core.Configuration.VendorInferencesData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*default_endpoint*");
    }

    [Fact]
    public void Parse_Should_Load_Custom_Table() {
        var data = Core.Configuration.VendorInferencesData.Parse(MinimalYaml, "test");
        data.VendorInferences.Should().ContainSingle();
        data.VendorInferences["OPENAI"].ApiKeyEnvVar.Should().Be("OPENAI_API_KEY");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Table() {
        var act = () => Core.Configuration.VendorInferencesData.Parse("version: 1", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*vendor_inferences*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Unknown_Protocol() {
        const string yaml = """
            vendor_inferences:
              openai:
                protocol: "unknown-protocol"
                api_key_env_var: "OPENAI_API_KEY"
            """;

        var act = () => Core.Configuration.VendorInferencesData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*ProtocolKind*");
    }

    /// <summary>登录引导目录与推断表同源：每个内置供应商有显示名、Key 引用名与官方注册网址。</summary>
    [Fact]
    public void VendorGuideCatalog_Should_Cover_All_Embedded_Vendors() {
        var guides = Core.Configuration.VendorGuideCatalog.All;
        guides.Should().HaveCount(7);
        guides.Should().OnlyContain(g => !string.IsNullOrWhiteSpace(g.DisplayName)
            && !string.IsNullOrWhiteSpace(g.ApiKeyEnvVar)
            && g.SignupUrl != null && g.SignupUrl.StartsWith("https://", StringComparison.Ordinal));
        var deepseek = Core.Configuration.VendorGuideCatalog.TryGet("DEEPSEEK");
        deepseek.Should().NotBeNull();
        deepseek!.SignupUrl.Should().Be("https://platform.deepseek.com/api_keys");
    }

    /// <summary>接入点覆盖说明必须点名具体文件与键，供应商换端点时用户才知道改哪里。</summary>
    [Fact]
    public void VendorGuide_DescribeEndpointOverride_Should_Name_File_And_Key() {
        var guide = Core.Configuration.VendorGuideCatalog.TryGet("deepseek");
        guide.Should().NotBeNull();
        var text = guide!.DescribeEndpointOverride();
        text.Should().Contain("https://api.deepseek.com");
        text.Should().Contain(guide.SettingsFilePath);
        text.Should().Contain("vendor.deepseek.endpoint");
        text.Should().Contain(guide.EndpointConfigFilePath);
        text.Should().Contain("JCC_ENDPOINT");
    }

    [Fact]
    public void Parse_Should_Fail_On_Non_Http_Signup_Url() {
        const string yaml = """
            vendor_inferences:
              openai:
                protocol: "openai-compatible"
                api_key_env_var: "OPENAI_API_KEY"
                signup_url: "javascript:alert(1)"
            """;

        var act = () => Core.Configuration.VendorInferencesData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*signup_url*");
    }
}
