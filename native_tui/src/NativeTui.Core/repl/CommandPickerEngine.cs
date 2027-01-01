namespace NativeTui.Core.Repl;

/// <summary>
/// 命令选择器装饰引擎（M7-6 ModelPickerEngine 泛化，全部自研）— Submit 拦截指定命令
/// （精确匹配无参形态，如 "/model" / "/vendor"）打开 ReplShell 选择器模态，其余输入透传内层引擎；
/// 选中后回调宿主 applyItem 执行切换（宿主直调引擎服务，不经 slash 命令系统）+ PostInfo 反馈。
/// 组装：宿主先构造装饰器 → new ReplShell(装饰器) → 装饰器.Attach(shell)（延迟绑定，
/// 对齐 Host controller ??= 先例避免构造循环依赖）。可叠层装饰（vendor 外层包 model 内层）。
/// TASK066 D5 — effortConfigProvider/applyEffort 可选注入（/model 专属，vendor 默认 null 不启用）：
/// 打开选择器时投影会话 effort 配置（引擎 IExecutionSettingsProvider.EffortLevel 种子），
/// 确认时切换档位回调宿主直调引擎执行设置 + 持久化（对齐 ModelCommand.PersistPickerEffortAsync 先例）。
/// emptyHint 可选注入（清单为空时的引导文案 — 空清单走 PostInfo 反馈，不触发选择器宿主契约断言）。
/// </summary>
public sealed class CommandPickerEngine(
    IReplEngine inner,
    string command,
    string switchedNoun,
    Func<IReadOnlyList<ModelPickerItem>> listProvider,
    Action<string> applyItem,
    Func<PickerEffortConfig?>? effortConfigProvider = null,
    Action<PickerEffortLevel>? applyEffort = null,
    string? emptyHint = null) : IReplEngine, IShellAttachable
{
    /// <summary>外壳（延迟绑定 — Attach 注入）。</summary>
    private ReplShell? _shell;

    /// <summary>选择器标题（"选择{noun}" — Dialog 标题；真机曾是 "Select 供应商" 中英混排）。</summary>
    private string Title => $"选择{switchedNoun}";

    /// <summary>选择器副标题（Dialog 副标题 — 会话级生效语义；原英文模板拼中文名词会出现 "供应商s" 破词）。</summary>
    private string Subtitle => $"切换本次会话使用的{switchedNoun}（后续会话沿用）";

    /// <summary>绑定外壳（new ReplShell(装饰器) 之后调用一次）— 叠层装饰时递归传播内层同族
    ///（组装方只 Attach 最外层，内层拦截依赖 shell 引用；同文件同族互知，类型耦合可接受）。</summary>
    public void Attach(ReplShell shell) {
        _shell = shell;
        // 按能力往内传（不是按具体类型）：叠层装饰的层数会变，类型判断迟早漏一层（TASK258）。
        if (inner is IShellAttachable nested) {
            nested.Attach(shell);
        }
    }

    /// <summary>提交 — 目标命令拦截打开选择器（本地消费，仍返回 queryId）；其余透传并保留 queryId（ADR 0165）。
    /// TASK066 D5 — effort 配置/应用回调同步注入（provider null 时选择器不启用 effort 区）。</summary>
    public QueryId Submit(string text, IReadOnlyList<BridgeImageAttachment>? images = null, QueryId? queryId = null)
    {
        var effective = queryId is null || queryId.IsEmpty ? QueryId.New() : queryId;
        if (_shell is not null && text.Trim() == command)
        {
            var items = listProvider();
            if (items.Count == 0)
            {
                // 空清单不是异常，是"当前没有可选内容"（真机：未配置模型的供应商下 /model 得到空列表，
                // ModelPickerCoordinator.Begin 的宿主契约断言直接抛 ArgumentException → 整个 TUI 进程退出，
                // jcc_error.log 记「模型清单不能为空」）。用户要的是原因 + 下一步，而不是崩溃。
                _shell.PostInfo($"没有可切换的{switchedNoun} — {emptyHint ?? "请先完成配置后重试（/help 查看相关命令）"}");
                return effective;
            }

            Action<PickerEffortLevel?>? onEffortApplied = applyEffort is null
                ? null
                : effort =>
                {
                    // null = Esc 取消/未切换/模型不支持 — 不回调（对齐基准 onSelect 第二参非 null 才传）
                    if (effort is { } level)
                    {
                        applyEffort(level);
                    }
                };
            _shell.BeginModelPicker(items, id => OnSelected(id, items), Title, Subtitle, effortConfigProvider?.Invoke(), onEffortApplied);
            return effective;
        }

        inner.Submit(text, images, effective);
        return effective;
    }

    /// <summary>打断指定查询 — 透传内层。</summary>
    public void Interrupt(QueryId? queryId = null) => inner.Interrupt(queryId);

    /// <summary>权限模式 — 透传内层。</summary>
    public void SetPermissionMode(string mode) => inner.SetPermissionMode(mode);

    /// <summary>停止后台任务（M8-8 — 透传内层；装饰器完整转发防吞停止请求）。</summary>
    public void StopBackgroundTask(string kind, string taskId) => inner.StopBackgroundTask(kind, taskId);

    /// <summary>轮内注入（TASK415）— 透传内层（装饰器不得吞掉 steer 请求）。</summary>
    public bool Steer(string text) => inner.Steer(text);

    /// <summary>排空事件 — 透传内层。</summary>
    public IReadOnlyList<BridgeEvent> DrainEvents() => inner.DrainEvents();

    /// <summary>存活 — 透传内层。</summary>
    public bool IsAlive => inner.IsAlive;

    /// <summary>选中回调 — Esc 取消静默（基准同）；确认执行宿主切换 + 反馈消息
    ///（displayName 取自自持清单闭包 — 回调触发时 coordinator 状态已清空）。</summary>
    private void OnSelected(string? id, IReadOnlyList<ModelPickerItem> items)
    {
        if (id is null)
        {
            return;
        }

        applyItem(id);
        var displayName = items.FirstOrDefault(m => m.Id == id)?.DisplayName ?? id;
        _shell?.PostInfo($"已切换{switchedNoun}: {displayName}");
    }
}
