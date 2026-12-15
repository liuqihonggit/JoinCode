// SYSLIB0050 抑制: 测试中用 FormatterServices 创建未初始化对象验证 dry-run 不调用 session 方法
#pragma warning disable SYSLIB0050
namespace JoinCode.Entry.Tests;

/// <summary>
/// NonInteractiveExecuteStep 单元测试 — BUG-2 回归: dry-run 模式拦截。
/// <para>修复: 在 ProcessUserInputAsync 前检查 Options.DryRun,只输出试跑信息不调用 LLM。</para>
/// </summary>
public sealed class NonInteractiveExecuteStepTests {

    /// <summary>
    /// BUG-2 回归: dry-run 模式应设置 ExitCode=0 并调用 next,不调用 LLM。
    /// 验证手段: session 用未初始化对象,若错误调用 ProcessUserInputAsync 会因字段 NRE 抛异常。
    /// </summary>
    [Fact]
    public async Task DryRun_Should_Not_Call_LLM_And_Set_ExitCode_Zero() {
        // Arrange — dry-run 模式 + 未初始化 session(调用其方法必 NRE)
        await using var step = new NonInteractiveExecuteStep();
        var context = CreateContext(dryRun: true, prompt: "测试提示词");
        var nextCalled = false;

        // Act — dry-run 应在 ProcessUserInputAsync 之前 return,不触碰 session 方法
        await step.InvokeAsync(context, (_, _) => {
            nextCalled = true;
            return Task.CompletedTask;
        }, CancellationToken.None);

        // Assert — dry-run 模式: ExitCode=0,next 被调用,未调用 LLM(未抛 NRE 即证明)
        context.ExitCode.Should().Be(0, "dry-run 模式应设置 ExitCode=0");
        nextCalled.Should().BeTrue("dry-run 模式应继续管道(next 被调用)");
    }

    /// <summary>
    /// BUG-2 回归: 非 dry-run 模式应实际调用 session.ProcessUserInputAsync。
    /// 验证手段: session 用未初始化对象,调用 ProcessUserInputAsync 会因字段 NRE 抛异常,
    /// 该异常被 catch (Exception ex) 捕获并设置 ExitCode=GeneralError。
    /// </summary>
    [Fact]
    public async Task NonDryRun_Should_Call_LLM_ProcessUserInputAsync() {
        // Arrange — 非 dry-run + 未初始化 session(调用 ProcessUserInputAsync 必抛异常)
        await using var step = new NonInteractiveExecuteStep();
        var context = CreateContext(dryRun: false, prompt: "测试提示词");

        // Act — 非 dry-run 会调用 session.ProcessUserInputAsync,因未初始化抛异常被 catch
        await step.InvokeAsync(context, (_, _) => Task.CompletedTask, CancellationToken.None);

        // Assert — 非 dry-run 调用了 LLM(因 NRE 被 catch),ExitCode=GeneralError(非0)
        context.ExitCode.Should().NotBe(0, "非 dry-run 模式调用未初始化 session 应抛异常,被 catch 后 ExitCode=GeneralError");
    }

    /// <summary>
    /// BUG-2 回归: dry-run 模式下空提示词应在 dry-run 检查之前返回 GeneralError。
    /// 验证 dry-run 拦截位于 prompt 非空检查之后(代码顺序: session null → prompt empty → dry-run)。
    /// </summary>
    [Fact]
    public async Task DryRun_With_Empty_Prompt_Should_Return_GeneralError_Before_DryRun() {
        // Arrange — dry-run 但 prompt 为空
        await using var step = new NonInteractiveExecuteStep();
        var context = CreateContext(dryRun: true, prompt: "");
        var nextCalled = false;

        // Act
        await step.InvokeAsync(context, (_, _) => {
            nextCalled = true;
            return Task.CompletedTask;
        }, CancellationToken.None);

        // Assert — 空 prompt 在 dry-run 检查之前就返回 GeneralError
        context.ExitCode.Should().NotBe(0, "空提示词应返回 GeneralError");
        nextCalled.Should().BeFalse("空提示词应直接返回不调用 next");
    }

    /// <summary>
    /// Bug 8 回归: JSON 模式 response 字段始终为空 — NonInteractiveExecuteStep 执行后
    /// 应将 session.LastResponse 赋给 context.FullResponse，供 JSON 信封输出。
    /// 验证手段: IsRunning=false 让 ProcessUserInputAsync 直接 return，反射预设 LastResponse，
    /// 断言 context.FullResponse 被赋值为预设值。
    /// </summary>
    [Fact]
    public async Task Execute_Should_Populate_FullResponse_From_Session_LastResponse() {
        await using var step = new NonInteractiveExecuteStep();
        var context = CreateContext(dryRun: false, prompt: "测试提示词");
        // IsRunning=false → ProcessUserInputAsync 直接 return（不触碰 _controller）
        typeof(CliSession).GetProperty("IsRunning")!.SetValue(context.Session, false);
        // 反射预设 LastResponse（模拟 StreamResponseAsync 成功后的赋值）
        typeof(CliSession).GetProperty("LastResponse")!.SetValue(context.Session, "AI 回应内容");

        await step.InvokeAsync(context, (_, _) => Task.CompletedTask, CancellationToken.None);

        context.FullResponse.Should().Be("AI 回应内容",
            "NonInteractiveExecuteStep 应将 session.LastResponse 赋给 context.FullResponse 供 JSON 信封输出");
    }

