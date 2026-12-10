namespace JoinCode.Rg;

/// <summary>按职责从 RgSubCommand.cs 提取。</summary>
internal static class RgOutputWriter {
    internal static int OutputOutcome(RgOutcome outcome, RgOptions opts, string? stdinTempFile = null) {
        if (!outcome.Success) {
            Console.Error.WriteLine(outcome.Error ?? "搜索失败");
            return 1;
        }

        if (outcome.Results.Count == 0) {
            if (opts.Output.Json) {
                var result = new RgJsonResult([], 0, 0);
                System.Console.WriteLine(RgJsonContext.UnescapeHtmlChars(JsonSerializer.Serialize(new RgJsonEnvelope(false, result), RgJsonContext.Safe.RgJsonEnvelope)));
            }
            return 1;
        }

        if (opts.Output.Json) {
            OutputJson(outcome, stdinTempFile);
            return 0;
        }

        var sb = new StringBuilder(256);
        // stdin 在内部被落到临时文件才能复用搜索管线，但那个路径带随机 GUID 且对用户毫无意义，
        // 三种文本输出必须统一改写成 <stdin>（JSON 分支一直是这么做的，文本分支曾经漏了）。
        var stdinPrefix = stdinTempFile?.Replace('\\', '/');
        switch (opts.Output.OutputMode) {
            case SearchOutputMode.Content:
            foreach (var r in outcome.Results) {
                if (r.ContentLines is null) continue;
                foreach (var line in r.ContentLines)
                    sb.Append(StripStdinPrefix(line, stdinPrefix)).Append('\n');
            }
            break;
            case SearchOutputMode.Count:
            foreach (var r in outcome.Results)
                sb.Append(DisplayPath(r.FilePath, stdinPrefix)).Append(':').Append(r.MatchCount).Append('\n');
            sb.Append($"Found {outcome.TotalMatches} total matches across {outcome.Results.Count} file(s).");
            break;
            default:
            foreach (var r in outcome.Results)
                sb.Append(DisplayPath(r.FilePath, stdinPrefix)).Append('\n');
            break;
        }

        if (outcome.AppliedLimit.HasValue || (outcome.AppliedOffset.HasValue && outcome.AppliedOffset.Value > 0)) {
            var parts = new List<string>(2);
            if (outcome.AppliedLimit.HasValue) parts.Add($"limit: {outcome.AppliedLimit.Value}");
            if (outcome.AppliedOffset.HasValue && outcome.AppliedOffset.Value > 0) parts.Add($"offset: {outcome.AppliedOffset.Value}");
            sb.Append($"[pagination: {string.Join(", ", parts)}]\n");
        }

        Console.Write(sb);
        return 0;
    }
    private static void OutputJson(RgOutcome outcome, string? stdinTempFile = null) {
        var stdinPrefix = stdinTempFile?.Replace('\\', '/');
        var matches = new List<RgJsonMatch>(outcome.Results.Count);
        foreach (var r in outcome.Results) {
            var displayFile = DisplayPath(r.FilePath, stdinPrefix);
            List<string>? lines = null;
            if (r.ContentLines is not null && r.ContentLines.Count > 0) {
                lines = new List<string>(r.ContentLines.Count);
                foreach (var line in r.ContentLines)
                    lines.Add(StripStdinPrefix(line, stdinPrefix));
            }
            matches.Add(new RgJsonMatch(displayFile, r.MatchCount, lines));
        }
        var result = new RgJsonResult(matches, outcome.TotalMatches, outcome.Results.Count);
        System.Console.WriteLine(RgJsonContext.UnescapeHtmlChars(JsonSerializer.Serialize(new RgJsonEnvelope(true, result), RgJsonContext.Safe.RgJsonEnvelope)));
    }
    /// <summary>把 stdin 临时文件路径换成用户能理解的 <c>&lt;stdin&gt;</c>，其余路径原样返回。</summary>
    private static string DisplayPath(string filePath, string? stdinPrefix) {
        var normalized = filePath.Replace('\\', '/');
        return stdinPrefix is not null && string.Equals(normalized, stdinPrefix, StringComparison.Ordinal)
            ? "<stdin>"
            : normalized;
    }
    /// <summary>剥离 stdin 临时文件路径前缀，返回用户可见的行内容（无前缀或剥离失败时原样返回）。</summary>
    private static string StripStdinPrefix(string line, string? stdinPrefix) {
        if (stdinPrefix is null || !line.StartsWith(stdinPrefix, StringComparison.Ordinal))
            return line;
        var afterPrefix = line.AsSpan(stdinPrefix.Length);
        var colonIdx = afterPrefix.IndexOf(':');
        if (colonIdx < 0)
            return afterPrefix.ToString();
        var afterColon = afterPrefix[(colonIdx + 1)..];
        var nextColon = afterColon.IndexOf(':');
        return nextColon >= 0 ? afterColon[(nextColon + 1)..].ToString() : afterColon.ToString();
    }
}
