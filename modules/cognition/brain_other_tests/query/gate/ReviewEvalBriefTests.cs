namespace Core.Tests.Query.Gate;

/// <summary>
/// /eval-builder 提示词拼装测试 — 对齐 Claude Code 2.1.347：
/// 样本清单 / 基线 REVIEW.md 正文 / 执行步骤 / 候选规则落盘位置；无样本、无基线时的降级文案。
/// </summary>
public sealed class ReviewEvalBriefTests {
    [Fact]
    public void Build_WithSamplesAndBaseline_EmitsSamplesBaselineStepsAndCandidateFile() {
        var prompt = ReviewEvalBrief.Build(3, ["#101 标题一（branch: feat-a）", "#102 标题二（branch: feat-b）"], "规则：检查空指针\n");

        prompt.Should().Contain("## 样本 PR（最近 3 个已合并 PR）")
            .And.Contain("- #101 标题一（branch: feat-a）")
            .And.Contain("- #102 标题二（branch: feat-b）")
            .And.Contain("规则：检查空指针")
            .And.Contain("## 执行步骤")
            .And.Contain("对比报告")
            .And.Contain(ReviewEvalBrief.CandidateFileHint)
            .And.NotContain("仓库根没有 REVIEW.md");
    }

    [Fact]
    public void Build_NoSamplesNoBaseline_FallsBackToGhListAndEmptyBaselineNote() {
        var prompt = ReviewEvalBrief.Build(7, [], null);

        prompt.Should().Contain("gh pr list --state merged --limit 7")
            .And.Contain("仓库根没有 REVIEW.md")
            .And.Contain("## 样本 PR（最近 7 个已合并 PR）")
            .And.NotContain("- #");
    }
}
