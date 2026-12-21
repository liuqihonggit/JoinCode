#!/usr/bin/env python3
"""组织层参考页生成/校验：参数目录索引、错误词典、门禁索引、模块地图、中间件管道总表。

数据源唯一（本脚本只读、不改业务数据）：
  - resources/config/feature_flags/*.yaml + native_tui/resources/tui_params.yml -> docs/reference/params.md
  - resources/errors/catalog.yaml -> docs/reference/errors.md
  - non_deliverables_tools/scripts/Verify-*.py + .github/workflows/*.yml -> docs/reference/gates.md
  - modules/*/README.md 标题 + 各 *.csproj 的 Description/OutputType/ProjectReference -> docs/reference/modules.md
  - resources/profiles/base.yaml 与 resources/profiles/base/*.yaml -> docs/reference/pipelines.md

用法:
  python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py           # 重新生成
  python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py --check   # CI 校验是否过期
"""
from __future__ import annotations

import argparse
import html
import pathlib
import re
import sys

REPO = pathlib.Path(__file__).resolve().parents[2]
FLAGS_DIR = REPO / "resources/config/feature_flags"
TUI_PARAMS = REPO / "native_tui/resources/tui_params.yml"
ERRORS = REPO / "resources/errors/catalog.yaml"
GATES_DIR = REPO / "non_deliverables_tools/scripts"
WORKFLOWS_DIR = REPO / ".github/workflows"
MODULES_DIR = REPO / "modules"
PROFILES_DIR = REPO / "resources/profiles"
UI_DOMAINS = (("native_tui", "原生终端界面（TUI）"), ("native_gui", "原生桌面界面（GUI）"))
OUT_DIR = REPO / "docs/reference"
GEN_WARN = "> ⚠️ 本文件由 `non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py` 生成，**不要手改**；改数据源后运行 `python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py` 重新生成（CI 校验是否过期）。"


def md_cell(value: str) -> str:
    """转义 Markdown 表格单元格内容。"""
    return value.replace("\\", "\\\\").replace("|", "\\|").replace("\n", " ").strip()


def parse_simple_sequence(text: str, sections: tuple[str, ...], fields: tuple[str, ...]) -> dict[str, list[dict[str, str]]]:
    """解析固定缩进结构的 YAML（单层 `- key:` / `- code:` 序列）。"""
    result: dict[str, list[dict[str, str]]] = {s: [] for s in sections}
    current: str | None = None
    item: dict[str, str] | None = None
    for raw in text.splitlines():
        line = raw.rstrip()
        stripped = line.strip()
        if not stripped or stripped.startswith("#") or stripped.startswith("schema_version:"):
            continue
        m = re.match(r"^([a-z_]+):\s*$", line)
        if m and not line.startswith((" ", "\t")):
            if item is not None and current is not None:
                result[current].append(item)
                item = None
            current = m.group(1) if m.group(1) in sections else None
            continue
        if current is None:
            continue
        m = re.match(r"^\s+-\s+(?:key|code):\s*(.+?)\s*$", line)
        if m:
            if item is not None:
                result[current].append(item)
            item = {"key" if "key" in fields else "code": m.group(1).strip().strip('"\'')}
            continue
        if item is not None:
            m = re.match(r"^\s{2,4}([a-z_]+):\s*(.+?)\s*$", line)
            if m and m.group(1) in fields:
                item[m.group(1)] = m.group(2).strip().strip('"\'')
    if item is not None and current is not None:
        result[current].append(item)
    return result


