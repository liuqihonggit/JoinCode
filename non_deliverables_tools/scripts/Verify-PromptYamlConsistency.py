#!/usr/bin/env python3
"""提示词 yml 一致性门禁（DSG055 P1）。

校验 resources/prompts/ 下的提示词 yml：
  1. schema：name / kind / version / content 必填，kind ∈ template|section|dtot
  2. 文件名必须等于 name（内嵌资源按文件名扁平化，二者不一致会导致覆盖失效）
  3. 正文占位符 {{x}} 必须在 params 中声明
  4. 孤儿 yml：name 找不到对应的 [PromptTemplate]/[PromptSection] 特性（kind=dtot 豁免）
  5. --strict：每个 [PromptTemplate] 特性都必须有对应 yml（P2 迁移已完成）
  6. --strict-all：在 --strict 基础上再要求 [PromptSection] 覆盖率（P3 完成后启用）

用法：
  python Verify-PromptYamlConsistency.py              # 默认模式（孤儿检查开启，覆盖率检查关闭）
  python Verify-PromptYamlConsistency.py --strict      # 模板覆盖率
  python Verify-PromptYamlConsistency.py --strict-all  # 模板 + 分区覆盖率

约束：30 秒内必须结束 —— 只扫 resources/prompts 与 *.cs，强制排除 artifacts/obj/bin/.git。
"""
from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path

PROMPTS_REL = Path("resources") / "prompts"
EXCLUDED_DIRS = {"artifacts", "obj", "bin", ".git", ".xxx", "node_modules"}
VALID_KINDS = {"template", "section", "dtot"}
PLACEHOLDER = re.compile(r"\{\{\s*([A-Za-z0-9_]+)\s*\}\}")
ATTR_WITH_KIND = {
    "template": re.compile(r'\[PromptTemplate\(\s*Name\s*=\s*"([^"]+)"'),
    "section": re.compile(r'\[PromptSection\(\s*Name\s*=\s*"([^"]+)"'),
}

# 覆盖率豁免：这些特性的正文不在 C# 字面量里，迁 yml 会与既有机制重复
STRICT_EXEMPT = {
    "template": {
        "mcp_workflow": "正文由本地化 StringKey（L.T）驱动，不是 C# 字面量",
    },
    "section": {
        "output_style": "正文全部委托给 explanatory/learning 段落或外部 output-styles 文件，无自有字面量",
        "team_tools": "正文由 TeamCreateToolPrompt/TeamDeleteToolPrompt/SendMessageToolPrompt 拼接，无自有字面量",
    },
}


class Problem(Exception):
    pass


def repo_root() -> Path:
    here = Path(__file__).resolve()
    for parent in here.parents:
        if (parent / "resources").is_dir() and (parent / "modules").is_dir():
            return parent
    raise SystemExit("[PROMPT-GATE] 无法定位仓库根目录（需要同时存在 resources/ 与 modules/）")


def parse_prompt_yaml(path: Path) -> dict:
    """解析本门禁关心的最小 schema —— 不依赖 PyYAML，只处理仓库约定的写法。"""
    text = path.read_text(encoding="utf-8")
    result: dict = {"params": [], "content": ""}
    lines = text.splitlines()
    content_lines: list[str] = []
    in_content = False
    in_params = False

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
            if in_params and stripped.startswith("- "):
                value = stripped[2:].strip().strip('"').strip("'")
                if value:
                    result["params"].append(value)
            continue

        key, _, value = stripped.partition(":")
        key = key.strip()
        value = value.strip()
        in_params = False
        if key == "content" and value in ("|", "|-", ">", ">-"):
            in_content = True
        elif key == "params":
            in_params = True
        elif key in ("name", "kind", "version", "description", "category"):
            result[key] = value.strip('"').strip("'")

    result["content"] = "\n".join(content_lines)
    result["has_blocks"] = re.search(r"^blocks:\s*$", text, re.MULTILINE) is not None
    return result


def collect_declared_names(root: Path) -> dict[str, set[str]]:
    """扫描 C# 源码，收集 [PromptTemplate]/[PromptSection] 声明的名称集合。"""
    declared = {kind: set() for kind in ATTR_WITH_KIND}
    for cs in root.rglob("*.cs"):
        if any(part in EXCLUDED_DIRS for part in cs.parts):
            continue
        try:
            text = cs.read_text(encoding="utf-8", errors="ignore")
        except OSError:
            continue
        if "[Prompt" not in text:
            continue
        for kind, pattern in ATTR_WITH_KIND.items():
            for match in pattern.finditer(text):
                declared[kind].add(match.group(1))
    return declared


def main() -> int:
    parser = argparse.ArgumentParser(description="提示词 yml 一致性门禁")
    parser.add_argument("--strict", action="store_true", help="校验 [PromptTemplate] 覆盖率")
    parser.add_argument("--strict-all", action="store_true", help="校验模板 + 分区覆盖率（P3 完成后启用）")
    args = parser.parse_args()

    root = repo_root()
    prompts_dir = root / PROMPTS_REL
    declared = collect_declared_names(root)
    problems: list[str] = []
    yml_names: dict[str, set[str]] = {kind: set() for kind in VALID_KINDS}

    if not prompts_dir.is_dir():
        print(f"[PROMPT-GATE] 提示词目录不存在，跳过: {prompts_dir}")
        return 0

    for yml in sorted(prompts_dir.rglob("*.yml")):
        rel = yml.relative_to(root).as_posix()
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

        params = set(data.get("params", []))
        for placeholder in PLACEHOLDER.findall(data.get("content", "")):
            if placeholder not in params:
                problems.append(f"{rel}: 占位符 '{{{{{placeholder}}}}}' 未在 params 中声明")

        yml_names[kind].add(name)

        if kind in ATTR_WITH_KIND and name not in declared[kind]:
            problems.append(
                f"{rel}: 孤儿 yml —— 没有任何 [Prompt{kind.capitalize()}(Name = \"{name}\")] 特性引用它"
            )

    strict_kinds = ["template"]
    if args.strict_all:
        strict_kinds.append("section")

    if args.strict or args.strict_all:
        for kind in strict_kinds:
            exempt = STRICT_EXEMPT[kind]
            missing = sorted(names for names in (declared[kind] - yml_names[kind]) if names not in exempt)
            for name in missing:
                problems.append(
                    f"[Prompt{kind.capitalize()}(Name = \"{name}\")]: 已声明但缺少 yml（strict 模式）"
                )

    total = sum(len(names) for names in yml_names.values())
    if problems:
        for problem in problems:
            print(f"[PROMPT-GATE] FAIL {problem}")
        print(f"\n[PROMPT-GATE] 共 {len(problems)} 个问题（扫描 {total} 个 yml）")
        return 1

    strict_note = "strict" if args.strict else "default"
    print(f"[PROMPT-GATE] OK {total} 个 yml 全部通过（{strict_note}）")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Problem as exc:  # pragma: no cover - 兜底
        print(f"[PROMPT-GATE] ERROR {exc}")
        sys.exit(2)
