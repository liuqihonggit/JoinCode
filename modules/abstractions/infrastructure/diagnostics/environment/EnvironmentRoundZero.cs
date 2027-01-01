namespace Infrastructure.Diagnostics;

/// <summary>第 0 轮环境预检事实类型（DSG074）。</summary>
public enum EnvironmentFactKind {
    /// <summary>可执行工具（python / powershell / node 等，含版本）。</summary>
    Tool,

    /// <summary>项目指令文件（AGENTS.md / CLAUDE.md 等）。</summary>
    InstructionFile,
}

/// <summary>第 0 轮环境预检的一条事实（DSG074）。</summary>
public sealed record EnvironmentFact {
    /// <summary>事实名（工具名或文件名，与配置项一致）。</summary>
    public required string Name { get; init; }

    /// <summary>事实类型。</summary>
    public EnvironmentFactKind Kind { get; init; }

    /// <summary>是否存在/可用。</summary>
    public bool Present { get; init; }

    /// <summary>工具版本（仅 Tool 且 Present 时可能有值，如 3.12.4）。</summary>
    public string? Version { get; init; }

    /// <summary>附加说明（实际命中的可执行文件名或文件路径，如 pwsh / python3 / 绝对路径）。</summary>
    public string? Detail { get; init; }

    /// <summary>未安装时的推荐安装命令（来自平台安装器计划，如 winget install ...）。</summary>
    public string? InstallCommand { get; init; }

    /// <summary>已启动后台自动安装时的工具任务句柄（全后台架构 tooltask id）。</summary>
    public TaskId? InstallTaskId { get; init; }

    /// <summary>是否属于当前项目的推荐依赖（命中项目标记）或通用推荐工具（如 python）。</summary>
    public bool RecommendedForProject { get; init; }

    /// <summary>推荐原因（命中的项目标记文件名 / "通用"）。</summary>
    public string? RecommendationReason { get; init; }
}

/// <summary>第 0 轮环境捕获结果（DSG074）— 预检事实 + Git 跨分支冲突。</summary>
public sealed record EnvironmentRoundZeroResult {
    /// <summary>工具/指令文件预检事实。</summary>
    public IReadOnlyList<EnvironmentFact> Facts { get; init; } = [];

    /// <summary>Git 跨分支/worktree 冲突。</summary>
    public IReadOnlyList<EnvironmentConflict> Conflicts { get; init; } = [];
}

/// <summary>平台安装计划（DSG074）— 缺失工具的首轮推荐安装命令或后台自动安装执行参数。</summary>
public sealed record EnvironmentInstallPlan {
    /// <summary>工具名（与 round_zero.tools 一致）。</summary>
    public required string Tool { get; init; }

    /// <summary>安装器标识（winget / brew / apt-get）。</summary>
    public required string Installer { get; init; }

    /// <summary>可执行文件名。</summary>
    public required string Executable { get; init; }

    /// <summary>参数列表（参数化启动，不经 shell 拼接）。</summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>推荐给用户/AI 的单行安装命令。</summary>
    public required string DisplayCommand { get; init; }

    /// <summary>是否可由后台任务直接执行（需要提权的包管理器为 false，仅推荐命令）。</summary>
    public bool AutoInstallable { get; init; } = true;
}

/// <summary>
/// 平台工具安装计划目录（DSG074）— 按当前 OS 给出缺失工具的推荐安装命令与后台安装参数。
/// <para>Windows 走 winget；macOS 走 brew；Linux 走 apt-get（需提权，仅推荐不自动执行）。</para>
/// </summary>
public static class EnvironmentInstallCatalog {
    /// <summary>按当前平台查询工具安装计划；无计划返回 false。</summary>
    public static bool TryGetPlan(string toolName, [NotNullWhen(true)] out EnvironmentInstallPlan? plan) {
        plan = null;
        if (string.IsNullOrWhiteSpace(toolName)) return false;
        if (OperatingSystem.IsWindows()) {
            plan = CreateWindowsPlan(toolName);
            return plan is not null;
        }
        if (OperatingSystem.IsMacOS()) {
            plan = CreateMacPlan(toolName);
            return plan is not null;
        }
        plan = CreateLinuxPlan(toolName);
        return plan is not null;
    }

