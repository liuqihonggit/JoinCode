# 运行时错误词典

> ⚠️ 本文件由 `non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py` 生成，**不要手改**；改数据源后运行 `python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py` 重新生成（CI 校验是否过期）。

> 唯一来源是 [resources/errors/catalog.yaml](../../resources/errors/catalog.yaml)。代码负责抛错与行为（枚举），本表负责「错误码 → 含义 → 常见原因 → 下一步」的可读组织；门禁 `Verify-ErrorCatalog.py` 对账枚举成员。

## 标准错误码 ErrorCode（33）

| 错误码 | 枚举成员 | 标题 | 常见原因 | 下一步 |
|---|---|---|---|---|
| `WF001` | `WorkflowGeneral` | 工作流通用错误 | 工作流定义或执行中出现未归类的失败 | 查看错误上下文中的工作流节点与输入，核对工作流定义 |
| `WF003` | `WorkflowExecution` | 工作流执行失败 | 某个工作流步骤返回失败，或状态机无法继续推进 | 定位失败步骤，检查该步骤输入与前置条件后重试 |
| `WF005` | `WorkflowHookExecution` | 工作流钩子执行失败 | 工作流钩子（hook）执行抛错或超时 | 查看钩子命令与输出日志，确认钩子脚本可执行后重试 |
| `WF006` | `WorkflowConditionEvaluation` | 工作流条件判定失败 | 条件表达式求值异常，或引用了不存在的变量 | 检查条件表达式语法与可用上下文变量 |
| `CFG001` | `ConfigurationGeneral` | 配置通用错误 | 配置加载或合并过程中出现未归类问题 | 检查配置文件格式与路径，运行 /doctor 查看配置诊断 |
| `CFG002` | `ConfigurationMissing` | 缺少配置项 | 必需的配置项或配置文件不存在 | 按错误提示补齐配置项或文件，参考 docs/reference/config-files.md |
| `CFG003` | `ConfigurationInvalid` | 配置不合法 | 配置值的类型、枚举或范围不符合约束 | 对照提示中的期望值与当前值，修正配置后重试 |
| `CFG004` | `ConfigurationParseError` | 配置解析失败 | 配置文件存在 YAML/JSON 语法错误 | 检查语法与缩进并用解析器校验，修复后重试 |
| `API001` | `ApiGeneral` | API 通用错误 | 模型或外部 API 调用出现未归类失败 | 查看附带的状态码与响应体，确认服务可用性 |
| `API002` | `ApiConnection` | API 连接失败 | 网络不可达、DNS/TLS 失败或代理连接异常 | 检查网络、代理与 endpoint 配置后重试 |
| `API003` | `ApiTimeout` | API 超时 | 请求在超时时间内未返回 | 检查网络与服务延迟，必要时调整超时参数 |
| `API004` | `ApiRateLimit` | API 限流 | 触发供应商速率限制（通常为 HTTP 429） | 按退避策略重试，或降低并发与请求频率 |
| `API005` | `ApiAuthentication` | API 鉴权失败 | API Key 缺失、无效或已过期（HTTP 401） | 运行 /login 检查凭据，或设置对应供应商的环境变量 |
| `API006` | `ApiAuthorization` | API 无权限 | 身份有效但无权访问该模型或资源（HTTP 403） | 核对账号权限、模型开通状态或组织策略 |
| `API007` | `ApiResponseError` | API 响应错误 | 响应格式不可解析，或返回业务错误码 | 查看响应体与请求参数，确认接口协议与版本 |
| `API008` | `ApiServerError` | API 服务端错误 | 供应商返回 5xx，或服务暂时不可用 | 等待后重试，或切换供应商/端点 |
| `API009` | `ApiValidation` | API 参数校验失败 | 请求参数不满足接口 schema（HTTP 400/422） | 按错误信息修正模型名、消息结构或参数 |
| `API010` | `ApiOAuth` | API OAuth 失败 | OAuth 授权或刷新令牌流程失败 | 重新登录授权，检查客户端配置与回调地址 |
| `API011` | `ApiRetryExhausted` | API 重试耗尽 | 连续重试后仍然失败 | 查看最后一次错误原因，排查网络、配额或凭据 |
| `CE001` | `CodeExecutionGeneral` | 代码执行通用错误 | 代码执行通道出现未归类失败 | 查看 stderr 与退出码，确认运行环境可用 |
| `CE003` | `CodeExecutionCompilation` | 代码编译失败 | 编译或构建阶段报错 | 查看编译错误并修复源码或依赖 |
| `CE004` | `CodeExecutionRuntime` | 代码运行失败 | 可执行程序在运行期报错 | 查看 stderr、堆栈与退出码定位原因 |
| `PERM001` | `PermissionDenied` | 权限被拒绝 | 操作未获得策略或用户授权 | 请求确认，或调整权限模式与策略 |
| `PERM002` | `PermissionToolDenied` | 工具调用被拒绝 | 该工具在当前权限模式下被禁止 | 检查权限模式与工具策略，必要时由用户批准 |
| `PERM003` | `PermissionPathDenied` | 路径访问被拒绝 | 目标路径超出允许工作区，或命中路径规则 | 在允许目录内操作，或调整路径授权 |
| `PERM004` | `PermissionInvalidMode` | 权限模式非法 | 权限模式值不在支持集合中 | 使用受支持的权限模式（如 default、acceptEdits、plan）后重试 |
| `MCP002` | `McpProtocol` | MCP 协议错误 | MCP 握手或消息不符合协议 | 检查 MCP 服务版本与通信配置 |
| `MCP004` | `McpToolNotFound` | 未找到 MCP 工具 | 请求的工具名未在已连接的 MCP 服务中注册 | 查看已启用的 MCP 服务与工具名拼写 |
| `MCP005` | `McpInstanceCreation` | MCP 实例创建失败 | MCP 服务启动或连接失败 | 检查 MCP 启动命令、参数与依赖是否可执行 |
| `VAL005` | `ValidationVariableResolution` | 变量解析失败 | 模板或表达式引用的变量不存在 | 检查变量名与当前上下文可用的变量 |
| `CTX001` | `ContextOverflow` | 上下文溢出 | 输入超出模型上下文窗口 | 压缩或裁剪历史，或切换到更大上下文的模型 |
| `GEN001` | `General` | 通用错误 | 未归类的一般错误 | 查看错误详情与日志 |
| `GEN004` | `OperationCancelled` | 操作已取消 | 用户或上层取消导致操作中止 | 如需继续请重新发起操作 |

