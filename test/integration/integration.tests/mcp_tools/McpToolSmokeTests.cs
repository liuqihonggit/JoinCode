namespace Integration.Tests.McpTools;

/// <summary>
/// 工具测试上下文 — BuildAndRegisterAllToolsAsync 的返回值，替代元组更清晰
/// </summary>
public sealed record ToolTestContext : IAsyncDisposable {
    /// <summary>隔离宿主（持有 DI 容器与独占临时目录，零全局环境变量）</summary>
    public required IsolatedTestHost Host { get; init; }

    /// <summary>工具注册表（直连，绕过权限管道）</summary>
    public required Tools.LocalToolRegistry Registry { get; init; }
    /// <summary>工具执行网关（走 13 层权限管道）</summary>
    public required IToolExecutionGateway Gateway { get; init; }
    /// <summary>所有已注册工具信息</summary>
    public required IReadOnlyList<ToolInfo> Tools { get; init; }
    /// <summary>临时目录（测试隔离用）</summary>
    public required string TempDir { get; init; }
    /// <summary>工作目录（IFileSystem.GetCurrentDirectory）</summary>
    public required string WorkingDir { get; init; }

    public ValueTask DisposeAsync() => Host.DisposeAsync();
}

/// <summary>
/// MCP 工具冒烟测试 — 验证每个已注册工具能被调用且返回有效 ToolResult
/// 不验证工具的业务逻辑，只验证不崩溃
/// 标记 Integration 因遍历全部工具含桌面鼠标/键盘操作（Win32 SendInput 副作用）
/// </summary>
[Trait("Category", "Integration")]
public sealed class McpToolSmokeTests {
    private static async Task<ToolTestContext> BuildAndRegisterAllToolsAsync() {
        // 隔离宿主：注入 InMemoryFileSystem + 独占 patrol-{Guid:N} 目录，零全局环境变量。
        // disposeProvider=false：原测试从不 Dispose provider；冒烟会构造 LspManager，其 Dispose 走
        // LspInitActor.ShutdownAsync(Ask)，在 xUnit 并行下偶发 10s 线程池饥饿超时（已知 Actor 边界）。
        var host = new IsolatedTestHost(withTestPipelines: true, disposeProvider: false);
        await host.InitializeMcpAsync().ConfigureAwait(true);

        var toolRegistry = host.GetRequiredService<IMcpToolRegistry>();
        _ = await toolRegistry.GetAllToolsAsync().ConfigureAwait(true);

        var registry = host.GetRequiredService<Tools.LocalToolRegistry>();
        var gateway = host.GetRequiredService<IToolExecutionGateway>();
        var toolInfos = await registry.GetAllToolInfosAsync().ConfigureAwait(true);
        var workingDir = host.FileSystem.GetCurrentDirectory();
        return new ToolTestContext {
            Host = host,
            Registry = registry,
            Gateway = gateway,
            Tools = toolInfos,
            TempDir = host.TempDir,
            WorkingDir = workingDir,
        };
    }

    /// <summary>
    /// 有真实 git 副作用的工具 — 冒烟测试跳过，避免污染测试环境（创建/删除真实 git worktree）
    /// </summary>
    private static readonly FrozenSet<string> ToolsWithGitSideEffects = FrozenSet.Create(
        StringComparer.Ordinal,
        [
            "worktree_create",
            "worktree_remove",
            "worktree_cleanup",
            "worktree_merge",
            "enter_worktree",
            "exit_worktree",
            "git_status",
            "git_add",
            "git_commit",
            "git_push",
            "git_pull",
            "git_log",
            "git_diff",
            "git_branch",
            "git_clone",
            "git_reset",
            "git_clean",
        ]
    );

    /// <summary>
    /// 有真实网络副作用的工具 — 冒烟测试跳过，避免连接外部服务器导致超时（mcp_connect 连真实 MCP 服务器）
    /// </summary>
    private static readonly FrozenSet<string> ToolsWithNetworkSideEffects = FrozenSet.Create(
        StringComparer.Ordinal,
        [
            "mcp_connect",
        ]
    );

