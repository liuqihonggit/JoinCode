// JCC1017 抑制: 存量手写 JSON, 后续改为 DTO+JsonContext
// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
#pragma warning disable JCC1017
namespace MockServer.E2E.Tests.E2E;

/// <summary>
/// 子代理事件主代理路径 E2E（DSG041 批2 集成级验收）— 真实 OpenAI.MockServer 进程 + 进程内引擎
/// + **SessionController 主代理路径**（EngineAgentFactory.CreateMainAgent + StreamResponseAsync，
/// 与 native_tui Host 完全同链路，区别于 SubAgentEventStreamE2ETests 的 ChatService 管道路径）：
/// 验证宿主层通道直投全链——Agent 工具 spawn 子代理 → AgentStreamExecutionMiddleware Emit 到
/// SubAgentEventChannel → SessionController chunk 循环排空直投 RouteSubagentEvent →
/// IEventConsumer 三子代理回调（OnSubagentStarted/OnSubagentToolUse/OnSubagentFinished）。
/// </summary>
[Collection("SubAgentEventSerial")]
[Trait("Category", "Integration")]
public sealed class SubAgentEventMainAgentPathE2ETests {
    private readonly ITestOutputHelper _output;

    public SubAgentEventMainAgentPathE2ETests(ITestOutputHelper output) => _output = output;

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task MainAgentPath_AgentSpawn_ShouldDispatchSubagentCallbacks() {
        const string args = "{\"name\":\"e2e-main\",\"subagent_type\":\"executor:search\",\"description\":\"检查README文件\",\"prompt\":\"读取当前目录README并总结\",\"run_in_background\":false}";

        var consumer = await RunMainAgentScenarioAsync(args).ConfigureAwait(true);

        Assert.NotEmpty(consumer.SubagentStarts);
        var started = consumer.SubagentStarts[0];
        Assert.Equal("e2e-main", started.AgentType);
        Assert.Contains("README", started.Description);

        Assert.NotEmpty(consumer.SubagentToolUses);
        Assert.All(consumer.SubagentToolUses, use => Assert.Equal(started.SubagentId, use.SubagentId));

        var finished = Assert.Single(consumer.SubagentFinishes);
        Assert.Equal(started.SubagentId, finished.SubagentId);
        Assert.False(finished.IsError);
        Assert.True(finished.TokenTotal > 0, $"子代理完成事件应携带权威 token 总数（实际 {finished.TokenTotal}）——P7 完成态校正链路断裂");
    }

    /// <summary>
    /// 只读子代理（Explore/Plan）通过真实 shell 启动 jcc 调用域外 host 工具 —
    /// 授权必须由父 broker 以 Agent.AllowedTools 拒绝，而非放行或退化成 Auth.Missing。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Theory]
    [InlineData("executor:explore")]
    [InlineData("executor:plan")]
    public async Task ReadOnlySubAgent_CliHostToolOutsideScope_IsDeniedByBroker(string subagentType) {
        var fs = IO.FileSystem.FileSystemFactory.Create();
        var jccPath = ResolveJccPath(fs);
        var logName = $"cli_auth_e2e_{Guid.NewGuid():N}.log";
        var outputPath = Path.Combine(AppContext.BaseDirectory, logName);
        var localJcc = $"./{Path.GetFileName(jccPath)}";
        var relativeOutput = $"./{logName}";
        var bashCommand =
            $"{localJcc} tool tree > \"{relativeOutput}\" 2>&1; " +
            $"{localJcc} tool call agent subagent_control >> \"{relativeOutput}\" 2>&1; " +
            $"echo \"EXIT=$?\" >> \"{relativeOutput}\"; echo \"PIPE=${{JCC_CLI_AUTH_PIPE:-none}}\" >> \"{relativeOutput}\"";
        var toolCallArguments = $"{{\"name\":\"e2e-cli-auth\",\"subagent_type\":\"{subagentType}\",\"description\":\"检查CLI授权\",\"prompt\":\"只读探索，不修改文件\",\"run_in_background\":false}}";

        await RunScenarioAsync(toolCallArguments, BuildBashMockConfig(toolCallArguments, bashCommand)).ConfigureAwait(true);

        Assert.True(fs.FileExists(outputPath), $"Bash 未生成输出文件: {outputPath}");
        var output = await fs.ReadAllText(outputPath).ConfigureAwait(true);
        _output.WriteLine($"[CLI-AUTH-DIAG] {output}");
        Assert.DoesNotContain("PIPE=none", output);
        Assert.Contains("[CLI-AUTH] denied", output);
        Assert.Contains("Agent.AllowedTools", output);
        Assert.Contains("subagent_control", output);
    }

