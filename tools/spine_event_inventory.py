"""Read-only Spine binary (.skel) animation/event inventory.

Usage:
  python tools/spine_event_inventory.py --skel <file.skel> [--out report.json]
      [--references <config.cs|config.json|text> ...] [--reference <event-name> ...]

Never writes to the skeleton or any referenced file. The parser follows the
Spine 4.2 binary layout (SkeletonBinary.cs in cznlib) and reports version,
animation names/durations, event definitions and animation events, plus
unmatched referenced event names.
"""

import argparse
import hashlib
import json
import re
import struct
import sys
from pathlib import Path


class SpineReader:
    def __init__(self, data: bytes):
        self.data = data
        self.pos = 0
        self.strings: list[str] = []

    def ubyte(self) -> int:
        if self.pos >= len(self.data):
            raise EOFError(f"unexpected end at {self.pos}")
        value = self.data[self.pos]
        self.pos += 1
        return value

    def boolean(self) -> bool:
        return self.ubyte() != 0

    def read(self, count: int) -> bytes:
        if self.pos + count > len(self.data):
            raise EOFError(f"unexpected end at {self.pos} reading {count}")
        chunk = self.data[self.pos:self.pos + count]
        self.pos += count
        return chunk

    def float(self) -> float:
        return struct.unpack(">f", self.read(4))[0]

    def int32(self) -> int:
        return struct.unpack(">i", self.read(4))[0]

    def long(self) -> int:
        return struct.unpack(">q", self.read(8))[0]

    def varint(self, optimize_positive: bool = True) -> int:
        b = self.ubyte()
        result = b & 0x7F
        if b & 0x80:
            b = self.ubyte()
            result |= (b & 0x7F) << 7
            if b & 0x80:
                b = self.ubyte()
                result |= (b & 0x7F) << 14
                if b & 0x80:
                    b = self.ubyte()
                    result |= (b & 0x7F) << 21
                    if b & 0x80:
                        result |= (self.ubyte() & 0x7F) << 28
        if optimize_positive:
            return result
        return (result >> 1) ^ -(result & 1)

    def string(self) -> str | None:
        byte_count = self.varint(True)
        if byte_count == 0:
            return None
        if byte_count == 1:
            return ""
        raw = self.read(byte_count - 1)
        return raw.decode("utf-8", errors="replace")

    def string_ref(self) -> str | None:
        index = self.varint(True)
        if index == 0:
            return None
        if index - 1 >= len(self.strings):
            raise ValueError(f"string ref {index} out of range at {self.pos}")
        return self.strings[index - 1]


def read_sequence(r: SpineReader) -> None:
    for _ in range(4):
        r.varint(True)


def read_vertices(r: SpineReader, weighted: bool):
    vertex_count = r.varint(True)
    length = vertex_count << 1
    if not weighted:
        for _ in range(length):
            r.float()
        return length, length
    float_count = 0
    for _ in range(vertex_count):
        bone_count = r.varint(True)
        for _ in range(bone_count):
            r.varint(True)
            r.float()
            r.float()
            r.float()
            float_count += 3
    return length, float_count


