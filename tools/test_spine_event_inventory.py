"""Repeatable self-test for tools/spine_event_inventory.py.

Verifies chaos_yuki.skel reports Spine 4.2.29 with zero events, detects the
unmatched 'jump' config reference, and leaves the skeleton hash/mtime unchanged.
"""

import argparse
import hashlib
import json
import subprocess
import sys
from pathlib import Path


def fingerprint(path: Path):
    stat = path.stat()
    return hashlib.sha256(path.read_bytes()).hexdigest(), stat.st_mtime_ns


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--skel", default=None)
    parser.add_argument("--references", default=None)
    args = parser.parse_args()

    repo = Path(__file__).resolve().parents[1]
    skel = Path(args.skel).resolve() if args.skel else (
        repo / "YukiMod" / "ArtWorks" / "modspine" / "characters" / "chaos_yuki" / "chaos_yuki.skel"
    )
    refs = Path(args.references).resolve() if args.references else (
        repo / "YukiModCode" / "Mechanics" / "Animation" / "ChaosTeleportAttackProfiles.cs"
    )
    if not skel.is_file():
        print(f"FAIL: skeleton not found: {skel}")
        return 1
    if not refs.is_file():
        print(f"FAIL: reference config not found: {refs}")
        return 1

    hash_before, mtime_before = fingerprint(skel)
    out_dir = repo / "tmp" / "spine_selftest"
    out_dir.mkdir(parents=True, exist_ok=True)
    report_path = out_dir / "chaos_yuki_report.json"

    cmd = [
        sys.executable, str(repo / "tools" / "spine_event_inventory.py"),
        "--skel", str(skel),
        "--out", str(report_path),
        "--references", str(refs),
    ]
    proc = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    print(proc.stdout)
    if proc.returncode != 0:
        print("FAIL: tool returned non-zero")
        return 1

    report = json.loads(report_path.read_text(encoding="utf-8"))
    checks = [
        ("version", report["spine_version"] == "4.2.29"),
        ("zero event definitions", report["event_definition_count"] == 0 and report["event_definitions"] == []),
        ("zero animation events", report["animation_event_count"] == 0),
        ("no per-animation events", all(not a["events"] for a in report["animations"])),
        ("animations parsed", report["animation_count"] > 0 and any(a["name"] == "attack_ready" for a in report["animations"])),
        ("jump referenced", report["references"]["referenced"] == ["jump"]),
        ("jump unmatched", report["references"]["unmatched"] == ["jump"] and report["references"]["matched"] == []),
        ("stdout version", "SPINE_VERSION 4.2.29" in proc.stdout),
        ("stdout zero events", "ANIMATION_EVENTS 0" in proc.stdout),
        ("stdout unmatched", "UNMATCHED jump" in proc.stdout),
    ]
    failed = [name for name, ok in checks if not ok]
    if failed:
        print("FAIL: " + ", ".join(failed))
        return 1

    hash_after, mtime_after = fingerprint(skel)
    if hash_before != hash_after or mtime_before != mtime_after:
        print("FAIL: skeleton file hash or mtime changed")
        return 1

    print(f"SKEL {skel}")
    print(f"VERSION {report['spine_version']} ANIMATIONS {report['animation_count']} EVENTS {report['animation_event_count']}")
    print("UNMATCHED jump")
    print(f"UNCHANGED sha256={hash_after} mtime={mtime_after}")
    print("SPINE SELFTEST PASS")
    return 0


if __name__ == "__main__":
    sys.exit(main())
