namespace Core.Tests.Prompts;

/// <summary>
/// ConfigTool 工具描述测试 —— 锁定「模型能看见可配置键清单」这条契约。
/// <para>旧实现里 <c>ConfigToolPrompt.GeneratePrompt(supportedSettings, modelOptions)</c> 零调用方，
/// 于是那份设置清单从来没到达过模型：模型只知道「有个 config 工具」，不知道能设哪些键、
/// 每个键接受什么值，只能猜（猜 <c>permissions.mode</c>、猜 <c>model: opus</c>）而被逐个拒绝。</para>
/// <para>现在 <see cref="ConfigToolPrompt.GetDescription"/> 无参，内容由
/// <see cref="ConfigKeyRegistry"/> 直接生成，并由源码生成器注册进 <see cref="ToolPromptRegistration"/> ——
/// 这里断言注册表真的解析到了「长描述」而不是那句一行短描述。</para>
/// </summary>
public sealed class ConfigToolPromptTests {
    private static string ConfigToolName => ConfigToolNameEnumConstants.Config;

    /// <summary>取注册表里的详细描述；没注册就直接失败 —— 那正是这条测试要防的回归。</summary>
    private static string DetailedDescription() =>
        ToolPromptRegistration.GetDetailedDescription(ConfigToolName)
        ?? throw new InvalidOperationException("config 工具的详细描述未注册（ToolPromptRegistration 里没有 config）");

    [Fact]
    public void DetailedDescription_IsRegisteredAndIsNotTheOneLineSummary() {
        ToolPromptRegistration.GetDetailedDescription(ConfigToolName)
            .Should().NotBeNull("config 工具必须有注册的详细描述，否则模型只能看到 [McpTool] 上的一句短描述");

        var detailed = DetailedDescription();
        detailed.Should().NotBe(ConfigToolPrompt.Description);
        detailed.Length.Should().BeGreaterThan(ConfigToolPrompt.Description.Length * 10);
    }

    [Fact]
    public void DetailedDescription_ListsEveryPublicKey() {
        var detailed = DetailedDescription();

        foreach (var (key, _) in ConfigKeyRegistry.PublicKeys)
            detailed.Should().Contain($"- {key}", "公开档每个键都要出现在工具描述里，否则模型会以为它不存在");
    }

    [Fact]
    public void DetailedDescription_HidesAdvancedKeys() {
        var detailed = DetailedDescription();

        foreach (var (key, setting) in ConfigKeyRegistry.All.Where(kv => kv.Value.Advanced))
            detailed.Should().NotContain($"- {key}:", $"{key} 是高级键（DSG070），不摆到模型默认清单里");
    }

    [Fact]
    public void DetailedDescription_RemovedDeadKeysNeverComeBack() {
        var detailed = DetailedDescription();
        foreach (var dead in new[] { "preferredNotifChannel", "terminalProgressBarEnabled", "todoFeatureEnabled", "teammateMode" })
            ConfigKeyRegistry.IsSupported(dead).Should().BeFalse($"{dead} 零消费方，DSG070 已移除");
    }

    [Fact]
    public void DetailedDescription_ShowsOptionsForEnumeratedKeys() {
        var detailed = DetailedDescription();

        detailed.Should().Contain("permissions.defaultMode: \"plan\"", "枚举键要带可选值，模型才能一次写对");
        detailed.Should().Contain("theme: \"dark\"");
        detailed.Should().Contain("debuglog: true/false", "布尔键要标出 true/false");
    }

    [Fact]
    public void DetailedDescription_PointsToSingleSettingsFile() {
        var detailed = DetailedDescription();

        // DSG070：所有键统一落 ~/.jcc/settings.yml；不再出现 global.yml / 项目 settings.yml 两套误导文案
        detailed.Should().Contain("settings.yml");
        detailed.Should().NotContain("global.yml");
        detailed.Should().Contain("- theme");
        detailed.Should().Contain("- model");
        detailed.Should().Contain("vendor.{当前供应商}.model");
    }

    [Fact]
    public void DetailedDescription_GuidesExtensionsToConventionDirectories() {
        var detailed = DetailedDescription();

        // 扩展点靠目录约定而不是新增配置键：提示词里必须给出目录文件形态
        detailed.Should().Contain("扩展点");
        detailed.Should().Contain("rules/<name>.md");
        detailed.Should().Contain("output-styles/<name>.md");
        detailed.Should().Contain("providers_llm/<vendor>/config.yml");
    }

    [Fact]
    public void DetailedDescription_PointsModelCandidatesToModelSearch() {
        var detailed = DetailedDescription();

        detailed.Should().Contain("model_search", "模型候选是运行期才知道的，静态清单不该编造 sonnet/opus 这类占位值");
        detailed.Should().NotContain("sonnet、opus、haiku、best", "旧的写死占位值会把任何真实模型 id 判成非法");
    }
}
