"""Repeatable positive/negative self-test for tools/check_skin_pck.py.

Positive: exports YukiMod to tmp (or reuses --positive-pck) and expects exit 0,
13 deduplicated required paths.
Negative: builds a tiny placeholder PCK missing one required scene and expects
exit != 0 with the full missing path printed.
"""

import argparse
import base64
import os
import shutil
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import check_skin_pck as checker

DEFAULT_GODOT = r"E:\SOFT\godot\Godot_v4.5.1-stable_mono_win64\Godot_v4.5.1-stable_mono_win64_console.exe"
PNG_1X1 = base64.b64decode(
    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="
)
TSCN = '[gd_scene format=3]\n\n[node name="Root" type="Node"]\n'


def run(cmd):
    print("+", " ".join(str(c) for c in cmd))
    return subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")


def build_negative_pck(repo: Path, godot: Path, out_dir: Path, paths: list[str], missing: str) -> Path:
    project = out_dir / "negative_project"
    if project.exists():
        shutil.rmtree(project)
    project.mkdir(parents=True)
    (project / "project.godot").write_text(
        'config_version=5\n\n[application]\nconfig/name="CznPckNegative"\n', encoding="utf-8"
    )
    (project / "export_presets.cfg").write_text(
        '[preset.0]\nname="Pack"\nplatform="Windows Desktop"\nrunnable=false\n'
        'export_filter="all_resources"\ninclude_filter=""\nexclude_filter=""\nexport_path=""\n'
        "[preset.0.options]\nbinary_format/embed_pck=false\n",
        encoding="utf-8",
    )
    for rel in paths:
        if rel == missing:
            continue
        if not rel.startswith("res://"):
            raise ValueError(rel)
        target = project / rel[len("res://"):]
        target.parent.mkdir(parents=True, exist_ok=True)
        if target.suffix.lower() == ".png":
            target.write_bytes(PNG_1X1)
        else:
            target.write_text(TSCN, encoding="utf-8")
    imported = run([str(godot), "--headless", "--path", str(project), "--import"])
    if imported.returncode != 0:
        raise RuntimeError("negative project import failed: " + imported.stderr)
    pck = out_dir / "negative_missing_one.pck"
    if pck.exists():
        pck.unlink()
    exported = run([str(godot), "--headless", "--path", str(project), "--export-pack", "Pack", str(pck)])
    if exported.returncode != 0 or not pck.is_file():
        raise RuntimeError("negative PCK export failed: " + exported.stderr)
    return pck


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.environ.get("GODOT_BIN", DEFAULT_GODOT))
    parser.add_argument("--positive-pck", help="Existing YukiMod PCK; otherwise export fresh to tmp")
    args = parser.parse_args()

    repo = Path(__file__).resolve().parents[1]
    godot = Path(args.godot)
    out_root = repo / "tmp" / "skin_pck_selftest"
    out_root.mkdir(parents=True, exist_ok=True)

    paths, per_source = checker.required_paths(repo)
    print(f"source counts: { {k: len(v) for k, v in per_source.items()} }")
    print(f"deduplicated required paths: {len(paths)}")
    if len(paths) != 13:
        print(f"FAIL: expected 13 deduplicated paths, found {len(paths)}")
        return 1

    if args.positive_pck:
        positive_pck = Path(args.positive_pck).resolve()
    else:
        positive_pck = out_root / "YukiMod_positive.pck"
        if not positive_pck.is_file():
            exported = run([
                str(godot), "--headless", "--path", str(repo),
                "--export-pack", "BasicExport", str(positive_pck),
            ])
            if exported.returncode != 0 or not positive_pck.is_file():
                raise RuntimeError("positive PCK export failed: " + exported.stderr)

    positive_cmd = [
        sys.executable, str(repo / "tools" / "check_skin_pck.py"),
        "--pck", str(positive_pck), "--out", str(out_root / "positive"), "--godot", str(godot),
    ]
    positive = run(positive_cmd)
    print(positive.stdout)
    if positive.returncode != 0 or "RESULT PASS checked=13 missing=0" not in positive.stdout:
        print("FAIL: positive check did not pass with 13 paths")
        return 1

    missing = "res://YukiMod/skins/lin/scenes/characters/lin_rest_site.tscn"
    negative_pck = build_negative_pck(repo, godot, out_root, paths, missing)
    negative_cmd = [
        sys.executable, str(repo / "tools" / "check_skin_pck.py"),
        "--pck", str(negative_pck), "--out", str(out_root / "negative"), "--godot", str(godot),
    ]
    negative = run(negative_cmd)
    print(negative.stdout)
    report = (out_root / "negative" / "pck_required_report.txt").read_text(encoding="utf-8")
    if negative.returncode == 0:
        print("FAIL: negative check returned 0")
        return 1
    if f"RESULT FAIL checked=13 missing=" not in negative.stdout or "missing=1" not in negative.stdout:
        print("FAIL: negative check did not report exactly one missing path")
        return 1
    if missing not in negative.stdout or f"MISSING {missing}" not in negative.stdout:
        print("FAIL: negative output did not print full missing path")
        return 1
    if f"MISSING {missing}" not in report or "MISSING_COUNT=1" not in report:
        print("FAIL: negative report is missing expected entry")
        return 1

    print(f"NEGATIVE PASS exit={negative.returncode} missing={missing}")
    print("SELFTEST PASS positive=13/13 negative_exit_nonzero=1")
    return 0


if __name__ == "__main__":
    sys.exit(main())
