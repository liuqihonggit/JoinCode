namespace Core.Plugins;

public partial class PluginManager {
    #region Plugin Services Cleanup

    private async Task CleanupPluginServicesAsync(string pluginName, CancellationToken ct) {
        PluginUnloading?.Invoke(this, pluginName);

        if (CommandRegistry != null) {
            var commands = CommandRegistry.GetRegisteredCommands().Where(c => c.PluginName == pluginName).ToList();
            await Task.WhenAll(commands.Select(cmd => CommandRegistry.UnregisterCommandAsync(cmd.CommandName, ct))).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 启动插件热重载监控 — 若热重载服务可用且未在监控则启动
    /// </summary>
    /// <param name="pluginDirectory">插件目录</param>
    /// <param name="ct">取消令牌</param>
    public async Task StartHotReloadAsync(string pluginDirectory, CancellationToken ct = default) {
        if (HotReloader != null && !HotReloader.IsWatching) {
            await HotReloader.StartWatchingAsync(pluginDirectory, ct).ConfigureAwait(false);
        }
    }

    #endregion

    #region Query

    /// <summary>查询指定名称的插件是否已加载（任意类型）</summary>
    public bool IsPluginLoaded(string pluginName) {
        ThrowIfDisposed();
        return _state.Plugins.ContainsKey(pluginName);
    }

    /// <summary>查询指定名称的工作流插件是否已加载</summary>
    public bool IsWorkflowPluginLoaded(string pluginName) =>
        _state.Plugins.TryGetValue(pluginName, out var host) && host.PluginType == PluginKind.Workflow;

    /// <summary>查询指定名称的外部进程插件是否已加载</summary>
    public bool IsExternalPluginLoaded(string pluginName) =>
        _state.Plugins.TryGetValue(pluginName, out var host) && host.PluginType == PluginKind.External;
    /// <summary>查询指定名称的 native DLL 插件是否已加载</summary>
    public bool IsNativePluginLoaded(string pluginName) =>
        _state.Plugins.TryGetValue(pluginName, out var host) && host.PluginType == PluginKind.Native;

    #endregion

    #region Actor Mailbox

    /// <summary>
    /// Actor 命令处理 — Consumer 线程独占,所有可变状态无需锁(ADR 0098)
    /// </summary>
    protected override void Handle(PluginManagerCommand command, CancellationToken ct) {
        RegisterInFlight(HandleAsyncImpl(command, ct).AsTask());
    }

    private async ValueTask HandleAsyncImpl(PluginManagerCommand command, CancellationToken ct) {
        switch (command) {
            case LoadWorkflowCmd loadCmd:
            await HandleLoadWorkflowAsync(loadCmd).ConfigureAwait(false);
            break;
            case LoadExternalCmd loadExtCmd:
            await HandleLoadExternalAsync(loadExtCmd).ConfigureAwait(false);
            break;
            case LoadNativeCmd loadNativeCmd:
            await HandleLoadNativeAsync(loadNativeCmd).ConfigureAwait(false);
            break;
            case UnloadCmd unloadCmd:
            await HandleUnloadAsync(unloadCmd).ConfigureAwait(false);
            break;
            case UnloadAllCmd unloadAllCmd:
            await HandleUnloadAllAsync(unloadAllCmd).ConfigureAwait(false);
            break;
            default:
            Console.WriteLine($"[PluginManager] 未知命令类型: {command?.GetType().Name}");
            break;
        }
    }

    private async Task HandleLoadWorkflowAsync(LoadWorkflowCmd cmd) {
        try {
            var plugin = cmd.PluginFactory();
            var result = await LoadWorkflowPluginCoreAsync(plugin, cmd.CancellationToken).ConfigureAwait(false);
            cmd.Reply.SetResult(result);
        } catch (Exception ex) { cmd.Reply.SetException(ex); }
    }

    private async Task HandleLoadExternalAsync(LoadExternalCmd cmd) {
        try {
            var result = await LoadExternalPluginCoreAsync(cmd.ExePath, cmd.PluginName, cmd.CancellationToken).ConfigureAwait(false);
            cmd.Reply.SetResult(result);
        } catch (Exception ex) { cmd.Reply.SetException(ex); }
    }

    private async Task HandleLoadNativeAsync(LoadNativeCmd cmd) {
        try {
            var result = await LoadNativePluginCoreAsync(cmd.DllPath, cmd.PluginName, cmd.ConfigJson, cmd.CancellationToken).ConfigureAwait(false);
            cmd.Reply.SetResult(result);
        } catch (Exception ex) { cmd.Reply.SetException(ex); }
    }

    private async Task HandleUnloadAsync(UnloadCmd cmd) {
        try {
            var result = await UnloadPluginCoreAsync(cmd.PluginName, cmd.CancellationToken).ConfigureAwait(false);
            cmd.Reply.SetResult(result);
        } catch (Exception ex) { cmd.Reply.SetException(ex); }
    }

    private async Task HandleUnloadAllAsync(UnloadAllCmd cmd) {
        try {
            var result = await UnloadAllPluginsCoreAsync(cmd.CancellationToken).ConfigureAwait(false);
            cmd.Reply.SetResult(result);
        } catch (Exception ex) { cmd.Reply.SetException(ex); }
    }

    #endregion

    private void ThrowIfDisposed() {
        if (_state.IsDisposed) throw new ObjectDisposedException(nameof(PluginManager));
    }

    /// <summary>获取诊断历史记录(线程安全快照) — 返回不可变列表引用,无分配</summary>
    public IReadOnlyList<PluginDiagnostic> GetDiagnostics() => Volatile.Read(ref _state.Diagnostics);

    /// <summary>上报诊断事件(Consumer 线程调用) — 无锁 CAS 追加</summary>
    private void ReportDiagnostic(PluginDiagnostic diagnostic) {
        ImmutableInterlocked.Update(ref _state.Diagnostics, list => list.Add(diagnostic));
        OnDiagnostic?.Invoke(this, diagnostic);
    }

    private void RecordPluginMetrics(string kind, string operation, bool isSuccess) =>
        _deps.TelemetryService?.RecordCount("plugin.operation.count", new Dictionary<string, string> { ["kind"] = kind, ["operation"] = operation, ["success"] = isSuccess.ToString() }, "count", "Plugin operation count");

    /// <summary>
    /// 异步释放 — 标记已释放，调用基类释放并清理全部插件
    /// </summary>
    public override async ValueTask DisposeAsync() {
        if (_state.IsDisposed) return;
        _state.IsDisposed = true;

        await CleanupAllPluginsAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    private async Task CleanupAllPluginsAsync() {
        // 先清理 external
        var externalPluginNames = _state.Plugins.ByKind.GetKeys(PluginKind.External);
        foreach (var pluginName in externalPluginNames) {
            if (_state.Plugins.TryRemove(pluginName, out var host) && host is ExternalPluginHost externalHost) {
                try { await externalHost.UnloadAsync().ConfigureAwait(false); await externalHost.DisposeAsync().ConfigureAwait(false); } catch (Exception ex) { _deps.Logger?.LogError(ex, "释放外部插件时出错: {PluginName}", pluginName); }
            }
        }

        // 再清理 native
        var nativePluginNames = _state.Plugins.ByKind.GetKeys(PluginKind.Native);
        foreach (var pluginName in nativePluginNames) {
            if (_state.Plugins.TryRemove(pluginName, out var host) && host is NativePluginHost nativeHost) {
                try {                 await nativeHost.UnloadAsync().ConfigureAwait(false);
                await nativeHost.DisposeAsync().ConfigureAwait(false); } catch (Exception ex) { _deps.Logger?.LogError(ex, "释放 native 插件时出错: {PluginName}", pluginName); }
            }
        }

        // 最后按加载顺序逆序清理 workflow
        var workflowPluginNames = _state.LifecycleTracker.GetLoadOrderReversed();
        foreach (var pluginName in workflowPluginNames) {
            if (_state.Plugins.TryRemove(pluginName, out var host) && host is WorkflowPluginHost workflowHost) {
                try { ExecutePluginUndoChain(pluginName); await workflowHost.UnloadAsync().ConfigureAwait(false); await workflowHost.DisposeAsync().ConfigureAwait(false); } catch (Exception ex) { _deps.Logger?.LogError(ex, "释放工作流插件时出错: {PluginName}", pluginName); }
            }
        }

        _state.Plugins.Clear();
    }

    /// <summary>
    /// Actor Consumer 异常回调 — 记录日志
    /// </summary>
    /// <param name="ex">Consumer 抛出的异常</param>
    protected override void OnConsumerError(Exception ex) {
        _deps.Logger?.LogError(ex, "PluginManager Actor Consumer 异常");
    }
}
#pragma warning restore JCC9102
