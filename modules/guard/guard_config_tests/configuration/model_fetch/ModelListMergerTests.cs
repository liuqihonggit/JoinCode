namespace Core.Configuration.ModelFetch.Tests;

/// <summary>
/// 模型列表智能合并器单元测试
/// </summary>
public class ModelListMergerTests {
    /// <summary>构造仅有 Id 的远程模型信息 — 用于不需要元数据的测试</summary>
    private static RemoteModelInfo Remote(string id) => new() { Id = id };

    [Fact]
    public void Merge_RemoteHasNewModel_AddsWithGeneratedDisplayName() {
        var local = new List<ModelItemConfig>
        {
            new() { Id = "test-model", DisplayName = "GPT-4o", ContextWindow = 128000 }
        };
        IReadOnlyList<RemoteModelInfo> remote = [Remote("test-model"), Remote("gpt-5")];

        var result = ModelListMerger.Merge(local, remote);

        result.Should().HaveCount(2);
        result[0].Id.Should().Be("test-model");
        result[0].DisplayName.Should().Be("GPT-4o");
        result[0].ContextWindow.Should().Be(128000);
        result[1].Id.Should().Be("gpt-5");
        result[1].DisplayName.Should().Be("Gpt 5");
    }

    [Fact]
    public void Merge_RemoteMissingLocalModel_PreservesIt() {
        var local = new List<ModelItemConfig>
        {
            new() { Id = "test-model", DisplayName = "GPT-4o" },
            new() { Id = "old-model", DisplayName = "Old" }
        };
        IReadOnlyList<RemoteModelInfo> remote = [Remote("test-model")];

        var result = ModelListMerger.Merge(local, remote);

        result.Should().HaveCount(2);
        result.Should().Contain(m => m.Id == "test-model");
        result.Should().Contain(m => m.Id == "old-model");
    }

    [Fact]
    public void Merge_BothHave_PreservesLocalMetadata() {
        var local = new List<ModelItemConfig>
        {
            new() { Id = "test-model", DisplayName = "GPT-4o", ContextWindow = 128000, Description = "多模态模型" }
        };
        IReadOnlyList<RemoteModelInfo> remote = [Remote("test-model")];

        var result = ModelListMerger.Merge(local, remote);

        result.Should().HaveCount(1);
        result[0].DisplayName.Should().Be("GPT-4o");
        result[0].ContextWindow.Should().Be(128000);
        result[0].Description.Should().Be("多模态模型");
    }

    [Fact]
    public void Merge_EmptyRemote_ReturnsLocal() {
        var local = new List<ModelItemConfig>
        {
            new() { Id = "test-model", DisplayName = "GPT-4o" }
        };

        var result = ModelListMerger.Merge(local, Array.Empty<RemoteModelInfo>());

        result.Should().HaveCount(1);
        result[0].Id.Should().Be("test-model");
    }

    [Fact]
    public void Merge_NullLocal_AllNewWithGeneratedNames() {
        IReadOnlyList<RemoteModelInfo> remote = [Remote("test-model"), Remote("test-model-pro")];

        var result = ModelListMerger.Merge(null, remote);

        result.Should().HaveCount(2);
        result[0].DisplayName.Should().Be("Test Model");
        result[1].DisplayName.Should().Be("Test Model Pro");
    }

    [Fact]
    public void Merge_CaseInsensitiveMatch_PreservesLocal() {
        var local = new List<ModelItemConfig>
        {
            new() { Id = "TEST-MODEL", DisplayName = "TEST-MODEL" }
        };
        IReadOnlyList<RemoteModelInfo> remote = [Remote("test-model")];

        var result = ModelListMerger.Merge(local, remote);

        result.Should().HaveCount(1);
        result[0].Id.Should().Be("TEST-MODEL");
        result[0].DisplayName.Should().Be("TEST-MODEL");
    }

    /// <summary>
    /// 远程新模型不从 ID 推断模态 — 配置大于代码，模态能力由用户在 settings.json 显式配置
    /// </summary>
    [Theory]
    [InlineData("test-model-vision-exp", "含 vision 不应推断 ReadImage")]
    [InlineData("deepseek-v4-pro", "含 pro 不应推断 Thinking")]
    [InlineData("deepseek-reasoner", "含 reasoner 不应推断 Thinking")]
    public void Merge_NewModel_DoesNotInferModalitiesFromId(string remoteId, string reason) {
        IReadOnlyList<RemoteModelInfo> remote = [Remote(remoteId)];

        var result = ModelListMerger.Merge(null, remote);

        result.Should().HaveCount(1);
        result[0].Capabilities.Modalities.Should().NotHaveFlag(ModelModalityKind.ReadImage, reason);
        result[0].Capabilities.Modalities.Should().NotHaveFlag(ModelModalityKind.ReadGif, reason);
        result[0].Capabilities.Modalities.Should().NotHaveFlag(ModelModalityKind.Thinking, reason);
    }

