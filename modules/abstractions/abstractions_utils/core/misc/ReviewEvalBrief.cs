namespace JoinCode.Abstractions.Utils;

/// <summary>
/// /eval-builder 评测提示词拼装 — 对齐 Claude Code 2.1.347 <c>/eval-builder</c>：
/// 在历史 PR 上跑基线审查 → 提出 REVIEW.md 候选改动 → 同批 PR 重跑 → 对比是否真的更好。
/// <para>纯函数：样本清单与基线 REVIEW.md 正文由调用方（/eval-builder 命令）收集，本类只拼提示词。</para>
/// </summary>
public static class ReviewEvalBrief {
    /// <summary>候选 REVIEW.md 的落盘位置（相对仓库根；只写该文件，不直接改仓库根 REVIEW.md）。</summary>
    public const string CandidateFileHint = ".jcc/eval-builder/REVIEW.candidate.md";

    /// <summary>
    /// 构建评测提示词。
    /// </summary>
    /// <param name="sampleCount">本次抽样的历史 PR 数量。</param>
    /// <param name="samples">样本 PR 清单（每项一行，如 <c>#123 标题（branch: feat-x）</c>）；空列表时提示模型自行运行 gh pr list。</param>
    /// <param name="baseline">当前仓库根 REVIEW.md 正文；为空表示仓库根没有 REVIEW.md。</param>
    /// <returns>可直接发送给模型的提示词。</returns>
    public static string Build(int sampleCount, IReadOnlyList<string> samples, string? baseline) {
        var sb = new StringBuilder();
        sb.Append("[评测构建 /eval-builder] 目标：在历史 PR 上检验一条 REVIEW.md 改动是否真的让 /review 审查更好。").Append('\n').Append('\n');

        sb.Append("## 样本 PR（最近 ").Append(sampleCount).Append(" 个已合并 PR）").Append('\n');
        if (samples.Count == 0) {
            sb.Append($"（未提供样本：先只读运行 `gh pr list --state merged --limit {sampleCount}` 自行取样本）").Append('\n');
        } else {
            foreach (var sample in samples)
                sb.Append("- ").Append(sample).Append('\n');
        }

        sb.Append('\n').Append("## 当前仓库根 REVIEW.md").Append('\n');
        sb.Append(string.IsNullOrWhiteSpace(baseline) ? "（仓库根没有 REVIEW.md，基线轮按无规则审查）" : baseline.TrimEnd()).Append('\n');

        sb.Append('\n').Append("## 执行步骤").Append('\n');
        sb.Append("1. 基线轮：逐个样本 PR 运行与 `/review <number>` 等价的审查（只读 `gh pr view <number>` 与 `gh pr diff <number>`），记录 findings 条数与每条一句话摘要。").Append('\n');
        sb.Append("2. 提出候选改动：基于基线轮的漏报与噪声，给出一条可落地的 REVIEW.md 改动（完整规则原文）；没有可改进点时明确写「无需改动」并结束。").Append('\n');
        sb.Append("3. 候选轮：用同一批样本 PR 重跑，把候选规则作为附加 REVIEW.md 注入审查提示词，记录 findings。").Append('\n');
        sb.Append("4. 对比报告：Markdown 表格 —— PR | 基线 findings 数 | 候选 findings 数 | 变化与解读；最后给结论「采用 / 不采用」与理由。").Append('\n');
        sb.Append("5. 候选规则写入 ").Append(CandidateFileHint).Append("（只写这一个文件，不改仓库根 REVIEW.md）；用户确认后再替换。").Append('\n');
        return sb.ToString();
    }
}
