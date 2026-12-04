
namespace Core.Query;

/// <summary>
/// 查询中间件共享上下文 — 承载 QueryEngine 管道各阶段需要的状态
/// 中间件通过读写此上下文协同工作，核心引擎在关键生命周期点调用钩子
/// </summary>
public sealed class QueryMiddlewareContext {
    /// <summary>
    /// 用户输入
    /// </summary>
    public required string UserInput { get; init; }

    /// <summary>
    /// 对话历史
    /// </summary>
    public required MessageList ChatHistory { get; init; }

    /// <summary>
    /// 查询选项
    /// </summary>
    public QueryOptions? Options { get; init; }

    /// <summary>
    /// 查询引擎配置
    /// </summary>
    public required QueryEngineConfig Config { get; init; }

    /// <summary>
    /// LLM 客户端
    /// </summary>
    public required IChatClient Kernel { get; init; }

    /// <summary>
    /// 工具注册表
    /// </summary>
    public required IToolRegistry ToolRegistry { get; init; }

    /// <summary>
    /// 日志记录器
    /// </summary>
    public ILogger? Logger { get; init; }

    /// <summary>本次查询的核心执行委托，仅在引擎创建查询上下文时绑定。</summary>
    internal MiddlewareDelegate<QueryMiddlewareContext>? ExecuteCoreAsync { get; init; }

    // style-allow: unbounded — 输出块由单读者即时排空，单块大小随工具结果浮动，容量无法预估；改有界会让 TryWrite 的“已结束”判据误伤背压
    private readonly Channel<QueryStreamChunk> _output = Channel.CreateUnbounded<QueryStreamChunk>(new UnboundedChannelOptions {
        SingleReader = true,
    });

    /// <summary>向流式响应发布一个输出块，唤醒等待数据的读者。</summary>
    public void PublishOutput(QueryStreamChunk chunk) {
        if (!_output.Writer.TryWrite(chunk))
            throw new InvalidOperationException("查询已结束，不能再写入输出块。");
    }

    /// <summary>查询流的唯一读取端。</summary>
    internal ChannelReader<QueryStreamChunk> OutputReader => _output.Reader;

    /// <summary>管道退出后通知读者排空已发布的输出；管道任务单独传播异常。</summary>
    internal void CompleteOutput() => _output.Writer.Complete();

    /// <summary>
    /// 计时器（整条查询的墙上时间）
    /// </summary>
    public Stopwatch Stopwatch { get; } = Stopwatch.StartNew();

    /// <summary>
    /// LLM API 调用累计耗时 — 映射 SDK result.duration_api_ms（不含工具执行/中间件等待）。
    /// </summary>
    public long ApiDurationMs { get; set; }

    /// <summary>
    /// 总工具调用次数
    /// </summary>
    public int TotalToolCalls { get; set; }

    /// <summary>
    /// 最近的 Token 消耗记录
    /// </summary>
    public List<TokenConsumption> RecentConsumptions { get; } = [];

    /// <summary>
    /// 递减回报连续低效计数 — 每查询上下文独立持有，避免 Singleton 检测器在 fork 并发查询间串状态。
    /// </summary>
    public int DiminishingLowValueIterations { get; set; }

    /// <summary>
    /// 当前迭代的输入 Token 数（由核心引擎设置）
    /// </summary>
    public int InputTokens { get; set; }

    /// <summary>
    /// 当前迭代的输出 Token 数（由核心引擎设置）
    /// </summary>
    public int OutputTokens { get; set; }

    /// <summary>
    /// 当前工具名称（由核心引擎设置，无工具调用时为 null）
    /// </summary>
    public string? ToolName { get; set; }

    /// <summary>
    /// 当前迭代是否有工具调用（由核心引擎设置）
    /// </summary>
    public bool HasToolCall { get; set; }

    /// <summary>
    /// 查询是否已完成（由核心引擎设置）
    /// </summary>
    public bool IsQueryComplete { get; set; }

    /// <summary>
    /// 本轮迭代是否已向输出队列发出流式内容 — TASK103：部分文本已上屏后禁止整轮重试，避免重复输出。
    /// </summary>
    public bool HasEmittedStreamContent { get; set; }

    /// <summary>
    /// 连续异常输出次数 — 协议层未识别且文本含可疑 XML 工具标签的连续轮次；
    /// 超过上限强制结束，避免静默中断或无限重试。
    /// </summary>
    public int ConsecutiveMalformedOutput { get; set; }