def load_params() -> tuple[list[dict[str, str]], list[dict[str, str]], list[dict[str, str]], list[dict[str, str]]]:
    """读取 flags / thresholds / parameters（合并各域）与 TUI 参数。"""
    flags: list[dict[str, str]] = []
    thresholds: list[dict[str, str]] = []
    parameters: list[dict[str, str]] = []
    fields = ("key", "env", "type", "default", "fail_safe", "group", "description")
    for file in sorted(FLAGS_DIR.glob("*.yaml"), key=lambda p: p.name):
        doc = parse_simple_sequence(file.read_text(encoding="utf-8"), ("flags", "thresholds", "parameters"), fields)
        flags.extend(doc["flags"])
        thresholds.extend(doc["thresholds"])
        parameters.extend(doc["parameters"])
    tui = parse_simple_sequence(
        TUI_PARAMS.read_text(encoding="utf-8"),
        ("params",),
        ("key", "type", "default", "description"),
    )["params"]
    return flags, thresholds, parameters, tui


def render_params() -> str:
    """生成 docs/reference/params.md。"""
    flags, thresholds, parameters, tui = load_params()
    by_group: dict[str, list[dict[str, str]]] = {}
    for item in parameters:
        by_group.setdefault(item.get("group", "未分组"), []).append(item)
    group_files = {}
    for file in sorted(FLAGS_DIR.glob("params-*.yaml")):
        group_files[file.stem.removeprefix("params-")] = file.name

    out: list[str] = [
        "# 可调开关与参数总表",
        "",
        GEN_WARN,
        "",
        "> 唯一来源是 `resources/config/feature_flags/*.yaml` 分域目录（ADR 0213）与 `native_tui/resources/tui_params.yml`。"
        "AI 建议先读本页的域导航与计数，再按需只读对应分域 YAML。",
        "",
        f"总数：开关 **{len(flags)}** / 阈值 **{len(thresholds)}** / 参数 **{len(parameters)}** / "
        f"TUI 参数 **{len(tui)}**；参数分域 **{len(by_group)}** 个，目录下共 "
        f"**{len(list(FLAGS_DIR.glob('*.yaml')))}** 个分域文件。",
        "",
        "## 参数分域导航",
        "",
        "| 域 | 参数数 | 分域文件 |",
        "|---|---:|---|",
    ]
    for group in sorted(by_group):
        file_name = group_files.get(group, f"params-{group}.yaml")
        out.append(f"| `{group}` | {len(by_group[group])} | [resources/config/feature_flags/{file_name}](../../resources/config/feature_flags/{file_name}) |")
    out += ["", "## 安全开关（flags）", "", "| key | 默认 | env | 说明 |", "|---|---|---|---|"]
    for item in flags:
        out.append(f"| `{md_cell(item['key'])}` | {md_cell(item.get('default', ''))} | `{md_cell(item.get('env', ''))}` | {md_cell(item.get('description', ''))} |")
    out += ["", "## 安全阈值（thresholds）", "", "| key | 默认 | env | 说明 |", "|---|---|---|---|"]
    for item in thresholds:
        out.append(f"| `{md_cell(item['key'])}` | {md_cell(item.get('default', ''))} | `{md_cell(item.get('env', ''))}` | {md_cell(item.get('description', ''))} |")
    out += ["", "## 可调参数（parameters）", ""]
    for group in sorted(by_group):
        items = sorted(by_group[group], key=lambda x: x.get("key", ""))
        out += [
            f"### {group}（{len(items)}）",
            "",
            "| key | 默认 | env | 说明 |",
            "|---|---|---|---|",
        ]
        for item in items:
            out.append(f"| `{md_cell(item.get('key', ''))}` | {md_cell(item.get('default', ''))} | `{md_cell(item.get('env', ''))}` | {md_cell(item.get('description', ''))} |")
        out.append("")
    out += ["## TUI 参数（tui_params.yml）", "", "| key | 类型 | 默认 | 说明 |", "|---|---|---|---|"]
    for item in sorted(tui, key=lambda x: x.get("key", "")):
        out.append(f"| `{md_cell(item.get('key', ''))}` | {md_cell(item.get('type', ''))} | {md_cell(item.get('default', ''))} | {md_cell(item.get('description', ''))} |")
    out.append("")
    return "\n".join(out)


