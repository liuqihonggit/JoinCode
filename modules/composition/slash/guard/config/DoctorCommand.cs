namespace JoinCode.ChatCommands;

/// <summary>
/// /doctor 命令 — 对齐 TS doctor.tsx + doctorDiagnostic.ts
/// TS 使用 Doctor React 组件 + getDoctorDiagnostic 收集诊断信息
/// 对齐内容：运行时版本+安装路径+工具检查+环境变量+API连接+权限+MCP+搜索工具状态
/// 架构差异：TS 有 npm/native/package-manager 安装类型检测，C# 为 NativeAOT 单文件发布
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Doctor, Description = "诊断环境配置和依赖", Usage = "/doctor", Category = ChatCommandCategory.Config, Aliases = ["dr"], IsAvailableWithoutLogin = true)]
public sealed class DoctorCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /doctor 命令 — 收集并展示环境诊断信息
    /// 检查项包括:应用版本、.NET 运行时、Git、常用工具、搜索工具、环境变量、磁盘空间、网络状态、API 连接、权限配置、MCP 服务
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>命令执行结果,始终返回 Continue 表示继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        if (RejectUnexpectedArguments(context)) return ChatCommandResult.Continue();

        var sb = new StringBuilder();

        // 版本信息 — 对齐 TS DiagnosticInfo.version
        sb.AppendLine("[应用版本]");
        var version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown";
        var installPath = System.AppContext.BaseDirectory;
        sb.AppendLine($"  版本: {version}");
        sb.AppendLine($"  安装路径: {installPath}");

        sb.AppendLine("\n[.NET 运行时]");
        var snapshot = JoinCode.Abstractions.Utils.EnvironmentSnapshot.CaptureQuick();
        sb.AppendLine($"  版本: {snapshot.RuntimeVersion}");
        sb.AppendLine($"  框架: {snapshot.FrameworkDescription}");
        sb.AppendLine($"  OS: {snapshot.OsDescription}");
        sb.AppendLine($"  架构: {snapshot.ProcessArchitecture}");

        sb.AppendLine("\n[Git]");
        var gitCheck = await RunCommandAsync("git", ["--version"], context.CancellationToken).ConfigureAwait(false);
        if (gitCheck.success) {
            sb.AppendLine($"{TerminalColors.Success}  {FirstLine(gitCheck.output)}{AnsiStyleEnumConstants.Reset}");
        } else {
            sb.AppendLine($"{TerminalColors.Error}  Git 未安装或不在 PATH 中{AnsiStyleEnumConstants.Reset}");
        }

        await AppendRepoCaseStatusAsync(sb, context).ConfigureAwait(false);
        AppendExecutionToolStatus(sb);
        AppendSafetyFlagStatus(sb);

        sb.AppendLine("\n[常用工具]");
        var toolResults = new StringBuilder();
        await AppendToolCheckAsync(toolResults, "dotnet", ["--version"], "dotnet CLI", context.CancellationToken).ConfigureAwait(false);
        await AppendToolCheckAsync(toolResults, "node", ["--version"], "Node.js", context.CancellationToken).ConfigureAwait(false);
        await AppendToolCheckAsync(toolResults, "npm", ["--version"], "npm", context.CancellationToken).ConfigureAwait(false);
        await AppendToolCheckAsync(toolResults, "python", ["--version"], "Python", context.CancellationToken).ConfigureAwait(false);
        sb.Append(toolResults);

        // 搜索工具状态 — 对齐 TS DiagnosticInfo.ripgrepStatus
        sb.AppendLine("\n[搜索工具]");
        var searchResults = new StringBuilder();
        await AppendToolCheckAsync(searchResults, "rg", ["--version"], "ripgrep", context.CancellationToken).ConfigureAwait(false);
        sb.Append(searchResults);

        sb.AppendLine("\n[环境变量]");
        AppendEnvironmentVariable(sb, ProviderEnvVarEnumConstants.OpenAiApiKey, "OpenAI API Key");
        AppendEnvironmentVariable(sb, ProviderEnvVarEnumConstants.AzureOpenAiApiKey, "Azure OpenAI API Key");
        AppendEnvironmentVariable(sb, ProviderEnvVarEnumConstants.AnthropicApiKey, "Anthropic API Key");
        AppendEnvironmentVariable(sb, ProviderEnvVarEnumConstants.DeepSeekApiKey, "DeepSeek API Key");
        AppendEnvironmentVariable(sb, ProviderEnvVarEnumConstants.SenseNovaApiKey, "SenseNova API Key");
        AppendEnvironmentVariable(sb, ProviderEnvVarEnumConstants.ZhipuApiKey, "Zhipu API Key");
        AppendEnvironmentVariable(sb, ProviderEnvVarEnumConstants.AgnesApiKey, "Agnes API Key");

        sb.AppendLine("\n[磁盘空间]");
        var drives = DriveInfo.GetDrives().Where(d => d.IsReady);
        foreach (var drive in drives) {
            var freeSpaceGB = drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
            var totalSpaceGB = drive.TotalSize / (1024.0 * 1024.0 * 1024.0);
            var usedPercent = (1 - (double)drive.AvailableFreeSpace / drive.TotalSize) * 100;

            var status = usedPercent > 90 ? "[警告]" : "[正常]";
            sb.AppendLine($"  {drive.Name} {status} - 可用: {freeSpaceGB:F1} GB / 总计: {totalSpaceGB:F1} GB ({usedPercent:F1}% 已用)");
        }

        sb.AppendLine("\n[网络状态]");
        AppendNetworkStatus(sb, context);

        sb.AppendLine("\n[API 连接]");
        await AppendApiConnectionAsync(sb, context).ConfigureAwait(false);

        sb.AppendLine("\n[权限配置]");
        AppendPermissionConfig(sb, context);

        sb.AppendLine("\n[MCP 服务]");
        await AppendMcpServicesAsync(sb, context).ConfigureAwait(false);

        sb.AppendLine("\n[ONNX 嵌入模型]");
        AppendOnnxEmbeddingStatus(sb, context);

        // 非交互（管道 / slash_call / CI）场景没有按键可用，Dialog 只会往输出里留下一行「1. 关闭」
        if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            TerminalHelper.WriteLine($"{TerminalColors.Primary}环境诊断{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine(sb.ToString().TrimEnd());
            return ChatCommandResult.Continue();
        }

        var dialog = new Dialog("环境诊断", sb.ToString(), ["关闭"]);
        await dialog.ShowAsync(context.CancellationToken).ConfigureAwait(false);

        return ChatCommandResult.Continue();
    }

    /// <summary>
    /// 仓库大小写诊断 — 只读展示文件系统敏感性、core.ignorecase 与仅大小写差异路径
    /// </summary>
    /// <param name="sb">诊断输出缓冲</param>
    /// <param name="context">命令上下文</param>
    private static async Task AppendRepoCaseStatusAsync(StringBuilder sb, ChatCommandContext context) {
        sb.AppendLine("\n[仓库大小写]");
        if (!JccFeatureFlags.RepoCaseAuditEnabled) {
            sb.AppendLine("  开关: 已关闭 (JCC_REPO_CASE_AUDIT)");
            return;
        }

        var cwd = context.GetCommandServices().FileSystem.GetCurrentDirectory();
        try {
            var processService = IO.ProcessService.ProcessServiceFactory.Create();
            var probe = new IO.ProcessService.RepositoryCaseProbe(
                new IO.ProcessService.GitCommandRunner(processService),
                context.GetCommandServices().FileSystem);
            var audit = await probe.ProbeAsync(cwd, context.CancellationToken).ConfigureAwait(false);
            if (audit is null) {
                sb.AppendLine("  当前目录不是 Git 仓库（或 git 不可用）");
                return;
            }

            sb.AppendLine($"  文件系统: {(audit.FileSystemCaseInsensitive ? "不敏感（Windows/macOS 默认）" : "敏感")}");
            sb.AppendLine($"  core.ignorecase: {FormatIgnoreCase(audit.CoreIgnoreCase)}");
            if (!audit.HasConflicts) {
                sb.AppendLine($"  {TerminalColors.Success}仅大小写差异: 无{AnsiStyleEnumConstants.Reset}");
                return;
            }

            sb.AppendLine(
                $"  {TerminalColors.Warning}仅大小写差异: {audit.Conflicts.Count} 组（Linux/CI 检出会失败）{AnsiStyleEnumConstants.Reset}");
            foreach (var conflict in audit.Conflicts) {
                sb.AppendLine($"    - {string.Join(" ↔ ", conflict.Paths)}");
            }
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            sb.AppendLine($"  检测失败: {ex.Message}");
        }
    }

    /// <summary>格式化 core.ignorecase 展示值</summary>
    private static string FormatIgnoreCase(bool? value) => value switch {
        true => "true",
        false => "false",
        null => "未设置（按 Git 默认）",
    };

    /// <summary>执行工具治理现状 — ADR 0213：展示登记数与删除能力防护归属。</summary>
    private static void AppendExecutionToolStatus(StringBuilder sb) {
        sb.AppendLine("\n[执行工具]");
        var registry = ExecutionToolRegistry.Default;
        var deletionCapable = registry.Tools.Values.Count(static tool => tool.DeletionCapable);
        sb.AppendLine($"  已登记: {registry.Tools.Count} 个（删除能力 {deletionCapable} 个）");
        foreach (var tool in registry.Tools.Values
                     .Where(static tool => tool.DeletionCapable)
                     .OrderBy(static tool => tool.Id, StringComparer.Ordinal)) {
            sb.AppendLine($"    - {tool.Id}: {tool.DeletionGuard}");
        }
    }

    /// <summary>安全开关与阈值现状 — ADR 0213：默认值来自 feature_flags.yaml。</summary>
    private static void AppendSafetyFlagStatus(StringBuilder sb) {
        sb.AppendLine("\n[安全开关]");
        foreach (var flag in FeatureFlagCatalog.Default.Flags.Values
                     .OrderBy(static flag => flag.Group, StringComparer.Ordinal)
                     .ThenBy(static flag => flag.Key, StringComparer.Ordinal)) {
            sb.AppendLine($"  {flag.Key}: {(FeatureFlagCatalog.GetBool(flag.Key) ? "启用" : "关闭")} ({flag.Env})");
        }
        foreach (var threshold in FeatureFlagCatalog.Default.Thresholds.Values
                     .OrderBy(static threshold => threshold.Key, StringComparer.Ordinal)) {
            var value = threshold.Type == "long" ? FeatureFlagCatalog.GetLong(threshold.Key) : FeatureFlagCatalog.GetInt(threshold.Key);
            sb.AppendLine($"  {threshold.Key}: {value.ToString(CultureInfo.InvariantCulture)} ({threshold.Env})");
        }
    }

    private async Task AppendToolCheckAsync(StringBuilder sb, string command, string[] args, string name, CancellationToken cancellationToken) {
        var result = await RunCommandAsync(command, args, cancellationToken).ConfigureAwait(false);
        if (result.success) {
            sb.AppendLine($"{TerminalColors.Success}  {name}: {FirstLine(result.output)}{AnsiStyleEnumConstants.Reset}");
        } else {
            sb.AppendLine($"  {name}: 未找到");
        }
    }

    /// <summary>
    /// 版本探测只取首行 — rg --version 等命令会输出特性矩阵，直接拼进诊断面板会把多行内容
    /// 顶到左边界、打乱分节排版（用户看到的是一段没有缩进的杂项）。
    /// </summary>
    private static string FirstLine(string output) {
        var trimmed = output.Trim();
        var lineBreak = trimmed.IndexOfAny(['\r', '\n']);
        return lineBreak < 0 ? trimmed : trimmed[..lineBreak].TrimEnd();
    }

    private static void AppendEnvironmentVariable(StringBuilder sb, string variableName, string displayName) {
        var value = Environment.GetEnvironmentVariable(variableName);
        if (!string.IsNullOrEmpty(value)) {
            sb.AppendLine($"{TerminalColors.Success}  {displayName}: 已设置{AnsiStyleEnumConstants.Reset}");
        } else {
            sb.AppendLine($"  {displayName}: 未设置");
        }
    }

    private static async Task<(bool success, string output)> RunCommandAsync(string command, string[] args, CancellationToken cancellationToken, IProcessService? processService = null) {
        try {
            var effectiveProcessService = processService ?? IO.ProcessService.ProcessServiceFactory.Create();
            var (fileName, argumentList, skipValidation) = await ResolveProbeCommandAsync(command, args, effectiveProcessService, cancellationToken).ConfigureAwait(false);
            var options = new ProcessOptions {
                FileName = fileName,
                ArgumentList = argumentList,
                // 一次性探测禁止继承父 stdin：bridge/TUI 下父 stdin 是永不 EOF 的输入管道，
                // git 拿到可读句柄后会阻塞到超时（曾误报「Git 未安装」，见 FIX005 同型问题）。
                StandardInput = string.Empty,
                SkipArgumentValidation = skipValidation,
                TimeoutMs = 10000
            };

            var result = await effectiveProcessService.ExecuteAsync(options, cancellationToken).ConfigureAwait(false);
            return (result.Success, string.IsNullOrEmpty(result.StandardOutput) ? result.StandardError : result.StandardOutput);
        } catch {
            return (false, string.Empty);
        }
    }

    /// <summary>
    /// 探测命令形态归一 — Windows 下先解析真实入口：
    /// exe 直接启动；npm 这类只有 .cmd 的（CreateProcess 不会补 .cmd）交给 ComSpec /c。
    /// </summary>
    private static async Task<(string FileName, IReadOnlyList<string> ArgumentList, bool SkipValidation)> ResolveProbeCommandAsync(
        string command, string[] args, IProcessService processService, CancellationToken cancellationToken) {
        if (!OperatingSystem.IsWindows()) {
            return (command, args, false);
        }

        var resolved = await processService.FindExecutableAsync(command, cancellationToken).ConfigureAwait(false);
        if (resolved is null) {
            return (command, args, false);
        }

        if (resolved.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
            resolved.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)) {
            var comSpec = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            return (comSpec, ["/c", resolved, .. args], true);
        }

        // 解析出的绝对路径可能含括号（Program Files (x86)），且不经过 shell，跳过元字符校验
        return (resolved, args, true);
    }

    private static IProviderDefinition? ResolveProviderDefinition(ChatCommandContext context, string provider) {
        var registry = ChatCommandBase.GetService<IProviderDefinitionRegistry>(context, typeof(IProviderDefinitionRegistry));
        return registry?.TryGet(provider);
    }

    private static void AppendNetworkStatus(StringBuilder sb, ChatCommandContext context) {
        var networkService = ChatCommandBase.GetService<INetworkConnectivityService>(context, typeof(INetworkConnectivityService));
        if (networkService is null) {
            sb.AppendLine("  网络检测服务不可用");
            return;
        }

        var state = networkService.CurrentState;
        var stateText = state switch {
            NetworkConnectivityState.Online => $"{TerminalColors.Success}在线{AnsiStyleEnumConstants.Reset}",
            NetworkConnectivityState.OnlineWithVpn => $"{TerminalColors.Success}在线 (VPN){AnsiStyleEnumConstants.Reset}",
            NetworkConnectivityState.OnlineWithProxy => $"{TerminalColors.Success}在线 (代理){AnsiStyleEnumConstants.Reset}",
            _ => $"{TerminalColors.Error}离线{AnsiStyleEnumConstants.Reset}",
        };
        sb.AppendLine($"  状态: {stateText}");
        sb.AppendLine($"  VPN: {(networkService.IsVpnActive() ? "活跃" : "未检测到")}");

        var route = networkService.GetCurrentRoute();
        var routeText = route.Type switch {
            NetworkRouteType.Vpn => "VPN",
            NetworkRouteType.Proxy => "代理",
            _ => "直连",
        };
        sb.AppendLine($"  路由: {routeText}");

        // Windows 上 WFP/QoS/计划程序等过滤驱动会以「本地连接* N-…」伪接口出现几十条，
        // 对诊断物理连通性没有意义，只保留真实接口
        var interfaces = networkService.GetActiveInterfaces()
            .Where(iface => !IsFilterDriverInterface(iface.Name))
            .ToList();
        if (interfaces.Count > 0) {
            sb.AppendLine($"  活跃接口 ({interfaces.Count}):");
            foreach (var iface in interfaces) {
                sb.AppendLine($"    {iface.Name} [{iface.Kind}] {(iface.IsUp ? "UP" : "DOWN")}");
            }
        }
    }

    private static bool IsFilterDriverInterface(string name) =>
        name.Contains("WFP", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Packet Scheduler", StringComparison.OrdinalIgnoreCase)
        || name.Contains("LightWeight Filter", StringComparison.OrdinalIgnoreCase)
        || name.Contains("QoS", StringComparison.OrdinalIgnoreCase);

    private static async Task AppendApiConnectionAsync(StringBuilder sb, ChatCommandContext context) {
        var configService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));
        if (configService is null) {
            sb.AppendLine("  配置服务不可用");
            return;
        }

        // 取值顺序与 /status 一致：运行态 Provider 才是真相，其次环境变量、持久化 profile。
        // 全新配置里 Vendor 可能是空串，不能让它把后面的兜底全部短路成空白供应商。
        var providerConfig = context.GetCommandServices().WorkflowConfig?.Provider;
        var provider = providerConfig?.Vendor;
        if (string.IsNullOrWhiteSpace(provider))
            provider = Environment.GetEnvironmentVariable(JccEnvVarEnumConstants.Vendor);
        if (string.IsNullOrWhiteSpace(provider))
            provider = await configService.GetAsync("profile", context.CancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(provider))
            provider = VendorKind.OpenAi.ToValue();

        // 凭据真相与 /status 同源（CredentialStatus）：Hub 托管时本地没有 Key —— 不能说「未设置」
        var credential = CredentialStatus.Resolve(providerConfig, ResolveProviderDefinition(context, provider));
        if (credential.Source == CredentialSource.Hub) {
            // Hub 托管时本地看不到 Key — 问 Hub 要真实状态：唯一 Key 被上游 401 时不能报「由本机 Hub 管理」了事。
            var hubIssue = await HubCredentialProbe.TryGetIssueAsync(context.CancellationToken).ConfigureAwait(false);
            if (hubIssue is not null) {
                sb.AppendLine($"  {TerminalColors.Warning}供应商: {provider} — {hubIssue}{AnsiStyleEnumConstants.Reset}");
                return;
            }

            // TASK211 — 不点名 auth.yml：Hub 的凭据也可能来自供应商环境变量（真机 auth.yml 全空、只有 DEEPSEEK_API_KEY 有值）。
            sb.AppendLine($"  供应商: {provider}（凭据与端点由本机 Hub 管理 — 客户端不可见，Hub 未启动时 jcc 会自动拉起）");
            return;
        }

        var endpoint = Environment.GetEnvironmentVariable(JccEnvVarEnumConstants.Endpoint);

        if (credential.Source == CredentialSource.Missing) {
            sb.AppendLine($"  {TerminalColors.Warning}供应商: {provider} — API 密钥未设置{AnsiStyleEnumConstants.Reset}");
            sb.AppendLine($"  {TerminalColors.Muted}提示: 运行 /login {provider} 配置凭据，或设置对应的供应商环境变量{AnsiStyleEnumConstants.Reset}");
            return;
        }

        sb.AppendLine($"  供应商: {TerminalColors.Success}{provider}{AnsiStyleEnumConstants.Reset}");

        if (!string.IsNullOrEmpty(endpoint)) {
            try {
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                var response = await http.GetAsync(endpoint, context.CancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode) {
                    sb.AppendLine($"  端点: {TerminalColors.Success}可达 ({(int)response.StatusCode}){AnsiStyleEnumConstants.Reset}");
                } else {
                    sb.AppendLine($"  端点: {TerminalColors.Warning}响应异常 ({(int)response.StatusCode}){AnsiStyleEnumConstants.Reset}");
                }
            } catch (OperationCanceledException) {
                sb.AppendLine($"  端点: {TerminalColors.Error}连接超时{AnsiStyleEnumConstants.Reset}");
            } catch (Exception ex) {
                sb.AppendLine($"  端点: {TerminalColors.Error}{ex.Message}{AnsiStyleEnumConstants.Reset}");
            }
        } else {
            sb.AppendLine("  端点: 使用默认端点");
        }

        sb.AppendLine($"  API 密钥: {TerminalColors.Success}已设置{AnsiStyleEnumConstants.Reset}");
    }

    private static void AppendPermissionConfig(StringBuilder sb, ChatCommandContext context) {
        var trustManager = ChatCommandBase.GetService<ITrustFolderManager>(context, typeof(ITrustFolderManager));
        if (trustManager is null) {
            sb.AppendLine("  信任管理器不可用");
            return;
        }

        var cwd = context.GetCommandServices().FileSystem.GetCurrentDirectory();
        if (trustManager.IsTrusted(cwd)) {
            sb.AppendLine($"  工作目录: {TerminalColors.Success}已信任 ({cwd}){AnsiStyleEnumConstants.Reset}");
        } else {
            sb.AppendLine($"  工作目录: {TerminalColors.Warning}未信任 ({cwd}){AnsiStyleEnumConstants.Reset}");
            sb.AppendLine("    使用 /trust add 添加信任");
        }

        var workspaceService = context.GetCommandServices().WorkspaceService;
        if (workspaceService is not null) {
            var dirs = workspaceService.GetAdditionalDirectories();
            if (dirs.Any()) {
                sb.AppendLine($"  额外工作目录: {dirs.Count()} 个");
                foreach (var dir in dirs) {
                    var trusted = trustManager.IsTrusted(dir);
                    var status = trusted ? $"{TerminalColors.Success}已信任{AnsiStyleEnumConstants.Reset}" : $"{TerminalColors.Warning}未信任{AnsiStyleEnumConstants.Reset}";
                    sb.AppendLine($"    {dir} — {status}");
                }
            } else {
                sb.AppendLine("  额外工作目录: 无");
            }
        }
    }

    private static async Task AppendMcpServicesAsync(StringBuilder sb, ChatCommandContext context) {
        var registry = ChatCommandBase.GetService<IMcpToolRegistry>(context, typeof(IMcpToolRegistry));
        if (registry is null) {
            sb.AppendLine("  MCP 工具注册表不可用");
            return;
        }

        try {
            var localCount = await registry.GetLocalToolCountAsync(context.CancellationToken).ConfigureAwait(false);
            var remoteCount = await registry.GetRemoteClientCountAsync(context.CancellationToken).ConfigureAwait(false);

            sb.AppendLine($"  本地工具: {localCount} 个");

            if (remoteCount == 0) {
                sb.AppendLine("  远程 MCP 服务器: 无连接");
                return;
            }

            sb.AppendLine($"  远程 MCP 服务器: {remoteCount} 个");

            var clients = await registry.GetAllRemoteClientsAsync(context.CancellationToken).ConfigureAwait(false);
            foreach (var (clientId, client) in clients) {
                var connected = client.IsConnected;
                var serverName = client.ServerInfo?.Name ?? clientId;
                var status = connected
                    ? $"{TerminalColors.Success}已连接{AnsiStyleEnumConstants.Reset}"
                    : $"{TerminalColors.Error}断开{AnsiStyleEnumConstants.Reset}";

                sb.AppendLine($"    {serverName} — {status}");

                if (connected) {
                    try {
                        using var mcpCts = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
                        mcpCts.CancelAfter(TimeSpan.FromSeconds(10));
                        var toolsResult = await client.ListToolsAsync(mcpCts.Token).ConfigureAwait(false);
                        if (toolsResult.Success)
                            sb.AppendLine($"      工具: {toolsResult.GetData().Count} 个");
                    } catch {
                        sb.AppendLine("      工具: 获取失败");
                    }
                }
            }
        } catch (Exception ex) {
            sb.AppendLine($"  {TerminalColors.Error}MCP状态检查失败: {ex.Message}{AnsiStyleEnumConstants.Reset}");
        }
    }

    private static void AppendOnnxEmbeddingStatus(StringBuilder sb, ChatCommandContext context) {
        var fs = context.GetCommandServices().FileSystem;
        var targetDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "jcc", "embedding");
        var modelPath = Path.Combine(targetDir, "model_quantized.onnx");
        var vocabPath = Path.Combine(targetDir, "vocab.txt");

        sb.AppendLine($"  模型目录: {targetDir}");

        if (fs.FileExists(modelPath)) {
            var modelSizeMB = fs.GetFileLength(modelPath) / (1024.0 * 1024.0);
            sb.AppendLine($"  {TerminalColors.Success}模型: 已下载 ({modelSizeMB:F1} MB){AnsiStyleEnumConstants.Reset}");
        } else {
            sb.AppendLine($"  {TerminalColors.Warning}模型: 未下载 (首次使用代码索引时自动下载){AnsiStyleEnumConstants.Reset}");
        }

        if (fs.FileExists(vocabPath)) {
            sb.AppendLine($"  {TerminalColors.Success}词表: 已下载{AnsiStyleEnumConstants.Reset}");
        } else {
            sb.AppendLine($"  {TerminalColors.Warning}词表: 未下载{AnsiStyleEnumConstants.Reset}");
        }

        var maxSeqLen = Environment.GetEnvironmentVariable(JccEnvVar.OnnxMaxSeqLen.ToValue());
        sb.AppendLine($"  最大序列长度: {(string.IsNullOrEmpty(maxSeqLen) ? "32 (默认)" : maxSeqLen)}");
        var degree = Math.Max(1, Environment.ProcessorCount / 2);
        sb.AppendLine($"  并行实例: {degree} (自动, CPU/2)");
    }
}