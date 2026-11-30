namespace Guard.Tests.Configuration;

/// <summary>
/// TASK157 — 供应商端点来源：从配置里取「用户配的是哪个端点」。
/// <para>锁住的判据是「配置端点是用户意图」：切换供应商时它必须压过 <c>IProviderDefinition.DefaultEndpoint</c>
/// 这个内置兜底值，否则企业网关端点会被静默清空、请求退回官方地址。</para>
/// </summary>
public class SettingsEndpointSourceTests {
    private const string SettingsJson = """
        {
          "vendor": {
            "anthropic": { "protocol": "anthropic", "endpoint": "https://llm-gw.corp/anthropic", "model": "claude-sonnet-4" },
            "deepseek": { "protocol": "openai-compatible", "endpoint": "https://gw.corp/deepseek", "model": "deepseek-chat" },
            "no-endpoint": { "protocol": "openai-compatible", "model": "x" },
            "blank-endpoint": { "protocol": "openai-compatible", "endpoint": "   ", "model": "y" }
          },
          "current": { "profile": "anthropic" }
        }
        """;

    [Fact]
    public void ExtractConfiguredEndpoints_Should_MapEveryVendorWithEndpoint() {
        var settings = RelaxedJsonSerializer.Deserialize(SettingsJson, ConfigJsonContext.Default.SettingsJson);

        var map = SettingsEndpointSource.ExtractConfiguredEndpoints(settings);

        map.Should().ContainKey("anthropic").WhoseValue.Should().Be("https://llm-gw.corp/anthropic");
        map.Should().ContainKey("deepseek").WhoseValue.Should().Be("https://gw.corp/deepseek");
    }

    [Fact]
    public void ExtractConfiguredEndpoints_Should_SkipVendorsWithoutEndpoint() {
        var settings = RelaxedJsonSerializer.Deserialize(SettingsJson, ConfigJsonContext.Default.SettingsJson);

        var map = SettingsEndpointSource.ExtractConfiguredEndpoints(settings);

        map.Should().NotContainKey("no-endpoint", "没配端点就要落到定义默认值，而不是「配了个空」");
        map.Should().NotContainKey("blank-endpoint", "空白端点写进 Provider.Endpoint 会让请求 URL 少一段，只能当没配");
    }

    [Fact]
    public void ExtractConfiguredEndpoints_WithoutSettings_Should_ReturnEmpty() {
        SettingsEndpointSource.ExtractConfiguredEndpoints(null).Should().BeEmpty();
        SettingsEndpointSource.ExtractConfiguredEndpoints(new SettingsJson()).Should().BeEmpty();
    }

    [Fact]
    public async Task TryGetEndpoint_Should_ReadUserSettingsFile() {
        await using var fs = new InMemoryFileSystem();
        await SeedUserSettingsAsync(fs);
        var source = new SettingsEndpointSource(fs);

        source.TryGetEndpoint("anthropic", out var endpoint).Should().BeTrue();

        endpoint.Should().Be("https://llm-gw.corp/anthropic");
    }

    [Fact]
    public async Task TryGetEndpoint_Should_BeCaseInsensitive() {
        await using var fs = new InMemoryFileSystem();
        await SeedUserSettingsAsync(fs);
        var source = new SettingsEndpointSource(fs);

        source.TryGetEndpoint("ANTHROPIC", out var endpoint).Should().BeTrue("供应商名与 vendor 字典键同口径，大小写不敏感");

        endpoint.Should().Be("https://llm-gw.corp/anthropic");
    }

    [Fact]
    public async Task TryGetEndpoint_WhenVendorNotConfigured_Should_ReturnFalse() {
        await using var fs = new InMemoryFileSystem();
        await SeedUserSettingsAsync(fs);
        var source = new SettingsEndpointSource(fs);

        source.TryGetEndpoint("no-endpoint", out var endpoint).Should().BeFalse();

        endpoint.Should().BeEmpty();
    }

    [Fact]
    public async Task TryGetEndpoint_WhenSettingsMissing_Should_ReturnFalse() {
        await using var fs = new InMemoryFileSystem();
        var source = new SettingsEndpointSource(fs);

        source.TryGetEndpoint("anthropic", out var endpoint).Should().BeFalse();

        endpoint.Should().BeEmpty();
    }

    private static async Task SeedUserSettingsAsync(InMemoryFileSystem fs) {
        var settingsPath = Path.Combine(AppDataConstants.Paths.JccDirectory, AppDataConstants.SettingsFileName);
        fs.CreateDirectory(AppDataConstants.Paths.JccDirectory);
        await fs.WriteAllTextAsync(settingsPath, SettingsJson);
    }
}
