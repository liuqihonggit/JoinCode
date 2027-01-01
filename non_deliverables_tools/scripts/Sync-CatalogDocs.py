#!/usr/bin/env python3
"""目录清单生成/校验（让 yml 数据「检索即见」）。

把分散在 yml 里的事实汇总成一页可检索的清单：

  - resources/prompts/README.md：全部提示词的 name / kind / category / params / slots / 文件
  - resources/dtot/README.md：状态机节点表（id / kind / handler / inputs / outputs / 转移）、
    文案块清单、词表规模、策略键值

用法：
  python Sync-CatalogDocs.py           # 重新生成清单
  python Sync-CatalogDocs.py --check   # 只校验（CI 用），过期则退出码 1

约束：只读 resources/，30 秒内结束。
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

GEN_BEGIN = "<!-- BEGIN GENERATED: {key} -->"
GEN_END = "<!-- END GENERATED: {key} -->"

PROMPTS_HEADER = """# 提示词目录（yml 是唯一来源）

> 提示词正文与元数据（name/kind/category/description/params）只存在于本目录的 yml。
> C# 侧按 name 调 `PromptResourceLoader.Default.GetContent(name)`，不再有 `[PromptTemplate]` 元数据。
> 本文件由 `non_deliverables_tools/scripts/Sync-CatalogDocs.py` 生成，CI 会校验是否过期。

"""

DTOT_HEADER = """# D-ToT 数据目录（规则、文案、词表）

> 节点行为由 `handler` 关联 `DToTNodeHandlers` 注册表；文案与词表只被读取，改这里不需要改 C#。
> 本文件由 `non_deliverables_tools/scripts/Sync-CatalogDocs.py` 生成，CI 会校验是否过期。

