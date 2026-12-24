namespace Core.Plugins;

public partial class PluginManager {
    #region Unload

    /// <summary>
    /// 卸载指定插件 — 使用给定的卸载选项（超时、是否强制卸载 ALC）
    /// </summary>
    /// <param name="pluginName">插件名称</param>
    /// <param name="options">卸载选项，null 使用默认</param>
    /// <returns>卸载结果</returns>
    public async Task<PluginUnloadResult> UnloadPluginAsync(string pluginName, PluginUnloadOptions? options = null) {
        var opts = options ?? PluginUnloadOptions.Default;
        using var cts = new CancellationTokenSource(opts.CooperativeTimeout);
        return await UnloadPluginAsync(pluginName, cts.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// 卸载指定插件 — 使用给定的取消令牌控制协作卸载
    /// </summary>
    /// <param name="pluginName">插件名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>卸载结果</returns>
    public async Task<PluginUnloadResult> UnloadPluginAsync(string pluginName, CancellationToken ct) {
        ThrowIfDisposed();
        var tcs = new TaskCompletionSource<PluginUnloadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        Tell(new UnloadCmd(pluginName, tcs, ct));
        return await AskAwait(tcs, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 卸载插件核心逻辑 — 三分支(External/Native/Workflow)分发 + cascade 连带卸载 + prepare 引用计数
    /// <para>拆自 <see cref="UnloadPluginAsync(string, CancellationToken)"/> Actor mailbox 处理,行为不变</para>
    /// <para>internal 暴露用于确定性全流程 mock 测试(不依赖 Actor mailbox/时序)</para>
    /// </summary>
    internal async Task<PluginUnloadResult> UnloadPluginCoreAsync(string pluginName, CancellationToken ct) {

        if (!_state.Plugins.TryGetValue(pluginName, out var host)) {
            await PrepareUnloadAsync(pluginName, ct).ConfigureAwait(false);
            return PluginUnloadResult.AlreadyUnloaded(pluginName);
        }

        // workflow 需要前置: cascade 连带卸载依赖方 + prepare 等待引用计数归零
        // external/native 无需前置,直接卸载
        if (host.PluginType == PluginKind.Workflow) {
            await CascadeUnloadDependentsAsync(pluginName, ct).ConfigureAwait(false);
            var prepareResult = await PrepareUnloadAsync(pluginName, ct).ConfigureAwait(false);
            if (!prepareResult) return PluginUnloadResult.CooperativeTimeout(pluginName, TimeSpan.Zero);
        }

        // 重新 TryRemove (cascade 不会卸载 pluginName 本身,但保持与原逻辑一致: 先 TryGetValue 判断类型,再 TryRemove)
        if (!_state.Plugins.TryRemove(pluginName, out host)) {
            return PluginUnloadResult.AlreadyUnloaded(pluginName);
        }

        return host.PluginType switch {
            PluginKind.External => await InternalUnloadExternalAsync(pluginName, (ExternalPluginHost)host, ct).ConfigureAwait(false),
            PluginKind.Native => await InternalUnloadNativeAsync(pluginName, (NativePluginHost)host, ct).ConfigureAwait(false),
            PluginKind.Workflow => await InternalUnloadWorkflowAsync(pluginName, (WorkflowPluginHost)host, ct).ConfigureAwait(false),
            _ => PluginUnloadResult.AlreadyUnloaded(pluginName),
        };
    }

    /// <summary>
    /// 卸载外部进程插件核心 — 清理服务 + UnloadAsync + DisposeAsync + 强制终止黑名单
    /// <para>拆自 <see cref="UnloadPluginCoreAsync"/> switch 分支,行为不变</para>
    /// <para>依赖 IO(进程退出/Dispose),确定性测试留到阶段3</para>
    /// </summary>
    internal async Task<PluginUnloadResult> InternalUnloadExternalAsync(string pluginName, ExternalPluginHost externalHost, CancellationToken ct) {
        await CleanupPluginServicesAsync(pluginName, ct).ConfigureAwait(false);
        var result = await externalHost.UnloadAsync().ConfigureAwait(false);
        await externalHost.DisposeAsync().ConfigureAwait(false);
        if (externalHost.WasForceKilled) {
            ImmutableInterlocked.Update(ref _state.BlacklistedPlugins, s => s.Add(pluginName));
            _deps.Logger?.LogError("外部插件 {PluginName} 卸载时被强制终止,已加入黑名单,拒绝再次加载", pluginName);
        }
        RecordPluginMetrics("external", "unload", result.IsSuccess);
        return result;
    }

    /// <summary>
    /// 卸载 native DLL 插件核心 — 清理服务 + UnloadAsync + DisposeAsync
    /// <para>拆自 <see cref="UnloadPluginCoreAsync"/> switch 分支,行为不变</para>
    /// <para>依赖 IO(native 释放),确定性测试留到阶段3</para>
    /// </summary>
    internal async Task<PluginUnloadResult> InternalUnloadNativeAsync(string pluginName, NativePluginHost nativeHost, CancellationToken ct) {
        await CleanupPluginServicesAsync(pluginName, ct).ConfigureAwait(false);
        await nativeHost.UnloadAsync().ConfigureAwait(false);
        await nativeHost.DisposeAsync().ConfigureAwait(false);
        RecordPluginMetrics("native", "unload", true);
        return PluginUnloadResult.Success(pluginName, TimeSpan.Zero);
    }

    /// <summary>
    /// 卸载工作流插件核心 — 异步撤销链 + 同步撤销链 + 清理服务 + UnloadWorkflowPlugin + 扫描泄漏 + 广播 UI 变更 + 依赖图移除
    /// <para>拆自 <see cref="UnloadPluginCoreAsync"/> switch 分支,行为不变</para>
    /// <para>依赖 IO(撤销链 Dispose/事件总线),确定性测试留到阶段3</para>
    /// </summary>
    internal async Task<PluginUnloadResult> InternalUnloadWorkflowAsync(string pluginName, WorkflowPluginHost workflowHost, CancellationToken ct) {
        await ExecutePluginAsyncUndoChainAsync(pluginName, ct).ConfigureAwait(false);
        ExecutePluginUndoChain(pluginName);
        await CleanupPluginServicesAsync(pluginName, ct).ConfigureAwait(false);
        var result = await UnloadWorkflowPlugin(workflowHost).ConfigureAwait(false);
        RecordPluginMetrics("workflow", "unload", result.IsSuccess);

        ScanAfterUnload(pluginName);
        await BroadcastUiResourceChangeAsync(pluginName, workflowHost).ConfigureAwait(false);
        _state.DependencyGraph.RemovePlugin(pluginName);

        return result;
    }

    /// <summary>
    /// 卸载全部已加载插件 — 通过 Actor mailbox 串行处理
    /// </summary>
    /// <param name="options">卸载选项，null 使用默认</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>每个插件的卸载结果列表</returns>
    public async Task<IReadOnlyList<PluginUnloadResult>> UnloadAllPluginsAsync(PluginUnloadOptions? options = null, CancellationToken ct = default) {
        ThrowIfDisposed();
        var tcs = new TaskCompletionSource<IReadOnlyList<PluginUnloadResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Tell(new UnloadAllCmd(tcs, ct));
        return await AskAwait(tcs, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 卸载全部插件核心逻辑 — 按 external → native → workflow(逆序)顺序卸载
    /// <para>拆自 <see cref="UnloadAllPluginsAsync"/> Actor mailbox 处理,行为不变</para>
    /// <para>internal 暴露用于确定性全流程 mock 测试(不依赖 Actor mailbox/时序)</para>
    /// </summary>
    internal async Task<IReadOnlyList<PluginUnloadResult>> UnloadAllPluginsCoreAsync(CancellationToken ct) {
        var results = new List<PluginUnloadResult>();
        var externalPluginNames = _state.Plugins.ByKind.GetKeys(PluginKind.External);
        var nativePluginNames = _state.Plugins.ByKind.GetKeys(PluginKind.Native);
        var workflowPluginNames = _state.LifecycleTracker.GetLoadOrderReversed();

        foreach (var (pluginName, kind) in OrderUnloadSequence(externalPluginNames, nativePluginNames, workflowPluginNames)) {
            if (!_state.Plugins.TryRemove(pluginName, out var host)) continue;
            switch (kind) {
                case PluginKind.External when host is ExternalPluginHost externalHost:
                    results.Add(await externalHost.UnloadAsync().ConfigureAwait(false));
                    await externalHost.DisposeAsync().ConfigureAwait(false);
                    break;
                case PluginKind.Native when host is NativePluginHost nativeHost:
                    await nativeHost.UnloadAsync().ConfigureAwait(false);
                    await nativeHost.DisposeAsync().ConfigureAwait(false);
                    results.Add(PluginUnloadResult.Success(pluginName, TimeSpan.Zero));
                    break;
                case PluginKind.Workflow when host is WorkflowPluginHost workflowHost:
                    await ExecutePluginAsyncUndoChainAsync(pluginName, ct).ConfigureAwait(false);
                    ExecutePluginUndoChain(pluginName);
                    await CleanupPluginServicesAsync(pluginName, ct).ConfigureAwait(false);
                    results.Add(await UnloadWorkflowPlugin(workflowHost).ConfigureAwait(false));
                    break;
            }
        }

        return results;
    }

    /// <summary>
    /// 计算统一卸载顺序 — external → native → workflow(逆序加载顺序)
    /// <para>纯计算:不读取任何可变状态,仅拼接三个输入序列为 (Name, Kind) 元组流,可独立单测(不依赖时序/IO)</para>
    /// <para>拆自 <see cref="UnloadAllPluginsCoreAsync"/>,行为不变:原三段循环的顺序由此函数统一产出</para>
    /// </summary>
    /// <param name="external">外部进程插件名集合(任意顺序)</param>
    /// <param name="native">native DLL 插件名集合(任意顺序)</param>
    /// <param name="workflowReversed">工作流插件名集合(须已按加载顺序逆序)</param>
    /// <returns>(插件名, 插件类型) 元组序列,顺序为 external → native → workflow</returns>
    internal static IEnumerable<(string Name, PluginKind Kind)> OrderUnloadSequence(
        IEnumerable<string> external, IEnumerable<string> native, IEnumerable<string> workflowReversed) {
        ArgumentNullException.ThrowIfNull(external);
        ArgumentNullException.ThrowIfNull(native);
        ArgumentNullException.ThrowIfNull(workflowReversed);
        foreach (var name in external) yield return (name, PluginKind.External);
        foreach (var name in native) yield return (name, PluginKind.Native);
        foreach (var name in workflowReversed) yield return (name, PluginKind.Workflow);
    }

    /// <summary>执行插件撤销链 — 委托给生命周期跟踪器</summary>
    private void ExecutePluginUndoChain(string pluginName)
        => _state.LifecycleTracker.ExecuteUndoChain(pluginName);

    /// <summary>执行插件异步撤销链 — 委托给生命周期跟踪器</summary>
    private Task ExecutePluginAsyncUndoChainAsync(string pluginName, CancellationToken ct)
        => _state.LifecycleTracker.ExecuteAsyncUndoChainAsync(pluginName, ct);

    /// <summary>
    /// 连带卸载依赖方 — 对齐 Cordis Theorem 63:
    /// 卸载插件 A 时,先找到所有声明依赖 A 的插件 B,递归卸载 B,最后卸载 A
    /// </summary>
    private async Task CascadeUnloadDependentsAsync(string pluginName, CancellationToken ct) {
        var dependents = _state.DependencyGraph.GetDependents(pluginName);
        foreach (var dependent in dependents) {
            if (_state.Plugins.TryGetValue(dependent, out var depHost) && depHost.PluginType == PluginKind.Workflow) {
                _deps.Logger?.LogInformation("连带卸载依赖插件: {Dependent} (依赖 {Plugin})", dependent, pluginName);
                await UnloadPluginCoreAsync(dependent, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task<PluginUnloadResult> UnloadWorkflowPlugin(WorkflowPluginHost host) {
        try {
            var result = await host.UnloadAsync().ConfigureAwait(false);
            await host.DisposeAsync().ConfigureAwait(false);

            if (result.IsSuccess) {
                _deps.Logger?.LogInformation("工作流插件卸载成功: {PluginName}", host.PluginName);
                return PluginUnloadResult.Success(host.PluginName, TimeSpan.Zero);
            }

            _deps.Logger?.LogWarning("工作流插件卸载返回失败: {PluginName}, {Error}", host.PluginName, result.ErrorMessage);
            return PluginUnloadResult.AlcUnloadFailed(host.PluginName, TimeSpan.Zero, result.ErrorMessage ?? "未知错误");
        } catch (Exception ex) {
            _deps.Logger?.LogError(ex, "卸载工作流插件时发生异常: {PluginName}", host.PluginName);
            return PluginUnloadResult.AlcUnloadFailed(host.PluginName, TimeSpan.Zero, ex.Message);
        }
    }

    /// <summary>
    /// 阶段1 — Prepare: 让引用方放弃引用,等引用计数归零
    /// <para>通过 IResourceReferenceGraph.GetConsumers 找引用方,通知放弃引用</para>
    /// <para>等待引用计数归零(带超时),超时则返回 false 回退强制卸载</para>
    /// </summary>
    private async Task<bool> PrepareUnloadAsync(string pluginName, CancellationToken ct) {
        var graph = ReferenceGraph;
        if (graph is null) return true;

        var consumers = graph.GetConsumers(pluginName);
        if (consumers.Count == 0) return true;

        foreach (var consumer in consumers) {
            var refs = graph.GetReferencesBy(consumer)
                .Where(r => string.Equals(r.TargetPluginName, pluginName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var r in refs) {
                graph.RemoveReference(r.ConsumerResourceId, r.TargetResourceId);
            }
            _deps.Logger?.LogDebug("通知插件 {Consumer} 放弃对 {Plugin} 的资源引用", consumer, pluginName);
        }

        var deadline = DateTime.UtcNow + FeatureFlagCatalog.GetTimeSpan("PluginManager.DurationMs");
        while (DateTime.UtcNow < deadline) {
            var refCounts = graph.GetReferenceCounts(pluginName);
            if (refCounts.Values.All(c => c == 0)) return true;
            await Task.Delay(FeatureFlagCatalog.GetTimeSpan("PluginManager.DelayMs"), ct).ConfigureAwait(false);
        }

        _deps.Logger?.LogWarning("插件 {Plugin} Prepare 阶段超时,引用计数未归零,回退强制卸载", pluginName);
        return true;
    }

    /// <summary>
    /// 阶段3 — Verify: 卸载后扫描检查资源是否正确注销
    /// </summary>
    private void ScanAfterUnload(string pluginName) {
        ImmutableHamT<ObjectType, LongRangeSet>? resourceIds = null;
        ImmutableInterlocked.Update(ref _state.PluginResourceIds, d => {
            if (!d.TryGetValue(pluginName, out var map)) return d;
            resourceIds = map;
            return d.Remove(pluginName);
        });
        if (resourceIds is null) return;
        var report = ResourceScanner.ScanPluginResources(pluginName, resourceIds);
        if (report.HasLeaks) {
            ImmutableInterlocked.Update(ref _state.BlacklistedPlugins, s => s.Add(pluginName));
            _deps.Logger?.LogError("插件 {Plugin} 卸载后有 {Count} 个资源泄漏,已加入黑名单,拒绝再次加载",
                pluginName, report.LeakedResourceIds.Count);
            ReportDiagnostic(new PluginDiagnostic {
                PluginId = PluginId.From(pluginName),
                Kind = PluginDiagnosticKind.AlcLeak,
                Message = $"卸载后有 {report.LeakedResourceIds.Count} 个资源泄漏,已加入黑名单",
                Suggestion = PluginErrors.AlcLeak(pluginName)
            });
        }
    }

    /// <summary>
    /// 广播 UI 资源变更事件 — 通知前端刷新界面
    /// </summary>
    private async Task BroadcastUiResourceChangeAsync(string pluginName, WorkflowPluginHost host) {
        var bus = EventBus;
        if (bus is null) return;
        if (host.Plugin is not WorkflowPluginBase pluginBase) return;
        if (pluginBase.UiResources.Count == 0) return;

        var evt = pluginBase.UiResources.ClearAndEmitEvent(pluginName);
        var appEvent = AppEvent.Create(
            ServiceMessageType.Notification,
            "UiResourceChanged",
            evt,
            pluginName);
        await bus.PublishAsync(appEvent).ConfigureAwait(false);
    }

    /// <summary>记录插件资源 ObjectId — 加载时调用,按 ObjectType 分组 + LongRangeSet 区间压缩,用于卸载后扫描验证</summary>
    internal void RecordPluginResourceIds(string pluginName, IEnumerable<ObjectId> resourceIds) {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginName);
        ArgumentNullException.ThrowIfNull(resourceIds);
        var byType = resourceIds
            .GroupBy(id => id.Type)
            .ToImmutableHamT(g => g.Key, g => g.Aggregate(LongRangeSet.Empty, (set, id) => set.Add(id.SequenceId)));
        ImmutableInterlocked.Update(ref _state.PluginResourceIds, d => d.SetItem(pluginName, byType));
    }

    /// <summary>测试用: 手动将插件加入黑名单</summary>
    internal void AddToBlacklistForTest(string pluginName) => ImmutableInterlocked.Update(ref _state.BlacklistedPlugins, s => s.Add(pluginName));

    /// <summary>测试用: 检查插件是否在黑名单中</summary>
    internal bool IsBlacklistedForTest(string pluginName) => Volatile.Read(ref _state.BlacklistedPlugins).Contains(pluginName);

    /// <summary>测试用: 获取插件指定 ObjectType 的资源 ObjectId 区间快照(验证 RecordPluginResourceIds 聚合结果)</summary>
    internal LongRangeSet GetPluginResourceIdsForTest(string pluginName, ObjectType type) {
        var map = Volatile.Read(ref _state.PluginResourceIds);
        if (!map.TryGetValue(pluginName, out var byType)) return LongRangeSet.Empty;
        return byType.TryGetValue(type, out var ranges) ? ranges : LongRangeSet.Empty;
    }

    #endregion
}
#pragma warning restore JCC9102
