namespace MockServer.E2E.Tests;

/// <summary>
/// E2E 覆盖测试基类 — 提供共享的脚本运行、日志、断言辅助方法
/// 拆分自原 CoverageExpansionTests，供 10+ 个独立测试类继承以启用 xUnit 集合并行
/// </summary>
[Trait("Category", "Integration")]
public abstract class CoverageTestBase : IAsyncLifetime {
    protected readonly ITestOutputHelper Output;
    protected readonly ILoggerFactory LoggerFactory;
    protected readonly MockServerSharedFixture? SharedFixture;

    /// <summary>重试间隔 — 固定1s,不递增,防CI雪崩</summary>
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);

    protected CoverageTestBase(ITestOutputHelper output, MockServerSharedFixture? sharedFixture = null) {
        Output = output;
        SharedFixture = sharedFixture;
        LoggerFactory = Microsoft.Extensions.Logging.LoggerFactory.Create(builder => {
            builder.AddConsole();
            builder.SetMinimumLevel(LogLevel.Information);
        });
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() {
        LoggerFactory.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 运行对话脚本并验证所有断言通过
    /// 全局超时 60s，防止 jcc.exe 卡死导致整个测试套件挂起
    /// 偶发性失败自动重试16次（AGENTS 规范：flaky 根治重试16次）
    /// </summary>
    protected async Task RunScriptAsync(ConversationScript script, VendorKind provider = VendorKind.OpenAi) {
        ValidateScriptMode(script);
        await RunScriptWithRetryAsync(script, provider, maxAttempts: 16).ConfigureAwait(true);
    }

    /// <summary>
    /// 校验脚本模式不变量 — Mode 现为计算属性，此方法断言推断逻辑正确。
    /// 不变量1: 单轮(Turns.Count==1) → NonInteractive
    /// 不变量2: 多轮(Turns.Count>1) → Interactive
    /// 如果此处抛异常，说明 ConversationScript.Mode 计算属性推断逻辑有 bug。
    /// </summary>
    private static void ValidateScriptMode(ConversationScript script) {
        if (script.Turns.Count == 1 && script.Mode != ConversationMode.NonInteractive) {
            throw new InvalidOperationException(
                $"[GEN036] 不变量违反: 单轮脚本(Turns.Count==1)的 Mode 应为 NonInteractive，实际为 {script.Mode}。" +
                $"脚本: {script.Name}。请检查 ConversationScript.Mode 计算属性推断逻辑。");
        }

        if (script.Turns.Count > 1 && script.Mode != ConversationMode.Interactive) {
            throw new InvalidOperationException(
                $"[GEN037] 不变量违反: 多轮脚本(Turns.Count>1)的 Mode 应为 Interactive，实际为 {script.Mode}。" +
                $"脚本: {script.Name}。多轮脚本必须用 Interactive 模式，NonInteractive 只处理第一轮。" +
                $"请检查 ConversationScript.Mode 计算属性推断逻辑。");
        }
    }

    private async Task RunScriptWithRetryAsync(ConversationScript script, VendorKind provider, int maxAttempts) {
        // 重试预算是硬约束: 16 次 × 每次 60s 超时 = 单测最坏 16 分钟。
        // 管线挂死那个故障(EF003 "Pipeline did not produce result")恰好走超时分支,
        // 于是每个测试都吃满 16 次重试,整套 E2E 从分钟级变成小时级 —— 16 核只有 1 核在跑。
        // 这里保留"重试 16 次"的规范语义,但加两道闸:
        //   闸1: 总墙钟预算(默认 180s,可用 JCC_E2E_RETRY_BUDGET_SECONDS 调)
        //   闸2: 连续 DeterministicFailureStreak 次失败签名完全相同 → 判定确定性故障,立即失败
        var budget = ResolveRetryBudget();
        var startedAt = Stopwatch.StartNew();
        var lastSignature = string.Empty;
        var streak = 0;

        for (var attempt = 1; attempt <= maxAttempts; attempt++) {
            if (attempt > 1 && startedAt.Elapsed >= budget) {
                throw new TimeoutException(
                    $"[GEN035] 重试预算耗尽({budget.TotalSeconds:F0}s/{attempt - 1}次尝试): {script.Name} (provider={provider})，最后一次失败: {lastSignature}");
            }

            var sw = Stopwatch.StartNew();
            var runner = new DualRoleConversationRunner(
                LoggerFactory.CreateLogger<DualRoleConversationRunner>(), sharedFixture: SharedFixture);

            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try {
                var result = await runner.RunAsync(script, provider, timeoutCts.Token).ConfigureAwait(true);
                sw.Stop();

                LogResult(result, sw.Elapsed);
                LogComponentCoverage(result);

                if (result.AllPassed)
                    return;

                var signature = BuildFailureSignature(result);
                streak = signature == lastSignature ? streak + 1 : 1;
                lastSignature = signature;

                if (attempt < maxAttempts) {
                    if (streak >= DeterministicFailureStreak) {
                        throw new InvalidOperationException(
                            $"[GEN045] 连续 {streak} 次失败完全一致,判定为确定性故障,不再重试: {script.Name} (provider={provider})。失败: {FormatFailures(result)}");
                    }
                    Output.WriteLine($"[Coverage] ⚠ 第{attempt}次尝试失败，自动重试: {script.Name} (provider={provider})");
                    await Task.Delay(RetryInterval).ConfigureAwait(true);
                    continue;
                }

                result.AllPassed.Should().BeTrue(
                    $"所有断言应通过。失败: {FormatFailures(result)}");
            } catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested) {
                sw.Stop();
                if (attempt < maxAttempts) {
                    streak = lastSignature == "timeout>60s" ? streak + 1 : 1;
                    lastSignature = "timeout>60s";
                    if (streak >= DeterministicFailureStreak) {
                        throw new TimeoutException(
                            $"[GEN035] 连续 {streak} 次超时(>60s),判定为确定性挂起,不再重试: {script.Name} (provider={provider})");
                    }
                    Output.WriteLine($"[Coverage] ⚠ 第{attempt}次尝试超时(>60s)，自动重试: {script.Name} (provider={provider})");
                    await Task.Delay(RetryInterval).ConfigureAwait(true);
                    continue;
                }
                throw new TimeoutException($"[GEN035] 测试超时(>60s): {script.Name} (provider={provider})");
            } catch (OperationCanceledException) when (!timeoutCts.IsCancellationRequested && attempt < maxAttempts) {
                sw.Stop();
                Output.WriteLine($"[Coverage] ⚠ 第{attempt}次尝试被内层取消(如MockServer就绪超时)，自动重试: {script.Name} (provider={provider})");
                await Task.Delay(RetryInterval).ConfigureAwait(true);
                continue;
            } catch (TimeoutException ex) when (attempt < maxAttempts) {
                sw.Stop();
                streak = lastSignature == "timeout" ? streak + 1 : 1;
                lastSignature = "timeout";
                if (streak >= DeterministicFailureStreak) {
                    throw new TimeoutException(
                        $"[GEN035] 连续 {streak} 次超时,判定为确定性故障,不再重试: {script.Name} (provider={provider})，原因: {ex.Message}");
                }
                Output.WriteLine($"[Coverage] ⚠ 第{attempt}次尝试超时，自动重试: {script.Name} (provider={provider})，原因: {ex.Message}");
                await Task.Delay(RetryInterval).ConfigureAwait(true);
                continue;
            } catch (InvalidOperationException ex) when (IsRetryableProcessFailure(ex) && attempt < maxAttempts) {
                sw.Stop();
                Output.WriteLine($"[Coverage] ⚠ 第{attempt}次尝试进程暂时失败，自动重试: {script.Name} (provider={provider})，原因: {ex.Message}");
                await Task.Delay(RetryInterval).ConfigureAwait(true);
                continue;
            } finally {
                await runner.DisposeAsync().ConfigureAwait(true);
            }
        }
    }

    /// <summary>连续多少次"失败签名完全相同"就判定确定性故障 — 3 次足够区分抖动与必现</summary>
    private const int DeterministicFailureStreak = 3;

    /// <summary>重试总预算 — 默认 180s,CI 可用 JCC_E2E_RETRY_BUDGET_SECONDS 覆盖</summary>
    private static TimeSpan ResolveRetryBudget() {
        var env = Environment.GetEnvironmentVariable("JCC_E2E_RETRY_BUDGET_SECONDS");
        return int.TryParse(env, out var seconds) && seconds > 0
            ? TimeSpan.FromSeconds(seconds)
            : TimeSpan.FromSeconds(180);
    }

    /// <summary>失败签名 — 断言失败取(类型|期望|描述),用于识别"每次挂得一模一样"的确定性故障</summary>
    private static string BuildFailureSignature(ConversationResult result) {
        var failed = result.AssertResults.Where(a => !a.IsPassed)
            .Select(a => $"{a.Type}|{a.Expected}|{a.Description}")
            .OrderBy(s => s, StringComparer.Ordinal);
        var signature = string.Join(";", failed);
        return signature.Length == 0 ? "empty-failure" : signature;
    }

    /// <summary>仅重试已知的进程无输出或就绪超时，配置与脚本错误保持立即失败。</summary>
    internal static bool IsRetryableProcessFailure(InvalidOperationException exception) =>
        exception.Message.StartsWith("[GEN019]", StringComparison.Ordinal)
        || exception.Message.StartsWith("[GEN027]", StringComparison.Ordinal)
        || exception.Message.StartsWith("[GEN028]", StringComparison.Ordinal)
        || exception.Message.StartsWith("[GEN030]", StringComparison.Ordinal);

    /// <summary>
    /// 从 stderr 输出中解析 [STEP] 和 [Timing] 行，记录组件 ✓ 验证和计时
    /// </summary>
    private void LogComponentCoverage(ConversationResult result) {
        if (string.IsNullOrWhiteSpace(result.StderrOutput)) {
            Output.WriteLine("[Coverage] ⚠ 无 stderr 输出，无法进行组件验证");
            return;
        }

        var steps = new List<string>();
        var timings = new List<string>();

        foreach (var line in result.StderrOutput.Split('\n')) {
            var trimmed = line.TrimEnd('\r');
            if (trimmed.Contains("[STEP]", StringComparison.Ordinal)) {
                steps.Add(trimmed);
            }
            if (trimmed.Contains("[Timing]", StringComparison.Ordinal)) {
                timings.Add(trimmed);
            }
        }

        if (steps.Count > 0) {
            Output.WriteLine($"[Coverage] ✅ 组件验证 ({steps.Count} 个组件):");
            foreach (var step in steps.OrderBy(s => s)) {
                Output.WriteLine($"  ✓ {step.Trim()}");
            }
        } else {
            Output.WriteLine("[Coverage] ⚠ 未发现 [STEP] 组件标记");
        }

        if (timings.Count > 0) {
            Output.WriteLine($"[Coverage] ⏱ 计时记录 ({timings.Count} 条):");
            foreach (var timing in timings.OrderBy(t => t)) {
                Output.WriteLine($"  ⏱ {timing.Trim()}");
            }
        }
    }

    private void LogResult(ConversationResult result, TimeSpan elapsed) {
        Output.WriteLine($"[Coverage] 脚本: {result.ScriptName}");
        Output.WriteLine($"[Coverage] 轮次数: {result.TurnRecords.Count}");
        Output.WriteLine($"[Coverage] 耗时: {elapsed.TotalMilliseconds:F1}ms");
        Output.WriteLine($"[Coverage] 断言: {result.AssertResults.Count(a => a.IsPassed)} 通过 / {result.AssertResults.Count(a => !a.IsPassed)} 失败");

        var hasFailures = result.AssertResults.Any(a => !a.IsPassed);

        foreach (var turn in result.TurnRecords) {
            Output.WriteLine($"--- Turn: UserInput=\"{turn.UserInput}\"");
            Output.WriteLine($"    ToolCalls: {turn.ToolCalls.Count}");

            foreach (var tc in turn.ToolCalls) {
                var status = tc.IsSuccess ? "OK" : "FAIL";
                var resultPreview = tc.Result.Length > 200 ? tc.Result[..200] + "..." : tc.Result;
                Output.WriteLine($"    [{status}] {tc.ToolName}: {resultPreview}");
            }

            var respPreview = turn.AssistantResponse.Length > 100
                ? turn.AssistantResponse[..100] + "..."
                : turn.AssistantResponse;
            Output.WriteLine($"    AssistantResponse: {respPreview}");
            Output.WriteLine($"    Errors: {turn.Errors.Count}");

            if (turn.Errors.Count > 0) {
                foreach (var err in turn.Errors.Take(10)) {
                    var errPreview = err.Length > 300 ? err[..300] + "..." : err;
                    Output.WriteLine($"    ERROR: {errPreview}");
                }
            }
        }

        foreach (var assert in result.AssertResults.Where(a => !a.IsPassed)) {
            var actual = string.IsNullOrWhiteSpace(assert.ActualValue) ? "" : $" Actual=\"{Truncate(assert.ActualValue, 200)}\"";
            Output.WriteLine($"FAIL: {assert.Type} Expected=\"{assert.Expected}\"{actual} Desc=\"{assert.Description}\"");
        }

        if (!string.IsNullOrWhiteSpace(result.StderrOutput)) {
            var stderrLines = result.StderrOutput.Split('\n')
                .Where(l => l.Contains("DIAG") || l.Contains("StreamingFallback") || l.Contains("Enabled"))
                .Take(20).ToList();
            if (stderrLines.Count > 0) {
                Output.WriteLine($"[Coverage] DIAG stderr:");
                foreach (var line in stderrLines)
                    Output.WriteLine($"  {line.TrimEnd('\r')}");
            }
        }

        if (hasFailures) {
            Output.WriteLine("[Coverage] === 诊断: RawOutput 片段 ===");
            foreach (var turn in result.TurnRecords) {
                if (turn.RawOutput.Length > 0) {
                    var rawPreview = turn.RawOutput.Length > 2000 ? turn.RawOutput[..2000] + "..." : turn.RawOutput;
                    Output.WriteLine($"--- Turn RawOutput (len={turn.RawOutput.Length}):");
                    Output.WriteLine(rawPreview);
                }
            }

            if (!string.IsNullOrWhiteSpace(result.StderrOutput)) {
                var stderrPreview = result.StderrOutput.Length > 2000 ? result.StderrOutput[..2000] + "..." : result.StderrOutput;
                Output.WriteLine($"--- StderrOutput (len={result.StderrOutput.Length}):");
                Output.WriteLine(stderrPreview);
            }
        }
    }

    private static string Truncate(string s, int maxLen) =>
        string.IsNullOrEmpty(s) ? s : s.Length <= maxLen ? s : s[..maxLen] + "...";

    /// <summary>
    /// 运行对话脚本并返回结果（含前缀缓存分析）— 用于缓存稳定性验证
    /// 全局超时 60s，偶发性失败自动重试16次（AGENTS 规范：flaky 根治重试16次）
    /// </summary>
    protected async Task<ConversationResult> RunScriptWithCacheAnalysisAsync(ConversationScript script, VendorKind provider = VendorKind.OpenAi) {
        ValidateScriptMode(script);
        return await RunScriptWithCacheAnalysisRetryAsync(script, provider, maxAttempts: 16).ConfigureAwait(true);
    }

    private async Task<ConversationResult> RunScriptWithCacheAnalysisRetryAsync(ConversationScript script, VendorKind provider, int maxAttempts) {
        for (var attempt = 1; attempt <= maxAttempts; attempt++) {
            var runner = new DualRoleConversationRunner(
                LoggerFactory.CreateLogger<DualRoleConversationRunner>(), sharedFixture: SharedFixture);

            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try {
                var result = await runner.RunAsync(script, provider, timeoutCts.Token).ConfigureAwait(true);

                LogResult(result, TimeSpan.Zero);

                if (result.AllPassed)
                    return result;

                if (attempt < maxAttempts) {
                    Output.WriteLine($"[Coverage] ⚠ 第{attempt}次尝试失败，自动重试: {script.Name} (provider={provider})");
                    await Task.Delay(RetryInterval).ConfigureAwait(true);
                    continue;
                }

                result.AllPassed.Should().BeTrue($"所有断言应通过。失败: {FormatFailures(result)}");
                return result;
            } catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested) {
                if (attempt < maxAttempts) {
                    Output.WriteLine($"[Coverage] ⚠ 第{attempt}次尝试超时(>60s)，自动重试: {script.Name} (provider={provider})");
                    await Task.Delay(RetryInterval).ConfigureAwait(true);
                    continue;
                }
                throw new TimeoutException($"[GEN035] 测试超时(>60s): {script.Name} (provider={provider})");
            } catch (OperationCanceledException) when (!timeoutCts.IsCancellationRequested && attempt < maxAttempts) {
                Output.WriteLine($"[Coverage] ⚠ 第{attempt}次尝试被内层取消(如MockServer就绪超时)，自动重试: {script.Name} (provider={provider})");
                await Task.Delay(RetryInterval).ConfigureAwait(true);
                continue;
            } catch (TimeoutException ex) when (attempt < maxAttempts) {
                Output.WriteLine($"[Coverage] ⚠ 第{attempt}次尝试超时，自动重试: {script.Name} (provider={provider})，原因: {ex.Message}");
                await Task.Delay(RetryInterval).ConfigureAwait(true);
                continue;
            } catch (InvalidOperationException ex) when (IsRetryableProcessFailure(ex) && attempt < maxAttempts) {
                Output.WriteLine($"[Coverage] ⚠ 第{attempt}次尝试进程暂时失败，自动重试: {script.Name} (provider={provider})，原因: {ex.Message}");
                await Task.Delay(RetryInterval).ConfigureAwait(true);
                continue;
            } finally {
                await runner.DisposeAsync().ConfigureAwait(true);
            }
        }

        throw new InvalidOperationException("[GEN038] [E2E010] 不应到达此处");
    }

    /// <summary>格式化前缀缓存失效信息</summary>
    protected static string FormatCacheBreaks(PrefixCacheAnalysis analysis) {
        if (analysis.Breaks.Count == 0) return "(无)";
        return string.Join("; ", analysis.Breaks.Select(b =>
            $"Turn{b.FromTurn}->Turn{b.ToTurn}: {b.Reason}"));
    }

    private static string FormatFailures(ConversationResult result) {
        var failures = result.AssertResults.Where(a => !a.IsPassed).ToList();
        if (failures.Count == 0) return "(无)";
        return string.Join("; ", failures.Select(f => {
            var actual = string.IsNullOrWhiteSpace(f.ActualValue) ? "" : $", Actual=\"{Truncate(f.ActualValue, 100)}\"";
            return $"{f.Type}: Expected=\"{f.Expected}\"{actual} Desc=\"{f.Description}\"";
        }));
    }
}