    /// <summary>
    /// 判断工具是否有真实副作用（桌面 Win32 SendInput / git worktree / 网络连接 / GitHub 写入 / git 操作），冒烟测试应跳过。
    /// <para>gh_* 全跳过：GitHub 工具有写入副作用（create issue/PR/comment、cancel/rerun run、fork repo、close/merge PR 等），
    /// 巡检用最小参数真实调用会向用户仓库写入数据。</para>
    /// <para>git_* 全跳过：git 工具有本地仓库副作用（add/commit/push/branch/clone/reset/clean 等）。</para>
    /// </summary>
    private static bool HasRealSideEffects(ToolInfo tool) =>
        string.Equals(tool.Category, "desktop", StringComparison.OrdinalIgnoreCase)
        || ToolsWithGitSideEffects.Contains(tool.Name)
        || ToolsWithNetworkSideEffects.Contains(tool.Name)
        || tool.Name.StartsWith("gh_", StringComparison.Ordinal)
        || tool.Name.StartsWith("git_", StringComparison.Ordinal);

    [Fact]
    public async Task All_Registered_Tools_Can_Be_Called_Without_Crash() {
        await using var ctx = await BuildAndRegisterAllToolsAsync().ConfigureAwait(true);
        var gateway = ctx.Gateway;
        var allTools = ctx.Tools;

        allTools.Should().NotBeEmpty("至少应注册一个工具");

        var results = new List<(string ToolName, string Status, string? ErrorMessage)>();
        var crashed = new List<(string ToolName, Exception Ex)>();
        var deadlocked = new List<(string ToolName, Exception Ex)>();
        var timedOut = new List<(string ToolName, Exception Ex)>();
        var skipped = new List<string>();

        foreach (var tool in allTools.OrderBy(t => t.Name)) {
            if (HasRealSideEffects(tool)) {
                skipped.Add(tool.Name);
                results.Add((tool.Name, "SKIPPED", "有真实副作用"));
                continue;
            }

            try {
                var args = ArgumentGenerator.GenerateDefaultArguments(tool, ctx.TempDir);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var result = await gateway.ExecuteAsync(ToolName.From(tool.Name), args, cts.Token).ConfigureAwait(true);

                result.Should().NotBeNull($"工具 {tool.Name} 返回 null");
                result.Content.Should().NotBeNull($"工具 {tool.Name} 返回 null Content");

                var status = result.IsError ? "ERROR" : "OK";
                results.Add((tool.Name, status, result.IsError ? result.Content.FirstOrDefault()?.Text : null));
            } catch (ActorAskDeadlockException ex) {
                deadlocked.Add((tool.Name, ex));
                results.Add((tool.Name, "DEADLOCK", $"ActorAskDeadlock: {ex.Message}"));
            } catch (OperationCanceledException ex) {
                timedOut.Add((tool.Name, ex));
                results.Add((tool.Name, "TIMEOUT", $"30s 超时: {ex.Message}"));
            } catch (TimeoutException ex) {
                timedOut.Add((tool.Name, ex));
                results.Add((tool.Name, "TIMEOUT", $"TimeoutException: {ex.Message}"));
            } catch (Exception ex) {
                crashed.Add((tool.Name, ex));
                results.Add((tool.Name, "CRASH", $"{ex.GetType().Name}: {ex.Message}"));
            }
        }

        PrintSmokeReport(allTools.Count, results, crashed.Count, deadlocked.Count, timedOut.Count, skipped.Count);

        // 强制失败：崩溃/死锁/超时必须为 0（工具可以返回错误，但不能崩溃/死锁/超时）
        crashed.Should().BeEmpty($"以下工具崩溃: {string.Join(", ", crashed.Select(c => c.ToolName))}");
        deadlocked.Should().BeEmpty($"以下工具死锁(ActorAskDeadlockException): {string.Join(", ", deadlocked.Select(c => c.ToolName))}");
        timedOut.Should().BeEmpty($"以下工具 30s 超时: {string.Join(", ", timedOut.Select(c => c.ToolName))}");
    }