    private static EnvironmentInstallPlan? CreateWindowsPlan(string tool) {
        var id = tool switch {
            "python" or "python3" => "Python.Python.3.12",
            "node" => "OpenJS.NodeJS.LTS",
            "powershell" => "Microsoft.PowerShell",
            "git" => "Git.Git",
            "dotnet" => "Microsoft.DotNet.SDK.8",
            "go" => "GoLang.Go",
            "rustc" => "Rustlang.Rustup",
            "java" => "EclipseAdoptium.Temurin.21.JDK",
            "php" => "PHP.PHP",
            "ruby" => "RubyInstallerTeam.Ruby",
            _ => null,
        };
        if (id is null) return null;
        return new EnvironmentInstallPlan {
            Tool = tool,
            Installer = "winget",
            Executable = "winget",
            Arguments = ["install", "-e", "--id", id, "--accept-source-agreements", "--accept-package-agreements", "--silent"],
            DisplayCommand = $"winget install -e --id {id}",
        };
    }

    private static EnvironmentInstallPlan? CreateMacPlan(string tool) {
        var spec = tool switch {
            "python" or "python3" => "install python",
            "node" => "install node",
            "powershell" => "install --cask powershell",
            "git" => "install git",
            "dotnet" => "install --cask dotnet-sdk",
            "go" => "install go",
            "rustc" => "install rust",
            "java" => "install --cask temurin",
            "php" => "install php",
            "ruby" => "install ruby",
            _ => null,
        };
        if (spec is null) return null;
        var args = spec.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return new EnvironmentInstallPlan {
            Tool = tool,
            Installer = "brew",
            Executable = "brew",
            Arguments = args,
            DisplayCommand = $"brew {spec}",
        };
    }

    private static EnvironmentInstallPlan? CreateLinuxPlan(string tool) {
        string[]? packages = tool switch {
            "python" or "python3" => ["python3"],
            "node" => ["nodejs", "npm"],
            "powershell" => ["powershell"],
            "git" => ["git"],
            "dotnet" => ["dotnet-sdk-8.0"],
            "go" => ["golang-go"],
            "rustc" => ["rustc"],
            "java" => ["default-jdk"],
            "php" => ["php"],
            "ruby" => ["ruby"],
            _ => null,
        };
        if (packages is null) return null;
        var display = $"sudo apt-get install -y {string.Join(" ", packages)}";
        return new EnvironmentInstallPlan {
            Tool = tool,
            Installer = "apt-get",
            Executable = "apt-get",
            Arguments = ["install", "-y", .. packages],
            DisplayCommand = display,
            AutoInstallable = false,
        };
    }
}

/// <summary>把第 0 轮环境预检结果渲染为引导 AI 首次提示词的紧凑卡片（DSG074）。</summary>
public static class EnvironmentRoundZeroFormatter {
    private const string CloseTag = "</environment_round_zero>";

    /// <summary>
    /// 渲染第 0 轮引导卡 — 只输出可执行建议：缺失且被项目/通用推荐的工具 + 全部项目规则文件缺失时才提示创建；
    /// 已安装工具版本与已加载的项目规则已在首次系统提示词 EnvironmentSection/ProjectRulesSection 中，
    /// 这里不重复列出；没有任何可执行建议时返回空串（零 token 注入）。
    /// </summary>
    public static string Format(IReadOnlyList<EnvironmentFact> facts, int maxChars = 560) {
        if (facts is null || facts.Count == 0) return string.Empty;
        var parts = new List<string>();
        var missingTools = new List<string>();
        var presentFiles = 0;
        var missingFiles = new List<string>();
        foreach (var fact in facts) {
            if (fact.Kind == EnvironmentFactKind.Tool) {
                AppendToolPart(fact, parts, missingTools);
                continue;
            }
            if (fact.Present) presentFiles++;
            else missingFiles.Add(fact.Name);
        }
        var needRuleHint = presentFiles == 0 && missingFiles.Count > 0;
        if (needRuleHint) parts.Add($"无项目规则({string.Join("/", missingFiles)})");
        if (parts.Count == 0) return string.Empty;
        var body = $"{string.Join("; ", parts)}｜建议: {BuildAdvice(missingTools, needRuleHint, missingFiles)}";
        var xml = $"<environment_round_zero ignorable=\"true\">{Escape(body)}{CloseTag}";
        return TruncateXml(xml, maxChars);
    }

