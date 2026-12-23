#!/usr/bin/env python3
"""工具与命令表面四表对账（TASK168 S1）。

覆盖三处容易漂移的表面（组 ↔ node.yaml 的深度对账由 Verify-ToolGroupNodes.py / Verify-ToolNodes.ps1 负责）：

  表1  base.yaml（宿主基础工具）   ↔ 运行时注册工具（--live 调 `jcc mcp_list --json`）
  表2  cli_groups.yaml（组索引）   ↔ groups/<组>/ 目录 ↔ policies/<组>.yaml
  表3  CliSubCommand 枚举（非别名） ↔ CliCommandNodes.All（节点实现类）
  表4  profile cli-commands 声明    ↔ 节点 ID 集合

用法：
  python non_deliverables_tools/scripts/Verify-ToolSurface.py
  python non_deliverables_tools/scripts/Verify-ToolSurface.py --live=artifacts/bin/JoinCode/Debug/net10.0
退出码：0 全通过 / 1 有漂移 / 2 环境不满足（--live 指定的 exe 不存在）。

附表5 工具声明中立性：node.yaml 的 description 与 tool_catalog.yaml 的 summary
不得出现「requires/需要/仅支持/仅限 … provider/供应商」式专属文案；工具始终可调，
能力不支持由运行时错误告知 LLM。
"""
from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
BASE_TOOLS = ROOT / "resources/tools/base.yaml"
CLI_GROUPS = ROOT / "resources/tools/cli_groups.yaml"
POLICIES = ROOT / "resources/tools/policies"
GROUPS_DIR = ROOT / "modules/tools/cli_nodes/groups"
BASE_PROFILE = ROOT / "resources/profiles/base.yaml"
SUBCOMMAND_ENUM = ROOT / "modules/abstractions/abstractions_primitives_utils/src/constants/cli_ansi/CliSubCommand.cs"
COMMAND_NODES = ROOT / "modules/apps/cli/core/commands/core/CliCommandNodes.cs"


def kebab(name: str) -> str:
    """PascalCase → kebab-case（与 CliCommandNodes 的节点 ID 规则一致）。"""
    return re.sub(r"(?<!^)(?=[A-Z])", "-", name).lower()


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8")


def ids_in_block(text: str, header: str, id_indent: int) -> list[str]:
    """取 `header:` 段内指定缩进的 `- id:` 列表（段结束 = 缩进更少的非空行）。"""
    lines = text.splitlines()
    result: list[str] = []
    inside = False
    base_indent = 0
    for line in lines:
        if not inside:
            m = re.match(rf"^(\s*){re.escape(header.split(':')[0])}:\s*$", line)
            if m:
                inside = True
                base_indent = len(m.group(1))
            continue
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        indent = len(line) - len(line.lstrip())
        if indent <= base_indent:
            break
        m = re.match(rf"^\s{{{id_indent}}}-\s*id:\s*(\S+)\s*$", line)
        if m:
            result.append(m.group(1))
    return result


def base_tool_ids() -> list[str]:
    return ids_in_block(read(BASE_TOOLS), "tools", 2)


def profile_cli_command_ids() -> list[str]:
    """跨 base 分片收集 cli-commands 节点（P0 起消费点在 base/*.yaml，不在 base.yaml 本体）。"""
    files = [BASE_PROFILE]
    for relative in re.findall(r"^\s*-\s+(base/[\w.\-]+\.yaml)\s*$", read(BASE_PROFILE), re.M):
        files.append(ROOT / "resources/profiles" / relative)
    result: list[str] = []
    for path in files:
        result.extend(ids_in_block(read(path), "cli-commands", 6))
    return result


