namespace CliNodes.Tests;

/// <summary>
/// 执行语义注册表契约 —— 锁住「前台要不要等」这一维度真的被登记、且口径正确（ADR 0173）。
/// <para>存在理由：node.yaml 的 mode 只回答「进程在哪跑」，delegate 到另一个 exe 照样会被宿主 await。
/// 没有登记面时，"哪些工具会阻塞主回合"只能靠逐个读代码回答 —— 本测试把这件事变成可回归的断言。</para>
/// </summary>
public sealed class ToolExecutionPolicyTests {
    private const string EmbeddedResourceName = "JoinCode.CliNodes.tool_execution.yaml";

    [Fact]
    public void LoadFromEmbeddedResource_ParsesRealRegistry() {
        var policy = NodeManifestLoader.LoadExecutionPolicyFromResources();

        // 14 组是当前装配口径（13 个 CLI 组 + primary 一级基础工具伪组）：组数掉了说明注册表漏了一组。
        Assert.Equal(14, policy.GroupExecution.Count);
        Assert.True(policy.ToolOverrideCount > 40, $"工具级覆盖只有 {policy.ToolOverrideCount} 条，疑似注册表被截断");
        Assert.Equal(ToolExecutionClass.Sync, policy.DefaultExecution);
    }

    [Fact]
    public void Resolve_FollowsGroupDefaultsForRealRegistry() {
        var policy = NodeManifestLoader.LoadExecutionPolicyFromResources();

        // agent 组是计划/团队/worktree 的控制面：起停查询不许阻塞。
        Assert.Equal(ToolExecutionClass.Control, policy.Resolve("agent", "team_list").Execution);
        Assert.Equal(ToolExecutionClass.Control, policy.Resolve("agent", "subagent_control").Execution);
        // primary 组是一级基础工具：读即结果，前台等；bash 可能长跑，有界等待。
        Assert.Equal(ToolExecutionClass.Sync, policy.Resolve("primary", "read").Execution);
        Assert.Equal(ToolExecutionClass.Bounded, policy.Resolve("primary", "bash").Execution);
        Assert.Equal(TimeSpan.FromSeconds(60), policy.Resolve("primary", "bash").SyncBudget);
        // file 组（二级 CLI 节点）同样默认前台等。
        Assert.Equal(ToolExecutionClass.Sync, policy.Resolve("file", "file_delete").Execution);
        // system 组的 agent（起子代理）：工具层默认后台，但执行层仍给 60s 有界等待 —
        // 显式 run_in_background=false 的前台流式路径要能在本回合内把子代理事件送到主事件流。
        var agent = policy.Resolve("system", "agent");
        Assert.Equal(ToolExecutionClass.Bounded, agent.Execution);
        Assert.Equal(TimeSpan.FromSeconds(60), agent.SyncBudget);
        // github 全部委托 gh：查询有界，等待类后台。
        Assert.Equal(ToolExecutionClass.Bounded, policy.Resolve("github", "gh_pr_view").Execution);
        Assert.Equal(ToolExecutionClass.Backend, policy.Resolve("github", "gh_pr_wait").Execution);
    }

    [Fact]
    public void Resolve_ToolOverrideBeatsGroupDefault() {
        var policy = NodeManifestLoader.LoadExecutionPolicyFromResources();

        // shell_background_list 在 bounded 组里被单独标成 control：列举后台任务不能等。
        Assert.Equal(ToolExecutionClass.Control, policy.Resolve("shell", "shell_background_list").Execution);
        // 同一组的执行类工具仍走组默认。
        Assert.Equal(ToolExecutionClass.Bounded, policy.Resolve("shell", "powershell").Execution);
    }

    [Fact]
    public void Resolve_SyncAndControlCarryNoBudget() {
        var policy = NodeManifestLoader.LoadExecutionPolicyFromResources();

        var sync = policy.Resolve("file", "read");
        Assert.Equal(TimeSpan.Zero, sync.SyncBudget);
        Assert.False(sync.UsesBudget);

        var control = policy.Resolve("agent", "team_list");
        Assert.False(control.UsesBudget);
    }

    [Fact]
    public void Resolve_BoundedAndBackendCarryBudget() {
        var policy = NodeManifestLoader.LoadExecutionPolicyFromResources();

        var bounded = policy.Resolve("shell", "bash");
        Assert.True(bounded.UsesBudget);
        Assert.Equal(TimeSpan.FromSeconds(60), bounded.SyncBudget);

        var backend = policy.Resolve("system", "agent");
        Assert.True(backend.UsesBudget);
        Assert.Equal(TimeSpan.FromSeconds(60), backend.SyncBudget);

        // 工具级预算覆盖组级：task_output 30s 而不是 agent 组默认。
        var toolOutput = policy.Resolve("agent", "task_output");
        Assert.Equal(TimeSpan.FromSeconds(30), toolOutput.SyncBudget);
    }