    [Fact]
    public void Merge_ExistingModelWithManualModalities_PreservesLocalModalities() {
        var local = new List<ModelItemConfig>
        {
            new()
            {
                Id = "test-model-vision-exp",
                DisplayName = "DeepSeek V4 Flash Vision",
                Capabilities = new ModelCapabilitiesConfig
                {
                    Modalities = ModelModalityKind.Text | ModelModalityKind.ReadImage | ModelModalityKind.ToolUse,
                    FastMode = true,
                }
            }
        };
        IReadOnlyList<RemoteModelInfo> remote = [Remote("test-model-vision-exp")];

        var result = ModelListMerger.Merge(local, remote);

        result.Should().HaveCount(1);
        result[0].Capabilities.Modalities.Should().Be(ModelModalityKind.Text | ModelModalityKind.ReadImage | ModelModalityKind.ToolUse, "本地已有模态应保留，不被推断覆盖");
    }

    [Fact]
    public void Merge_NewModelWithRemoteMetadata_FillsDescriptionAndContextWindow() {
        IReadOnlyList<RemoteModelInfo> remote =
        [
            new()
            {
                Id = "test-model",
                Description = "GLM-5.2 flagship model",
                ContextLength = 1048576,
                MaxOutputLength = 131072,
                InputModalities = ["text"],
                OutputModalities = ["text"],
                SupportedFeatures = ["tools", "reasoning"],
            }
        ];

        var result = ModelListMerger.Merge(null, remote);

        result.Should().HaveCount(1);
        result[0].Id.Should().Be("test-model");
        result[0].Description.Should().Be("GLM-5.2 flagship model");
        result[0].ContextWindow.Should().Be(1048576);
    }

    [Fact]
    public void Merge_ExistingModelWithZeroContextWindow_SupplementsFromRemote() {
        var local = new List<ModelItemConfig>
        {
            new() { Id = "test-model", DisplayName = "Glm 5.2", ContextWindow = 0, Description = "本地描述" }
        };
        IReadOnlyList<RemoteModelInfo> remote =
        [
            new() { Id = "test-model", Description = "远程描述", ContextLength = 1048576 }
        ];

        var result = ModelListMerger.Merge(local, remote);

        result.Should().HaveCount(1);
        result[0].ContextWindow.Should().Be(1048576, "本地 ContextWindow==0 应被远程补全");
        result[0].Description.Should().Be("本地描述", "本地已有描述应保留，不被远程覆盖");
    }

    [Fact]
    public void Merge_ExistingModelWithEmptyDescription_SupplementsFromRemote() {        var local = new List<ModelItemConfig>
        {
            new() { Id = "test-model", DisplayName = "Glm 5.2", ContextWindow = 200000, Description = "" }
        };
        IReadOnlyList<RemoteModelInfo> remote =
        [
            new() { Id = "test-model", Description = "远程描述", ContextLength = 1048576 }
        ];

        var result = ModelListMerger.Merge(local, remote);

        result.Should().HaveCount(1);
        result[0].Description.Should().Be("远程描述", "本地 Description 为空应被远程补全");
        result[0].ContextWindow.Should().Be(200000, "本地已有 ContextWindow 应保留，不被远程覆盖");
    }

    /// <summary>
    /// 远程清单未上报 context_length（OpenAI 官方 /v1/models 即如此）时，新增模型不能把「未知」写成 0 —
    /// 机器生成的 models.yml 里的 0 会被 ContextWindowResolver 判成用户配置错误，用户无从修（真机：拉取后每个回合
    /// 抛 CFG001 并退出）。应回落与「未注册模型」相同的保守默认窗口。
    /// </summary>
    [Fact]
    public void Merge_RemoteWithoutContextLength_NewModelFallsBackToConservativeDefault() {
        IReadOnlyList<RemoteModelInfo> remote = [Remote("gpt-4o")];

        var result = ModelListMerger.Merge(null, remote);

        result.Should().HaveCount(1);
        result[0].ContextWindow.Should().Be(ModelInfo.DefaultContextWindow,
            "远程未上报窗口时回落保守默认，不得写 0");
    }

    /// <summary>历史轮次已把 0 写进 models.yml（旧版本生成物）：再次合并且远程仍未上报时应被修正为保守默认值。</summary>
    [Fact]
    public void Merge_BothSidesMissingContextLength_RepairsLocalZero() {
        var local = new List<ModelItemConfig>
        {
            new() { Id = "gpt-4o", DisplayName = "Gpt 4o", ContextWindow = 0 }
        };
        IReadOnlyList<RemoteModelInfo> remote = [Remote("gpt-4o")];

        var result = ModelListMerger.Merge(local, remote);

        result.Should().HaveCount(1);
        result[0].ContextWindow.Should().Be(ModelInfo.DefaultContextWindow, "旧生成物里的 0 应在下次合并时被修正");
    }
}