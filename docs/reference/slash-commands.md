# 斜杠命令全表

> ⚠️ 本文件由 `python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py` 从源码生成，**不要手改**；改命令/参数请改源码特性后重新生成。

源码特性 `[ChatCommand]` 共注册 **99** 个命令，其中 `/help` 可见 **85** 个，隐藏 **14** 个（别名与诊断用途）。

分类口径与 `/help` 一致。`参数` 列为 `[ChatCommandArg]` 声明；`MCP` 表示该命令同时暴露为 MCP 工具。

## Agent

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/advisor` | 配置顾问模型 | model=off | — | — | — |
| `/agents` | 查看和管理代理 | action=list\|info\|resume-all, name | agent | — | — |
| `/assistant` | 长期助手模式 | action=on\|off\|status | — | — | — |
| `/buddy` | 查看你的伙伴精灵 | — | — | — | 是 |
| `/generate` | 生成代码 | description* | — | — | — |
| `/memory` | 编辑记忆文件 | action=list\|search\|add\|edit\|open\|db\|stats\|health\|cleanup | mem | — | — |
| `/plan` | 计划模式管理 | action=on\|off\|status\|open, description | — | 是 | — |
| `/room` | 多模型聊天室：开场 / 发言 / 看记录 / 看账单 / 管额度 | action=init\|new\|ls\|in\|out\|say\|log\|who\|topup\|rejoin\|model\|help, args | chatroom, cr | — | — |
| `/switch` | 切换查看指定子代理输出 | target | — | — | — |
| `/ultraplan` | 超级计划模式：深度规划+执行 | goal, steps, execute | up | — | — |

## Auth

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/login` | 登录到 AI 服务 | provider, oauth | — | — | — |
| `/logout` | 登出 AI 服务 | provider | — | — | — |
| `/oauth-refresh` | 刷新 OAuth Token | provider | — | — | 是 |
| `/privacy-settings` | 管理隐私设置 | action=show\|telemetry\|analytics\|crash-reports, value=on\|off | — | — | — |
| `/trust` | 管理工作区信任目录 | action=list\|add\|remove\|clear | — | — | — |

## Bridge

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/bridge` | Bridge 远程控制管理 | action=qr\|sessions\|status\|connect\|disconnect | rc | — | — |
| `/bridge-kick` | 断开指定Bridge连接 | session-id* | — | — | — |
| `/peers` | 列出对等节点 | — | remote | — | 是 |

## Code

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/add-dir` | 添加额外的工作目录 | path*, remember | — | — | — |
| `/analyze` | 分析代码 | code* | — | 是 | — |
| `/code-index` | 构建或重建代码索引（符号/调用/依赖图） | — | — | 是 | — |
| `/commit` | 创建 Git 提交 | message | — | — | — |
| `/diff` | 查看未提交变更与逐轮差异 | scope=files\|cached | — | 是 | — |
| `/eval-builder` | 构建审查评测：在历史 PR 上对比 REVIEW.md 改动前后的 /review 结果 | limit | — | 是 | — |
| `/execute` | 在沙箱中编译并执行 C# 代码 | code | — | — | — |
| `/files` | 列出当前上下文中的文件 | — | — | 是 | — |
| `/review` | 审查 Pull Request 或代码变更 | pr_number, fish, stack, comment | — | 是 | — |
| `/security-review` | 对当前分支变更进行安全审查 | fish | — | 是 | — |
| `/worktree` | 管理智能体 Git Worktree | action=list\|create\|status\|remove\|cleanup, options | — | — | — |

