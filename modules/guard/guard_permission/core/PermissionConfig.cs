
namespace Core.Configuration;

/// <summary>
/// 权限检查配置
/// </summary>
public class PermissionConfig {
    /// <summary>
    /// 是否启用 AI 灰区判定（规则分类后再调轻量 LLM；失败/超时自动回退规则结果）
    /// </summary>
    public bool LlmJudgeEnabled { get; set; } = true;

    /// <summary>
    /// AI 判定 shadow 模式 — 仍调用 AI 并落审计，但实际决策只采用规则分类结果；
    /// 用于上线前对比 false-allow/false-deny，不改变线上权限行为。
    /// </summary>
    public bool LlmJudgeShadow { get; set; }

    /// <summary>
    /// 单个代理任务允许触发 AI 判定的最大次数 — 预算耗尽后回落静态规则，防止灰区调用放大。
    /// 只统计真实模型调用，缓存命中不消耗预算；合法范围 1–100，非法值回落 10。
    /// </summary>
    public int LlmJudgeMaxCallsPerTask { get; set; } = 10;

    /// <summary>
    /// 单次 AI 判定客户端超时（毫秒）— 权限检查不能被判定模型无限阻塞。
    /// 合法范围 100–3000，非法值回落 2500。
    /// </summary>
    public int LlmJudgeTimeoutMs { get; set; } = 2500;

    /// <summary>
    /// 自动批准的工具列表
    /// </summary>
    public ImmutableHamT<string, ToolPermissionRule> AutoApprovedTools { get; set; } = ImmutableHamT<string, ToolPermissionRule>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 自动拒绝的工具列表
    /// </summary>
    public ImmutableHamT<string, ToolPermissionRule> AutoRejectedTools { get; set; } = ImmutableHamT<string, ToolPermissionRule>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 需要用户确认的工具列表 — 对齐 TS 版 ask 规则
    /// 支持 RuleContent 细粒度匹配（如 domain:example.com）
    /// </summary>
    public List<ToolPermissionRule> AskRules { get; set; } = new();

    /// <summary>
    /// 危险操作模式定义
    /// </summary>
    public List<OperationPattern> DangerousOperationPatterns { get; set; } = new();

    /// <summary>
    /// 写操作模式定义
    /// </summary>
    public List<OperationPattern> WriteOperationPatterns { get; set; } = new();

    /// <summary>
    /// 读操作模式定义
    /// </summary>
    public List<OperationPattern> ReadOperationPatterns { get; set; } = new();

    /// <summary>
    /// Shell操作模式定义
    /// </summary>
    public List<OperationPattern> ShellOperationPatterns { get; set; } = new();

    /// <summary>
    /// 敏感路径模式
    /// </summary>
    public List<SensitivePathPattern> SensitivePathPatterns { get; set; } = new();

    /// <summary>
    /// 危险命令模式
    /// </summary>
    public List<DangerousCommandPattern> DangerousCommandPatterns { get; set; } = new();

    /// <summary>
    /// 额外工作目录 — 对齐 TS additionalWorkingDirectories
    /// 在这些目录内的读取操作自动允许
    /// </summary>
    public List<string> AdditionalDirectories { get; set; } = new();

