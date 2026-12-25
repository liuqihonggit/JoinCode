namespace JoinCode.Abstractions.Models;

/// <summary>蜂群工具入参 — 蜜蜂节点（snake_case 线格式，与 BeeNodeSpec 对齐）。</summary>
public sealed class SwarmNodeInput {
    /// <summary>节点 ID（kebab-case，同群唯一）。</summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;
    /// <summary>节点目标。</summary>
    [JsonPropertyName("objective")]
    public string Objective { get; init; } = string.Empty;
    /// <summary>节点验证方式/验收标准。</summary>
    [JsonPropertyName("verification")]
    public string Verification { get; init; } = string.Empty;
    /// <summary>依赖的同群节点 ID。</summary>
    [JsonPropertyName("depends_on")]
    public List<string>? DependsOn { get; init; }
    /// <summary>可选执行器变体（code/search/explore/verification）。</summary>
    [JsonPropertyName("variant")]
    public string? Variant { get; init; }
    /// <summary>可选模型覆盖。</summary>
    [JsonPropertyName("model")]
    public string? Model { get; init; }
    /// <summary>可选节点级写边界收窄。</summary>
    [JsonPropertyName("allowed_paths")]
    public List<string>? AllowedPaths { get; init; }
    /// <summary>节点附加约束。</summary>
    [JsonPropertyName("constraints")]
    public List<string>? Constraints { get; init; }
}

/// <summary>蜂群工具入参 — 写边界对象（snake_case 线格式）。</summary>
public sealed class SwarmBoundariesInput {
    /// <summary>允许写入的路径/通配模式。</summary>
    [JsonPropertyName("allowed_paths")]
    public List<string>? AllowedPaths { get; init; }
    /// <summary>禁止写入的路径/通配模式。</summary>
    [JsonPropertyName("forbidden_paths")]
    public List<string>? ForbiddenPaths { get; init; }
    /// <summary>可选项目/工程标识。</summary>
    [JsonPropertyName("project")]
    public string? Project { get; init; }
    /// <summary>可选文档访问约束。</summary>
    [JsonPropertyName("docs")]
    public string? Docs { get; init; }
}

/// <summary>蜂群工具入参 — 原子任务规格（snake_case 线格式，与 AtomicTaskSpec 对齐）。</summary>
public sealed class SwarmSpecInput {
    /// <summary>批次号。</summary>
    [JsonPropertyName("batch")]
    public int Batch { get; init; }
    /// <summary>可独立验收的 scope 条目。</summary>
    [JsonPropertyName("scope_items")]
    public List<string>? ScopeItems { get; init; }
    /// <summary>写边界。</summary>
    [JsonPropertyName("boundaries")]
    public SwarmBoundariesInput? Boundaries { get; init; }
    /// <summary>可逐项判定的验收条目。</summary>
    [JsonPropertyName("acceptance_items")]
    public List<string>? AcceptanceItems { get; init; }
    /// <summary>显式不做项。</summary>
    [JsonPropertyName("out_of_scope")]
    public List<string>? OutOfScope { get; init; }
    /// <summary>全局约束。</summary>
    [JsonPropertyName("constraints")]
    public List<string>? Constraints { get; init; }
    /// <summary>依赖的前序蜂群/批次声明。</summary>
    [JsonPropertyName("depends_on")]
    public List<string>? DependsOn { get; init; }
    /// <summary>蜂群默认模型。</summary>
    [JsonPropertyName("model")]
    public string? Model { get; init; }
    /// <summary>蜂群默认变体，默认 code。</summary>
    [JsonPropertyName("variant")]
    public string? Variant { get; init; }
    /// <summary>主代理直接给出的节点表。</summary>
    [JsonPropertyName("nodes")]
    public List<SwarmNodeInput>? Nodes { get; init; }
}