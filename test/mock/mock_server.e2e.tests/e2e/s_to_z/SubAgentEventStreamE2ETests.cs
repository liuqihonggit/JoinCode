// JCC1017 抑制: 存量手写 JSON, 后续改为 DTO+JsonContext
// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
#pragma warning disable JCC1017
namespace MockServer.E2E.Tests.E2E;

/// <summary>
/// 子代理事件流实弹 E2E — 真实 OpenAI.MockServer 进程 + 进程内 GUI 同源引擎
/// （EngineSessionFactory.CreateGuiSessionAsync，与 JoinCodeGui.JccChatSession 完全同链路），
/// 验证 Agent 工具的两条 spawn 路径都能把子代理事件送入主事件流：
/// ① 显式 subagent_type + run_in_background=false → 前台流式路径（AgentStarted/带身份活动/AgentFinished 全量）
/// ② 省略 subagent_type → fork 后台路径（AgentStarted 即时可见，终态经通道/通知回填）
/// <para>
/// 注：ADR 0172 P4 起 agent 工具默认后台（执行权在后台，前台只做展示），
/// 本类①号用例断言的是前台流式链路本身，故必须显式 run_in_background=false；
/// 默认后台语义由 AgentBackgroundSpawnMiddlewareTests 与后台事件链路覆盖。
/// </para>
/// </summary>
[Collection("SubAgentEventSerial")]
[Trait("Category", "Integration")]
public sealed class SubAgentEventStreamE2ETests {
    private readonly ITestOutputHelper _output;