## Config

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/compaction` | 查看或切换上下文压缩策略（默认 claude-code：多轮微压缩+摘要）与模型主动压缩 | action=status\|mode\|model, value | compact-mode | — | — |
| `/config` | 管理配置设置 | action=list\|get\|set\|remove\|where\|check\|guide, key, value | — | — | — |
| `/doctor` | 诊断环境配置和依赖 | — | dr | — | — |
| `/env` | 显示环境变量 | filter | — | — | — |
| `/init` | AI驱动初始化项目配置文件 | mode=quick | — | — | — |
| `/permissions` | 管理权限规则和工作区目录 | action=list\|add\|remove\|clear\|workspace\|pending, args | perm | — | — |
| `/profile` | 查看或切换运行时配置档 | — | — | — | — |
| `/reset-config` | 重置配置文件到默认状态（需确认；非交互加 --yes） | scope=all\|auth\|settings\|trust\|onboarding | — | — | — |
| `/sandbox-toggle` | 切换沙箱模式 | action=on\|off\|status\|exclude\|switch | sandbox | — | 是 |
| `/theme` | 切换控制台主题 | theme=dark\|light\|auto\|dark-daltonized\|light-daltonized\|dark-ansi\|light-ansi\|catppuccin\|tokyo-night\|nord\|rose-pine\|gruvbox | color | — | — |
| `/vim` | 切换 Vim 输入模式（无参数时切换） | action=on\|off | — | — | — |

## Info

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/ask` | 需求澄清模式 — AI 多轮提问帮你明确需求 | description | ?? | — | — |
| `/context` | 显示当前会话上下文统计 | — | — | — | — |
| `/help` | 显示常用命令、搜索关键词或查看命令帮助 | — | ? | 是 | — |
| `/insights` | AI生成会话洞察分析 | mode=stats\|deep\|report | — | — | — |
| `/release-notes` | 查看版本发布说明 | version | — | — | 是 |
| `/stats` | 查看会话统计 | scope=today\|total\|7d\|30d\|all\|session | stat | 是 | — |
| `/status` | 显示版本、模型、账户、API连接和工具状态 | — | — | 是 | — |
| `/usage` | 查看速率限制用量 | — | rate-limit | — | — |
| `/version` | 显示版本信息 | — | — | — | — |

## Law

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/falv` | 结构化推理引擎（假定→验证→事实） | action=--status\|--judge\|--evidence\|--continue\|--budget\|--cone\|--conflict\|--reset | — | — | — |

## Model

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/cost` | 显示使用成本统计 | scope=today\|session\|total | — | 是 | — |
| `/effort` | 调整推理力度 | level=low\|medium\|high\|max\|auto\|unset | — | — | — |
| `/extra-usage` | 查看额外用量信息 | — | — | — | 是 |
| `/fast` | 切换快速模式（使用更小/更快的模型） | state=on\|off | — | — | — |
| `/model` | 切换或查看模型 | model_id | — | — | — |
| `/rate-limit-options` | 配置速率限制选项 | action=show | — | — | 是 |
| `/sampling` | 查看或设置采样参数（温度/最大Token） | temperature, maxTokens | — | — | — |
| `/thinkback` | 回放 AI 的思考过程 | count | — | — | — |
| `/vendor` | 查看或切换 LLM 供应商 | name=openai\|anthropic\|deepseek\|azure\|agnes\|sensenova\|bedrock\|zhipu\|jev\|list | — | — | — |

## Other

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/simple` | 切换精简模式 | — | — | — | — |

## Platform

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/chrome` | Chrome 浏览器集成 | action=connect\|disconnect\|install\|toggle\|status | — | — | 是 |
| `/desktop` | 将会话转移到桌面应用 | — | app | — | 是 |
| `/ide` | IDE 集成管理 | action=detect\|connect\|disconnect\|status\|open, file_path | — | — | 是 |
| `/mobile` | 移动端连接 | action=start\|stop\|url | ios, android | — | 是 |