    private static void PrintSmokeReport(
        int totalTools, List<(string ToolName, string Status, string? ErrorMessage)> results,
        int crashedCount, int deadlockedCount, int timedOutCount, int skippedCount) {
        var report = new StringBuilder();
        report.AppendLine("# MCP 工具冒烟测试报告（走完整 16 层管道 + 30s 超时守卫）");
        report.AppendLine($"时间: {DateTimeOffset.UtcNow:O}");
        report.AppendLine($"工具总数: {totalTools}");
        report.AppendLine($"成功: {results.Count(r => r.Status == "OK")}");
        report.AppendLine($"错误(非崩溃): {results.Count(r => r.Status == "ERROR")}");
        report.AppendLine($"崩溃: {crashedCount}");
        report.AppendLine($"死锁(ActorAskDeadlock): {deadlockedCount}");
        report.AppendLine($"超时(30s): {timedOutCount}");
        report.AppendLine($"跳过(有真实副作用): {skippedCount}");
        report.AppendLine();
        report.AppendLine("## 详细结果（助记符验收：[OK]成功 [ERR]错误 [CRASH]崩溃 [LOCK]死锁 [TMO]超时 [SKIP]跳过）");
        foreach (var (toolName, status, errorMessage) in results.OrderBy(r => r.ToolName)) {
            var mnemonic = status switch {
                "OK" => "[OK]",
                "ERROR" => "[ERR]",
                "CRASH" => "[CRASH]",
                "DEADLOCK" => "[LOCK]",
                "TIMEOUT" => "[TMO]",
                "SKIPPED" => "[SKIP]",
                _ => $"[{status}]"
            };
            var truncatedError = errorMessage switch {
                null => "",
                _ when errorMessage.Length > 100 => errorMessage[..100] + "...",
                _ => errorMessage
            };
            report.AppendLine($"{mnemonic} {toolName} {truncatedError}");
        }
        Console.WriteLine(report.ToString());
    }

    [Fact]
    public async Task Sleep_Tool_Returns_Valid_Result() {
        await using var ctx = await BuildAndRegisterAllToolsAsync().ConfigureAwait(true);

        var args = new Dictionary<string, JsonElement> {
            ["duration_seconds"] = JsonDocument.Parse("1").RootElement.Clone()
        };

        var result = await ctx.Registry.ExecuteToolAsync(ToolName.Parse("sleep"), args, CancellationToken.None).ConfigureAwait(true);

        result.Should().NotBeNull();
        result.Content.Should().NotBeNull();
        // Sleep 工具可能因测试环境限制返回错误，但不应该崩溃
    }

    [Fact]
    public async Task Mcp_Auth_Status_Tool_Returns_Valid_Result() {
        await using var ctx = await BuildAndRegisterAllToolsAsync().ConfigureAwait(true);

        var result = await ctx.Registry.ExecuteToolAsync(ToolName.Parse("mcp_auth_status"), new Dictionary<string, JsonElement>(), CancellationToken.None).ConfigureAwait(true);

        result.Should().NotBeNull();
        result.Content.Should().NotBeNull();
    }

    [Fact]
    public async Task Unknown_Tool_Returns_Error_Or_Throws() {
        await using var ctx = await BuildAndRegisterAllToolsAsync().ConfigureAwait(true);

        // 调用不存在的工具 — 注册表可能抛出异常或返回错误结果，不能静默成功
        Exception? caughtEx = null;
        ToolResult? result = null;
        try {
            result = await ctx.Registry.ExecuteToolAsync(ToolName.Parse("nonexistent_tool"), new Dictionary<string, JsonElement>(), CancellationToken.None).ConfigureAwait(true);
        } catch (Exception ex) {
            // 抛出异常也是可接受的行为 — 记录以供断言
            caughtEx = ex;
        }

        if (caughtEx is not null) {
            // 抛出异常 — 验证通过
            return;
        }

        result.Should().NotBeNull();
        result!.IsError.Should().BeTrue("不存在的工具应该返回错误结果");
    }

