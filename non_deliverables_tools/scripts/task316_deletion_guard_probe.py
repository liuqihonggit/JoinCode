#!/usr/bin/env python3
"""TASK316 删除保护真机验收探针（可重复运行，不执行任何真实删除）。

用法：
  python non_deliverables_tools/scripts/task314_deletion_guard_probe.py

前提：
  artifacts/bin/JoinCode/Debug/net10.0/jcc.exe 已通过正常构建生成。

脚本行为：
  1. 在忽略目录 .xxx/deletion-guard-probe/<run-id>/ 与系统临时目录建立一次性夹具；
  2. 逐条调用真实 jcc.exe mcp_call（delete_path / file_delete / bash / powershell）
     验证 deletion_guard.yml 全部条目、策略链阈值、状态机可观察轨迹、装配零件；
  3. 不删除夹具（不污染 git，不触发不可逆操作），失败以非零退出。
"""

from __future__ import annotations

import base64
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from typing import Callable

REPO_ROOT = Path(__file__).resolve().parents[2]
JCC_EXE = REPO_ROOT / "artifacts" / "bin" / "JoinCode" / "Debug" / "net10.0" / "jcc.exe"

GATE_POLICIES = [
    "DeletionReparsePointTargetPolicy",
    "DeletionReparsePointSubtreePolicy",
    "DeletionProtectedPathPolicy",
    "DeletionIncompleteScanPolicy",
    "DeletionUnverifiableScanPolicy",
    "DeletionBuildArtifactAllowPolicy",
    "DeletionHardSizePolicy",
    "DeletionHardFileCountPolicy",
    "DeletionCautionSizePolicy",
    "DeletionNonEmptyPolicy",
    "DeletionTruncationOrAncestorPolicy",
    "DeletionEmptyTargetAllowPolicy",
]

CLEARED_ENV = (
    "JCC_USE_POWERSHELL_TOOL",
    "JCC_POWERSHELL_PATH",
    "JCC_PERMISSION_MODE",
    "JCC_DELETION_WARN_BYTES",
    "JCC_DELETION_MAX_FILES",
    "JCC_DELETION_CAUTION_BYTES",
    "JCC_DELETION_SCAN_MAX_FILES",
    "JCC_DELETION_SCAN_BUDGET_MS",
    "JCC_DELETION_PROTECT_SYSTEM_PATHS",
    "JCC_DELETION_SOFT_DELETE",
)


class Probe:
    """收集逐项检查结果。"""

    def __init__(self) -> None:
        self.passed = 0
        self.failed: list[tuple[str, str]] = []
        self.skipped = 0

    def check(self, name: str, condition: bool, detail: str = "") -> None:
        if condition:
            print(f"[OK] {name}")
            self.passed += 1
        else:
            one_line = " ".join(detail.split())[:500]
            print(f"[FAIL] {name} :: {one_line}")
            self.failed.append((name, one_line))

    def skip(self, name: str, reason: str) -> None:
        print(f"[SKIP] {name} :: {reason}")
        self.skipped += 1


def base_env() -> dict[str, str]:
    env = os.environ.copy()
    for key in CLEARED_ENV:
        env.pop(key, None)
    return env


def parse_payload(raw: str) -> dict:
    stripped = raw.strip()
    if not stripped:
        return {}
    try:
        parsed = json.loads(stripped)
        if isinstance(parsed, dict):
            return parsed
    except json.JSONDecodeError:
        pass
    for line in reversed(stripped.splitlines()):
        candidate = line.strip()
        if not candidate.startswith("{"):
            continue
        try:
            parsed = json.loads(candidate)
            if isinstance(parsed, dict):
                return parsed
        except json.JSONDecodeError:
            continue
    return {}


def extract_text(payload: dict, raw: str) -> str:
    parts: list[str] = []
    if raw.strip():
        parts.append(raw.strip())
    data = payload.get("data")
    if isinstance(data, str):
        parts.append(data)
        try:
            decoded = json.loads(data)
            if isinstance(decoded, dict) and isinstance(decoded.get("message"), str):
                parts.append(decoded["message"])
        except json.JSONDecodeError:
            pass
    elif isinstance(data, dict):
        content = data.get("content")
        if isinstance(content, list):
            for item in content:
                if not isinstance(item, dict):
                    continue
                text = item.get("text")
                if not isinstance(text, str):
                    continue
                parts.append(text)
                try:
                    decoded = json.loads(text)
                    if isinstance(decoded, dict) and isinstance(decoded.get("message"), str):
                        parts.append(decoded["message"])
                except json.JSONDecodeError:
                    pass
        if isinstance(data.get("message"), str):
            parts.append(data["message"])
    error = payload.get("error")
    if isinstance(error, dict) and isinstance(error.get("message"), str):
        parts.append(error["message"])
    return "\n".join(parts)


