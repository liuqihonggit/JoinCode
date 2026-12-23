namespace Core.Tests.Prompts;

/// <summary>记忆提示词纪律契约：可推导不写、踩坑写当前条件、不无条件信任记忆、两次才记录。</summary>
[Trait("Category", "Unit")]
public class MemoryPromptGuidanceTests {
    [Fact]
    public async Task MemorySection_ContainsRecordingAndTrustConstraints() {
        var options = new SystemPromptProviderOptions {
            FileSystem = new global::Testing.Common.Services.InMemoryFileSystem(),
        };
        using var scope = PromptConfigSnapshot.EnterScope(options);

        var content = await MemorySection.GetContentAsync();

        content.Should().NotBeNull();
        content.Should().Contain("<memory_context>");
        content.Should().Contain("</memory_context>");
        content.Should().Contain("## 写记忆");
        content.Should().Contain("只记不可从代码、git 或现状推导");
        content.Should().Contain("踩坑记录写清当前条件");
        content.Should().Contain("不要无条件信任记忆");
    }

    [Fact]
    public void ExtractMemoriesPrompt_ContainsConditionAndTwoStrikeConstraints() {
        var prompt = ExtractMemoriesSection.BuildExtractAutoOnlyPrompt(5, string.Empty, skipIndex: true);

        prompt.Should().Contain("可推导的一律不写");
        prompt.Should().Contain("当前条件");
        prompt.Should().Contain("出现两次以上");
        prompt.Should().Contain("性能优化结论");
    }

    [Fact]
    public async Task ProviderSections_KeepSnapshotScope_OutsideGetSectionsEnumeration() {
        var fs = new global::Testing.Common.Services.InMemoryFileSystem();
        await using var provider = new DefaultSystemPromptProvider(fs, new SystemPromptProviderOptions { FileSystem = fs });

        var memorySection = provider.GetSections().Single(section => section.Name == "memory");
        var content = await memorySection.ComputeValueTaskAsync();

        content.Should().NotBeNull();
        content.Should().Contain("## 写记忆");
        content.Should().Contain("不要无条件信任记忆");
    }
}