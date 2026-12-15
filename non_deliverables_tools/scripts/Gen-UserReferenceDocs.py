#!/usr/bin/env python3
"""生成 docs/reference/ 全量参考页 — 斜杠命令 / CLI 参数 / 环境变量。

数据源唯一：[ChatCommand] 源码、JccCliArg 枚举、CliArg 特性、GetEnvironmentVariable 实测调用点；
环境变量分类/受众/说明来自 resources/config/env_catalog.yaml（Verify-EnvCatalog.py 对账）。
README 只留 3 屏上手 + 指向本目录的链接，长表格一律由本脚本产出，禁止手改生成物。

用法: python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py [--check]
  --check: 只比对已生成文件是否与源码一致，不一致退出码 1（供 CI 门禁）。
"""
import json
import re
import sys
import argparse
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO_ROOT / "scripts"))

import generate_slash_cli_node as gen  # noqa: E402

OUT_DIR = REPO_ROOT / "docs" / "reference"
ENUM_PATH = REPO_ROOT / "modules/abstractions/abstractions_primitives_utils/src/constants/jcc_mcp/JccCliArg.cs"
CLI_ARG_PATH = REPO_ROOT / "modules/apps/cli/core/services/CliArg.cs"
ENV_CATALOG_PATH = REPO_ROOT / "resources/config/env_catalog.yaml"
PARSER_GLOBS = (
    "artifacts/obj/JoinCode/*/net10.0/generated/CliOption.Generator/*/CliArgParser.g.cs",
)


def load_parser_tokens() -> dict[str, list[str]] | None:
    """CliOptionGenerator 产出的分派表 = jcc 真正接受的 token 集合（比枚举别名更可信）。"""
    for pattern in PARSER_GLOBS:
        for path in sorted(REPO_ROOT.glob(pattern)):
            result: dict[str, list[str]] = {}
            for m in re.finditer(r'\["([^"]+)"\]\s*=\s*global::JoinCode\.CliArg\.(\w+)',
                                 path.read_text(encoding="utf-8", errors="replace")):
                result.setdefault(m.group(2), []).append(m.group(1))
            if result:
                return result
    return None

GEN_NOTE = (
    "> ⚠️ 本文件由 `python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py` 从源码生成，"
    "**不要手改**；改命令/参数请改源码特性后重新生成。\n"
)


def md_escape(text: str) -> str:
    return text.replace("|", "\\|").replace("\n", " ").strip()


def load_flag_names() -> dict[str, list[str]]:
    """JccCliArg 枚举成员 → [长名, 别名...]（第一个 [EnumValue] 是主值）。"""
    text = ENUM_PATH.read_text(encoding="utf-8")
    result: dict[str, list[str]] = {}
    values: list[str] = []
    for line in text.splitlines():
        m = re.match(r'\s*\[EnumValue\("([^"]+)"\)\]', line)
        if m:
            values.append(m.group(1))
            continue
        m = re.match(r"\s*([A-Za-z]\w*)\s*,?\s*$", line)
        if m and values:
            result[m.group(1)] = values
            values = []
    return result