def render_errors() -> str:
    """生成 docs/reference/errors.md。"""
    fields = ("code", "name", "title", "cause", "next_step")
    doc = parse_simple_sequence(ERRORS.read_text(encoding="utf-8"), ("error_codes", "tool_error_codes"), fields)
    out: list[str] = [
        "# 运行时错误词典",
        "",
        GEN_WARN,
        "",
        "> 唯一来源是 [resources/errors/catalog.yaml](../../resources/errors/catalog.yaml)。"
        "代码负责抛错与行为（枚举），本表负责「错误码 → 含义 → 常见原因 → 下一步」的可读组织；门禁 `Verify-ErrorCatalog.py` 对账枚举成员。",
        "",
        f"## 标准错误码 ErrorCode（{len(doc['error_codes'])}）",
        "",
        "| 错误码 | 枚举成员 | 标题 | 常见原因 | 下一步 |",
        "|---|---|---|---|---|",
    ]
    for item in doc["error_codes"]:
        out.append(f"| `{md_cell(item.get('code', ''))}` | `{md_cell(item.get('name', ''))}` | {md_cell(item.get('title', ''))} | {md_cell(item.get('cause', ''))} | {md_cell(item.get('next_step', ''))} |")
    out += [
        "",
        f"## 工具错误码 ToolErrorCode（{len(doc['tool_error_codes'])}）",
        "",
        "| 错误码 | 枚举成员 | 标题 | 常见原因 | 下一步 |",
        "|---|---|---|---|---|",
    ]
    for item in doc["tool_error_codes"]:
        out.append(f"| `{md_cell(item.get('code', ''))}` | `{md_cell(item.get('name', ''))}` | {md_cell(item.get('title', ''))} | {md_cell(item.get('cause', ''))} | {md_cell(item.get('next_step', ''))} |")
    out.append("")
    return "\n".join(out)


def gate_summary(path: pathlib.Path) -> str:
    """取脚本模块 docstring 的首个非空行作为一句话目的。"""
    text = path.read_text(encoding="utf-8")
    m = re.search(r'"""(.*?)"""', text, re.S)
    if not m:
        return "（无模块说明）"
    for line in m.group(1).splitlines():
        stripped = line.strip()
        if stripped:
            return stripped
    return "（无模块说明）"


def render_gates() -> str:
    """生成 docs/reference/gates.md（门禁索引）。"""
    # 排序统一用 p.name（大小写敏感的字符串序）：Windows 下 Path 排序大小写不敏感，
    # 会让 NoHandwritten/NoLock/NodeBridge 等行序与 Linux CI 不一致，导致 --check 误报过期。
    workflows: dict[str, list[str]] = {}
    for wf in sorted(WORKFLOWS_DIR.glob("*.yml"), key=lambda p: p.name):
        text = wf.read_text(encoding="utf-8")
        for script in GATES_DIR.glob("Verify-*.py"):
            if script.name in text:
                workflows.setdefault(script.name, []).append(wf.name)
    out: list[str] = [
        "# 门禁脚本索引",
        "",
        GEN_WARN,
        "",
        "> 数据源：`non_deliverables_tools/scripts/Verify-*.py` 模块说明 + `.github/workflows/*.yml` 引用。"
        "改动相关区域后按本表选跑门禁（本地运行：`python non_deliverables_tools/scripts/<脚本>`）。",
        "",
        f"共 **{len(list(GATES_DIR.glob('Verify-*.py')))}** 个门禁脚本。",
        "",
        "| 门禁脚本 | 目的（取自脚本头说明） | CI 工作流 |",
        "|---|---|---|",
    ]
    for script in sorted(GATES_DIR.glob("Verify-*.py"), key=lambda p: p.name):
        summary = md_cell(gate_summary(script))
        wired = workflows.get(script.name, [])
        ci = "、".join(f"`{name}`" for name in wired) if wired else "—（本地）"
        out.append(f"| [`{script.name}`](../../non_deliverables_tools/scripts/{script.name}) | {summary} | {ci} |")
    out.append("")
    return "\n".join(out)