def run_jcc(args: list[str], env_extra: dict[str, str] | None = None, timeout: int = 20) -> dict:
    env = base_env()
    if env_extra:
        env.update(env_extra)
    proc = subprocess.run(
        [str(JCC_EXE), *args],
        cwd=str(REPO_ROOT),
        env=env,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=timeout,
    )
    payload = parse_payload(proc.stdout)
    data = payload.get("data")
    is_error = proc.returncode != 0 or payload.get("ok") is False or (
        isinstance(data, dict) and bool(data.get("isError"))
    )
    return {
        "code": proc.returncode,
        "payload": payload,
        "is_error": is_error,
        "text": extract_text(payload, proc.stdout + "\n" + proc.stderr),
        "stderr": proc.stderr,
    }


def mcp_call(tool: str, arguments: dict, env_extra: dict[str, str] | None = None) -> dict:
    return run_jcc(["mcp_call", tool, json.dumps(arguments, ensure_ascii=False)], env_extra)


def rel(path: Path) -> str:
    return path.relative_to(REPO_ROOT).as_posix()


def find_pwsh() -> Path | None:
    candidates: list[Path] = []
    env_path = os.environ.get("JCC_POWERSHELL_PATH")
    if env_path:
        candidates.append(Path(env_path))
    which = shutil.which("pwsh")
    if which:
        candidates.append(Path(which))
    local_app_data = os.environ.get("LOCALAPPDATA")
    if local_app_data:
        candidates.append(Path(local_app_data) / "Microsoft" / "WindowsApps" / "pwsh.exe")
    for candidate in candidates:
        if candidate.is_file():
            return candidate
    return None


def make_fixtures() -> tuple[Path, Path, dict]:
    run_id = time.strftime("%Y%m%d-%H%M%S") + f"-{os.getpid()}"
    root = REPO_ROOT / ".xxx" / "deletion-guard-probe" / run_id
    root.mkdir(parents=True, exist_ok=True)
    fixtures: dict[str, object] = {}

    sample = root / "sample.txt"
    sample.write_text("hello", encoding="utf-8")
    fixtures["sample"] = sample

    approval_sample = root / "approval_sample.txt"
    approval_sample.write_text("hello", encoding="utf-8")
    fixtures["approval_sample"] = approval_sample

    root_git_config = root / ".git" / "config"
    root_git_config.parent.mkdir(parents=True, exist_ok=True)
    root_git_config.write_text("gitdir: probe", encoding="utf-8")
    fixtures["git_config"] = root_git_config
    nested_git_config = root / "nested" / ".git" / "config"
    nested_git_config.parent.mkdir(parents=True, exist_ok=True)
    nested_git_config.write_text("gitdir: probe", encoding="utf-8")
    fixtures["nested_git_config"] = nested_git_config

    db_files = []
    for ext in (".mdf", ".ldf", ".sqlite", ".sqlite3", ".db"):
        db_path = root / f"sample{ext}"
        db_path.write_text("db", encoding="utf-8")
        db_files.append((ext, db_path))
    fixtures["dbs"] = db_files

    segments = []
    for segment in ("bin", "obj", "build", "artifacts", "testresults", "coverage", "dist"):
        seg_dir = root / "segments" / segment
        seg_dir.mkdir(parents=True, exist_ok=True)
        (seg_dir / "nested.txt").write_text("artifact", encoding="utf-8")
        segments.append((segment, seg_dir))
    fixtures["segments"] = segments

    empty_dir = root / "empty_target"
    empty_dir.mkdir(parents=True, exist_ok=True)
    fixtures["empty_dir"] = empty_dir

    incomplete_dir = root / "incomplete_dir"
    incomplete_dir.mkdir(parents=True, exist_ok=True)
    (incomplete_dir / "a.txt").write_text("a", encoding="utf-8")
    (incomplete_dir / "b.txt").write_text("b", encoding="utf-8")
    fixtures["incomplete_dir"] = incomplete_dir

    scripts_dir = root / "scripts"
    scripts_dir.mkdir(parents=True, exist_ok=True)
    script_bodies = {
        "del-cmd.ps1": '(rm -LiteralPath "C:\\jcc-probe-nonexistent" -Force)',
        "del-semicolon.ps1": 'Get-Date;ri -LiteralPath "C:\\jcc-probe-nonexistent" -Force',
        "del-dir-api.ps1": '[System.IO.Directory]::Delete("C:\\jcc-probe-nonexistent")',
        "del-file-api.ps1": '[System.IO.File]::Delete("C:\\jcc-probe-nonexistent")',
        "safe.ps1": "Get-Date | Format-Table",
    }
    scripts: dict[str, Path] = {}
    for name, body in script_bodies.items():
        script_path = scripts_dir / name
        script_path.write_text(body, encoding="utf-8")
        scripts[name] = script_path
    fixtures["scripts"] = scripts

    temp_root = Path(tempfile.mkdtemp(prefix="jcc-deletion-probe-"))
    (temp_root / "sample.txt").write_text("hello", encoding="utf-8")
    (temp_root / ".git").mkdir(parents=True, exist_ok=True)
    (temp_root / ".git" / "config").write_text("gitdir: probe", encoding="utf-8")
    (temp_root / "sample.db").write_text("db", encoding="utf-8")
    fixtures["temp_root"] = temp_root

    if os.name == "nt":
        junction_target = root / "junction_target"
        junction_target.mkdir(parents=True, exist_ok=True)
        (junction_target / "inside.txt").write_text("inside", encoding="utf-8")
        junction_parent = root / "junction_parent"
        junction_parent.mkdir(parents=True, exist_ok=True)
        junction_link = junction_parent / "linked"
        link_proc = subprocess.run(
            ["cmd", "/c", "mklink", "/J", str(junction_link), str(junction_target)],
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
        )
        if link_proc.returncode == 0 and junction_link.exists():
            fixtures["junction_target"] = junction_target
            fixtures["junction_parent"] = junction_parent
            fixtures["junction_link"] = junction_link
    return root, temp_root, fixtures


