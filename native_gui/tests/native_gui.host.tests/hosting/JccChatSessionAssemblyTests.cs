namespace JoinCode.Gui.Tests.Hosting;

/// <summary>
/// 引擎会话组装测试 — 验证 GUI 进程内引擎接入的关键假设：
/// <c>WorkflowConfig.PipeEndpoint = null</c> 时应走标准 HTTP QueryService，
/// 而非命名管道服务（GUI 不连接 Bridge 管道服务进程）。
/// 不依赖真实磁盘配置，直接复现 JccChatSession.CreateAsync 的 DI 组装，保证确定性。
/// </summary>
public class JccChatSessionAssemblyTests {
    [Fact]
    public async Task VendorModelMap_DumpAllData() {
        // 密闭化：目录数据由测试 fixture 灌入（对齐生产 settings.json vendor 节的真实清单），
        // 不再依赖本机 ~/.jcc/settings.json 内容（B8 修复：环境差异导致基线必失败）
        await using var session = new PlaceholderChatSession(modelConfigLoader: CreateFedLoader());
        var map = session.VendorModelMap;

        map.Keys.Should().BeEquivalentTo(["anthropic", "openai", "deepseek", "agnes", "sensenova"]);
        map.Count.Should().Be(5);

        map["deepseek"].Should().BeEquivalentTo(FixtureDeepseek);
        map["deepseek"].Count.Should().Be(FixtureDeepseek.Length);

        map["openai"].Should().BeEquivalentTo(FixtureOpenai);
        map["openai"].Count.Should().Be(FixtureOpenai.Length);

        map["anthropic"].Should().BeEquivalentTo(FixtureAnthropic);
        map["anthropic"].Count.Should().Be(FixtureAnthropic.Length);

        map["agnes"].Should().BeEquivalentTo(FixtureAgnes);
        map["agnes"].Count.Should().Be(FixtureAgnes.Length);

        map["sensenova"].Should().BeEquivalentTo(FixtureSensenova);
        map["sensenova"].Count.Should().Be(FixtureSensenova.Length);
    }

    [Fact]
    public async Task VendorModelMap_MultipleInstances_AreIdentical() {
        var loader = CreateFedLoader();
        await using var s1 = new PlaceholderChatSession(modelConfigLoader: loader);
        await using var s2 = new PlaceholderChatSession(modelConfigLoader: loader);
        await using var s3 = new PlaceholderChatSession(modelConfigLoader: loader);

        s1.VendorModelMap.Keys.Should().BeEquivalentTo(s2.VendorModelMap.Keys);
        s2.VendorModelMap.Keys.Should().BeEquivalentTo(s3.VendorModelMap.Keys);

        foreach (var key in s1.VendorModelMap.Keys) {
            s1.VendorModelMap[key].Should().BeEquivalentTo(s2.VendorModelMap[key]);
            s2.VendorModelMap[key].Should().BeEquivalentTo(s3.VendorModelMap[key]);
        }
    }

    // ===== 模型目录 fixture — 镜像生产 settings.json vendor 节的真实清单（B8 密闭化）=====

    private static readonly string[] FixtureDeepseek = ["deepseek-v4-flash", "deepseek-v4-pro"];

    private static readonly string[] FixtureOpenai =
    [
        "gpt-4o-mini", "gpt-4o",
        "gpt-4.1-nano", "gpt-4.1-mini", "gpt-4.1", "o4-mini", "o3-mini", "o3",
        "gpt-5.6-sol", "gpt-5.6-terra", "gpt-5.6-luna",
        "gpt-5.4", "gpt-5.4-mini", "gpt-5.4-nano", "gpt-5.4-image-2",
        "gpt-audio", "gpt-audio-mini", "o3-pro"
    ];

    private static readonly string[] FixtureAnthropic =
    [
        "claude-mythos-5", "claude-opus-5", "claude-sonnet-5", "claude-fable-5",
        "claude-opus-4-8", "claude-opus-4-7", "claude-opus-4-6",
        "claude-sonnet-4-6", "claude-sonnet-4-5", "claude-opus-4-5", "claude-haiku-4-5"
    ];

