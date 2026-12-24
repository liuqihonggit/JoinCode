#!/usr/bin/env python3
"""死代码同步门禁（TASK362 P5）：只跑 analyze 或受影响的单域 scope，严禁全仓 audit。

门禁口径：以基线文件中的存量 dead 符号为上限，只拦**新增** dead；存量不计。
基线只减不增：--update-baseline 只允许把基线收缩到当前 dead 的子集，发现新增 dead 直接失败。

用法:
  python non_deliverables_tools/scripts/Verify-DeadCode.py --scope modules/services
  python non_deliverables_tools/scripts/Verify-DeadCode.py --project path/to/App.csproj
  python non_deliverables_tools/scripts/Verify-DeadCode.py --scope modules/services --update-baseline
  python non_deliverables_tools/scripts/Verify-DeadCode.py --scope modules/services --init-baseline
参数:
  --scope <dir>       只审计该子目录范围（走 deadcode audit --scope 快路径）
  --project <csproj>  单项目符号扫描（走 deadcode analyze 快路径）
  --baseline <file>   基线文件（默认 configs/deadcode-baseline.txt）
  --roots <yaml>      根清单 YAML（可选）
  --jcc-audit <exe>   指定 jcc-audit 可执行文件（默认 artifacts/bin/JccAuditCli/Debug/net10.0/jcc-audit.exe）
  --timeout <sec>     单次调用上限（固定上限 30 秒，不接受更大的值）
退出码: 0 通过 / 1 有新增 dead 或调用失败 / 2 用法错误。
"""
from __future__ import annotations

import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DEFAULT_BASELINE = ROOT / "non_deliverables_tools/jcc_audit_ast_cli/configs/deadcode-baseline.txt"
DEFAULT_EXE = ROOT / "artifacts/bin/JccAuditCli/Debug/net10.0/jcc-audit.exe"
SLNX = "build/sln/JoinCode.slnx"
MAX_TIMEOUT = 30
HEADER = [
    "# 死代码存量基线（只减不增；每行一个符号，# 开头为注释）",
    "# 由 jcc-audit deadcode audit / Verify-DeadCode.py --update-baseline 维护，新增死代码不得写入基线。",
]


def fail(message: str, code: int = 1) -> int:
    print(f"[FAIL] {message}")
    return code


def parse_args(argv: list[str]) -> dict[str, object]:
    args: dict[str, object] = {
        "scope": None,
        "project": None,
        "baseline": str(DEFAULT_BASELINE),
        "roots": None,
        "exe": str(DEFAULT_EXE),
        "timeout": MAX_TIMEOUT,
        "update": False,
        "init": False,
    }
    i = 0
    value_keys = {"--scope": "scope", "--project": "project", "--baseline": "baseline", "--roots": "roots", "--jcc-audit": "exe"}
    while i < len(argv):
        item = argv[i]
        if item in ("-h", "--help"):
            print(__doc__)
            raise SystemExit(0)
        if item == "--update-baseline":
            args["update"] = True
        elif item == "--init-baseline":
            args["init"] = True
        elif item == "--timeout":
            if i + 1 >= len(argv) or not argv[i + 1].isdigit():
                raise ValueError("--timeout 需要正整数")
            i += 1
            args["timeout"] = min(int(argv[i]), MAX_TIMEOUT)
        elif item in value_keys:
            if i + 1 >= len(argv):
                raise ValueError(f"选项 {item} 缺少参数值")
            i += 1
            args[value_keys[item]] = argv[i]
        else:
            raise ValueError(f"未知参数: {item}")
        i += 1
    if bool(args["scope"]) == bool(args["project"]):
        raise ValueError("必须且只能指定 --scope 或 --project（同步门禁禁止全仓 audit）")
    if args["update"] and args["init"]:
        raise ValueError("--update-baseline 与 --init-baseline 不能同时使用")
    return args


