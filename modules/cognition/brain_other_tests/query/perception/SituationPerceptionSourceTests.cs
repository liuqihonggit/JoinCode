namespace Core.Tests.Query.Perception;

/// <summary>显式流程感知源（DSG075 / ADR 0237）— 首步事实卡、10 条 Git 历史分片、切换必达与收尾状态机。</summary>
public sealed class SituationPerceptionSourceTests {
    private static Infrastructure.Diagnostics.SituationSession CreateSession(string host, string cwd, Infrastructure.Diagnostics.SituationAnchor? previous = null) {
        var snapshot = new Infrastructure.Diagnostics.SituationSnapshot {
            Host = new Infrastructure.Diagnostics.SituationHost {
                MachineName = host, OsDescription = "Windows", Architecture = "X64", UserName = "tester", WorkingDirectory = cwd,
            },
            PythonPresent = true, PythonVersion = "3.12.4",
            PowerShellPresent = true, PowerShellVersion = "7.6.4",
            GitPresent = true, GitVersion = "2.55.0.windows.1",
            ProjectKind = Infrastructure.Diagnostics.SituationProjectKind.Programming,
            Languages = ["C#"], RequiredTools = ["dotnet"], ToolchainReady = true,
            IsGitRepo = true, GitBranch = "w1",
            RecentCommits = Enumerable.Range(1, 10).Select(i => new Infrastructure.Diagnostics.SituationCommit($"{i:x7}", $"commit subject {i}")).ToArray(),
            DocConventions = ["AGENTS.md", "README.md"],
        };
        var anchor = Infrastructure.Diagnostics.SituationAnchor.From(snapshot);
        var sw = Infrastructure.Diagnostics.SituationProbe.CompareAnchors(previous, anchor);
        return Infrastructure.Diagnostics.SituationSession.FromProbeResult(new Infrastructure.Diagnostics.SituationProbeResult {
            Snapshot = snapshot, Switch = sw, Anchor = anchor,
        });
    }

    [Fact]
    public async Task FirstCollect_ProjectsMachineFlows_AndWaitsForLlmIntentReport() {
        var session = CreateSession("PC-A", "/work/repo");
        var source = new SituationPerceptionSource(session);

        var first = await source.CollectAsync();

        first.Events.Should().Contain(e => e.Text.Contains("流程[intent]=AwaitingReport", StringComparison.Ordinal));
        first.Events.Should().Contain(e => e.Text.Contains("SITUATION_INTENT", StringComparison.Ordinal), "首步必须把 LLM 填写协议暴露给模型");
        first.Events.Should().Contain(e => e.Text.Contains("流程[os]", StringComparison.Ordinal) && e.Text.Contains("3.12.4", StringComparison.Ordinal));
        first.Events.Should().Contain(e => e.Text.Contains("流程[project]", StringComparison.Ordinal) && e.Text.Contains("programming", StringComparison.Ordinal));
        first.Events.Should().Contain(e => e.Text.Contains("流程[git]", StringComparison.Ordinal) && e.Text.Contains("2.55.0", StringComparison.Ordinal));
        first.Events.Should().Contain(e => e.Text.Contains("流程[project:docs]", StringComparison.Ordinal));
        var commitEvents = first.Events.Where(e => e.Text.Contains("流程[git:history", StringComparison.Ordinal)).ToArray();
        commitEvents.Should().NotBeEmpty();
        commitEvents.Should().OnlyContain(e => e.Text.Length <= 220, "单条感知事件不超过预算");
        foreach (var i in Enumerable.Range(1, 10)) {
            var commitNumber = i;
            commitEvents.Should().Contain(e => e.Text.Contains($"commit subject {commitNumber}", StringComparison.Ordinal), $"第 {commitNumber} 条历史必须保留");
        }
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.AwaitingReport);
        session.TryStartAction().Should().BeFalse("LLM 未填写前主机不得自动开始行为");