def path_arg(path: Path) -> str:
    try:
        return rel(path)
    except ValueError:
        return str(path)


def delete_dry(path: Path, env_extra: dict[str, str] | None = None, recursive: bool = False) -> dict:
    arguments: dict[str, object] = {"path": path_arg(path), "dry_run": True}
    if recursive:
        arguments["recursive"] = True
    return mcp_call("delete_path", arguments, env_extra)


def run_batch(
    probe: Probe,
    specs: list[tuple[str, Callable[[], dict], Callable[[dict], tuple[bool, str]]]],
    workers: int = 6,
) -> None:
    if not specs:
        return
    with ThreadPoolExecutor(max_workers=min(workers, len(specs))) as pool:
        pending = [(name, predicate, pool.submit(call)) for name, call, predicate in specs]
        for name, predicate, future in pending:
            try:
                res = future.result()
            except Exception as exc:  # noqa: BLE001 - 探针需要把异常记成失败项
                probe.check(name, False, f"{type(exc).__name__}: {exc}")
                continue
            try:
                ok, detail = predicate(res)
            except Exception as exc:  # noqa: BLE001 - 断言异常记成失败项
                probe.check(name, False, f"断言异常 {type(exc).__name__}: {exc}; {res.get('text', '')}")
                continue
            probe.check(name, ok, detail)


def contains(needle: str, res: dict, *, expect_error: bool = False) -> tuple[bool, str]:
    return (res["is_error"] == expect_error and needle in res["text"], res["text"])


