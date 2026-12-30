namespace Core.Prompts;

/// <summary>
/// 提示词装配规划器 — 把系统提示词段落当零件，按 <c>assembly_plans.yaml</c> 的显式清单重排（ADR 0257）。
/// <para>前缀缓存不变量：只有 <see cref="SystemPromptSection.CacheBreak"/> 为 false 的静态段参与重排；
/// 所有动态段保持原相对顺序并固定在动态后缀。默认 plan 不改变入参顺序，保证默认臂逐字节不变。</para>
/// </summary>
public static partial class PromptAssemblyPlanner {
    /// <summary>默认 plan（总开关关闭时使用，原样返回）。</summary>
    public const string DefaultPlanId = "default";

    /// <summary>验收优先 plan（工作流倒置臂）。</summary>
    public const string AcceptanceFirstPlanId = "acceptance_first";

    private const string ResourceName = "JoinCode.Prompts.AssemblyPlans.assembly_plans.yaml";

    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<string>>> PlansLazy = new(LoadPlans);

    /// <summary>
    /// 当前进程生效的 plan 标识；总开关关闭或顺序子开关关闭时为 <see cref="DefaultPlanId"/>。
    /// </summary>
    public static PlanId CurrentPlanId =>
        JccPromptWorkflowMode.Inverted && JccPromptWorkflowMode.InvertedOrder
            ? PlanId.From(AcceptanceFirstPlanId)
            : PlanId.From(DefaultPlanId);

    /// <summary>
    /// 按当前生效 plan 重排段落。
    /// </summary>
    /// <param name="sections">装配前的段落序列。</param>
    /// <returns>重排后的段落序列。</returns>
    public static IReadOnlyList<SystemPromptSection> Apply(IEnumerable<SystemPromptSection> sections) =>
        ApplyForPlan(sections, CurrentPlanId.Value);

    /// <summary>
    /// 计算段落实际顺序的短指纹（启动诊断与实验台账用）。
    /// </summary>
    /// <param name="sections">按最终顺序排列的段落。</param>
    /// <returns>12 位小写十六进制指纹。</returns>
    public static string ComputeOrderFingerprint(IEnumerable<SystemPromptSection> sections) {
        var joined = string.Join(">", sections.Select(s => s.Name));
        var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(joined));
        return Convert.ToHexString(hash)[..12].ToLowerInvariant();
    }

    internal static IReadOnlyList<SystemPromptSection> ApplyForPlan(
        IEnumerable<SystemPromptSection> sections, string planId) =>
        ApplyOrder(sections, planId, GetPlanOrder(planId));

    internal static IReadOnlyList<SystemPromptSection> ApplyOrder(
        IEnumerable<SystemPromptSection> sections, string planId, IReadOnlyList<string> order) {
        var materialized = sections as IReadOnlyList<SystemPromptSection> ?? sections.ToList();
        if (order.Count == 0) {
            return materialized;
        }

        var staticParts = new List<SystemPromptSection>();
        var dynamicParts = new List<SystemPromptSection>();
        foreach (var section in materialized) {
            if (section.CacheBreak) {
                dynamicParts.Add(section);
            } else {
                staticParts.Add(section);
            }
        }

        var staticByName = new Dictionary<string, SystemPromptSection>(StringComparer.Ordinal);
        foreach (var section in staticParts) {
            staticByName[section.Name] = section;
        }
        var dynamicNames = new HashSet<string>(dynamicParts.Select(s => s.Name), StringComparer.Ordinal);

        var planned = new List<SystemPromptSection>(materialized.Count);
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var partId in order) {
            if (dynamicNames.Contains(partId)) {
                throw new InvalidOperationException(
                    $"[PROMPT-PLAN] plan '{planId}' 不能排动态段 '{partId}'（CacheBreak=true，会破坏前缀缓存）。" +
                    "处置: 只把静态段写进 assembly_plans.yaml。");
            }
            if (staticByName.Remove(partId, out var section)) {
                planned.Add(section);
                emitted.Add(partId);
            } else if (!PromptSectionRegistration.AllSectionNames.Contains(partId, StringComparer.Ordinal)) {
                throw new InvalidOperationException(
                    $"[PROMPT-PLAN] plan '{planId}' 引用了未登记段落 '{partId}'。" +
                    "处置: 先在 resources/prompts/sections.yaml 登记或修正清单。");
            }
            // 已登记但当前模式组不存在的段落（如 agent/coordinator 段）跳过。
        }

        foreach (var section in staticParts) {
            if (!emitted.Contains(section.Name)) {
                planned.Add(section);
            }
        }
        planned.AddRange(dynamicParts);
        return planned;
    }

    internal static IReadOnlyList<string> GetPlanOrder(string planId) {
        if (!PlansLazy.Value.TryGetValue(planId, out var order)) {
            throw new InvalidOperationException(
                $"[PROMPT-PLAN] 未找到装配清单 '{planId}'（来源 {ResourceName}）。" +
                "处置: 在 assembly_plans.yaml 中登记该 plan。");
        }
        return order;
    }

    internal static IReadOnlyList<string> GetPlanIds() => PlansLazy.Value.Keys.ToList();

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> LoadPlans() {
        using var stream = typeof(PromptAssemblyPlanner).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[PROMPT-PLAN] 缺少内嵌装配清单资源 {ResourceName}。处置: 检查 Prompts.csproj 的 EmbeddedResource 配置。");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var root = SimpleYaml.ParseRoot(reader.ReadToEnd(), ResourceName);
        var plansMap = SimpleYaml.TryGetMapping(root, "plans", ResourceName)
            ?? throw new InvalidOperationException($"[PROMPT-PLAN] 装配清单缺少 plans 映射: {ResourceName}");
        var entries = SimpleYaml.GetScalarEntries(plansMap, "plans", ResourceName);
        var knownNames = new HashSet<string>(PromptSectionRegistration.AllSectionNames, StringComparer.Ordinal);
        var plans = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var pair in entries) {
            if (!plans.TryAdd(pair.Key, ParseOrder(pair.Key, pair.Value))) {
                throw new InvalidOperationException($"[PROMPT-PLAN] 装配清单重复定义 plan '{pair.Key}'");
            }
        }
        if (!plans.ContainsKey(DefaultPlanId)) {
            throw new InvalidOperationException($"[PROMPT-PLAN] 装配清单必须包含 default plan: {ResourceName}");
        }
        foreach (var pair in plans) {
            foreach (var partId in pair.Value) {
                if (!knownNames.Contains(partId)) {
                    throw new InvalidOperationException(
                        $"[PROMPT-PLAN] plan '{pair.Key}' 引用了未登记段落 '{partId}'");
                }
            }
        }
        return plans;
    }

    private static IReadOnlyList<string> ParseOrder(string planId, string raw) {
        if (string.IsNullOrWhiteSpace(raw)) {
            return [];
        }
        var names = raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names) {
            if (!seen.Add(name)) {
                throw new InvalidOperationException($"[PROMPT-PLAN] plan '{planId}' 重复列出段落 '{name}'");
            }
        }
        return names;
    }
}