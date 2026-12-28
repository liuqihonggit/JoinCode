namespace JoinCode.Abstractions.Utils;

/// <summary>单个审核金鱼的节点提示模板 — id / 维度 objective 要点 / verification 验收标准。</summary>
/// <param name="Id">节点 id。</param>
/// <param name="Objective">该金鱼审什么（objective 要点）。</param>
/// <param name="Verification">节点验收标准。</param>
public sealed record ReviewFishTemplate(string Id, string Objective, string Verification);

/// <summary>
/// 审核鱼群规格 — 鱼群规模（1 条 / 3 条金鱼）到 swarm 节点集合的唯一映射与提交校验。
/// <para>
/// 底层复用现有 SwarmFormation（工具名仍是 swarm_spawn / swarm_batch / swarm_control）；
/// 「鱼群 = 1 个 review swarm，金鱼 = 1 个 variant=verification 的只读节点」，不新增 fish_* 工具。
/// </para>
/// </summary>
public static class ReviewSchoolSpec {
    /// <summary>单条金鱼档的节点 id。</summary>
    public const string OneFishNodeId = "goldfish";

    /// <summary>共同只读约束（写入任务的 constraints 字段）。</summary>
    public static readonly IReadOnlyList<string> ReadOnlyConstraints = [
        "只读：禁止改文件、禁止编译/测试、禁止派发子代理",
        "只报问题，不给修复代码",
        "第一轮后才出现的旧代码问题标 pre_existing 单列",
        "不回传对话历史，只依据审查包",
    ];

    /// <summary>
    /// 当前标准与档位要求的节点 id 集合。
    /// </summary>
    /// <param name="standard">审核标准。</param>
    /// <param name="mode">鱼群规模。</param>
    /// <returns>必需节点 id 列表。</returns>
    public static IReadOnlyList<string> RequiredNodeIds(ReviewStandard standard, ReviewerMode mode) {
        if (mode == ReviewerMode.OneFish)
            return [OneFishNodeId];
        return standard == ReviewStandard.Security
            ? ["authz", "input", "secrets"]
            : ["correctness", "contract", "tests"];
    }

    /// <summary>档位显示名。</summary>
    /// <param name="mode">档位。</param>
    /// <returns>「3 条金鱼」或「1 条金鱼」。</returns>
    public static string DisplayMode(ReviewerMode mode) =>
        mode == ReviewerMode.ThreeFish ? "3 条金鱼" : "1 条金鱼";

    /// <summary>档位日志 token。</summary>
    /// <param name="mode">档位。</param>
    /// <returns><c>3fish</c> 或 <c>1fish</c>。</returns>
    public static string ModeToken(ReviewerMode mode) =>
        mode == ReviewerMode.ThreeFish ? "3fish" : "1fish";

    /// <summary>审核标准日志 token。</summary>
    /// <param name="standard">标准。</param>
    /// <returns><c>code</c> 或 <c>security</c>。</returns>
    public static string StandardToken(ReviewStandard standard) =>
        standard == ReviewStandard.Security ? "security" : "code";

    /// <summary>
    /// 获取当前标准与档位的审核金鱼节点模板。
    /// </summary>
    /// <param name="standard">审核标准。</param>
    /// <param name="mode">档位。</param>
    /// <returns>节点模板列表。</returns>
    public static IReadOnlyList<ReviewFishTemplate> GetFishTemplates(ReviewStandard standard, ReviewerMode mode) {
        if (mode == ReviewerMode.OneFish) {
            var dims = standard == ReviewStandard.Security
                ? "authz（权限/越权/鉴权绕过/权限边界）+ input（注入/路径遍历/反序列化/输入校验缺失）+ secrets（凭据/敏感信息/日志泄露/危险默认配置）"
                : "correctness（逻辑/边界/空引用/异常路径/并发/资源释放）+ contract（API/协议/序列化/配置键与默认值/兼容迁移/文档与验收条目一致性）+ tests（测试缺口/回归风险/关键路径未覆盖/验收条目）";
            return [new ReviewFishTemplate(
                OneFishNodeId,
                $"合并审查包，一次审完全部三个维度：{dims}；先写「我的理解：PR 目标 + 改动摘要（≤5 行）」",
                FindingVerification)] ;
        }

        if (standard == ReviewStandard.Security) {
            return [
                new ReviewFishTemplate("authz", "维度 authz：权限/越权/鉴权绕过/权限边界", FindingVerification),
                new ReviewFishTemplate("input", "维度 input：注入/路径遍历/反序列化/输入校验缺失", FindingVerification),
                new ReviewFishTemplate("secrets", "维度 secrets：凭据/敏感信息/日志泄露/危险默认配置（只读本维度）", FindingVerification),
            ];
        }

        return [
            new ReviewFishTemplate("correctness", "维度 correctness：逻辑/边界/空引用/异常路径/并发/资源释放；先写「我的理解：PR 目标 + 改动摘要（≤5 行）」", FindingVerification),
            new ReviewFishTemplate("contract", "维度 contract：API/协议/序列化/配置键与默认值/兼容迁移/文档与验收条目一致性（只审本维度）", FindingVerification),
            new ReviewFishTemplate("tests", "维度 tests：测试缺口/回归风险/关键路径未被覆盖/是否满足验收条目（只审本维度）", FindingVerification),
        ];
    }

