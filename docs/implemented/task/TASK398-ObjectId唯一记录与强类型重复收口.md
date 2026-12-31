# TASK398 — ObjectId 唯一记录与强类型重复收口

- 状态：已完成
- 日期：2026-12-31
- 对应条例：ADR 0241；ADR 0117；TASK396

## 1. 问题边界

TASK396 已落地 18 个强类型值对象，但大量重复集中在三处：

1. **边界来回转换**：值对象只在单个字段上加壳，跨域仍传 string/DTO，造成 `.Value` / `.From` / `.TryParse` 在边界反复转换，内部服务无法稳定接收强类型。
2. **对象缺少统一引用**：仓库已有 `ObjectId`、`Entity`、`ObjectIdManager`、`SessionScope`、实体 `*Registry`，但对象跨边界仍散装传路径、分支、MIME、SHA 等字段，未统一为 `ObjectId + 规范记录`；且 `ObjectId.Parse` 会重新分配 `SequenceId`，与 `Equals/GetHashCode` 只看 `(Type, SequenceId)` 不一致。
3. **规则写多份**：MIME 映射表、URL 校验、hex 归一化、JSON 转换器模板、契约测试模板存在重复实现，继续新增值对象只会扩大重复。

本任务目标是按阶段完成身份底座、垂直样板和重复收口，暂停新增值对象；已合入的 TASK396 值对象保留公共 API，不做回退。

## 2. 设计原则

- **对象走引用**：有身份/生命周期/唯一记录的对象跨边界传 `ObjectId`，由统一记录/解析入口按 ID 取规范记录；记录创建/更新时校验一次。
- **值走强类型**：不可变标量在系统外层适配器解析成强类型一次，领域内部直接传递，输出/持久化适配器序列化一次；DTO 止于边界。
- **单一规则源**：同一校验、归一化、映射、转换器样板只保留一份；新增值对象必须有不变量、真实消费点且能消除重复校验。

## 3. 基线统计（2026-12-31，合并提交 a298647c9）

| 项 | 当前值 |
|---|---:|
| 值对象文件 | 18 个，1959 行 |
| JSON 转换器本体 | 18 个，约 347 行；18 份 `HandleNull`、18 份 Null 分支、36 处 `JsonException` |
| 契约测试 | `TypedValueJsonContractTests` 1226 行，104 个用例 |
| 生产工程引入 Values 命名空间 | 37 个 `GlobalUsings` |
| MIME/扩展名映射 | `MimeExtensionCatalog` 23 组 switch + `MimeExtensionMap` 47 条字典项，共约 70 条重复记录 |
| MIME 参数归一化 | `MimeExtensionCatalog.ExtractMimeType` 与 `BinaryContentTypeCatalog.IsBinaryContentType` 两套实现 |
| URL 手写校验 | 6 个生产文件仍手写 `Uri.TryCreate + http/https + Host` |
| hex/确认码校验 | `Sha256Hex`/`ArgvHash`/`CommitSha` 三份 hex 循环；`UpdaterOptions`、`GitHubToolHandlers.P4`、`WorktreeRecoveryMiddleware` 三处残留手写；`DurationConfirmGuard` 另有一套 `#` 归一化 |
| 结构重复 | `FilePath`/`DirectoryPath` 75/82 行同构；`LineNumber`/`LineOffset` 107/108 行同构 |
| 零生产引用 | `EndpointUrl` 0、`LineRange` 0 |

## 4. 分批计划

| 阶段 | 编号 | 工作项 | 具体内容 | 退出判据 | 状态 |
|---|---|---|---|---|---|
| P0 决策与基线 | P0.1 | 任务文档与基线 | 固化统计基线、范围、不做回退的边界；暂停 B2 剩余与 B3 新类型 | 文档登记并通过文档门禁 | 已完成 |
| P1 身份与记录底座 | P1.1 | `ObjectId` 跨边界语义 | 修复 `Parse` 丢失 `SequenceId`/`UniqueId` 的往返问题；保留并推进本地序列水位；补齐往返相等测试 | `ObjectId.Parse(id.ToString()) == id`，`Type`/`SequenceId`/`UniqueId`/`DisplayName` 保持；实体/会话测试通过 | 已完成 |
| | P1.2 | 统一解析入口 | 梳理 `ObjectIdManager`、`SessionScope`、实体 `*Registry` 职责，收口统一解析入口，不新增平行注册表 | 统一 Resolve/注册/注销路径，相关测试通过 | 已完成 |
| | P1.3 | 规范记录模板 | 定义 `ObjectId` + 规范记录 + 边界适配器的落点示例，记录只校验一次 | 模板落地并在 P2 试点复用 | 已完成 |
| P2 Worktree 样板 | P2.1 | Worktree 引用化 | 以 `ObjectId` 解析 Worktree 规范记录（路径/分支/提交摘要），外部 Git/CLI/JSON 边界只解析一次，内部服务/中间件按 ID 解析 | 相关链路 `.From/.Value` 与重复校验下降；Worktree/Swarm/Agents 测试通过 | 已完成 |
| | P2.2 | 样板复盘 | 对比改造前后边界转换、重复校验点数，记录可复制模式 | 指标对比记录入验收表 | 已完成 |
| P3 文件/MIME 样板 | P3.1 | File/Content 记录 | File/Content 规范记录以 `ObjectId` 标识，统一持有路径、MIME、扩展名等字段；存储/缩放/Notebook/MCP 输出按记录解析 | 文件链路测试通过；无新增散装字段跨域传递 | 已完成 |
| | P3.2 | MIME 单数据源 | 合并 `MimeExtensionMap`/`MimeExtensionCatalog`，统一参数剥离，`BinaryContentTypeCatalog` 复用同一归一化 | MIME 映射只剩单一来源；旧 API 兼容测试通过 | 已完成 |
| P4 历史重复收口 | P4.1 | URL 校验复用 | 6 个手写 http/https 校验文件改走 `HttpUrl`/共享规则 | 手写校验归零，行为测试保持 | 已完成 |
| | P4.2 | hex/确认码收口 | 公共 hex 归一化供三值对象复用；替换三处残留手写；`DurationConfirmGuard` 复用 `ArgvHash` 归一化 | 只剩一套 hex 校验；相关测试全过 | 已完成 |
| | P4.3 | 转换器/壳子样板 | 抽通用 JSON 转换器基类与数值范围解析 helper；契约测试参数化复用 | 公共 API 不变；转换器重复样板显著减少 | 已完成 |
| | P4.4 | 零消费项策略 | `EndpointUrl`/`LineRange` 保留 API、冻结扩面，不再新增实现 | 文档标注，不新增依赖 | 已完成 |
| P5 门禁与收尾 | P5.1 | 架构门禁 | 增加静态检查/分析器规则，限制领域层裸字符串标识与重复解析；新增值对象准入检查 | 门禁接入并通过自测 | 已完成 |
| | P5.2 | 最终验收 | 全仓构建、相关测试、值对象/常量/文档门禁与基线对比 | 241 工程通过；基线不增；重复指标下降 | 已完成 |

