namespace Core.Security.Services;

/// <summary>
/// 删除主管审核规范 — 从内嵌 <c>resources/guard/deletion_supervisor.yml</c> 读取（ADR 0214）。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class DeletionSupervisorData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.deletion_supervisor.yml";

    private static readonly Lazy<DeletionSupervisorData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private DeletionSupervisorData(
        string systemPrompt,
        string[] reviewChecklist,
        string buildArtifactPolicy,
        string shellPolicy,
        int maxRecent,
        int maxNotesChars) {
        SystemPrompt = systemPrompt;
        ReviewChecklist = reviewChecklist;
        BuildArtifactPolicy = buildArtifactPolicy;
        ShellPolicy = shellPolicy;
        MaxRecent = maxRecent;
        MaxNotesChars = maxNotesChars;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static DeletionSupervisorData Default => SharedLazy.Value;

    /// <summary>系统提示词。</summary>
    internal string SystemPrompt { get; }

    /// <summary>审核清单（保持 yml 声明顺序）。</summary>
    internal string[] ReviewChecklist { get; }

    /// <summary>编译产物策略。</summary>
    internal string BuildArtifactPolicy { get; }

    /// <summary>Shell 策略。</summary>
    internal string ShellPolicy { get; }

    /// <summary>记忆读取条数上限。</summary>
    internal int MaxRecent { get; }

    /// <summary>项目备注字符上限。</summary>
    internal int MaxNotesChars { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static DeletionSupervisorData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);

        var systemPrompt = SimpleYaml.RequireScalar(root, "system_prompt", source);
        var checklist = SimpleYaml.GetScalarList(root, "review_checklist", source);
        if (checklist.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'review_checklist'（不允许为空）");
        }

        var buildArtifactPolicy = SimpleYaml.RequireScalar(root, "build_artifact_policy", source);
        var shellPolicy = SimpleYaml.RequireScalar(root, "shell_policy", source);
        var maxRecent = SimpleYaml.TryGetInt(root, "memory_limits_max_recent", source) ?? 20;
        var maxNotesChars = SimpleYaml.TryGetInt(root, "memory_limits_max_notes_chars", source) ?? 6000;

        return new DeletionSupervisorData(
            systemPrompt, [.. checklist], buildArtifactPolicy, shellPolicy,
            Math.Max(1, maxRecent), Math.Max(512, maxNotesChars));
    }

    private static DeletionSupervisorData Load() {
        var assembly = typeof(DeletionSupervisorData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}