    /// <summary>
    /// Bug 27 回归: 连接拒绝被包装为 InvalidOperationException 后,ClassifyException 应返回 LlmCallFailed 而非 GeneralError。
    /// 根因: CliSession.cs:429 把 HttpRequestException(连接拒绝)包装成 InvalidOperationException,
    /// 消息 "由于目标计算机积极拒绝" 不含 IsLlmError 关键词,落入兜底 rc=1。
    /// 修复: 扩展 IsLlmError 覆盖网络错误关键词(连接/refused/unreachable/网络/network)。
    /// </summary>
    [Theory]
    [InlineData("由于目标计算机积极拒绝，无法连接。 (localhost:9999)", "中文连接拒绝")]
    [InlineData("LLM 请求失败", "CliSession 默认消息")]
    [InlineData("网络不可达", "中文网络错误")]
    [InlineData("Connection refused (localhost:9999)", "英文连接拒绝")]
    [InlineData("Network unreachable", "英文网络不可达")]
    [InlineData("[LLM.StreamingChatCompletion] HTTP 429: rate limited", "HTTP 429 错误")]
    public void ClassifyException_ConnectionError_Should_Return_LlmCallFailed(string message, string description) {
        var ex = new InvalidOperationException(message);
        var (exitCode, errorCode) = NonInteractiveExecuteStep.ClassifyException(ex);
        exitCode.Should().Be(ExitCode.LlmCallFailed,
            $"{description}: 连接/网络错误应归类为 LLM 调用失败(rc=10)而非 GeneralError(rc=1)");
        errorCode.Should().Be("LLM_CALL_FAILED");
    }

    /// <summary>
    /// vv099 回归：HttpRequestException 被包为 InvalidOperationException 后，
    /// 外层 Message 不含 IsLlmError 关键词时，ClassifyException 应递归检查 InnerException 类型。
    /// 修复前：落入 _ => (GeneralError, "RUNTIME_ERROR")，误判为通用错误。
    /// 修复后：递归发现 InnerException 是 HttpRequestException → (LlmCallFailed, "LLM_HTTP_ERROR")。
    /// </summary>
    [Fact]
    public void ClassifyException_WithInnerHttpRequestException_Should_Return_LlmCallFailed() {
        var inner = new HttpRequestException("connection reset by peer");
        var ex = new InvalidOperationException("some generic wrapper", inner);
        var (exitCode, errorCode) = NonInteractiveExecuteStep.ClassifyException(ex);
        exitCode.Should().Be(ExitCode.LlmCallFailed,
            "InnerException 是 HttpRequestException 应递归归类为 LLM 调用失败(rc=10)而非 GeneralError(rc=1)");
        errorCode.Should().Be("LLM_HTTP_ERROR");
    }

    /// <summary>
    /// 通用排查清单只在错误本身没说清时补 — 真机上 Hub 返回「凭据已被上游拒绝…
    /// 请更新对应环境变量后重启 jcchub」，紧跟一句「请检查 1/2/3」会让用户不知道听哪句。
    /// </summary>
    [Theory]
    [InlineData("HTTP 400: 凭据已被上游拒绝：deepseek（环境变量 DEEPSEEK_API_KEY） —— 请更新对应环境变量后重启 jcchub", false)]
    [InlineData("API Key 未设置，请运行 /login 完成配置", false)]
    [InlineData("凭据不可用，建议先执行 /doctor 看诊断", false)]
    [InlineData("Connection refused (localhost:9999)", true)]
    [InlineData("LLM 请求失败", true)]
    [InlineData("", true)]
    public void NeedsGenericChecklist_SkipsWhenMessageAlreadyCarriesNextStep(string message, bool expected) =>
        NonInteractiveExecuteStep.NeedsGenericChecklist(message).Should().Be(expected);

    /// <summary>
    /// Hub 模式（ADR 0155）忽略 --vendor/-m，但必须说出来 — 真机带 -m gpt-4o 时横幅仍是「模型: 未设置」，
    /// 用户只会以为参数坏了，然后被一条凭据 400 彻底带偏。
    /// </summary>
    [Fact]
    public void DescribeIgnoredProviderFlags_ReportsVendorAndModel() {
        var options = new CommandLineOptions { Vendor = "openai", Model = "gpt-4o" };

        var note = NonInteractiveExecuteStep.DescribeIgnoredProviderFlags(options);

        note.Should().NotBeNull();
        note.Should().Contain("--vendor openai").And.Contain("-m gpt-4o").And.Contain("/model");
    }

    [Fact]
    public void DescribeIgnoredProviderFlags_ReturnsNullWhenNothingPassed() {
        NonInteractiveExecuteStep.DescribeIgnoredProviderFlags(new CommandLineOptions()).Should().BeNull();
    }

    private static StartupContext CreateContext(bool dryRun, string prompt) {
        var config = new WorkflowConfig {
            Provider = new ProviderConfig {
                ApiKey = "sk-test-key",
                Vendor = "openai",
                ModelId = "gpt-4o",
            }
        };

        // 用未初始化对象创建 CliSession — dry-run 模式不调用其方法所以安全;
        // 非 dry-run 模式调用 ProcessUserInputAsync 会因字段 NRE 抛异常,正好验证 LLM 被调用
        var session = (CliSession)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(CliSession));
        // IsRunning 默认 false(未初始化),需设为 true 否则 ProcessUserInputAsync 第237行直接 return
        typeof(CliSession).GetProperty("IsRunning")!.SetValue(session, true);

        return new StartupContext {
            Config = config,
            Options = new CommandLineOptions { DryRun = dryRun, NonInteractive = true },
            Host = new Mock<IHost>().Object,
            FileSystem = new InMemoryFileSystem(),
            Session = session,
            NonInteractivePrompt = prompt,
        };
    }
}