    /// <summary>
    /// 工具白名单/黑名单覆盖 — 增量合并到 AgentToolRestrictions 硬编码默认值
    /// 键为模式名（PermissionMode.ToValue()），值为允许/拒绝的工具列表
    /// </summary>
    public ImmutableHamT<string, ToolOverrideEntry> ToolOverrides { get; set; } = ImmutableHamT<string, ToolOverrideEntry>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 创建默认配置
    /// </summary>
    public static PermissionConfig CreateDefault() {
        return new PermissionConfig {
            AutoApprovedTools = new Dictionary<string, ToolPermissionRule>(StringComparer.OrdinalIgnoreCase) {
                [FileToolNameEnumConstants.FileRead] = new ToolPermissionRule { ToolName = FileToolNameEnumConstants.FileRead, Description = "Read file" },
                ["file_list"] = new ToolPermissionRule { ToolName = "file_list", Description = "List files" },
                [FileToolNameEnumConstants.DirectoryList] = new ToolPermissionRule { ToolName = FileToolNameEnumConstants.DirectoryList, Description = "List directory" },
                [SearchToolNameEnumConstants.Glob] = new ToolPermissionRule { ToolName = SearchToolNameEnumConstants.Glob, Description = "File pattern matching" },
                [SearchToolNameEnumConstants.Grep] = new ToolPermissionRule { ToolName = SearchToolNameEnumConstants.Grep, Description = "Text search" },
                // WebFetch 不在 AutoApprovedTools 中 — 对齐 TS 版: WebFetch 需要域名级权限检查
                // 预批准域名由 PreapprovedDomains 管理，用户可通过 /allowed-tools 添加域名白名单
                // WebSearch 只读操作，自动批准
                [WebToolNameEnumConstants.WebSearch] = new ToolPermissionRule { ToolName = WebToolNameEnumConstants.WebSearch, Description = "Web search" },
                [TaskToolNameEnumConstants.TaskList] = new ToolPermissionRule { ToolName = TaskToolNameEnumConstants.TaskList, Description = "List tasks" },
                [TaskToolNameEnumConstants.TaskGet] = new ToolPermissionRule { ToolName = TaskToolNameEnumConstants.TaskGet, Description = "Get task" },
                [SystemToolNameEnumConstants.TaskOutput] = new ToolPermissionRule { ToolName = SystemToolNameEnumConstants.TaskOutput, Description = "Get task output" },
                // 视觉只读测量工具 — 对齐 read/glob/grep 放行策略
                ["measure_length"] = new ToolPermissionRule { ToolName = "measure_length", Description = "Measure pixel distance" },
                ["measure_ratio"] = new ToolPermissionRule { ToolName = "measure_ratio", Description = "Measure aspect ratio" },
                ["measure_depth"] = new ToolPermissionRule { ToolName = "measure_depth", Description = "Measure depth" },
                ["quadtree_build"] = new ToolPermissionRule { ToolName = "quadtree_build", Description = "Build quadtree grid" },
                ["quadtree_zoom"] = new ToolPermissionRule { ToolName = "quadtree_zoom", Description = "Zoom quadtree cell" },
                ["quadtree_paint"] = new ToolPermissionRule { ToolName = "quadtree_paint", Description = "Paint quadtree cell" },
                ["quadtree_render"] = new ToolPermissionRule { ToolName = "quadtree_render", Description = "Render quadtree" },
                ["quadtree_neighbor"] = new ToolPermissionRule { ToolName = "quadtree_neighbor", Description = "Find quadtree neighbor" },
                ["screen_indicate"] = new ToolPermissionRule { ToolName = "screen_indicate", Description = "Indicate screen cell" }
            }.ToImmutableHamT().WithComparers(StringComparer.OrdinalIgnoreCase),
            DangerousOperationPatterns =
            [
                new OperationPattern { Pattern = OperationTypeEnumConstants.Delete, PatternType = PatternType.Contains, Description = "删除操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Bash, PatternType = PatternType.Contains, Description = "Bash命令" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Shell, PatternType = PatternType.Contains, Description = "Shell命令" }
            ],
            WriteOperationPatterns =
            [
                new OperationPattern { Pattern = OperationTypeEnumConstants.Write, PatternType = PatternType.Contains, Description = "写入操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Edit, PatternType = PatternType.Contains, Description = "编辑操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Create, PatternType = PatternType.Contains, Description = "创建操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Delete, PatternType = PatternType.Contains, Description = "删除操作" }
            ],
            ReadOperationPatterns =
            [
                new OperationPattern { Pattern = OperationTypeEnumConstants.Read, PatternType = PatternType.Contains, Description = "读取操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.List, PatternType = PatternType.Contains, Description = "列出操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Get, PatternType = PatternType.Contains, Description = "获取操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Search, PatternType = PatternType.Contains, Description = "搜索操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Glob, PatternType = PatternType.Contains, Description = "模式匹配" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Grep, PatternType = PatternType.Contains, Description = "文本搜索" }
            ],
            ShellOperationPatterns =
            [
                new OperationPattern { Pattern = OperationTypeEnumConstants.Bash, PatternType = PatternType.Contains, Description = "Bash命令" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Shell, PatternType = PatternType.Contains, Description = "Shell命令" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Execute, PatternType = PatternType.Contains, Description = "执行命令" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Run, PatternType = PatternType.Contains, Description = "运行命令" }
            ],
            SensitivePathPatterns =
            [
                new SensitivePathPattern { Path = "{Windows}", PathType = PathType.SpecialFolder, Description = "Windows目录" },
                new SensitivePathPattern { Path = "{System}", PathType = PathType.SpecialFolder, Description = "系统目录" },
                new SensitivePathPattern { Path = "{SystemX86}", PathType = PathType.SpecialFolder, Description = "系统目录(x86)" },
                new SensitivePathPattern { Path = ".git\\config", PathType = PathType.Contains, Description = "Git配置" },
                new SensitivePathPattern { Path = ".ssh\\", PathType = PathType.Contains, Description = "SSH目录" },
                new SensitivePathPattern { Path = "/etc/", PathType = PathType.Contains, Description = "系统配置目录" }
            ],
            // 委托 DangerousCommandCatalog.DangerousPatternEntries（唯一数据源）— P0-② 单数据源改造
            DangerousCommandPatterns = DangerousCommandCatalog.DangerousPatternEntries
                .Select(e => new DangerousCommandPattern { Pattern = e.Pattern, Description = e.Description })
                .ToList()
        };
    }
}

/// <summary>
/// 工具权限规则
/// 对齐 TS 版 PermissionRuleValue — 支持 ToolName 级和 RuleContent 级（如 domain:xxx.com）匹配
/// </summary>
public sealed record ToolPermissionRule {
    /// <summary>规则值（工具名）</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>规则描述</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// 工具名称（兼容旧配置，委托到 Value）
    /// </summary>
    public string ToolName { get => Value; init => Value = value; }

    /// <summary>
    /// 规则内容 — 用于细粒度匹配，格式为 "domain:hostname"
    /// 对齐 TS 版 ruleContent — web_fetch 工具使用 "domain:example.com" 格式
    /// 为空时仅匹配 ToolName
    /// </summary>
    public string? RuleContent { get; init; }

    /// <summary>
    /// 规则来源 — settings 热加载重建时只替换 Settings/Runtime 规则，保留 Unknown 基线规则（内置/CLI）。
    /// 不参与 settings.json 序列化（settings 只存规则字符串）。
    /// </summary>
    [JsonIgnore]
    public PermissionRuleOrigin Origin { get; init; } = PermissionRuleOrigin.Unknown;
}

/// <summary>
/// 工具权限规则来源 — 决定 settings.json 热加载时的保留/重建策略。
/// </summary>
public enum PermissionRuleOrigin {
    /// <summary>未知/基线来源（内置默认、CLI 参数、测试注入）— 热加载必须保留。</summary>
    Unknown = 0,

    /// <summary>settings.json 来源 — 热加载时整体重建，删除即撤回。</summary>
    Settings = 1,

    /// <summary>运行时永久批准 — settings.json 是唯一持久化源；热加载时先移除，再由 settings 重建。</summary>
    Runtime = 2,
}

/// <summary>
/// 操作模式定义
/// </summary>
public sealed record OperationPattern {
    /// <summary>规则值（模式）</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>规则描述</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// 匹配模式（兼容旧配置，委托到 Value）
    /// </summary>
    public string Pattern { get => Value; init => Value = value; }

    /// <summary>
    /// 匹配类型
    /// </summary>
    public PatternType PatternType { get; init; } = PatternType.Contains;
}

/// <summary>
/// 敏感路径模式
/// </summary>
public sealed record SensitivePathPattern {
    /// <summary>规则值（路径）</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>规则描述</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// 路径（兼容旧配置，委托到 Value）
    /// </summary>
    public string Path { get => Value; init => Value = value; }

    /// <summary>
    /// 路径匹配类型
    /// </summary>
    public PathType PathType { get; init; } = PathType.Contains;
}

/// <summary>
/// 危险命令模式
/// </summary>
public sealed record DangerousCommandPattern {
    /// <summary>规则值（命令模式）</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>规则描述</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// 匹配模式（兼容旧配置，委托到 Value）
    /// </summary>
    public string Pattern { get => Value; init => Value = value; }
}

/// <summary>
/// 模式匹配类型
/// </summary>
public enum PatternType {
    /// <summary>包含匹配 — 模式出现在目标中即匹配</summary>
    [EnumValue("contains")] Contains,
    /// <summary>前缀匹配 — 目标以模式开头</summary>
    [EnumValue("startsWith")] StartsWith,
    /// <summary>后缀匹配 — 目标以模式结尾</summary>
    [EnumValue("endsWith")] EndsWith,
    /// <summary>精确匹配 — 目标与模式完全相同</summary>
    [EnumValue("exact")] Exact,
    /// <summary>正则匹配 — 使用正则表达式</summary>
    [EnumValue("regex")] Regex
}

/// <summary>
/// 路径类型
/// </summary>
public enum PathType {
    /// <summary>包含匹配 — 路径包含模式串</summary>
    [EnumValue("contains")] Contains,
    /// <summary>前缀匹配 — 路径以模式开头</summary>
    [EnumValue("startsWith")] StartsWith,
    /// <summary>特殊文件夹 — 系统特殊文件夹路径</summary>
    [EnumValue("specialFolder")] SpecialFolder
}

#region Builders

/// <summary>
/// 权限配置构建器 - 支持链式配置
/// </summary>
public sealed class PermissionConfigBuilder {
    private readonly Dictionary<string, ToolPermissionRule> _autoApprovedTools = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ToolPermissionRule> _autoRejectedTools = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OperationPattern> _dangerousOperationPatterns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OperationPattern> _writeOperationPatterns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OperationPattern> _readOperationPatterns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OperationPattern> _shellOperationPatterns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SensitivePathPattern> _sensitivePathPatterns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DangerousCommandPattern> _dangerousCommandPatterns = new(StringComparer.OrdinalIgnoreCase);

    private PermissionConfigBuilder() {
    }

    /// <summary>
    /// 创建新的构建器
    /// </summary>
    public static PermissionConfigBuilder Create() => new();

    /// <summary>
    /// 从默认配置开始
    /// </summary>
    public static PermissionConfigBuilder CreateFromDefault() {
        var builder = new PermissionConfigBuilder();
        var defaultConfig = PermissionConfig.CreateDefault();

        foreach (var kvp in defaultConfig.AutoApprovedTools)
            builder._autoApprovedTools[kvp.Key] = kvp.Value;
        foreach (var p in defaultConfig.DangerousOperationPatterns)
            builder._dangerousOperationPatterns[p.Pattern] = p;
        foreach (var p in defaultConfig.WriteOperationPatterns)
            builder._writeOperationPatterns[p.Pattern] = p;
        foreach (var p in defaultConfig.ReadOperationPatterns)
            builder._readOperationPatterns[p.Pattern] = p;
        foreach (var p in defaultConfig.ShellOperationPatterns)
            builder._shellOperationPatterns[p.Pattern] = p;
        foreach (var p in defaultConfig.SensitivePathPatterns)
            builder._sensitivePathPatterns[p.Path] = p;
        foreach (var p in defaultConfig.DangerousCommandPatterns)
            builder._dangerousCommandPatterns[p.Pattern] = p;

        return builder;
    }

    /// <summary>
    /// 添加自动批准的工具
    /// </summary>
    public PermissionConfigBuilder AddAutoApprovedTool(string toolName, string description = "") {
        _autoApprovedTools[toolName] = new ToolPermissionRule { ToolName = toolName, Description = description };
        return this;
    }

    /// <summary>
    /// 添加自动拒绝的工具
    /// </summary>
    public PermissionConfigBuilder AddAutoRejectedTool(string toolName, string description = "") {
        _autoRejectedTools[toolName] = new ToolPermissionRule { ToolName = toolName, Description = description };
        return this;
    }

    /// <summary>
    /// 添加危险操作模式
    /// </summary>
    public PermissionConfigBuilder AddDangerousOperation(string pattern, PatternType patternType, string description = "") {
        _dangerousOperationPatterns[pattern] = new OperationPattern { Pattern = pattern, PatternType = patternType, Description = description };
        return this;
    }

    /// <summary>
    /// 添加写操作模式
    /// </summary>
    public PermissionConfigBuilder AddWriteOperation(string pattern, PatternType patternType, string description = "") {
        _writeOperationPatterns[pattern] = new OperationPattern { Pattern = pattern, PatternType = patternType, Description = description };
        return this;
    }

    /// <summary>
    /// 添加读操作模式
    /// </summary>
    public PermissionConfigBuilder AddReadOperation(string pattern, PatternType patternType, string description = "") {
        _readOperationPatterns[pattern] = new OperationPattern { Pattern = pattern, PatternType = patternType, Description = description };
        return this;
    }

    /// <summary>
    /// 添加 Shell 操作模式
    /// </summary>
    public PermissionConfigBuilder AddShellOperation(string pattern, PatternType patternType, string description = "") {
        _shellOperationPatterns[pattern] = new OperationPattern { Pattern = pattern, PatternType = patternType, Description = description };
        return this;
    }

    /// <summary>
    /// 添加敏感路径模式
    /// </summary>
    public PermissionConfigBuilder AddSensitivePath(string path, PathType pathType, string description = "") {
        _sensitivePathPatterns[path] = new SensitivePathPattern { Path = path, PathType = pathType, Description = description };
        return this;
    }

    /// <summary>
    /// 添加危险命令模式
    /// </summary>
    public PermissionConfigBuilder AddDangerousCommand(string pattern, string description = "") {
        _dangerousCommandPatterns[pattern] = new DangerousCommandPattern { Pattern = pattern, Description = description };
        return this;
    }

    /// <summary>
    /// 使用严格模式（增加更多危险模式）
    /// </summary>
    public PermissionConfigBuilder UseStrictMode() {
        _dangerousOperationPatterns["exec"] = new OperationPattern { Pattern = "exec", PatternType = PatternType.Contains, Description = "执行操作" };
        _dangerousOperationPatterns["eval"] = new OperationPattern { Pattern = "eval", PatternType = PatternType.Contains, Description = "求值操作" };
        _sensitivePathPatterns["password"] = new SensitivePathPattern { Path = "password", PathType = PathType.Contains, Description = "密码文件" };
        _sensitivePathPatterns["secret"] = new SensitivePathPattern { Path = "secret", PathType = PathType.Contains, Description = "密钥文件" };
        return this;
    }

    /// <summary>
    /// 使用宽松模式（减少一些限制）
    /// </summary>
    public PermissionConfigBuilder UsePermissiveMode() {
        _dangerousOperationPatterns.Remove(OperationTypeEnumConstants.Bash);
        _dangerousOperationPatterns.Remove(OperationTypeEnumConstants.Shell);
        _shellOperationPatterns.Clear();
        return this;
    }

    /// <summary>
    /// 清除所有自动批准的工具
    /// </summary>
    public PermissionConfigBuilder ClearAutoApprovedTools() {
        _autoApprovedTools.Clear();
        return this;
    }

    /// <summary>
    /// 清除所有危险命令模式
    /// </summary>
    public PermissionConfigBuilder ClearDangerousCommands() {
        _dangerousCommandPatterns.Clear();
        return this;
    }

    /// <summary>
    /// 构建权限配置
    /// </summary>
    public PermissionConfig Build() {
        return new PermissionConfig {
            AutoApprovedTools = _autoApprovedTools.ToImmutableHamT().WithComparers(StringComparer.OrdinalIgnoreCase),
            AutoRejectedTools = _autoRejectedTools.ToImmutableHamT().WithComparers(StringComparer.OrdinalIgnoreCase),
            DangerousOperationPatterns = [.. _dangerousOperationPatterns.Values],
            WriteOperationPatterns = [.. _writeOperationPatterns.Values],
            ReadOperationPatterns = [.. _readOperationPatterns.Values],
            ShellOperationPatterns = [.. _shellOperationPatterns.Values],
            SensitivePathPatterns = [.. _sensitivePathPatterns.Values],
            DangerousCommandPatterns = [.. _dangerousCommandPatterns.Values]
        };
    }
}

#endregion