def load_cli_options(flags: dict[str, list[str]],
                     parser: dict[str, list[str]] | None = None) -> tuple[list[dict], list[tuple[str, list[str], list[str]]]]:
    """解析 [CliOption(...)]，把常量名还原成真实参数串，并用生成器分派表校准实际接受的 token。"""
    text = CLI_ARG_PATH.read_text(encoding="utf-8")
    options: list[dict] = []
    drift: list[tuple[str, list[str], list[str]]] = []
    for _, _, body in gen.find_attributes(text, "CliOption"):
        positional, named = gen.parse_attr(body)
        if not positional:
            continue
        const = positional[0]
        key = const.rsplit(".", 1)[-1] if "." in const else const.strip('"')
        declared = flags.get(key)
        if not declared:
            declared = [gen.as_str(const)]
        accepted = parser.get(key) if parser else None
        long_name = declared[0]
        short = gen.as_str(positional[1]) if len(positional) > 1 else ""
        aliases = [short] if short and short != long_name else []
        # jcc 真正接受的 token = 枚举主值(长名) + [CliOption] 声明的短名；枚举里挂的其他别名不生成解析分支
        tokens = [long_name] + aliases
        dead = [t for t in declared if t not in tokens]
        if accepted is not None and sorted(accepted) != sorted(tokens):
            drift.append((key, sorted(tokens), sorted(accepted)))
        options.append({
            "key": key,
            "long": long_name,
            "aliases": aliases,
            "dead": dead,
            "description": gen.as_str(positional[2]) if len(positional) > 2 else "",
            "category": named.get("Category", "").strip('"') or "其他",
            "accepts_value": named.get("AcceptsValue", "").strip().lower() == "true",
            "env_var": named.get("EnvVar", "").strip('"'),
            "example": gen.as_str(named.get("Example", "")),
        })
    return options, drift


def load_env_vars() -> dict[str, list[str]]:
    """真实读取环境变量的位置：字面量调用 + [CliOption(EnvVar=...)] + 常量表。"""
    hits: dict[str, set[str]] = {}

    def add(name: str, where: str) -> None:
        if not name.startswith("JCC_") and not name.startswith("CLAUDE_"):
            return
        hits.setdefault(name, set()).add(where)

    literal = re.compile(r'GetEnvironmentVariable\(\s*"([A-Z][A-Z0-9_]+)"')
    const_def = re.compile(r'const string (\w+)\s*=\s*"([A-Z][A-Z0-9_]+)"')
    enum_def = re.compile(r'\[EnumValue\("([^"]+)"\)\](?:\s*\[[^\]]*\])?\s*(\w+),', re.MULTILINE)
    enum_map: dict[str, str] = {}
    enum_path = REPO_ROOT / "modules/abstractions/abstractions_primitives_configuration/src/app_data/JccEnvVar.cs"
    try:
        for value, member in enum_def.findall(enum_path.read_text(encoding="utf-8", errors="replace")):
            enum_map[member] = value
    except OSError:
        enum_map = {}
    consts: dict[str, str] = {}
    # 必须排序：glob 返回的是文件系统枚举顺序（Windows NTFS 与 Linux ext4 不同），
    # 而常量表是「边扫边建」的——A 文件里的 GetEnvironmentVariable(常量) 能否解析
    # 取决于常量定义文件是否先被扫到，不排序会让生成物随平台漂移（PR 916 CI 实测）。
    for path in sorted(REPO_ROOT.glob("modules/**/*.cs"), key=lambda p: p.as_posix()):
        if ".g.cs" in path.name or any(p in path.as_posix() for p in ("/obj/", "/bin/")):
            continue
        try:
            text = path.read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        for m in const_def.finditer(text):
            consts[m.group(1)] = m.group(2)
        rel = path.relative_to(REPO_ROOT).as_posix()
        for m in literal.finditer(text):
            add(m.group(1), rel)
        for m in re.finditer(r"GetEnvironmentVariable\((\w+(?:\.\w+)*)\)", text):
            sym = m.group(1).split(".")[-1]
            if sym in consts:
                add(consts[sym], rel)
        # 统一枚举读取：只认真正的读取入口，避免把配置映射/测试里的枚举引用算成环境变量读取。
        for m in re.finditer(r"GetEnvironmentVariable\(\s*(?:[\w.]+\.)?JccEnvVar\.(\w+)\.ToValue\(\)", text):
            if m.group(1) in enum_map:
                add(enum_map[m.group(1)], rel)
        for m in re.finditer(r"EnvHelper\.(?:Get|GetOr|IsTruthy)\(JccEnvVar\.(\w+)", text):
            if m.group(1) in enum_map:
                add(enum_map[m.group(1)], rel)
    for opt in load_cli_options(load_flag_names())[0]:
        if opt["env_var"]:
            add(opt["env_var"], CLI_ARG_PATH.relative_to(REPO_ROOT).as_posix())
    return {k: sorted(v) for k, v in hits.items()}


