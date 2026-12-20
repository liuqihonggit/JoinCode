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
}

/// <summary>第 0 轮环境捕获结果（DSG074）— 预检事实 + Git 跨分支冲突。</summary>
public sealed record EnvironmentRoundZeroResult {
    /// <summary>工具/指令文件预检事实。</summary>
    public IReadOnlyList<EnvironmentFact> Facts { get; init; } = [];

    /// <summary>Git 跨分支/worktree 冲突。</summary>
    public IReadOnlyList<EnvironmentConflict> Conflicts { get; init; } = [];
}

/// <summary>把第 0 轮环境预检结果渲染为引导 AI 首次提示词的紧凑卡片（DSG074）。</summary>
public static class EnvironmentRoundZeroFormatter {
    private const string CloseTag = "</environment_round_zero>";

    /// <summary>渲染环境预检卡；无事实返回空串；超长时保留尾部闭合标签。</summary>
    public static string Format(IReadOnlyList<EnvironmentFact> facts, int maxChars = 560) {
        if (facts is null || facts.Count == 0) return string.Empty;
        var parts = new List<string>(facts.Count);
        var presentFiles = new List<string>();
        var presentTools = new List<string>();
        var missingTools = new List<string>();
        foreach (var fact in facts) {
            if (fact.Kind == EnvironmentFactKind.Tool) {
                var value = fact.Present ? (string.IsNullOrWhiteSpace(fact.Version) ? "可用" : fact.Version) : "未安装";
                var detail = fact.Present
                    && !string.IsNullOrWhiteSpace(fact.Detail)
                    && !string.Equals(fact.Detail, fact.Name, StringComparison.OrdinalIgnoreCase)
                    ? $"({fact.Detail})"
                    : string.Empty;
                parts.Add($"{fact.Name}={value}{detail}");
                if (fact.Present) presentTools.Add(fact.Name);
                else missingTools.Add(fact.Name);
            } else {
                parts.Add($"{fact.Name}={(fact.Present ? "有" : "无")}");
                if (fact.Present) presentFiles.Add(fact.Name);
            }
        }
        var advice = new List<string>();
        if (presentFiles.Count > 0) advice.Add($"先读并遵循 {string.Join("/", presentFiles)}");
        if (missingTools.Count > 0) advice.Add($"未安装: {string.Join("/", missingTools)}（避免直接调用）");
        if (advice.Count == 0 && presentTools.Count > 0) advice.Add($"已检测到可用工具 {string.Join("/", presentTools)}");
        if (advice.Count == 0) advice.Add("先确认可用工具再执行命令");
        var body = $"{string.Join("; ", parts)}｜建议: {string.Join("；", advice)}";
        var xml = $"<environment_round_zero ignorable=\"true\">{Escape(body)}{CloseTag}";
        return TruncateXml(xml, maxChars);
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
/// 第 0 轮环境预检探测器（DSG074）— 探测配置声明的工具版本（python / powershell / node 等）与项目指令文件（AGENTS.md / CLAUDE.md 等）。
/// <para>工具版本通过 <see cref="IProcessService"/> 探测并按进程缓存（TTL 由 RuntimeEvents.RoundZeroProbeCacheTtlMs 控制）；
/// 文件存在性每次按工作目录实时检查。任何探测失败降级为 Present=false/缺失，不影响主流程。</para>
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
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, IReadOnlyList<EnvironmentFact> Facts)> _toolCache =
        new(StringComparer.Ordinal);

