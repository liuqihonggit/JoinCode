#!/usr/bin/env python3
"""提示词 yml 一致性门禁（DSG055）。

ADR 0269：yml 是提示词的唯一来源（[PromptTemplate] 元数据与生成注册表已移除），因此本门禁只校验 yml 自身：

  1. schema：name / kind / version 必填，kind ∈ template|section|dtot|fragment
  2. 文件名必须等于 name（内嵌资源按文件名扁平化，二者不一致会导致覆盖失效）
  3. 正文占位符 {{x}} 必须在 params 中声明
  4. 正文为空时必须提供 blocks（压缩器等按块组装）
  5. 名称全局唯一（内嵌后同名文件会互相覆盖）
  6. 槽位（ADR 0269）：fragment 必填非空 slots 且值必须在 PromptSlot.cs 的 [EnumValue] 中、不得重复、content 必填；
     非 fragment 不得声明 slots / priority；priority 若声明必须是整数

用法：
  python Verify-PromptYamlConsistency.py

约束：30 秒内必须结束 —— 只扫 resources/prompts，强制排除 artifacts/obj/bin/.git。
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

PROMPTS_REL = Path("resources") / "prompts"
EXCLUDED_DIRS = {"artifacts", "obj", "bin", ".git", ".xxx", "node_modules"}
VALID_KINDS = {"template", "section", "dtot", "fragment"}
SLOT_ENUM_REL = Path("modules") / "abstractions" / "abstractions_primitives_utils" / "src" / "prompts" / "PromptSlot.cs"
SLOT_ENUM_PATTERN = re.compile(r'\[EnumValue\("([a-z0-9_]+)"\)\]')
PLACEHOLDER = re.compile(r"\{\{\s*([A-Za-z0-9_]+)\s*\}\}")


def load_valid_slots(root: Path) -> set[str]:
    """合法槽位值从 C# 枚举 PromptSlot.cs 的 [EnumValue] 解析 —— 单一真相在枚举。"""
    path = root / SLOT_ENUM_REL
    if not path.is_file():
        return set()
    return set(SLOT_ENUM_PATTERN.findall(path.read_text(encoding="utf-8")))


def repo_root() -> Path:
    here = Path(__file__).resolve()
    for parent in here.parents:
        if (parent / "resources").is_dir() and (parent / "modules").is_dir():
            return parent
    raise SystemExit("[PROMPT-GATE] 无法定位仓库根目录（需要同时存在 resources/ 与 modules/）")


def parse_prompt_yaml(path: Path) -> dict:
    """解析本门禁关心的最小 schema —— 不依赖 PyYAML，只处理仓库约定的写法。"""
    text = path.read_text(encoding="utf-8")
    result: dict = {"params": [], "slots": [], "content": ""}
    lines = text.splitlines()
    content_lines: list[str] = []
    in_content = False
    in_params = False
    in_slots = False

    for raw in lines:
        stripped = raw.strip()
        if in_content:
            # content 块字面量：直到第一个顶格的非空非注释行
            if stripped and not raw.startswith((" ", "\t")) and not stripped.startswith("#"):
                in_content = False
            else:
                content_lines.append(raw)
                continue
        if not stripped or stripped.startswith("#"):
            continue
        if raw.startswith((" ", "\t")):
            if in_slots and stripped.startswith("- "):
                value = stripped[2:].strip().strip('"').strip("'")
                if value:
                    result["slots"].append(value)
            elif in_params and stripped.startswith("- "):
                value = stripped[2:].strip().strip('"').strip("'")
                if value:
                    result["params"].append(value)
            continue

        key, _, value = stripped.partition(":")
        key = key.strip()
        value = value.strip()
        in_params = False
        in_slots = False
        if key == "content" and value in ("|", "|-", ">", ">-"):
            in_content = True
        elif key == "params":
            in_params = True
        elif key == "slots":
            in_slots = True
            result["has_slots_key"] = True
        elif key == "priority":
            result["has_priority_key"] = True
            result["priority"] = value.strip('"').strip("'")
        elif key in ("name", "kind", "version", "description", "category"):
            result[key] = value.strip('"').strip("'")

    result["content"] = "\n".join(content_lines)
    result["has_blocks"] = re.search(r"^blocks:\s*$", text, re.MULTILINE) is not None
    return result


