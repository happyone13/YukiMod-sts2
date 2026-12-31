"""Read required skin resources from C# sources and verify them against a PCK.

Usage:
  python tools/check_skin_pck.py --pck <mod.pck> --out <output-dir>
      [--repo <YukiMod-root>] [--godot <Godot console exe>]

Outputs (report + temporary run project) stay under --out, never in the game dir.
"""

import argparse
import os
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

DEFAULT_GODOT = r"E:\SOFT\godot\Godot_v4.5.1-stable_mono_win64\Godot_v4.5.1-stable_mono_win64_console.exe"

FIELD_RE = re.compile(
    r"(?:internal|private|public|protected)?\s*(?:static\s+)?(?:readonly\s+)?(?:const\s+)?string\s+"
    r"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.+?);",
    re.MULTILINE,
)
INTERP_RE = re.compile(r"\{([A-Za-z_][A-Za-z0-9_.]*)\}")


def read_fields(path: Path) -> dict[str, str]:
    text = path.read_text(encoding="utf-8-sig")
    fields: dict[str, str] = {}
    for match in FIELD_RE.finditer(text):
        fields[match.group(1)] = match.group(2).strip()
    return fields


def resolve_expression(expr: str, symbols: dict[str, str], depth: int = 0) -> str | None:
    if depth > 8:
        return None
    expr = expr.strip()
    if expr.startswith('$"') and expr.endswith('"'):
        body = expr[2:-1]

        def replace(match: re.Match[str]) -> str:
            name = match.group(1).split(".")[-1]
            value = resolve_symbol(name, symbols, depth + 1)
            return value if value is not None else match.group(0)

        body = INTERP_RE.sub(replace, body)
        return None if "{" in body else body
    if expr.startswith('"') and expr.endswith('"'):
        return expr[1:-1]
    if re.fullmatch(r"[A-Za-z_][A-Za-z0-9_.]*", expr):
        return resolve_symbol(expr.split(".")[-1], symbols, depth + 1)
    return None


def resolve_symbol(name: str, symbols: dict[str, str], depth: int) -> str | None:
    if name not in symbols:
        return None
    return resolve_expression(symbols[name], symbols, depth)


def required_paths(repo: Path) -> tuple[list[str], dict[str, list[str]]]:
    lin_dir = repo / "YukiModCode" / "Skins" / "Lin"
    lin_skin = lin_dir / "Characters" / "LinSkin.cs"
    lin_entry = lin_dir / "Entry.cs"
    chizuru_skin = repo / "YukiModCode" / "Skins" / "Chizuru" / "Character" / "ChizuruSkin.cs"
    for path in (lin_skin, lin_entry, chizuru_skin):
        if not path.is_file():
            raise FileNotFoundError(f"Required source file not found: {path}")

    sources = {
        "LinSkin.cs": lin_skin,
        "ChizuruSkin.cs": chizuru_skin,
    }
    per_source: dict[str, list[str]] = {}
    ordered: list[str] = []
    seen: set[str] = set()
    for label, path in sources.items():
        symbols: dict[str, str] = {}
        if label == "LinSkin.cs":
            symbols.update(read_fields(lin_entry))
        symbols.update(read_fields(path))
        paths: list[str] = []
        text = path.read_text(encoding="utf-8-sig")
        block = re.search(r"new YukiSkinDefinition\s*\{(.*?)\n\s*\}\);", text, re.S)
        if block is None:
            raise ValueError(f"YukiSkinDefinition initializer not found in {path}")
        for match in re.finditer(
            r"^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.+?),\s*$", block.group(1), re.M
        ):
            value = resolve_expression(match.group(2), symbols)
            if value and value.startswith("res://") and value not in paths:
                paths.append(value)
        per_source[label] = paths
        for value in paths:
            if value not in seen:
                seen.add(value)
                ordered.append(value)
    return ordered, per_source


def run_check(repo: Path, pck: Path, out_dir: Path, godot: Path) -> int:
    paths, per_source = required_paths(repo)
    out_dir.mkdir(parents=True, exist_ok=True)
    manifest = out_dir / "required_paths.txt"
    manifest.write_text("\n".join(paths) + "\n", encoding="utf-8")

    print(f"Required paths ({len(paths)} deduplicated):")
    for label, values in per_source.items():
        print(f"  {label}: {len(values)}")
    for value in paths:
        print(f"  {value}")

    run_project = out_dir / "run_project"
    if run_project.exists():
        shutil.rmtree(run_project)
    run_project.mkdir(parents=True)
    (run_project / "project.godot").write_text(
        'config_version=5\n\n[application]\nconfig/name="CznPckCheck"\n', encoding="utf-8"
    )
    script_src = repo / "tools" / "check_required_pck.gd"
    shutil.copy2(script_src, run_project / "check_required_pck.gd")

    cmd = [
        str(godot),
        "--headless",
        "--path",
        str(run_project),
        "--script",
        "res://check_required_pck.gd",
        "--",
        "--pck",
        str(pck.resolve()),
        "--manifest",
        str(manifest.resolve()),
        "--out",
        str(out_dir.resolve()),
    ]
    print("Launching Godot headless checker...")
    proc = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if proc.stdout:
        print(proc.stdout, end="" if proc.stdout.endswith("\n") else "\n")
    if proc.returncode not in (0, 1) and proc.stderr:
        print(proc.stderr, file=sys.stderr)
    (out_dir / "godot_checker.log").write_text(
        f"exit={proc.returncode}\n--- stdout ---\n{proc.stdout}\n--- stderr ---\n{proc.stderr}\n",
        encoding="utf-8",
    )
    return proc.returncode


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--pck", required=True, help="PCK file to mount and check")
    parser.add_argument("--out", required=True, help="Output directory (use tmp/)")
    parser.add_argument("--repo", default=str(Path(__file__).resolve().parents[1]))
    parser.add_argument("--godot", default=os.environ.get("GODOT_BIN", DEFAULT_GODOT))
    args = parser.parse_args()

    repo = Path(args.repo).resolve()
    pck = Path(args.pck).resolve()
    if not pck.is_file():
        print(f"ERROR: PCK not found: {pck}", file=sys.stderr)
        return 2
    godot = Path(args.godot)
    if not godot.is_file():
        print(f"ERROR: Godot executable not found: {godot}", file=sys.stderr)
        return 2
    return run_check(repo, pck, Path(args.out).resolve(), godot)


if __name__ == "__main__":
    sys.exit(main())