def cmd_label(name: str) -> str:
    return name if name.startswith("/") else f"/{name}"


def render_commands(commands: list[dict]) -> str:
    visible = [c for c in commands if not c["is_hidden"]]
    lines = [
        "# 斜杠命令全表",
        "",
        GEN_NOTE,
        f"源码特性 `[ChatCommand]` 共注册 **{len(commands)}** 个命令，其中 `/help` 可见 **{len(visible)}** 个，"
        f"隐藏 **{len(commands) - len(visible)}** 个（别名与诊断用途）。",
        "",
        "分类口径与 `/help` 一致。`参数` 列为 `[ChatCommandArg]` 声明；`MCP` 表示该命令同时暴露为 MCP 工具。",
        "",
    ]
    by_cat: dict[str, list[dict]] = {}
    for c in commands:
        by_cat.setdefault(c["category"] or "其他", []).append(c)
    for cat in sorted(by_cat):
        lines += [f"## {cat}", "", "| 命令 | 说明 | 参数 | 别名 | MCP | 隐藏 |", "|---|---|---|---|---|---|"]
        for c in sorted(by_cat[cat], key=lambda x: x["name"]):
            args = ", ".join(
                f"{a['name']}{'*' if a['required'] else ''}"
                + (f"={'|'.join(a['enum'])}" if a["enum"] else "")
                for a in c["args"]
            )
            lines.append(
                f"| `{md_escape(cmd_label(c['name']))}` | {md_escape(c['description'])} | {md_escape(args) or '—'} "
                f"| {md_escape(', '.join(c['aliases'])) or '—'} "
                f"| {'是' if c['expose_to_mcp'] else '—'} | {'是' if c['is_hidden'] else '—'} |"
            )
        lines.append("")
    lines += [
        "---",
        "",
        "刷新方式：`python scripts/generate_slash_cli_node.py` 同步 help.txt/node.yaml，"
        "再 `python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py` 重生成参考页；"
        "一致性由 `non_deliverables_tools/scripts/Verify-SlashCommandPolicies.py` 把门。",
        "",
    ]
    return "\n".join(lines)


def render_flags(options: list[dict],
                 drift: list[tuple[str, list[str], list[str]]]) -> str:
    lines = [
        "# CLI 参数全表",
        "",
        GEN_NOTE,
        f"`[CliOption]` 共声明 **{len(options)}** 个参数（声明源：`{CLI_ARG_PATH.relative_to(REPO_ROOT).as_posix()}`，"
        f"参数串常量在 `JccCliArg` 枚举）。",
        "",
        "jcc 真正接受的 token = 枚举主值（长名）+ `[CliOption]` 声明的短名；枚举里挂的其它别名不会生成解析分支。"
        "（与 `CliArgParser.g.cs` 分派表的交叉核对是生成器的本地自检——CI 门禁在无编译产物的干净检出上运行，"
        "本页文案不能随产物是否存在而变；发现漂移才会把清单写进文末。）",
        "",
    ]
    by_cat: dict[str, list[dict]] = {}
    for o in options:
        by_cat.setdefault(o["category"], []).append(o)
    for cat in sorted(by_cat):
        lines += [f"## {cat}", "", "| 参数 | 别名 | 取值 | 说明 | 环境变量 | 示例 |", "|---|---|---|---|---|---|"]
        for o in sorted(by_cat[cat], key=lambda x: x["long"]):
            lines.append(
                f"| `{md_escape(o['long'])}` | {md_escape(', '.join(o['aliases'])) or '—'} "
                f"| {'`<值>`' if o['accepts_value'] else '开关'} | {md_escape(o['description'])} "
                f"| {md_escape(o['env_var']) or '—'} | {md_escape(o['example']) or '—'} |"
            )
        lines.append("")
    dead = [(o["long"], o["dead"]) for o in options if o["dead"]]
    if dead:
        lines += [
            "## 枚举里挂着但 jcc 不解析的名字",
            "",
            "下列短名在 `JccCliArg` 枚举中登记为别名，`CliArgParser.g.cs` 却没有分派条目——**文档写它们就是说谎**"
            "（TASK185 C1 因此从 README 删掉了 `--force / -f` 的 `-f`）：",
            "",
        ]
        for long_name, names in dead:
            lines.append(f"- `{long_name}`：{'、'.join(f'`{n}`' for n in names)} 不会被接受")
        lines.append("")
    if drift:
        lines += [
            "## ⚠️ 与生成器分派表不一致",
            "",
            "源码推导出的 token 和 `CliArgParser.g.cs` 的分派条目对不上，说明生成器规则变了，本脚本要跟着改：",
            "",
            "| 成员 | 源码推导 | 分派表实际 |",
            "|---|---|---|",
        ]
        for key, expect, got in drift:
            lines.append(f"| `{key}` | `{'`, `'.join(expect)}` | {('`' + '`, `'.join(got) + '`') if got else '—'} |")
        lines.append("")
    return "\n".join(lines)


