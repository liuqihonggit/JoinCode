namespace JoinCode.Gui.Tests.WebHost;

/// <summary>
/// TASK066 C8 <c>sessionReferenceResolver/candidates</c> + <c>credentials/*</c> + <c>llm/discoverModels</c> 测试：
/// @ 菜单列出同工作区会话（mention/label/时间），模型页密钥写入/移除走共享 auth.yml，
/// 模型发现按协议推导端点与鉴权头。
/// </summary>
public sealed class DshReferenceAndCredentialsTests {
    private const string SessionsDir = "/test/sessions";
    private const string JournalDir = "/test/dsh_journal";
    private static readonly string AppDataFolder = Path.Combine(Path.GetTempPath(), "jcc_ref_cred_test", ".jcc");
    private static readonly string AuthPath = Path.Combine(AppDataFolder, "auth.yml");
    private static readonly string WorkA = Path.Combine(Path.GetTempPath(), "jcc_ref_test", "work_a");
    private static readonly string WorkB = Path.Combine(Path.GetTempPath(), "jcc_ref_test", "work_b");

    /// <summary>建一个带真实转录与事件日志的宿主服务与分发器（模型目录注入 deepseek 供应商）</summary>
    private static async Task<(DshHostServices Services, DshRpcDispatcher Dispatcher, State.TranscriptService Transcripts)> CreateHostAsync(IFileSystem fs) {
        var transcripts = new State.TranscriptService(fs, SessionsDir);
        var services = new DshHostServices(
            fs,
            "/test/dsh-workspaces.json",
            JournalDir,
            appDataPaths: AppDataPaths.CreateForTest(appDataFolder: AppDataFolder));
        services.Sessions.AttachTranscripts(transcripts);
        services.Credentials.ReadEnvironment = _ => null;
        services.Models.AttachEngine("deepseek", "deepseek-chat", new Dictionary<string, IReadOnlyList<string>> {
            ["deepseek"] = ["deepseek-chat"],
        });
        await services.Settings.InitializeAsync(CancellationToken.None);
        return (services, new DshRpcDispatcher(services), transcripts);
    }

