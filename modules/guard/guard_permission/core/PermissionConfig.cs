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
    /// 自动批准的工具规则 — 键为工具名，值为该工具的多条内容规则（TASK162）。
    /// 同一工具可同时存在 "Bash(npm run:*)" 与 "Bash(npm test:*)"，不再互相覆盖。
    /// </summary>
    public ImmutableHamT<string, ToolPermissionRuleGroup> AutoApprovedTools { get; set; } = ImmutableHamT<string, ToolPermissionRuleGroup>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 自动拒绝的工具规则 — 键为工具名，值为该工具的多条内容规则（TASK162）。
    /// </summary>
    public ImmutableHamT<string, ToolPermissionRuleGroup> AutoRejectedTools { get; set; } = ImmutableHamT<string, ToolPermissionRuleGroup>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);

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
            AutoApprovedTools = BuildDefaultAutoApprovedTools(),
            DangerousOperationPatterns = BuildDefaultDangerousOperationPatterns(),
            WriteOperationPatterns = BuildDefaultWriteOperationPatterns(),
            ReadOperationPatterns = BuildDefaultReadOperationPatterns(),
            ShellOperationPatterns = BuildDefaultShellOperationPatterns(),
            SensitivePathPatterns = BuildDefaultSensitivePathPatterns(),
            // 委托 DangerousCommandCatalog.DangerousPatternEntries（唯一数据源）— P0-② 单数据源改造
            DangerousCommandPatterns = DangerousCommandCatalog.DangerousPatternEntries
                .Select(e => new DangerousCommandPattern { Pattern = e.Pattern, Description = e.Description })
                .ToList()
        };
    }

    private static ImmutableHamT<string, ToolPermissionRuleGroup> BuildDefaultAutoApprovedTools() {
        return new ToolPermissionRule[] {
                new() { ToolName = FileToolNameEnumConstants.FileRead, Description = "Read file" },
                new() { ToolName = "file_list", Description = "List files" },
                new() { ToolName = FileToolNameEnumConstants.DirectoryList, Description = "List directory" },
                new() { ToolName = SearchToolNameEnumConstants.Glob, Description = "File pattern matching" },
                new() { ToolName = SearchToolNameEnumConstants.Grep, Description = "Text search" },
                // WebFetch 不在 AutoApprovedTools 中 — 对齐 TS 版: WebFetch 需要域名级权限检查
                // 预批准域名由 PreapprovedDomains 管理，用户可通过 /allowed-tools 添加域名白名单
                // WebSearch 只读操作，自动批准
                new() { ToolName = WebToolNameEnumConstants.WebSearch, Description = "Web search" },
                new() { ToolName = TaskToolNameEnumConstants.TaskList, Description = "List tasks" },
                new() { ToolName = TaskToolNameEnumConstants.TaskGet, Description = "Get task" },
                new() { ToolName = SystemToolNameEnumConstants.TaskOutput, Description = "Get task output" },
                // 视觉只读测量工具 — 对齐 read/glob/grep 放行策略
                new() { ToolName = "measure_length", Description = "Measure pixel distance" },
                new() { ToolName = "measure_ratio", Description = "Measure aspect ratio" },
                new() { ToolName = "measure_depth", Description = "Measure depth" },
                new() { ToolName = "quadtree_build", Description = "Build quadtree grid" },
                new() { ToolName = "quadtree_zoom", Description = "Zoom quadtree cell" },
                new() { ToolName = "quadtree_paint", Description = "Paint quadtree cell" },
                new() { ToolName = "quadtree_render", Description = "Render quadtree" },
                new() { ToolName = "quadtree_neighbor", Description = "Find quadtree neighbor" },
                new() { ToolName = "screen_indicate", Description = "Indicate screen cell" }
        }.ToToolRuleMap();
    }

    private static List<OperationPattern> BuildDefaultDangerousOperationPatterns() {
        return
            [
                new OperationPattern { Pattern = OperationTypeEnumConstants.Delete, PatternType = PatternType.Contains, Description = "删除操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Bash, PatternType = PatternType.Contains, Description = "Bash命令" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Shell, PatternType = PatternType.Contains, Description = "Shell命令" }
            ];
    }

    private static List<OperationPattern> BuildDefaultWriteOperationPatterns() {
        return
            [
                new OperationPattern { Pattern = OperationTypeEnumConstants.Write, PatternType = PatternType.Contains, Description = "写入操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Edit, PatternType = PatternType.Contains, Description = "编辑操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Create, PatternType = PatternType.Contains, Description = "创建操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Delete, PatternType = PatternType.Contains, Description = "删除操作" }
            ];
    }

    private static List<OperationPattern> BuildDefaultReadOperationPatterns() {
        return
            [
                new OperationPattern { Pattern = OperationTypeEnumConstants.Read, PatternType = PatternType.Contains, Description = "读取操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.List, PatternType = PatternType.Contains, Description = "列出操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Get, PatternType = PatternType.Contains, Description = "获取操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Search, PatternType = PatternType.Contains, Description = "搜索操作" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Glob, PatternType = PatternType.Contains, Description = "模式匹配" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Grep, PatternType = PatternType.Contains, Description = "文本搜索" }
            ];
    }

    private static List<OperationPattern> BuildDefaultShellOperationPatterns() {
        return
            [
                new OperationPattern { Pattern = OperationTypeEnumConstants.Bash, PatternType = PatternType.Contains, Description = "Bash命令" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Shell, PatternType = PatternType.Contains, Description = "Shell命令" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Execute, PatternType = PatternType.Contains, Description = "执行命令" },
                new OperationPattern { Pattern = OperationTypeEnumConstants.Run, PatternType = PatternType.Contains, Description = "运行命令" }
            ];
    }

    private static List<SensitivePathPattern> BuildDefaultSensitivePathPatterns() {
        return
            [
                new SensitivePathPattern { Path = "{Windows}", PathType = PathType.SpecialFolder, Description = "Windows目录" },
                new SensitivePathPattern { Path = "{System}", PathType = PathType.SpecialFolder, Description = "系统目录" },
                new SensitivePathPattern { Path = "{SystemX86}", PathType = PathType.SpecialFolder, Description = "系统目录(x86)" },
                new SensitivePathPattern { Path = ".git\\config", PathType = PathType.Contains, Description = "Git配置" },
                new SensitivePathPattern { Path = ".ssh\\", PathType = PathType.Contains, Description = "SSH目录" },
                new SensitivePathPattern { Path = "/etc/", PathType = PathType.Contains, Description = "系统配置目录" }
            ];
    }
}