    /// <summary>
    /// 是否应停止查询（中间件可设置此标志提前终止）
    /// </summary>
    public bool ShouldStop { get; set; }

    /// <summary>
    /// 是否应跳出循环（中间件可设置此标志跳出迭代循环）
    /// </summary>
    public bool ShouldBreak { get; set; }

    /// <summary>
    /// 总成本（美元）
    /// </summary>
    public decimal TotalCostUsd { get; set; }

    /// <summary>
    /// 缓存安全参数
    /// </summary>
    public JoinCode.Abstractions.LLM.Chat.CacheSafeParams? CacheSafeParams { get; set; }

    /// <summary>
    /// 迭代前钩子 — 中间件在 InvokeAsync 中注册，核心引擎在每次迭代开始前调用
    /// 用途: USD 预算检查等
    /// </summary>
    public List<Func<QueryMiddlewareContext, CancellationToken, Task>> BeforeIterationHooks { get; } = [];

    /// <summary>
    /// LLM 调用后钩子 — 中间件在 InvokeAsync 中注册，核心引擎在每次 LLM 调用完成后调用
    /// 用途: Token 预算消耗、成本追踪等
    /// </summary>
    public List<Func<QueryMiddlewareContext, CancellationToken, Task>> AfterLlmCallHooks { get; } = [];

    /// <summary>
    /// 工具调用后钩子 — 中间件在 InvokeAsync 中注册，核心引擎在每次工具调用完成后调用
    /// 用途: 递减回报检测、历史裁剪、空闲提醒等
    /// </summary>
    public List<Func<QueryMiddlewareContext, CancellationToken, Task>> AfterToolCallHooks { get; } = [];

    /// <summary>
    /// 查询完成钩子 — 中间件在 InvokeAsync 中注册，核心引擎在查询完成时调用
    /// 用途: 停止 Hook 执行、状态转换等
    /// </summary>
    public List<Func<QueryMiddlewareContext, CancellationToken, Task>> OnCompleteHooks { get; } = [];

    /// <summary>Stop hook 阻断消息（TASK071 query2-③ — 对齐 TS stopHooks.ts:257-263 blockingError 回灌；
    /// 核心循环在完成分支检查非空时注入 ChatHistory 并继续一轮迭代，注入后清空防重复）。</summary>
    public List<string> StopHookBlockingMessages { get; } = [];

    /// <summary>
    /// 内容替换服务 — 由 ContentReplacementMiddleware 设置，核心引擎在 AddToolResultToHistory 中使用
    /// 用于 MaybePersistLargeToolResult（即时持久化，非预算机制）
    /// </summary>
    public IContentReplacementService? ContentReplacementService { get; set; }

    /// <summary>
    /// 结构化输出 — 对齐 TS QueryEngine structuredOutputFromTool
    /// 当 StructuredOutput 合成工具验证通过时，QueryEngine 从 ToolResult.StructuredOutput 捕获到此字段
    /// 最终填充到 SdkResultMessage.structured_output
    /// </summary>
    public System.Text.Json.JsonElement? StructuredOutputFromTool { get; set; }

    /// <summary>
    /// StructuredOutput 合成工具调用次数 — 对齐 TS countToolCalls(messages, SYNTHETIC_OUTPUT_TOOL_NAME)
    /// 每次合成工具调用时递增，超过 MaxStructuredOutputRetries（默认5）则报错终止
    /// </summary>
    public int StructuredOutputCallCount { get; set; }

    /// <summary>
    /// StructuredOutput 合成工具重试上限 — 对齐 TS MAX_STRUCTURED_OUTPUT_RETRIES（默认5）
    /// 可通过环境变量 MAX_STRUCTURED_OUTPUT_RETRIES 覆盖
    /// </summary>
    public int MaxStructuredOutputRetries { get; init; } =
        ResolveMaxStructuredOutputRetries(Environment.GetEnvironmentVariable("MAX_STRUCTURED_OUTPUT_RETRIES"));

    /// <summary>
    /// 解析重试上限 — 纯函数：仅接受正整数，空串/非法/≤0 一律回退 5。
    /// 注释承诺 env 可覆盖但全仓长期无消费点（TASK103 #45a），在此补上唯一解析入口。
    /// </summary>
    internal static int ResolveMaxStructuredOutputRetries(string? envValue) =>
        int.TryParse(envValue, out var value) && value > 0 ? value : 5;
}