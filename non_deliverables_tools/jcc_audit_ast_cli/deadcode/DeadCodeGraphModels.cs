namespace JccAuditCli;

/// <summary>方法事实（流式抽取紧凑结果）。</summary>
internal sealed class DeadCodeMethodFact {
    /// <summary>获取或设置稳定键。</summary>
    public string Id { get; set; } = string.Empty;
    /// <summary>获取或设置显示名。</summary>
    public string DisplayName { get; set; } = string.Empty;
    /// <summary>获取或设置方法种类。</summary>
    public string Kind { get; set; } = string.Empty;
    /// <summary>获取或设置项目名。</summary>
    public string Project { get; set; } = string.Empty;
    /// <summary>获取或设置文件路径。</summary>
    public string FilePath { get; set; } = string.Empty;
    /// <summary>获取或设置行号。</summary>
    public int Line { get; set; }
    /// <summary>获取或设置所属类型稳定键。</summary>
    public string ContainingTypeId { get; set; } = string.Empty;
    /// <summary>获取或设置所属类型显示名。</summary>
    public string ContainingTypeDisplay { get; set; } = string.Empty;
    /// <summary>获取或设置是否为报告候选。</summary>
    public bool IsCandidate { get; set; }
    /// <summary>获取或设置是否外部可见。</summary>
    public bool IsExternallyVisible { get; set; }
    /// <summary>获取或设置是否为接口/虚分派目标。</summary>
    public bool IsDispatchTarget { get; set; }
    /// <summary>获取或设置是否为静态构造函数。</summary>
    public bool IsStaticConstructor { get; set; }
    /// <summary>获取或设置是否含用户特性。</summary>
    public bool HasUserAttributes { get; set; }
    /// <summary>获取或设置是否为入口方法。</summary>
    public bool IsEntryPoint { get; set; }
}

/// <summary>调用/引用边事实。</summary>
/// <param name="SourceId">源方法键。</param>
/// <param name="TargetId">目标方法键。</param>
internal sealed record DeadCodeEdgeFact(string SourceId, string TargetId);

/// <summary>虚/接口分派事实。</summary>
/// <param name="SlotId">槽位方法键（接口/基类虚方法）。</param>
/// <param name="ImplId">实现/重写方法键。</param>
/// <param name="DeclaringTypeId">实现方法所属类型键。</param>
internal sealed record DeadCodeDispatchFact(string SlotId, string ImplId, string DeclaringTypeId);

/// <summary>根事实。</summary>
/// <param name="MethodId">根方法键。</param>
/// <param name="Kind">根类型（entry/contract/assembly/attribute/...）。</param>
/// <param name="Detail">根细节（项目/类型/入口名）。</param>
internal sealed record DeadCodeRootFact(string MethodId, string Kind, string Detail);

/// <summary>单项目抽取结果。</summary>
internal sealed class DeadCodeProjectFacts {
    /// <summary>获取或设置项目名。</summary>
    public string ProjectName { get; set; } = string.Empty;
    /// <summary>获取或设置项目路径。</summary>
    public string ProjectPath { get; set; } = string.Empty;
    /// <summary>获取或设置是否测试项目。</summary>
    public bool IsTestProject { get; set; }
    /// <summary>获取或设置是否契约项目。</summary>
    public bool IsContractProject { get; set; }
    /// <summary>获取方法列表。</summary>
    public List<DeadCodeMethodFact> Methods { get; } = [];
    /// <summary>获取边列表。</summary>
    public List<DeadCodeEdgeFact> Edges { get; } = [];
    /// <summary>获取分派列表。</summary>
    public List<DeadCodeDispatchFact> Dispatches { get; } = [];
    /// <summary>获取实例化类型集合。</summary>
    public HashSet<string> InstantiatedTypes { get; } = new(StringComparer.Ordinal);
    /// <summary>获取根列表。</summary>
    public List<DeadCodeRootFact> Roots { get; } = [];
}

