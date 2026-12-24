namespace NativeTui.Host.Tests;

/// <summary>
/// 选择器装饰链的 Attach 传播（TASK258）。
/// <para><b>为什么需要</b>：TUI 的引擎是三层装饰 —— <c>PromptTransparencyEngine</c> →
/// <c>ClarifyModeEngine</c> → <c>CommandPickerEngine</c>（vendor 外层包 model 内层），
/// <c>ReplShell</c> 只拿到最外层，选择器靠 <c>Attach(shell)</c> 拿外壳引用。</para>
/// <para>真实的坏味道在传播条件：两个上层装饰器都写成「<c>inner is CommandPickerEngine</c> 才往下传」
/// （同文件同族互知）。一旦中间插入第三个装饰器，链就断了 —— <c>CommandPickerEngine._shell</c> 恒为 null，
/// <c>Submit</c> 的拦截分支永不成立，于是 <c>/vendor</c> 去执行命令打印清单、选择器根本不出来。
/// 生产里这正是 TASK258 现场观察到的现象，而单测因为各自只装饰一层，一直没照出来。</para>
/// </summary>
public sealed class PickerAttachChainTests {
    private static readonly ModelPickerItem[] VendorItems = [new("anthropic", "Anthropic", "默认模型: x", IsCurrent: false)];
    private static readonly ModelPickerItem[] ModelItems = [new("gpt-4o", "MODEL-B", "第二项", IsCurrent: false)];

    [Fact]
    public void Submit_ThroughThreeLayerStack_Should_OpenVendorPicker() {
        var inner = new RecordingEngine();
        var listCalls = 0;
        var picker = new CommandPickerEngine(inner, "/vendor", "供应商", () => {
            listCalls++;
            return VendorItems;
        }, _ => { });
        var transparency = new PromptTransparencyEngine(new ClarifyModeEngine(picker, "prompt"));
        var shell = NewShell(transparency);

        transparency.Attach(shell);
        transparency.Submit("/vendor");

        Assert.Equal(1, listCalls);   // Attach 必须沿 inner 链传到选择器；断了就只有命令链被执行，选择器永不出现
        Assert.Empty(inner.Submitted); // 被选择器消费的输入不该再落到命令链
    }

    [Fact]
    public void Submit_ThroughFourLayerStack_Should_ReachInnerModelPicker() {
        var inner = new RecordingEngine();
        var vendorLists = 0;
        var modelLists = 0;
        var modelPicker = new CommandPickerEngine(inner, "/model", "模型", () => {
            modelLists++;
            return ModelItems;
        }, _ => { });
        var vendorPicker = new CommandPickerEngine(modelPicker, "/vendor", "供应商", () => {
            vendorLists++;
            return VendorItems;
        }, _ => { });
        var transparency = new PromptTransparencyEngine(new ClarifyModeEngine(vendorPicker, "prompt"));
        var shell = NewShell(transparency);

        transparency.Attach(shell);
        transparency.Submit("/model");

        Assert.Equal(1, modelLists);   // 叠层装饰时内层选择器同样要拿到外壳引用（否则 /model 也不出选择器）
        Assert.Equal(0, vendorLists);  // /model 不该触发供应商清单
        Assert.Empty(inner.Submitted);
    }

    [Fact]
    public void Submit_OtherInput_Should_PassThroughToInnerEngine() {
        var inner = new RecordingEngine();
        var picker = new CommandPickerEngine(inner, "/vendor", "供应商", () => VendorItems, _ => { });
        var transparency = new PromptTransparencyEngine(new ClarifyModeEngine(picker, "prompt"));
        var shell = NewShell(transparency);

        transparency.Attach(shell);
        transparency.Submit("普通提问");

        Assert.Equal("普通提问", Assert.Single(inner.Submitted)); // 非拦截输入原样透传是装饰器的基本契约
    }

    private static ReplShell NewShell(IReplEngine engine)
    {
        var shell = new ReplShell(engine, new BannerItem("0.0.0", "m", "API 按量计费", "/tmp"), new StringWriter());
        // 选择器模态插在常驻 spinner 之前（AddMessage 用 Count-1 定位），没有种子内容会越界。
        shell.SeedContent();
        return shell;
    }

    /// <summary>记录桩 — 只关心「有没有输入落到命令链」。</summary>
    private sealed class RecordingEngine : IReplEngine {
        public List<string> Submitted { get; } = [];

        public QueryId Submit(string text, IReadOnlyList<BridgeImageAttachment>? images = null, QueryId? queryId = null) {
            Submitted.Add(text);
            return queryId is { IsEmpty: false } ? queryId : QueryId.From("q-task158");
        }

        public void Interrupt(QueryId? queryId = null) { }

        public void SetPermissionMode(string mode) { }

        public IReadOnlyList<BridgeEvent> DrainEvents() => [];

        public bool IsAlive => true;
    }
}