def _read_csproj_meta(path: pathlib.Path) -> tuple[str, str, list[str]]:
    """读取 csproj 的说明、OutputType 与 ProjectReference 指向的域。"""
    text = path.read_text(encoding="utf-8", errors="replace")
    m = re.search(r"<Description>(.*?)</Description>", text, re.S)
    desc = re.sub(r"\s+", " ", html.unescape(m.group(1))).strip() if m else ""
    m = re.search(r"<OutputType>([^<]+)</OutputType>", text)
    output = m.group(1).strip() if m else ""
    refs: set[str] = set()
    for inc in re.findall(r'<ProjectReference[^>]*Include="([^"]+)"', text):
        inc = inc.replace("\\", "/").replace("$(RepoRoot)", "")
        if inc.startswith("modules/"):
            refs.add(inc.split("/")[1])
        elif inc.startswith(("native_tui/", "native_gui/")):
            refs.add(inc.split("/")[0])
    return desc, output, sorted(refs)


def _project_role(rel: str, name: str, output_type: str) -> str:
    """按路径/命名/OutputType 给工程一个粗角色（与 Update-ModuleReadme 口径一致）。"""
    if re.search(r"(^|/)(tests?)/", rel, re.I) or re.search(r"\.(Tests?|tests?)$", name):
        return "测试"
    if name.endswith(".FastRunner"):
        return "测试运行器"
    if name.lower().endswith(".generator"):
        return "源码生成器"
    if any(token in name.lower() for token in ("demo", "probe", "sample")):
        return "示例/探针"
    if output_type in ("Exe", "WinExe"):
        return "可执行入口"
    return "库"


def _domain_title(root: pathlib.Path, fallback: str) -> str:
    readme = root / "README.md"
    if not readme.exists():
        return fallback
    first = readme.read_text(encoding="utf-8", errors="replace").splitlines()[0].strip()
    m = re.match(r"^#\s+.+?\s+[—-]\s+(.+)$", first)
    return m.group(1).strip() if m else fallback


def _params_cell(domain: str) -> str:
    file = FLAGS_DIR / f"params-{domain}.yaml"
    if not file.exists():
        return "—"
    count = sum(1 for line in file.read_text(encoding="utf-8").splitlines() if re.match(r"\s+- key:", line))
    return f"[params-{domain}.yaml](../../resources/config/feature_flags/params-{domain}.yaml)（{count} 项）"


def _collect_domain(domain: str, root: pathlib.Path, title: str) -> dict:
    projects: list[dict[str, str | bool]] = []
    deps: set[str] = set()
    for csproj in sorted(root.rglob("*.csproj"), key=lambda p: p.relative_to(root).as_posix()):
        rel = csproj.relative_to(root).as_posix()
        if rel.split("/")[0] in ("obj", "bin"):
            continue
        desc, output, refs = _read_csproj_meta(csproj)
        role = _project_role(rel, csproj.stem, output)
        projects.append({
            "name": csproj.stem,
            "path": f"../../{domain}/{rel}",
            "role": role,
            "desc": desc,
            "test": role in ("测试", "测试运行器"),
            "entry": role == "可执行入口",
        })
        deps.update(ref for ref in refs if ref != domain)
    return {
        "domain": domain,
        "title": title,
        "projects": projects,
        "deps": sorted(deps),
        "params": _params_cell(domain),
        "has_readme": (root / "README.md").exists() if root.parent == MODULES_DIR else False,
    }