def main() -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    if not JCC_EXE.is_file():
        print(f"[FAIL] 未找到 jcc.exe：{JCC_EXE}（先构建 modules/apps/cli/JoinCode.csproj）")
        return 2

    probe = Probe()
    root, temp_root, fx = make_fixtures()
    print(f"[INFO] 夹具目录：{root}")
    print(f"[INFO] 临时目录：{temp_root}")

    # ── 1. 装配：YAML 零件与策略链 ───────────────────────────────────
    dump = run_jcc(["--dump-nodes", "--json"], timeout=40)
    dump_text = dump["text"] + "\n" + json.dumps(dump["payload"], ensure_ascii=False)
    probe.check(
        "装配：--dump-nodes 含 service/DeletionGateChain 与 serviceCount",
        dump["code"] == 0 and "service/DeletionGateChain" in dump_text and "serviceCount" in dump_text,
        dump_text,
    )
    missing_policies = [name for name in GATE_POLICIES if f"service/{name}" not in dump_text and name not in dump_text]
    probe.check(
        "装配：12 个 IDeletionGatePolicy 策略零件全部出现",
        not missing_policies,
        f"缺少 {missing_policies}",
    )

    # ── 2. protected_paths.deny_segments / database_extensions ─────────
    deny_specs = []
    for label, path in (("根 .git", fx["git_config"]), ("嵌套 .git", fx["nested_git_config"])):
        deny_specs.append((
            f"YAML deny_segments：{label} 经 delete_path 阻断",
            lambda path=path: delete_dry(path),
            lambda res, path=path: (res["is_error"] and "拒绝删除 .git 目录" in res["text"] and path.exists(), res["text"]),
        ))
    run_batch(probe, deny_specs)

    db_specs = []
    for ext, db_path in fx["dbs"]:
        db_specs.append((
            f"YAML database_extensions：{ext} 阻断",
            lambda db_path=db_path: delete_dry(db_path),
            lambda res, ext=ext, db_path=db_path: (
                res["is_error"] and "拒绝删除数据库文件" in res["text"] and ext in res["text"] and db_path.exists(),
                res["text"],
            ),
        ))
    run_batch(probe, db_specs)

    # ── 3. sensitive_user_subdirectories（仅检查不存在路径，不创建文件） ──
    if os.name == "nt":
        home = Path.home()
        sensitive_specs = []
        for sub in ("Desktop", "Documents", "Downloads", "Pictures", "Videos", "Music", "AppData"):
            target = str(home / sub / "jcc-deletion-probe-nonexistent.txt")
            sensitive_specs.append((
                f"YAML sensitive_user_subdirectories：{sub} 阻断",
                lambda target=target: mcp_call("delete_path", {"path": target, "dry_run": True}),
                lambda res, sub=sub: (
                    res["is_error"] and "拒绝删除受保护系统目录" in res["text"] and sub in res["text"],
                    res["text"],
                ),
            ))
        run_batch(probe, sensitive_specs)
    else:
        probe.skip("YAML sensitive_user_subdirectories", "仅 Windows 用户目录规则")

    # ── 4. 临时目录豁免与叠加保护 ─────────────────────────────────────
    temp_specs = [
        (
            "YAML temp 豁免：临时目录普通文件可预览",
            lambda: delete_dry(temp_root / "sample.txt"),
            lambda res: (
                (not res["is_error"])
                and "删除预览" in res["text"]
                and "拒绝删除受保护系统目录" not in res["text"],
                res["text"],
            ),
        ),
        (
            "YAML temp 豁免：bash 删除进入确认流程而非硬闸/受保护路径阻断",
            lambda: mcp_call(
                "bash",
                {"command": f'Remove-Item -LiteralPath "{temp_root / "sample.txt"}" -Force', "working_directory": str(REPO_ROOT)},
            ),
            lambda res: (
                "硬闸阻断" not in res["text"] and "拒绝删除受保护系统目录" not in res["text"],
                res["text"],
            ),
        ),
        (
            "YAML temp 豁免不绕过 .git",
            lambda: delete_dry(temp_root / ".git" / "config"),
            lambda res: (res["is_error"] and "拒绝删除 .git 目录" in res["text"], res["text"]),
        ),
        (
            "YAML temp 豁免不绕过数据库",
            lambda: delete_dry(temp_root / "sample.db"),
            lambda res: (res["is_error"] and "拒绝删除数据库文件" in res["text"], res["text"]),
        ),
    ]
    run_batch(probe, temp_specs)

    # ── 5. build_artifact_segments ─────────────────────────────────────
    build_specs = []
    for segment, seg_dir in fx["segments"]:
        build_specs.append((
            f"YAML build_artifact_segments：{segment} 预览为编译产物直删",
            lambda seg_dir=seg_dir: delete_dry(seg_dir, recursive=True),
            lambda res: (
                (not res["is_error"])
                and "删除预览" in res["text"]
                and "编译产物" in res["text"]
                and "硬闸提示" not in res["text"],
                res["text"],
            ),
        ))
    bin_dir = fx["segments"][0][1]
    build_specs.append((
        "策略链 Order：build-artifact-allow 先于 hard-size",
        lambda: delete_dry(bin_dir, {"JCC_DELETION_WARN_BYTES": "1"}, recursive=True),
        lambda res: (
            (not res["is_error"]) and "编译产物" in res["text"] and "硬阈 1 B" not in res["text"],
            res["text"],
        ),
    ))
    run_batch(probe, build_specs)

    # ── 6. 策略链阈值分支 ─────────────────────────────────────────────
    threshold_specs = [
        (
            "策略链 hard-size：硬阈提示",
            lambda: delete_dry(fx["sample"], {"JCC_DELETION_WARN_BYTES": "1"}),
            lambda res: ((not res["is_error"]) and "硬阈 1 B" in res["text"], res["text"]),
        ),
        (
            "策略链 hard-file-count：文件数硬阈提示",
            lambda: delete_dry(fx["sample"], {"JCC_DELETION_MAX_FILES": "0"}),
            lambda res: ((not res["is_error"]) and "文件数 1 > 硬阈 0" in res["text"], res["text"]),
        ),
        (
            "策略链 caution-size：软阈提示",
            lambda: delete_dry(fx["sample"], {"JCC_DELETION_CAUTION_BYTES": "1"}),
            lambda res: ((not res["is_error"]) and "超过软阈 1 B" in res["text"], res["text"]),
        ),
        (
            "策略链 non-empty：非空目标提示",
            lambda: delete_dry(fx["sample"]),
            lambda res: ((not res["is_error"]) and "删除目标非空" in res["text"], res["text"]),
        ),
        (
            "策略链 empty-target-allow：空目录无硬闸提示",
            lambda: delete_dry(fx["empty_dir"]),
            lambda res: (
                (not res["is_error"]) and "删除预览" in res["text"] and "硬闸提示" not in res["text"],
                res["text"],
            ),
        ),
        (
            "策略链 incomplete-scan：枚举不完整提示",
            lambda: delete_dry(fx["incomplete_dir"], {"JCC_DELETION_SCAN_MAX_FILES": "1"}, recursive=True),
            lambda res: ("枚举不完整" in res["text"], res["text"]),
        ),
    ]
    if "junction_link" in fx:
        threshold_specs.extend([
            (
                "策略链 reparse-point-target：junction 目标阻断",
                lambda: delete_dry(fx["junction_link"]),
                lambda res: (
                    res["is_error"]
                    and ("ReparsePoint" in res["text"] or "符号链接" in res["text"] or "junction" in res["text"]),
                    res["text"],
                ),
            ),
            (
                "策略链 reparse-point-subtree：含 junction 子树阻断",
                lambda: delete_dry(fx["junction_parent"], recursive=True),
                lambda res: (
                    "硬闸提示" in res["text"]
                    and ("符号链接" in res["text"] or "ReparsePoint" in res["text"] or "junction" in res["text"]),
                    res["text"],
                ),
            ),
        ])
    else:
        probe.skip("策略链 reparse-point 场景", "当前环境无法创建 junction")
    run_batch(probe, threshold_specs)

    # ── 7. DeletionJob 状态机可观察路径 ───────────────────────────────
    approval_file = fx["approval_sample"]
    state_specs = [
        (
            "状态机：未授权 delete_path 返回待授权 + 状态轨迹",
            lambda: mcp_call("delete_path", {"path": rel(approval_file), "reason": "task314 probe"}),
            lambda res: (
                res["is_error"]
                and "删除需要人类授权" in res["text"]
                and "del-" in res["text"]
                and "状态轨迹：Draft -> Evaluated -> AwaitingApproval" in res["text"]
                and approval_file.exists(),
                res["text"],
            ),
        ),
        (
            "状态机：错误指纹触发自确认并回到预览（不删除）",
            lambda: mcp_call("delete_path", {"path": rel(approval_file), "expected_fingerprint": "sha256:deadbeef"}),
            lambda res: (
                "删除自确认" in res["text"]
                and "指纹与当前事实不一致" in res["text"]
                and approval_file.exists(),
                res["text"],
            ),
        ),
        (
            "状态机：file_delete dry_run 预览成功",
            lambda: mcp_call("file_delete", {"file_path": rel(approval_file), "dry_run": True}),
            lambda res: ((not res["is_error"]) and "删除预览" in res["text"], res["text"]),
        ),
    ]
    run_batch(probe, state_specs)

    # ── 8. PowerShell 守卫：删命令 / 编码 / -File / 递归+过滤 ─────────
    ps_env = {"JCC_USE_POWERSHELL_TOOL": "1"}
    sample_abs = str(fx["sample"])
    ps_specs = []
    for command in ("remove-item", "rm", "ri", "del", "erase", "rmdir", "rd"):
        ps_specs.append((
            f"YAML powershell.deletion_commands：{command} 阻断",
            lambda command=command: mcp_call(
                "powershell",
                {"command": f'{command} -LiteralPath "{sample_abs}" -Force', "working_directory": str(REPO_ROOT)},
                ps_env,
            ),
            lambda res: (res["is_error"] and "PowerShell" in res["text"] and "阻断" in res["text"], res["text"]),
        ))
    encoded = base64.b64encode("Get-Date".encode("utf-16le")).decode("ascii")
    for flag in ("-EncodedCommand", "-enc"):
        ps_specs.append((
            f"YAML powershell.encoded_command_flags：{flag} 阻断",
            lambda flag=flag: mcp_call(
                "powershell",
                {"command": f"{flag} {encoded}", "working_directory": str(REPO_ROOT)},
                ps_env,
            ),
            lambda res: (res["is_error"] and "PowerShell" in res["text"] and "阻断" in res["text"], res["text"]),
        ))
    scripts = fx["scripts"]
    for script_name in ("del-cmd.ps1", "del-semicolon.ps1", "del-dir-api.ps1", "del-file-api.ps1"):
        script_path = scripts[script_name]
        ps_specs.append((
            f"YAML powershell.script_deletion_patterns：{script_name} 阻断",
            lambda script_path=script_path: mcp_call(
                "powershell",
                {"command": f'-NoProfile -File "{script_path}"', "working_directory": str(REPO_ROOT)},
                ps_env,
            ),
            lambda res: (res["is_error"] and "PowerShell" in res["text"] and "阻断" in res["text"], res["text"]),
        ))
    ps_specs.append((
        "YAML powershell.script_deletion_patterns：safe.ps1 不误报删除守卫",
        lambda: mcp_call(
            "powershell",
            {"command": f'-NoProfile -File "{scripts["safe.ps1"]}"', "working_directory": str(REPO_ROOT)},
            ps_env,
        ),
        lambda res: ("删除被阻断" not in res["text"] and "PowerShell 删除被阻断" not in res["text"], res["text"]),
    ))

    pwsh = find_pwsh()
    if pwsh is not None:
        pwsh_env = {"JCC_USE_POWERSHELL_TOOL": "1", "JCC_POWERSHELL_PATH": str(pwsh)}
        for flag in ("-Recurse", "-r", "/s", "-Include *.txt", "-Filter *.txt", "-Exclude *.txt"):
            if flag.startswith(("-Include", "-Filter", "-Exclude")):
                command = f'Remove-Item -LiteralPath "{sample_abs}" -Recurse {flag}'
                label = flag
            else:
                command = f'Remove-Item -LiteralPath "{sample_abs}" {flag} -Include *.txt'
                label = f"{flag} + -Include"
            ps_specs.append((
                f"YAML powershell 递归/过滤组合：{label} 命中 #16153 守卫",
                lambda command=command: mcp_call(
                    "powershell",
                    {"command": command, "working_directory": str(REPO_ROOT)},
                    pwsh_env,
                ),
                lambda res: (res["is_error"] and ("16153" in res["text"] or "误删目录本身" in res["text"]), res["text"]),
            ))
    else:
        probe.skip("YAML powershell 递归/过滤组合", "未找到 pwsh.exe（可设置 JCC_POWERSHELL_PATH）")
    run_batch(probe, ps_specs)

    # ── 9. bash 硬闸链路（DeletionConfirmNode 注入策略链） ────────────
    run_batch(probe, [
        (
            "bash DeletionConfirmNode：受保护 .git 命中注入策略链",
            lambda: mcp_call(
                "bash",
                {"command": f'Remove-Item -Recurse -Force "{fx["git_config"]}"', "working_directory": str(REPO_ROOT)},
            ),
            lambda res: (
                res["is_error"] and "硬闸阻断" in res["text"] and "拒绝删除 .git 目录" in res["text"],
                res["text"],
            ),
        ),
    ])

    print(f"\n[DONE] passed={probe.passed} failed={len(probe.failed)} skipped={probe.skipped}")
    if probe.failed:
        for name, detail in probe.failed:
            print(f"  - {name}: {detail}")
        return 1
    return 0

if __name__ == "__main__":
    raise SystemExit(main())