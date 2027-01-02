namespace NativeTui.Core.Repl;

internal sealed partial class InteractionController {
    /// <summary>transcript 快照拍摄（Controller 提供器注入面）— 消息全文行投影
    /// （TranscriptLines verbose 形态：CoT 全文/工具输出全量）+ 流式正文长度；
    /// 装饰项（banner/spinner/对话框）投影为空跳过。
    /// TASK175 — 投影带行种类，并在消息分组之间插入细分隔线：详情页靠底色+分隔线分区，
    /// 相邻两条工具结果也能看出边界（此前整屏同色，用户"真的分不清"）。</summary>
    public TranscriptSnapshot BuildTranscriptSnapshot()
    {
        var lines = new List<TranscriptLine>();
        var streamingLength = 0;
        foreach (var item in host._collab.View.Messages.Items)
        {
            if (item is StreamingTextItem streaming)
            {
                streamingLength = streaming.Text.Length;
            }

            AppendGroup(lines, TranscriptLines.ProjectLines(item));
        }

        // TASK177 诊断探针 — 只在 JCC_TUI_TRANSCRIPT_TRACE=1 时落盘
        if (Environment.GetEnvironmentVariable("JCC_TUI_TRANSCRIPT_TRACE") == "1")
        {
            WriteTranscriptItemTrace(lines);
        }

        AppendGroup(lines, ProjectBackgroundQueries());

        // TASK106 — transcript 页绝对定位写入（右缘即裁，无终端软折行）：按当前宽度预折，
        // 否则系统提示词这种整段长文在详情页被切成断句（真机所见）。宽度取尺寸源，夹 20 下限。
        // TASK175 — 折出的子行继承母行种类（与 Controller.Rewrap 同一规则）。
        var width = Math.Max(20, host._sizeSource.Current.Cols);
        var wrapped = new List<TranscriptLine>(lines.Count);
        foreach (var line in lines)
        {
            foreach (var piece in TranscriptLines.Wrap(line.Text, width, line.Kind))
            {
                wrapped.Add(line with { Text = piece });
            }
        }

        // TASK181 — 探针再落一份最终上屏文本
        if (Environment.GetEnvironmentVariable("JCC_TUI_TRANSCRIPT_TRACE") == "1")
        {
            WriteWrappedTranscriptTrace(wrapped);
        }

        return TranscriptSnapshot.FromLines(wrapped, streamingLength);
    }

    private void WriteTranscriptItemTrace(List<TranscriptLine> lines)
    {
        try
        {
            var trace = new System.Text.StringBuilder();
            foreach (var item in host._collab.View.Messages.Items)
            {
                var projected = TranscriptLines.ProjectLines(item).ToList();
                var head = projected.Count > 0 ? projected[0].Text : string.Empty;
                trace.AppendLine($"{item.GetType().Name}\t{projected.Count}\t{head[..Math.Min(40, head.Length)]}");
            }

            trace.AppendLine($"TOTAL\tlines={lines.Count}");
            File.WriteAllText(
                Path.Combine(AppContext.BaseDirectory, "transcript-items.trace"), trace.ToString());
        }
        catch (IOException)
        {
            // 只读安装目录/被占用 → 探针静默停摆（诊断手段不是功能）
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void WriteWrappedTranscriptTrace(List<TranscriptLine> wrapped)
    {
        try
        {
            File.WriteAllText(
                Path.Combine(AppContext.BaseDirectory, "transcript-lines.txt"),
                string.Join("\n", wrapped.Select(static line => line.Text)));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>追加一组消息行 — 空组（装饰项）不产生任何行。
    /// 不插入分隔/空行：快照行数必须等于"内容行数"（既有不变量 — 逐消息横线会让行数近乎翻倍，
    /// 且把搜索命中行号整体推位），消息边界由 ❯ / ● / ⎿ 前缀与分区底色承担。</summary>
    public static void AppendGroup(List<TranscriptLine> lines, IEnumerable<TranscriptLine> group) =>
        lines.AddRange(group);

    /// <summary>后台查询内容补入 transcript（ADR 0165 阶段 1b）— 没被切回的后台查询，事件只躺在
    /// <see cref="BackgroundQuery.Pending"/> 里，ctrl+o 看不到就等于永久丢失。这里用**离屏 driver**
    /// 重放该桶事件再交给 <see cref="TranscriptLines.Project"/> 投影 —— 复用唯一渲染实现，
    /// 不在 transcript 侧另写一套文本投影；已切回的桶 Pending 已清空，天然不重复。</summary>
    /// <returns>追加在正文之后的分节行（无后台内容时为空）。</returns>
    public List<TranscriptLine> ProjectBackgroundQueries()
    {
        var lines = new List<TranscriptLine>();
        foreach (var background in host._backgroundQueries)
        {
            if (background.Pending.Count == 0)
            {
                continue;
            }

            lines.Add(TranscriptLine.Plain(string.Empty));
            lines.Add(new TranscriptLine(
                $"── 后台查询 {background.QueryId}（"
                + $"{(background.Completed ? "已完成" : "运行中")}，{background.Pending.Count} 条事件）──",
                TranscriptLineKind.Meta));

            var offscreen = new ReplView();
            // TASK427 — 离屏 spinner 同样跟随全局降低动态开关。
            var spinner = new SpinnerItem { ReducedMotion = TuiMotion.ReducedMotionEnabled };
            var banner = new BannerItem(string.Empty, string.Empty, string.Empty, string.Empty);
            offscreen.Messages.Add(banner);
            offscreen.Messages.Add(spinner);
            var driver = new ReplBridgeDriver(offscreen, spinner, banner);
            foreach (var bridgeEvent in background.Pending)
            {
                driver.Apply(bridgeEvent);
            }

            foreach (var item in offscreen.Messages.Items)
            {
                lines.AddRange(TranscriptLines.ProjectLines(item));
            }
        }

        return lines;
    }

    /// <summary>transcript 视图投影（渲染前 — RenderAndFlush 每帧调用）：
    /// 视口行数接终端高度（扣除 footer 1 行）+ 行窗口/footer 数据从 Controller 投影到
    /// ReplView.Transcript（非 null 即整屏模态渲染）；未激活置 null 恢复主屏布局。</summary>
    public void SyncTranscriptView()
    {
        if (!host._transcript.IsActive)
        {
            host._collab.View.Transcript = null;
            return;
        }

        var (cols, rows) = host._sizeSource.Current;
        host._transcript.ViewportHeight = Math.Max(1, rows - TranscriptRenderer.FooterRows);
        // TASK106 — 宽度变化重折冻结行（进入时已按当时宽度折过；窗口再变窄必须重折，否则长行又被右缘裁）
        if (host._renderState.TranscriptWrapCols != cols)
        {
            host._renderState.TranscriptWrapCols = cols;
            host._transcript.Rewrap(Math.Max(20, cols));
        }

        host._collab.View.Transcript = new TranscriptScreenData(
            host._transcript.Snapshot?.Lines ?? [],
            host._transcript.ScrollOffset,
            host._transcript.ViewportHeight,
            host._transcript.BuildFooter(),
            host._transcript.Snapshot?.Kinds,
            host._transcript.Search.Matches,
            host._transcript.Selection.IsSelectModeActive ? host._transcript.Selection : null);
    }
}