def read_baseline(path: Path) -> set[str]:
    if not path.exists():
        return set()
    symbols: set[str] = set()
    for raw in path.read_text(encoding="utf-8-sig").splitlines():
        line = raw.strip()
        if line and not line.startswith("#"):
            symbols.add(line)
    return symbols


def write_baseline(path: Path, symbols: set[str]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    lines = HEADER + sorted(symbols)
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def pick(obj: dict, *names: str, default=None):
    for name in names:
        if name in obj:
            return obj[name]
    return default


def dead_symbols(report: dict) -> set[str]:
    findings = pick(report, "Findings", "findings", default=[]) or []
    return {
        str(item.get("Symbol") or item.get("symbol") or "")
        for item in findings
        if (item.get("Verdict") or item.get("verdict")) == "dead"
        and (item.get("Symbol") or item.get("symbol"))
    }


def build_command(args: dict[str, object], baseline: Path, gate: bool) -> list[str]:
    cmd = [str(args["exe"]), "deadcode"]
    if args["scope"]:
        cmd += ["audit", SLNX, "--scope", str(args["scope"])]
    else:
        cmd += ["analyze", str(args["project"])]
    if args["roots"]:
        cmd += ["--roots", str(args["roots"])]
    cmd += ["--format", "json", "--fail-on", "new" if gate else "none"]
    if gate:
        cmd += ["--baseline", str(baseline)]
    return cmd


def run_cli(cmd: list[str], timeout: int) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        cmd,
        cwd=str(ROOT),
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=timeout,
        check=False,
    )


def update_baseline(args: dict[str, object], baseline: Path) -> int:
    old = read_baseline(baseline)
    if not old and not args["init"]:
        return fail(f"基线不存在或为空: {baseline}；首次建立请显式加 --init-baseline")
    proc = run_cli(build_command(args, baseline, gate=False), int(args["timeout"]))
    if proc.returncode != 0:
        print(proc.stderr[-2000:])
        return fail(f"分析失败 exit={proc.returncode}")
    try:
        report = json.loads(proc.stdout)
    except json.JSONDecodeError as ex:
        return fail(f"报告 JSON 解析失败: {ex}")
    current = dead_symbols(report)
    added = sorted(current - old) if old else []
    removed = sorted(old - current)
    if added:
        print("[FAIL] 拒绝扩大基线，发现新增 dead：")
        for symbol in added:
            print(f"  [new-dead] {symbol}")
        return 1
    write_baseline(baseline, current)
    print(f"[dead-code] 基线已收缩: {len(old)} -> {len(current)}（移除 {len(removed)} 条）")
    return 0


def main() -> int:
    try:
        args = parse_args(sys.argv[1:])
    except ValueError as ex:
        print(f"[FAIL] {ex}")
        print(__doc__)
        return 2
    baseline = Path(str(args["baseline"]))
    if args["update"] or args["init"]:
        return update_baseline(args, baseline)
    cmd = build_command(args, baseline, gate=True)
    try:
        proc = run_cli(cmd, int(args["timeout"]))
    except subprocess.TimeoutExpired:
        return fail(f"超时 {args['timeout']} 秒（同步门禁只允许快路径，请缩小 scope 或改用单项目 analyze）")
    if proc.stderr.strip():
        print(proc.stderr.strip())
    if proc.returncode == 0:
        try:
            report = json.loads(proc.stdout)
            summary = pick(report, "Summary", "summary", default={}) or {}
            dead = pick(summary, "Dead", "dead", default="?")
            print(f"[dead-code] PASS dead={dead} baseline={len(read_baseline(baseline))}")
        except json.JSONDecodeError:
            print("[dead-code] PASS (报告非 JSON，跳过摘要)")
        return 0
    if proc.returncode == 2:
        return fail("命中新增死代码（exit 2）")
    if proc.returncode == 64:
        return fail("用法错误（exit 64）")
    return fail(f"jcc-audit 执行失败 exit={proc.returncode}")


if __name__ == "__main__":
    raise SystemExit(main())