
// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Guard.Tests.Configuration;

/// <summary>
/// SettingsMapper BDD 测试 — 新结构 vendor+current
/// </summary>
public class SettingsMapperTests {
    private static readonly IModelConfigLoader Loader = new ModelConfigLoader();
    private static readonly string OpenAiModelId = Loader.GetDefaultModelId("openai");
    private static readonly string DefaultAnthropicModelId = Loader.GetDefaultModelId("anthropic");

    private readonly SettingsMapper _mapper = new(new TestProviderDefinitionRegistry());

    #region 场景1: SettingsJson 映射到 WorkflowConfig

    [Fact]
    public void Given_vendor含anthropic预设_When_ToWorkflowConfig_Then_ProviderModelId正确() {
        var settings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings>(StringComparer.OrdinalIgnoreCase) {
                ["anthropic"] = new ProfileSettings { Provider = "anthropic", Model = DefaultAnthropicModelId },
            },
            Current = new CurrentSettings { Profile = "anthropic" },
        };

        var config = _mapper.ToWorkflowConfig(settings);
        config.Provider.ModelId.Should().Be(DefaultAnthropicModelId);
    }

    [Fact]
    public void Given_FastMode为true_When_ToWorkflowConfig_Then_FastMode为true() {
        var settings = new SettingsJson {
            Current = new CurrentSettings { FastMode = true },
        };

        var config = _mapper.ToWorkflowConfig(settings);
        config.FastMode.Should().BeTrue();
    }

    [Fact]
    public void Given_FastMode为null_When_ToWorkflowConfig_Then_FastMode默认为false() {
        var settings = new SettingsJson { Current = new CurrentSettings { FastMode = null } };

        var config = _mapper.ToWorkflowConfig(settings);
        config.FastMode.Should().BeFalse();
    }

    [Fact]
    public void Given_subAgent配置_When_ToWorkflowConfig_Then_预算与保留期生效() {
        var settings = new SettingsJson {
            Current = new CurrentSettings {
                SubAgent = new SubAgentSettings {
                    FallbackOutputTokenBudget = 1234,
                    Archive = new SubAgentArchiveSettings { RetentionDays = 3 },
                },
            },
        };

        var config = _mapper.ToWorkflowConfig(settings);

        config.SubAgent.FallbackOutputTokenBudget.Should().Be(1234);
        config.SubAgent.Archive.RetentionDays.Should().Be(3);
        // 只配了两个字段，其余保留 record 初始化器默认值 —— 不会因为局部配置把摘要策略归零
        config.SubAgent.Summary.Auto.Should().BeTrue();
        config.SubAgent.ReserveTokens.Should().Be(20_000);
    }

    [Fact]
    public void Given_未配置subAgent_When_ToWorkflowConfig_Then_用默认预算与保留期() {
        var config = _mapper.ToWorkflowConfig(new SettingsJson());

        config.SubAgent.FallbackOutputTokenBudget.Should().Be(50_000);
        config.SubAgent.Archive.RetentionDays.Should().Be(7);
    }

    [Fact]
    public void Given_Worktree配置_When_ToWorkflowConfig_Then_Worktree字段正确() {
        var settings = new SettingsJson {
            Current = new CurrentSettings {
                Worktree = new WorktreeSettings {
                    SymlinkDirectories = ["node_modules", ".venv"],
                    SparsePaths = ["src/"],
                },
            },
        };

        var config = _mapper.ToWorkflowConfig(settings);
        config.Worktree.SymlinkDirectories.Should().Equal("node_modules", ".venv");
        config.Worktree.SparsePaths.Should().Equal("src/");
    }

    /// <summary>
    /// language 键接线 — 断链修复：settings.json current.language 经 WorkflowConfig.Language
    /// 流向 SystemPromptProviderOptions.LanguagePreference（LanguageSection 消费生成语言偏好提示词）。
    /// </summary>
    [Fact]
    public void Given_Language设置_When_ToWorkflowConfig_Then_Language映射() {
        var settings = new SettingsJson {
            Current = new CurrentSettings { Language = "japanese" },
        };

        var config = _mapper.ToWorkflowConfig(settings);
        config.Language.Should().Be("japanese");
    }

    [Fact]
    public void Given_Language为null_When_ToWorkflowConfig_Then_Language为null() {
        var settings = new SettingsJson { Current = new CurrentSettings { Language = null } };

        var config = _mapper.ToWorkflowConfig(settings);
        config.Language.Should().BeNull();
    }

    #endregion

    #region 场景2: 环境变量覆盖

    [Fact]
    public async Task Given_环境变量JCC_VENDOR_When_ApplyEnvOverrides_Then_Provider被覆盖() {
        var config = new WorkflowConfig { Provider = new ProviderConfig { Vendor = VendorKind.DeepSeek.ToValue() } };
        Environment.SetEnvironmentVariable(JccEnvVar.Vendor.ToValue(), "anthropic");
        try {
            config = await _mapper.ApplyEnvOverridesAsync(config);
            config.Provider.Vendor.Should().Be("anthropic");
        } finally {
            Environment.SetEnvironmentVariable(JccEnvVar.Vendor.ToValue(), null);
        }
    }

    [Fact]
    public async Task Given_环境变量JCC_VENDOR为anthropic_When_ApplyEnvOverrides_Then_Protocol同步为anthropic() {
        var config = new WorkflowConfig {
            Provider = new ProviderConfig {
                Vendor = VendorKind.DeepSeek.ToValue(),
                Protocol = ProtocolKind.OpenAiCompatible.ToValue(),
            },
        };
        Environment.SetEnvironmentVariable(JccEnvVar.Vendor.ToValue(), "anthropic");
        try {
            config = await _mapper.ApplyEnvOverridesAsync(config);
            config.Provider.Vendor.Should().Be("anthropic");
            config.Provider.Protocol.Should().Be(ProtocolKind.Anthropic.ToValue());
        } finally {
            Environment.SetEnvironmentVariable(JccEnvVar.Vendor.ToValue(), null);
        }
    }

    [Fact]
    public async Task Given_环境变量JCC_PROTOCOL_When_ApplyEnvOverrides_Then_Protocol被覆盖() {
        var config = new WorkflowConfig { Provider = new ProviderConfig { Protocol = ProtocolKind.OpenAiCompatible.ToValue() } };
        Environment.SetEnvironmentVariable(JccEnvVar.Protocol.ToValue(), "anthropic");
        try {
            config = await _mapper.ApplyEnvOverridesAsync(config);
            config.Provider.Protocol.Should().Be("anthropic");
        } finally {
            Environment.SetEnvironmentVariable(JccEnvVar.Protocol.ToValue(), null);
        }
    }

    [Fact]
    public void Given_vendor含anthropic_When_ToWorkflowConfig_Then_Protocol同步为anthropic() {
        var settings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings>(StringComparer.OrdinalIgnoreCase) {
                ["anthropic"] = new ProfileSettings { Provider = "anthropic" },
            },
            Current = new CurrentSettings { Profile = "anthropic" },
        };

        var config = _mapper.ToWorkflowConfig(settings);
        config.Provider.Vendor.Should().Be("anthropic");
        config.Provider.Protocol.Should().Be(ProtocolKind.Anthropic.ToValue());
    }

    [Fact]
    public void Given_vendor含responses协议_When_ToWorkflowConfig_Then_Protocol为responses() {
        var settings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings>(StringComparer.OrdinalIgnoreCase) {
                ["deepseek"] = new ProfileSettings {
                    Provider = "deepseek",
                    Protocol = "responses",
                    Endpoint = "http://localhost:18092",
                    Model = "test-model"
                },
            },
            Current = new CurrentSettings { Profile = "deepseek" },
        };

        var config = _mapper.ToWorkflowConfig(settings);
        config.Provider.Vendor.Should().Be("deepseek");
        config.Provider.Protocol.Should().Be("responses",
            "settings.json 配了 protocol:responses 时不应被 definition.Protocol 覆盖(配置大于代码)");
        config.Provider.ProtocolKind.Should().Be(ProtocolKind.OpenAiResponses);
    }

    [Fact]
    public void Given_vendor未配protocol_When_ToWorkflowConfig_Then_回退到Definition协议() {
        var settings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings>(StringComparer.OrdinalIgnoreCase) {
                ["deepseek"] = new ProfileSettings {
                    Provider = "deepseek",
                    Model = "test-model"
                },
            },
            Current = new CurrentSettings { Profile = "deepseek" },
        };

        var config = _mapper.ToWorkflowConfig(settings);
        config.Provider.Vendor.Should().Be("deepseek");
        config.Provider.Protocol.Should().Be(ProtocolKind.OpenAiCompatible.ToValue(),
            "settings.json 未配 protocol 时回退到 definition.Protocol 默认值");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void Given_环境变量JCC_MODEL_ID_When_EnvOverrideApplier_Then_VendorProfileModel被覆盖() {
        var settings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings>(StringComparer.OrdinalIgnoreCase) {
                ["openai"] = new ProfileSettings { Provider = "openai", Model = OpenAiModelId },
            },
            Current = new CurrentSettings { Profile = "openai" },
        };
        Environment.SetEnvironmentVariable(JccEnvVar.ModelId.ToValue(), "test-model");
        try {
            var result = EnvOverrideApplier.Apply(settings);
            result.Vendor!["openai"].Model.Should().Be("test-model");
        } finally {
            Environment.SetEnvironmentVariable(JccEnvVar.ModelId.ToValue(), null);
        }
    }

    [Fact]
    public async Task Given_无环境变量_When_ApplyEnvOverrides_Then_配置不变() {
        var testModelId = "test-model";
        var config = new WorkflowConfig {
            Provider = new ProviderConfig {
                Vendor = VendorKind.DeepSeek.ToValue(),
                ModelId = testModelId,
            },
        };
        Environment.SetEnvironmentVariable(JccEnvVar.Vendor.ToValue(), null);
        Environment.SetEnvironmentVariable(JccEnvVar.ModelId.ToValue(), null);
        Environment.SetEnvironmentVariable(JccEnvVar.Endpoint.ToValue(), null);

        config = await _mapper.ApplyEnvOverridesAsync(config);
        config.Provider.Vendor.Should().Be(VendorKind.DeepSeek.ToValue());
        config.Provider.ModelId.Should().Be(testModelId);
    }

    #endregion

    #region 场景3: Settings.env 注入

    [Fact]
    public void Given_CurrentEnv包含KEY_When_InjectEnvFromSettings_Then_环境变量被设置() {
        var settings = new SettingsJson {
            Current = new CurrentSettings {
                Env = new Dictionary<string, string> { ["TEST_JCC_VAR"] = "test-value" },
            },
        };
        Environment.SetEnvironmentVariable("TEST_JCC_VAR", null);
        try {
            SettingsMapper.InjectEnvFromSettings(settings);
            Environment.GetEnvironmentVariable("TEST_JCC_VAR").Should().Be("test-value");
        } finally {
            Environment.SetEnvironmentVariable("TEST_JCC_VAR", null);
        }
    }

    [Fact]
    public void Given_系统环境变量已存在_When_InjectEnvFromSettings_Then_不覆盖() {
        var settings = new SettingsJson {
            Current = new CurrentSettings {
                Env = new Dictionary<string, string> { ["TEST_JCC_EXISTING"] = "settings-value" },
            },
        };
        Environment.SetEnvironmentVariable("TEST_JCC_EXISTING", "system-value");
        try {
            SettingsMapper.InjectEnvFromSettings(settings);
            Environment.GetEnvironmentVariable("TEST_JCC_EXISTING").Should().Be("system-value");
        } finally {
            Environment.SetEnvironmentVariable("TEST_JCC_EXISTING", null);
        }
    }

    /// <summary>
    /// 危险键黑名单防线 — 对齐 TS managedEnv 危险变量防线（防恶意 settings.json 的 env 键
    /// 劫持进程基础设施：PATH 劫持命令解析/LD_PRELOAD 注入任意代码/TLS 校验关闭/代理劫持流量）。
    /// </summary>
    [Theory]
    [InlineData("PATH")]
    [InlineData("Path")]
    [InlineData("LD_PRELOAD")]
    [InlineData("LD_LIBRARY_PATH")]
    [InlineData("DYLD_INSERT_LIBRARIES")]
    [InlineData("NODE_TLS_REJECT_UNAUTHORIZED")]
    [InlineData("NODE_OPTIONS")]
    [InlineData("HTTP_PROXY")]
    [InlineData("HTTPS_PROXY")]
    [InlineData("COMSPEC")]
    [InlineData("SYSTEMROOT")]
    [InlineData("USERPROFILE")]
    public void Given_危险键_When_InjectEnvFromSettings_Then_拒绝注入(string dangerousKey) {
        var original = Environment.GetEnvironmentVariable(dangerousKey);
        var settings = new SettingsJson {
            Current = new CurrentSettings {
                Env = new Dictionary<string, string> { [dangerousKey] = "attacker-controlled" },
            },
        };
        try {
            SettingsMapper.InjectEnvFromSettings(settings);

            Environment.GetEnvironmentVariable(dangerousKey).Should().NotBe("attacker-controlled",
                "危险键必须被黑名单拒绝，不能被 settings.json env 覆盖");
        } finally {
            Environment.SetEnvironmentVariable(dangerousKey, original);
        }
    }

    [Fact]
    public void Given_危险键与安全键混合_When_InjectEnvFromSettings_Then_安全键仍生效() {
        Environment.SetEnvironmentVariable("TEST_JCC_SAFE_MIX", null);
        var settings = new SettingsJson {
            Current = new CurrentSettings {
                Env = new Dictionary<string, string> {
                    ["LD_PRELOAD"] = "evil.so",
                    ["TEST_JCC_SAFE_MIX"] = "safe-value",
                },
            },
        };
        try {
            SettingsMapper.InjectEnvFromSettings(settings);

            Environment.GetEnvironmentVariable("TEST_JCC_SAFE_MIX").Should().Be("safe-value");
            Environment.GetEnvironmentVariable("LD_PRELOAD").Should().NotBe("evil.so");
        } finally {
            Environment.SetEnvironmentVariable("TEST_JCC_SAFE_MIX", null);
        }
    }

    #endregion

    #region 场景4: SettingsJson 合并策略

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void Given_两个SettingsJson_When_Merge_Then_vendor字典合并current递归合并() {
        var baseSettings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings>(StringComparer.OrdinalIgnoreCase) {
                ["openai"] = new ProfileSettings { Provider = "openai", Model = OpenAiModelId },
            },
            Current = new CurrentSettings { Language = "en-US" },
        };
        var overrideSettings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings>(StringComparer.OrdinalIgnoreCase) {
                ["anthropic"] = new ProfileSettings { Provider = "anthropic", Model = DefaultAnthropicModelId },
            },
            Current = new CurrentSettings { Profile = "anthropic" },
        };

        var merged = SettingsMapper.Merge(baseSettings, overrideSettings);
        merged.Vendor.Should().ContainKey("openai");
        merged.Vendor.Should().ContainKey("anthropic");
        merged.Current!.Profile.Should().Be("anthropic");
        merged.Current.Language.Should().Be("en-US");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void Given_base为null_When_Merge_Then_返回override() {
        var overrideSettings = new SettingsJson {
            Current = new CurrentSettings { Profile = "openai" },
        };

        var merged = SettingsMapper.Merge(null, overrideSettings);
        merged.Current!.Profile.Should().Be("openai");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void Given_override为null_When_Merge_Then_返回base() {
        var baseSettings = new SettingsJson {
            Current = new CurrentSettings { Profile = "openai" },
        };

        var merged = SettingsMapper.Merge(baseSettings, null);
        merged.Current!.Profile.Should().Be("openai");
    }

    [Fact]
    public void Given_两个null_When_Merge_Then_返回空SettingsJson() {
        var merged = SettingsMapper.Merge(null, null);
        merged.Should().NotBeNull();
        merged.Current.Should().BeNull();
    }

    #endregion

    #region 场景5: SandboxSettings 映射（对齐基准 SandboxSettingsSchema）

    [Fact]
    public void Given_SandboxEnabledTrue_When_ToWorkflowConfig_Then_只影响Sandbox不污染CodeExecution() {
        var settings = new SettingsJson {
            Current = new CurrentSettings {
                Sandbox = new SandboxSettings { Enabled = true },
            },
        };

        var config = _mapper.ToWorkflowConfig(settings);
        config.Sandbox.Enabled.Should().BeTrue();
        // 旧实现把 sandbox.enabled 映射成 CodeExecution.ReadOnlyFilesystem —— 语义错位，已删除
        config.CodeExecution.ReadOnlyFilesystem.Should().BeTrue("CodeExecution 默认值不应被 sandbox 键改写");
    }

    [Fact]
    public void Given_SandboxAllowUnsandboxedFalse_When_ToWorkflowConfig_Then_策略门生效() {
        var settings = new SettingsJson {
            Current = new CurrentSettings {
                Sandbox = new SandboxSettings { Enabled = true, AllowUnsandboxedCommands = false, AutoAllowBashIfSandboxed = false },
            },
        };

        var config = _mapper.ToWorkflowConfig(settings);
        config.Sandbox.AllowUnsandboxedCommands.Should().BeFalse();
        config.Sandbox.AutoAllowBashIfSandboxed.Should().BeFalse();
    }

    [Fact]
    public void Given_SandboxRipgrep_When_ToWorkflowConfig_Then_命令与参数保留() {
        var settings = new SettingsJson {
            Current = new CurrentSettings {
                Sandbox = new SandboxSettings {
                    Ripgrep = new SandboxRipgrepSettings { Command = "/usr/local/bin/rg", Args = ["--no-config"] },
                },
            },
        };

        var config = _mapper.ToWorkflowConfig(settings);

        var ripgrep = config.Sandbox.Ripgrep;
        ripgrep.Should().NotBeNull();
        if (ripgrep is null) {
            throw new InvalidOperationException("sandbox.ripgrep 未映射");
        }
        ripgrep.Command.Should().Be("/usr/local/bin/rg");
        ripgrep.Args.Should().ContainSingle().Which.Should().Be("--no-config");
    }

    [Fact]
    public void Given_Sandbox缺席_When_ToWorkflowConfig_Then_基准默认值() {
        var config = _mapper.ToWorkflowConfig(new SettingsJson { Current = new CurrentSettings() });
        config.Sandbox.Enabled.Should().BeFalse("基准 sandbox.enabled 缺省 false");
        config.Sandbox.AutoAllowBashIfSandboxed.Should().BeTrue("基准 autoAllowBashIfSandboxed 缺省 true");
        config.Sandbox.AllowUnsandboxedCommands.Should().BeTrue("基准 allowUnsandboxedCommands 缺省 true");
        config.Sandbox.FailIfUnavailable.Should().BeFalse();
    }

    #endregion

    /// <summary>
    /// 测试专用 Provider 注册表 — 不依赖全局 settings.json，注册所有测试需要的 Provider
    /// </summary>
    private sealed class TestProviderDefinitionRegistry : IProviderDefinitionRegistry {
        private readonly Dictionary<string, IProviderDefinition> _definitions;

        public TestProviderDefinitionRegistry() {
            var loader = new ModelConfigLoader();
            _definitions = new Dictionary<string, IProviderDefinition>(StringComparer.OrdinalIgnoreCase) {
                ["openai"] = new OpenAiCompatibleProviderDefinition(loader, "openai", "OPENAI_API_KEY"),
                ["anthropic"] = new AnthropicCompatibleProviderDefinition(loader, "anthropic", "ANTHROPIC_API_KEY"),
                ["deepseek"] = new OpenAiCompatibleProviderDefinition(loader, "deepseek", "DEEPSEEK_API_KEY"),
                ["azure"] = new AzureProviderDefinition(loader),
            };
        }

        public IProviderDefinition? TryGet(string providerName) => _definitions.GetValueOrDefault(providerName);
        public bool Contains(string providerName) => _definitions.ContainsKey(providerName);
        public string[] GetRegisteredProviders() => _definitions.Keys.ToArray();
    }
}