namespace Llm.Agents.Tests.Coordinator;

/// <summary>
/// meeting.json 加载器的错误归因测试。
/// <para>用户最容易踩的两类：把目录当配置传、JSON 写坏。前者要说明「这是目录」，
/// 后者要给中文定位且 Tail 不重复；英文异常原文只进诊断日志。</para>
/// </summary>
public sealed class MeetingConfigLoaderTests {
    [Fact]
    public async Task LoadAsync_DirectoryPath_ReportsDirectoryInsteadOfMissingFile() {
        await using var fs = new IO.FileSystem.InMemoryFileSystem();
        var directory = System.IO.Path.GetFullPath("meeting-dir");
        fs.CreateDirectory(directory);
        var loader = new MeetingConfigLoader(fs);

        var result = await loader.LoadAsync(directory);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("目录");
        result.ErrorMessage.Should().NotContain("配置文件不存在");
        result.Validation.Errors.Should().ContainSingle();
        result.Validation.Errors[0].Fix.Should().Contain("具体文件路径");
    }

    [Fact]
    public async Task LoadAsync_MalformedJson_ReportsChineseLocationWithoutRawEnglish() {
        await using var fs = new IO.FileSystem.InMemoryFileSystem();
        var file = System.IO.Path.GetFullPath(System.IO.Path.Combine("meeting-bad", "meeting.json"));
        var directory = System.IO.Path.GetDirectoryName(file)
            ?? throw new InvalidOperationException("测试路径必须包含目录");
        fs.CreateDirectory(directory);
        await fs.WriteAllTextAsync(file, "{\n  \"meeting_name\": \"周会\",\n  \"members\": [\n");
        var loader = new MeetingConfigLoader(fs);

        var result = await loader.LoadAsync(file);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("JSON 语法错误");
        result.ErrorMessage.Should().Contain("第 4 行", "定位应指向真正断掉的位置（从 1 开始计数）");
        result.ErrorMessage.Should().NotContain("Expected depth", "英文异常原文不能直接给用户");
        result.Validation.Errors.Should().ContainSingle("加载错误只保留一条四要素记录，避免界面重复");
    }

    [Fact]
    public async Task LoadAsync_MissingFile_StillReportsMissingFile() {
        await using var fs = new IO.FileSystem.InMemoryFileSystem();
        var file = System.IO.Path.GetFullPath(System.IO.Path.Combine("meeting-missing", "meeting.json"));
        var loader = new MeetingConfigLoader(fs);

        var result = await loader.LoadAsync(file);

        result.ErrorMessage.Should().Contain("配置文件不存在");
        result.ErrorMessage.Should().NotContain("目录");
    }
}
