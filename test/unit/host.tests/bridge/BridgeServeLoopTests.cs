namespace Host.Tests.Bridge;

/// <summary>
/// bridge 服务循环测试 — stdio 协议主循环（jcc bridge_serve 子命令核心，注入内存流可测）：
/// submit → turn_started + 回合事件 + turn_completed；interrupt → turn_interrupted；
/// quit/Eof → 退出；忙时 submit → error 诱导提示；未知 type → stderr 诊断不中断。
/// </summary>
public sealed class BridgeServeLoopTests {
    private static string WriteRequest(CliBridge.BridgeRequest request) =>
        JsonSerializer.Serialize(request, CliBridge.BridgeJsonContext.Default.BridgeRequest);

    [Fact]
    public async Task Submit_RunsTurn_WithLifecycleEventsInOrder() {
        var req = new CliBridge.BridgeRequest.Submit("你好") { QueryId = QueryId.From("q-1") };
        using var stdin = new StringReader(WriteRequest(req) + "\n");
        await using var stdout = new StringWriter();
        await using var stderr = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, stderr, (input, consumer, ct) => {
            Assert.Equal("你好", input);
            consumer.OnThinking("思考");
            consumer.OnText("回复正文");
            consumer.OnDone(null, null);
            return Task.CompletedTask;
        }, CancellationToken.None);