"""


def repo_root() -> Path:
    here = Path(__file__).resolve()
    for parent in here.parents:
        if (parent / "resources").is_dir() and (parent / "modules").is_dir():
            return parent
    raise SystemExit("[CATALOG] 无法定位仓库根目录")


def parse_scalar(value: str) -> str:
    return value.strip().strip('"').strip("'")


def strip_inline_comment(value: str) -> str:
    return re.sub(r"\s+#.*$", "", value).strip()


def parse_prompt(path: Path) -> dict:
    """只解析本仓库约定写法的 front matter。"""
    result = {"params": [], "slots": [], "keywords": 0, "has_regex": False}
    lines = path.read_text(encoding="utf-8").splitlines()
    in_content = False
    in_params = False
    in_slots = False
    in_triggers = False
    trigger_mode = ""
    for raw in lines:
        stripped = raw.strip()
        if in_content:
            if stripped and not raw.startswith((" ", "\t")) and not stripped.startswith("#"):
                in_content = False
            else:
                continue
        if not stripped or stripped.startswith("#"):
            continue
        if raw.startswith((" ", "\t")):
            if in_triggers:
                if stripped.startswith("keywords:"):
                    trigger_mode = "kw"
                elif stripped.startswith("regex:"):
                    result["has_regex"] = True
                    trigger_mode = "regex"
                elif trigger_mode == "kw" and stripped.startswith("- "):
                    result["keywords"] += 1
                continue
            if in_slots and stripped.startswith("- "):
                value = parse_scalar(stripped[2:])
                if value:
                    result["slots"].append(value)
                continue
            if in_params and stripped.startswith("- "):
                value = parse_scalar(stripped[2:])
                if value:
                    result["params"].append(value)
            continue
        key, _, value = stripped.partition(":")
        key = key.strip()
        value = value.strip()
        in_params = False
        in_slots = False
        in_triggers = key == "triggers"
        if key == "content" and value in ("|", "|-", ">", ">-"):
            in_content = True
        elif key == "params":
            in_params = True
        elif key == "slots":
            in_slots = True
        elif key in ("name", "kind", "category", "description"):
            result[key] = parse_scalar(value)
    return result


def collect_prompts(root: Path) -> list[dict]:
    rows = []
    prompts_root = root / "resources" / "prompts"
    for yml in sorted(prompts_root.rglob("*.yml")):
        rel_parts = yml.relative_to(prompts_root).parts
        if rel_parts and rel_parts[0] == "bots":
            continue
        data = parse_prompt(yml)
        trigger_parts = []
        if data.get("keywords"):
            trigger_parts.append(f"{data['keywords']} kw")
        if data.get("has_regex"):
            trigger_parts.append("regex")
        rows.append({
            "name": data.get("name", yml.stem),
            "kind": data.get("kind", ""),
            "category": data.get("category", ""),
            "params": ", ".join(data.get("params", [])) or "-",
            "slots": ", ".join(data.get("slots", [])) or "-",
            "triggers": " + ".join(trigger_parts) or "-",
            "file": yml.relative_to(root).as_posix(),
        })
    rows.sort(key=lambda row: (row["kind"], row["name"]))
    return rows


def collect_bot_prompts(root: Path) -> list[dict]:
    rows = []
    bots_dir = root / "resources" / "prompts" / "bots"
    if not bots_dir.is_dir():
        return rows
    for yml in sorted(bots_dir.glob("*.yml")):
        bot = ""
        description = ""
        models: list[str] = []
        in_models = False
        for raw in yml.read_text(encoding="utf-8").splitlines():
            stripped = raw.strip()
            if not stripped or stripped.startswith("#"):
                continue
            if raw.startswith((" ", "\t")):
                if in_models and stripped.endswith(":") and not stripped.startswith("-"):
                    models.append(stripped[:-1].strip().strip('"').strip("'"))
                continue
            in_models = False
            key, _, value = stripped.partition(":")
            key = key.strip()
            value = value.strip().strip('"').strip("'")
            if key == "bot":
                bot = value
            elif key == "description":
                description = value
            elif key == "models" and value == "":
                in_models = True
        rows.append({
            "bot": bot or yml.stem,
            "description": description or "-",
            "models": ", ".join(models) or "-",
            "file": yml.relative_to(root).as_posix(),
        })
    return rows


def render_prompts(root: Path) -> str:
    rows = collect_prompts(root)
    body = [f"共 {len(rows)} 个提示词。", "", "| name | kind | category | params | slots | triggers | 文件 |", "|---|---|---|---|---|---|---|"]
    for row in rows:
        rel = row["file"].replace("resources/prompts/", "")
        body.append(f"| `{row['name']}` | {row['kind']} | {row['category'] or '-'} | {row['params']} | {row['slots']} | {row['triggers']} | [{rel}]({rel}) |")
    bot_rows = collect_bot_prompts(root)
    body += ["", f"## Bot×Model 首次提示词（{len(bot_rows)} 个，DSG069）", "",
             "> 独立目录 `bots/`：一 bot 一 YAML，`default` + `models` 字典覆盖；回退链 bot+model → bot default → global model → global default。",
             "", "| bot | description | models 覆盖 | 文件 |", "|---|---|---|---|"]
    for row in bot_rows:
        rel = row["file"].replace("resources/prompts/", "")
        body.append(f"| `{row['bot']}` | {row['description']} | {row['models']} | [{rel}]({rel}) |")
    return "\n".join(body)


def parse_state_machine(root: Path) -> list[dict]:
    """逐行解析固定格式的节点列表（本仓库自有文件，结构稳定）。"""
    text = (root / "resources" / "dtot" / "state_machine.yml").read_text(encoding="utf-8")
    nodes: list[dict] = []
    current: dict | None = None
    for raw in text.splitlines():
        line = raw.rstrip()
        node_match = re.match(r"^  - id:\s*(\S+)$", line)
        if node_match:
            current = {"id": node_match.group(1), "kind": "", "handler": "", "inputs": "", "outputs": "", "to": []}
            nodes.append(current)
            continue
        if current is None:
            continue
        field_match = re.match(r"^    (kind|handler):\s*(\S+)$", line)
        if field_match:
            current[field_match.group(1)] = field_match.group(2)
            continue
        list_match = re.match(r"^    (inputs|outputs):\s*\[(.*)\]$", line)
        if list_match:
            current[list_match.group(1)] = list_match.group(2)
            continue
        to_match = re.match(r"^        to:\s*(\S+)$", line)
        if to_match:
            current["to"].append(to_match.group(1))
    return nodes


def parse_text_blocks(root: Path) -> list[str]:
    text = (root / "resources" / "dtot" / "texts.yml").read_text(encoding="utf-8")
    return re.findall(r"^  ([a-z0-9_]+):", text, re.MULTILINE)


def count_list_items(text: str, key: str) -> int:
    match = re.search(rf"^{key}:\s*$\n((?:  - .*\n)+)", text, re.MULTILINE)
    return len(re.findall(r"^  - ", match.group(1), re.MULTILINE)) if match else 0


def parse_choices(text: str) -> str:
    pairs = re.findall(r"^  (purpose|defect|requirement_change):\s*\"?(\S+?)\"?\s*$", text, re.MULTILINE)
    return "、".join(f"{value}→{name}" for name, value in pairs) or "-"


def parse_policy(root: Path) -> list[str]:
    text = (root / "resources" / "dtot" / "policy.yml").read_text(encoding="utf-8")
    rows = []
    parent = ""
    for raw in text.splitlines():
        if not raw.strip() or raw.strip().startswith("#"):
            continue
        top = re.match(r"^([a-z_]+):\s*$", raw)
        if top:
            parent = top.group(1)
            continue
        nested = re.match(r"^  ([a-z_]+):\s*(.+)$", raw)
        if nested and parent:
            rows.append(f"| `{parent}.{nested.group(1)}` | {parse_scalar(strip_inline_comment(nested.group(2)))} |")
            continue
        flat = re.match(r"^([a-z_]+):\s*(.+)$", raw)
        if flat:
            parent = ""
            rows.append(f"| `{flat.group(1)}` | {parse_scalar(strip_inline_comment(flat.group(2)))} |")
    return rows


def render_dtot(root: Path) -> str:
    nodes = parse_state_machine(root)
    blocks = parse_text_blocks(root)
    keywords_text = (root / "resources" / "dtot" / "keywords.yml").read_text(encoding="utf-8")

    body = ["## 节点（state_machine.yml）", "",
            "| id | kind | handler | inputs | outputs | 转移目标 |", "|---|---|---|---|---|---|"]
    for node in nodes:
        targets = " / ".join(node["to"]) or "-"
        body.append(f"| `{node['id']}` | {node['kind']} | `{node['handler']}` | {node['inputs'] or '-'} | {node['outputs'] or '-'} | {targets} |")

    body += ["", "## 文案块（texts.yml）", "", "共 {} 块：".format(len(blocks)), ""]
    body += [f"- `{name}`" for name in blocks]

    body += ["", "## 词表（keywords.yml）", "",
             f"- 任务动词 {count_list_items(keywords_text, 'task_verbs')} 个，代码标记 {count_list_items(keywords_text, 'code_markers')} 个，通用词 {count_list_items(keywords_text, 'generic_words')} 个",
             f"- 意图序号：{parse_choices(keywords_text)}",
             "- 意图关键词优先级：`requirement_change` → `defect` → `purpose`"]

    policy_rows = parse_policy(root)
    body += ["", "## 换向门策略（policy.yml）", "", "| 键 | 值 |", "|---|---|", *policy_rows]
    return "\n".join(body)


def apply_generated(path: Path, key: str, header: str, generated: str) -> tuple[bool, str]:
    begin = GEN_BEGIN.format(key=key)
    end = GEN_END.format(key=key)
    section = f"{begin}\n{generated}\n{end}"
    if path.exists():
        text = path.read_text(encoding="utf-8")
        start = text.find(begin)
        if start == -1:
            return False, f"{path}: 缺少生成区块标记 {begin}"
        stop = text.find(end, start)
        if stop == -1:
            return False, f"{path}: 缺少结束标记 {end}"
        updated = text[:start] + section + text[stop + len(end):]
    else:
        updated = header + section + "\n"

    if path.exists() and updated == path.read_text(encoding="utf-8"):
        return True, f"{path}: 已是最新"
    path.write_text(updated, encoding="utf-8")
    return True, f"{path}: 已更新"


def check_generated(path: Path, key: str, header: str, generated: str) -> bool:
    begin = GEN_BEGIN.format(key=key)
    end = GEN_END.format(key=key)
    section = f"{begin}\n{generated}\n{end}"
    if not path.exists():
        print(f"[CATALOG] FAIL {path} 不存在；运行 python non_deliverables_tools/scripts/Sync-CatalogDocs.py")
        return False
    text = path.read_text(encoding="utf-8")
    start = text.find(begin)
    stop = text.find(end, start) if start != -1 else -1
    if start == -1 or stop == -1:
        print(f"[CATALOG] FAIL {path} 缺少生成区块标记")
        return False
    if text[start:stop + len(end)] != section:
        print(f"[CATALOG] FAIL {path} 清单过期；运行 python non_deliverables_tools/scripts/Sync-CatalogDocs.py")
        return False
    return True


def main(argv: list[str]) -> int:
    root = repo_root()
    check_only = "--check" in argv
    targets = [
        (root / "resources" / "prompts" / "README.md", "prompts", PROMPTS_HEADER, render_prompts(root)),
        (root / "resources" / "dtot" / "README.md", "dtot", DTOT_HEADER, render_dtot(root)),
    ]

    if check_only:
        ok = all(check_generated(path, key, header, generated) for path, key, header, generated in targets)
        print("[CATALOG] OK 清单与 yml 一致" if ok else "[CATALOG] 清单过期")
        return 0 if ok else 1

    for path, key, header, generated in targets:
        written, message = apply_generated(path, key, header, generated)
        print(("[CATALOG] " + message) if written else ("[CATALOG] FAIL " + message))
        if not written:
            return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