    [Fact]
    public void Parse_RejectsUnknownExecutionValue() {
        var yaml = """
            schema_version: 1
            groups:
              - id: file
                execution: fire-and-forget
            """;

        var ex = Assert.Throws<InvalidOperationException>(() => ToolExecutionPolicy.Parse(yaml, "test.yaml"));
        Assert.Contains("control/sync/bounded/backend", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_RejectsMissingSchemaVersion() {
        var yaml = """
            defaults:
              execution: sync
            groups:
              - id: file
                execution: sync
            """;

        var ex = Assert.Throws<InvalidOperationException>(() => ToolExecutionPolicy.Parse(yaml, "test.yaml"));
        Assert.Contains("schema_version", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_RejectsBoundedGroupWithoutBudget() {
        // 组与工具都没写预算、defaults 也没写 —— 有界却没有上界，等价于"永远在前台等"，必须报错。
        var yaml = """
            schema_version: 1
            defaults:
              execution: sync
            groups:
              - id: shell
                execution: bounded
            """;

        var ex = Assert.Throws<InvalidOperationException>(() => ToolExecutionPolicy.Parse(yaml, "test.yaml"));
        Assert.Contains("sync_budget_seconds", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_AcceptsToolLevelBudgetInheritingGroup() {
        var yaml = """
            schema_version: 1
            defaults:
              execution: sync
            groups:
              - id: shell
                execution: bounded
                sync_budget_seconds: 60
                tools:
                  - id: build_output
                    sync_budget_seconds: 15
            """;

        var policy = ToolExecutionPolicy.Parse(yaml, "test.yaml");

        Assert.Equal(ToolExecutionClass.Bounded, policy.Resolve("shell", "bash").Execution);
        Assert.Equal(TimeSpan.FromSeconds(60), policy.Resolve("shell", "bash").SyncBudget);
        // 工具只覆盖预算、不覆盖执行位：执行类继承组默认，预算取自己的。
        Assert.Equal(ToolExecutionClass.Bounded, policy.Resolve("shell", "build_output").Execution);
        Assert.Equal(TimeSpan.FromSeconds(15), policy.Resolve("shell", "build_output").SyncBudget);
    }

    [Fact]
    public void EmbeddedResource_IsDeclaredInAssembly() {
        // 资源名写错时 GetManifestResourceStream 返回 null，加载才会报错；
        // 这里提前锁住"声明真的进了程序集"，失败信息比运行时更直白。
        var assembly = typeof(NodeManifestLoader).Assembly;
        Assert.Contains(EmbeddedResourceName, assembly.GetManifestResourceNames(), StringComparer.Ordinal);
    }

    [Fact]
    public void ParseToolGroupIndex_MapsEveryDeclaredToolId() {
        const string groups = """
            version: 1
            groups:
              - id: shell
                tool_ids: ["bash", "shell_background_output"]
              - id: github
                tool_ids: ["gh_pr_create", "gh_pr_merge"]
            """;

        var index = ToolExecutionPolicy.ParseToolGroupIndex(groups, "test.yaml");

        Assert.Equal("shell", index["bash"]);
        Assert.Equal("github", index["gh_pr_merge"]);
        Assert.Equal(4, index.Count);
    }

    [Fact]
    public void ResolveByToolId_UsesIndexedGroupForBudgetAndOverride() {
        var policy = NodeManifestLoader.LoadExecutionPolicyFromResources();
        var index = ToolExecutionPolicy.ParseToolGroupIndex(
            """
            version: 1
            groups:
              - id: shell
                tool_ids: ["bash"]
              - id: github
                tool_ids: ["gh_pr_create", "gh_pr_wait"]
            """, "test.yaml").ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var indexed = policy.WithToolGroupIndex(index);

        // shell 组默认 bounded 60s —— 只给工具名也必须解析出预算，否则登记面在真实链路上是装饰。
        var bash = indexed.ResolveByToolId("bash");
        Assert.Equal(ToolExecutionClass.Bounded, bash.Execution);
        Assert.Equal(TimeSpan.FromSeconds(60), bash.SyncBudget);

        // github 组默认有界 60s；等 PR 的工具级覆盖是 backend —— 工具级优先于组级。
        Assert.Equal(ToolExecutionClass.Bounded, indexed.ResolveByToolId("gh_pr_create").Execution);
        Assert.Equal(ToolExecutionClass.Backend, indexed.ResolveByToolId("gh_pr_wait").Execution);

        // 索引外的工具（MCP / 插件 / 外部动态工具）走 unregistered 段：bounded 120s（ADR 0220）。
        // 旧行为是退回 defaults（sync 无预算 = 无限前台等待），而这类工具恰恰永远进不了 node.yaml。
        var unregistered = indexed.ResolveByToolId("some_mcp_tool");
        Assert.Equal(ToolExecutionClass.Bounded, unregistered.Execution);
        Assert.Equal(TimeSpan.FromSeconds(120), unregistered.SyncBudget);
    }

    [Fact]
    public void Parse_RequiresBudgetForUnregisteredBounded() {
        var missingBudget =
            """
            schema_version: 1
            unregistered:
              execution: bounded
            """;

        var error = Assert.Throws<InvalidOperationException>(() => ToolExecutionPolicy.Parse(missingBudget, "test.yaml"));
        Assert.Contains("unregistered", error.Message, StringComparison.Ordinal);
        Assert.Contains("sync_budget_seconds", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RealRegistry_DeclaresUnregisteredPolicy() {
        var policy = NodeManifestLoader.LoadExecutionPolicyFromResources();

        Assert.Equal(ToolExecutionClass.Bounded, policy.UnregisteredExecution);
        Assert.Equal(TimeSpan.FromSeconds(120), policy.UnregisteredBudget);
        Assert.Equal(TimeSpan.FromSeconds(120), policy.UnregisteredResolution.SyncBudget);
    }

    [Fact]
    public void ExecutionClassText_RendersBudgetAndHint() {
        Assert.Equal("control", ToolExecutionClassText.Token(ToolExecutionClass.Control));
        Assert.Equal("bounded 2m", ToolExecutionClassText.Token(ToolExecutionClass.Bounded) + " " + ToolExecutionClassText.Seconds(TimeSpan.FromMinutes(2)));
        Assert.Contains("task_id", ToolExecutionClassText.ModelLabel(
            new ToolExecutionResolution(ToolExecutionClass.Bounded, TimeSpan.FromSeconds(60))), StringComparison.Ordinal);
        Assert.Contains("立即可用", ToolExecutionClassText.ModelLabel(
            new ToolExecutionResolution(ToolExecutionClass.Sync, TimeSpan.Zero)), StringComparison.Ordinal);
    }

    [Fact]
    public void LoadExecutionPolicyWithToolIndexFromResources_ResolvesRealToolsByToolIdOnly() {
        var policy = NodeManifestLoader.LoadExecutionPolicyWithToolIndexFromResources();

        // 真实资源组合：工具名 → 组 → 组默认/覆盖，一次贯通。
        // DSG068：bash 是一级基础工具（primary 伪组），不再属于 shell CLI 组。
        Assert.True(policy.TryGetGroup("bash") is "primary", "bash 应归属 primary 组");
        Assert.Equal(ToolExecutionClass.Bounded, policy.ResolveByToolId("bash").Execution);
        Assert.True(policy.TryGetGroup("read") is "primary", "read 应归属 primary 组");
        Assert.Equal(ToolExecutionClass.Sync, policy.ResolveByToolId("read").Execution);
        Assert.True(policy.TryGetGroup("tool_task_output") is "system", "tool_task_* 应归属 system 组");
        Assert.Equal(ToolExecutionClass.Control, policy.ResolveByToolId("tool_task_output").Execution);
    }

    [Fact]
    public void RealRegistry_DeclaresTransientRetryOnlyForWaitTools() {
        var policy = NodeManifestLoader.LoadExecutionPolicyWithToolIndexFromResources();

        Assert.Equal(ToolRetryPolicy.Transient, policy.ResolveByToolId("gh_pr_wait").Retry);
        Assert.Equal(ToolRetryPolicy.Transient, policy.ResolveByToolId("gh_run_wait").Retry);
        Assert.Equal(ToolRetryPolicy.Transient, policy.ResolveByToolId("gh_run_watch").Retry);
        Assert.Equal(ToolRetryPolicy.None, policy.ResolveByToolId("gh_pr_checks").Retry);
        Assert.Equal(ToolRetryPolicy.None, policy.ResolveByToolId("read").Retry);
    }

    [Fact]
    public void Parse_Retry_GroupDefaultInheritedAndToolOverride() {
        var yaml =
            """
            schema_version: 1
            defaults:
              execution: sync
              retry: none
            groups:
              - id: g
                retry: transient
                tools:
                  - id: a
                  - id: b
                    retry: none
            """;

        var policy = ToolExecutionPolicy.Parse(yaml, "test.yaml");

        Assert.Equal(ToolRetryPolicy.Transient, policy.Resolve("g", "a").Retry);
        Assert.Equal(ToolRetryPolicy.None, policy.Resolve("g", "b").Retry);
        Assert.Equal(ToolRetryPolicy.None, policy.Resolve("unknown", "x").Retry);
        Assert.Equal(ToolRetryPolicy.None, policy.UnregisteredResolution.Retry);
    }

    [Fact]
    public void Parse_InvalidRetry_Throws() {
        var yaml =
            """
            schema_version: 1
            groups:
              - id: g
                tools:
                  - id: a
                    retry: always
            """;

        var error = Assert.Throws<InvalidOperationException>(() => ToolExecutionPolicy.Parse(yaml, "test.yaml"));
        Assert.Contains("retry", error.Message, StringComparison.Ordinal);
    }
}
