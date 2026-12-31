internal sealed partial class GitHubRunLogFilterRunner {
    /// <summary>
    /// 构建 0 行匹配的精准提示 — 可能性名单表(每行=可能原因+调查命令),引导 AI 下一步
    /// <para>原则(AGENTS.md): 错误提示必须有诱导方式,禁止纯拒绝无引导</para>
    /// <para>D2: 结构化表格格式,每行编号+可能原因+→调查命令,用户可继续维护此表</para>
    /// </summary>
    internal static string BuildZeroMatchHint(bool failedOnly, string scope, GitHubLogFilter? filterLevel, FrozenSet<string>? markers) {
        var sb = new StringBuilder($"未匹配到任何{scope}行。");
        sb.Append("\n\n可能原因与调查命令:");
        if (failedOnly) {
            sb.Append("\n  1) 所有步骤都通过(无失败步骤)");
            sb.Append("\n     → gh run view <id> --expand jobs  (确认 job 状态)");
        } else if (markers is not null) {
            sb.Append($"\n  1) filter={filterLevel} 不匹配任何行");
            sb.Append("\n     → gh run view <id> --filter all  (放宽过滤)");
            sb.Append("\n     → gh run view <id> --filter error,warning  (换过滤级别)");
        } else {
            sb.Append("\n  1) 日志为空或无匹配内容");
            sb.Append("\n     → gh run view <id> --log  (查看完整日志)");
        }
        sb.Append("\n  2) 需要查看 job 列表或步骤详情");
        sb.Append("\n     → gh run view <id> --expand jobs  (查看 job 列表)");
        sb.Append("\n     → gh run view <id> --expand steps job_id=N  (查看具体步骤)");
        return sb.ToString();
    }

    /// <summary>
    /// 状态机单行推进 — 根据当前状态与行内容更新状态/当前失败/失败列表(纯计算,无 IO)
    /// </summary>
    internal static void ProcessLogLine(string content, int lineNumber, ref LogParseState state, ref TestFailureInfo? current, List<TestFailureInfo> failures)
        => ProcessLogLine(content.AsSpan(), lineNumber, ref state, ref current, failures);

    /// <summary>
    /// 状态机单行推进(span 版) — 只在真正捕获失败/错误行时物化字符串
    /// </summary>
    internal static void ProcessLogLine(ReadOnlySpan<char> content, int lineNumber, ref LogParseState state, ref TestFailureInfo? current, List<TestFailureInfo> failures) {
        switch (state) {
            case LogParseState.Normal:
            // 检测测试失败标记: "  Failed xxx [FAIL]" 或 "[xUnit.net] xxx [FAIL]"
            if (content.Contains("[FAIL]", StringComparison.OrdinalIgnoreCase) ||
                content.StartsWith("  Failed ", StringComparison.OrdinalIgnoreCase)) {
                current = new TestFailureInfo { StartLine = lineNumber, TestLine = content.ToString() };
                failures.Add(current);
                state = LogParseState.InFailedTest;
            }
            // 检测 ##[error] 行
            else if (content.Contains(CiLogAnalyzer.ErrorMarker, StringComparison.OrdinalIgnoreCase)) {
                current = new TestFailureInfo { StartLine = lineNumber, TestLine = content.ToString(), IsErrorMarker = true };
                failures.Add(current);
                state = LogParseState.Normal;
            }
            break;

            case LogParseState.InFailedTest:
            if (content.StartsWith("  Error Message:", StringComparison.OrdinalIgnoreCase)) {
                state = LogParseState.InErrorMessage;
            } else if (content.StartsWith("  Stack Trace:", StringComparison.OrdinalIgnoreCase)) {
                state = LogParseState.InStackTrace;
            } else if (content.StartsWith("  Passed ", StringComparison.OrdinalIgnoreCase) ||
                       content.StartsWith("  Failed ", StringComparison.OrdinalIgnoreCase) ||
                       content.Contains("[PASS]", StringComparison.OrdinalIgnoreCase)) {
                state = LogParseState.Normal;
                current = null;
            }
            break;

            case LogParseState.InErrorMessage:
            if (content.StartsWith("  Stack Trace:", StringComparison.OrdinalIgnoreCase)) {
                state = LogParseState.InStackTrace;
            } else if (content.StartsWith("  Passed ", StringComparison.OrdinalIgnoreCase) ||
                       content.StartsWith("  Failed ", StringComparison.OrdinalIgnoreCase)) {
                state = LogParseState.Normal;
                current = null;
            } else if (current is not null) {
                current.ErrorMessageLines.Add(content.Trim().ToString());
            }
            break;

            case LogParseState.InStackTrace:
            if (current is not null) {
                current.StackTraceLines.Add(content.ToString());
            }
            if (content.StartsWith("  Passed ", StringComparison.OrdinalIgnoreCase) ||
                content.StartsWith("  Failed ", StringComparison.OrdinalIgnoreCase) ||
                content.Contains("--- End of stack trace", StringComparison.OrdinalIgnoreCase)) {
                state = LogParseState.Normal;
                current = null;
            }
            break;
        }
    }

    /// <summary>
    /// 去重失败测试 — 同一测试名可能被 [xUnit.net] [FAIL] 和 Failed 两次报告,保留 ErrorMessage 更多的(纯计算)
    /// </summary>
    internal static List<TestFailureInfo> DeduplicateFailures(List<TestFailureInfo> failures) {
        var deduped = new List<TestFailureInfo>(failures.Count);
        var testNameIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var f in failures) {
            if (f.IsErrorMarker) {
                deduped.Add(f);
                continue;
            }
            var testName = TestFailureInfo.ExtractTestName(f.TestLine);
            if (testName is not null && testNameIndex.TryGetValue(testName, out var existingIdx)) {
                // 同名失败已存在,保留 ErrorMessage 更多的
                if (f.ErrorMessageLines.Count > deduped[existingIdx].ErrorMessageLines.Count)
                    deduped[existingIdx] = f;
            } else {
                testNameIndex[testName ?? $"__line_{f.StartLine}"] = deduped.Count;
                deduped.Add(f);
            }
        }
        return deduped;
    }

    /// <summary>
    /// Rust 风格输出 — 分页跳过 + 截断 + 续读提示(纯计算,要求 failures 非空)
    /// </summary>
    internal static ToolResult FormatFailuresRustStyle(List<TestFailureInfo> failures, int maxLines, int skipLines, string runId) {
        var sb = new StringBuilder();
        var shown = 0;
        foreach (var f in failures.Skip(skipLines)) {
            if (shown >= maxLines) break;
            shown++;
            sb.Append(f.FormatRustStyle());
            sb.Append('\n');
        }

        var prefix = $"Run {runId} 测试失败({failures.Count} 个,显示 {shown} 个)";
        if (skipLines > 0) prefix += $",跳过前 {skipLines} 个";
        if (skipLines + shown < failures.Count)
            sb.Append($"\n... [共 {failures.Count} 个失败,显示第 {skipLines + 1}-{skipLines + shown} 个,用 start_line={skipLines + shown + 1} 续读]");
        return GitHubToolHandlers.Ok(sb.ToString(), prefix);
    }

    /// <summary>
    /// 日志解析状态机状态
    /// </summary>
    internal enum LogParseState {
        Normal,         // 普通行
        InFailedTest,   // 遇到 Failed/[FAIL],等待 Error Message 或 Stack Trace
        InErrorMessage, // 在 Error Message: 之后
        InStackTrace,   // 在 Stack Trace: 之后
    }

    /// <summary>
    /// 测试失败信息 — 用于 Rust 风格输出
    /// </summary>
    internal sealed class TestFailureInfo {
        public int StartLine;
        public string TestLine = "";
        public List<string> ErrorMessageLines = [];
        public List<string> StackTraceLines = [];
        public bool IsErrorMarker;

        /// <summary>
        /// Rust 风格格式化 — --> line N 指示, | 管道符标注日志行, = 总结行
        /// </summary>
        public string FormatRustStyle() {
            var sb = new StringBuilder();
            sb.Append($"--> line {StartLine}");
            sb.Append('\n');
            sb.Append("   |");
            sb.Append('\n');
            // ##[error] 行: 去掉 ##[error] 前缀,只保留实际错误信息
            var displayLine = TestLine.Trim();
            if (IsErrorMarker && displayLine.StartsWith(CiLogAnalyzer.ErrorMarker, StringComparison.OrdinalIgnoreCase))
                displayLine = displayLine[CiLogAnalyzer.ErrorMarker.Length..].Trim();
            sb.Append($"   | {displayLine}");
            sb.Append('\n');
            if (ErrorMessageLines.Count > 0) {
                sb.Append("   |   Error Message:");
                sb.Append('\n');
                foreach (var em in ErrorMessageLines) {
                    sb.Append($"   |     {em}");
                    sb.Append('\n');
                }
            }
            if (StackTraceLines.Count > 0) {
                sb.Append("   |   Stack Trace:");
                sb.Append('\n');
                foreach (var st in StackTraceLines.Take(10)) {
                    sb.Append($"   | {st.Trim()}");
                    sb.Append('\n');
                }
                if (StackTraceLines.Count > 10)
                    sb.Append($"   | ... ({StackTraceLines.Count - 10} 行未显示)");
            }
            sb.Append("   |");
            sb.Append('\n');
            // 总结行
            if (!IsErrorMarker && ErrorMessageLines.Count > 0) {
                var testName = ExtractTestName(TestLine);
                if (testName is not null)
                    sb.Append($"   = test: {testName}");
                else
                    sb.Append("   = (见上方日志行)");
                sb.Append('\n');
                sb.Append($"   = reason: {ErrorMessageLines[0]}");
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>从测试失败行中提取测试名称。</summary>
        /// <param name="line">测试失败日志行</param>
        /// <returns>测试名称，提取失败时返回 null</returns>
        public static string? ExtractTestName(string line) {
            // 先去掉时间戳前缀 "2026-09-07T17:09:52.2828405Z content"
            var content = GitHubRunLogText.StripLogTimestamp(line).TrimStart();
            // "  Failed Mcp.Tests.xxx [24 ms]" → "Mcp.Tests.xxx"
            // "[xUnit.net 00:00:00.81]     Mcp.Tests.xxx [FAIL]" → "Mcp.Tests.xxx"
            if (content.StartsWith("Failed ", StringComparison.OrdinalIgnoreCase))
                content = content[7..];
            if (content.StartsWith("[xUnit.net", StringComparison.OrdinalIgnoreCase)) {
                var bracketEnd = content.IndexOf(']');
                if (bracketEnd > 0) content = content[(bracketEnd + 1)..].TrimStart();
            }
            // 截取到 [ 之前
            var bracketIdx = content.IndexOf('[');
            if (bracketIdx > 0) content = content[..bracketIdx].Trim();
            return string.IsNullOrEmpty(content) ? null : content;
        }
    }
}