def load_env_catalog() -> dict[str, dict[str, str]]:
    """解析 resources/config/env_catalog.yaml（固定缩进结构，保持架构 CI 零第三方依赖）。"""
    result: dict[str, dict[str, str]] = {}
    current: dict[str, str] | None = None
    for raw in ENV_CATALOG_PATH.read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if not line or line.startswith("#") or line == "env_vars:" or line.startswith("schema_version:"):
            continue
        if line.startswith("- name:"):
            current = {"name": line.split(":", 1)[1].strip().strip('"')}
            result[current["name"]] = current
            continue
        if current is not None and ":" in line:
            key, value = line.split(":", 1)
            value = value.strip()
            if value.startswith('"'):
                value = json.loads(value)
            current[key.strip()] = value
    return result


AUDIENCE_LABELS = {
    "user": "用户",
    "diagnostic": "诊断",
    "internal": "内部",
    "test": "测试",
}


def render_env(env: dict[str, list[str]], catalog: dict[str, dict[str, str]]) -> str:
    lines = [
        "# 环境变量全表",
        "",
        GEN_NOTE,
        f"源码中真实读取的环境变量共 **{len(env)}** 个（`Environment.GetEnvironmentVariable` 调用点 + "
        f"`[CliOption(EnvVar=...)]` 映射，含常量间接引用）。文档里出现本表没有的变量即为陈旧声明。",
        "",
        "分类/受众/说明来自 [`resources/config/env_catalog.yaml`](../../resources/config/env_catalog.yaml)，"
        "读取点由本脚本从源码扫描；新增或删除读取点须同步词典（`Verify-EnvCatalog.py` 门禁）。"
        "受众口径：用户可调 / 诊断排障 / 内部集成 / 测试专用。",
        "",
        "| 变量 | 分类 | 受众 | 说明 | 读取点 |",
        "|---|---|---|---|---|",
    ]
    for name in sorted(env):
        places = env[name]
        shown = ", ".join(f"`{p}`" for p in places[:3])
        if len(places) > 3:
            shown += f" 等 {len(places)} 处"
        meta = catalog.get(name, {})
        category = md_escape(meta.get("category", "—"))
        audience = AUDIENCE_LABELS.get(meta.get("audience", ""), meta.get("audience", "—"))
        description = md_escape(meta.get("description", "—"))
        lines.append(f"| `{name}` | {category} | {audience} | {description} | {shown} |")
    lines += ["", "---", "", "生成：`python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py`", ""]
    return "\n".join(lines)


