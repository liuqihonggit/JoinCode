namespace JoinCode.Entry.Tests;

/// <summary>
/// NonInteractivePromptStep 单元测试 — 验证 --file 提示词文件来源：
/// 优先级（显式 -p &gt; --file &gt; stdin 回退）、文件缺失显式报错不回退 stdin、多行中文与 BOM 处理。
/// </summary>
[Collection("ConsoleOutput")]
public class NonInteractivePromptStepTests {
    private const string PromptFileName = "prompt.txt";

    [Fact]
    public async Task FileRead_MultiLineUtf8Chinese_ShouldUseFileContent() {
        // Arrange — 文件内多行中文提示词
        await using var step = new NonInteractivePromptStep();
        await using var fs = new InMemoryFileSystem();
        var expected = "第一行：你好\n第二行：解释这段代码\n";
        await fs.WriteAllTextAsync(PromptFileName, expected, CancellationToken.None);
        var context = CreateContext(new CommandLineOptions { PromptFile = PromptFileName }, fs);
        var nextCalled = false;

        // Act
        await step.InvokeAsync(context, (_, _) => {
            nextCalled = true;
            return Task.CompletedTask;
        }, CancellationToken.None);

        // Assert — 提示词取自文件内容，管道继续
        nextCalled.Should().BeTrue();
        context.ExitCode.Should().Be(0);
        context.NonInteractivePrompt.Should().Be(expected);
    }

    [Fact]
    public async Task FileMissing_ShouldReportError_NotFallbackStdin() {
        // Arrange — 文件不存在，内存 FS 中未写入任何文件
        await using var step = new NonInteractivePromptStep();
        await using var fs = new InMemoryFileSystem();
        var context = CreateContext(new CommandLineOptions { PromptFile = "missing.txt" }, fs);
        var nextCalled = false;

        // Act — 不向 stdin 注入任何内容；若错误回退 stdin 会读到空串走到空提示词分支
        await step.InvokeAsync(context, (_, _) => {
            nextCalled = true;
            return Task.CompletedTask;
        }, CancellationToken.None);

        // Assert — 显式文件错误，非零退出码，不继续管道
        nextCalled.Should().BeFalse("文件不可读时不应继续执行管道");
        context.ExitCode.Should().NotBe(0);
        var error = context.StructuredError;
        Assert.NotNull(error);
        error.Code.Should().Be("ARG_PROMPT_FILE_UNREADABLE");
        context.NonInteractivePrompt.Should().BeNull();
    }

    [Fact]
    public async Task PromptTakesPrecedenceOverFile_FileMissingStillUsesPrompt() {
        // Arrange — -p 文本与 --file 并存，文件指向不存在的路径
        await using var step = new NonInteractivePromptStep();
        await using var fs = new InMemoryFileSystem();
        var context = CreateContext(
            new CommandLineOptions { Prompt = "显式提示词", PromptFile = "missing.txt" }, fs);
        var nextCalled = false;

        // Act
        await step.InvokeAsync(context, (_, _) => {
            nextCalled = true;
            return Task.CompletedTask;
        }, CancellationToken.None);

        // Assert — 显式 -p 文本优先，文件不被读取
        nextCalled.Should().BeTrue();
        context.ExitCode.Should().Be(0);
        context.NonInteractivePrompt.Should().Be("显式提示词");
    }

    [Fact]
    public async Task NoFile_NoPrompt_ShouldFallbackToStdin() {
        // Arrange — 无 --file 且无 -p：旧 stdin 回退行为保持不变
        await using var step = new NonInteractivePromptStep();
        await using var fs = new InMemoryFileSystem();
        var context = CreateContext(new CommandLineOptions(), fs);
        var originalIn = Console.In;
        Console.SetIn(new StringReader("stdin 提示词"));
        var nextCalled = false;
        try {
            // Act
            await step.InvokeAsync(context, (_, _) => {
                nextCalled = true;
                return Task.CompletedTask;
            }, CancellationToken.None);
        } finally {
            Console.SetIn(originalIn);
        }

        // Assert — 提示词来自 stdin，管道继续
        nextCalled.Should().BeTrue();
        context.ExitCode.Should().Be(0);
        context.NonInteractivePrompt.Should().Be("stdin 提示词");
    }

    [Fact]
    public async Task FileRead_WithUtf8Bom_ShouldStripLeadingBom() {
        // Arrange — 带 UTF-8 BOM 签名的原始字节
        await using var step = new NonInteractivePromptStep();
        await using var fs = new InMemoryFileSystem();
        var body = "你好，解释这段代码";
        var preamble = Encoding.UTF8.GetPreamble();
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var bytes = new byte[preamble.Length + bodyBytes.Length];
        Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
        Buffer.BlockCopy(bodyBytes, 0, bytes, preamble.Length, bodyBytes.Length);
        await fs.WriteAllBytesAsync(PromptFileName, bytes, CancellationToken.None);
        var context = CreateContext(new CommandLineOptions { PromptFile = PromptFileName }, fs);
        var nextCalled = false;

        // Act
        await step.InvokeAsync(context, (_, _) => {
            nextCalled = true;
            return Task.CompletedTask;
        }, CancellationToken.None);

        // Assert — 提示词不含残留 BOM 字符
        nextCalled.Should().BeTrue();
        var prompt = context.NonInteractivePrompt;
        Assert.NotNull(prompt);
        prompt[0].Should().NotBe('\uFEFF');
        prompt.Should().Be(body);
    }

    private static StartupContext CreateContext(CommandLineOptions options, IFileSystem fs) {
        var config = new WorkflowConfig {
            Provider = new ProviderConfig {
                ApiKey = "sk-test",
                Vendor = "openai",
                ModelId = "gpt-4o",
            }
        };

        return new StartupContext {
            Config = config,
            Options = options,
            Host = new Mock<IHost>().Object,
            FileSystem = fs,
        };
    }
}
