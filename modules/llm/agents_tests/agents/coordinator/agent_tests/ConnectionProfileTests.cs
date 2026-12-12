namespace Core.Tests.Agents.Coordinator;

/// <summary>
/// 连接画像零件关键点单测（DSG061 / ADR 0204）— 只守核心规则（ADR 0194）：
/// 成员级 endpoint（含端口/反向代理）/ 密钥只走环境变量名不落明文 / provider 缺失 fail-closed。
/// </summary>
public sealed class ConnectionProfileTests {
    private static ModelRef Ref(
        string provider = "openai-compatible",
        string modelId = "deepseek-chat",
        string? endpoint = "http://127.0.0.1:8001/v1",
        string apiKeyEnv = "ALICE_API_KEY") => new() {
        Provider = provider,
        ModelId = modelId,
        Endpoint = endpoint,
        ApiKeyEnv = apiKeyEnv,
    };

    private static ProviderConfig RequireConfig(ConnectionProfile.Projection projection) =>
        projection.Config ?? throw new InvalidOperationException("投影成功时应有 Config");

    [Fact]
    public void Project_WithPortEndpoint_UsesExactUrl() {
        var result = ConnectionProfile.Project(Ref(endpoint: "http://127.0.0.1:8001/v1"), _ => "sk-test");

        result.Success.Should().BeTrue();
        RequireConfig(result).Endpoint.Should().Be("http://127.0.0.1:8001/v1", "反向代理端口必须原样保留");
    }

    [Fact]
    public void Project_ResolvesKeyByEnvName_NeverStoresNameAsKey() {
        var result = ConnectionProfile.Project(Ref(apiKeyEnv: "ALICE_API_KEY"), name => name == "ALICE_API_KEY" ? "sk-secret-value" : null);

        result.Success.Should().BeTrue();
        var config = RequireConfig(result);
        config.ApiKey.Should().Be("sk-secret-value", "密钥取环境变量值");
        config.ApiKey.Should().NotContain("ALICE_API_KEY", "配置里绝不出现环境变量名冒充密钥，更不落明文到 ModelRef");
    }

    [Fact]
    public void Project_UnsetEnvKey_TreatedAsEmptyString() {
        var result = ConnectionProfile.Project(Ref(apiKeyEnv: "MISSING_KEY"), _ => null);

        result.Success.Should().BeTrue("免校验反向代理允许空密钥值");
        RequireConfig(result).ApiKey.Should().BeEmpty();
    }

    [Fact]
    public void Project_InvalidEndpoint_FailsClosed() {
        var result = ConnectionProfile.Project(Ref(endpoint: "not-a-url"), _ => "sk-test");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("http(s)://", "非法端点须给修复指引");
    }

    [Fact]
    public void Project_MissingProvider_FailsClosed() {
        var result = ConnectionProfile.Project(Ref(provider: ""), _ => "sk-test");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("provider");
    }

    [Fact]
    public void Project_MissingApiKeyEnv_FailsClosed() {
        var result = ConnectionProfile.Project(Ref(apiKeyEnv: ""), _ => "sk-test");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("api_key_env", "必填且只存环境变量名，不给明文后门");
    }

    [Fact]
    public void Project_NullModelRef_FailsClosed() {
        var result = ConnectionProfile.Project(null, _ => "sk-test");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("ModelRef");
    }

    [Fact]
    public void Project_EachMemberGetsOwnModelAndEndpoint() {
        var alice = ConnectionProfile.Project(Ref(modelId: "deepseek-chat", endpoint: "http://127.0.0.1:8001/v1"), _ => "k1");
        var bob = ConnectionProfile.Project(Ref(modelId: "glm-5", endpoint: "http://127.0.0.1:8002/v1"), _ => "k2");

        RequireConfig(alice).ModelId.Should().Be("deepseek-chat");
        RequireConfig(bob).ModelId.Should().Be("glm-5", "不同成员可接不同模型");
        RequireConfig(alice).Endpoint.Should().NotBe(RequireConfig(bob).Endpoint, "不同成员可接不同端口");
    }
}
