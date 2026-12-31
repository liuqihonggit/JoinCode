namespace JoinCode.Tests.Guard;

/// <summary>
/// 自定义供应商档案与连接测试（ADR 0255）核心规则 — 校验/规范化、vendors.yml 与 auth.yml 落盘、
/// 投影进 settings 最低优先级，以及按协议探测模型列表的分类结果。
/// </summary>
public class VendorProfileStoreTests {
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "jcc_vendor_store_test", ".jcc");
    private static readonly AppDataPaths Paths = AppDataPaths.CreateForTest(appDataFolder: Root);

    private static VendorProfileInput Input(
        string vendor = "my-deepseek",
        string protocol = "openai_compatible",
        string endpoint = "https://api.deepseek.com",
        string model = "deepseek-chat",
        string effort = "high",
        string apiKey = "sk-custom-123") => new() {
        Vendor = vendor,
        Protocol = protocol,
        Endpoint = endpoint,
        Model = model,
        Effort = effort,
        ApiKey = SecretString.From(apiKey),
    };

    /// <summary>保存 → 落盘 vendors.yml 与 auth.yml → 目录能查回且密钥可解密；移除同步清理两处。</summary>
    [Fact]
    public async Task Save_Should_PersistDefinitionAndSecret_AndRemoveShouldCleanBoth() {
        await using var fs = new InMemoryFileSystem();

        var saved = await VendorProfileStore.SaveCustomAsync(fs, Input(), Paths, CancellationToken.None);

        saved.Vendor.Should().Be("my-deepseek");
        saved.Protocol.Should().Be("openai-compatible");
        saved.Endpoint.Should().Be("https://api.deepseek.com");
        saved.Model.Should().Be("deepseek-chat");
        saved.Effort.Should().Be("high");
        saved.ApiKeyEnvVar.Should().Be("MY_DEEPSEEK_API_KEY");
        saved.IsPreset.Should().BeFalse();
        fs.FileExists(VendorProfileStore.GetVendorsFilePath(Paths)).Should().BeTrue();
        (await fs.ReadAllTextAsync(Paths.AuthFilePath, CancellationToken.None)).Should().Contain("my-deepseek");

        var catalog = await VendorProfileStore.LoadCatalogAsync(fs, Paths, CancellationToken.None);
        catalog.TryGet("MY-DEEPSEEK").Should().NotBeNull("供应商名大小写不敏感");
        catalog.Custom.Should().ContainSingle();
        (await VendorProfileStore.ResolveApiKeyAsync(saved, fs, Paths, CancellationToken.None))
            .Should().Be("sk-custom-123");

        (await VendorProfileStore.RemoveCustomAsync(fs, "my-deepseek", Paths, CancellationToken.None)).Should().BeTrue();
        (await VendorProfileStore.LoadCustomAsync(fs, Paths, CancellationToken.None)).Should().BeEmpty();
        (await ConfigLoader.LoadStoredApiKeyAsync("my-deepseek", fs, CancellationToken.None, Paths)).Should().BeEmpty();
        (await VendorProfileStore.RemoveCustomAsync(fs, "my-deepseek", Paths, CancellationToken.None)).Should().BeFalse();
    }

    /// <summary>非法输入一律抛面向用户的校验异常，且不写任何文件。</summary>
    [Fact]
    public async Task Save_Should_RejectInvalidInput_WithoutTouchingFiles() {
        await using var fs = new InMemoryFileSystem();
        var ct = CancellationToken.None;

        var cases = new (VendorProfileInput Input, string Expected)[] {
            (Input(vendor: "deepseek"), "内置预设"),
            (Input(vendor: "list"), "保留字"),
            (Input(vendor: "Bad Name"), "不合法"),
            (Input(protocol: "hub"), "保留值"),
            (Input(protocol: "soap"), "不支持的协议"),
            (Input(endpoint: "api.example.com/v1"), "http(s)"),
            (Input(model: " "), "模型名称"),
            (Input(apiKey: ""), "API Key 不能为空"),
        };
        foreach (var (input, expected) in cases) {
            var act = () => VendorProfileStore.SaveCustomAsync(fs, input, Paths, ct);
            await act.Should().ThrowAsync<VendorValidationException>().WithMessage($"*{expected}*");
        }
        fs.FileExists(VendorProfileStore.GetVendorsFilePath(Paths)).Should().BeFalse();
    }

    /// <summary>内置预设不可删除；不存在返回 false。</summary>
    [Fact]
    public async Task Remove_Should_RejectPreset_AndReturnFalseWhenMissing() {
        await using var fs = new InMemoryFileSystem();
        var ct = CancellationToken.None;

        var act = () => VendorProfileStore.RemoveCustomAsync(fs, "openai", Paths, ct);
        await act.Should().ThrowAsync<VendorValidationException>().WithMessage("*内置预设*");
        (await VendorProfileStore.RemoveCustomAsync(fs, "nobody", Paths, ct)).Should().BeFalse();
    }

    /// <summary>vendors.yml 投影为最低优先级：settings.yml 显式写的端点/模型覆盖它，未写字段沿用档案。</summary>
    [Fact]
    public async Task MergeCustomVendors_Should_ProjectAsLowestPriority() {
        await using var fs = new InMemoryFileSystem();
        var ct = CancellationToken.None;
        await VendorProfileStore.SaveCustomAsync(fs, Input(), Paths, ct);

        var merged = await VendorProfileStore.MergeCustomVendorsAsync(
            fs, Paths.JccDirectory, new SettingsJson(), ct);

        merged.Should().NotBeNull();
        var projected = merged!.Vendor["my-deepseek"];
        projected.Protocol.Should().Be("openai-compatible");
        projected.Endpoint.Should().Be("https://api.deepseek.com");
        projected.Model.Should().Be("deepseek-chat");
        projected.Models.Should().ContainSingle(m => m.Id == "deepseek-chat");

        var overridden = await VendorProfileStore.MergeCustomVendorsAsync(
            fs, Paths.JccDirectory,
            new SettingsJson { Vendor = new Dictionary<string, ProfileSettings> {
                ["my-deepseek"] = new() { Endpoint = "https://mirror.example.com/v1" },
            } }, ct);
        overridden.Should().NotBeNull();
        overridden!.Vendor["my-deepseek"].Endpoint.Should().Be("https://mirror.example.com/v1");
        overridden.Vendor["my-deepseek"].Model.Should().Be("deepseek-chat", "未覆盖字段保留 vendors.yml 档案");
    }

    /// <summary>连接测试：200 + data[].id → ok 并列出模型，模型不在列表时追加提醒。</summary>
    [Fact]
    public async Task Tester_Should_ReportOkWithModels_AndWarnMissingModel() {
        using var handler = new StubHandler(HttpStatusCode.OK, """{"data":[{"id":"deepseek-chat"},{"id":"deepseek-reasoner"}]}""");
        var tester = new VendorConnectionTester { HandlerFactory = () => handler };

        var result = await tester.TestAsync(new VendorConnectionTestRequest {
            Vendor = "my-deepseek",
            Protocol = "openai-compatible",
            Endpoint = "https://api.deepseek.com",
            Model = "deepseek-chat",
            ApiKey = "sk-test",
        }, CancellationToken.None);

        result.Success.Should().BeTrue(result.Message);
        result.Status.Should().Be("ok");
        result.HttpStatus.Should().Be(200);
        result.TestUrl.Should().Be("https://api.deepseek.com/v1/models");
        result.Models.Should().BeEquivalentTo(["deepseek-chat", "deepseek-reasoner"]);
        result.Message.Should().NotContain("不在返回的模型列表");

        var missing = await tester.TestAsync(new VendorConnectionTestRequest {
            Vendor = "my-deepseek",
            Protocol = "openai-compatible",
            Endpoint = "https://api.deepseek.com",
            Model = "no-such-model",
            ApiKey = "sk-test",
        }, CancellationToken.None);
        missing.Success.Should().BeTrue();
        missing.Message.Should().Contain("不在返回的模型列表");
    }

    /// <summary>连接测试失败分类：401 认证失败、404 接口不存在、缺 Key 不发请求；协议头按协议分派。</summary>
    [Fact]
    public async Task Tester_Should_ClassifyFailures_AndPickAuthHeaderByProtocol() {
        var ct = CancellationToken.None;
        var unauthorized = new VendorConnectionTester {
            HandlerFactory = () => new StubHandler(HttpStatusCode.Unauthorized, """{"error":"invalid"}"""),
        };
        var fail401 = await unauthorized.TestAsync(new VendorConnectionTestRequest {
            Protocol = "openai-compatible", Endpoint = "https://api.example.com/v1", ApiKey = "sk-bad",
        }, ct);
        fail401.Success.Should().BeFalse();
        fail401.Status.Should().Be("unauthorized");
        fail401.HttpStatus.Should().Be(401);

        using var anthropic = new StubHandler(HttpStatusCode.OK, """{"data":[{"id":"claude-sonnet"}]}""");
        var claude = new VendorConnectionTester { HandlerFactory = () => anthropic };
        var ok = await claude.TestAsync(new VendorConnectionTestRequest {
            Protocol = "claude", Endpoint = "https://api.anthropic.com", Model = "claude-sonnet", ApiKey = "sk-ant",
        }, ct);
        ok.Success.Should().BeTrue(ok.Message);
        ok.TestUrl.Should().Be("https://api.anthropic.com/v1/models");
        anthropic.LastRequest.Should().NotBeNull();
        anthropic.LastRequest!.Headers.TryGetValues("x-api-key", out var keys).Should().BeTrue();
        keys!.Should().Contain("sk-ant");

        var anonymous = new VendorConnectionTester { HandlerFactory = () => anthropic };
        var missing = await anonymous.TestAsync(new VendorConnectionTestRequest {
            Protocol = "openai-compatible", Endpoint = "https://api.example.com/v1", ApiKey = "",
        }, ct);
        missing.Status.Should().Be("missing_api_key");
        missing.Message.Should().Contain("缺少 API Key");
    }

    /// <summary>模型列表 URL 推导：已含版本段不再补 /v1，chat/completions 后缀被剥离，Azure 走 openai/models。</summary>
    [Fact]
    public void BuildModelsUrl_Should_JoinByProtocol() {
        VendorConnectionTester.BuildModelsUrl("https://api.deepseek.com", ProtocolKind.OpenAiCompatible)
            .Should().Be("https://api.deepseek.com/v1/models");
        VendorConnectionTester.BuildModelsUrl("https://open.bigmodel.cn/api/paas/v4", ProtocolKind.OpenAiCompatible)
            .Should().Be("https://open.bigmodel.cn/api/paas/v4/models");
        VendorConnectionTester.BuildModelsUrl("https://api.example.com/v1/chat/completions", ProtocolKind.OpenAiCompatible)
            .Should().Be("https://api.example.com/v1/models");
        VendorConnectionTester.BuildModelsUrl("https://res.openai.azure.com", ProtocolKind.Azure)
            .Should().Be("https://res.openai.azure.com/openai/models?api-version=2024-02-01");
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler {
        internal HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }
}