    /// <summary>
    /// write→read 行为验证 — 写入文件后读回，断言内容一致。真实验证写入/读取行为，不只"不崩溃"。
    /// </summary>
    [Fact]
    public async Task Write_Read_Behavior_Verification() {
        await using var ctx = await BuildAndRegisterAllToolsAsync().ConfigureAwait(true);
        var fileName = $"patrol-behavior-test-{Guid.NewGuid():N}.txt";
        var content = "hello patrol behavior verification";
        var fileNameJson = System.Text.Json.JsonSerializer.Serialize(fileName);
        var contentJson = System.Text.Json.JsonSerializer.Serialize(content);

        // write 写入文件(相对路径,沙箱放行)
        var writeArgs = new Dictionary<string, JsonElement> {
            ["file_path"] = JsonDocument.Parse(fileNameJson).RootElement.Clone(),
            ["content"] = JsonDocument.Parse(contentJson).RootElement.Clone(),
        };
        var writeResult = await ctx.Gateway.ExecuteAsync(ToolName.Parse("write"), writeArgs, CancellationToken.None).ConfigureAwait(true);
        writeResult.IsError.Should().BeFalse($"write 应成功: {writeResult.Content.FirstOrDefault()?.Text}");

        // read 读回文件
        var readArgs = new Dictionary<string, JsonElement> {
            ["file_path"] = JsonDocument.Parse(fileNameJson).RootElement.Clone(),
        };
        var readResult = await ctx.Gateway.ExecuteAsync(ToolName.Parse("read"), readArgs, CancellationToken.None).ConfigureAwait(true);
        readResult.IsError.Should().BeFalse($"read 应成功: {readResult.Content.FirstOrDefault()?.Text}");

        // 断言读回内容含写入内容 — 真实行为验证
        var readText = readResult.Content.FirstOrDefault()?.Text ?? "";
        readText.Should().Contain(content, "read 应返回写入的内容（行为验证：不只不崩溃，验证内容一致）");
    }

    /// <summary>
    /// write→list 放置校验 — directory_list 已按 ADR 0267 迁为 process 放置（file 组 → jcc-tool-file），
    /// 不再注册进宿主注册表；宿主 exec 应按放置规则拒绝并指引 bash 调用 file 组 exe。
    /// </summary>
    [Fact]
    public async Task Write_List_Behavior_Verification() {
        await using var ctx = await BuildAndRegisterAllToolsAsync().ConfigureAwait(true);
        var fileName = $"patrol-list-test-{Guid.NewGuid():N}.txt";

        // write 写入文件(相对路径)
        var writeArgs = new Dictionary<string, JsonElement> {
            ["file_path"] = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(fileName)).RootElement.Clone(),
            ["content"] = JsonDocument.Parse("\"patrol list test\"").RootElement.Clone(),
        };
        var writeResult = await ctx.Gateway.ExecuteAsync(ToolName.Parse("write"), writeArgs, CancellationToken.None).ConfigureAwait(true);
        writeResult.IsError.Should().BeFalse($"write 应成功: {writeResult.Content.FirstOrDefault()?.Text}");

        // exec 未登记为自动放行，隔离宿主默认会弹确认 — 切 Bypass 让放置拒绝链路可直达
        await ctx.Host.GetRequiredService<IToolPermissionManager>().SetPermissionModeAsync(PermissionMode.Bypass).ConfigureAwait(true);