    private static void AppendToolPart(EnvironmentFact fact, List<string> parts, List<string> missingTools) {
        if (fact.Present || !fact.RecommendedForProject) return;
        var reason = string.IsNullOrWhiteSpace(fact.RecommendationReason) ? string.Empty : $"({fact.RecommendationReason})";
        var extra = string.Empty;
        if (fact.InstallTaskId is { IsEmpty: false }) extra = $"(后台安装中 {fact.InstallTaskId.Value})";
        else if (!string.IsNullOrWhiteSpace(fact.InstallCommand)) extra = $"[安装: {fact.InstallCommand}]";
        parts.Add($"{fact.Name}{reason}=未安装{extra}");
        missingTools.Add(fact.Name);
    }

    private static string BuildAdvice(List<string> missingTools, bool needRuleHint, List<string> missingFiles) {
        var advice = new List<string>();
        if (missingTools.Count > 0) advice.Add("勿直接调用缺失工具，可先安装或等待后台任务");
        if (needRuleHint) advice.Add($"建议创建 {string.Join("/", missingFiles)} 记录项目约定");
        return string.Join("；", advice);
    }

    private static string TruncateXml(string xml, int maxChars) {
        if (maxChars <= 0 || xml.Length <= maxChars) return xml;
        var keep = Math.Max(1, maxChars - CloseTag.Length - 1);
        return string.Concat(xml.AsSpan(0, Math.Min(keep, xml.Length)), "…", CloseTag);
    }

    private static string Escape(string text) =>
        System.Security.SecurityElement.Escape(text) ?? string.Empty;
}

/// <summary>
/// 第 0 轮环境预检探测器（DSG074）— 既有首轮提示词环境探测（EnvironmentSection）与第 0 轮状态机共用的唯一工具探测注册表。
/// <para>探测配置声明的工具版本（python / powershell / node 等，支持 python→python3、pwsh→powershell 回退）与项目指令文件
/// （AGENTS.md / CLAUDE.md 等）；工具结果按工具名做进程内缓存（TTL 由 RuntimeEvents.RoundZeroProbeCacheTtlMs 控制），
/// 因此系统提示词与第 0 轮感知卡不会重复起进程、版本也保持一致。任何探测失败降级为 Present=false，不影响主流程。</para>
/// </summary>
public sealed class EnvironmentRoundZeroProbe {
    private sealed record ToolCandidate(string FileName, IReadOnlyList<string> Arguments, bool SkipArgumentValidation = false);
    private sealed record ToolSpec(IReadOnlyList<ToolCandidate> Candidates);

    private static readonly Lazy<EnvironmentRoundZeroProbe> s_default = new(static () =>
        new EnvironmentRoundZeroProbe(FileSystemFactory.Create(), global::IO.ProcessService.ProcessServiceFactory.Create()));
    private static readonly Regex s_versionRegex = new(@"\d+\.\d+(?:\.\d+)*", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly FrozenDictionary<string, ToolSpec> s_specs = BuildSpecs();

    private readonly IFileSystem _fs;
    private readonly IProcessService _processService;
    private readonly Func<DateTimeOffset> _clock;
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, EnvironmentFact Fact)> _toolCache =
        new(StringComparer.Ordinal);