def render_modules() -> str:
    """生成 docs/reference/modules.md（模块地图）。"""
    domains: list[dict] = []
    for root in sorted((p for p in MODULES_DIR.iterdir() if p.is_dir()), key=lambda p: p.name):
        title = _domain_title(root, "—")
        domains.append(_collect_domain(root.name, root, title))
    for domain, fallback in UI_DOMAINS:
        root = REPO / domain
        domains.append(_collect_domain(domain, root, fallback))

    total_projects = sum(len(d["projects"]) for d in domains)
    out: list[str] = [
        "# 模块地图",
        "",
        GEN_WARN,
        "",
        "> 数据源：`modules/*/README.md` 标题（定位）+ 各 `*.csproj` 的 `<Description>` / `<OutputType>` / "
        "`<ProjectReference>`（依赖域）+ `resources/config/feature_flags/params-*.yaml`（参数目录）。",
        "> 共 **{} 个域 / {} 个工程**；改 csproj/目录结构后重跑 `python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py`。".format(len(domains), total_projects),
        "> 找代码：先按域定位责任，再按工程表的 `<Description>` 下钻；域内完整项目清单见对应 `README.md`。",
        "",
        "## 域总览",
        "",
        "| 域 | 定位 | 工程数（生产 / 测试） | 可执行入口 | 依赖域 | 参数目录 |",
        "|---|---|---|---|---|---|",
    ]
    for d in domains:
        total = len(d["projects"])
        tests = sum(1 for p in d["projects"] if p["test"])
        entries = [f"`{p['name']}`" for p in d["projects"] if p["entry"]]
        entry_cell = "、".join(entries) if entries else "—"
        deps = "、".join(f"`{dep}`" for dep in d["deps"]) if d["deps"] else "—"
        out.append(
            f"| [`{d['domain']}`](#domain-{d['domain']}) | {md_cell(str(d['title']))} | {total}（{total - tests} / {tests}） | "
            f"{entry_cell} | {deps} | {d['params']} |"
        )

    out += [
        "",
        "## 说明",
        "",
        "- **定位**取自域 README 首行标题；`modules/*/README.md` 的项目表由 `Update-ModuleReadme.ps1` 维护。",
        "- **依赖域**由本域所有 csproj 的 `ProjectReference` 反推（去重、不含自身）；域内依赖不列出。",
        "- **参数目录**按域同名分域文件统计；全局 flags/thresholds 与域全表见 [`params.md`](params.md)。",
        "- 相关组织层页面：[`params.md`](params.md) · [`errors.md`](errors.md) · [`gates.md`](gates.md) · [`pipelines.md`](pipelines.md) · [`env-vars.md`](env-vars.md)。",
        "",
    ]
    for d in domains:
        out += [f'<a id="domain-{d["domain"]}"></a>', "", f"## {d['domain']}", ""]
        out.append(f"- **定位**：{d['title']}")
        entries = [f"`{p['name']}`" for p in d["projects"] if p["entry"]]
        out.append(f"- **可执行入口**：{'、'.join(entries) if entries else '—'}")
        out.append(f"- **依赖域**：{'、'.join(f'`{dep}`' for dep in d['deps']) if d['deps'] else '—'}")
        out.append(f"- **参数目录**：{d['params']}")
        if d["has_readme"]:
            out.append(f"- **项目清单**：[`modules/{d['domain']}/README.md`](../../modules/{d['domain']}/README.md)")
        out += ["", "| 工程 | 角色 | 说明 |", "|---|---|---|"]
        for p in d["projects"]:
            desc = md_cell(str(p["desc"])) if p["desc"] else "—"
            out.append(f"| [`{p['name']}`]({p['path']}) | {p['role']} | {desc} |")
        out.append("")
    return "\n".join(out)