    private static readonly string[] FixtureAgnes =
        ["agnes-2.0-flash", "agnes-image-2.0-flash", "agnes-image-2.1-flash", "agnes-video-v2.0"];

    private static readonly string[] FixtureSensenova =
        ["sensenova-6.7-flash-lite", "sensenova-u1-fast", "deepseek-v4-flash"];

    /// <summary>构建灌入 fixture 目录的 ModelConfigLoader — 会话/VM 测试共用的确定性数据源</summary>
    internal static JoinCode.Abstractions.Configuration.Llm.ModelConfigLoader CreateFedLoader() {
        var loader = new JoinCode.Abstractions.Configuration.Llm.ModelConfigLoader();
        loader.ApplyProviders(new Dictionary<string, JoinCode.Abstractions.Configuration.Llm.ModelProviderConfig>(StringComparer.OrdinalIgnoreCase) {
            ["openai"] = new() { DefaultModelId = "gpt-5.6-sol", Models = [.. FixtureOpenai.Select(id => new JoinCode.Abstractions.Configuration.Llm.ModelItemConfig { Id = id })] },
            ["anthropic"] = new() { DefaultModelId = "claude-sonnet-5", Models = [.. FixtureAnthropic.Select(id => new JoinCode.Abstractions.Configuration.Llm.ModelItemConfig { Id = id })] },
            ["deepseek"] = new() { DefaultModelId = "deepseek-v4-pro", Models = [.. FixtureDeepseek.Select(id => new JoinCode.Abstractions.Configuration.Llm.ModelItemConfig { Id = id })] },
            ["agnes"] = new() { DefaultModelId = "agnes-2.0-flash", Models = [.. FixtureAgnes.Select(id => new JoinCode.Abstractions.Configuration.Llm.ModelItemConfig { Id = id })] },
            ["sensenova"] = new() { DefaultModelId = "sensenova-6.7-flash-lite", Models = [.. FixtureSensenova.Select(id => new JoinCode.Abstractions.Configuration.Llm.ModelItemConfig { Id = id })] },
        });
        return loader;
    }

    /// <summary>
    /// 组装引擎会话所需的完整 DI（与 Jcc 一致）：AiWorkflowServices + 共享管道 + ChatService 注册。
    /// </summary>
    private static IServiceProvider BuildEngineProvider() {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(
            new ConfigurationBuilder().Build());
        var config = new WorkflowConfig {
            Provider = new ProviderConfig {
                Vendor = "openai",
                ApiKey = "sk-test-non-pipe",
                ModelId = "gpt-4o"
            },
            PipeEndpoint = null
        };

        services.AddAiWorkflowServices(config);
        services.AddDataDrivenPipelines("base");

        return services.BuildServiceProvider();
    }

    [Fact]
    public void EngineAssembly_WithNullPipeEndpoint_ResolvesChatService() {
        var sp = BuildEngineProvider();

        var chat = sp.GetRequiredService<IChatService>();

        chat.Should().NotBeNull();
    }

    [Fact]
    public void EngineAssembly_WithNullPipeEndpoint_DoesNotUsePipeQueryService() {
        var sp = BuildEngineProvider();

        var query = sp.GetRequiredService<IQueryService>();
        var impl = query.GetType();

        impl.Should().NotBe(typeof(Api.Chat.PipeQueryService),
            "PipeEndpoint=null 时应注册标准 HTTP QueryService，而非命名管道服务");
    }

    [Fact]
    public async Task ModelSurface_ExposesProviderAndCurrentModelFromSharedConfig() {
        var config = new WorkflowConfig {
            Provider = new ProviderConfig {
                Vendor = "openai",
                ModelId = "gpt-4o"
            }
        };
        await using var session = new JccChatSession(
            new ServiceCollection().BuildServiceProvider(),
            #nullable disable
            null,
            #nullable enable
            config);

        session.CurrentVendor.Should().Be("openai");
        session.CurrentModelId.Should().Be("gpt-4o");
    }

