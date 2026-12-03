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
        data.VendorInferences.Should().HaveCount(6);
        data.VendorInferences["openai"].Protocol
            .Should().Be(JoinCode.Abstractions.Configuration.Providers.ProtocolKind.OpenAiCompatible);
        data.VendorInferences["openai"].ApiKeyEnvVar.Should().Be("OPENAI_API_KEY");
        data.VendorInferences["anthropic"].Protocol
            .Should().Be(JoinCode.Abstractions.Configuration.Providers.ProtocolKind.Anthropic);
        data.VendorInferences["azure"].ApiKeyEnvVar.Should().Be("AZURE_OPENAI_API_KEY");
        data.VendorInferences["sensenova"].ApiKeyEnvVar.Should().Be("SENSENOVA_API_KEY");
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
}
