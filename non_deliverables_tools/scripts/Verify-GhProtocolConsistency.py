#!/usr/bin/env python3
"""jcc-gh 协议一致性静态门禁 — 校验 jcc-gh.yaml 动作参数/别名 与 handler 特性 + gh_cli.yml 不漂移。

背景（ADR 0271 / TASK425 P13a）
-------------------------------
jcc-gh 的**执行绑定**仍由 handler 上的 [McpTool] / [McpToolParameter] / [McpToolOptions]
与 resources/tools/gh_cli.yml（long/short 别名、short_options）驱动；协议 YAML
resources/protocol/jcc-gh.yaml 是帮助/补全/schema/config 的对外投影真相。两条来源若各自
增删参数或别名而不同步，帮助与实际可绑定参数就会分叉。本脚本纯源码静态比对，不运行任何 exe。

权威方向（边界）
  - 对外出口（--help / --jcc-complete / --jcc-schema / --jcc-config）：以 jcc-gh.yaml 为准。
  - 执行期参数绑定：以 handler 特性 + gh_cli.yml 为准（反射调度在 GhDispatcher 既有路径内）。
  - 本门禁锁定两侧一致：任何一侧新增/删除参数或别名，另一侧必须同步；无法由协议模型直接派生
    绑定 schema（[McpTool] 绑定与既有反射调度限制），故以静态一致门禁作为漂移防线。

判定项
  1. YAML 中 id 以 Gh 开头的动作节点，必须对应一个 handler [McpTool] 工具。
  2. YAML 非别名参数（无 aliasOf）必须是 handler 已声明参数或公共选项。
  3. YAML 别名条目：kebab key 必须出现在 gh_cli.yml 对应工具的 long/short 别名表；
     aliasOf 目标（kebab→snake）必须是 handler 已声明参数或公共选项。
  4. gh_cli.yml long/short 别名目标已声明时，YAML 必须有对应别名条目。
  5. gh_cli.yml short_options 目标已声明时，YAML 目标参数必须带匹配的 shortName。
  6. 每个 handler [McpTool] 工具都必须出现在 YAML 动作树中。

用法：
  python non_deliverables_tools/scripts/Verify-GhProtocolConsistency.py
退出码：0 一致 / 1 有漂移 / 2 输入缺失或解析失败。
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PROTO_YAML = ROOT / "resources" / "protocol" / "jcc-gh.yaml"
GH_CLI_YML = ROOT / "resources" / "tools" / "gh_cli.yml"
HANDLER_DIR = ROOT / "modules" / "tools" / "gh" / "handlers"
ENUM_FILE = ROOT / (
    "modules/abstractions/abstractions_primitives_utils/src/constants/"
    "tool_names/GitHubToolName.cs"
)

COMMON_OPTIONS = {
    "repo", "working_dir", "verbosity", "json_fields", "jq", "skip_lines", "start_line",
}

FAILURES: list[str] = []
CHECKED = 0


def fail(message: str) -> None:
    FAILURES.append(message)


def kebab_to_snake(name: str) -> str:
    return name.lstrip("-").replace("-", "_")


# ---------------------------------------------------------------------------
# 1. 枚举成员 -> 工具名（GitHubToolName.cs，[EnumValue("gh_x")] GhX,）
# ---------------------------------------------------------------------------
def parse_enum(text: str) -> dict[str, str]:
    mapping: dict[str, str] = {}
    pattern = re.compile(r'\[EnumValue\("([^"]+)"\)\]\s*(?:[^\n]*\n\s*)?(\w+)\s*,')
    for match in pattern.finditer(text):
        mapping[match.group(2)] = match.group(1)
    return mapping


# ---------------------------------------------------------------------------
# 2. handler 特性解析：工具成员 -> 已声明 snake 参数集合（跳过 CancellationToken / 进度回调）
# ---------------------------------------------------------------------------
def split_top_level(segments: str) -> list[str]:
    parts: list[str] = []
    depth = 0
    quote: str | None = None
    cur: list[str] = []
    for ch in segments:
        if quote:
            cur.append(ch)
            if ch == quote:
                quote = None
            continue
        if ch in ('"', "'"):
            quote = ch
            cur.append(ch)
            continue
        if ch in "([{":
            depth += 1
        elif ch in ")]}":
            depth -= 1
        if ch == "," and depth == 0:
            parts.append("".join(cur))
            cur = []
        else:
            cur.append(ch)
    if cur:
        parts.append("".join(cur))
    return [p.strip() for p in parts if p.strip()]


def param_name(segment: str) -> str | None:
    if "[McpToolOptions]" in segment:
        return "__options__"
    rest = re.sub(r"^\s*\[[^\]]*\]", "", segment).strip()
    if rest.startswith("ToolProgressCallback"):
        return "__progress__"
    decl = re.match(r"([\w\.]+?\??(?:\[\])?)\s+(@?\w+)\s*(?:=\s*(.*))?$", rest)
    if not decl:
        return None
    return decl.group(2).lstrip("@")


def parse_handlers() -> dict[str, set[str]]:
    tools: dict[str, set[str]] = {}
    attr_re = re.compile(r'\[McpTool\(GitHubToolNameEnumConstants\.(\w+),\s*"([^"]*)"')
    if not HANDLER_DIR.is_dir():
        fail(f"handler 目录不存在: {HANDLER_DIR}")
        return tools
    for source in sorted(HANDLER_DIR.rglob("*.cs")):
        text = source.read_text(encoding="utf-8")
        for match in attr_re.finditer(text):
            member = match.group(1)
            close = text.find("]", match.end())
            sig = re.search(r'public (?:async )?Task<ToolResult>\s*\w+\s*\(', text[close:])
            if not sig:
                fail(f"未找到工具方法签名: {member} @ {source.name}")
                continue
            paren_open = close + sig.end() - 1
            depth = 0
            quote: str | None = None
            i = paren_open
            while i < len(text):
                ch = text[i]
                if quote:
                    if ch == quote:
                        quote = None
                elif ch in ('"', "'"):
                    quote = ch
                elif ch == "(":
                    depth += 1
                elif ch == ")":
                    depth -= 1
                    if depth == 0:
                        break
                i += 1
            declared: set[str] = set()
            for segment in split_top_level(text[paren_open + 1:i]):
                name = param_name(segment)
                if name is None:
                    continue
                if name in ("cancellationToken", "cancellation", "__options__", "__progress__"):
                    continue
                declared.add(name)
            tools[member] = declared
    return tools


# ---------------------------------------------------------------------------
# 3. gh_cli.yml 极简解析（long_aliases / short_aliases / short_options）
# ---------------------------------------------------------------------------
def parse_gh_cli(text: str):
    long_aliases: dict[str, dict[str, str]] = {}
    short_aliases: dict[str, dict[str, str]] = {}
    short_options: dict[str, dict[str, str]] = {}
    section: str | None = None
    current_tool: str | None = None
    current_entry: dict[str, str] | None = None

    for raw in text.splitlines():
        stripped = raw.strip()
        if not stripped or stripped.startswith("#"):
            continue
        section_match = re.match(r"^(long_aliases|short_aliases|short_options|command_aliases):\s*$", stripped)
        if section_match:
            section = section_match.group(1)
            current_tool = None
            current_entry = None
            continue
        tool_match = re.match(r'^(gh_[A-Za-z0-9_]+):\s*$', stripped)
        if tool_match:
            current_tool = tool_match.group(1)
            current_entry = None
            continue
        if section in ("long_aliases", "short_aliases"):
            item = re.match(r'^- key:\s*"([^"]+)"', stripped)
            if item:
                current_entry = {"key": item.group(1), "target": ""}
                bucket = long_aliases if section == "long_aliases" else short_aliases
                bucket.setdefault(current_tool or "", {})[item.group(1)] = ""
                continue
            if current_entry is not None:
                target = re.match(r'^target:\s*"([^"]+)"', stripped)
                if target:
                    current_entry["target"] = target.group(1)
                    bucket = long_aliases if section == "long_aliases" else short_aliases
                    bucket.setdefault(current_tool or "", {})[current_entry["key"]] = target.group(1)
            continue
        if section == "short_options" and current_tool:
            opt = re.match(r'^"([^"]+)":\s*"([^"]+)"', stripped)
            if opt:
                short_options.setdefault(current_tool, {})[opt.group(1)] = opt.group(2)
    return long_aliases, short_aliases, short_options


# ---------------------------------------------------------------------------
# 4. jcc-gh.yaml 极简缩进树解析：动作节点（id Gh*）及其参数条目
# ---------------------------------------------------------------------------
def strip_scalar(value: str) -> str:
    value = value.strip()
    if len(value) >= 2 and value[0] == value[-1] and value[0] in ('"', "'"):
        value = value[1:-1]
    return value


def flatten(nodes: list[dict]) -> list[dict]:
    out: list[dict] = []
    for node in nodes:
        out.append(node)
        out.extend(flatten(node.get("children", [])))
    return out


def parse_protocol(text: str) -> list[dict]:
    nodes: list[dict] = []
    stack: list[dict] = []
    current_param: dict | None = None
    in_parameters = False

    for raw in text.splitlines():
        stripped = raw.strip()
        if not stripped or stripped.startswith("#"):
            continue
        indent = len(raw) - len(raw.lstrip(" "))

        if re.match(r"^subCommands:\s*$", stripped):
            in_parameters = False
            continue
        if re.match(r"^parameters:\s*$", stripped):
            in_parameters = True
            continue

        node_item = re.match(r"^- name:\s*(.+)$", stripped)
        if node_item:
            while stack and stack[-1]["indent"] >= indent:
                stack.pop()
            node = {"indent": indent, "id": "", "name": strip_scalar(node_item.group(1)), "params": []}
            if stack:
                stack[-1].setdefault("children", []).append(node)
            else:
                nodes.append(node)
            stack.append(node)
            current_param = None
            continue

        param_item = re.match(r"^- id:\s*(.+)$", stripped)
        if param_item and in_parameters and stack:
            current_param = {"name": "", "shortName": "", "aliasOf": "", "aliasValue": ""}
            stack[-1]["params"].append(current_param)
            continue

        field = re.match(r"^([A-Za-z]+):\s*(.*)$", stripped)
        if field:
            key, value = field.group(1), strip_scalar(field.group(2))
            if current_param is not None:
                if key == "name":
                    current_param["name"] = value
                elif key == "shortName":
                    current_param["shortName"] = value
                elif key == "aliasOf":
                    current_param["aliasOf"] = value
                elif key == "aliasValue":
                    current_param["aliasValue"] = value
            elif stack:
                if key == "id":
                    stack[-1]["id"] = value
                elif key == "name":
                    stack[-1]["name"] = value
    return flatten(nodes)


def tool_to_member(tool_name: str, enum_map: dict[str, str]) -> str:
    for member, value in enum_map.items():
        if value == tool_name:
            return member
    return ""


def resolve_member(node_id: str, handlers: dict[str, set[str]]) -> str:
    """YAML 动作节点 id → handler 成员名。

    根级单动作分组（如 api/browse/status/licenses）的 id 为 PascalCase 简称，
    handler 成员名带 Gh 前缀；其余动作节点直接以 Gh 成员名为 id。
    """
    if node_id.startswith("Gh"):
        return node_id
    candidate = f"Gh{node_id}"
    return candidate if candidate in handlers else node_id


def main() -> int:
    global CHECKED

    if not PROTO_YAML.is_file():
        print(f"找不到协议文件: {PROTO_YAML}")
        return 2
    if not GH_CLI_YML.is_file():
        print(f"找不到 gh_cli.yml: {GH_CLI_YML}")
        return 2

    enum_map = parse_enum(ENUM_FILE.read_text(encoding="utf-8"))
    handlers = parse_handlers()
    long_aliases, short_aliases, short_options = parse_gh_cli(GH_CLI_YML.read_text(encoding="utf-8"))
    yaml_nodes = parse_protocol(PROTO_YAML.read_text(encoding="utf-8"))

    yaml_by_member: dict[str, dict] = {}
    for node in yaml_nodes:
        if node["id"]:
            yaml_by_member[resolve_member(node["id"], handlers)] = node

    # 判定 1/2/3：YAML 动作节点 -> handler + 参数/别名一致
    for node in yaml_nodes:
        if not node["id"]:
            continue
        member = resolve_member(node["id"], handlers)
        if not member.startswith("Gh"):
            continue
        CHECKED += 1
        if member not in handlers:
            fail(f"[漂移] YAML 动作节点 {node['id']}({node['name']}) 在 handler 上无对应 [McpTool]")
            continue
        tool_name = enum_map.get(member, member)
        declared = handlers[member] | COMMON_OPTIONS
        for param in node["params"]:
            p_snake = kebab_to_snake(param["name"])
            if param["aliasOf"]:
                alias_key = param["name"].lstrip("-")
                backed = (alias_key in long_aliases.get(tool_name, {})
                          or alias_key in short_aliases.get(tool_name, {}))
                if not backed:
                    fail(f"[漂移] {tool_name} 别名 {param['name']} 在 gh_cli.yml long/short 别名表中无对应条目")
                target_snake = kebab_to_snake(param["aliasOf"])
                if target_snake not in declared:
                    fail(f"[漂移] {tool_name} 别名 {param['name']} 目标 {param['aliasOf']} 不是 handler 已声明参数")
            elif p_snake not in declared:
                fail(f"[漂移] {tool_name} 参数 {param['name']} 不是 handler 已声明参数或公共选项")

    # 判定 4：yml 别名目标已声明 -> YAML 必须有对应条目（别名条目或同名直绑参数均可覆盖）
    yaml_alias_keys: dict[str, set[str]] = {}
    yaml_param_keys: dict[str, set[str]] = {}
    for node in yaml_nodes:
        if not node["id"]:
            continue
        member = resolve_member(node["id"], handlers)
        if not member.startswith("Gh"):
            continue
        tool_name = enum_map.get(member, member)
        yaml_alias_keys[tool_name] = {p["name"].lstrip("-") for p in node["params"] if p["aliasOf"]}
        yaml_param_keys[tool_name] = {p["name"].lstrip("-") for p in node["params"]}

    def covered(tool: str, key: str) -> bool:
        return key in yaml_alias_keys.get(tool, set()) or key in yaml_param_keys.get(tool, set())

    for tool, entries in long_aliases.items():
        member = tool_to_member(tool, enum_map)
        declared = handlers.get(member, set()) | COMMON_OPTIONS
        for key, target in entries.items():
            if target in declared and not covered(tool, key):
                fail(f"[漂移] {tool} long 别名 --{key} -> {target} 未登记进 jcc-gh.yaml")
    for tool, entries in short_aliases.items():
        member = tool_to_member(tool, enum_map)
        declared = handlers.get(member, set()) | COMMON_OPTIONS
        for key, target in entries.items():
            if target in declared and not covered(tool, key):
                fail(f"[漂移] {tool} short 别名 -{key} -> {target} 未登记进 jcc-gh.yaml")

    # 判定 5：yml short_option 目标已声明 -> YAML 目标参数带匹配 shortName
    yaml_param_by_name: dict[str, dict[str, dict]] = {}
    for node in yaml_nodes:
        if not node["id"]:
            continue
        member = resolve_member(node["id"], handlers)
        if not member.startswith("Gh"):
            continue
        tool_name = enum_map.get(member, member)
        yaml_param_by_name[tool_name] = {p["name"].lstrip("-"): p for p in node["params"]}
    for tool, options in short_options.items():
        member = tool_to_member(tool, enum_map)
        if member not in handlers:
            continue
        declared = handlers[member] | COMMON_OPTIONS
        for short, target in options.items():
            if target not in declared:
                continue
            target_kebab = target.replace("_", "-")
            target_param = yaml_param_by_name.get(tool, {}).get(target_kebab)
            if target_param is None:
                fail(f"[漂移] {tool} short 选项 -{short} 目标 --{target_kebab} 在 YAML 缺失")
            elif target_param["shortName"] != f"-{short}":
                fail(f"[漂移] {tool} --{target_kebab} shortName={target_param['shortName']} 与 yml -{short} 不一致")

    # 判定 6：handler 工具必须出现在 YAML
    for member in handlers:
        if member not in yaml_by_member:
            fail(f"[漂移] handler 工具 {enum_map.get(member, member)} 未出现在 jcc-gh.yaml 动作树")

    if FAILURES:
        print(f"jcc-gh 协议不一致：{len(FAILURES)} 项漂移（已核对 {CHECKED} 个动作节点）")
        for item in FAILURES:
            print(f"  - {item}")
        return 1
    print(f"jcc-gh 协议一致：{CHECKED} 个动作节点参数/别名与 handler 特性、gh_cli.yml 全部对齐")
    return 0


if __name__ == "__main__":
    sys.exit(main())
