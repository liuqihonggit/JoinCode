/// <summary>日志流过滤请求 — 把 StreamAndFilterAsync 的 15 个参数收敛为单一请求对象。</summary>
internal sealed record RunLogStreamRequest(
    RunLogTarget Target,
    RunLogFilterSpec Filter,
    RunLogPageSpec Page);