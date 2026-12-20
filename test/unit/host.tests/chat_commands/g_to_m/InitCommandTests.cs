namespace Host.Tests.ChatCommands;


/// <summary>
/// InitCommand 单元测试 — 覆盖 /init quick 路径
/// 验证目标:统一使用 AppDataConstants.AppDataFolder 创建目录和写入文件
/// </summary>
public sealed class InitCommandTests {
    [Fact]
    public void Name_Should_Be_init() {
        var cmd = new InitCommand();
        cmd.Name.Should().Be("init");
    }

    [Fact]
    public void Description_Should_Not_Be_Empty() {
        var cmd = new InitCommand();
        cmd.Description.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Usage_Should_Start_With_Slash() {
        var cmd = new InitCommand();
        cmd.Usage.Should().StartWith("/init");
    }

    [Fact]
    public void IsHidden_Should_Be_False() {
        var cmd = new InitCommand();
        cmd.IsHidden.Should().BeFalse();
    }

    [Fact]
    public async Task Execute_WithQuick_Should_Create_JccDirectory_Using_AppDataConstants() {
        await using var fs = new InMemoryFileSystem();
        var cwd = "/test/init-unit";
        fs.SetCurrentDirectory(cwd);

        var expectedJccDir = Path.Combine(cwd, AppDataConstants.AppDataFolder);

        var cmd = new InitCommand();
        var context = BuildContext("quick", fs);

        // Act
        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        // Assert — 目录创建使用 AppDataConstants.AppDataFolder
        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
        fs.DirectoryExists(expectedJccDir).Should().BeTrue(
            $"应使用 AppDataConstants.AppDataFolder ('{AppDataConstants.AppDataFolder}') 创建目录");
    }

    [Fact]
    public async Task Execute_WithQuick_Should_Write_Files_To_AppDataConstants_Path() {
        await using var fs = new InMemoryFileSystem();
        var cwd = "/test/init-files";
        fs.SetCurrentDirectory(cwd);

        var expectedJccDir = Path.Combine(cwd, AppDataConstants.AppDataFolder);
        // 规则文件必须落在 ProjectRulesLoader 扫描的 rules/ 子目录，否则生成完不会被加载
        var expectedRulesFile = Path.Combine(expectedJccDir, AppDataConstants.RulesFolderName, AppDataConstants.ProjectRulesFileName);
        var expectedSettingsFile = Path.Combine(expectedJccDir, AppDataConstants.SettingsFileName);

        var cmd = new InitCommand();
        var context = BuildContext("quick", fs);

        // Act
        await cmd.ExecuteAsync(context).ConfigureAwait(true);

        // Assert — 文件应写入 AppDataConstants.AppDataFolder 路径
        fs.FileExists(expectedRulesFile).Should().BeTrue(
            "project_rules.md 应写入 .jcc/rules/ 路径（规则加载器扫描点）");
        fs.FileExists(expectedSettingsFile).Should().BeTrue(
            "settings.yml 应写入 AppDataConstants.AppDataFolder 路径");

        // 验证文件内容非空
        var rulesContent = await fs.ReadAllText(expectedRulesFile);
        rulesContent.Should().Contain("项目规则");

        // P8: settings.yml 极简（不含 vendor 内联），供应商配置由 Hub 服务端管理
        var settingsContent = await fs.ReadAllText(expectedSettingsFile);
        settingsContent.Should().Contain("autoFetchModels", "骨架应启用 autoFetchModels");
        settingsContent.Should().Contain("profile", "极简 settings.yml 应含 current.profile 指针");

        // DSG069: 单文件配置 —— 不再生成 current/ 十子文件骨架
        var currentDir = Path.Combine(expectedJccDir, "current");
        fs.DirectoryExists(currentDir).Should().BeFalse("DSG069 起配置统一落 settings 单文件，不再拆 current/ 子文件");
        settingsContent.Should().NotContain("searchProviders:", "极简骨架不应内联由 Hub 管理的节点");
    }

    [Fact]
    public async Task Execute_WithQuickAlias_Q_Should_Behave_Like_Quick() {
        // Arrange — "q" 是 "quick" 的别名
        await using var fs = new InMemoryFileSystem();
        var cwd = "/test/init-q";
        fs.SetCurrentDirectory(cwd);

        var expectedJccDir = Path.Combine(cwd, AppDataConstants.AppDataFolder);

        var cmd = new InitCommand();
        var context = BuildContext("q", fs);

        // Act
        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        // Assert
        result.ShouldContinue.Should().BeTrue();
        fs.DirectoryExists(expectedJccDir).Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WithQuick_Should_Not_Throw_When_ConfigService_Unavailable() {
        // Arrange — ServiceProvider 为 null 时,RegisterProjectConfigAsync 应安全跳过
        await using var fs = new InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/init-no-config");

        var cmd = new InitCommand();
        var context = new ChatCommandContext {
            Arguments = "quick",
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = fs,
                // ServiceProvider 故意留 null
            }),
        };

        // Act
        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        // Assert — 不应抛异常,应正常返回
        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WithQuick_Should_Skip_Existing_Files() {
        // Arrange — 已存在的文件不应被覆盖
        await using var fs = new InMemoryFileSystem();
        var cwd = "/test/init-existing";
        fs.SetCurrentDirectory(cwd);

        var jccDir = Path.Combine(cwd, AppDataConstants.AppDataFolder);
        var rulesFile = Path.Combine(jccDir, "project_rules.md");
        var existingContent = "# 已有规则\n\n不应被覆盖\n";
        await fs.WriteAllTextAsync(rulesFile, existingContent, CancellationToken.None).ConfigureAwait(true);

        var cmd = new InitCommand();
        var context = BuildContext("quick", fs);

        // Act
        await cmd.ExecuteAsync(context).ConfigureAwait(true);

        // Assert — 文件内容应保持不变
        var content = await fs.ReadAllText(rulesFile);
        content.Should().Be(existingContent, "已存在的 project_rules.md 不应被覆盖");
    }

    [Fact]
    public async Task Execute_WithUnknownArg_Should_Not_StartInit() {        // `/init --bad` 曾直接进入 AI 模式：白等一轮模型调用，还注册了项目配置
        await using var fs = new InMemoryFileSystem();
        var cwd = "/test/init-unknown-arg";
        fs.SetCurrentDirectory(cwd);

        var result = await new InitCommand().ExecuteAsync(BuildContext("--bad", fs)).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
        fs.DirectoryExists(Path.Combine(cwd, AppDataConstants.AppDataFolder))
            .Should().BeFalse("未知参数应直接拒绝，不能开始初始化");
    }

    /// <summary>
    /// JCC_APP_DATA_FOLDER 为绝对路径时，项目级目录不能跟着变成用户数据目录：
    /// 真机隔离 appdata 下 /init quick 把规则/设置写进了 appdata，项目里一个文件都没建（P1）。
    /// 项目级目录的唯一真相是 ProjectConfigFolderName（固定 ".jcc"）。
    /// </summary>
    [Fact]
    public async Task Execute_WithQuick_WhenAppDataFolderIsAbsolute_KeepsProjectFilesInProject() {
        await using var fs = new InMemoryFileSystem();
        var cwd = "/test/init-absolute";
        fs.SetCurrentDirectory(cwd);

        // 不改进程级 AppDataConstants（Host.Tests 并行执行，改静态根会让同时解析物理 TokenStorage 的用例
        // 在 Linux 上尝试创建 /user/home 而随机红）；根类对绝对 AppDataFolder 的回退语义用局部实例直接验。
        var rootedPaths = AppDataConstants.Paths with { AppDataFolder = "/user/home/.jcc" };
        rootedPaths.ProjectSettingsPath("/test/proj").Replace('\\', '/')
            .Should().Be("/test/proj/.jcc/" + AppDataConstants.SettingsFileName,
                "AppDataFolder 为绝对路径时项目级目录仍必须是项目内 .jcc");

        var result = await new InitCommand().ExecuteAsync(BuildContext("quick", fs)).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
        var projectRules = Path.Combine(
            cwd,
            AppDataConstants.Paths.ProjectConfigFolderName,
            AppDataConstants.RulesFolderName,
            AppDataConstants.ProjectRulesFileName);
        fs.FileExists(projectRules).Should().BeTrue("项目规则必须落在项目 .jcc/rules/");
        fs.FileExists("/user/home/.jcc/rules/project_rules.md")
            .Should().BeFalse("项目级文件不能跟着 JCC_APP_DATA_FOLDER 跑进用户数据目录");
    }

    private static ChatCommandContext BuildContext(string arguments, IFileSystem fs) {        return new ChatCommandContext {
            Arguments = arguments,
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = fs,
            }),
        };
    }
}