    /// <summary>按文件系统、进程服务与可选时钟创建探测器（测试可注入替身）。</summary>
    public EnvironmentRoundZeroProbe(IFileSystem fileSystem, IProcessService processService, Func<DateTimeOffset>? clock = null) {
        _fs = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _processService = processService ?? throw new ArgumentNullException(nameof(processService));
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>默认实例（真实文件系统与进程服务）。</summary>
    public static EnvironmentRoundZeroProbe Default => s_default.Value;

    /// <summary>系统提示词 EnvironmentSection 展示的开发工具清单（顺序与原提示词一致，最后为 PowerShell）。</summary>
    public static IReadOnlyList<string> DevToolList { get; } =
        ["node", "python", "python3", "go", "rustc", "java", "dotnet", "php", "ruby", "powershell"];

    /// <summary>支持探测的工具名列表（YAML round_zero.tools 校验用）。</summary>
    public static IReadOnlyList<string> SupportedTools { get; } = s_specs.Keys.ToArray();

    /// <summary>工具名是否受支持。</summary>
    public static bool IsSupportedTool(string name) => !string.IsNullOrWhiteSpace(name) && s_specs.ContainsKey(name);

    /// <summary>把工具事实格式化为系统提示词 EnvironmentSection 的展示行（如 Node.js v22.11.0 / PowerShell 7+ 7.4.6）。</summary>
    public static string FormatDisplayLine(EnvironmentFact fact) => fact.Name switch {
        "node" => $"Node.js {fact.Version}",
        "python" => $"Python {fact.Version}",
        "python3" => $"Python3 {fact.Version}",
        "go" => $"Go {fact.Version}",
        "rustc" => $"Rust {fact.Version}",
        "java" => $"Java {fact.Version}",
        "dotnet" => $"dotnet {fact.Version}",
        "php" => $"PHP {fact.Version}",
        "ruby" => $"Ruby {fact.Version}",
        "powershell" => string.Equals(fact.Detail, "pwsh", StringComparison.OrdinalIgnoreCase)
            ? $"PowerShell 7+ {fact.Version}"
            : $"Windows PowerShell {fact.Version}",
        _ => $"{fact.Name} {fact.Version}",
    };

    /// <summary>清空工具探测缓存（后台安装完成后调用，让下一次探测拿到新版本）。</summary>
    public void InvalidateToolCache() => _toolCache.Clear();

    /// <summary>按配置探测指定工作目录的工具版本与项目指令文件，并按项目标记/通用推荐标注推荐工具。</summary>
    public async Task<IReadOnlyList<EnvironmentFact>> ProbeAsync(
        string? workingDirectory, RuntimeRoundZeroConfig config, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(config);
        var cwd = string.IsNullOrWhiteSpace(workingDirectory) ? _fs.GetCurrentDirectory() : workingDirectory;
        var facts = new List<EnvironmentFact>();
        if (config.Tools.Count > 0) {
            var toolFacts = await GetToolFactsAsync(config.Tools, config.ToolTimeoutMs, cancellationToken).ConfigureAwait(false);
            var matches = DetectProjectMatches(cwd, config);
            foreach (var fact in toolFacts)
                facts.Add(ApplyProjectRecommendation(fact, config, matches));
        }
        foreach (var file in config.InstructionFiles)
            facts.Add(ProbeInstructionFile(cwd, file));
        return facts;
    }

    private Dictionary<string, string> DetectProjectMatches(string cwd, RuntimeRoundZeroConfig config) {
        var matches = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in config.ProjectMarkers) {
            foreach (var marker in pair.Value) {
                if (!MarkerExists(cwd, marker)) continue;
                matches[pair.Key] = marker;
                break;
            }
        }
        return matches;
    }