    [Fact]
    public async Task ModelSurface_VendorModelMap_ComesFromSharedModelConfigLoader() {
        var loader = CreateFedLoader();
        var config = new WorkflowConfig {
            Provider = new ProviderConfig {
                Vendor = "openai",
                ModelId = "gpt-4o"
            }
        };
        await using var session = new JccChatSession(
            new ServiceCollection().BuildServiceProvider(),
            #nullable disable
            null,
            #nullable enable
            config,
            modelConfigLoader: loader);

        var expected = loader.GetModels("openai").Select(m => m.Id).ToArray();

        session.VendorModelMap["openai"].Should().BeEquivalentTo(expected);
        session.VendorModelMap["openai"].Should().Contain("gpt-4o");
    }

    [Fact]
    public async Task ModelSurface_VendorModelMap_DoesNotIncludeCustomModel() {
        // VendorModelMap 是纯配置数据，不追加当前模型（追加逻辑在 MainViewModel.RebuildModelOptionsCache）
        var config = new WorkflowConfig {
            Provider = new ProviderConfig {
                Vendor = "openai",
                ModelId = "sensenova-6.7-flash-lite"
            }
        };
        await using var session = new JccChatSession(
            new ServiceCollection().BuildServiceProvider(),
            #nullable disable
            null,
            #nullable enable
            config,
            modelConfigLoader: CreateFedLoader());

        session.VendorModelMap["openai"].Should().NotContain("sensenova-6.7-flash-lite");
    }

    [Fact]
    public async Task ModelSurface_VendorModelMap_DoesNotDuplicateCatalogModel() {
        var config = new WorkflowConfig {
            Provider = new ProviderConfig {
                Vendor = "openai",
                ModelId = "gpt-4o"
            }
        };
        await using var session = new JccChatSession(
            new ServiceCollection().BuildServiceProvider(),
            #nullable disable
            null,
            #nullable enable
            config,
            modelConfigLoader: CreateFedLoader());

        session.VendorModelMap["openai"].Count(m => m == "gpt-4o").Should().Be(1);
    }

    [Fact]
    public void EngineAssembly_ResolvesExecutionSettingsProvider() {
        // 对齐 CLI /effort：GUI 的 AddAiWorkflowServices 必须能解析 IExecutionSettingsProvider，
        // 否则 ChatOptionsFactory._executionSettingsProvider 为 null，EffortLevel 永不生效。
        var sp = BuildEngineProvider();

        var settings = sp.GetService<IExecutionSettingsProvider>();

        settings.Should().NotBeNull();
    }

    [Fact]
    public async Task EngineAssembly_ExecutionSettings_DefaultsToAuto() {
        await using var provider = new ExecutionSettingsProvider(
            new WorkflowConfig {
                Provider = new ProviderConfig { Vendor = "openai", ModelId = "gpt-4o" }
            },
            new InMemoryFileSystem(),
            #nullable disable
            null);
            #nullable enable

        provider.EffortLevel.Should().Be(EffortLevel.Auto);
    }

    [Fact]
    public async Task SetEffortLevelAsync_PersistsHighToSettingsJson() {
        // 对齐 CLI EffortCommand.PersistEffortAsync：非 auto 级别写入 settings.json（键 effortLevel）
        await using var fs = new InMemoryFileSystem();
        var services = new ServiceCollection();
        services.AddSingleton<IFileSystem>(fs);
        services.AddSingleton<IConfigurationService, Core.Configuration.ConfigurationService>();
        var sp = services.BuildServiceProvider();

        var config = new WorkflowConfig {
            Provider = new ProviderConfig {
                Vendor = "openai",
                ModelId = "gpt-4o"
            }
        };
        #nullable disable
        await using var session = new JccChatSession(sp, null, config);
        #nullable enable

        await session.SetEffortLevelAsync(EffortLevel.High);

        var value = await sp.GetRequiredService<IConfigurationService>()
            .GetAsync(ConfigKeys.EffortLevel);
        value.Should().Be("high");
    }