        Assert.Equal(0, exitCode);
        // durationMs 为真实墙钟差（非确定），thinking_ended 行按前缀匹配；
        // ADR 0165 — 本回合全部事件必须归因到请求指定的 queryId
        var lines = stdout.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(6, lines.Length);
        Assert.Equal("{\"type\":\"turn_started\",\"queryId\":\"q-1\"}", lines[0]);
        Assert.Equal("{\"type\":\"thinking_started\",\"queryId\":\"q-1\"}", lines[1]);
        Assert.StartsWith("{\"type\":\"thinking_ended\",\"durationMs\":", lines[2]);
        Assert.EndsWith(",\"queryId\":\"q-1\"}", lines[2]);
        Assert.Equal("{\"type\":\"token_delta\",\"length\":4,\"text\":\"回复正文\",\"queryId\":\"q-1\"}", lines[3]);
        Assert.Equal("{\"type\":\"assistant_message\",\"text\":\"回复正文\",\"queryId\":\"q-1\"}", lines[4]);
        Assert.Equal("{\"type\":\"turn_completed\",\"queryId\":\"q-1\"}", lines[5]);
    }

    [Fact]
    public async Task Interrupt_CancelsTurn_EmitsTurnInterrupted() {
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.Submit("长任务") { QueryId = QueryId.From("q-1") }),
            WriteRequest(new CliBridge.BridgeRequest.Interrupt { QueryId = QueryId.From("q-1") })));
        await using var stdout = new StringWriter();
        await using var stderr = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, stderr, async (input, consumer, ct) => {
            await Task.Delay(Timeout.Infinite, ct);
        }, CancellationToken.None);

        Assert.Equal(0, exitCode);
        Assert.Equal(
            "{\"type\":\"turn_started\",\"queryId\":\"q-1\"}\n" +
            "{\"type\":\"turn_interrupted\",\"queryId\":\"q-1\"}\n",
            stdout.ToString());
    }

    /// <summary>ADR 0165 定向取消 — interrupt 带他人/过期 queryId 时不得误杀在途回合
    /// （迟到的 Esc 不能杀掉新提交）。</summary>
    [Fact]
    public async Task Interrupt_WithStaleQueryId_DoesNotCancelActiveTurn() {
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.Submit("长任务") { QueryId = QueryId.From("q-new") }),
            WriteRequest(new CliBridge.BridgeRequest.Interrupt { QueryId = QueryId.From("q-old") }),
            WriteRequest(new CliBridge.BridgeRequest.Interrupt { QueryId = QueryId.From("q-new") })));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(), async (input, consumer, ct) => {
            await Task.Delay(Timeout.Infinite, ct);
        }, CancellationToken.None);

        Assert.Equal(0, exitCode);
        // 只有 q-new 的那次 interrupt 生效 → 恰好一条 turn_interrupted
        Assert.Equal(1, stdout.ToString().Split('\n').Count(l => l.Contains("\"turn_interrupted\"", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Quit_ExitsImmediately_WithZero() {
        using var stdin = new StringReader(WriteRequest(new CliBridge.BridgeRequest.Quit()) + "\n");
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stdout.ToString());
    }

    [Fact]
    public async Task Eof_ExitsWithZero_AfterTurnCompletes() {
        // submit 后无 quit，stdin 直接结束：回合收尾 + 退出
        using var stdin = new StringReader(WriteRequest(new CliBridge.BridgeRequest.Submit("x") { QueryId = QueryId.From("q-1") }) + "\n");
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => {
                consumer.OnText("ok");
                consumer.OnDone(null, null);
                return Task.CompletedTask;
            }, CancellationToken.None);

        Assert.Equal(0, exitCode);
        Assert.EndsWith("{\"type\":\"turn_completed\",\"queryId\":\"q-1\"}\n", stdout.ToString());
    }

    /// <summary>TASK136（ADR 0165 阶段 2）— 忙时提交不再被拒：两条都起。
    /// 旧客户端不带 queryId 时由 loop 各自生成身份（旧文案「回合进行中，本次提交已忽略」已删除）。</summary>
    [Fact]
    public async Task SubmitWhileBusy_StartsSecondQuery() {
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.Submit("第一回合")),
            WriteRequest(new CliBridge.BridgeRequest.Submit("第二回合")),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => Task.Delay(Timeout.Infinite, ct), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, exitCode);
        var lines = stdout.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.DoesNotContain(lines, line => line.Contains("\"type\":\"error\"", StringComparison.Ordinal));

        var startedIds = lines
            .Where(line => line.Contains("\"type\":\"turn_started\"", StringComparison.Ordinal))
            .Select(QueryIdOf)
            .OfType<string>()
            .ToArray();
        Assert.Equal(2, startedIds.Length);
        Assert.Equal(2, startedIds.Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>从事件行取 queryId（断言身份分布用；不引入 JSON 解析只为读一个字段）。</summary>
    /// <param name="line">协议事件行。</param>
    /// <returns>queryId，缺字段时 null。</returns>
    private static string? QueryIdOf(string line) {
        const string marker = "\"queryId\":\"";
        var at = line.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0) return null;
        var start = at + marker.Length;
        var end = line.IndexOf('"', start);
        return end < 0 ? null : line[start..end];
    }

    [Fact]
    public async Task UnknownType_WritesStderrDiagnostic_AndLoopContinues() {
        using var stdin = new StringReader(string.Join('\n',
            "{\"type\":\"warp_drive\"}",
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();
        await using var stderr = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, stderr,
            (input, consumer, ct) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(0, exitCode);
        Assert.Contains("warp_drive", stderr.ToString());
        Assert.Contains("submit", stderr.ToString());
    }

    [Fact]
    public async Task ExecutorThrows_EmitsErrorEvent_AndLoopContinues() {
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.Submit("触发异常")),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => throw new InvalidOperationException("LLM 连接失败"),
            CancellationToken.None);

        Assert.Equal(0, exitCode);
        var output = stdout.ToString();
        var errorLine = output.Split('\n').Single(l => l.Contains("\"error\""));
        Assert.Contains("LLM 连接失败", errorLine);
        // 回合失败也必须发 turn_completed，否则消费方（TUI/E2E）永远等不到回合结束 → 超时
        Assert.Contains("\"type\":\"turn_completed\"", output);
    }

    [Fact]
    public async Task InterruptWhenIdle_IsNoOp() {
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.Interrupt()),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stdout.ToString());
    }

    /// <summary>TASK412 — steer 请求：投递 steerInput 委托（不启回合、不写事件）；后续 quit 正常退出。</summary>
    [Fact]
    public async Task Steer_DeliversToSteerInput_WithoutStartingTurn() {
        var received = new List<string>();
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.Steer("改成方案 B")),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => throw new InvalidOperationException("steer 不应启动回合"),
            CancellationToken.None, steerInput: received.Add);

        Assert.Equal(0, exitCode);
        Assert.Equal(["改成方案 B"], received);
        Assert.Equal(string.Empty, stdout.ToString());
    }

    /// <summary>TASK412 — 引擎未装配邮箱（steerInput=null）：回可行动 error 事件（不静默丢弃），回显 seq/queryId。</summary>
    [Fact]
    public async Task Steer_WithoutSteerInput_EmitsInductiveError() {
        var req = new CliBridge.BridgeRequest.Steer("送不进去") { Seq = 7, QueryId = QueryId.From("q-9") };
        using var stdin = new StringReader(string.Join('\n', WriteRequest(req), WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(0, exitCode);
        var output = stdout.ToString();
        Assert.Contains("\"type\":\"error\"", output);
        Assert.Contains("ISteerInputMailbox", output);
        Assert.Contains("submit", output);
        Assert.Contains("\"ackSeq\":7", output);
        Assert.Contains("\"queryId\":\"q-9\"", output);
    }

    /// <summary>TASK412 — steer 空文本：不投递，回错误提示缺少 text 字段。</summary>
    [Fact]
    public async Task Steer_BlankText_EmitsError_NotDelivered() {
        var received = new List<string>();
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.Steer("   ")),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => Task.CompletedTask, CancellationToken.None, steerInput: received.Add);

        Assert.Equal(0, exitCode);
        Assert.Empty(received);
        Assert.Contains("text 字段", stdout.ToString());
    }

    [Fact]
    public async Task SetPermissionMode_ValidMode_EmitsChangedWithAppliedValue() {
        var applied = new List<string>();
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.SetPermissionMode("plan")),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => Task.CompletedTask, CancellationToken.None,
            mode => {
                applied.Add(mode);
                return PermissionMode.Plan;
            });

        Assert.Equal(0, exitCode);
        Assert.Equal(["plan"], applied);
        Assert.Equal("{\"type\":\"permission_mode_changed\",\"mode\":\"plan\"}\n", stdout.ToString());
    }

    [Fact]
    public async Task SetPermissionMode_AppliedValueDiffersFromRequest_EmitsActualValue() {
        // 安全闸场景：请求 bypass 被闸拦截 → 应用器返回实际生效模式（如 auto），回执以实际值为准
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.SetPermissionMode("bypass")),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => Task.CompletedTask, CancellationToken.None,
            _ => PermissionMode.Auto);

        Assert.Equal(0, exitCode);
        Assert.Equal("{\"type\":\"permission_mode_changed\",\"mode\":\"auto\"}\n", stdout.ToString());
    }

    [Fact]
    public async Task SetPermissionMode_UnknownMode_EmitsErrorWithValidList() {
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.SetPermissionMode("warp-drive")),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => Task.CompletedTask, CancellationToken.None,
            _ => null);

        Assert.Equal(0, exitCode);
        var errorLine = stdout.ToString().Split('\n').Single(l => l.Contains("\"error\""));
        Assert.Contains("warp-drive", errorLine);
        Assert.Contains("plan, auto, ask, bypass, unattended", errorLine);
        Assert.Contains("disableBypassPermissionsMode", errorLine);
    }

    [Fact]
    public async Task SetPermissionMode_WithoutApplier_EmitsErrorInductive() {
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.SetPermissionMode("plan")),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(0, exitCode);
        var errorLine = stdout.ToString().Split('\n').Single(l => l.Contains("\"error\""));
        Assert.Contains("引擎未提供权限系统", errorLine);
        Assert.Contains("plan, auto, ask, bypass, unattended", errorLine);
    }

    /// <summary>submit 带图片附件（TASK066 板块 G G4）— 执行器收到降级投影输入：文本 + 空行 +
    /// 逐附件 [Image #N: filename (mediaType)] 引用段（与进程内直连版 EngineTurnClient.
    /// ProjectImageAttachments 同一降级语义 — 引擎回合链 string-only，base64 不内嵌）。</summary>
    [Fact]
    public async Task Submit_WithImages_ExecutorReceivesProjectedInput() {
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.Submit("看这张图",
                [
                    new CliBridge.BridgeImageAttachment("aGk=", "image/png", "a.png"),
                    new CliBridge.BridgeImageAttachment("eQ==", "image/jpeg", "b.jpg"),
                ])),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => {
                Assert.Equal("看这张图\n\n[Image #1: a.png (image/png)]\n[Image #2: b.jpg (image/jpeg)]", input);
                return Task.CompletedTask;
            }, CancellationToken.None);

        Assert.Equal(0, exitCode);
        Assert.Contains("turn_completed", stdout.ToString());
    }

    /// <summary>submit 空文本 + 图片 — 投影段兜底非空（TUI 剥离 [Image #N] 占位后空文本场景，
    /// 附件即提交内容 — 对齐 EngineTurnClient 投影同一兜底分支）。</summary>
    [Fact]
    public async Task Submit_EmptyTextWithImages_ProjectsSummaryOnly() {
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.Submit("",
                [new CliBridge.BridgeImageAttachment("aGk=", "image/png", "shot.png")])),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => {
                Assert.Equal("[Image #1: shot.png (image/png)]", input);
                return Task.CompletedTask;
            }, CancellationToken.None);

        Assert.Equal(0, exitCode);
    }

    /// <summary>submit 空图片数组 — 投影零改动（执行器收原文；null/空附件等价无附件提交）。</summary>
    [Fact]
    public async Task Submit_EmptyImages_ExecutorReceivesTextAsIs() {
        using var stdin = new StringReader(string.Join('\n',
            "{\"type\":\"submit\",\"text\":\"纯文本\",\"images\":[]}",
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => {
                Assert.Equal("纯文本", input);
                return Task.CompletedTask;
            }, CancellationToken.None);

        Assert.Equal(0, exitCode);
    }

    /// <summary>旧 TUI（G4 前）不输出 images 字段 — 执行器收原文（Images=null 投影零改动，旧客户端零破坏）。</summary>
    [Fact]
    public async Task Submit_LegacyWithoutImages_ExecutorReceivesTextAsIs() {
        using var stdin = new StringReader(string.Join('\n',
            "{\"type\":\"submit\",\"text\":\"legacy\"}",
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => {
                Assert.Equal("legacy", input);
                return Task.CompletedTask;
            }, CancellationToken.None);

        Assert.Equal(0, exitCode);
    }

    /// <summary>stop_task 分派（M8-8 后续）— 泵停止 fork 任务：CancelForkAsync 被调 +
    /// cancelled 终态 background_task 事件行回推（请求循环不等待 — fire-and-forget 后立即处理 quit）。</summary>
    [Fact]
    public async Task StopTask_DispatchesToPump_EmitsCancelledBackgroundTask() {
        var forkManager = new Mock<IForkSubAgentManager>();
        forkManager.Setup(m => m.CancelForkAsync(ForkId.From("fork-123"), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable();
        await using var pump = new BackgroundTaskEventPump(forkManager.Object, teammateExecutor: null);
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.StopTask("fork", TaskId.From("fork-123"))),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => Task.CompletedTask, CancellationToken.None,
            backgroundPump: pump);

        Assert.Equal(0, exitCode);
        forkManager.VerifyAll();
        Assert.Contains("\"type\":\"background_task\",\"kind\":\"fork\",\"taskId\":\"fork-123\",\"description\":\"\",\"state\":\"cancelled\"", stdout.ToString());
    }
    /// <summary>stop_task 泵未注入（引擎无后台能力）— 静默跳过不中断循环（面板无条目，请求实际不可达）。</summary>
    [Fact]
    public async Task StopTask_WithoutPump_SkipsSilently() {
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(new CliBridge.BridgeRequest.StopTask("fork", TaskId.From("fork-404"))),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stdout.ToString());
    }

    // === ADR 0150: 流水号/ACK 回函确认 ===

    [Fact]
    public async Task Submit_WithSeq_EmitsEventsWithAckSeq() {
        var req = new CliBridge.BridgeRequest.Submit("你好") { Seq = 42, QueryId = QueryId.From("q-1") };
        using var stdin = new StringReader(WriteRequest(req) + "\n");
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => {
                consumer.OnText("回复");
                consumer.OnDone(null, null);
                return Task.CompletedTask;
            }, CancellationToken.None);

        Assert.Equal(0, exitCode);
        var output = stdout.ToString();
        Assert.Contains("\"ackSeq\":42", output);
        Assert.Contains("{\"type\":\"turn_started\",\"ackSeq\":42,\"queryId\":\"q-1\"}", output);
        Assert.Contains("{\"type\":\"turn_completed\",\"ackSeq\":42,\"queryId\":\"q-1\"}", output);
    }

    [Fact]
    public async Task ExecutorThrows_WithSeq_EmitsErrorAndTurnCompletedWithAckSeq() {
        var req = new CliBridge.BridgeRequest.Submit("触发异常") { Seq = 99 };
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(req),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => throw new InvalidOperationException("LLM 连接失败"),
            CancellationToken.None);

        Assert.Equal(0, exitCode);
        var output = stdout.ToString();
        Assert.Contains("\"ackSeq\":99", output);
        Assert.Contains("\"type\":\"error\"", output);
        Assert.Contains("LLM 连接失败", output);
        Assert.Contains("\"type\":\"turn_completed\"", output);
    }

    [Fact]
    public async Task SetPermissionMode_WithSeq_EmitsPermissionModeChangedWithAckSeq() {
        var req = new CliBridge.BridgeRequest.SetPermissionMode("auto") { Seq = 7 };
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(req),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => Task.CompletedTask, CancellationToken.None,
            mode => mode == "auto" ? PermissionMode.Auto : null);

        Assert.Equal(0, exitCode);
        var output = stdout.ToString();
        Assert.Contains("\"ackSeq\":7", output);
        Assert.Contains("\"type\":\"permission_mode_changed\"", output);
    }

    [Fact]
    public async Task DuplicateSubmit_WithSameSeq_IsIdempotent() {
        var req1 = new CliBridge.BridgeRequest.Submit("第一回合") { Seq = 1 };
        var req2 = new CliBridge.BridgeRequest.Submit("重复提交") { Seq = 1 };
        using var stdin = new StringReader(string.Join('\n',
            WriteRequest(req1),
            WriteRequest(req2),
            WriteRequest(new CliBridge.BridgeRequest.Quit())));
        await using var stdout = new StringWriter();

        var exitCode = await BridgeServeLoop.RunAsync(stdin, stdout, new StringWriter(),
            (input, consumer, ct) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(0, exitCode);
        var output = stdout.ToString();
        // 第二个相同 seq 的 submit 被幂等拒绝（重复提交 或 回合进行中）
        Assert.Contains("\"ackSeq\":1", output);
    }
}