    /// <summary>节点统一的 verification 验收标准文本。</summary>
    public const string FindingVerification =
        "每条 finding 给 类 / 严重度（blocker|major|nit）/ 文件:行 引用；先复述「我的理解」再列 findings；只审本维度；无问题写 No findings";

    /// <summary>
    /// 校验一次鱼群提交是否符合当前标准与档位（节点集合、只读 variant、无依赖、无写边界）。
    /// </summary>
    /// <param name="standard">审核标准。</param>
    /// <param name="mode">档位。</param>
    /// <param name="nodes">提交的节点候选。</param>
    /// <param name="hasBoundaryWritePaths">鱼群级 boundaries 是否声明了 allowed_paths。</param>
    /// <param name="reason">校验失败原因（通过时为 null）。</param>
    /// <returns>合规返回 true。</returns>
    public static bool ValidateSubmission(
        ReviewStandard standard,
        ReviewerMode mode,
        IReadOnlyList<ReviewSwarmNodeCandidate> nodes,
        bool hasBoundaryWritePaths,
        out string? reason) {
        var required = RequiredNodeIds(standard, mode);
        var modeDisplay = DisplayMode(mode);

        if (nodes.Count != required.Count) {
            reason = $"当前档位 {modeDisplay} 需要恰好 {required.Count} 个节点（{string.Join("/", required)}），实际提交 {nodes.Count} 个；错档提交不算审核鱼群。";
            return false;
        }

        var ids = new HashSet<string>(nodes.Select(n => n.Id), StringComparer.OrdinalIgnoreCase);
        var missing = required.Where(r => !ids.Contains(r)).ToList();
        if (missing.Count > 0) {
            reason = $"当前档位 {modeDisplay} 的节点集合必须为 {string.Join("/", required)}，缺少：{string.Join("/", missing)}。";
            return false;
        }

        foreach (var node in nodes) {
            if (string.IsNullOrWhiteSpace(node.Id) || !required.Contains(node.Id, StringComparer.OrdinalIgnoreCase)) {
                reason = $"节点 {node.Id} 不属于当前档位 {modeDisplay} 的节点集合（{string.Join("/", required)}）；错档提交不算审核鱼群。";
                return false;
            }
            if (!string.Equals(node.Variant, "verification", StringComparison.OrdinalIgnoreCase)) {
                reason = $"节点 {node.Id} 的 variant 必须是 verification（只读金鱼），实际为 {node.Variant ?? "（继承默认 code）"}。";
                return false;
            }
            if (node.HasDependsOn) {
                reason = $"节点 {node.Id} 声明了 depends_on：审核鱼群节点必须互不依赖（并行）。";
                return false;
            }
            if (node.HasNodeAllowedPaths) {
                reason = $"节点 {node.Id} 声明了 allowed_paths：审核鱼群必须只读，不得声明写边界。";
                return false;
            }
        }

        if (hasBoundaryWritePaths) {
            reason = "鱼群级 boundaries.allowed_paths 必须为空：审核鱼群必须只读，不得声明写边界。";
            return false;
        }

        reason = null;
        return true;
    }

