// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
namespace Composition.Tests.Commands;

/// <summary>
/// /add-dir 命令单元测试 — 覆盖空参列目录/目录不存在/成功添加(信任联动+会话提示)/
/// 重复添加/--remember 持久化(设置文件 JSON 数组,含重复幂等与写盘失败)/工作区服务缺失降级/已信任不重复信任
/// <para>IWorkspaceService 经 CommandServices 字段注入;ITrustFolderManager 经 DI 注入;
/// 目录存在性与设置文件经 InMemoryFileSystem 验证</para>
/// </summary>
[Collection("command-output")]
public sealed class AddDirCommandTest {
    private static (AddDirCommand Command, Mock<IWorkspaceService> Workspace, Mock<ITrustFolderManager> Trust, Mock<IConfigurationService> Config, ChatCommandContext Context, IFileSystem Fs) Arrange(
        string arguments = "",
        Mock<IWorkspaceService>? workspaceOverride = null,
        bool withWorkspace = true,
        Mock<ITrustFolderManager>? trustOverride = null,
        Mock<IConfigurationService>? configOverride = null,
        bool addReturns = true,
        IReadOnlyList<string>? additionalDirs = null,
        IFileSystem? fileSystem = null) {
        var workspace = workspaceOverride ?? new Mock<IWorkspaceService>();
        workspace.Setup(w => w.AddDirectory(It.IsAny<string>())).Returns(addReturns);
        workspace.Setup(w => w.GetAdditionalDirectories()).Returns(additionalDirs ?? []);

        var trust = trustOverride ?? new Mock<ITrustFolderManager>();
        if (trustOverride is null) {
            trust.Setup(t => t.IsTrusted(It.IsAny<string>())).Returns(false);
        }

        var config = configOverride ?? new Mock<IConfigurationService>();
        if (configOverride is null) {
            config.Setup(c => c.GetAsync("permissions.additionalDirectories", It.IsAny<CancellationToken>()))
                .ReturnsAsync((string?)null);
            config.Setup(c => c.SetAsync("permissions.additionalDirectories", It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
        }

        var fs = fileSystem ?? TestFileSystem.Current;
        var services = CommandTestHarness.CreateServices(
            fileSystem: fs,
            workspaceService: withWorkspace ? workspace.Object : null,
            configureDi: di => {
                di.AddSingleton(trust.Object);
                di.AddSingleton(config.Object);
            });
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new AddDirCommand(), workspace, trust, config, context, fs);
    }

    [Fact]
    public async Task Execute_EmptyArgs_ListsCurrentDirectories() {
        var (cmd, _, _, _, context, _) = Arrange(arguments: "", additionalDirs: [@"C:\extra\a", @"C:\extra\b"]);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
        output.Should().Contain("当前额外工作目录:");
        output.Should().Contain(@"C:\extra\a");
        output.Should().Contain(@"C:\extra\b");
    }

    [Fact]
    public async Task Execute_EmptyArgs_NoExtraDirectories_ShowsUsageInsteadOfSilence() {
        var (cmd, _, _, _, context, _) = Arrange(arguments: "");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.IsHandled.Should().BeTrue();
        output.Should().Contain("当前没有额外工作目录");
        output.Should().Contain("/add-dir <path>");
    }

    [Fact]
    public async Task Execute_EmptyArgs_WithoutWorkspaceService_ShowsUsage() {
        var (cmd, _, _, _, context, _) = Arrange(arguments: "", withWorkspace: false);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("工作区服务不可用");
        output.Should().Contain("/add-dir <path>");
    }

    [Fact]
    public async Task Execute_FilePath_ShowsNotDirectoryWithoutAdding() {
        var (cmd, workspace, _, _, context, fs) = Arrange(arguments: "");
        var filePath = Path.Combine(fs.GetCurrentDirectory(), "probe-file.md");
        fs.CreateDirectory(fs.GetCurrentDirectory());
        await fs.WriteAllTextAsync(filePath, "x", CancellationToken.None);
        var fileContext = CommandTestHarness.CreateContext(
            context.GetCommandServices(), arguments: filePath);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(fileContext));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain($"路径不是目录: {filePath}");
        output.Should().NotContain("目录不存在");
        workspace.Verify(w => w.AddDirectory(It.IsAny<string>()), Times.Never, "文件路径不能当工作目录");
    }

