namespace JoinCode.ChatCommands;

/// <summary>
/// /doctor 命令 — 对齐 TS doctor.tsx + doctorDiagnostic.ts
/// TS 使用 Doctor React 组件 + getDoctorDiagnostic 收集诊断信息
/// 对齐内容：运行时版本+安装路径+工具检查+环境变量+API连接+权限+MCP+搜索工具状态
/// 架构差异：TS 有 npm/native/package-manager 安装类型检测，C# 为 NativeAOT 单文件发布
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Doctor, Description = "诊断环境配置和依赖", Usage = "/doctor [params [域] [页码]]", Category = ChatCommandCategory.Config, Aliases = ["dr"], IsAvailableWithoutLogin = true)]
public sealed class DoctorCommand : ChatCommandBase {
    /// <summary>可调参数每页条数 — 表现层分页大小，不是可调超参数（不进参数目录）。</summary>
    private const int ParameterPageSize = 20;
    /// <summary>
    /// 执行 /doctor 命令 — 收集并展示环境诊断信息
    /// 检查项包括:应用版本、.NET 运行时、Git、常用工具、搜索工具、环境变量、磁盘空间、网络状态、API 连接、权限配置、MCP 服务
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>命令执行结果,始终返回 Continue 表示继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var rawArgs = GetNormalizedArgs(context);
        if (ChatCommandBase.IsHelpFlag(rawArgs)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /doctor  |  /doctor params [域] [页码]");
            return ChatCommandResult.Continue();
        }
        var (parameterOnly, parameterGroup, parameterPage, argumentError) = ParseParameterView(rawArgs);
        if (argumentError is not null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{argumentError}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }
        if (parameterOnly) {
            var sbParameters = new StringBuilder();
            AppendParameterCatalog(sbParameters, parameterGroup, parameterPage);
            TerminalHelper.WriteLine(sbParameters.ToString());
            return ChatCommandResult.Continue();
        }
        var sb = new StringBuilder();
        var issues = new List<string>();
        await AppendRuntimeSectionAsync(sb, context, issues).ConfigureAwait(false);
        await AppendToolsAndEnvSectionAsync(sb, context).ConfigureAwait(false);
        AppendDiskSpaceSection(sb, issues);
        sb.AppendLine("\n[网络状态]");
        AppendNetworkStatus(sb, context);
        sb.AppendLine("\n[API 连接]");
        await AppendApiConnectionAsync(sb, context, issues).ConfigureAwait(false);
        sb.AppendLine("\n[权限配置]");
        AppendPermissionConfig(sb, context, issues);
        sb.AppendLine("\n[MCP 服务]");
        await AppendMcpServicesAsync(sb, context).ConfigureAwait(false);
        sb.AppendLine("\n[ONNX 嵌入模型]");
        AppendOnnxEmbeddingStatus(sb, context);
        sb.Insert(0, BuildConclusion(issues));
        return await PresentDiagnosisAsync(sb, context).ConfigureAwait(false);
    }

    private async Task AppendRuntimeSectionAsync(StringBuilder sb, ChatCommandContext context, List<string> issues) {
        sb.AppendLine("[应用版本]");
        var version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown";
        sb.AppendLine($"  版本: {version}");
        sb.AppendLine($"  安装路径: {System.AppContext.BaseDirectory}");
        sb.AppendLine("\n[.NET 运行时]");
        var snapshot = JoinCode.Abstractions.Utils.EnvironmentSnapshot.CaptureQuick();
        if (!snapshot.FrameworkDescription.Contains(snapshot.RuntimeVersion, StringComparison.OrdinalIgnoreCase))
            sb.AppendLine($"  版本: {snapshot.RuntimeVersion}");
        sb.AppendLine($"  框架: {snapshot.FrameworkDescription}");
        sb.AppendLine($"  OS: {snapshot.OsDescription}");
        sb.AppendLine($"  架构: {snapshot.ProcessArchitecture}");
        sb.AppendLine("\n[Git]");
        var gitCheck = await RunCommandAsync("git", ["--version"], context.CancellationToken).ConfigureAwait(false);
        if (gitCheck.success) sb.AppendLine($"{TerminalColors.Success}  {FirstLine(gitCheck.output)}{AnsiStyleEnumConstants.Reset}");
        else sb.AppendLine($"{TerminalColors.Error}  Git 未安装或不在 PATH 中{AnsiStyleEnumConstants.Reset}");
        await AppendRepoCaseStatusAsync(sb, context).ConfigureAwait(false);
        AppendExecutionToolStatus(sb, issues);
        AppendSafetyFlagStatus(sb, issues);
    }

    private async Task AppendToolsAndEnvSectionAsync(StringBuilder sb, ChatCommandContext context) {
        sb.AppendLine("\n[常用工具]");
        var toolResults = new StringBuilder();
        await AppendToolCheckAsync(toolResults, "dotnet", ["--version"], "dotnet CLI", context.CancellationToken).ConfigureAwait(false);
        await AppendToolCheckAsync(toolResults, "node", ["--version"], "Node.js", context.CancellationToken).ConfigureAwait(false);
        await AppendToolCheckAsync(toolResults, "npm", ["--version"], "npm", context.CancellationToken).ConfigureAwait(false);
        await AppendToolCheckAsync(toolResults, "python", ["--version"], "Python", context.CancellationToken).ConfigureAwait(false);
        sb.Append(toolResults);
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
    }

    private static void AppendDiskSpaceSection(StringBuilder sb, List<string> issues) {
        sb.AppendLine("\n[磁盘空间]");
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady)) {
            var freeSpaceGB = drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
            var totalSpaceGB = drive.TotalSize / (1024.0 * 1024.0 * 1024.0);
            var usedPercent = (1 - (double)drive.AvailableFreeSpace / drive.TotalSize) * 100;
            var status = usedPercent > 90 ? "[警告]" : "[正常]";
            if (usedPercent > 90) issues.Add($"{drive.Name} 已用 {usedPercent:F0}%，可用仅 {freeSpaceGB:F1} GB：清理磁盘后再跑构建");
            sb.AppendLine($"  {drive.Name} {status} - 可用: {freeSpaceGB:F1} GB / 总计: {totalSpaceGB:F1} GB ({usedPercent:F1}% 已用)");
        }
    }

    private static async Task<ChatCommandResult> PresentDiagnosisAsync(StringBuilder sb, ChatCommandContext context) {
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
            sb.AppendLine($"  检测失败: {ChatCommandBase.FormatUserError(ex)}");
        }
    }

    /// <summary>格式化 core.ignorecase 展示值</summary>
    private static string FormatIgnoreCase(bool? value) => value switch {
        true => "true",
        false => "false",
        null => "未设置（按 Git 默认）",
    };

    /// <summary>结论块 — 只列需要用户动手的项；没问题时明说，免得用户在一百多行里找「到底有没有事」。</summary>
    /// <param name="issues">各节登记的待处理项。</param>
    /// <returns>置于面板顶部的文本（含末尾空行）。</returns>
    private static string BuildConclusion(IReadOnlyList<string> issues) {
        var sb = new StringBuilder();
        if (issues.Count == 0) {
            sb.AppendLine("[结论] 未发现需要处理的问题（下面为环境明细）");
            return sb.AppendLine().ToString();
        }

        sb.AppendLine($"[结论] {issues.Count} 项需要处理");
        foreach (var issue in issues)
            sb.AppendLine($"  - {issue}");
        // 明细里同一件事还会再出现一次：说明上方是摘要，不是错误列表
        sb.AppendLine("  （下列各节为对应明细）");
        return sb.AppendLine().ToString();
    }

    /// <summary>执行工具治理现状 — ADR 0213：按防护归属分组，默认只给摘要。</summary>
    private static void AppendExecutionToolStatus(StringBuilder sb, List<string> issues) {
        sb.AppendLine("\n[执行工具]");
        var registry = ExecutionToolRegistry.Default;
        var deletionTools = registry.Tools.Values
            .Where(static tool => tool.DeletionCapable)
            .OrderBy(static tool => tool.Id, StringComparer.Ordinal)
            .ToList();
        sb.AppendLine($"  已登记 {registry.Tools.Count} 个工具，其中 {deletionTools.Count} 个具备删除能力");
        if (registry.Tools.Count == 0)
            issues.Add("执行工具未登记：检查 resources/tools/execution_tools.yaml 是否随包分发");

        // 19 个工具逐个列「- id: guard」只有内部人看得懂：按防护归属分组，一行一类，先说这条路靠什么防
        foreach (var group in deletionTools
                     .GroupBy(static tool => tool.DeletionGuard, StringComparer.Ordinal)
                     .OrderBy(static g => g.Key, StringComparer.Ordinal)) {
            var ids = string.Join(" / ", group.Select(static tool => tool.Id));
            sb.AppendLine($"    {DescribeDeletionGuard(group.Key)}: {ids}");
        }

        if (IsDoctorVerbose()) {
            foreach (var tool in registry.Tools.Values.OrderBy(static tool => tool.Id, StringComparer.Ordinal)) {
                sb.AppendLine($"    · {tool.Id}: {tool.DeletionGuard}, 删除能力={tool.DeletionCapable}");
            }
        } else {
            sb.AppendLine($"    （完整工具清单: 设置 JCC_DOCTOR_VERBOSE=1 后重跑 /doctor）");
        }
    }

    /// <summary>删除防护归属的中文说明 — 值来自 resources/tools/execution_tools.yaml 的 deletion_guard。</summary>
    private static string DescribeDeletionGuard(string guard) => guard switch {
        "shell-pipeline" => "Shell 命令链（二阶段确认 + 容量事实）",
        "dedicated-tool" => "专用删除工具（先枚举计量，再逐项删，写审计）",
        "code-scan" => "代码扫描（拦截 File.Delete 一类调用）",
        "static-scan" => "脚本静态扫描（拦截删除 cmdlet）",
        "desktop-policy" => "桌面操作策略（可间接操作删除 UI）",
        "process-policy" => "进程操作策略",
        "plan-policy" => "计划步骤策略",
        "sandbox" => "沙箱边界",
        "remote-policy" => "远端策略（本机不可控）",
        _ => guard,
    };

    private static bool IsDoctorVerbose() =>
        string.Equals(Environment.GetEnvironmentVariable("JCC_DOCTOR_VERBOSE"), "1", StringComparison.Ordinal);

    /// <summary>安全开关与阈值现状 — ADR 0213：默认值来自 resources/config/feature_flags/ 分域目录。</summary>
    private static void AppendSafetyFlagStatus(StringBuilder sb, List<string> issues) {
        // 开关与阈值分开：布尔混在「1024/1000/7」里，用户既看不出单位，也分不清哪些是能关掉的开关
        sb.AppendLine("\n[安全开关]");
        foreach (var flag in FeatureFlagCatalog.Default.Flags.Values
                     .OrderBy(static flag => flag.Group, StringComparer.Ordinal)
                     .ThenBy(static flag => flag.Key, StringComparer.Ordinal)) {
            var state = FeatureFlagCatalog.GetBool(flag.Key) ? "启用" : "关闭";
            var env = IsDoctorVerbose() ? $"  [{flag.Key} → {flag.Env}]" : $"  [{flag.Env}]";
            sb.AppendLine($"  {flag.Description}: {state}{env}");
        }

        // 防护被关掉是「静默变弱」，必须进结论；其余关掉的开关属于用户偏好，不打扰。
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.DeletionConfirm))
            issues.Add("删除二阶段确认已关闭（DeletionConfirm=false）：把它设回 true 恢复删除前确认");

        sb.AppendLine("\n[删除阈值]");
        foreach (var threshold in FeatureFlagCatalog.Default.Thresholds.Values
                     .OrderBy(static threshold => threshold.Key, StringComparer.Ordinal)) {
            var raw = threshold.Type == "long"
                ? FeatureFlagCatalog.GetLong(threshold.Key)
                : FeatureFlagCatalog.GetInt(threshold.Key);
            sb.AppendLine($"  {threshold.Description}: {FormatThreshold(threshold.Key, raw)}  [{threshold.Env}]");
        }

        // ADR 0213 扩展：可调参数目录。254 项一次全列会把诊断面板淹掉，默认只给首页 + 域统计，
        // 续页与按域明细走 /doctor params [域] [页码]。
        AppendParameterCatalog(sb, group: null, page: 1, mentionSiblings: true);
    }

    /// <summary>
    /// 阈值单位化 — 裸字节/裸毫秒对用户没有刻度感（1048576 到底多大？）。
    /// </summary>
    private static string FormatThreshold(string key, long value) {
        if (key.EndsWith("Bytes", StringComparison.Ordinal)) {
            const double kib = 1024d, mib = kib * 1024, gib = mib * 1024;
            var text = value >= gib ? $"{value / gib:0.##} GiB"
                : value >= mib ? $"{value / mib:0.##} MiB"
                : value >= kib ? $"{value / kib:0.##} KiB"
                : $"{value} 字节";
            return $"{text}（{value.ToString(CultureInfo.InvariantCulture)} 字节）";
        }

        if (key.EndsWith("Ms", StringComparison.Ordinal))
            return $"{value.ToString(CultureInfo.InvariantCulture)} ms";
        if (key.EndsWith("Days", StringComparison.Ordinal))
            return $"{value.ToString(CultureInfo.InvariantCulture)} 天";
        if (key.Contains("Files", StringComparison.Ordinal))
            return $"{value.ToString(CultureInfo.InvariantCulture)} 个文件";

        return value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>解析 <c>/doctor params [域] [页码]</c>：首位非 params 视为未知参数，页码/域名位置可互换。</summary>
    /// <param name="raw">归一化后的参数字符串。</param>
    /// <returns>是否进入参数视图、域过滤、页码、错误提示（非空即用法错误）。</returns>
    private static (bool ParameterOnly, string? Group, int Page, string? Error) ParseParameterView(string raw) {
        if (string.IsNullOrWhiteSpace(raw)) return (false, null, 1, null);

        var parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!string.Equals(parts[0], "params", StringComparison.OrdinalIgnoreCase)) {
            return (false, null, 1, $"未知参数: {raw}");
        }

        string? group = null;
        var page = 1;
        for (var index = 1; index < parts.Length; index++) {
            var part = parts[index];
            if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) {
                if (parsed < 1) {
                    var example = group is null ? "/doctor params 2" : $"/doctor params {group} 2";
                    return (false, null, 1, $"页码需为正整数（收到: {part}），例如 {example}");
                }
                page = parsed;
            } else if (group is null) {
                group = part;
            } else {
                // 第二个非数字参数只能是页码写错了：直接点出来，别让用户以为是域写错
                return (false, null, 1, $"页码需为数字（收到: {part}），例如 /doctor params {group} 2");
            }
        }

        // 域名校验前置：拼错的域名静默返回 0 项会被误读成「该域没有参数」。
        if (group is not null && !FeatureFlagCatalog.Default.Parameters.Values
                .Any(parameter => string.Equals(parameter.Group, group, StringComparison.OrdinalIgnoreCase))) {
            return (false, null, 1, $"未知参数域: {group}。可用域: {DescribeParameterGroups()}");
        }

        return (true, group, Math.Max(1, page), null);
    }

    /// <summary>描述尾部标点清理 — 「…（性能保护）。: 100」这种双标点是 YAML 描述自带句号造成的。</summary>
    /// <param name="description">YAML 里的 description。</param>
    /// <returns>去掉尾部句号/分号/破折号后的描述。</returns>
    private static string TrimDescriptionTail(string description) =>
        description.TrimEnd(' ', '。', '.', '；', ';', '—', '-', '：', ':');

    /// <summary>域清单 — 拼错域名时报错要能直接抄一个合法域名。</summary>
    /// <returns>形如 <c>abstractions / apps / …</c> 的域名串。</returns>
    private static string DescribeParameterGroups() =>
        string.Join(" / ", FeatureFlagCatalog.Default.Parameters.Values
            .Select(static parameter => parameter.Group)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static group => group, StringComparer.Ordinal));

    /// <summary>按页输出参数目录（按域 → 键排序），越界页码钳到末页并提示，不静默返回空。</summary>
    /// <param name="sb">输出缓冲。</param>
    /// <param name="group">域过滤；null 表示全部域。</param>
    /// <param name="page">页码（1 起）。</param>
    /// <param name="mentionSiblings">是否提示「另有开关/阈值」——只有长面板里才有那两节，参数视图里提就是空指。</param>
    private static void AppendParameterCatalog(StringBuilder sb, string? group, int page, bool mentionSiblings = false) {
        var all = FeatureFlagCatalog.Default.Parameters.Values;
        var scope = group is null
            ? all.ToList()
            : all.Where(parameter => string.Equals(parameter.Group, group, StringComparison.OrdinalIgnoreCase)).ToList();
        if (scope.Count == 0) {
            sb.AppendLine("\n[可调参数] 0 项（参数目录未登记参数）");
            return;
        }

        var ordered = scope
            .OrderBy(static parameter => parameter.Group, StringComparer.Ordinal)
            .ThenBy(static parameter => parameter.Key, StringComparer.Ordinal)
            .ToList();
        var pageCount = Math.Max(1, (ordered.Count + ParameterPageSize - 1) / ParameterPageSize);
        var currentPage = Math.Clamp(page, 1, pageCount);
        var scopeText = group is null ? "全部域" : group;
        var requestedNote = page > pageCount ? $"（请求第 {page} 页超出范围，已按末页显示）" : string.Empty;
        sb.AppendLine($"\n[可调参数] {scopeText} {ordered.Count} 项 — 第 {currentPage}/{pageCount} 页（每页 {ParameterPageSize} 项，默认值/覆盖来自 resources/config/feature_flags/）{requestedNote}");
        // 表头只说「来自 YAML」用户改不动：给出两条真实可执行的覆盖入口，env 名在 verbose 下逐项露出。
        sb.AppendLine("  改法: 编辑 resources/config/feature_flags/ 下对应分域 yaml，或设对应环境变量（JCC_DOCTOR_VERBOSE=1 可看每项的 JCC_PARAM_* 名）");
        // 同一参数目录里还有开关与阈值，只报参数条数会让人以为漏了
        if (mentionSiblings)
            sb.AppendLine($"  另有 {FeatureFlagCatalog.Default.Flags.Count} 个安全开关、{FeatureFlagCatalog.Default.Thresholds.Count} 项删除阈值（见上方两节）");

        string? lastGroup = null;
        foreach (var parameter in ordered.Skip((currentPage - 1) * ParameterPageSize).Take(ParameterPageSize)) {
            if (!string.Equals(parameter.Group, lastGroup, StringComparison.Ordinal)) {
                lastGroup = parameter.Group;
                var groupCount = ordered.Count(candidate => string.Equals(candidate.Group, lastGroup, StringComparison.Ordinal));
                sb.AppendLine($"  ── {lastGroup} ({groupCount}) ──");
            }
            // 与 [安全开关]/[删除阈值] 同一口径：用户看描述和带单位的量，内部 key 只在 verbose 下露出。
            var env = IsDoctorVerbose() ? $"  [{parameter.Key} → {parameter.Env}]" : string.Empty;
            sb.AppendLine($"    {TrimDescriptionTail(parameter.Description)}: {FormatParameterValue(parameter)}{env}");
        }

        var groupScope = group is null ? string.Empty : $" {group}";
        var paging = currentPage < pageCount
            ? $"下一页: /doctor params{groupScope} {currentPage + 1}"
            : "末页";
        var groupSummary = string.Join(" / ", ordered
            .GroupBy(static parameter => parameter.Group, StringComparer.Ordinal)
            .Select(static grouping => $"{grouping.Key}({grouping.Count()})"));
        sb.AppendLine($"  ── {paging}；按域查看: /doctor params <域>；域: {groupSummary} ──");
    }

    /// <summary>按参数类型读取当前值（环境变量已覆盖）：整型走单位化，浮点/金额保留至多 4 位小数。</summary>
    private static string FormatParameterValue(FeatureFlagDefinition parameter) => parameter.Type switch {
        "long" => FormatThreshold(parameter.Key, FeatureFlagCatalog.GetLong(parameter.Key)),
        "double" => FeatureFlagCatalog.GetDouble(parameter.Key).ToString("0.####", CultureInfo.InvariantCulture),
        "float" => FeatureFlagCatalog.GetFloat(parameter.Key).ToString("0.####", CultureInfo.InvariantCulture),
        "decimal" => FeatureFlagCatalog.GetDecimal(parameter.Key).ToString("0.####", CultureInfo.InvariantCulture),
        _ => FormatThreshold(parameter.Key, FeatureFlagCatalog.GetInt(parameter.Key)),
    };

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

    private static async Task AppendApiConnectionAsync(StringBuilder sb, ChatCommandContext context, List<string> issues) {
        var configService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));
        if (configService is null) {
            sb.AppendLine("  配置服务不可用");
            issues.Add("配置服务不可用：无法读取供应商与凭据，/login 与 /status 也会失效");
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
                issues.Add(hubIssue);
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
            issues.Add($"API 密钥未设置（供应商 {provider}）：运行 /login {provider}");
            return;
        }

        sb.AppendLine($"  供应商: {TerminalColors.Success}{provider}{AnsiStyleEnumConstants.Reset}");

        await AppendEndpointStatusAsync(sb, endpoint, context.CancellationToken).ConfigureAwait(false);

        sb.AppendLine($"  API 密钥: {TerminalColors.Success}已设置{AnsiStyleEnumConstants.Reset}");
    }

    private static async Task AppendEndpointStatusAsync(StringBuilder sb, string? endpoint, CancellationToken ct) {
        if (string.IsNullOrEmpty(endpoint)) {
            sb.AppendLine("  端点: 使用默认端点");
            return;
        }

        try {
            using var http = new System.Net.Http.HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("DoctorCommand.TimeoutMs") };
            var response = await http.GetAsync(endpoint, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) {
                sb.AppendLine($"  端点: {TerminalColors.Success}可达 ({(int)response.StatusCode}){AnsiStyleEnumConstants.Reset}");
            } else {
                sb.AppendLine($"  端点: {TerminalColors.Warning}响应异常 ({(int)response.StatusCode}){AnsiStyleEnumConstants.Reset}");
            }
        } catch (OperationCanceledException) {
            sb.AppendLine($"  端点: {TerminalColors.Error}连接超时{AnsiStyleEnumConstants.Reset}");
        } catch (Exception ex) {
            sb.AppendLine($"  端点: {TerminalColors.Error}{ChatCommandBase.FormatUserError(ex)}{AnsiStyleEnumConstants.Reset}");
        }
    }

    private static void AppendPermissionConfig(StringBuilder sb, ChatCommandContext context, List<string> issues) {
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
            issues.Add($"工作目录未信任：/trust add 添加后重试（否则每次写入都要确认）");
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
                // 结论登记放在循环外：逐项追加里再套一层 if 会撞嵌套深度门禁
                issues.AddRange(dirs
                    .Where(dir => !trustManager.IsTrusted(dir))
                    .Select(dir => $"额外工作目录未信任: {dir}（/trust add 添加）"));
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
                var serverName = client.ServerInfo?.Name ?? clientId.Value;
                var status = connected
                    ? $"{TerminalColors.Success}已连接{AnsiStyleEnumConstants.Reset}"
                    : $"{TerminalColors.Error}断开{AnsiStyleEnumConstants.Reset}";

                sb.AppendLine($"    {serverName} — {status}");

                if (connected) {
                    try {
                        using var mcpCts = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
                        mcpCts.CancelAfter(FeatureFlagCatalog.GetTimeSpan("DoctorCommand.CancelAfterMs"));
                        var toolsResult = await client.ListToolsAsync(mcpCts.Token).ConfigureAwait(false);
                        if (toolsResult.Success)
                            sb.AppendLine($"      工具: {toolsResult.GetData().Count} 个");
                    } catch {
                        sb.AppendLine("      工具: 获取失败");
                    }
                }
            }
        } catch (Exception ex) {
            sb.AppendLine($"  {TerminalColors.Error}MCP状态检查失败: {ChatCommandBase.FormatUserError(ex)}{AnsiStyleEnumConstants.Reset}");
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