---
name: skill-creator
description: 编写或修订 jcc 技能（SKILL.md）。当用户要新建技能、把重复流程沉淀为技能、或修正 /skills 里提示无效的技能文件时使用。
tags: meta, skill, authoring
allowed_tools: read, write, edit, bash
---
# 技能创作指南

技能是一段可复用的工作流说明：模型只在命中场景时才按它执行，避免把长流程塞进系统提示词。

## 适用时机

- 用户说「把这个流程做成技能」「写个技能」「/skills 里没有我要的」。
- 某套步骤已经重复出现两次以上，值得固化为 SKILL.md。

## 存放位置与生效方式

| 级别 | 路径 |
|------|------|
| 用户级（跨项目） | `~/.jcc/skills/<name>/SKILL.md`（Windows: `%USERPROFILE%\.jcc\skills\<name>\SKILL.md`） |

`<name>` 用小写字母、数字、连字符，且与 frontmatter 的 `name` 保持一致。保存后在 jcc 里运行 `/skills` 确认它出现在「用户技能」分组；`/skills info <name>` 可看加载结果。

## frontmatter 必填与可选字段

| 字段 | 必填 | 说明 |
|------|------|------|
| `name` | 是 | 技能名，调用时用 `/name` 或 skill 工具的 name |
| `description` | 是 | 一句话说明「做什么 + 何时用」，控制在 250 字以内（列表里会被截断） |
| `tags` | 否 | 逗号分隔，用于分组 |
| `allowed_tools` | 否 | 逗号分隔，技能执行期间自动授权的工具名，如 `read, write, edit, bash` |
| `context` | 否 | `inline`（默认，注入当前会话）或 `fork`（子智能体执行） |
| `disable_model_invocation` | 否 | `true` 时只允许用户手动触发，模型不可自动调用 |

frontmatter 必须从文件第一行 `---` 开始，以单独一行的 `---` 结束；缺少 `name` 或 `description` 的文件会在 `/skills` 顶部报错且不会生效。

## 写作要求

1. 用祈使句写步骤（「先读原文件」「运行校验」），不要写「你应该」。
2. 只写模型无法自行推导的信息：路径约定、字段名、命令、判据、踩坑条件。
3. 正文按「何时用 → 步骤 → 验收 → 失败处置」组织，控制在 100 行以内；细节多就往 `references/` 放并在正文给检索指引。
4. 明确写出失败时怎么办：缺依赖、文件不存在、命令非零退出时，第一条输出必须是「错误原因 + 一条可执行的修复命令」，不要静默降级。
5. 需要确定性计算或反复重写的代码，放进技能目录的 `scripts/` 并以 `bash` 调用，不要把大段脚本抄进正文。

## 完成后自检

1. 运行 `/skills info <name>`：能看到名称、描述、来源路径。
2. 运行 `/skills`：没有「无法加载」报错段落。
3. 对照触发话术与 `description`：用户换一种说法时是否也能命中。