APPDATA_PATHS = REPO_ROOT / "modules/abstractions/abstractions_primitives_configuration/src/app_data/AppDataPaths.cs"
ENVVAR_PATH = REPO_ROOT / "modules/abstractions/abstractions_primitives_configuration/src/app_data/JccEnvVar.cs"
SETTINGS_LOADER = REPO_ROOT / "modules/guard/guard_configuration/core/loading/core/SettingsLoader.cs"
ENV_CONST_PATH = REPO_ROOT / "modules/abstractions/abstractions_primitives_utils/src/constants/cli_ansi/JccEnvVarConst.cs"


def load_env_const_values() -> dict[str, str]:
    """JccEnvVar 枚举成员 → 真实变量名（[EnumValue]）；含手写常量表兜底。"""
    mapping: dict[str, str] = {}
    for path in (ENVVAR_PATH, ENV_CONST_PATH):
        if not path.exists():
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        for m in re.finditer(r'\[EnumValue\("([^"]+)"\)\]\s*(?:\[\w+\([^)]*\)\]\s*)*(\w+)\s*[,=]', text):
            mapping[m.group(2)] = m.group(1)
        for m in re.finditer(r'const string (\w+)\s*=\s*"(JCC_[A-Z0-9_]+)"', text):
            mapping.setdefault(m.group(1), m.group(2))
    return mapping


def load_config_layout() -> tuple[list[tuple[str, str, str]], list[tuple[str, str, str]], list[tuple[str, str]]]:
    """从 AppDataPaths 抽取：env 覆盖项、~/.jcc 派生路径、SettingsLoader 实际读写的文件名。"""
    text = APPDATA_PATHS.read_text(encoding="utf-8", errors="replace")
    env_map = load_env_const_values()

    overrides: list[tuple[str, str, str]] = []
    for m in re.finditer(r'(\w+(?:FileName|FolderName))\s*=\s*ResolveEnv\(\s*JccEnvVar\.(\w+)\s*,\s*"([^"]*)"', text):
        slot, member, default = m.groups()
        overrides.append((slot, env_map.get(member, member), default))
    for m in re.finditer(r'AppDataFolder:\s*ResolveEnv\(\s*JccEnvVar\.(\w+)\s*,\s*"([^"]*)"', text):
        overrides.insert(0, ("<root>", env_map.get(m.group(1), m.group(1)), m.group(2)))

    derived: list[tuple[str, str, str]] = []
    lines = text.splitlines()
    summary = ""
    for i, line in enumerate(lines):
        s = re.match(r"\s*///\s*<summary>(.*?)</summary>", line)
        if s:
            summary = s.group(1).strip()
            continue
        p = re.match(r"\s*public string (\w+) =>\s*(.+?);\s*$", line)
        if p:
            derived.append((p.group(1), summary, p.group(2).strip()))
            summary = ""
            continue
        if re.match(r"\s*(///|public|private|internal)", line):
            if not line.strip().startswith("///"):
                summary = ""

    loader = SETTINGS_LOADER.read_text(encoding="utf-8", errors="replace")
    tree: list[tuple[str, str]] = []
    seen: set[tuple[str, str]] = set()
    for m in re.finditer(r'Path\.Combine\((\w+)\s*,\s*"([^"]+\.ya?ml)"', loader):
        var, fname = m.groups()
        dir_hint = {"vendorsDir": "providers_llm/<供应商>/", "vendorDir": "providers_llm/<供应商>/",
                    "providerDir": "providers_search/<供应商>/", "baseDir": "",
                    "currentDir": "current/", "managedDir": "managed/"}.get(var)
        if dir_hint is None:
            stem = re.sub(r"Dir$", "", var)
            dir_hint = re.sub(r"(?<=[a-z0-9])([A-Z])", r"-\1", stem).lower() + "/"
        key = (dir_hint, fname)
        if key not in seen:
            seen.add(key)
            tree.append(key)
    tree.sort()
    return overrides, derived, tree