def read_attachment(r: SpineReader, attachment_name: str | None, nonessential: bool):
    flags = r.ubyte()
    name = r.string_ref() if flags & 8 else attachment_name
    kind = flags & 0x7
    info = {"type": kind, "weighted": False, "vertices_length": 0}
    if kind == 0:  # region
        if flags & 16:
            r.string_ref()
        if flags & 32:
            r.int32()
        if flags & 64:
            read_sequence(r)
        if flags & 128:
            r.float()
        for _ in range(6):
            r.float()
    elif kind == 1:  # bounding box
        info["weighted"] = bool(flags & 16)
        coord_len, float_len = read_vertices(r, info["weighted"])
        info["vertices_length"] = float_len
        if nonessential:
            r.int32()
    elif kind == 2:  # mesh
        if flags & 16:
            r.string_ref()
        if flags & 32:
            r.int32()
        if flags & 64:
            read_sequence(r)
        hull_length = r.varint(True)
        info["weighted"] = bool(flags & 128)
        coord_len, float_len = read_vertices(r, info["weighted"])
        info["vertices_length"] = float_len
        for _ in range(coord_len):
            r.float()
        for _ in range((coord_len - hull_length - 2) * 3):
            r.varint(True)
        if nonessential:
            for _ in range(r.varint(True)):
                r.varint(True)
            r.float()
            r.float()
        info["type"] = kind
    elif kind == 3:  # linked mesh
        if flags & 16:
            r.string_ref()
        if flags & 32:
            r.int32()
        if flags & 64:
            read_sequence(r)
        r.varint(True)
        r.string_ref()
        if nonessential:
            r.float()
            r.float()
    elif kind == 4:  # path
        info["weighted"] = bool(flags & 64)
        coord_len, float_len = read_vertices(r, info["weighted"])
        info["vertices_length"] = float_len
        for _ in range(coord_len // 6):
            r.float()
        if nonessential:
            r.int32()
    elif kind == 5:  # point
        r.float()
        r.float()
        r.float()
        if nonessential:
            r.int32()
    elif kind == 6:  # clipping
        r.varint(True)
        info["weighted"] = bool(flags & 16)
        coord_len, float_len = read_vertices(r, info["weighted"])
        info["vertices_length"] = float_len
        if nonessential:
            r.int32()
    return name, info


def read_skin(r: SpineReader, default_skin: bool, nonessential: bool):
    skin = {"attachments": {}, "slot_count": 0}
    if default_skin:
        slot_count = r.varint(True)
        if slot_count == 0:
            return skin
    else:
        r.string()
        if nonessential:
            r.int32()
        for _ in range(r.varint(True)):
            r.varint(True)
        for _ in range(r.varint(True)):
            r.varint(True)
        for _ in range(r.varint(True)):
            r.varint(True)
        for _ in range(r.varint(True)):
            r.varint(True)
        slot_count = r.varint(True)
    skin["slot_count"] = slot_count
    for _ in range(slot_count):
        slot_index = r.varint(True)
        for _ in range(r.varint(True)):
            attachment_name = r.string_ref()
            name, info = read_attachment(r, attachment_name, nonessential)
            if name is not None:
                skin["attachments"][(slot_index, name)] = info
    return skin


def read_curve_and_bezier(r: SpineReader, channels: int) -> None:
    curve = r.ubyte()
    if curve == 1:  # stepped
        return
    if curve == 2:  # bezier
        for _ in range(channels * 4):
            r.float()


def read_timeline1(r: SpineReader, frame_count: int, state: dict) -> None:
    time = r.float()
    r.float()
    state["duration"] = max(state["duration"], time)
    for frame in range(frame_count):
        if frame == frame_count - 1:
            break
        time = r.float()
        r.float()
        state["duration"] = max(state["duration"], time)
        read_curve_and_bezier(r, 1)


def read_timeline2(r: SpineReader, frame_count: int, state: dict) -> None:
    time = r.float()
    r.float()
    r.float()
    state["duration"] = max(state["duration"], time)
    for frame in range(frame_count):
        if frame == frame_count - 1:
            break
        time = r.float()
        r.float()
        r.float()
        state["duration"] = max(state["duration"], time)
        read_curve_and_bezier(r, 2)


def read_animation(r: SpineReader, name: str, event_defs: list[dict], skins: list[dict]) -> dict:
    state = {"duration": 0.0, "events": []}
    _timeline_count = r.varint(True)

    # Slot timelines.
    for _ in range(r.varint(True)):
        r.varint(True)  # slot index
        for _ in range(r.varint(True)):
            timeline_type = r.ubyte()
            frame_count = r.varint(True)
            frame_last = frame_count - 1
            if timeline_type == 0:  # attachment
                for _ in range(frame_count):
                    t = r.float()
                    r.string_ref()
                    state["duration"] = max(state["duration"], t)
            elif timeline_type == 1:  # RGBA
                r.varint(True)
                time = r.float()
                for _ in range(4):
                    r.ubyte()
                state["duration"] = max(state["duration"], time)
                for frame in range(frame_count):
                    if frame == frame_last:
                        break
                    time = r.float()
                    for _ in range(4):
                        r.ubyte()
                    state["duration"] = max(state["duration"], time)
                    read_curve_and_bezier(r, 4)
            elif timeline_type == 2:  # RGB
                r.varint(True)
                time = r.float()
                for _ in range(3):
                    r.ubyte()
                state["duration"] = max(state["duration"], time)
                for frame in range(frame_count):
                    if frame == frame_last:
                        break
                    time = r.float()
                    for _ in range(3):
                        r.ubyte()
                    state["duration"] = max(state["duration"], time)
                    read_curve_and_bezier(r, 3)
            elif timeline_type == 3:  # RGBA2
                r.varint(True)
                time = r.float()
                for _ in range(8):
                    r.ubyte()
                state["duration"] = max(state["duration"], time)
                for frame in range(frame_count):
                    if frame == frame_last:
                        break
                    time = r.float()
                    for _ in range(8):
                        r.ubyte()
                    state["duration"] = max(state["duration"], time)
                    read_curve_and_bezier(r, 7)
            elif timeline_type == 4:  # RGB2
                r.varint(True)
                time = r.float()
                for _ in range(6):
                    r.ubyte()
                state["duration"] = max(state["duration"], time)
                for frame in range(frame_count):
                    if frame == frame_last:
                        break
                    time = r.float()
                    for _ in range(6):
                        r.ubyte()
                    state["duration"] = max(state["duration"], time)
                    read_curve_and_bezier(r, 6)
            elif timeline_type == 5:  # alpha
                r.varint(True)
                time = r.float()
                r.ubyte()
                state["duration"] = max(state["duration"], time)
                for frame in range(frame_count):
                    if frame == frame_last:
                        break
                    time = r.float()
                    r.ubyte()
                    state["duration"] = max(state["duration"], time)
                    read_curve_and_bezier(r, 1)
            else:
                raise ValueError(f"unknown slot timeline type {timeline_type} at {r.pos}")

    # Bone timelines.
    for _ in range(r.varint(True)):
        r.varint(True)  # bone index
        for _ in range(r.varint(True)):
            timeline_type = r.ubyte()
            frame_count = r.varint(True)
            if timeline_type == 10:  # inherit
                for _ in range(frame_count):
                    t = r.float()
                    r.ubyte()
                    state["duration"] = max(state["duration"], t)
                continue
            r.varint(True)  # bezier count
            if timeline_type in (0, 2, 3, 5, 6, 8, 9):
                read_timeline1(r, frame_count, state)
            elif timeline_type in (1, 4, 7):
                read_timeline2(r, frame_count, state)
            else:
                raise ValueError(f"unknown bone timeline type {timeline_type} at {r.pos}")

    # IK constraint timelines.
    for _ in range(r.varint(True)):
        r.varint(True)
        frame_count = r.varint(True)
        frame_last = frame_count - 1
        r.varint(True)
        flags = r.ubyte()
        time = r.float()
        if flags & 1:
            if flags & 2:
                r.float()
        if flags & 4:
            r.float()
        state["duration"] = max(state["duration"], time)
        for frame in range(frame_count):
            if frame == frame_last:
                break
            flags = r.ubyte()
            time2 = r.float()
            if flags & 1:
                if flags & 2:
                    r.float()
            if flags & 4:
                r.float()
            state["duration"] = max(state["duration"], time2)
            if flags & 64:
                pass
            elif flags & 128:
                read_curve_and_bezier(r, 2)

    # Transform constraint timelines.
    for _ in range(r.varint(True)):
        r.varint(True)
        frame_count = r.varint(True)
        frame_last = frame_count - 1
        r.varint(True)
        time = r.float()
        for _ in range(6):
            r.float()
        state["duration"] = max(state["duration"], time)
        for frame in range(frame_count):
            if frame == frame_last:
                break
            time2 = r.float()
            for _ in range(6):
                r.float()
            state["duration"] = max(state["duration"], time2)
            read_curve_and_bezier(r, 6)

    # Path constraint timelines.
    for _ in range(r.varint(True)):
        r.varint(True)
        for _ in range(r.varint(True)):
            timeline_type = r.ubyte()
            frame_count = r.varint(True)
            r.varint(True)
            if timeline_type in (0, 1):
                read_timeline1(r, frame_count, state)
            elif timeline_type == 2:
                time = r.float()
                for _ in range(3):
                    r.float()
                state["duration"] = max(state["duration"], time)
                for frame in range(frame_count):
                    if frame == frame_count - 1:
                        break
                    time = r.float()
                    for _ in range(3):
                        r.float()
                    state["duration"] = max(state["duration"], time)
                    read_curve_and_bezier(r, 3)
            else:
                raise ValueError(f"unknown path timeline type {timeline_type} at {r.pos}")

    # Physics constraint timelines.
    for _ in range(r.varint(True)):
        r.varint(True)
        for _ in range(r.varint(True)):
            timeline_type = r.ubyte()
            frame_count = r.varint(True)
            if timeline_type == 8:
                for _ in range(frame_count):
                    t = r.float()
                    state["duration"] = max(state["duration"], t)
                continue
            r.varint(True)
            read_timeline1(r, frame_count, state)

    # Attachment timelines.
    for _ in range(r.varint(True)):
        skin_index = r.varint(True)
        skin = skins[skin_index]
        for _ in range(r.varint(True)):
            slot_index = r.varint(True)
            for _ in range(r.varint(True)):
                attachment_name = r.string_ref()
                attachment = skin["attachments"].get((slot_index, attachment_name or ""))
                if attachment is None:
                    raise ValueError(
                        f"attachment timeline references missing attachment {attachment_name!r} at {r.pos}"
                    )
                timeline_type = r.ubyte()
                frame_count = r.varint(True)
                frame_last = frame_count - 1
                if timeline_type == 0:  # deform
                    r.varint(True)
                    weighted = attachment["weighted"]
                    if weighted:
                        deform_length = (attachment["vertices_length"] // 3) << 1
                    else:
                        deform_length = attachment["vertices_length"]
                    time = r.float()
                    state["duration"] = max(state["duration"], time)
                    for frame in range(frame_count):
                        end = r.varint(True)
                        if end != 0:
                            r.varint(True)
                            for _ in range(end):
                                r.float()
                        if frame == frame_last:
                            break
                        time2 = r.float()
                        state["duration"] = max(state["duration"], time2)
                        read_curve_and_bezier(r, 1)
                elif timeline_type == 1:  # sequence
                    for _ in range(frame_count):
                        t = r.float()
                        r.int32()
                        r.float()
                        state["duration"] = max(state["duration"], t)
                else:
                    raise ValueError(f"unknown attachment timeline type {timeline_type} at {r.pos}")

    # Draw order timeline.
    draw_order_count = r.varint(True)
    for _ in range(draw_order_count):
        t = r.float()
        state["duration"] = max(state["duration"], t)
        offset_count = r.varint(True)
        for _ in range(offset_count):
            r.varint(True)
            r.varint(True)

    # Event timeline.
    event_count = r.varint(True)
    for _ in range(event_count):
        t = r.float()
        event_index = r.varint(True)
        r.varint(False)
        r.float()
        r.string()
        event_def = event_defs[event_index]
        if event_def.get("audio_path") is not None:
            r.float()
            r.float()
        state["duration"] = max(state["duration"], t)
        state["events"].append({
            "name": event_def["name"],
            "time": round(t, 6),
        })

    return {
        "name": name,
        "duration": round(state["duration"], 6),
        "events": state["events"],
    }


def parse_skeleton(path: Path) -> dict:
    reader = SpineReader(path.read_bytes())
    _hash = reader.long()
    version = reader.string() or ""
    if len(version) > 13:
        raise ValueError(f"unexpected Spine version string: {version!r}")
    reader.float()  # x
    reader.float()  # y
    reader.float()  # width
    reader.float()  # height
    reader.float()  # reference scale
    nonessential = reader.boolean()
    if nonessential:
        reader.float()  # fps
        reader.string()  # images path
        reader.string()  # audio path

    reader.strings = [reader.string() or "" for _ in range(reader.varint(True))]

    # Bones.
    bone_count = reader.varint(True)
    for i in range(bone_count):
        reader.string()
        if i > 0:
            reader.varint(True)
        for _ in range(8):
            reader.float()
        reader.varint(True)
        reader.boolean()
        if nonessential:
            reader.int32()
            reader.string()
            reader.boolean()

    # Slots.
    slot_count = reader.varint(True)
    for _ in range(slot_count):
        reader.string()
        reader.varint(True)
        reader.int32()
        reader.int32()
        reader.string_ref()
        reader.varint(True)
        if nonessential:
            reader.boolean()

    # IK constraints.
    for _ in range(reader.varint(True)):
        reader.string()
        reader.varint(True)
        for _ in range(reader.varint(True)):
            reader.varint(True)
        reader.varint(True)
        flags = reader.ubyte()
        if flags & 32:
            if flags & 64:
                reader.float()
        if flags & 128:
            reader.float()

    # Transform constraints.
    for _ in range(reader.varint(True)):
        reader.string()
        reader.varint(True)
        for _ in range(reader.varint(True)):
            reader.varint(True)
        reader.varint(True)
        flags = reader.ubyte()
        if flags & 8:
            reader.float()
        if flags & 16:
            reader.float()
        if flags & 32:
            reader.float()
        if flags & 64:
            reader.float()
        if flags & 128:
            reader.float()
        flags = reader.ubyte()
        if flags & 1:
            reader.float()
        if flags & 2:
            reader.float()
        if flags & 4:
            reader.float()
        if flags & 8:
            reader.float()
        if flags & 16:
            reader.float()
        if flags & 32:
            reader.float()
        if flags & 64:
            reader.float()

    # Path constraints.
    for _ in range(reader.varint(True)):
        reader.string()
        reader.varint(True)
        reader.boolean()
        for _ in range(reader.varint(True)):
            reader.varint(True)
        reader.varint(True)
        flags = reader.ubyte()
        if flags & 128:
            reader.float()
        reader.float()
        reader.float()
        reader.float()
        reader.float()
        reader.float()

    # Physics constraints.
    for _ in range(reader.varint(True)):
        reader.string()
        reader.varint(True)
        reader.varint(True)
        flags = reader.ubyte()
        if flags & 2:
            reader.float()
        if flags & 4:
            reader.float()
        if flags & 8:
            reader.float()
        if flags & 16:
            reader.float()
        if flags & 32:
            reader.float()
        if flags & 64:
            reader.float()
        reader.ubyte()  # step divisor
        reader.float()
        reader.float()
        reader.float()
        if flags & 128:
            reader.float()
        reader.float()
        reader.float()
        flags = reader.ubyte()
        if flags & 128:
            reader.float()

    # Skins.
    skins: list[dict] = []
    default_skin = read_skin(reader, True, nonessential)
    if default_skin["slot_count"] > 0:
        skins.append(default_skin)
    for _ in range(reader.varint(True)):
        skins.append(read_skin(reader, False, nonessential))

    # Events.
    event_defs: list[dict] = []
    for _ in range(reader.varint(True)):
        name = reader.string() or ""
        reader.varint(False)
        reader.float()
        reader.string()
        audio_path = reader.string()
        if audio_path is not None:
            reader.float()
            reader.float()
        event_defs.append({"name": name, "audio_path": audio_path})

    # Animations.
    animations: list[dict] = []
    for _ in range(reader.varint(True)):
        name = reader.string() or ""
        animations.append(read_animation(reader, name, event_defs, skins))

    if reader.pos != len(reader.data):
        raise ValueError(f"unexpected trailing data: parsed {reader.pos} of {len(reader.data)} bytes")

    return {
        "skel": str(path),
        "spine_version": version,
        "event_definitions": [e["name"] for e in event_defs],
        "animations": animations,
        "animation_count": len(animations),
        "event_definition_count": len(event_defs),
        "animation_event_count": sum(len(a["events"]) for a in animations),
    }


def extract_references(paths: list[str], explicit: list[str]) -> list[str]:
    found: list[str] = []
    for name in explicit:
        if name and name not in found:
            found.append(name)
    for raw_path in paths:
        path = Path(raw_path)
        text = path.read_text(encoding="utf-8-sig")
        if path.suffix.lower() == ".json":
            data = json.loads(text)
            collect_json_event_refs(data, found)
        else:
            # C# / config text: capture values assigned to *Event properties/keys.
            for match in re.finditer(r'([A-Za-z_][A-Za-z0-9_]*[Ee][Vv][Ee][Nn][Tt])\s*[:=]\s*"([^"]*)"', text):
                value = match.group(2)
                if value and value not in found:
                    found.append(value)
    return found


def collect_json_event_refs(node, found: list[str]) -> None:
    if isinstance(node, dict):
        for key, value in node.items():
            if isinstance(value, str) and "event" in key.lower() and value and value not in found:
                found.append(value)
            collect_json_event_refs(value, found)
    elif isinstance(node, list):
        for item in node:
            collect_json_event_refs(item, found)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--skel", required=True, help="Spine binary skeleton (.skel)")
    parser.add_argument("--out", help="Output JSON report path (write under tmp/)")
    parser.add_argument("--references", action="append", default=[], help="Config/code files to scan for event references")
    parser.add_argument("--reference", action="append", default=[], help="Explicit event name to check")
    args = parser.parse_args()

    skel = Path(args.skel).resolve()
    if not skel.is_file():
        print(f"ERROR: skeleton not found: {skel}", file=sys.stderr)
        return 2

    before_hash = hashlib.sha256(skel.read_bytes()).hexdigest()
    before_mtime = skel.stat().st_mtime_ns
    report = parse_skeleton(skel)

    referenced = extract_references(args.references, args.reference)
    available = set(report["event_definitions"])
    for animation in report["animations"]:
        for event in animation["events"]:
            available.add(event["name"])
    matched = [name for name in referenced if name in available]
    unmatched = [name for name in referenced if name not in available]
    report["references"] = {
        "referenced": referenced,
        "matched": matched,
        "unmatched": unmatched,
        "sources": args.references,
    }
    report["read_only"] = {
        "sha256_before": before_hash,
        "sha256_after": hashlib.sha256(skel.read_bytes()).hexdigest(),
        "mtime_ns_before": before_mtime,
        "mtime_ns_after": skel.stat().st_mtime_ns,
    }

    print(f"SPINE_VERSION {report['spine_version']}")
    print(f"ANIMATIONS {report['animation_count']} EVENT_DEFINITIONS {report['event_definition_count']} ANIMATION_EVENTS {report['animation_event_count']}")
    for animation in report["animations"]:
        events = ", ".join(f"{e['name']}@{e['time']:.3f}s" for e in animation["events"]) or "-"
        print(f"ANIM {animation['name']} duration={animation['duration']:.3f}s events=[{events}]")
    if referenced:
        print("REFERENCED " + ",".join(referenced))
        print("MATCHED " + (",".join(matched) if matched else "-"))
        print("UNMATCHED " + (",".join(unmatched) if unmatched else "-"))
    print(f"SKEL_UNCHANGED {report['read_only']['sha256_before'] == report['read_only']['sha256_after'] and report['read_only']['mtime_ns_before'] == report['read_only']['mtime_ns_after']}")

    if args.out:
        out_path = Path(args.out).resolve()
        out_path.parent.mkdir(parents=True, exist_ok=True)
        out_path.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(f"REPORT {out_path}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