def verify_bot_prompt(root: Path, path: Path, rel: str) -> list[str]:
    """DSG069 Bot×Model 首次提示词：bot 字段=文件名、default 非空、models 键小写、占位符白名单。"""
    problems: list[str] = []
    text = path.read_text(encoding="utf-8")
    fields: dict[str, str] = {}
    models: list[str] = []
    in_default = False
    in_models = False
    default_lines: list[str] = []

    for raw in text.splitlines():
        stripped = raw.strip()
        if in_default:
            if stripped and not raw.startswith((" ", "\t")) and not stripped.startswith("#"):
                in_default = False
            else:
                default_lines.append(raw)
                continue
        if not stripped or stripped.startswith("#"):
            continue
        if raw.startswith((" ", "\t")):
            if in_models and stripped.endswith(":"):
                models.append(stripped[:-1].strip().strip('"').strip("'"))
            continue
        in_models = False
        key, _, value = stripped.partition(":")
        key = key.strip()
        value = value.strip().strip('"').strip("'")
        fields[key] = value
        if key == "default" and value in ("|", "|-", ">", ">-"):
            in_default = True
        elif key == "models" and value == "":
            in_models = True

    bot = fields.get("bot", "")
    if not bot:
        problems.append(f"{rel}: 缺少 bot")
    elif bot != path.stem:
        problems.append(f"{rel}: 文件名 '{path.stem}' 与 bot '{bot}' 不一致")
    if fields.get("schema_version", "") != "1":
        problems.append(f"{rel}: schema_version 必须为 1")
    default_prompt = "\n".join(default_lines).strip()
    if not default_prompt:
        problems.append(f"{rel}: default 不能为空")
    for model_key in models:
        if model_key != model_key.lower():
            problems.append(f"{rel}: models 键 '{model_key}' 必须为小写")
    for placeholder in PLACEHOLDER.findall(default_prompt):
        if placeholder not in {"task", "bot", "model"}:
            problems.append(f"{rel}: 使用了未声明占位符 '{{{{{placeholder}}}}}'")
    return problems


def main() -> int:
    root = repo_root()
    prompts_dir = root / PROMPTS_REL
    problems: list[str] = []
    seen: dict[str, str] = {}
    total = 0
    valid_slots = load_valid_slots(root)
    if not valid_slots:
        problems.append(f"无法从 {SLOT_ENUM_REL.as_posix()} 解析合法槽位值（[EnumValue(\"...\")]）")

    if not prompts_dir.is_dir():
        print(f"[PROMPT-GATE] 提示词目录不存在，跳过: {prompts_dir}")
        return 0

    for yml in sorted(prompts_dir.rglob("*.yml")):
        rel = yml.relative_to(root).as_posix()
        if yml.relative_to(prompts_dir).parts[0] == "bots":
            problems.extend(verify_bot_prompt(root, yml, rel))
            total += 1
            continue
        data = parse_prompt_yaml(yml)
        name = data.get("name", "")
        kind = data.get("kind", "")

        if not name:
            problems.append(f"{rel}: 缺少 name")
            continue
        if kind not in VALID_KINDS:
            problems.append(f"{rel}: kind 非法 '{kind}'，合法值 {sorted(VALID_KINDS)}")
            continue
        if yml.stem != name:
            problems.append(f"{rel}: 文件名 '{yml.stem}' 与 name '{name}' 不一致")

        version = data.get("version", "")
        if not version.isdigit() or int(version) < 1:
            problems.append(f"{rel}: version 必须是 ≥1 的整数，实际 '{version}'")
        if not data.get("content", "").strip() and not data.get("has_blocks"):
            problems.append(f"{rel}: content 为空且没有 blocks")

        priority = data.get("priority")
        if priority is not None and not re.fullmatch(r"-?\d+", priority):
            problems.append(f"{rel}: priority 必须是整数，实际 '{priority}'")
        slots = data.get("slots", [])
        if kind == "fragment":
            if not slots:
                problems.append(f"{rel}: kind 'fragment' 必须声明非空 slots")
            for slot in slots:
                if valid_slots and slot not in valid_slots:
                    problems.append(f"{rel}: slots 含非法槽位 '{slot}'，合法值 {sorted(valid_slots)}")
            if len(set(slots)) != len(slots):
                problems.append(f"{rel}: slots 存在重复项")
            if not data.get("content", "").strip():
                problems.append(f"{rel}: kind 'fragment' 必须提供非空 content（槽位装配只渲染 content）")
        else:
            if data.get("has_slots_key"):
                problems.append(f"{rel}: kind '{kind}' 不得声明 slots（只有 fragment 可以）")
            if data.get("has_priority_key"):
                problems.append(f"{rel}: kind '{kind}' 不得声明 priority（只有 fragment 可以）")

        params = set(data.get("params", []))
        for placeholder in PLACEHOLDER.findall(data.get("content", "")):
            if placeholder not in params:
                problems.append(f"{rel}: 占位符 '{{{{{placeholder}}}}}' 未在 params 中声明")

        if name in seen:
            problems.append(f"{rel}: 提示词名 '{name}' 与 {seen[name]} 重复（内嵌后同名会互相覆盖）")
        else:
            seen[name] = rel
        total += 1

    if problems:
        for problem in problems:
            print(f"[PROMPT-GATE] FAIL {problem}")
        print(f"\n[PROMPT-GATE] 共 {len(problems)} 个问题（扫描 {total} 个 yml）")
        return 1

    print(f"[PROMPT-GATE] OK {total} 个 yml 全部通过（yml 为唯一来源）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