    public SubAgentEventStreamE2ETests(ITestOutputHelper output) => _output = output;

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task AgentToolSpawn_ShouldEmitAgentEventsThroughMainStream() {
        const string args = "{\"name\":\"e2e-sub\",\"subagent_type\":\"executor:search\",\"description\":\"检查README文件\",\"prompt\":\"读取当前目录README并总结\",\"run_in_background\":false}";

        var events = await RunAgentScenarioAsync(args).ConfigureAwait(true);

        var started = events.FirstOrDefault(e => e.Type == ChatStreamEventType.AgentStarted);
        Assert.True(started is not null,
            "主事件流应包含 AgentStarted 事件。" +
            $"实际事件类型序列: {string.Join(",", events.Select(e => e.Type))}");

        started!.AgentName.Should().Be("e2e-sub");
        started.AgentDescription.Should().Contain("README");
        started.IsSubAgentActivity.Should().BeTrue();

        var agentActivities = events.Where(e =>
            e.IsSubAgentActivity &&
            e.Type is not (ChatStreamEventType.AgentStarted or ChatStreamEventType.AgentFinished)).ToList();
        agentActivities.Should().NotBeEmpty("子代理内部活动（Content/工具调用）应以 AgentId 标记流出");
        agentActivities.Select(a => a.AgentId).Should().OnlyContain(id => id == started.AgentId);
        agentActivities.Should().Contain(e => e.Type == ChatStreamEventType.Content,
            "子代理的文本输出应作为带身份的活动事件出现");

        var finished = events.LastOrDefault(e => e.Type == ChatStreamEventType.AgentFinished);
        Assert.True(finished is not null, "主事件流应包含 AgentFinished 终态事件");
        finished!.AgentId.Should().Be(started.AgentId);
        finished.AgentSuccess.Should().BeTrue();

        // 主对话流不受污染：存在 AgentId 为 null 的正文/工具事件
        events.Should().Contain(e => !e.IsSubAgentActivity && e.Type == ChatStreamEventType.ToolCallStart,
            "主对话应有自己的 Agent 工具调用事件（AgentId 为 null）");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task AgentToolFork_WithoutSubagentType_ShouldEmitAgentStartedImmediately() {
        // fork 盲区修复契约：省略 subagent_type 走后台 fork 短路路径，
        // 但 AgentStarted 必须即时发射（GUI 运行面板立刻出现该 fork 行）
        const string args = "{\"name\":\"e2e-fork\",\"description\":\"检查README文件\",\"prompt\":\"读取当前目录README并总结\"}";

        var events = await RunAgentScenarioAsync(args).ConfigureAwait(true);

        var started = events.FirstOrDefault(e => e.Type == ChatStreamEventType.AgentStarted);
        Assert.True(started is not null,
            "无 subagent_type 路径应即时发射 AgentStarted。" +
            $"实际事件类型序列: {string.Join(",", events.Select(e => e.Type))}");
        // 引擎演进：省略 subagent_type 现走 teammate 路径（InProcessTeammateTaskExecutor 优先于 fork）
        started!.AgentName.Should().Be("teammate");
        started.AgentId.Should().StartWith("teammate-");

        // 主对话的 Agent 工具调用本身不受影响
        events.Should().Contain(e => !e.IsSubAgentActivity && e.Type == ChatStreamEventType.ToolCallEnd,
            "主对话应有自己的 Agent 工具调用结束事件");
    }

    /// <summary>
    /// 共享实弹管线：写脚本配置（Agent 工具调用→子代理文本轮次→收尾文本）→
    /// 启动真实 MockServer → 创建 GUI 同源引擎会话 → 消费主事件流返回全部事件。
    /// </summary>
    private async Task<List<ChatStreamEvent>> RunAgentScenarioAsync(string toolCallArguments) {
        var fs = IO.FileSystem.FileSystemFactory.Create();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = cts.Token;

        var configDir = fs.CombinePath(Path.GetTempPath(), $"jcc_subagent_e2e_{Guid.NewGuid():N}");
        fs.CreateDirectory(configDir);
        var configPath = fs.CombinePath(configDir, "mockserver.json");
        await fs.WriteAllText(configPath, BuildMockConfig(toolCallArguments));

        using var mockServer = StartMockServer(fs, configPath, _output, out var readyTask);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(25));
        var port = await readyTask.WaitAsync(timeoutCts.Token).ConfigureAwait(true);
        Assert.True(port > 0, "MockServer 就绪行未解析出端口");

        try {
            using var envScope = EnvVarScope.Set("JCC_ENDPOINT", $"http://localhost:{port}")
                .Add("OPENAI_API_KEY", "sk-test-subagent-e2e")
                .Add("JCC_VENDOR", "openai")
                .Add("JCC_MODEL_ID", "gpt-4o")
                .Add("JCC_PERMISSION_MODE", "bypass")
                .Add("JCC_SKIP_MODEL_FETCH", "1")
                .Add("JCC_SKIP_CODE_INDEX", "1")
                .Add("JCC_SKIP_WEB_FETCH_PREFLIGHT", "1")
                .Add("JCC_DTOT", "0")
                .Add("JCC_APP_DATA_FOLDER", configDir)
                .Add("JCC_STATE_FILE_PATH", fs.CombinePath(configDir, "workflow_state.json"))
                .Add("JCC_PLUGINS_FILE", Path.Combine(AppContext.BaseDirectory, "e2e.plugins.yaml"))
                .Add(E2eEnvironment.AllowDirectFallbackKey, E2eEnvironment.AllowDirectFallbackValue);

            // 与 GUI 完全同源的引擎会话。工厂级令牌传 None：Host 内部服务会注册该令牌，
            // 外部短命 CTS 先于 Host 处置会导致 Dispose 时 ObjectDisposedException
            var session = await JoinCode.App.Builder.EngineSessionFactory.CreateGuiSessionAsync()
                .ConfigureAwait(true);
            try {
                // 确定性等待插件就绪（邮箱/通知语义 — 八插件后台化后 kernel.Plugins 工具挂载晚于启动；
                // 不等则 agent 工具 not found 短路、子代理不执行、无子代理事件 — 超时仅挂死保护）
                var bootstrapHandle = session.Services.GetService<JoinCode.App.Modules.McpPluginBootstrapHandle>();
                if (bootstrapHandle is not null)
                {
                    await bootstrapHandle.Completion.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
                }

                var events = new List<ChatStreamEvent>();
                var chatService = session.ChatService ?? throw new InvalidOperationException("ChatService 不应为 null");
                await foreach (var evt in chatService.StreamWithEventsAsync(
                    "帮我检查项目中的README文件", ct).ConfigureAwait(true)) {
                    events.Add(evt);
                    if (evt.Type == ChatStreamEventType.Content)
                        _output.WriteLine($"[EVT:Content] {evt.Content?[..Math.Min(60, evt.Content?.Length ?? 0)]}");
                    else
                        _output.WriteLine($"[EVT:{evt.Type}] agent={evt.AgentId} tool={evt.ToolName}");
                }
                return events;
            } finally {
                // Host 内部服务（BuildQueueService）的 Dispose 链路存在二次处置敏感，
                // 此处仅尽力清理，不得掩盖 try 块中的原始断言/运行时异常
                try { await session.Host.DisposeAsync(); } catch (Exception disposeEx) { _output.WriteLine($"[E2E清理] Host.DisposeAsync 异常(已忽略): {disposeEx.Message}"); }
            }
        } finally {
            // 环境变量由 envScope.Dispose 自动恢复（逆序），此处只保留进程/目录清理
            if (!mockServer.HasExited) {
                try { mockServer.Kill(entireProcessTree: true); } catch (Exception killEx) { _output.WriteLine($"[E2E清理] MockServer 进程终止失败: {killEx.Message}"); }
            }
            mockServer.Dispose();
            try { fs.DeleteDirectory(configDir, recursive: true); } catch (Exception cleanEx) { _output.WriteLine($"[E2E清理] 临时配置目录删除失败: {cleanEx.Message}"); }
        }
    }