    /// <summary>解析 <c>--fish</c> 参数值（仅接受 3 / 1）。</summary>
    /// <param name="raw">原始值。</param>
    /// <param name="mode">解析结果（默认 ThreeFish）。</param>
    /// <returns>合法返回 true。</returns>
    public static bool TryParseFishCount(string? raw, out ReviewerMode mode) {
        mode = ReviewerMode.ThreeFish;
        if (string.IsNullOrWhiteSpace(raw))
            return false;
        return raw.Trim() switch {
            "3" => Set(ReviewerMode.ThreeFish, out mode),
            "1" => Set(ReviewerMode.OneFish, out mode),
            _ => false,
        };

        static bool Set(ReviewerMode value, out ReviewerMode result) {
            result = value;
            return true;
        }
    }

    /// <summary>
    /// 从自然语言输入识别鱼群规模词（「一条金鱼 / 省成本」→ OneFish；「三条金鱼 / 鱼群」→ ThreeFish）。
    /// </summary>
    /// <param name="text">用户输入。</param>
    /// <param name="mode">识别结果（未提及默认 ThreeFish）。</param>
    /// <returns>明确提到规模词返回 true。</returns>
    public static bool TryDetectModeFromText(string? text, out ReviewerMode mode) {
        mode = ReviewerMode.ThreeFish;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var normalized = text.ToLowerInvariant();
        if (normalized.Contains("三条金鱼", StringComparison.Ordinal)
            || normalized.Contains("3条金鱼", StringComparison.Ordinal)
            || normalized.Contains("3 条金鱼", StringComparison.Ordinal)
            || normalized.Contains("鱼群", StringComparison.Ordinal)
            || normalized.Contains("全量审", StringComparison.Ordinal)) {
            mode = ReviewerMode.ThreeFish;
            return true;
        }

        if (normalized.Contains("一条金鱼", StringComparison.Ordinal)
            || normalized.Contains("1条金鱼", StringComparison.Ordinal)
            || normalized.Contains("1 条金鱼", StringComparison.Ordinal)
            || normalized.Contains("一只金鱼", StringComparison.Ordinal)
            || normalized.Contains("单条", StringComparison.Ordinal)
            || normalized.Contains("省成本", StringComparison.Ordinal)
            || normalized.Contains("省钱", StringComparison.Ordinal)) {
            mode = ReviewerMode.OneFish;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 构建 /review 启动工作流的种子提示（告诉主代理本次标准、档位与立即动作）。
    /// </summary>
    /// <param name="standard">审核标准。</param>
    /// <param name="mode">鱼群规模。</param>
    /// <param name="scopeDescription">审查范围描述（PR 123 / 当前分支本地变更等）。</param>
    /// <returns>种子提示文本。</returns>
    public static string BuildSeedPrompt(ReviewStandard standard, ReviewerMode mode, string scopeDescription) {
        var templates = GetFishTemplates(standard, mode);
        var nodes = string.Join("；", templates.Select(t => $"{t.Id}（{t.Objective}）"));
        var standardLabel = standard == ReviewStandard.Security ? "security" : "code";
        return $"""
            [审核工作流] 请按 review_workflow 流程审核：{scopeDescription}。
            审核标准：{standardLabel}；鱼群规模：{DisplayMode(mode)}（{ModeToken(mode)}，一轮内固定）。
            立即动作：读取目标 diff（只读）→ 调用 swarm_spawn 提交 1 个审核鱼群，nodes 必须恰好为 {nodes}，全部 variant="verification"、无 depends_on、无 allowed_paths → 提交后结束本轮等回抛（禁止 await/poll，禁止用单发 agent 或同上下文自审顶替）。
            回抛后：汇总并入账 round_gate(choice=3, verdict=..., defect_class=..., sources=...)；有 blocker/major 按类修 → 新 swarm_id + 新金鱼复审；连续 {ReviewWorkflowSession.CleanRoundsToConverge} 个 clean round 才可选 5 完成；失败轮达到 {ReviewWorkflowSession.MaxReviewRounds} 或 churn 达到 {ReviewWorkflowSession.MaxChurn} 必须转 7 重新规划。
            """;
    }
}