def parse_profile_chains() -> dict[str, list[dict[str, object]]]:
    """解析 base Profile 分片：consumerId -> 节点列表（id / priority 可选 / enabled-when）。"""
    consumers: dict[str, list[dict[str, object]]] = {}
    base_dir = PROFILES_DIR / "base"
    for shard in sorted(base_dir.glob("*.yaml"), key=lambda p: p.name):
        in_consumers = False
        current_consumer: str | None = None
        current_node: dict[str, object] | None = None
        for raw in shard.read_text(encoding="utf-8").splitlines():
            line = raw.rstrip()
            stripped = line.strip()
            if not stripped or stripped.startswith("#"):
                continue
            if line.startswith("consumers:"):
                in_consumers = True
                continue
            if not in_consumers:
                continue
            m = re.match(r"^  ([A-Za-z0-9_-]+):\s*$", line)
            if m:
                current_consumer = m.group(1)
                consumers.setdefault(current_consumer, [])
                current_node = None
                continue
            m = re.match(r"^\s+-\s+id:\s*(.+?)\s*$", line)
            if m and current_consumer:
                current_node = {"id": m.group(1).strip().strip('"\''), "priority": None, "flag": ""}
                consumers[current_consumer].append(current_node)
                continue
            if current_node is None:
                continue
            m = re.match(r"^\s+priority:\s*(\d+)\s*$", line)
            if m:
                current_node["priority"] = int(m.group(1))
                continue
            m = re.match(r"^\s+enabled-when:\s*(.+?)\s*$", line)
            if m:
                current_node["flag"] = m.group(1).strip().strip('"\'')
    return consumers


def render_pipelines() -> str:
    """生成 docs/reference/pipelines.md（base Profile 的洋葱中间件链总表）。"""
    consumers = parse_profile_chains()
    total_nodes = sum(len(nodes) for nodes in consumers.values())
    out: list[str] = [
        "# 中间件管道与消费点总表（base Profile）",
        "",
        GEN_WARN,
        "",
        "> 唯一数据源：`resources/profiles/base.yaml` + `resources/profiles/base/*.yaml`（ADR 0178 分片）。"
        "节点按 `priority` 升序排列，同优先级保持声明顺序；`/profile` 切换会重建 Query / Task / Stream / Preprocess 管道。",
        "> 派生 Profile（`headless` / `sdk` / `ci`）通过 `inherits` / `excludes` / `overrides` 在其上裁剪，见 `resources/profiles/*.yaml`。",
        "",
        f"共 **{len(consumers)}** 个消费点 / **{total_nodes}** 个节点声明。",
        "",
        "| 消费点 | 节点数 | 中间件链（priority） |",
        "|---|---:|---|",
    ]
    for consumer_id in sorted(consumers):
        indexed = list(enumerate(consumers[consumer_id]))
        indexed.sort(key=lambda item: (
            item[1]["priority"] if isinstance(item[1]["priority"], int) else 10**9,
            item[0],
        ))
        parts: list[str] = []
        for _, node in indexed:
            priority = f"({node['priority']})" if isinstance(node["priority"], int) else ""
            flag = f" [flag:{node['flag']}]" if node["flag"] else ""
            parts.append(f"`{node['id']}`{priority}{flag}")
        out.append(f"| `{consumer_id}` | {len(indexed)} | {md_cell(' → '.join(parts))} |")
    out.append("")
    return "\n".join(out)


TARGETS = {
    "params.md": render_params,
    "errors.md": render_errors,
    "gates.md": render_gates,
    "pipelines.md": render_pipelines,
    "modules.md": render_modules,
}


def main() -> None:
    """生成或校验全部组织层参考页。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="只校验生成物是否过期")
    args = parser.parse_args()

    stale: list[str] = []
    for name, render in TARGETS.items():
        target = OUT_DIR / name
        expected = render()
        if args.check:
            current = target.read_text(encoding="utf-8") if target.exists() else None
            if current != expected:
                stale.append(f"docs/reference/{name}")
        else:
            OUT_DIR.mkdir(parents=True, exist_ok=True)
            target.write_text(expected, encoding="utf-8", newline="\n")
            print(f"[OK] 已生成 docs/reference/{name}")
    if args.check:
        if stale:
            print(f"[FAIL] 组织层参考页已过期（运行 Sync-OrgReferenceDocs.py 重新生成）: {stale}")
            sys.exit(1)
        print("[OK] 组织层参考页最新：params.md / errors.md / gates.md / pipelines.md / modules.md")


if __name__ == "__main__":
    main()
