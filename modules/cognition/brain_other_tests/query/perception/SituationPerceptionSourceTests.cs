namespace Core.Tests.Query.Perception;

/// <summary>显式流程感知源（DSG075 / ADR 0233）— 首步事实卡、10 条 Git 历史分片、切换必达与收尾状态机。</summary>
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
    public async Task FirstCollect_ProjectsAllFlows_And_AllTenCommits_WithoutTruncatingCount() {
        var session = CreateSession("PC-A", "/work/repo");
        var source = new SituationPerceptionSource(session);

        var first = await source.CollectAsync();

        first.Events.Should().Contain(e => e.Text.Contains("流程[intent]", StringComparison.Ordinal));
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
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Acting);

        source.FlushForEnd();
        var final = await source.CollectAsync();
        source.IntentState.Should().Be(Infrastructure.Diagnostics.IntentPerceptionState.Completed);
        final.Events.Should().OnlyContain(e => e.Severity != PerceptionEventSeverity.MustDeliver, "收尾不产生必达事件，避免强制多跑一轮");
        final.Events.Should().Contain(e => e.Text.Contains("流程[intent]=Completed", StringComparison.Ordinal));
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