    /// <summary>
    /// 写子代理（executor:code）经同一 broker 获得更宽 CLI 域 — 工具树必须比只读代理多出写工具，
    /// 证明授权按角色/变体裁剪而不是一刀切。
    /// </summary>    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task WriteSubAgent_ToolTree_ShowsWiderScopeThanReadOnly() {
        var fs = IO.FileSystem.FileSystemFactory.Create();
        var jccPath = ResolveJccPath(fs);
        var logName = $"cli_auth_write_e2e_{Guid.NewGuid():N}.log";
        var outputPath = Path.Combine(AppContext.BaseDirectory, logName);
        var localJcc = $"./{Path.GetFileName(jccPath)}";
        var relativeOutput = $"./{logName}";
        var bashCommand =
            $"{localJcc} tool tree > \"{relativeOutput}\" 2>&1; " +
            $"echo \"PIPE=${{JCC_CLI_AUTH_PIPE:-none}}\" >> \"{relativeOutput}\"";
        var toolCallArguments = "{\"name\":\"e2e-cli-write\",\"subagent_type\":\"executor:code\",\"description\":\"检查CLI授权\",\"prompt\":\"读取并写入探针文件\",\"run_in_background\":false}";

        await RunScenarioAsync(toolCallArguments, BuildBashMockConfig(toolCallArguments, bashCommand)).ConfigureAwait(true);