## 5. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| P0 任务文档与基线（本文件） | TASK398 计划与统计 | 是 | 是（文档门禁通过；基线 21 类 12901 处对账通过） |
| P1 `ObjectId` 跨边界语义与解析入口 | `ObjectId`/`Entity`/`EntityResolver`/`ObjectIdManager`/`SessionRouter`/`SessionScope` | 是 | 是（`EntityResolverTests` 4 用例通过；实体构造/释放统一走 `EntityResolver`，无新增平行注册表） |
| P2 Worktree 垂直样板 | `WorktreeEntity`/`WorktreeCanonicalRecord`/`WorktreeCreateContext`/创建恢复保存中间件/`AgentWorktreeSession` 边界投影 | 是 | 是（Worktree 相关测试 123 通过；会话 DTO 构造点 2→1；路径原始类型声明 3424→3422） |
| P3 文件/MIME 垂直样板 | `FileContentEntity`/`McpOutputStorage`/`BinaryContentStorage`/`MimeExtensionCatalog`/`BinaryContentTypeCatalog`/Notebook `LanguageInfo` | 是 | 是（二进制内容存储测试 51 通过；MIME 单数据源与重复解析门禁通过；缩放/Notebook 为无文件身份纯值边界，使用强类型 MimeType/FileExtension） |
| P4 历史重复收口 | MIME/URL/hex/转换器/契约测试/零消费项 | 是 | 是（DurationConfirmGuard 13、Gh Browse 7、Web 校验 10、TypedValueJson 145 用例通过；零消费值对象已标注冻结） |
| P5 门禁与收尾 | `Verify-PrimitiveCatalog.py`/`Verify-DocMetadata.py`/`Verify-ConstClassification.py`/`Verify-JccaRegulation.py`/`Build-AllDomains.ps1` | 是 | 是（全仓 241 工程构建通过；值对象模板 18、登记表、准入/重复解析与基线对账通过） |

## 6. 样板复盘指标

| 指标 | 改造前 | 改造后 |
|---|---:|---:|
| Worktree 会话 DTO 构造点 | 2（保存中间件、恢复中间件各一份） | 1（`WorktreeCanonicalRecord.BuildSession` 统一投影） |
| Worktree 中间件间传递的规范字段 | 路径/分支/提交字段多处直接读取 | 仅传递 `WorktreeObjectId`，读取经 `EntityResolver` 解析规范记录 |
| Worktree 原始路径类型声明（基线分类） | 3424 | 3422 |
| 原始类型声明总基线 | 12903 | 12901 |
| JSON 值对象转换器重复样板 | 18 份 `HandleNull`/Null 分支/Write 样板 | 2 个公共基类承接，17 个转换器仅保留 Parse/Format 或范围 |
| 契约测试非法输入/null 用例 | 逐类型重复用例（约 178 行） | 参数化 `TypedValueJsonParameterizedTests` 57 用例覆盖 18 类型 |
| 文件内容记录存储消费点 | 路径/MIME/扩展名/大小散装投影 | `FileContentEntity` 持有强类型字段，MCP/Web 二进制存储按 `ObjectId` 解析后投影 DTO |

## 7. 执行约束

- 先完成 P1 身份底座，再按 P2/P3 垂直样板推进；前阶段退出判据未过不得进入下一阶段。
- 并行阶段只使用 w2/w3/w4，w1 不占用；共享文件（`primitive_catalog.yaml`、常量台账、基线、契约测试）由整合线统一修改。
- 不回退已合并值对象；不删除文件，确需移除按 AGENTS.md 归档到 `.xxx/`。