    [Fact]
    public async Task Execute_CurrentDirectory_RejectedAsAlreadyInWorkspace() {
        var (cmd, workspace, _, _, context, fs) = Arrange(arguments: "");
        var cwd = fs.GetCurrentDirectory();
        fs.CreateDirectory(cwd);
        var cwdContext = CommandTestHarness.CreateContext(
            context.GetCommandServices(), arguments: cwd);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(cwdContext));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain($"当前目录已在工作区中: {cwd}");
        workspace.Verify(w => w.AddDirectory(It.IsAny<string>()), Times.Never, "当前目录无需加入额外目录");
    }

    [Fact]
    public async Task Execute_MissingDirectory_ShowsErrorWithoutAdding() {
        var (cmd, workspace, _, _, context, _) = Arrange(arguments: @"C:\no-such-dir");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("目录不存在: C:\\no-such-dir");
        workspace.Verify(w => w.AddDirectory(It.IsAny<string>()), Times.Never, "目录不存在时不应添加");
    }

    [Fact]
    public async Task Execute_ExistingDirectory_AddsAndTrustsDirectory() {
        var dir = Path.Combine(Path.GetTempPath(), "adddir-basic");
        var (cmd, workspace, trust, _, context, fs) = Arrange(arguments: dir);
        fs.CreateDirectory(dir);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        var fullPath = Path.GetFullPath(dir);
        workspace.Verify(w => w.AddDirectory(fullPath), Times.Once, "应添加 GetFullPath 归一后的目录");
        trust.Verify(t => t.Trust(fullPath), Times.Once, "添加成功时应联动信任该目录");
        output.Should().Contain($"已添加工作目录: {fullPath} (仅本次会话)");
        output.Should().Contain("/permissions workspace 管理工作区目录");
    }

    [Fact]
    public async Task Execute_AlreadyAddedDirectory_ShowsExistsWithoutRetrust() {
        var dir = Path.Combine(Path.GetTempPath(), "adddir-dup");
        var (cmd, workspace, trust, _, context, fs) = Arrange(arguments: dir, addReturns: false);
        fs.CreateDirectory(dir);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain($"目录已存在: {Path.GetFullPath(dir)}");
        trust.Verify(t => t.Trust(It.IsAny<string>()), Times.Never, "重复添加不应再次触发信任");
    }

    [Fact]
    public async Task Execute_QuotedPathWithSpaces_AddsDirectory() {
        var dir = Path.Combine(Path.GetTempPath(), "adddir space");
        var (cmd, workspace, _, _, context, fs) = Arrange(arguments: $"\"{dir}\"");
        fs.CreateDirectory(dir);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        workspace.Verify(w => w.AddDirectory(Path.GetFullPath(dir)), Times.Once,
            "外层引号是手输分隔符，不能留在路径里导致「目录不存在」");
        output.Should().Contain("已添加工作目录:");
    }

    [Fact]
    public async Task Execute_WithRemember_PersistsToLocalSettings() {
        var dir = Path.Combine(Path.GetTempPath(), "adddir-remember");
        var (cmd, _, _, _, context, fs) = Arrange(arguments: $"{dir} --remember");
        fs.CreateDirectory(dir);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        var fullPath = Path.GetFullPath(dir);
        output.Should().Contain($"已添加工作目录: {fullPath} (已保存到本地设置)");
        (await ReadPersistedDirectoriesAsync(fs)).Should().Equal([fullPath], "--remember 应把目录写入设置文件的 additionalDirectories 数组");
    }

    [Fact]
    public async Task Execute_WithRemember_PersistFailure_DoesNotClaimSaved() {
        var dir = Path.Combine(Path.GetTempPath(), "adddir-remember-fail");
        var inner = TestFileSystem.Current;
        inner.CreateDirectory(dir);
        var failingFs = new Mock<IFileSystem>();
        failingFs.Setup(f => f.DirectoryExists(It.IsAny<string>())).Returns<string>(inner.DirectoryExists);
        failingFs.Setup(f => f.FileExists(It.IsAny<string>())).Returns<string>(inner.FileExists);
        failingFs.Setup(f => f.GetCurrentDirectory()).Returns(inner.GetCurrentDirectory());
        failingFs.Setup(f => f.EditFileAsync(It.IsAny<string>(),
                It.IsAny<Func<byte[], CancellationToken, Task<EditFileTransformResult<bool>>>>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("磁盘不可写"));
        var (cmd, _, _, _, context, _) = Arrange(arguments: $"{dir} --remember", fileSystem: failingFs.Object);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("本次生效，但保存设置失败");
        output.Should().NotContain("已保存到本地设置", "写盘失败不得回报已保存");
    }

    [Fact]
    public async Task Execute_RememberAlreadyPersisted_DoesNotDuplicate() {
        var dir = Path.Combine(Path.GetTempPath(), "adddir-remember-dup");
        var (cmd, _, _, _, context, fs) = Arrange(arguments: $"{dir} --remember");
        fs.CreateDirectory(dir);
        var fullPath = Path.GetFullPath(dir);
        await SeedPersistedDirectoryAsync(fs, fullPath);

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        (await ReadPersistedDirectoriesAsync(fs)).Should().Equal([fullPath], "目录已在持久化列表时不应重复写入相同目录");
    }

    private static async Task SeedPersistedDirectoryAsync(IFileSystem fs, string directory) {
        var root = new System.Text.Json.Nodes.JsonObject {
            ["current"] = new System.Text.Json.Nodes.JsonObject {
                ["permissions"] = new System.Text.Json.Nodes.JsonObject {
                    ["additionalDirectories"] = new System.Text.Json.Nodes.JsonArray(directory),
                },
            },
        };
        var settingsPath = AppDataConstants.Paths.SettingsFilePath;
        await fs.WriteAllTextAsync(settingsPath, ConfigTextFormat.FromJson(settingsPath, root.ToJsonString()));
    }

    private static async Task<string[]> ReadPersistedDirectoriesAsync(IFileSystem fs) {
        var settingsPath = AppDataConstants.Paths.SettingsFilePath;
        var json = ConfigTextFormat.ToJson(settingsPath, await fs.ReadAllTextAsync(settingsPath));
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("current").GetProperty("permissions")
            .GetProperty("additionalDirectories").EnumerateArray()
            .Select(e => e.GetString() ?? string.Empty).ToArray();
    }

    [Fact]
    public async Task Execute_WithoutWorkspaceService_DoesNotThrow() {
        var dir = Path.Combine(Path.GetTempPath(), "adddir-nows");
        var (cmd, workspace, _, _, context, fs) = Arrange(arguments: dir, withWorkspace: false);
        fs.CreateDirectory(dir);

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue("工作区服务缺失应优雅降级而非抛异常");
        workspace.Verify(w => w.AddDirectory(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Execute_TrustedDirectory_DoesNotRetrust() {
        var dir = Path.Combine(Path.GetTempPath(), "adddir-trusted");
        var trust = new Mock<ITrustFolderManager>();
        trust.Setup(t => t.IsTrusted(It.IsAny<string>())).Returns(true);
        var (cmd, _, trustMock, _, context, fs) = Arrange(arguments: dir, trustOverride: trust);
        fs.CreateDirectory(dir);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        trustMock.Verify(t => t.Trust(It.IsAny<string>()), Times.Never, "目录已信任时不应重复调用 Trust");
        output.Should().Contain("已添加工作目录:", "已信任不影响目录添加主路径");
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new AddDirCommand();
        cmd.Name.Should().Be("add-dir");
        cmd.Usage.Should().Be("/add-dir <path> [--remember]");
    }
}