        source.ObserveModelOutput("分析完成。\nSITUATION_INTENT: relevant=yes; precondition=ready; intent=实现显式流程; note=AGENTS.md 与工具链已读取");
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Ready, "LLM 报告只解锁 Ready，不得凭文本直接 Acting");
        source.ObserveToolCallStarted("read_file");
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Acting, "真实工具调用开始才进入 Acting");
        source.ObserveToolCallCompleted("read_file", succeeded: true);

        source.FlushForEnd();
        var final = await source.CollectAsync();
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Completed);
        final.Events.Should().OnlyContain(e => e.Severity != PerceptionEventSeverity.MustDeliver, "收尾不产生必达事件，避免强制多跑一轮");
        final.Events.Should().Contain(e => e.Text.Contains("流程[intent]=Completed", StringComparison.Ordinal));
        session.Intent.CleanupNote.Should().Be("transient-state-released");
        session.Intent.ReviewNote.Should().Contain("flows-terminal");
    }

    [Fact]
    public async Task ModelIgnoresInstruction_EndsAsIgnored_WithoutFakeCleanupOrReview() {
        var session = CreateSession("PC-A", "/work/repo");
        var source = new SituationPerceptionSource(session);
        await source.CollectAsync();

        source.ObserveModelOutput("直接回答用户问题，没有填写协议。");
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.AwaitingReport);

        source.FlushForEnd();
        var final = await source.CollectAsync();

        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Ignored);
        final.Events.Should().Contain(e => e.Text.Contains("流程[intent]=Ignored", StringComparison.Ordinal)
            && e.Text.Contains("reason=model-unreported", StringComparison.Ordinal));
        session.Intent.CleanupNote.Should().BeEmpty("AI 没听指令时不得伪造清理");
        session.Intent.ReviewNote.Should().BeEmpty("AI 没听指令时不得伪造审核");
    }

    [Fact]
    public async Task ModelReportsIrrelevant_SkipsWithoutCleanupOrReview() {
        var session = CreateSession("PC-A", "/work/repo");
        var source = new SituationPerceptionSource(session);
        await source.CollectAsync();

        source.ObserveModelOutput("SITUATION_INTENT: relevant=no; precondition=ready; intent=闲聊; note=与流程感知无关");
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Skipped);

        source.FlushForEnd();
        var final = await source.CollectAsync();
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Skipped);
        final.Events.Should().Contain(e => e.Text.Contains("reason=model-judged-irrelevant", StringComparison.Ordinal));
        session.Intent.CleanupNote.Should().BeEmpty();
        session.Intent.ReviewNote.Should().BeEmpty();
    }

    [Fact]
    public async Task ModelReportsBlocked_StaysBlocked_WithReason() {
        var session = CreateSession("PC-A", "/work/repo");
        var source = new SituationPerceptionSource(session);
        await source.CollectAsync();

        source.ObserveModelOutput("SITUATION_INTENT: relevant=yes; precondition=blocked; intent=部署; note=缺少凭证");
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Blocked);

        source.FlushForEnd();
        var final = await source.CollectAsync();
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Blocked);
        final.Events.Should().Contain(e => e.Text.Contains("reason=缺少凭证", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReportedReady_WithoutObservedBehavior_FinalizesIgnoredNotFakeActing() {
        var session = CreateSession("PC-A", "/work/repo");
        var source = new SituationPerceptionSource(session);
        await source.CollectAsync();

        source.ObserveModelOutput("SITUATION_INTENT: relevant=yes; precondition=ready; intent=只声明不动手; note=无");
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Ready);

        source.FlushForEnd();
        var final = await source.CollectAsync();

        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Ignored, "未观察到真实行为不得伪造 Acting/Completed");
        final.Events.Should().Contain(e => e.Text.Contains("reason=action-not-observed", StringComparison.Ordinal));
        session.Intent.CleanupNote.Should().BeEmpty();
        session.Intent.ReviewNote.Should().BeEmpty();
    }

    [Fact]
    public async Task DirectResponse_MovesReadyToActing_AndToolFailureFailsReview() {
        var directSession = CreateSession("PC-A", "/work/repo");
        var directSource = new SituationPerceptionSource(directSession);
        await directSource.CollectAsync();
        directSource.ObserveModelOutput("SITUATION_INTENT: relevant=yes; precondition=ready; intent=直接回答; note=无");
        directSource.ObserveDirectResponse();
        directSource.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Acting);
        directSource.FlushForEnd();
        await directSource.CollectAsync();
        directSource.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Completed);

        var failSession = CreateSession("PC-A", "/work/repo");
        var failSource = new SituationPerceptionSource(failSession);
        await failSource.CollectAsync();
        failSource.ObserveModelOutput("SITUATION_INTENT: relevant=yes; precondition=ready; intent=调工具; note=无");
        failSource.ObserveToolCallStarted("shell");
        failSource.ObserveToolCallCompleted("shell", succeeded: false);
        failSource.FlushForEnd();
        await failSource.CollectAsync();
        failSource.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Failed);
        failSession.Intent.ReviewNote.Should().Be("action-failed");
    }

    [Fact]
    public async Task EchoedInstruction_IsNotAcceptedAsReport() {
        var session = CreateSession("PC-A", "/work/repo");
        var source = new SituationPerceptionSource(session);
        await source.CollectAsync();

        source.ObserveModelOutput("SITUATION_INTENT: relevant=yes|no; precondition=ready|blocked; intent=...; note=...");
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.AwaitingReport);

        source.ObserveModelOutput("SITUATION_INTENT: relevant=maybe; precondition=ready");
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.AwaitingReport);
    }

    [Fact]
    public async Task EventBudget_IsReadFromCatalogPerCollection_NotCachedStatic() {
        // 与 params-cognition.yaml 中 PerceptionSession.MaxEventChars 的 env 声明一致；
        // 分段拼接避免测试源码硬编码完整 env 名干扰词典扫描。
        var envName = string.Join("_", "JCC", "PARAM", "PERCEPTION", "SESSION", "MAX", "EVENT", "CHARS");
        var old = Environment.GetEnvironmentVariable(envName);
        try {
            var longCwd = "/work/" + new string('x', 600);
            Environment.SetEnvironmentVariable(envName, "420");
            var sourceLarge = new SituationPerceptionSource(CreateSession("PC-A", longCwd));
            var large = await sourceLarge.CollectAsync();
            large.Events.Max(e => e.Text.Length).Should().BeGreaterThan(220, "运行期覆盖到 420 时预算应扩到 400").And.BeLessThanOrEqualTo(400);

            Environment.SetEnvironmentVariable(envName, "180");
            var sourceSmall = new SituationPerceptionSource(CreateSession("PC-A", longCwd));
            var small = await sourceSmall.CollectAsync();
            small.Events.Max(e => e.Text.Length).Should().BeLessThanOrEqualTo(160, "同一进程内再次覆盖到 180 时预算应缩到 160");
        } finally {
            Environment.SetEnvironmentVariable(envName, old);
        }
    }

    [Fact]
    public void ProtocolFilter_StripsStandaloneIntentLines_AcrossChunkBoundaries() {
        var filter = new Core.Query.Perception.SituationIntentProtocolFilter();
        filter.Append("第一段普通文本。\n  SITUATION_").Should().Be("第一段普通文本。\n");
        filter.Append("INTENT: relevant=yes; precondition=ready; intent=x").Should().BeEmpty("潜在协议行缓冲到行尾");
        filter.Append("\n第二段").Should().Be("第二段");
        filter.Flush().Should().BeEmpty();

        Core.Query.Perception.SituationIntentProtocolFilter.Strip("正文\nSITUATION_INTENT: relevant=no\n尾句")
            .Should().Be("正文\n尾句");
        Core.Query.Perception.SituationIntentProtocolFilter.Strip("说明：SITUATION_INTENT 不是独立行\nSITUATION_INTENT 协议说明")
            .Should().Be("说明：SITUATION_INTENT 不是独立行\nSITUATION_INTENT 协议说明", "提到协议名但不是独立协议行不得误删");
    }

    [Fact]
    public async Task SwitchedEnvironment_EmitsMustDeliverAlert() {
        var previous = new Infrastructure.Diagnostics.SituationAnchor {
            Host = "PC-A|Windows|X64|tester",
            WorkingDirectory = "/work/repo",
            Signature = "py=3.11.9;pwsh=7.6.4;git=2.55.0.windows.1;project=programming:C#;branch=w1",
        };
        var session = CreateSession("PC-B", "/work/repo", previous);
        session.EnvironmentState.Should().Be(Infrastructure.Diagnostics.SessionEnvironmentState.Switched);
        var source = new SituationPerceptionSource(session);

        var snapshot = await source.CollectAsync();

        snapshot.Events.Should().Contain(e => e.Severity == PerceptionEventSeverity.MustDeliver
            && e.Text.Contains("流程[session:environment]=Switched", StringComparison.Ordinal)
            && e.Text.Contains("PC-A→PC-B", StringComparison.Ordinal));
        snapshot.Events.Should().Contain(e => e.Severity == PerceptionEventSeverity.MustDeliver
            && e.Text.Contains("流程[session:environment:signature]", StringComparison.Ordinal));
    }
}