def render_config(overrides, derived, tree) -> str:
    lines = [
        "# 配置文件与目录",
        "",
        GEN_NOTE,
        "全部路径的唯一真相在 `AppDataPaths.cs`；文件名由 `SettingsLoader` 的读写点决定。",
        "配置树布局见 ADR 0176，供应商内置预设见 ADR 0197（`resources/guard/vendor_inferences.yml`）。",
        "",
        "## 目录树（ADR 0176 树状布局）",
        "",
        "```text",
        "~/.jcc/",
    ]
    for slot, _var, default in overrides:
        if slot.endswith("FileName"):
            lines.append(f"├── {default}")
    for d, f in tree:
        lines.append(f"├── {d}{f}")
    lines += [
        "```",
        "",
        "第一组是 `AppDataPaths.Files` 槽位的默认文件名（按各自属性组合落盘，"
        "MCP 相关实际位于 `mcp/` 子目录），第二组是 `SettingsLoader` 里带目录前缀的子文件。",
        "",
        "读取顺序：`settings.yml` 本体 → 合并 `providers_llm/<供应商>/config.yml` + `models.yml` → 合并 `current/`。",
        "只有 `SettingsLoader.LoadUserSettingsFromDirAsync` 会合并子文件；`ConfigLoader.LoadSettingsJsonAsync` 只读本体"
        "（Hub 曾因误用后者导致供应商目录恒空，TASK185 真机复现）。",
        "",
        "## 路径槽位与默认值",
        "",
        "| 槽位 | 覆盖用环境变量 | 默认值 |",
        "|---|---|---|",
    ]
    for slot, var, default in overrides:
        lines.append(f"| `{slot}` | {f'`{var}`' if var != slot else '—'} | `{default}` |")
    lines += [
        "",
        "## 派生路径（代码内属性 → 组合表达式）",
        "",
        "| 属性 | 说明 | 组合 |",
        "|---|---|---|",
    ]
    for name, doc, expr in derived:
        lines.append(f"| `{name}` | {md_escape(doc) or '—'} | `{md_escape(expr[:110])}` |")
    lines += ["", "---", "", "生成：`python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py`", ""]
    return "\n".join(lines)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--check", action="store_true")
    args = ap.parse_args()

    commands = gen.scan_modules(REPO_ROOT / "modules", gen.load_command_names())
    flags = load_flag_names()
    parser = load_parser_tokens()
    options, drift = load_cli_options(flags, parser)
    env = load_env_vars()
    env_catalog = load_env_catalog()

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    overrides, derived, tree = load_config_layout()
    if parser is not None:
        print("[OK] CliArgParser.g.cs 分派表交叉核对一致"
            if not drift else f"[WARN] CliArgParser.g.cs 分派表漂移 {len(drift)} 项（见 cli-flags.md 文末清单）")
    pages = {
        "slash-commands.md": render_commands(commands),
        "cli-flags.md": render_flags(options, drift),
        "env-vars.md": render_env(env, env_catalog),
        "config-files.md": render_config(overrides, derived, tree),
    }
    stale = []
    for name, text in pages.items():
        path = OUT_DIR / name
        body = text if text.endswith("\n") else text + "\n"
        if args.check:
            if not path.exists() or path.read_text(encoding="utf-8") != body:
                stale.append(name)
        else:
            # .gitattributes 把 docs/reference 钉为 eol=crlf，按 LF 落盘会让工作区显示「假 modified」；
            # --check 的 read_text 走通用换行，CRLF/LF 都能与 body 比对一致
            path.write_text(body, encoding="utf-8", newline="\r\n")
            print(f"[OK] {path.relative_to(REPO_ROOT).as_posix()}")
    if args.check:
        if stale:
            print(f"[FAIL] 参考页与源码不一致，需重新生成: {', '.join(stale)}")
            return 1
        print("[OK] 参考页与源码一致")
    print(f"=== 汇总: {len(commands)} 命令 / {len(options)} CLI 参数 / {len(env)} 环境变量 ===")
    return 1 if stale else 0


if __name__ == "__main__":
    sys.exit(main())