## 工具错误码 ToolErrorCode（27）

| 错误码 | 枚举成员 | 标题 | 常见原因 | 下一步 |
|---|---|---|---|---|
| `PM001` | `ParameterMissingRequired` | 缺少必填参数 | 调用未提供 schema 中标记为 required 的参数 | 按工具 schema 补全必填参数后重试 |
| `PM002` | `ParameterMissingOptionalButRequired` | 条件必填参数缺失 | 参数本身可选，但在当前模式或与其他参数组合时变成必填 | 查看工具说明中的条件必填规则并补齐参数 |
| `SV001` | `SchemaValidationTypeMismatch` | 参数类型不匹配 | 传入值类型与 schema 声明不符 | 按 schema 传入正确的 JSON 类型 |
| `SV002` | `SchemaValidationOutOfRange` | 参数超出范围 | 数值或长度超出 minimum/maximum 约束 | 将参数调整到 schema 允许的范围内 |
| `SV003` | `SchemaValidationUnknownField` | 未知参数字段 | 传入了 schema 未声明的字段 | 移除拼写错误或多余的字段 |
| `SV004` | `SchemaValidationFormatError` | 参数格式错误 | 值不符合 format 或 pattern 约束 | 按 schema 格式（路径、URL、枚举等）修正参数 |
| `SV005` | `DurationConfirmRequired` | 时长参数需要二阶段确认 | 时长参数换算后超过确认阈值，需 AI 复核秒/毫秒数量级（工具未执行） | 原样重发并附确认码执行，或附取消码作废后重新发起 |
| `PD001` | `PermissionDeniedByPolicy` | 被策略拒绝 | 工具策略或权限规则禁止此次调用 | 查看授权拒绝原因，必要时申请用户确认或调整策略 |
| `PD002` | `PermissionDeniedByUser` | 被用户拒绝 | 用户在确认对话框中拒绝了此次调用 | 尊重用户决定，说明理由后再请求 |
| `PD00B` | `PermissionDeniedByAgentRestriction` | 被代理限制拒绝 | 当前代理可用的工具或范围受限 | 在当前代理权限范围内调用，或交由主代理执行 |
| `PD003` | `PermissionDeniedByRemotePolicy` | 被远端策略拒绝 | 服务端或宿主策略拒绝此次调用 | 查看远端策略说明并调整请求 |
| `PD004` | `PermissionDeniedByFeatureFlag` | 被开关拒绝 | 对应功能开关关闭导致工具不可用 | 检查并开启相关开关后重试 |
| `PD005` | `PermissionDeniedByHook` | 被钩子拒绝 | 前置或后置 hook 拦截了此次调用 | 查看 hook 输出与配置，调整命令或 hook 规则 |
| `PR001` | `PermissionRequiredNoHandler` | 需要确认但没有处理器 | 工具要求用户确认，但当前环境没有交互处理器 | 在可交互环境中运行，或配置无人值守/自动批准策略 |
| `PR002` | `PermissionRequiredPendingConfirmation` | 等待用户确认 | 调用已发起确认请求，结果尚未返回 | 等待确认结果，或提示用户处理确认对话框 |
| `TNF001` | `ToolNotFoundInRegistry` | 工具未注册 | 工具名不在工具注册表中 | 检查工具名拼写与已启用的工具组 |
| `TNF002` | `HandlerNotFoundInContext` | 处理程序不存在 | 工具已注册，但当前上下文未装配对应处理器 | 检查对应零件/服务装配与开关 |
| `EF001` | `ExecutionFailedException` | 执行异常 | 工具执行抛出未归类异常 | 查看错误详情与日志定位异常点 |
| `EF002` | `ExecutionFailedTimeout` | 执行超时 | 工具执行超过允许的时长 | 缩小任务范围，或调整对应超时参数 |
| `EF003` | `ExecutionFailedNoResult` | 执行无结果 | 执行完成但没有产出可返回的结果 | 检查输入与执行环境，必要时重试 |
| `EF004` | `ExecutionFailedGatewayUnavailable` | 执行网关不可用 | 委托执行所需的网关或服务不可用 | 检查网关服务与连接状态后重试 |
| `EF005` | `UpstreamTransient` | 上游瞬态故障 | 传输层失败、上游 5xx 或单次请求超时（可恢复） | 托管层按预算自动重试；耗尽后查看最后错误并换用只读工具确认状态 |
| `EF006` | `UpstreamRateLimited` | 上游限流 | 上游返回 429 或带限流特征的 403（可恢复） | 托管层按预算自动重试；耗尽后稍后手动重试或减少并发 |
| `CNL001` | `CancelledByUser` | 用户取消 | 用户主动中止了操作 | 如需继续请重新发起操作 |
| `CNL002` | `CancelledBySiblingError` | 因同批错误取消 | 并行或同批其他任务失败导致本任务取消 | 先修复同批失败项再重试 |
| `CNL003` | `CancelledByTimeout` | 因超时取消 | 操作超过总时限被取消 | 缩短操作范围，或调整超时设置 |
| `CNL004` | `DurationConfirmCancelled` | 时长参数确认已取消 | AI 回传取消码主动作废本次时长调用，工具未执行（受控结局，非故障） | 用正确的时长数值或改用其他命令重新发起，新调用不要带回传码 |