        // directory_list 不在宿主注册表：exec 应拒绝并给出 file 组 exe 指引
        var execArgs = new Dictionary<string, JsonElement> {
            ["tool"] = JsonDocument.Parse("\"directory_list\"").RootElement.Clone(),
            ["args"] = JsonDocument.Parse("\"{}\"").RootElement.Clone(),
        };
        var execResult = await ctx.Gateway.ExecuteAsync(ToolName.Parse("exec"), execArgs, CancellationToken.None).ConfigureAwait(true);
        execResult.IsError.Should().BeTrue("directory_list 属 process 放置，宿主 exec 应拒绝");
        var execText = execResult.Content.FirstOrDefault()?.Text ?? "";
        execText.Should().Contain("placement=process", "应说明 process 放置不可由 exec 调度");
        execText.Should().Contain("jcc-tool-file", "应指引改用 file 分组 exe");
    }

    /// <summary>
    /// write→edit→read 行为验证 — 写入文件后编辑，读回断言新内容替换旧内容。
    /// </summary>
    [Fact]
    public async Task Write_Edit_Read_Behavior_Verification() {
        await using var ctx = await BuildAndRegisterAllToolsAsync().ConfigureAwait(true);
        var fileName = $"patrol-edit-test-{Guid.NewGuid():N}.txt";
        var fileNameJson = System.Text.Json.JsonSerializer.Serialize(fileName);

        // write 写入 "old content"
        var writeArgs = new Dictionary<string, JsonElement> {
            ["file_path"] = JsonDocument.Parse(fileNameJson).RootElement.Clone(),
            ["content"] = JsonDocument.Parse("\"old content\"").RootElement.Clone(),
        };
        var writeResult = await ctx.Gateway.ExecuteAsync(ToolName.Parse("write"), writeArgs, CancellationToken.None).ConfigureAwait(true);
        writeResult.IsError.Should().BeFalse($"write 应成功: {writeResult.Content.FirstOrDefault()?.Text}");

        // edit 替换 "old" → "new"
        var editArgs = new Dictionary<string, JsonElement> {
            ["file_path"] = JsonDocument.Parse(fileNameJson).RootElement.Clone(),
            ["old_string"] = JsonDocument.Parse("\"old\"").RootElement.Clone(),
            ["new_string"] = JsonDocument.Parse("\"new\"").RootElement.Clone(),
        };
        var editResult = await ctx.Gateway.ExecuteAsync(ToolName.Parse("edit"), editArgs, CancellationToken.None).ConfigureAwait(true);
        editResult.IsError.Should().BeFalse($"edit 应成功: {editResult.Content.FirstOrDefault()?.Text}");

        // read 读回
        var readArgs = new Dictionary<string, JsonElement> {
            ["file_path"] = JsonDocument.Parse(fileNameJson).RootElement.Clone(),
        };
        var readResult = await ctx.Gateway.ExecuteAsync(ToolName.Parse("read"), readArgs, CancellationToken.None).ConfigureAwait(true);
        readResult.IsError.Should().BeFalse($"read 应成功: {readResult.Content.FirstOrDefault()?.Text}");

        // 断言含 "new content" 不含 "old content"
        var readText = readResult.Content.FirstOrDefault()?.Text ?? "";
        readText.Should().Contain("new content", "edit 后 read 应含新内容");
        readText.Should().NotContain("old content", "edit 后 read 不应含旧内容");
    }

    /// <summary>
    /// write→delete_path 预览→read 行为验证 — file_delete 已按 ADR 0267 迁为 process 放置（file 组 → jcc-tool-file），
    /// 宿主内结构化删除走 delete_path：dry_run 只回显事实并引导默认软删到 .jcc/trash，且不改动文件。
    /// </summary>
    [Fact]
    public async Task Write_Delete_Read_Behavior_Verification() {
        await using var ctx = await BuildAndRegisterAllToolsAsync().ConfigureAwait(true);
        var fileName = $"patrol-delete-test-{Guid.NewGuid():N}.txt";
        // 落在隔离临时目录（不在 artifacts/bin 下，避免被识别为编译产物走物理删除分支）；
        // InMemoryFileSystem 的 FileExists 不做相对路径归一化（write 经 FileSystemPathNormalizer 存的是绝对路径），
        // 因此 delete_path 预览统一传绝对路径，与 write 落盘位置一致。
        var filePath = ctx.TempDir.Replace('\\', '/') + "/" + fileName;
        var filePathJson = System.Text.Json.JsonSerializer.Serialize(filePath);

        // write 未登记为自动放行（工作目录外写需确认），exec 亦然 — 切 Bypass 让链路可直达
        await ctx.Host.GetRequiredService<IToolPermissionManager>().SetPermissionModeAsync(PermissionMode.Bypass).ConfigureAwait(true);

        // write 写入文件
        var writeArgs = new Dictionary<string, JsonElement> {
            ["file_path"] = JsonDocument.Parse(filePathJson).RootElement.Clone(),
            ["content"] = JsonDocument.Parse("\"patrol delete test\"").RootElement.Clone(),
        };
        var writeResult = await ctx.Gateway.ExecuteAsync(ToolName.Parse("write"), writeArgs, CancellationToken.None).ConfigureAwait(true);
        writeResult.IsError.Should().BeFalse($"write 应成功: {writeResult.Content.FirstOrDefault()?.Text}");

        // file_delete 不再注册进宿主（process 放置）：exec 应拒绝并指引 file 组 exe
        var execDeleteArgs = new Dictionary<string, JsonElement> {
            ["tool"] = JsonDocument.Parse("\"file_delete\"").RootElement.Clone(),
            ["args"] = JsonDocument.Parse("\"{}\"").RootElement.Clone(),
        };
        var execDeleteResult = await ctx.Gateway.ExecuteAsync(ToolName.Parse("exec"), execDeleteArgs, CancellationToken.None).ConfigureAwait(true);
        execDeleteResult.IsError.Should().BeTrue("file_delete 属 process 放置，宿主 exec 应拒绝");
        (execDeleteResult.Content.FirstOrDefault()?.Text ?? "").Should().Contain("jcc-tool-file", "应指引改用 file 分组 exe");

        // delete_path dry_run：只预览事实，引导默认软删到 .jcc/trash
        var deleteArgs = new Dictionary<string, JsonElement> {
            ["path"] = JsonDocument.Parse(filePathJson).RootElement.Clone(),
            ["dry_run"] = JsonDocument.Parse("true").RootElement.Clone(),
        };
        var deleteResult = await ctx.Gateway.ExecuteAsync(ToolName.Parse("delete_path"), deleteArgs, CancellationToken.None).ConfigureAwait(true);
        deleteResult.IsError.Should().BeFalse($"delete_path dry_run 应成功: {deleteResult.Content.FirstOrDefault()?.Text}");
        var deleteText = deleteResult.Content.FirstOrDefault()?.Text ?? "";
        deleteText.Should().Contain("删除预览", "dry_run 应回显预览而非执行删除");
        deleteText.Should().Contain(".jcc/trash", "应明确默认软删除去向");
        deleteText.Should().Contain(fileName, "预览应回显目标文件");

        // read 读回 — dry_run 未改动文件
        var readArgs = new Dictionary<string, JsonElement> {
            ["file_path"] = JsonDocument.Parse(filePathJson).RootElement.Clone(),
        };
        var readResult = await ctx.Gateway.ExecuteAsync(ToolName.Parse("read"), readArgs, CancellationToken.None).ConfigureAwait(true);
        readResult.IsError.Should().BeFalse($"read 应成功: {readResult.Content.FirstOrDefault()?.Text}");
        (readResult.Content.FirstOrDefault()?.Text ?? "").Should().Contain("patrol delete test", "dry_run 后文件应原样保留");
    }

    /// <summary>
    /// 默认值参数全量验证 — 用 ArgumentGenerator 生成默认值参数，按分类超时调用所有工具
    /// </summary>
    [Fact]
    public async Task All_Tools_With_Default_Arguments_No_Crash() {
        await using var ctx = await BuildAndRegisterAllToolsAsync().ConfigureAwait(true);
        var gateway = ctx.Gateway;
        var allTools = ctx.Tools;
        var strategy = new DefaultToolValidationStrategy();

        var results = new List<(string ToolName, ToolValidationKind Kind, string Status, string? ErrorMessage)>();
        var crashed = new List<(string ToolName, Exception Ex)>();
        var timedOut = new List<(string ToolName, Exception Ex)>();

        foreach (var tool in allTools.OrderBy(t => t.Name)) {
            var kind = strategy.GetKind(tool);
            if (kind is ToolValidationKind.Skip) {
                results.Add((tool.Name, kind, "SKIPPED", "策略跳过"));
                continue;
            }
            if (kind is ToolValidationKind.MockExecute) {
                results.Add((tool.Name, kind, "SKIPPED", "写类工具需MockServer，DI层跳过"));
                continue;
            }
            if (kind is ToolValidationKind.ValidateOnly) {
                results.Add((tool.Name, kind, "SKIPPED", "危险类仅参数校验，见缺失参数测试"));
                continue;
            }

            try {
                var args = ArgumentGenerator.GenerateDefaultArguments(tool);
                var timeout = ToolTimeoutPolicy.GetTimeout(tool);
                using var cts = new CancellationTokenSource(timeout);
                var result = await gateway.ExecuteAsync(ToolName.From(tool.Name), args, cts.Token).ConfigureAwait(true);

                result.Should().NotBeNull($"工具 {tool.Name} 返回 null");
                var status = result.IsError ? "ERROR" : "OK";
                results.Add((tool.Name, kind, status, result.IsError ? result.Content.FirstOrDefault()?.Text : null));
            } catch (OperationCanceledException ex) {
                timedOut.Add((tool.Name, ex));
                results.Add((tool.Name, kind, "TIMEOUT", $"{ToolTimeoutPolicy.GetTimeout(tool).TotalSeconds}s 超时"));
            } catch (TimeoutException ex) {
                timedOut.Add((tool.Name, ex));
                results.Add((tool.Name, kind, "TIMEOUT", $"{ToolTimeoutPolicy.GetTimeout(tool).TotalSeconds}s 超时"));
            } catch (Exception ex) {
                crashed.Add((tool.Name, ex));
                results.Add((tool.Name, kind, "CRASH", $"{ex.GetType().Name}: {ex.Message}"));
            }
        }

        Console.WriteLine(BuildDefaultArgsReport(allTools.Count, results, crashed.Count, timedOut.Count));

        crashed.Should().BeEmpty($"以下工具崩溃: {string.Join(", ", crashed.Select(c => c.ToolName))}");
        timedOut.Should().BeEmpty($"以下工具超时: {string.Join(", ", timedOut.Select(c => c.ToolName))}");
    }

    private static string BuildDefaultArgsReport(
        int toolCount,
        List<(string ToolName, ToolValidationKind Kind, string Status, string? ErrorMessage)> results,
        int crashedCount,
        int timedOutCount) {
        var report = new StringBuilder();
        report.AppendLine("# 默认值参数全量验证报告");
        report.AppendLine($"时间: {DateTimeOffset.UtcNow:O}");
        report.AppendLine($"工具总数: {toolCount}");
        report.AppendLine($"成功: {results.Count(r => r.Status == "OK")}");
        report.AppendLine($"错误(非崩溃): {results.Count(r => r.Status == "ERROR")}");
        report.AppendLine($"崩溃: {crashedCount}");
        report.AppendLine($"超时: {timedOutCount}");
        report.AppendLine($"跳过: {results.Count(r => r.Status == "SKIPPED")}");
        report.AppendLine();
        report.AppendLine("## 详细结果");
        foreach (var (toolName, kind, status, errorMessage) in results.OrderBy(r => r.ToolName)) {
            var mnemonic = status switch {
                "OK" => "[OK]", "ERROR" => "[ERR]", "CRASH" => "[CRASH]",
                "TIMEOUT" => "[TMO]", "SKIPPED" => "[SKIP]", _ => $"[{status}]"
            };
            var truncatedError = errorMessage switch {
                null => "", _ when errorMessage.Length > 80 => errorMessage[..80] + "...", _ => errorMessage
            };
            report.AppendLine($"{mnemonic} [{kind}] {toolName} {truncatedError}");
        }
        return report.ToString();
    }

    /// <summary>
    /// 缺失必填参数验证 — 逐个移除每个 Required 参数，验证返回明确错误（非静默失败）
    /// </summary>
    [Fact]
    public async Task All_Tools_Missing_Required_Param_Returns_Error() {
        await using var ctx = await BuildAndRegisterAllToolsAsync().ConfigureAwait(true);
        var gateway = ctx.Gateway;
        var allTools = ctx.Tools;
        var strategy = new DefaultToolValidationStrategy();

        var results = new List<(string ToolName, string MissingParam, string Status, string? ErrorMessage)>();
        var silentFailures = new List<(string ToolName, string MissingParam)>();
        var crashed = new List<(string ToolName, string MissingParam, Exception Ex)>();

        foreach (var tool in allTools.OrderBy(t => t.Name)) {
            var kind = strategy.GetKind(tool);
            if (kind is ToolValidationKind.Skip) continue;

            foreach (var (missingParam, args) in ArgumentGenerator.GenerateMissingParamScenarios(tool)) {
                try {
                    var timeout = ToolTimeoutPolicy.GetTimeout(tool);
                    using var cts = new CancellationTokenSource(timeout);
                    var result = await gateway.ExecuteAsync(ToolName.From(tool.Name), args, cts.Token).ConfigureAwait(true);

                    result.Should().NotBeNull($"工具 {tool.Name} 缺失 {missingParam} 返回 null");
                    var status = result.IsError ? "ERROR" : "OK";
                    results.Add((tool.Name, missingParam, status, result.Content.FirstOrDefault()?.Text));

                    if (!result.IsError) {
                        silentFailures.Add((tool.Name, missingParam));
                    }
                } catch (Exception ex) {
                    crashed.Add((tool.Name, missingParam, ex));
                    results.Add((tool.Name, missingParam, "CRASH", $"{ex.GetType().Name}: {ex.Message}"));
                }
            }
        }

        var report = new StringBuilder();
        report.AppendLine("# 缺失必填参数验证报告");
        report.AppendLine($"时间: {DateTimeOffset.UtcNow:O}");
        report.AppendLine($"验证用例总数: {results.Count}");
        report.AppendLine($"返回错误(正确): {results.Count(r => r.Status == "ERROR")}");
        report.AppendLine($"静默成功(错误): {silentFailures.Count}");
        report.AppendLine($"崩溃: {crashed.Count}");
        report.AppendLine();
        if (silentFailures.Count > 0) {
            report.AppendLine("## 静默失败详情（缺失必填参数却返回成功）");
            foreach (var (toolName, missingParam) in silentFailures)
                report.AppendLine($"- {toolName} 缺失 {missingParam}");
        }
        if (crashed.Count > 0) {
            report.AppendLine("## 崩溃详情");
            foreach (var (toolName, missingParam, ex) in crashed.Take(20))
                report.AppendLine($"- {toolName} 缺失 {missingParam}: {ex.GetType().Name}: {ex.Message}");
        }
        Console.WriteLine(report.ToString());

        silentFailures.Should().BeEmpty($"以下工具缺失必填参数却静默成功: {string.Join(", ", silentFailures.Select(s => $"{s.ToolName}缺{s.MissingParam}"))}");
        crashed.Should().BeEmpty($"以下工具缺失参数时崩溃: {string.Join(", ", crashed.Select(c => c.ToolName))}");
    }

    /// <summary>
    /// 验证有网络副作用的工具被策略跳过 — mcp_connect 连真实 MCP 服务器，CI 环境会超时
    /// </summary>
    [Fact]
    public void Network_Side_Effect_Tools_Are_Skipped() {
        var strategy = new DefaultToolValidationStrategy();
        var mcpConnectTool = new ToolInfo { Name = "mcp_connect", Category = "mcp", Description = "连接 MCP 服务器" };
        strategy.GetKind(mcpConnectTool).Should().Be(ToolValidationKind.Skip,
            "mcp_connect 连真实 MCP 服务器，CI 环境无可用服务器会超时");
    }
}