## Session

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/brief` | 切换简要消息模式 | state=on\|off | — | — | — |
| `/clear` | 清空聊天历史并释放上下文 | — | reset, new, cls | — | — |
| `/compact` | 压缩对话上下文以节省 Token，可选自定义摘要指令 | instructions | comp | 是 | — |
| `/exit` | 退出程序 | — | x | — | — |
| `/fork` | 创建当前对话的分支 | name | — | — | — |
| `/history` | 查看聊天历史 | — | hist | 是 | — |
| `/rename` | 重命名当前会话 | new_name* | — | — | — |
| `/resume` | 恢复之前的会话 | session-id | continue | — | — |
| `/rewind` | 恢复代码和/或对话到之前的状态 | target=last\|all\|summarize | checkpoint | — | — |
| `/session` | 管理历史会话 | action=list\|resume\|delete, id | sessions | — | — |

## Social

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/btw` | 快速向 AI 提一个侧边问题 | question* | — | — | — |
| `/feedback` | 提交反馈 | feedback | bug | — | 是 |
| `/share` | 生成可分享的对话内容 | — | — | — | — |
| `/stickers` | 获取贴纸 | — | — | — | — |
| `/voice` | 切换语音输入模式 | action=on\|off\|status\|start\|stop\|record | — | — | — |

## System

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/copy` | 复制最近的 AI 回复到剪贴板（/copy N 复制第N条） | target=code\|c\|1\|2\|3 | — | — | — |
| `/debuglog` | 显示运行流程全貌（初始化\|警告\|错误\|日志\|系统提示词） | flags=-a\|--all\|-e\|--error\|-w\|--warn\|-i\|--init\|-p\|--prompt\|-l\|--log\|-c\|--clear | — | — | — |
| `/diag` | 查看崩溃快照和诊断信息 | action=recent\|fence\|ack\|detail, name | — | — | 是 |
| `/export` | 导出对话到文件或剪贴板 | target=--clipboard | — | — | — |
| `/heapdump` | 生成堆转储用于诊断 | — | — | — | 是 |
| `/statusline` | 切换状态栏显示 | action=on\|enable\|off\|disable\|format\|align, template, value=left\|center\|right\|spread | — | — | — |
| `/summary` | 显示当前会话摘要 | — | — | — | — |
| `/tag` | 为当前会话添加或管理标签 | action=add\|remove\|list, tag_name | — | — | — |
| `/upgrade` | 检查并执行自升级 | action=check\|force\|download\|apply\|auto | — | — | — |
| `/workflows` | 管理工作流 | action=list\|run\|resume\|status, name | — | — | — |

## Task

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/goal` | 目标自主循环引擎 — 持续执行直到目标达成并由 AI 主动关闭 | subcommand=status\|list\|show\|pause\|resume\|clear\|stop\|off\|cancel, objective, constraint, verify, budget, cron | — | — | — |
| `/proactive` | 主动执行模式 | action=on\|off\|pause\|resume\|status | — | — | — |
| `/tasks` | 列出和管理后台任务 | action=list\|kill\|detail\|create\|update\|complete\|todo | task, bashes | 是 | — |

## Tools

| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |
|---|---|---|---|---|---|
| `/hooks` | 管理 Hook 配置 | action=list\|add\|remove\|test, args | — | — | — |
| `/install` | 让 AI 执行安装任务 | package* | — | — | — |
| `/install-github-app` | 设置 JoinCode GitHub Actions 工作流 | — | — | — | — |
| `/mcp` | 管理 MCP 服务器 | action=list\|status\|add\|enable\|disable\|reconnect\|remove\|events, args | — | — | — |
| `/plugin` | 管理插件 | action=list\|install\|enable\|disable\|uninstall\|reload\|validate, name | plugins, marketplace | — | — |
| `/skills` | 查看可用技能（内置 / 用户技能与自定义命令） | action=list\|info, skill-name | — | — | — |
| `/tools` | 显示可用工具列表（/tools <关键词> 过滤） | — | — | 是 | — |

---

刷新方式：`python scripts/generate_slash_cli_node.py` 同步 help.txt/node.yaml，再 `python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py` 重生成参考页；一致性由 `non_deliverables_tools/scripts/Verify-SlashCommandPolicies.py` 把门。