    /// <summary>
    /// 构建脚本轮次：① 主对话返回 Agent 工具调用 ② 子代理 LLM 文本输出 ③ 主对话收尾文本。
    /// MockServer 按请求顺序消耗 scripted_turns。
    /// </summary>
    private static string BuildMockConfig(string toolCallArguments) {
        var sb = new StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("  \"port\": 0,");
        sb.AppendLine("  \"default_response\": \"(script exhausted)\",");
        sb.AppendLine("  \"scripted_turns\": [");

        // Turn 1: 主对话 → Agent 工具调用
        sb.AppendLine("    {");
        sb.AppendLine("      \"thinking_content\": null,");
        sb.AppendLine("      \"tool_calls\": [");
        sb.AppendLine("        {");
        sb.Append("          \"tool_name\": \"").Append(AgentToolNameEnumConstants.Agent).AppendLine("\",");
        sb.Append("          \"arguments\": \"").Append(EscapeJsonString(toolCallArguments)).AppendLine("\",");
        sb.AppendLine("        }".TrimEnd(','));
        sb.AppendLine("      ],");
        sb.AppendLine("      \"text_response\": null,");
        sb.AppendLine("      \"follow_up_text\": null,");
        sb.AppendLine("      \"http_status_code\": null");
        sb.AppendLine("    },");

        AppendTextTurn(sb, "README 已确认存在：JoinCode 是一个 AI 工作流引擎。");
        sb.AppendLine(",");
        AppendTextTurn(sb, "子代理已完成 README 检查。");

        sb.AppendLine();
        sb.AppendLine("  ]");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void AppendTextTurn(StringBuilder sb, string text) {
        sb.AppendLine("    {");
        sb.AppendLine("      \"thinking_content\": null,");
        sb.AppendLine("      \"tool_calls\": null,");
        sb.Append("      \"text_response\": \"").Append(text).AppendLine("\",");
        sb.AppendLine("      \"follow_up_text\": null,");
        sb.AppendLine("      \"http_status_code\": null");
        sb.Append("    }");
    }

    private static string EscapeJsonString(string s)
        => string.IsNullOrEmpty(s) ? "" : JsonEncodedText.Encode(s, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();

    private Process StartMockServer(JoinCode.Abstractions.Interfaces.IFileSystem fs, string configPath,
        ITestOutputHelper output, out Task<int> readyTask) {
        var exe = ResolveMockServerPath(fs);
        var startInfo = new System.Diagnostics.ProcessStartInfo {
            FileName = exe,
            Arguments = $"--config \"{configPath}\" --port 0 --no-open-browser",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(exe)
        };

        var process = new System.Diagnostics.Process { StartInfo = startInfo };
        var readyTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        const string readyMarker = "[OpenAI]   URL:";

        process.OutputDataReceived += (_, e) => {
            if (string.IsNullOrEmpty(e.Data))
                return;
            _output.WriteLine($"[MockServer] {e.Data}");
            var idx = e.Data.IndexOf(readyMarker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
                return;
            var urlPart = e.Data[(idx + readyMarker.Length)..].Trim();
            var match = Regex.Match(urlPart, @":(\d+)/?");
            if (match.Success && int.TryParse(match.Groups[1].Value, out var port))
                readyTcs.TrySetResult(port);
        };
        process.ErrorDataReceived += (_, e) => {
            if (!string.IsNullOrEmpty(e.Data))
                _output.WriteLine($"[MockServer:ERR] {e.Data}");
        };

        if (!process.Start())
            throw new InvalidOperationException("[GEN026] 无法启动 MockServer 进程");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        readyTask = readyTcs.Task;
        return process;
    }

    private static string ResolveMockServerPath(JoinCode.Abstractions.Interfaces.IFileSystem fs) {
        var dir = AppContext.BaseDirectory;
        while (dir is not null) {
            var candidate = Path.Combine(dir, "artifacts", "bin", "OpenAI.MockServer");
            if (fs.DirectoryExists(candidate)) {
                var exeName = OperatingSystem.IsWindows() ? "JoinCode.OpenAI.MockServer.exe" : "JoinCode.OpenAI.MockServer";
                var exe = fs.GetFiles(candidate, exeName, SearchOption.AllDirectories)
                    .OrderByDescending(p => p.Contains("Release"))
                    .FirstOrDefault()
                    ?? throw new FileNotFoundException($"MockServer exe 未编译，请先 dotnet build OpenAI.MockServer", candidate);
                return exe;
            }
            dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
        }
        throw new InvalidOperationException("未找到 artifacts/bin/OpenAI.MockServer 目录");
    }
}