def cli_group_rows() -> list[dict]:
    rows: list[dict] = []
    for line in read(CLI_GROUPS).splitlines():
        m = re.match(r"^\s{2}-\s*id:\s*(\S+)\s*$", line)
        if m:
            rows.append({"id": m.group(1), "tools": None, "tool_ids": []})
            continue
        if not rows:
            continue
        m = re.match(r"^\s{4}tools:\s*(\d+)\s*$", line)
        if m:
            rows[-1]["tools"] = int(m.group(1))
            continue
        m = re.match(r'^\s{4}tool_ids:\s*\[(.*)\]\s*$', line)
        if m:
            rows[-1]["tool_ids"] = re.findall(r'"([^"]+)"', m.group(1))
    return rows


def enum_members() -> tuple[list[str], list[str]]:
    """返回 (非别名成员 kebab 列表, 别名映射列表)。

    逐行解析：SubCommandInfo 的文本里可能含逗号（Example），不能用跨行正则截断；
    成员一定独占一行且以逗号结尾。
    """
    names: list[str] = []
    aliases: list[str] = []
    pending_value: str | None = None
    pending_alias: str | None = None
    for line in read(SUBCOMMAND_ENUM).splitlines():
        m = re.search(r'\[EnumValue\("([^"]+)"\)\]', line)
        if m:
            pending_value = m.group(1)
            pending_alias = None
            continue
        if pending_value and "IsAlias" in line and "true" in line:
            m2 = re.search(r'AliasOf\s*=\s*"([^"]+)"', line)
            pending_alias = m2.group(1) if m2 else "?"
            continue
        m = re.match(r"^\s*([A-Za-z_]\w*)\s*,\s*$", line)
        if m and pending_value:
            if pending_alias is not None:
                aliases.append(f"{pending_value} -> {pending_alias}")
            else:
                names.append(kebab(m.group(1)))
            pending_value, pending_alias = None, None
    return names, aliases


def command_node_ids() -> list[str]:
    text = read(COMMAND_NODES)
    # 节点清单已由 [NodeFactory] 源生成器汇总到 CliCommandNodes.All；
    # 脚本扫描节点类定义本身，不再依赖已删除的手写 new 清单。
    classes = re.findall(
        r"\[NodeFactory\(CliCommandNodes\.ConsumerId,\s*Id\)\]\s*\n\s*public\s+sealed\s+class\s+(\w+CliCommandNode)\s*:\s*CliCommandNodeBase",
        text,
    )
    if not classes:
        raise SystemExit("[FAIL] 未找到 [NodeFactory] 标注的 CliCommandNode 类，脚本需更新")
    return [kebab(name[:-len("CliCommandNode")]) for name in classes]