/// <summary>全局图节点。</summary>
internal sealed class DeadCodeNode {
    /// <summary>获取或设置稳定键。</summary>
    public string Id { get; set; } = string.Empty;
    /// <summary>获取或设置显示名。</summary>
    public string DisplayName { get; set; } = string.Empty;
    /// <summary>获取或设置方法种类。</summary>
    public string Kind { get; set; } = string.Empty;
    /// <summary>获取或设置项目名。</summary>
    public string Project { get; set; } = string.Empty;
    /// <summary>获取或设置文件路径。</summary>
    public string FilePath { get; set; } = string.Empty;
    /// <summary>获取或设置行号。</summary>
    public int Line { get; set; }
    /// <summary>获取或设置所属类型稳定键。</summary>
    public string ContainingTypeId { get; set; } = string.Empty;
    /// <summary>获取或设置所属类型显示名。</summary>
    public string ContainingTypeDisplay { get; set; } = string.Empty;
    /// <summary>获取或设置是否为报告候选。</summary>
    public bool IsCandidate { get; set; }
    /// <summary>获取或设置是否为分派目标。</summary>
    public bool IsDispatchTarget { get; set; }
    /// <summary>获取或设置是否为外部占位节点。</summary>
    public bool IsExternal { get; set; }
}

/// <summary>分派目标（节点索引 + 所属类型键）。</summary>
/// <param name="ImplNodeId">实现节点索引。</param>
/// <param name="DeclaringTypeId">所属类型键。</param>
internal sealed record DeadCodeDispatchTarget(int ImplNodeId, string DeclaringTypeId);

/// <summary>根信息（类型 + 细节）。</summary>
/// <param name="Kind">根类型。</param>
/// <param name="Detail">根细节。</param>
internal sealed record DeadCodeRootInfo(string Kind, string Detail);

/// <summary>全局图。</summary>
internal sealed class DeadCodeGlobalGraph {
    /// <summary>获取节点列表（按稳定键排序）。</summary>
    public List<DeadCodeNode> Nodes { get; } = [];
    /// <summary>获取键到节点索引映射。</summary>
    public Dictionary<string, int> IndexById { get; } = new(StringComparer.Ordinal);
    /// <summary>获取 CSR 边偏移（长度 N+1）。</summary>
    public int[] EdgeOffsets { get; set; } = [];
    /// <summary>获取 CSR 边目标（按源分组升序去重）。</summary>
    public int[] EdgeTargets { get; set; } = [];
    /// <summary>获取或设置是否启用 SIMD 位图内核。</summary>
    public bool UseSimd { get; set; } = true;
    /// <summary>获取槽位到分派目标映射。</summary>
    public Dictionary<int, List<DeadCodeDispatchTarget>> DispatchBySlot { get; } = [];
    /// <summary>获取实例化类型集合。</summary>
    public HashSet<string> InstantiatedTypes { get; } = new(StringComparer.Ordinal);
    /// <summary>获取主根映射。</summary>
    public Dictionary<int, DeadCodeRootInfo> MainRoots { get; } = [];
    /// <summary>获取测试根映射。</summary>
    public Dictionary<int, DeadCodeRootInfo> TestRoots { get; } = [];
}

/// <summary>可达性计算结果。</summary>
internal sealed class DeadCodeReachabilityResult {
    /// <summary>获取或设置主根可达位图。</summary>
    public DeadCodeBitset MainReachable { get; set; } = new(0);
    /// <summary>获取或设置测试根可达位图。</summary>
    public DeadCodeBitset TestReachable { get; set; } = new(0);
    /// <summary>获取或设置主根 BFS 父指针（-2 未访问，-1 根）。</summary>
    public int[] MainParent { get; set; } = [];
    /// <summary>获取或设置测试根 BFS 父指针（-2 未访问，-1 根）。</summary>
    public int[] TestParent { get; set; } = [];
    /// <summary>获取或设置是否启用 SIMD。</summary>
    public bool UseSimd { get; set; } = true;
}

/// <summary>单次审计结果（含 explain 所需上下文）。</summary>
internal sealed class DeadCodeAuditResult {
    /// <summary>获取或设置报告。</summary>
    public DeadCodeReport Report { get; set; } = new();
    /// <summary>获取或设置全局图。</summary>
    public DeadCodeGlobalGraph Graph { get; set; } = new();
    /// <summary>获取或设置可达性结果。</summary>
    public DeadCodeReachabilityResult Reachability { get; set; } = new();
}

/// <summary>explain 输出 DTO。</summary>
public sealed record DeadCodeExplainResult {
    /// <summary>获取或设置符号键。</summary>
    public string Symbol { get; set; } = string.Empty;
    /// <summary>获取或设置显示名。</summary>
    public string DisplayName { get; set; } = string.Empty;
    /// <summary>获取或设置判定结果。</summary>
    public string Verdict { get; set; } = string.Empty;
    /// <summary>获取或设置原因。</summary>
    public string Reason { get; set; } = string.Empty;
    /// <summary>获取或设置保护根符号键。</summary>
    public string? Root { get; set; }
    /// <summary>获取或设置根到符号的路径。</summary>
    public string[]? Path { get; set; }
}