    /// <summary>按文件系统、进程服务与可选时钟创建探测器（测试可注入替身）。</summary>
    public EnvironmentRoundZeroProbe(IFileSystem fileSystem, IProcessService processService, Func<DateTimeOffset>? clock = null) {
        _fs = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _processService = processService ?? throw new ArgumentNullException(nameof(processService));
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>默认实例（真实文件系统与进程服务）。</summary>
    public static EnvironmentRoundZeroProbe Default => s_default.Value;

    /// <summary>支持探测的工具名列表（YAML round_zero.tools 校验用）。</summary>
    public static IReadOnlyList<string> SupportedTools { get; } = s_specs.Keys.ToArray();

    /// <summary>工具名是否受支持。</summary>
    public static bool IsSupportedTool(string name) => !string.IsNullOrWhiteSpace(name) && s_specs.ContainsKey(name);

    /// <summary>按配置探测指定工作目录的工具版本与项目指令文件。</summary>
    public async Task<IReadOnlyList<EnvironmentFact>> ProbeAsync(
        string? workingDirectory, RuntimeRoundZeroConfig config, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(config);
        var facts = new List<EnvironmentFact>();
        if (config.Tools.Count > 0)
            facts.AddRange(await GetToolFactsAsync(config, cancellationToken).ConfigureAwait(false));
        if (config.InstructionFiles.Count > 0) {
            var cwd = string.IsNullOrWhiteSpace(workingDirectory) ? _fs.GetCurrentDirectory() : workingDirectory;
            foreach (var file in config.InstructionFiles) {
                var fullPath = Path.Combine(cwd, file);
                var present = false;
                try {
                    present = _fs.FileExists(fullPath);
                } catch (Exception ex) {
                    Diag.WriteLine($"[ROUND0-PROBE] file check failed {file}: {ex.GetType().Name}: {ex.Message}");
                }
                facts.Add(new EnvironmentFact {
                    Name = file,
                    Kind = EnvironmentFactKind.InstructionFile,
                    Present = present,
                    Detail = present ? fullPath : null,
                });
            }
        }
        return facts;
    }

    private async Task<IReadOnlyList<EnvironmentFact>> GetToolFactsAsync(RuntimeRoundZeroConfig config, CancellationToken cancellationToken) {
        var key = $"{string.Join(",", config.Tools)}|{config.ToolTimeoutMs}";
        var now = _clock();
        var ttl = RuntimeEventSettings.RoundZeroProbeCacheTtl;
        if (_toolCache.TryGetValue(key, out var cached) && now - cached.At < ttl)
            return cached.Facts;
        var tasks = new Task<EnvironmentFact>[config.Tools.Count];
        for (var i = 0; i < config.Tools.Count; i++)
            tasks[i] = ProbeToolAsync(config.Tools[i], config.ToolTimeoutMs, cancellationToken);
        var facts = await Task.WhenAll(tasks).ConfigureAwait(false);
        _toolCache[key] = (now, facts);
        PruneToolCache(now, ttl);
        return facts;
    }

    private void PruneToolCache(DateTimeOffset now, TimeSpan ttl) {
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
        if (!s_specs.TryGetValue(toolName, out var spec))
            return new EnvironmentFact { Name = toolName, Kind = EnvironmentFactKind.Tool, Present = false };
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
                if (!result.Success) continue;
                var version = ExtractVersion(result.StandardOutput) ?? ExtractVersion(result.StandardError);
                if (version is null) continue;
                return new EnvironmentFact {
                    Name = toolName,
                    Kind = EnvironmentFactKind.Tool,
                    Present = true,
                    Version = version,
                    Detail = candidate.FileName,
                };
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                throw;
            } catch (Exception ex) {
                Diag.WriteLine($"[ROUND0-PROBE] {toolName} via {candidate.FileName} failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
        return new EnvironmentFact { Name = toolName, Kind = EnvironmentFactKind.Tool, Present = false };
    }

    private static string? ExtractVersion(string text) {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = s_versionRegex.Match(text);
        return match.Success ? match.Value : null;
    }

    private static FrozenDictionary<string, ToolSpec> BuildSpecs() {
        static IReadOnlyList<string> Args(params string[] values) => values;
        static ToolCandidate Simple(string file, params string[] args) => new(file, Args(args));
        var map = new Dictionary<string, ToolSpec>(StringComparer.Ordinal) {
            ["python"] = new([Simple("python", "--version"), Simple("python3", "--version")]),
            ["python3"] = new([Simple("python3", "--version"), Simple("python", "--version")]),
            ["powershell"] = new([
                new ToolCandidate("pwsh", Args("-NoProfile", "-Command", "$PSVersionTable.PSVersion.ToString()"), SkipArgumentValidation: true),
                new ToolCandidate("powershell", Args("-NoProfile", "-Command", "$PSVersionTable.PSVersion.ToString()"), SkipArgumentValidation: true),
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
