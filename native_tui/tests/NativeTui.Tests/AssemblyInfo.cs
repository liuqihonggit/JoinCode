// TUI 测试大量通过进程级环境变量（JCC_TUI_PARAM_* / JCC_NO_BANNER_MARGIN 等）驱动 TuiParams，
// 且 TuiZoom 会话密度为进程级全局静态（真机输入/渲染跨线程共享同一档位）；
// 并行跑不同测试类会让 env/密度临时覆盖互相串扰（快照、间距与 ReplView 布局随机假失败），
// 测试项目统一串行，换取全量可重复的全绿结果。
[assembly: CollectionBehavior(DisableTestParallelization = true)]