    [Fact]
    public async Task SetEffortLevelAsync_AutoRemovesPersistedKey() {
        // 对齐 CLI EffortCommand：auto → 移除 effortLevel 键（恢复模型默认）
        await using var fs = new InMemoryFileSystem();
        var services = new ServiceCollection();
        services.AddSingleton<IFileSystem>(fs);
        services.AddSingleton<IConfigurationService, Core.Configuration.ConfigurationService>();
        var sp = services.BuildServiceProvider();

        var config = new WorkflowConfig {
            Provider = new ProviderConfig {
                Vendor = "openai",
                ModelId = "gpt-4o"
            }
        };
        #nullable disable
        await using var session = new JccChatSession(sp, null, config);
        #nullable enable

        await session.SetEffortLevelAsync(EffortLevel.High);
        await session.SetEffortLevelAsync(EffortLevel.Auto);

        var value = await sp.GetRequiredService<IConfigurationService>()
            .GetAsync(ConfigKeys.EffortLevel);
        value.Should().BeNull();
    }

    [Fact]
    public async Task Session_EffortLevel_DefaultsToAuto_WithoutRegisteredProvider() {
        // 未注册 IExecutionSettingsProvider 时，门面回退 Auto（对齐 CLI ShowCurrentEffort fallback）
        var config = new WorkflowConfig {
            Provider = new ProviderConfig {
                Vendor = "openai",
                ModelId = "gpt-4o"
            }
        };
        await using var session = new JccChatSession(
            new ServiceCollection().BuildServiceProvider(),
            #nullable disable
            null,
            #nullable enable
            config);

        session.EffortLevel.Should().Be(EffortLevel.Auto);
    }

    [Fact]
    public async Task Session_EffortLevel_ReflectsRegisteredProviderValue() {
        await using var provider = new ExecutionSettingsProvider(
            new WorkflowConfig {
                Provider = new ProviderConfig { Vendor = "openai", ModelId = "gpt-4o" }
            },
            new InMemoryFileSystem(),
            #nullable disable
            null) {
            #nullable enable
            EffortLevel = EffortLevel.Medium
        };
        await using var session = new JccChatSession(
            new ServiceCollection().BuildServiceProvider(),
            #nullable disable
            null,
            #nullable enable
            new WorkflowConfig {
                Provider = new ProviderConfig { Vendor = "openai", ModelId = "gpt-4o" }
            },
            provider);

        session.EffortLevel.Should().Be(EffortLevel.Medium);
    }

    [Fact]
    public async Task SetTemperatureAndMaxTokens_WritesBackToSharedProvider() {
        // GUI 滑块写回：门面 SetTemperature/SetMaxTokens 应写入共享 IExecutionSettingsProvider，
        // 使 ChatOptionsFactory 下次创建时覆盖 LlmParameters.Chat 默认值。
        await using var provider = new ExecutionSettingsProvider(
            new WorkflowConfig {
                Provider = new ProviderConfig { Vendor = "openai", ModelId = "gpt-4o" }
            },
            new InMemoryFileSystem(),
#nullable disable
            null);
#nullable enable
        await using var session = new JccChatSession(
            new ServiceCollection().BuildServiceProvider(),
#nullable disable
            null,
#nullable enable
            new WorkflowConfig {
                Provider = new ProviderConfig { Vendor = "openai", ModelId = "gpt-4o" }
            },
            provider);

        session.Temperature.Should().BeNull();
        session.MaxTokens.Should().BeNull();

        await session.SetTemperatureAsync(0.9f);
        await session.SetMaxTokensAsync(6000);

        provider.Temperature.Should().Be(0.9f);
        provider.MaxTokens.Should().Be(6000);
        session.Temperature.Should().Be(0.9f);
        session.MaxTokens.Should().Be(6000);
    }