    private bool MarkerExists(string cwd, string marker) {
        try {
            if (marker.Contains('*') || marker.Contains('?'))
                return _fs.EnumerateFiles(cwd, marker, SearchOption.TopDirectoryOnly).Any();
            return _fs.FileExists(Path.Combine(cwd, marker));
        } catch (Exception ex) {
            Diag.WriteLine($"[ROUND0-PROBE] marker check failed {marker}: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static EnvironmentFact ApplyProjectRecommendation(
        EnvironmentFact fact, RuntimeRoundZeroConfig config, IReadOnlyDictionary<string, string> matches) {
        if (fact.Kind != EnvironmentFactKind.Tool) return fact;
        for (var i = 0; i < config.UniversalRecommendTools.Count; i++) {
            if (string.Equals(config.UniversalRecommendTools[i], fact.Name, StringComparison.Ordinal))
                return fact with { RecommendedForProject = true, RecommendationReason = "通用" };
        }
        return matches.TryGetValue(fact.Name, out var marker)
            ? fact with { RecommendedForProject = true, RecommendationReason = marker }
            : fact with { RecommendedForProject = false, RecommendationReason = null };
    }

    /// <summary>同步探测开发工具（供系统提示词 EnvironmentSection 复用同一缓存与解析逻辑）。</summary>
    public IReadOnlyList<EnvironmentFact> ProbeToolsSync(IReadOnlyList<string> tools, int timeoutMs) {
        // 工具间探测相互独立，并发起进程；结果按下标回填，保持入参顺序
        var slots = new Task<EnvironmentFact>[tools.Count];
        for (var i = 0; i < tools.Count; i++) {
            var tool = tools[i];
            slots[i] = Task.Run(() => {
                if (TryGetCachedTool(tool, out var cached)) return cached;
                var fact = ProbeToolSync(tool, timeoutMs);
                StoreToolFact(tool, fact);
                return fact;
            }, CancellationToken.None);
        }
        // style-allow: sync-block — 同步提示词章节（EnvironmentSection）契约需要同步拿到探测结果
        Task.WhenAll(slots).GetAwaiter().GetResult();
        var facts = new List<EnvironmentFact>(tools.Count);
        foreach (var task in slots) facts.Add(task.Result);
        return facts;
    }

    private EnvironmentFact ProbeInstructionFile(string cwd, string file) {
        var fullPath = Path.Combine(cwd, file);
        var present = false;
        try {
            present = _fs.FileExists(fullPath);
        } catch (Exception ex) {
            Diag.WriteLine($"[ROUND0-PROBE] file check failed {file}: {ex.GetType().Name}: {ex.Message}");
        }
        return new EnvironmentFact {
            Name = file,
            Kind = EnvironmentFactKind.InstructionFile,
            Present = present,
            Detail = present ? fullPath : null,
        };
    }

    private async Task<IReadOnlyList<EnvironmentFact>> GetToolFactsAsync(IReadOnlyList<string> tools, int timeoutMs, CancellationToken cancellationToken) {
        var result = new EnvironmentFact[tools.Count];
        var pending = new List<(int Index, string Tool, Task<EnvironmentFact> Task)>();
        for (var i = 0; i < tools.Count; i++) {
            if (TryGetCachedTool(tools[i], out var cached)) {
                result[i] = cached;
                continue;
            }
            pending.Add((i, tools[i], ProbeToolAsync(tools[i], timeoutMs, cancellationToken)));
        }
        foreach (var item in pending) {
            var fact = await item.Task.ConfigureAwait(false);
            StoreToolFact(item.Tool, fact);
            result[item.Index] = fact;
        }
        PruneToolCache();
        return result;
    }

    private bool TryGetCachedTool(string tool, [NotNullWhen(true)] out EnvironmentFact? fact) {
        fact = null;
        if (!_toolCache.TryGetValue(tool, out var cached)) return false;
        if (_clock() - cached.At >= RuntimeEventSettings.RoundZeroProbeCacheTtl) return false;
        fact = cached.Fact;
        return true;
    }

    private void StoreToolFact(string tool, EnvironmentFact fact) => _toolCache[tool] = (_clock(), fact);

    private void PruneToolCache() {
        var now = _clock();
        var ttl = RuntimeEventSettings.RoundZeroProbeCacheTtl;
        foreach (var pair in _toolCache) {
            if (now - pair.Value.At >= ttl)
                _toolCache.TryRemove(pair.Key, out _);
        }
        var maxEntries = RuntimeEventSettings.BootstrapCacheEntries;
        while (_toolCache.Count > maxEntries) {
            var oldestKey = string.Empty;
            var oldestAt = DateTimeOffset.MaxValue;
            foreach (var pair in _toolCache) {
                if (pair.Value.At < oldestAt) {
                    oldestAt = pair.Value.At;
                    oldestKey = pair.Key;
                }
            }
            if (oldestKey.Length == 0 || !_toolCache.TryRemove(oldestKey, out _)) break;
        }
    }

    private async Task<EnvironmentFact> ProbeToolAsync(string toolName, int timeoutMs, CancellationToken cancellationToken) {
        if (!s_specs.TryGetValue(toolName, out var spec)) return MissingFact(toolName);
        foreach (var candidate in spec.Candidates) {
            try {
                var result = await _processService.ExecuteAsync(new ProcessOptions {
                    FileName = candidate.FileName,
                    ArgumentList = candidate.Arguments,
                    TimeoutMs = timeoutMs,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    SkipArgumentValidation = candidate.SkipArgumentValidation,
                }, cancellationToken).ConfigureAwait(false);
                var fact = TryCreatePresentFact(toolName, candidate, result.Success, result.StandardOutput, result.StandardError);
                if (fact is not null) return fact;
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                throw;
            } catch (Exception ex) {
                Diag.WriteLine($"[ROUND0-PROBE] {toolName} via {candidate.FileName} failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
        return MissingFact(toolName);
    }

    private EnvironmentFact ProbeToolSync(string toolName, int timeoutMs) {
        if (!s_specs.TryGetValue(toolName, out var spec)) return MissingFact(toolName);
        foreach (var candidate in spec.Candidates) {
            var (success, stdout, stderr) = RunProcessSync(candidate, timeoutMs);
            var fact = TryCreatePresentFact(toolName, candidate, success, stdout, stderr);
            if (fact is not null) return fact;
        }
        return MissingFact(toolName);
    }

    private (bool Success, string Stdout, string Stderr) RunProcessSync(ToolCandidate candidate, int timeoutMs) {
        try {
            var options = new ProcessOptions {
                FileName = candidate.FileName,
                ArgumentList = candidate.Arguments,
                TimeoutMs = timeoutMs,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                SkipArgumentValidation = candidate.SkipArgumentValidation,
            };
            // style-allow: sync-block — 同步提示词章节（EnvironmentSection）契约需要同步拿到探测结果
            var result = Task.Run(() => _processService.ExecuteAsync(options)).GetAwaiter().GetResult();
            return (result.Success, result.StandardOutput, result.StandardError);
        } catch (Exception ex) {
            Diag.WriteLine($"[ROUND0-PROBE] sync {candidate.FileName} failed: {ex.GetType().Name}: {ex.Message}");
            return (false, string.Empty, string.Empty);
        }
    }

    private static EnvironmentFact? TryCreatePresentFact(
        string toolName, ToolCandidate candidate, bool success, string stdout, string stderr) {
        if (!success) return null;
        var version = ExtractVersion(stdout) ?? ExtractVersion(stderr);
        if (version is null) return null;
        return new EnvironmentFact {
            Name = toolName,
            Kind = EnvironmentFactKind.Tool,
            Present = true,
            Version = version,
            Detail = candidate.FileName,
        };
    }

    private static EnvironmentFact MissingFact(string toolName) => new() {
        Name = toolName,
        Kind = EnvironmentFactKind.Tool,
        Present = false,
        InstallCommand = EnvironmentInstallCatalog.TryGetPlan(toolName, out var plan) ? plan.DisplayCommand : null,
    };

    private static string? ExtractVersion(string text) {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = s_versionRegex.Match(text);
        return match.Success ? match.Value : null;
    }

    private static FrozenDictionary<string, ToolSpec> BuildSpecs() {
        static IReadOnlyList<string> Args(params string[] values) => values;
        static ToolCandidate Simple(string file, params string[] args) => new(file, Args(args));
        var psArgs = Args("-NoProfile", "-Command", "$PSVersionTable.PSVersion.ToString()");
        var map = new Dictionary<string, ToolSpec>(StringComparer.Ordinal) {
            ["python"] = new([Simple("python", "--version"), Simple("python3", "--version")]),
            ["python3"] = new([Simple("python3", "--version"), Simple("python", "--version")]),
            ["powershell"] = new([
                new ToolCandidate("pwsh", psArgs, SkipArgumentValidation: true),
                new ToolCandidate("powershell", psArgs, SkipArgumentValidation: true),
            ]),
            ["node"] = new([Simple("node", "--version")]),
            ["git"] = new([Simple("git", "--version")]),
            ["dotnet"] = new([Simple("dotnet", "--version")]),
            ["go"] = new([Simple("go", "version")]),
            ["rustc"] = new([Simple("rustc", "--version")]),
            ["java"] = new([Simple("java", "-version")]),
            ["php"] = new([Simple("php", "--version")]),
            ["ruby"] = new([Simple("ruby", "--version")]),
        };
        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
