## Unshipped Releases

### Next

New Diagnostics:

- JCC1007: AOT incompatible: System.Reflection.Emit is not supported under NativeAOT.
- JCC1013: AOT risk: Assembly.Load may fail under NativeAOT due to trimming.
- JCC1014: AOT risk: Type.GetType(string) may return null under NativeAOT due to trimming.
- JCC1015: AOT risk: Activator.CreateInstance(Type) may fail under NativeAOT without trimmer root.
- JCC4008: 并发红线: 禁止显式锁原语（lock/Monitor/信号量/互斥量/读写锁/锁生态类型）。并发用 Actor 单写者邮箱、不可变快照 + CAS、Channel 管道与原子文件租约。
- JCC1016: AOT risk: MethodInfo.Invoke has poor performance under NativeAOT.
- JCC11001: 容器初始化: 容器类型字段/属性必须初始化，禁止为 null。可空容器（List<T>?）允许，构造函数赋值自动豁免。
- JCC11002: 可空容器: 可空容器字段/属性建议改为非空初始化（= []），避免 null 检查。
- JCC9301: 内存泄漏: IDisposable字段未在Dispose/DisposeAsync中释放。
- JCC9302: 内存泄漏: 可空IDisposable字段释放后未置null。
- JCC9303: 非托管资源: IntPtr/UIntPtr字段应改用SafeHandle模式。
- JCC9304: 释放顺序: base.Dispose()必须在Dispose方法体最后位置。
- JCC1009: 卫语句: if 嵌套超过2层（3层及以上），建议卫语句扁平化。
- JCC11003: 可空性: 禁止 null-forgiving 运算符 !。规则自身放行三种模式(实参/赋值/强转位置的 null!、断言守卫后的提取、字段延迟初始化)，因此不需要任何 [SuppressMessage] 或 #pragma；生产代码 error，测试代码 observation（见 ADR 0209）。
- JCC10009: 代码规范: 禁止元组做字典 key，改用字符串 key + record value。
- JCC11004: 可空性: 公开 API 禁止返回 null 集合，必须返回空集合。
- JCC9203: 释放一致性: 释放函数内禁止超时/阻塞等待(.Wait/.WaitAsync/Thread.Join/Task.WhenAny+Delay/GetAwaiter().GetResult)。
- JCC1017: AOT/JSON: 禁止手写 JSON 字符串拼接(StringBuilder/$"{}"/EscapeJsonString), 必须用 DTO+JsonContext。
- JCC1018: 跨平台: 测试项目禁止 Windows 盘符路径字面量(如 @"D:epo")— Linux CI Path.GetFullPath 语义分叉破坏匹配, 用 Path.Combine(GetTempPath()) 构造或 pragma 豁免。
- JCC11005: 可空性: 公开 API 返回 T? 且有 return null 建议改用 TryGet 模式, 粗筛检测(非集合/非Try开头/无out参数)。
- JCC6801: 经典错误: for 循环变量被 lambda 捕获，回调可能全部读到终值。
- JCC6802: 经典错误: 循环内 new Random() 会得到相同种子，随机数不随机。
- JCC6803: 经典错误: foreach 内修改正在枚举的集合会抛 InvalidOperationException。
- JCC9401: 所有权流: using 变量被外泄给字段/返回值, 与 using 的释放责任冲突导致双重释放 (Rust: cannot move out of borrowed value)。
- JCC9402: 所有权流: 同一资源实例被多个所有者持有, 每个拥有者都会释放同一实例 (Rust: use of moved value)。
- JCC9403: 所有权流: 所有权转移后继续使用原变量 (Rust: use of moved value), 原变量语义上已失效。
- JCC6020: LINQ 冗余: Where(pred) 后接终结方法, 应把谓词直接传给终结方法, 诊断含替换后完整表达式。
- JCC6021: LINQ 冗余: Count() 与 0 比较应改用 Any(), 首个元素即可短路。
- JCC6022: LINQ 冗余: Select(x => x) 恒等投影应删除, 仅多一层迭代器与委托分配。
- JCC6023: LINQ 冗余: ToList()/ToArray() 仅为取数量应直接 Count(), 避免整份物化拷贝。
- JCC6031: 性能/可测试性: 循环内反复读取当前时间, 应提到循环外取快照或注入 TimeProvider。
- JCC9309: Actor Handle fire-and-forget 必须通过 RegisterInFlight 注册 (原误用 JCC9305, 与局部泄漏规则重号, 2026-12-13 改号)。