        Assert.True(fs.FileExists(outputPath), $"Bash 未生成输出文件: {outputPath}");
        var output = await fs.ReadAllText(outputPath).ConfigureAwait(true);
        _output.WriteLine($"[CLI-AUTH-WRITE-DIAG] {output}");
        Assert.DoesNotContain("PIPE=none", output);
        var markerIndex = output.IndexOf("个工具", StringComparison.Ordinal);
        Assert.True(markerIndex > 0, "工具树缺少工具计数行");
        var slashIndex = output.LastIndexOf(" / ", markerIndex, StringComparison.Ordinal);
        var countText = output[(slashIndex + 3)..markerIndex];
        Assert.True(int.TryParse(countText, out var toolCount), $"未能解析工具数: {countText}");
        Assert.True(toolCount > 5, $"code 变体工具域应比只读代理（5 个）宽，实际 {toolCount}");
    }

    /// <summary>
    /// 真实子代理会话内嵌套 jcc：启动器 --exe 可指向无策略 exe 从而跳过集中鉴权，
    /// 必须由 base 启动器策略拒绝；普通 tool tree 仍可用（受工具域裁剪）。
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task NestedLauncher_ExeOverride_DeniedByBasePolicy() {
        var fs = IO.FileSystem.FileSystemFactory.Create();
        var jccPath = ResolveJccPath(fs);
        var logName = $"cli_auth_base_e2e_{Guid.NewGuid():N}.log";
        var outputPath = Path.Combine(AppContext.BaseDirectory, logName);
        var localJcc = $"./{Path.GetFileName(jccPath)}";
        var relativeOutput = $"./{logName}";
        var bashCommand =
            $"{localJcc} tool tree > \"{relativeOutput}\" 2>&1; " +
            $"{localJcc} tool call file read --exe ./jcc.exe --file_path README.md >> \"{relativeOutput}\" 2>&1; " +
            $"echo \"EXIT=$?\" >> \"{relativeOutput}\"; echo \"PIPE=${{JCC_CLI_AUTH_PIPE:-none}}\" >> \"{relativeOutput}\"";
        var toolCallArguments = "{\"name\":\"e2e-cli-base\",\"subagent_type\":\"executor:explore\",\"description\":\"检查启动器策略\",\"prompt\":\"只读探索，不修改文件\",\"run_in_background\":false}";

        await RunScenarioAsync(toolCallArguments, BuildBashMockConfig(toolCallArguments, bashCommand)).ConfigureAwait(true);

        Assert.True(fs.FileExists(outputPath), $"Bash 未生成输出文件: {outputPath}");
        var output = await fs.ReadAllText(outputPath).ConfigureAwait(true);
        _output.WriteLine($"[CLI-AUTH-BASE-DIAG] {output}");
        Assert.DoesNotContain("PIPE=none", output);
        Assert.Contains("共 ", output);
        Assert.Contains("launcher: jcc tool call --exe", output);
        Assert.Contains("Base.AgentForbidden", output);
        Assert.Contains("EXIT=126", output);
    }

    private static string ResolveJccPath(JoinCode.Abstractions.Interfaces.IFileSystem fs) {
        var exeName = OperatingSystem.IsWindows() ? "jcc.exe" : "jcc";
        var local = Path.Combine(AppContext.BaseDirectory, exeName);
        if (fs.FileExists(local)) return local;

        var dir = AppContext.BaseDirectory;
        while (dir is not null) {
            var candidateRoot = Path.Combine(dir, "artifacts", "bin", "JoinCode");
            if (fs.DirectoryExists(candidateRoot)) {
                var found = fs.GetFiles(candidateRoot, exeName, SearchOption.AllDirectories)
                    .OrderByDescending(path => path.Contains("Debug"))
                    .FirstOrDefault();
                if (found is not null) return found;
            }
            dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
        }
        throw new FileNotFoundException($"jcc exe 未找到（测试输出目录与 artifacts/bin/JoinCode 均缺失 {exeName}）");
    }

    /// <summary>
    /// 共享实弹管线（对齐 SubAgentEventStreamE2ETests 先例）：写脚本配置 → 启动真实 MockServer →
    /// 创建引擎会话 + 主代理 + SessionController（RecordingSubagentConsumer）→ 提交回合收全部子代理回调。
    /// </summary>
    private async Task<RecordingSubagentConsumer> RunMainAgentScenarioAsync(string toolCallArguments)
        => await RunScenarioAsync(toolCallArguments, BuildMockConfig(toolCallArguments)).ConfigureAwait(true);

    private async Task<RecordingSubagentConsumer> RunScenarioAsync(string toolCallArguments, string mockConfig) {
        var fs = IO.FileSystem.FileSystemFactory.Create();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = cts.Token;

        var configDir = fs.CombinePath(Path.GetTempPath(), $"jcc_subagent_mainpath_e2e_{Guid.NewGuid():N}");
        fs.CreateDirectory(configDir);
        var configPath = fs.CombinePath(configDir, "mockserver.json");
        await fs.WriteAllText(configPath, mockConfig);

        using var mockServer = StartMockServer(fs, configPath, _output, out var readyTask);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(25));
        var port = await readyTask.WaitAsync(timeoutCts.Token).ConfigureAwait(true);
        Assert.True(port > 0, "MockServer 就绪行未解析出端口");

        try {
            using var envScope = EnvVarScope.Set("JCC_ENDPOINT", $"http://localhost:{port}")
                .Add("OPENAI_API_KEY", "sk-test-subagent-mainpath-e2e")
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

            var session = await JoinCode.App.Builder.EngineSessionFactory.CreateGuiSessionAsync()
                .ConfigureAwait(true);
            try {
                var mainAgent = JoinCode.Cli.EngineAgentFactory.CreateMainAgent(session.Services, new JoinCode.Abstractions.Entity.Session().ObjectId);
                Assert.True(mainAgent is not null, "主代理创建失败（DI 无 IQueryEngine）");

                // 确定性等待插件就绪（邮箱/通知语义 — 八插件后台化后工具注册晚于启动）：
                // 等 McpPluginBootstrapHandle.Completion 信号而非固定延时（CI 快慢机均可靠；超时仅挂死保护）
                var bootstrapHandle = session.Services.GetService<JoinCode.App.Modules.McpPluginBootstrapHandle>();
                if (bootstrapHandle is not null)
                {
                    await bootstrapHandle.Completion.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
                }

                var consumer = new RecordingSubagentConsumer();
                var chatService = session.ChatService ?? throw new InvalidOperationException("ChatService 不应为 null");
                var controller = new JoinCode.Adapters.SessionController(
                    chatService, consumer, new JoinCode.Cli.TurnDiffService(),
                    session.SessionId, session.Services, mainAgent: mainAgent);

                var result = await controller.StreamResponseAsync("帮我检查项目中的README文件", ct).ConfigureAwait(true);
                Assert.True(result.Succeeded, $"回合失败: {result.ErrorMessage ?? "(无)"}");

                _output.WriteLine($"[DIAG] SubagentStarts={consumer.SubagentStarts.Count} ToolUses={consumer.SubagentToolUses.Count} Finishes={consumer.SubagentFinishes.Count} Texts={consumer.TextEvents.Count} ToolStarts={consumer.ToolStarts.Count} ToolEnds={consumer.ToolEnds.Count}");
                foreach (var text in consumer.TextEvents)
                    _output.WriteLine($"[DIAG:Text] {text[..Math.Min(60, text.Length)]}");
                foreach (var tool in consumer.ToolStarts)
                    _output.WriteLine($"[DIAG:ToolStart] {tool.toolName} args={tool.arguments?[..Math.Min(80, tool.arguments?.Length ?? 0)]}");
                foreach (var tool in consumer.ToolEnds)
                    _output.WriteLine($"[DIAG:ToolEnd] {tool.toolName} err={tool.isError} result={tool.resultText}");
                _output.WriteLine($"[DIAG:Response] {result.Response?[..Math.Min(300, result.Response?.Length ?? 0)]}");

                return consumer;
            } finally {
                try {
                    await session.Host.DisposeAsync();
                } catch (Exception disposeEx) { _output.WriteLine($"[E2E清理] Host.DisposeAsync 异常(已忽略): {disposeEx.Message}"); }
            }
        } finally {
            if (!mockServer.HasExited) {
                try { mockServer.Kill(entireProcessTree: true); } catch (Exception killEx) { _output.WriteLine($"[E2E清理] MockServer 进程终止失败: {killEx.Message}"); }
            }
            mockServer.Dispose();
            try { fs.DeleteDirectory(configDir, recursive: true); } catch (Exception cleanEx) { _output.WriteLine($"[E2E清理] 临时配置目录删除失败: {cleanEx.Message}"); }
        }
    }

    /// <summary>回调序列诊断摘要（失败信息用）。</summary>
    private static string Describe(RecordingSubagentConsumer consumer) =>
        string.Join("|", consumer.SubagentStarts.Select(s => $"started({s.AgentType})")
            .Concat(consumer.SubagentToolUses.Select(u => $"tool({u.ToolName})"))
            .Concat(consumer.SubagentFinishes.Select(f => $"finished(err={f.IsError})")));

    /// <summary>脚本轮次：⓪ 意图检测消耗 turn（主代理路径 PreProcess 模态/意图分类会先调一次 LLM——
    /// 不加则 tool_calls turn 被其消耗、Agent 工具从不被调用）① 主对话 Agent 工具调用
    /// ② 子代理 LLM 文本输出 ③ 主对话收尾文本。</summary>
    private static string BuildMockConfig(string toolCallArguments) {
        var sb = new StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("  \"port\": 0,");
        sb.AppendLine("  \"default_response\": \"(script exhausted)\",");
        sb.AppendLine("  \"scripted_turns\": [");

        // Turn 1: 主对话 → agent 工具调用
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

        // Turn 2: 子代理 → 工具调用（产生子代理工具活动事件 ToolCallStart/End 带 AgentId）
        sb.AppendLine("    {");
        sb.AppendLine("      \"thinking_content\": null,");
        sb.AppendLine("      \"tool_calls\": [");
        sb.AppendLine("        {");
        sb.Append("          \"tool_name\": \"").Append(FileToolNameEnumConstants.FileRead).AppendLine("\",");
        sb.AppendLine("          \"arguments\": \"{\\\"file_path\\\":\\\"README.md\\\"}\",");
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

    /// <summary>脚本轮次：① 主对话 Agent 调用 ② 子代理 Bash 调用 ③ 子代理收尾 ④ 主对话收尾。</summary>
    private static string BuildBashMockConfig(string toolCallArguments, string bashCommand) {
        var bashArguments = "{\"command\":\"" + EscapeJsonString(bashCommand) + "\"}";
        var sb = new StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("  \"port\": 0,");
        sb.AppendLine("  \"default_response\": \"(script exhausted)\",");
        sb.AppendLine("  \"scripted_turns\": [");
        sb.AppendLine("    {");
        sb.AppendLine("      \"thinking_content\": null,");
        sb.AppendLine("      \"tool_calls\": [");
        sb.AppendLine("        {");
        sb.Append("          \"tool_name\": \"").Append(AgentToolNameEnumConstants.Agent).AppendLine("\",");
        sb.Append("          \"arguments\": \"").Append(EscapeJsonString(toolCallArguments)).AppendLine("\",");
        sb.AppendLine("        }");
        sb.AppendLine("      ],");
        sb.AppendLine("      \"text_response\": null,");
        sb.AppendLine("      \"follow_up_text\": null,");
        sb.AppendLine("      \"http_status_code\": null");
        sb.AppendLine("    },");
        sb.AppendLine("    {");
        sb.AppendLine("      \"thinking_content\": null,");
        sb.AppendLine("      \"tool_calls\": [");
        sb.AppendLine("        {");
        sb.Append("          \"tool_name\": \"").Append(ShellToolNameEnumConstants.Bash).AppendLine("\",");
        sb.Append("          \"arguments\": \"").Append(EscapeJsonString(bashArguments)).AppendLine("\",");
        sb.AppendLine("        }");
        sb.AppendLine("      ],");
        sb.AppendLine("      \"text_response\": null,");
        sb.AppendLine("      \"follow_up_text\": null,");
        sb.AppendLine("      \"http_status_code\": null");
        sb.AppendLine("    },");
        AppendTextTurn(sb, "CLI 授权检查完成。");
        sb.AppendLine(",");
        AppendTextTurn(sb, "子代理已完成 CLI 授权检查。");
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

    /// <summary>记录子代理回调的 fake 消费者（对齐 host.tests SessionControllerSubagentEventTests 形态）。</summary>
    private sealed class RecordingSubagentConsumer : JoinCode.Abstractions.Interfaces.IEventConsumer {
        public List<string> TextEvents { get; } = [];
        public List<(string SubagentId, string AgentType, string Description)> SubagentStarts { get; } = [];
        public List<(string SubagentId, string ToolName, string Summary, int TokenGain)> SubagentToolUses { get; } = [];
        public List<(string SubagentId, bool IsError, int TokenTotal)> SubagentFinishes { get; } = [];

        public void OnText(string content) => TextEvents.Add(content);
        public List<(string toolName, string? arguments)> ToolStarts { get; } = [];
        public List<(string toolName, string? resultText, bool isError)> ToolEnds { get; } = [];
        public void OnThinking(string thinking) { }
        public void OnToolStart(string toolName, string? toolCallId, string? arguments) => ToolStarts.Add((toolName, arguments));
        public void OnToolEnd(string toolName, string? resultText, string? toolCallId, bool isError, JoinCode.Abstractions.Models.Diff.StructuredPatchHunk[]? patch, string? errorCode = null) => ToolEnds.Add((toolName, resultText is null ? null : resultText[..Math.Min(80, resultText.Length)], isError));
        public void OnToolProgress(string toolName, string progressType, string? progressMessage, long? elapsedTimeMs = null) { }
        public void OnLoopDetected(int triggerCount, int loopStartIndex, string? repeatedPattern) { }
        public void OnTimingSummary(string summary) { }
        public void OnDone(TokenUsage? usage, string? modelId, string? stopReason = null) { }
        public void OnSubagentStarted(string subagentId, string agentType, string description, string? role = null) => SubagentStarts.Add((subagentId, agentType, description));
        public void OnSubagentToolUse(string subagentId, string toolName, string summary, int tokenGain) => SubagentToolUses.Add((subagentId, toolName, summary, tokenGain));
        public void OnSubagentFinished(string subagentId, bool isError, int tokenTotal, TokenUsage? usage = null) => SubagentFinishes.Add((subagentId, isError, tokenTotal));
    }

    private System.Diagnostics.Process StartMockServer(JoinCode.Abstractions.Interfaces.IFileSystem fs, string configPath,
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
