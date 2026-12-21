// JCC1017 抑制: 存量手写 JSON 元数据, 后续改为 DTO+JsonContext
#pragma warning disable JCC1017
namespace Core.Context.Compact;

/// <summary>
/// MicrocompactService.ClearToolResults 属性测试（ADR 0235 推广，TASK330）。
/// <para>原单点测试只覆盖 8 种固定组合；这里用显式种子覆盖「混合角色 × 重复 ID × 已清除内容 × 空内容 × 空 clearSet」的组合空间，
/// 把幂等/选择性/保序/计数从「一个用例」升级成「任意种子都成立」。</para>
/// <para>参考模型独立算法：期望(saved) 用 LINQ 按种子里的原始长度算，不调用被测实现内部逻辑。</para>
/// </summary>
public sealed class MicrocompactServicePropertyTests {
    private const string Cleared = ContentReplacementConstants.ToolResultClearedMessage;

    /// <summary>种子：(工具调用ID, 内容, 角色) 序列 + clearSet。显式列出，反例可复现。</summary>
    public static IEnumerable<object[]> ClearCases() {
        // 空集 / 全保留
        yield return [Array.Empty<(string id, string content, MessageRole role)>(), Array.Empty<string>()];
        yield return [new[] { ("c1", "hello", MessageRole.Tool) }, Array.Empty<string>()];
        // 单条命中 / 非工具角色不受影响
        yield return [new[] { ("c1", "aaaaaaaaaaaa", MessageRole.Tool) }, new[] { "c1" }];
        yield return [new[] { ("c1", "aaaaaaaaaaaa", MessageRole.User) }, new[] { "c1" }];
        // 混合：命中 + 未命中 + 用户消息 + 助手消息
        yield return [new[] {
            ("c1", new string('a', 12), MessageRole.Tool),
            ("other", "keep", MessageRole.User),
            ("c2", new string('b', 8), MessageRole.Tool),
            ("c3", "resp", MessageRole.Assistant),
        }, new[] { "c1" }];
        // 已清除内容不再重复计数（幂等保护）
        yield return [new[] { ("c1", Cleared, MessageRole.Tool) }, new[] { "c1" }];
        yield return [new[] {
            ("c1", Cleared, MessageRole.Tool),
            ("c2", new string('b', 20), MessageRole.Tool),
        }, new[] { "c1", "c2" }];
        // 空内容 / 短内容（RoughTokenCount 下限 1）
        yield return [new[] { ("c1", "", MessageRole.Tool) }, new[] { "c1" }];
        yield return [new[] { ("c1", "x", MessageRole.Tool) }, new[] { "c1" }];
        // 重复 ID 出现两次（两次都应被替换）
        yield return [new[] {
            ("c1", new string('a', 9), MessageRole.Tool),
            ("c1", new string('b', 13), MessageRole.Tool),
        }, new[] { "c1" }];
    }

    private static ApiMessage ToMessage((string id, string content, MessageRole role) item) {
        if (item.role != MessageRole.Tool) {
            return new ApiMessage(item.role, item.content);
        }
        var metadata = new Dictionary<string, JsonElement> {
            ["ToolCallId"] = JsonSerializer.SerializeToElement(item.id),
        };
        return new ApiMessage(item.role, item.content, metadata);
    }

    /// <summary>
    /// 幂等律：Clear 两次，第二次不再改变任何消息、saved 恒为 0。
    /// 这是 ADR 0235 的 algebraic oracle，覆盖原单点测试的幂等用例并推广到任意组合。
    /// </summary>
    [Theory]
    [MemberData(nameof(ClearCases))]
    public void ClearIsIdempotent((string id, string content, MessageRole role)[] seed, string[] clearSet) {
        var messages = seed.Select(ToMessage).ToList();
        var ids = new HashSet<string>(clearSet, StringComparer.Ordinal);

        var (first, firstSaved) = MicrocompactService.ClearToolResults(messages, ids);
        var (second, secondSaved) = MicrocompactService.ClearToolResults(first, ids);

        second.Should().Equal(first, "第二次清除不应改变任何消息");
        secondSaved.Should().Be(0, "第二次清除不应再报告节省 token");
        // 原单点用例只验「已清除内容保留」；这里推广到任意种子都成立
        if (firstSaved >= 0) {
            first.Should().HaveCount(seed.Length);
        }
    }

    /// <summary>
    /// 选择性 + 保序 + 计数：输出与输入等长同序；只有命中条件的消息被替换为 Cleared，
    /// 未命中消息引用不变；saved 等于独立算出的 Σ max(1, len/4)。
    /// </summary>
    [Theory]
    [MemberData(nameof(ClearCases))]
    public void ClearsOnlyMatchingAndCountsTokens((string id, string content, MessageRole role)[] seed, string[] clearSet) {
        var messages = seed.Select(ToMessage).ToList();
        var ids = new HashSet<string>(clearSet, StringComparer.Ordinal);

        var (result, saved) = MicrocompactService.ClearToolResults(messages, ids);

        result.Should().HaveCount(seed.Length, "清除不改变消息条数");

        // 独立参考模型：按种子直接判定哪些位置应被替换，不调用 ExtractToolCallId
        var expectedSaved = 0;
        for (var i = 0; i < seed.Length; i++) {
            var (id, content, role) = seed[i];
            // 实现契约：只挡 Content is null（MicrocompactService.cs:231），空串 "" 参与清除。
            // 用 string.IsNullOrEmpty 会把空串误判为「不清除」——这是属性测试推广时抓到的边界差异，
            // 已记录 TASK330 §5；此处按实现契约建模，不擅自改生产代码。
            var shouldClear = role == MessageRole.Tool
                && content is not null
                && content != Cleared
                && ids.Contains(id);

            if (shouldClear) {
                result[i].Content.Should().Be(Cleared);
                expectedSaved += Math.Max(1, content!.Length / 4);
            } else {
                result[i].Should().BeSameAs(messages[i], "未命中消息必须原样保留（含元数据与用量）");
            }
        }
        saved.Should().Be(expectedSaved, "saved 必须与独立算出的 token 数一致");
    }
}