    private static JsonElement Args<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo) =>
        JsonSerializer.SerializeToElement(value, typeInfo);

    /// <summary>断言成功并取出 value 反序列化（失败时打印网关错误）</summary>
    private static TValue ReadValue<TValue>(DshRpcResult result, System.Text.Json.Serialization.Metadata.JsonTypeInfo<TValue> typeInfo) {
        result.Ok.Should().BeTrue(result.Error?.Message);
        result.Value.HasValue.Should().BeTrue("成功结果必须带 value");
        var value = JsonSerializer.Deserialize(result.Value.GetValueOrDefault(), typeInfo);
        return value ?? throw new InvalidOperationException($"无法反序列化 {typeof(TValue).Name}");
    }

    /// <summary>建一个会话实体（含工作目录与创建时间）</summary>
    private static Task AddSessionAsync(State.TranscriptService transcripts, string sessionId, string cwd, DateTime? createdAt = null) =>
        transcripts.EnsureSessionAsync(SessionId.From(sessionId), new SessionInfo {
            Id = sessionId,
            ProjectPath = cwd,
            CreatedAt = createdAt ?? DateTime.UtcNow,
        }, CancellationToken.None);

    [Fact]
    public async Task Candidates_ListsMatchingSessionsWithMentionAndWorkspaceFlag() {
        await using var fs = new InMemoryFileSystem();
        var (_, dispatcher, transcripts) = await CreateHostAsync(fs);
        await AddSessionAsync(transcripts, "current", WorkA);
        await AddSessionAsync(transcripts, "s1", WorkA, new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc));
        await AddSessionAsync(transcripts, "s2", WorkB, new DateTime(2026, 5, 2, 12, 0, 0, DateTimeKind.Utc));
        await transcripts.SaveCustomTitleAsync(SessionId.From("s1"), "修复登录", CancellationToken.None);

        var result = await dispatcher.HandleAsync(
            "sessionReferenceResolver/candidates",
            Args(new DshSessionReferenceCandidatesArgs { AgentId = "current", Query = "登录" }, DshJsonContext.Default.DshSessionReferenceCandidatesArgs));

        var candidates = ReadValue(result, DshJsonContext.Default.ListDshSessionReferenceCandidate);
        candidates.Should().ContainSingle();
        var candidate = candidates[0];
        candidate.SessionId.Should().Be("s1");
        candidate.Label.Should().Be("修复登录");
        candidate.DisplayTitle.Should().Be("修复登录");
        candidate.Mention.Should().Be("@修复登录");
        candidate.Cwd.Should().Be(WorkA);
        candidate.SameWorkspace.Should().BeTrue();
        candidate.CreatedAt.Should().Be(new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task Candidates_EmptyQueryExcludesCurrentSessionAndOrdersSameWorkspaceFirst() {
        await using var fs = new InMemoryFileSystem();
        var (_, dispatcher, transcripts) = await CreateHostAsync(fs);
        await AddSessionAsync(transcripts, "current", WorkA);
        await AddSessionAsync(transcripts, "other", WorkB, new DateTime(2026, 5, 3, 0, 0, 0, DateTimeKind.Utc));
        await AddSessionAsync(transcripts, "same", WorkA, new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        await transcripts.SaveCustomTitleAsync(SessionId.From("other"), "另一个会话", CancellationToken.None);

        var result = await dispatcher.HandleAsync(
            "sessionReferenceResolver/candidates",
            Args(new DshSessionReferenceCandidatesArgs { AgentId = "current" }, DshJsonContext.Default.DshSessionReferenceCandidatesArgs));

        var candidates = ReadValue(result, DshJsonContext.Default.ListDshSessionReferenceCandidate);
        candidates.Select(candidate => candidate.SessionId).Should().Equal("same", "other");
        candidates[0].SameWorkspace.Should().BeTrue();
        candidates[1].SameWorkspace.Should().BeFalse();
        candidates[0].DisplayTitle.Should().BeNull();
        candidates[0].Label.Should().Be("same");
    }

    [Fact]
    public async Task Candidates_UnknownAgentReturnsContextNotFound() {
        await using var fs = new InMemoryFileSystem();
        var (_, dispatcher, _) = await CreateHostAsync(fs);

        var result = await dispatcher.HandleAsync(
            "sessionReferenceResolver/candidates",
            Args(new DshSessionReferenceCandidatesArgs { AgentId = "missing", Query = "x" }, DshJsonContext.Default.DshSessionReferenceCandidatesArgs));

        result.Ok.Should().BeFalse();
        result.Error?.Code.Should().Be("gateway/context-not-found");
        result.Error?.Message.Should().Contain("missing");
    }

    [Fact]
    public async Task CredentialsSet_StoresUnderProviderKeyAndDescribeReportsConfigured() {
        await using var fs = new InMemoryFileSystem();
        var (_, dispatcher, _) = await CreateHostAsync(fs);

        var set = await dispatcher.HandleAsync(
            "credentials/set",
            Args(new DshCredentialsSetArgs { Ref = "DEEPSEEK_API_KEY", Value = "sk-gui-secret" }, DshJsonContext.Default.DshCredentialsSetArgs));
        set.Ok.Should().BeTrue(set.Error?.Message);

        var authJson = ConfigTextFormat.ToJson(AuthPath, await fs.ReadAllTextAsync(AuthPath));
        authJson.Should().Contain("\"deepseek\"", "密钥按引擎供应商键写入共享 auth.yml");
        if (OperatingSystem.IsWindows()) {
            authJson.Should().NotContain("sk-gui-secret", "Windows 落盘必须 DPAPI 加密");
        } else {
            authJson.Should().Contain("sk-gui-secret", "非 Windows 无 DPAPI，ApiKeyProtector 降级明文落盘");
        }

        var describe = await dispatcher.HandleAsync(
            "credentials/describe",
            Args(new DshCredentialsDescribeArgs { Refs = ["DEEPSEEK_API_KEY", "UNKNOWN_API_KEY"] }, DshJsonContext.Default.DshCredentialsDescribeArgs));
        var states = ReadValue(describe, DshJsonContext.Default.DictionaryStringDshCredentialState);
        states["DEEPSEEK_API_KEY"].Configured.Should().BeTrue();
        states["DEEPSEEK_API_KEY"].Source.Should().Be("stored");
        states["DEEPSEEK_API_KEY"].Writable.Should().BeTrue();
        states["UNKNOWN_API_KEY"].Configured.Should().BeFalse();
        states["UNKNOWN_API_KEY"].Writable.Should().BeFalse();
    }

    [Fact]
    public async Task CredentialsUnset_RemovesStoredKeyAndRejectsUnknownRef() {
        await using var fs = new InMemoryFileSystem();
        var (_, dispatcher, _) = await CreateHostAsync(fs);
        await dispatcher.HandleAsync(
            "credentials/set",
            Args(new DshCredentialsSetArgs { Ref = "DEEPSEEK_API_KEY", Value = "sk-to-remove" }, DshJsonContext.Default.DshCredentialsSetArgs));

        var unset = await dispatcher.HandleAsync(
            "credentials/unset",
            Args(new DshCredentialsUnsetArgs { Ref = "DEEPSEEK_API_KEY" }, DshJsonContext.Default.DshCredentialsUnsetArgs));
        unset.Ok.Should().BeTrue(unset.Error?.Message);

        var describe = await dispatcher.HandleAsync(
            "credentials/describe",
            Args(new DshCredentialsDescribeArgs { Refs = ["DEEPSEEK_API_KEY"] }, DshJsonContext.Default.DshCredentialsDescribeArgs));
        var states = ReadValue(describe, DshJsonContext.Default.DictionaryStringDshCredentialState);
        states["DEEPSEEK_API_KEY"].Configured.Should().BeFalse();

        var rejected = await dispatcher.HandleAsync(
            "credentials/unset",
            Args(new DshCredentialsUnsetArgs { Ref = "NOT_A_ROUTE" }, DshJsonContext.Default.DshCredentialsUnsetArgs));
        rejected.Ok.Should().BeFalse();
        rejected.Error?.Code.Should().Be("credentials/rejected");
        rejected.Error?.Message.Should().Contain("DEEPSEEK_API_KEY");
    }

    [Fact]
    public async Task CredentialsUnset_EnvironmentKeyWinsEvenWhenStoredKeyExists() {
        await using var fs = new InMemoryFileSystem();
        var (services, dispatcher, _) = await CreateHostAsync(fs);
        await dispatcher.HandleAsync(
            "credentials/set",
            Args(new DshCredentialsSetArgs { Ref = "DEEPSEEK_API_KEY", Value = "sk-stored-shadowed" }, DshJsonContext.Default.DshCredentialsSetArgs));
        services.Credentials.ReadEnvironment = name => name == "DEEPSEEK_API_KEY" ? "sk-from-env" : null;

        var unset = await dispatcher.HandleAsync(
            "credentials/unset",
            Args(new DshCredentialsUnsetArgs { Ref = "DEEPSEEK_API_KEY" }, DshJsonContext.Default.DshCredentialsUnsetArgs));

        unset.Ok.Should().BeFalse("环境变量遮蔽已存密钥，删除已存密钥也不会改变生效密钥");
        unset.Error?.Code.Should().Be("credentials/rejected");
        unset.Error?.Message.Should().Contain("DEEPSEEK_API_KEY");
        var authJson = ConfigTextFormat.ToJson(AuthPath, await fs.ReadAllTextAsync(AuthPath));
        authJson.Should().Contain("\"deepseek\"", "拒绝移除时不得改动已存密钥");
    }

    [Fact]
    public async Task CredentialsDescribe_ReportsEnvironmentSourcedKey() {
        await using var fs = new InMemoryFileSystem();
        var (services, dispatcher, _) = await CreateHostAsync(fs);
        services.Credentials.ReadEnvironment = name => name == "DEEPSEEK_API_KEY" ? "sk-from-env" : null;

        var describe = await dispatcher.HandleAsync(
            "credentials/describe",
            Args(new DshCredentialsDescribeArgs { Refs = ["DEEPSEEK_API_KEY"] }, DshJsonContext.Default.DshCredentialsDescribeArgs));

        var states = ReadValue(describe, DshJsonContext.Default.DictionaryStringDshCredentialState);
        states["DEEPSEEK_API_KEY"].Configured.Should().BeTrue();
        states["DEEPSEEK_API_KEY"].Source.Should().Be("env");
    }

    [Fact]
    public async Task DiscoverModels_OpenAiProtocolUsesBearersAndMapsContextLength() {
        await using var fs = new InMemoryFileSystem();
        var (services, dispatcher, _) = await CreateHostAsync(fs);
        using var handler = new RecordingHandler("""
            {"data":[{"id":"m1","context_length":128000},{"id":"m2","name":"模型二"}]}
            """);
        services.Discovery.HandlerFactory = () => handler;

        var result = await dispatcher.HandleAsync(
            "llm/discoverModels",
            Args(new DshDiscoverModelsArgs {
                SettingsNs = "",
                Request = new DshModelDiscoveryRequest {
                    BaseUrl = "https://api.example.com/v1",
                    Api = "openai-completions",
                    ApiKey = "sk-discover",
                },
            }, DshJsonContext.Default.DshDiscoverModelsArgs));

        var models = ReadValue(result, DshJsonContext.Default.ListDshDiscoveredModel);
        handler.RequestUri.Should().Be("https://api.example.com/v1/models");
        handler.Authorization.Should().Be("Bearer sk-discover");
        handler.AnthropicVersion.Should().BeNull();

        models.Should().HaveCount(2);
        models[0].Id.Should().Be("m1");
        models[0].ContextWindow.Should().Be(128000);
        models[0].Name.Should().BeNull();
        models[1].Name.Should().Be("模型二");
    }

    [Fact]
    public async Task DiscoverModels_AnthropicProtocolUsesApiKeyHeaderAndStoredCredential() {
        await using var fs = new InMemoryFileSystem();
        var (services, dispatcher, _) = await CreateHostAsync(fs);
        await dispatcher.HandleAsync(
            "credentials/set",
            Args(new DshCredentialsSetArgs { Ref = "DEEPSEEK_API_KEY", Value = "sk-stored" }, DshJsonContext.Default.DshCredentialsSetArgs));
        using var handler = new RecordingHandler("""
            {"data":[{"id":"claude-x","display_name":"Claude X","max_tokens":8192}]}
            """);
        services.Discovery.HandlerFactory = () => handler;

        var result = await dispatcher.HandleAsync(
            "llm/discoverModels",
            Args(new DshDiscoverModelsArgs {
                Request = new DshModelDiscoveryRequest {
                    Provider = "deepseek",
                    BaseUrl = "https://api.anthropic.com",
                    Api = "anthropic-messages",
                },
            }, DshJsonContext.Default.DshDiscoverModelsArgs));

        var models = ReadValue(result, DshJsonContext.Default.ListDshDiscoveredModel);
        handler.RequestUri.Should().Be("https://api.anthropic.com/v1/models");
        handler.ApiKeyHeader.Should().Be("sk-stored");
        handler.Authorization.Should().BeNull();
        handler.AnthropicVersion.Should().Be("2023-06-01");

        models.Should().ContainSingle();
        models[0].Id.Should().Be("claude-x");
        models[0].Name.Should().Be("Claude X");
        models[0].MaxTokens.Should().Be(8192);
    }

    [Fact]
    public async Task DiscoverModels_WithoutBaseUrlReturnsGuidance() {
        await using var fs = new InMemoryFileSystem();
        var (_, dispatcher, _) = await CreateHostAsync(fs);

        var result = await dispatcher.HandleAsync(
            "llm/discoverModels",
            Args(new DshDiscoverModelsArgs { Request = new DshModelDiscoveryRequest { Provider = "deepseek" } }, DshJsonContext.Default.DshDiscoverModelsArgs));

        result.Ok.Should().BeFalse();
        result.Error?.Code.Should().Be("llm/discoverModels-rejected");
        result.Error?.Message.Should().Contain("baseURL");
    }

    /// <summary>登录引导目录：按供应商给出官网注册网址、默认接入点与手改文件说明。</summary>
    [Fact]
    public async Task LoginGuideCatalog_ListsVendorsWithSignupUrlsAndEndpointFiles() {
        await using var fs = new InMemoryFileSystem();
        var (_, dispatcher, _) = await CreateHostAsync(fs);

        var result = await dispatcher.HandleAsync("loginGuide/catalog", default);
        result.Ok.Should().BeTrue(result.Error?.Message);
        var catalog = JsonSerializer.Deserialize(result.Value.GetValueOrDefault(), DshJsonContext.Default.DshLoginGuideView)
            ?? throw new InvalidOperationException("登录引导目录反序列化失败");

        catalog.Enabled.Should().BeTrue();
        catalog.OpenBrowser.Should().BeTrue();
        catalog.Vendors.Should().HaveCount(7);
        var deepseek = catalog.Vendors.Single(v => v.Vendor == "deepseek");
        deepseek.DisplayName.Should().Be("DeepSeek");
        deepseek.SignupUrl.Should().Be("https://platform.deepseek.com/api_keys");
        deepseek.DefaultEndpoint.Should().Be("https://api.deepseek.com");
        deepseek.ApiKeyRef.Should().Be("DEEPSEEK_API_KEY");
        deepseek.EndpointOverrideText.Should().Contain("vendor.deepseek.endpoint");
        deepseek.EndpointOverrideText.Should().Contain("settings.yml");
        catalog.Vendors.Single(v => v.Vendor == "openai").SignupUrl
            .Should().Be("https://platform.openai.com/api-keys");
        catalog.Vendors.Single(v => v.Vendor == "azure").DefaultEndpoint.Should().BeNull();
    }

    /// <summary>保存密钥后登录引导目录立即反映已配置状态。</summary>
    [Fact]
    public async Task LoginGuideCatalog_ReflectsConfiguredStateAfterCredentialsSet() {
        await using var fs = new InMemoryFileSystem();
        var (_, dispatcher, _) = await CreateHostAsync(fs);
        var setArgs = JsonSerializer.SerializeToElement(
            new DshCredentialsSetArgs { Ref = "DEEPSEEK_API_KEY", Value = "sk-guide-test" },
            DshJsonContext.Default.DshCredentialsSetArgs);

        var setResult = await dispatcher.HandleAsync("credentials/set", setArgs);
        setResult.Ok.Should().BeTrue(setResult.Error?.Message);
        var result = await dispatcher.HandleAsync("loginGuide/catalog", default);
        var catalog = JsonSerializer.Deserialize(result.Value.GetValueOrDefault(), DshJsonContext.Default.DshLoginGuideView)
            ?? throw new InvalidOperationException("登录引导目录反序列化失败");

        var deepseek = catalog.Vendors.Single(v => v.Vendor == "deepseek");
        deepseek.Configured.Should().BeTrue();
        deepseek.CredentialSource.Should().Be("stored");
        deepseek.Writable.Should().BeTrue();
    }

    /// <summary>登录引导脚本独立注入 index.html（幂等，不改第三方构建产物）。</summary>
    [Fact]
    public void InjectLoginGuideUi_InsertsBeforeBodyCloseAndIsIdempotent() {
        const string html = "<html><body>app</body></html>";
        var injected = DshWebHost.InjectLoginGuideUi(System.Text.Encoding.UTF8.GetBytes(html));
        var text = System.Text.Encoding.UTF8.GetString(injected);
        text.Should().Contain(DshLoginGuideUi.ScriptTag);
        text.Should().Contain(DshLoginGuideUi.InjectionMarker);
        DshWebHost.InjectLoginGuideUi(injected).Should().Equal(injected);
    }

    /// <summary>开关关闭二值对照 — 登录引导 RPC 明确拒绝，不注入任何引导数据。</summary>
    [Fact]
    public async Task LoginGuideDisabled_ReturnsExplicitFailure() {
        var previous = Environment.GetEnvironmentVariable("JCC_LOGIN_GUIDE");
        Environment.SetEnvironmentVariable("JCC_LOGIN_GUIDE", "false");
        try {
            await using var fs = new InMemoryFileSystem();
            var (_, dispatcher, _) = await CreateHostAsync(fs);
            var result = await dispatcher.HandleAsync("loginGuide/catalog", default);
            result.Ok.Should().BeFalse();
            result.Error?.Code.Should().Be("loginGuide/disabled");
        } finally {
            Environment.SetEnvironmentVariable("JCC_LOGIN_GUIDE", previous);
        }
    }

    // === 自定义供应商 RPC（ADR 0255）：vendors/save|test|remove|activate 与 TUI 共享档案层 ===

    private static DshVendorSaveArgs CustomSaveArgs() => new() {
        Vendor = "my-deepseek",
        Protocol = "openai-compatible",
        Endpoint = "https://api.deepseek.com",
        Model = "deepseek-chat",
        Effort = "high",
        ApiKey = "sk-custom-test",
    };

    /// <summary>开启：vendors/save 落盘并进入登录引导目录，vendors/remove 清理；预设拒绝删除。</summary>
    [Fact]
    public async Task VendorsSave_WhenEnabled_PersistsAndCatalogShowsCustomProfile() {
        await using var fs = new InMemoryFileSystem();
        var (_, dispatcher, _) = await CreateHostAsync(fs);

        var saveResult = await dispatcher.HandleAsync("vendors/save",
            Args(CustomSaveArgs(), DshJsonContext.Default.DshVendorSaveArgs));
        saveResult.Ok.Should().BeTrue(saveResult.Error?.Message);
        fs.FileExists(VendorProfileStore.GetVendorsFilePath(AppDataPaths.CreateForTest(appDataFolder: AppDataFolder))).Should().BeTrue();

        var catalogResult = await dispatcher.HandleAsync("loginGuide/catalog", default);
        var catalog = ReadValue(catalogResult, DshJsonContext.Default.DshLoginGuideView);
        var custom = catalog.Vendors.Should().ContainSingle(v => v.Vendor == "my-deepseek").Subject;
        custom.IsCustom.Should().BeTrue();
        custom.Editable.Should().BeTrue();
        custom.Protocol.Should().Be("openai-compatible");
        custom.Model.Should().Be("deepseek-chat");
        custom.Effort.Should().Be("high");
        custom.DefaultEndpoint.Should().Be("https://api.deepseek.com");
        custom.Configured.Should().BeTrue("保存时已把 API Key 写入 auth.yml");
        catalog.CustomVendorEnabled.Should().BeTrue();
        catalog.TestConnectionEnabled.Should().BeTrue();

        var removeResult = await dispatcher.HandleAsync("vendors/remove",
            Args(new DshVendorRemoveArgs { Vendor = "my-deepseek" }, DshJsonContext.Default.DshVendorRemoveArgs));
        removeResult.Ok.Should().BeTrue(removeResult.Error?.Message);

        var presetResult = await dispatcher.HandleAsync("vendors/remove",
            Args(new DshVendorRemoveArgs { Vendor = "openai" }, DshJsonContext.Default.DshVendorRemoveArgs));
        presetResult.Ok.Should().BeFalse();
        presetResult.Error?.Code.Should().Be("vendors/rejected");
        presetResult.Error?.Message.Should().Contain("内置预设");
    }

    /// <summary>开关关闭二值对照 — vendors/* 明确拒绝，vendors 不落盘；总开关关闭时目录不列出自定义项。</summary>
    [Fact]
    public async Task Vendors_WhenCustomVendorSwitchOff_ReturnsDisabledAndWritesNothing() {
        var previous = Environment.GetEnvironmentVariable("JCC_CUSTOM_VENDOR");
        Environment.SetEnvironmentVariable("JCC_CUSTOM_VENDOR", "false");
        try {
            await using var fs = new InMemoryFileSystem();
            var (_, dispatcher, _) = await CreateHostAsync(fs);

            var saveResult = await dispatcher.HandleAsync("vendors/save",
                Args(CustomSaveArgs(), DshJsonContext.Default.DshVendorSaveArgs));
            saveResult.Ok.Should().BeFalse();
            saveResult.Error?.Code.Should().Be("vendors/disabled");
            fs.FileExists(VendorProfileStore.GetVendorsFilePath(AppDataPaths.CreateForTest(appDataFolder: AppDataFolder))).Should().BeFalse();

            var catalog = ReadValue(await dispatcher.HandleAsync("loginGuide/catalog", default), DshJsonContext.Default.DshLoginGuideView);
            catalog.CustomVendorEnabled.Should().BeFalse();
            catalog.Vendors.Should().NotContain(v => v.IsCustom);
        } finally {
            Environment.SetEnvironmentVariable("JCC_CUSTOM_VENDOR", previous);
        }
    }

    /// <summary>连接测试子开关关闭 → vendors/test 明确拒绝且不发起任何 HTTP 探测。</summary>
    [Fact]
    public async Task VendorsTest_WhenTestSwitchOff_FailsWithTestDisabled() {
        var previous = Environment.GetEnvironmentVariable("JCC_CUSTOM_VENDOR_TEST");
        Environment.SetEnvironmentVariable("JCC_CUSTOM_VENDOR_TEST", "false");
        try {
            await using var fs = new InMemoryFileSystem();
            var (services, dispatcher, _) = await CreateHostAsync(fs);
            var probed = false;
            using var handler = new RecordingHandler("""{"data":[]}""");
            services.LoginGuide.TesterHandlerFactory = () => { probed = true; return handler; };

            var result = await dispatcher.HandleAsync("vendors/test",
                Args(new DshVendorTestArgs { Vendor = "my-deepseek", Protocol = "openai-compatible", Endpoint = "https://api.deepseek.com", ApiKey = "sk-x" },
                    DshJsonContext.Default.DshVendorTestArgs));

            result.Ok.Should().BeFalse();
            result.Error?.Code.Should().Be("vendors/test-disabled");
            probed.Should().BeFalse("测试连接关闭时不得发起探测");
        } finally {
            Environment.SetEnvironmentVariable("JCC_CUSTOM_VENDOR_TEST", previous);
        }
    }

    /// <summary>连接测试开启：按表单值走共享探测实现，返回模型清单并回放请求头。</summary>
    [Fact]
    public async Task VendorsTest_WhenEnabled_ProbesConfiguredEndpointAndReturnsModels() {
        await using var fs = new InMemoryFileSystem();
        var (services, dispatcher, _) = await CreateHostAsync(fs);
        using var handler = new RecordingHandler("""{"data":[{"id":"deepseek-chat"}]}""");
        services.LoginGuide.TesterHandlerFactory = () => handler;

        var result = await dispatcher.HandleAsync("vendors/test",
            Args(new DshVendorTestArgs { Vendor = "my-deepseek", Protocol = "openai-compatible", Endpoint = "https://api.deepseek.com", Model = "deepseek-chat", ApiKey = "sk-x" },
                DshJsonContext.Default.DshVendorTestArgs));

        var outcome = ReadValue(result, DshJsonContext.Default.VendorConnectionTestResult);
        outcome.Success.Should().BeTrue(outcome.Message);
        outcome.Status.Should().Be("ok");
        outcome.Models.Should().ContainSingle("deepseek-chat");
        outcome.TestUrl.Should().Be("https://api.deepseek.com/v1/models");
        handler.RequestUri.Should().Be("https://api.deepseek.com/v1/models");
        handler.Authorization.Should().Be("Bearer sk-x");
    }

    /// <summary>记录请求并以固定 JSON 应答的 HTTP 处理器（模型发现测试用）</summary>
    private sealed class RecordingHandler(string responseJson) : HttpMessageHandler {
        internal string? RequestUri { get; private set; }
        internal string? Authorization { get; private set; }
        internal string? ApiKeyHeader { get; private set; }
        internal string? AnthropicVersion { get; private set; }

        /// <summary>捕获请求头并返回固定 JSON</summary>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            RequestUri = request.RequestUri?.ToString();
            Authorization = request.Headers.TryGetValues("Authorization", out var authorization) ? authorization.FirstOrDefault() : null;
            ApiKeyHeader = request.Headers.TryGetValues("x-api-key", out var apiKey) ? apiKey.FirstOrDefault() : null;
            AnthropicVersion = request.Headers.TryGetValues("anthropic-version", out var version) ? version.FirstOrDefault() : null;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json"),
            });
        }
    }
}