    [Fact]
    public async Task SetSystemPromptAsync_ForwardsToChatService() {
        // 对齐 CLI SystemPromptApplyStep：GUI 编辑系统提示词后应经 IChatService.SetSystemPromptAsync
        // 应用（admin 管道，替换静态系统提示词），而非仅本地存储占位。
        await using var fakeChat = new RecordingChatService();
        await using var session = new JccChatSession(
            new ServiceCollection().BuildServiceProvider(),
            fakeChat,
            new WorkflowConfig {
                Provider = new ProviderConfig { Vendor = "openai", ModelId = "gpt-4o" }
            });

        await session.SetSystemPromptAsync("你是测试助手，请简洁回答");

        fakeChat.LastSystemPrompt.Should().Be("你是测试助手，请简洁回答");
    }

    [Fact]
    public async Task SetModelAsync_PersistsModelToSettingsJson() {
        // 对齐 CLI ModelCommand.ApplyModelSwitchAsync：切换模型需持久化 modelId
        // 到 settings.json（键 "model"，与 SettingsJson 生成器 jsonName 一致），
        // 否则 GUI 重启后回到默认模型再次触发 404。
        await using var fs = new InMemoryFileSystem();
        var services = new ServiceCollection();
        services.AddSingleton<IFileSystem>(fs);
        services.AddSingleton<IConfigurationService, Core.Configuration.ConfigurationService>();
        var sp = services.BuildServiceProvider();

        // model 存于 vendor.{current.profile}.model；没有当前 profile 就无法解析写入路径，
        // 先建立 GUI 正常流程里必然存在的 profile，再验证模型落盘
        await sp.GetRequiredService<IConfigurationService>().SetAsync("profile", "openai");

        var config = new WorkflowConfig {
            Provider = new ProviderConfig {
                Vendor = "openai",
                ModelId = "gpt-4o"
            }
        };
        await using var session = new JccChatSession(sp,
#nullable disable
            null,
#nullable enable
            config);

        await session.SetModelAsync("sensenova-6.7-flash-lite");

        var value = await sp.GetRequiredService<IConfigurationService>()
            .GetAsync("model");
        value.Should().Be("sensenova-6.7-flash-lite");
    }

    /// <summary>
    /// 记录 SetSystemPromptAsync 调用的假 ChatService — 验证门面转发。
    /// </summary>
    private sealed class RecordingChatService : IChatService {
        public string? LastSystemPrompt { get; private set; }

        /// <summary>TASK135 B1 — 会话翻页入口；测试桩不做真实翻页。</summary>
        public Task<string> StartNewConversationAsync(string? projectPath = null, CancellationToken cancellationToken = default) => Task.FromResult("new-session");
        public Task<string> SendMessageAsync(string message, CancellationToken cancellationToken = default)
            => Task.FromResult(string.Empty);

        public async IAsyncEnumerable<string> SendMessageStreamAsync(string message, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default) {
            await Task.CompletedTask;
            yield break;
        }

        public async IAsyncEnumerable<ChatStreamEvent> StreamWithEventsAsync(string message, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default, IEventConsumer? eventConsumer = null) {
            await Task.CompletedTask;
            yield break;
        }

        public Task ClearHistoryAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<ApiMessageRecord>> GetMessageListAsync(CancellationToken cancellationToken = default)
            => Task.FromResult((IReadOnlyList<ApiMessageRecord>)[]);

        public Task SetSystemPromptAsync(string systemPrompt, CancellationToken cancellationToken = default) {
            LastSystemPrompt = systemPrompt;
            return Task.CompletedTask;
        }

        public Task<RewindResult> RewindLastTurnAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(RewindResult.Ok(RewindKind.TrimLastTurn, 2, 5));

        public Task<RewindResult> RewindToMessageIndexAsync(int messageIndex, CancellationToken cancellationToken = default)
            => Task.FromResult(RewindResult.Ok(RewindKind.TruncateToIndex, 1, 0));

        public Task<RewindResult> RewindToStartAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(RewindResult.Ok(RewindKind.ClearHistory, 0, 0));

        public Task LoadSessionMessagesAsync(IReadOnlyList<ApiMessageRecord> messages, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task CompactHistoryAsync(string summary, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task SummarizeHistoryUpToAsync(string? summary, IReadOnlyList<ApiMessage> preservedMessages, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task SwitchHandoffWindowAsync(string handoffDocument, IReadOnlyList<ApiMessage> preservedMessages, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}