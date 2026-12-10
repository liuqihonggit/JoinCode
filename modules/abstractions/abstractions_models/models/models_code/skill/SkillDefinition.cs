namespace JoinCode.Abstractions.Models.Skill;

/// <summary>
/// 技能定义
/// </summary>
public sealed record SkillDefinition {
    /// <summary>获取技能名称。</summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>获取技能描述。</summary>
    [JsonPropertyName("description")]
    public required string Description { get; init; }

    /// <summary>获取技能版本。</summary>
    [JsonPropertyName("version")]
    public string Version { get; init; } = "1.0";

    /// <summary>获取技能参数字典。</summary>
    [JsonPropertyName("parameters")]
    public Dictionary<string, SkillParameter> Parameters { get; init; } = new();

    /// <summary>获取技能执行步骤列表。</summary>
    [JsonPropertyName("steps")]
    public required List<SkillStep> Steps { get; init; }

    /// <summary>获取是否需要用户确认。</summary>
    [JsonPropertyName("requires_confirmation")]
    public bool RequiresConfirmation { get; init; } = false;

    /// <summary>获取技能超时时间(秒)。</summary>
    [JsonPropertyName("timeout_seconds")]
    public int TimeoutSeconds { get; init; } = 300;

    /// <summary>获取技能作者。</summary>
    [JsonPropertyName("author")]
    public string? Author { get; init; }

    /// <summary>获取技能标签列表。</summary>
    [JsonPropertyName("tags")]
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

    /// <summary>获取技能所需权限列表。</summary>
    [JsonPropertyName("permissions")]
    public IReadOnlyList<string> Permissions { get; init; } = Array.Empty<string>();

    /// <summary>获取技能依赖列表。</summary>
    [JsonPropertyName("dependencies")]
    public IReadOnlyList<string> Dependencies { get; init; } = Array.Empty<string>();

    /// <summary>获取技能命名空间。</summary>
    [JsonPropertyName("namespace")]
    public string? Namespace { get; init; }

    /// <summary>获取内容模板。</summary>
    [JsonPropertyName("content_template")]
    public string? ContentTemplate { get; init; }

    /// <summary>获取扩展数据字典。</summary>
    [JsonPropertyName("extra")]
    public Dictionary<string, JsonElement> Extra { get; init; } = new();

    /// <summary>
    /// 技能允许的工具列表 — 对齐 TS PromptCommand.allowedTools
    /// 技能执行期间这些工具会被自动授权
    /// </summary>
    [JsonPropertyName("allowed_tools")]
    public IReadOnlyList<string> AllowedTools { get; init; } = Array.Empty<string>();

    /// <summary>
    /// 模型覆盖 — 对齐 TS PromptCommand.model
    /// 技能执行期间切换到指定模型
    /// </summary>
    [JsonPropertyName("model")]
    public string? Model { get; init; }

    /// <summary>
    /// 推理努力级别 — 对齐 TS PromptCommand.effort
    /// 技能执行期间设置推理努力级别
    /// </summary>
    [JsonPropertyName("effort")]
    public string? Effort { get; init; }

    /// <summary>
    /// 执行模式 — 对齐 TS PromptCommand.context
    /// inline: 在当前会话内执行（支持 contextModifier）
    /// fork: 在子智能体中执行
    /// </summary>
    [JsonPropertyName("context")]
    public SkillExecutionMode Context { get; init; } = SkillExecutionMode.Inline;

    /// <summary>
    /// 禁止模型自动调用 — 对齐 TS PromptCommand.disableModelInvocation
    /// 标记为 true 时，模型不能通过 SkillTool 自动调用此技能
    /// 仅允许用户通过斜杠命令手动触发
    /// </summary>
    [JsonPropertyName("disable_model_invocation")]
    public bool DisableModelInvocation { get; init; } = false;

    /// <summary>
    /// 子智能体类型 — 对齐 TS PromptCommand.agent
    /// fork 模式下指定使用哪个 agent 类型执行（如 general-purpose, Explore, Plan）
    /// 为 null 时使用默认 agent 类型
    /// </summary>
    [JsonPropertyName("agent")]
    public string? Agent { get; init; }

    /// <summary>
    /// 隔离模式 — 对齐 TS AgentTool isolation 参数
    /// fork 模式下指定子智能体的文件系统隔离方式
    /// worktree: 在独立 git 工作树中执行，避免与主仓库冲突
    /// none: 不隔离（默认）
    /// </summary>
    [JsonPropertyName("isolation")]
    public AgentIsolationMode Isolation { get; init; } = AgentIsolationMode.None;

    /// <summary>获取技能源文件路径。</summary>
    [JsonIgnore]
    public string? SourcePath { get; init; }

    /// <summary>获取技能源格式。</summary>
    [JsonIgnore]
    public SkillSourceFormat SourceFormat { get; init; } = SkillSourceFormat.Json;

    /// <summary>获取最后修改时间。</summary>
    [JsonIgnore]
    public DateTime LastModified { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// 构建步骤 Id 索引，供 while 循环 O(1) 查找，避免每次 FirstOrDefault 线性扫描
    /// </summary>
    public Dictionary<string, SkillStep> BuildStepIndex() {
        var dict = new Dictionary<string, SkillStep>(Steps.Count, StringComparer.Ordinal);
        foreach (var s in Steps) {
            if (!dict.ContainsKey(s.Id)) {
                dict[s.Id] = s;
            }
        }
        return dict;
    }
}