def live_tool_names(exe_dir: Path) -> list[str]:
    exe = exe_dir / "jcc.exe"
    if not exe.exists():
        print(f"[SKIP] --live 指定的 exe 不存在: {exe}")
        sys.exit(2)
    proc = subprocess.run([str(exe), "mcp_list", "--json"], capture_output=True, text=True,
                          encoding="utf-8", errors="replace", timeout=30)
    if proc.returncode != 0:
        print(f"[SKIP] mcp_list --json 失败: exit={proc.returncode}")
        sys.exit(2)
    payload = json.loads(proc.stdout)
    return [item["name"] for item in payload.get("data", [])]


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--live", metavar="EXE_DIR", help="含 jcc.exe 的目录；提供后跑表1 运行时对账")
    args = parser.parse_args()

    failures: list[str] = []
    base_ids = base_tool_ids()
    groups = cli_group_rows()
    enum_ids, aliases = enum_members()
    node_ids = command_node_ids()
    profile_ids = profile_cli_command_ids()

    # 表1：base.yaml ↔ 运行时工具
    print("\n=== 表1 base.yaml ↔ 运行时注册工具 ===")
    if args.live:
        live = set(live_tool_names(Path(args.live)))
        ghost = [t for t in base_ids if t not in live]
        print(f"base 工具 {len(base_ids)} 个；运行时 {len(live)} 个；幽灵 {len(ghost)} 个")
        for t in base_ids:
            print(f"  {'OK ' if t in live else 'GHOST'} {t}")
        if ghost:
            failures.append(f"base.yaml 引用了运行时不存在的基础工具: {', '.join(ghost)}")
    else:
        print(f"base 工具 {len(base_ids)} 个（未给 --live，跳过运行时对账）: {', '.join(base_ids)}")

    # 表2：组索引 ↔ 目录 ↔ 策略
    print("\n=== 表2 cli_groups.yaml ↔ groups/ ↔ policies/ ===")
    dirs = {p.name for p in GROUPS_DIR.iterdir() if p.is_dir()}
    group_ids = {g["id"] for g in groups}
    for g in groups:
        gid = g["id"]
        sum_ids = len(g["tool_ids"])
        count_ok = g["tools"] == sum_ids
        dir_ok = gid in dirs
        policy_ok = (POLICIES / f"{gid}.yaml").exists()
        print(f"  {gid:<8} tools={g['tools']} ids={sum_ids} dir={'OK' if dir_ok else 'MISS'} policy={'OK' if policy_ok else 'MISS'}")
        if not count_ok:
            failures.append(f"组 {gid}: tools={g['tools']} 与 tool_ids 条数 {sum_ids} 不一致")
        if not dir_ok:
            failures.append(f"组 {gid}: groups/{gid}/ 目录不存在")
        if not policy_ok:
            failures.append(f"组 {gid}: 缺 policies/{gid}.yaml")
    for extra in sorted(dirs - group_ids):
        failures.append(f"groups/{extra}/ 目录未登记到 cli_groups.yaml")
    policy_names = {p.stem for p in POLICIES.glob("*.yaml")}
    for extra in sorted(policy_names - group_ids):
        failures.append(f"policies/{extra}.yaml 无对应组")

    # 表3：枚举 ↔ 节点实现
    print("\n=== 表3 CliSubCommand 枚举 ↔ CliCommandNodes.All ===")
    enum_set, node_set = set(enum_ids), set(node_ids)
    print(f"  枚举(非别名) {len(enum_set)}，节点实现 {len(node_set)}，别名 {len(aliases)} 条")
    for missing in sorted(enum_set - node_set):
        failures.append(f"枚举 {missing} 没有对应 CliCommandNode")
    for extra in sorted(node_set - enum_set):
        failures.append(f"节点 {extra} 没有对应 CliSubCommand 枚举")
    for alias in aliases:
        print(f"  别名 {alias}")

    # 表4：profile 声明 ↔ 节点
    print("\n=== 表4 profile cli-commands ↔ 节点 ID ===")
    profile_set = set(profile_ids)
    print(f"  profile 声明 {len(profile_set)}，节点 {len(node_set)}")
    for missing in sorted(node_set - profile_set):
        failures.append(f"节点 {missing} 未在 base.yaml cli-commands 声明")
    for extra in sorted(profile_set - node_set):
        failures.append(f"profile 声明了不存在的命令节点 {extra}")

    # 表5：工具声明中立性 — 描述只写工具做什么，不写“需要 X 供应商”
    print("\n=== 表5 工具声明中立性 ===")
    exclusivity = re.compile(r"(requires|需要|仅支持|仅限).{0,16}(provider|供应商)", re.I)
    surfaces = [ROOT / "resources/tools/tool_catalog.yaml"] + sorted(GROUPS_DIR.glob("*/node.yaml"))
    neutral_hits: list[str] = []
    for surface in surfaces:
        for lineno, line in enumerate(surface.read_text(encoding="utf-8").splitlines(), 1):
            stripped = line.strip()
            if (stripped.startswith("summary:") or stripped.startswith("description:")) and exclusivity.search(stripped):
                neutral_hits.append(f"{surface.relative_to(ROOT).as_posix()}:{lineno}: {stripped}")
    if neutral_hits:
        for hit in neutral_hits:
            failures.append(f"工具声明含供应商专属文案: {hit}")
    else:
        print("  [OK] 工具描述无供应商专属文案")

    print()
    if failures:
        for f in failures:
            print(f"[FAIL] {f}")
        return 1
    print("[OK] 工具与命令表面四表一致")
    return 0


if __name__ == "__main__":
    sys.exit(main())
