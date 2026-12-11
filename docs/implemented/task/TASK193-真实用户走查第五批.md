# TASK193 真实用户走查第五批（日常命令与自我诊断）

- 状态：进行中（2026-12-12）
- 起点基线：`a48fd2e5c`（PR #983 合并后的 main，其上又合了 #984），分支 `w2` 与 `origin/main` 同步。
- 规矩继承 [TASK191](./TASK191-真实用户走查第三批.md) §1 与 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口（命令 + stdout/stderr + 退出码）、无复现不修、一次一个根因、三路径复验、P1→P3 排序、不删文件、不自动 pull、不并行提交。

## 1. 本批额外约束

1. 每条问题先写「输入—预期—实际—证据」，再改代码。
2. 同一命令族的同类问题合并成一个 commit；不同根因分开。
3. 修复后至少跑「成功 / 失败 / 边界」三条路径，并在 §4 记录四元组。
4. 触碰生成器必须 `--no-incremental` 重建；改 CLI 帮助/描述必须重跑 `Gen-UserReferenceDocs.py`。
5. 本批转向「日常真会用到的命令」：自我诊断、会话、配置、目标与计划、导出/分享等；不重复 TASK189–192 已修项。

## 2. 问题台账

| # | 真实输入 / 预期 | 修复前实际 | 级别 | 处置 |
|---|-----------------|------------|------|------|
| 1 | `/skills` 应告诉我在本产品自己的目录里放技能 | 空态只给 `.trae/commands`（别家产品的目录）与 `~/.jcc/commands`；而加载器根本不扫 `.jcc/commands`——按产品名建目录完全不生效 | P2 | 已修：`ProjectCommandDirs` 增加 `.jcc/commands`；空态改为 `.jcc` 优先 + 兼容目录说明；新增加载器契约测试 |

## 3. 修复落点映射

| # | 落点（文件 / 组件） | 说明 |
|---|---------------------|------|
| 1 | `CustomCommandLoader.ProjectCommandDirs`、`SkillsCommand.ListSkillsAsync`、`CustomCommandLoaderTests` | 目录常量用 `AppDataConstants` 拼；空态文案与测试同改，兼容目录不删 |

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|----------|--------|--------|------------------------|
| 项目级自定义命令目录 | `/skills` 空态引导、会话加载器 | ✅ | `jcc slash_call /skills --format text` → `项目级: .jcc/commands/<skill-name>.md` / `用户级: ~/.jcc/commands/<skill-name>.md` / `兼容: .claude/commands、.codex/commands、.trae/commands 同样会被加载`，exit 0；`CustomCommandLoaderTests` 13 passed（新增 `.jcc/commands` 契约用例） |

## 5. 未验证路径与残余风险

- 交互式 TUI 与 GUI 未在本批实操。
- 需要真实模型的对话回合不列为验收条件。
