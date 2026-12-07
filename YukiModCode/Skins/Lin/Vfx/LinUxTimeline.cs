using System.Text.Json;
using Godot;
using Beat = lin.Vfx.LinUgAttack.LinTimelineEvent;
using Curve = lin.Vfx.LinUgAttack.BezierCurve;

namespace lin.Vfx;

internal sealed class LinUxTimeline
{
    private const string Path = $"{Entry.ResPath}/data/1018_ux_attack_timeline.json";
    private const string SheetRoot = $"{Entry.ResPath}/images/czn_1018/ux";
    internal const string EffectRoot = $"{Entry.ResPath}/scenes/vfx/czn_1018/ux_attack";
    internal static readonly Lazy<LinUxTimeline> Source = new(Load);
    internal readonly Beat[] Beats;
    internal readonly Beat[] Damage;
    internal readonly FinaleReturn Finale;
    internal readonly double DurationMs;
    internal readonly IReadOnlyDictionary<string, SpineTrack> Tracks;
    internal readonly int[] FrameEnds;
    internal readonly string[] Sheets;
    internal readonly Vector2I FrameSize;
    internal readonly int Columns;
    internal readonly int Rows;

    private LinUxTimeline(JsonElement data)
    {
        Beats = data.GetProperty("events").EnumerateArray().Select(Beat.FromJson).ToArray();
        Damage = Beats.Where(e => e.Type == "DAMAGE").ToArray();
        Finale = FindFinaleReturn();
        DurationMs = data.GetProperty("duration_ms").GetDouble();
        Tracks = data.GetProperty("spine_tracks").EnumerateObject()
            .ToDictionary(p => p.Name, p => new SpineTrack(p.Value));
        var cutin = data.GetProperty("cutin");
        FrameSize = new(cutin.GetProperty("width").GetInt32(), cutin.GetProperty("height").GetInt32());
        Columns = cutin.GetProperty("columns").GetInt32();
        Rows = cutin.GetProperty("rows").GetInt32();
        Sheets = cutin.GetProperty("sheets").EnumerateArray().Select(p => $"{SheetRoot}/{p.GetString()}").ToArray();
        int elapsed = 0;
        FrameEnds = cutin.GetProperty("frame_ms").EnumerateArray().Select(p => elapsed += p.GetInt32()).ToArray();
        if (Damage.Length == 0 || Damage.Any(e => e.Number("value") != 1) || elapsed == 0)
            throw new InvalidDataException("Unexpected UX damage weights or missing cut-in frames");
    }

    private FinaleReturn FindFinaleReturn()
    {
        var flash = Beats.Single(beat => beat.Type == "EFFECT" &&
            beat.String("file_name") == "rynn_1018_ux_attack5_screen");
        var reveal = Beats.Single(beat => beat.FromGuid == flash.Guid && beat.Type == "COLOR_BLEND" &&
            beat.String("for_target_type") == "TARGET" && beat.Opacity() == 1);
        var targetHome = Beats.Single(beat => beat.FromGuid == reveal.Guid && beat.Type == "MOVE" &&
            beat.String("dest_type") == "NONE");
        var roster = Beats.Single(beat => beat.FromGuid == targetHome.Guid && beat.Type == "COLOR_BLEND");
        var background = Beats.Single(beat => beat.FromGuid == roster.Guid && beat.Type == "BG_BLEND");
        var everyoneHome = Beats.Single(beat => beat.FromGuid == flash.Guid && beat.Type == "MOVE" &&
            beat.String("dest_type") == "NONE");
        double release = Math.Max(background.StartMs + background.Number("interval"),
            Math.Max(targetHome.EndMs, everyoneHome.EndMs));
        return new FinaleReturn(flash, reveal, background, release);
    }

    internal sealed record FinaleReturn(Beat Flash, Beat Reveal, Beat Background, double ReleaseMs);

    private static LinUxTimeline Load()
    {
        using var file = Godot.FileAccess.Open(Path, Godot.FileAccess.ModeFlags.Read)
            ?? throw new InvalidDataException($"Missing {Path}");
        using var json = JsonDocument.Parse(file.GetAsText());
        return new(json.RootElement);
    }

    internal static float Progress(Beat beat, double ms)
    {
        if (ms >= beat.EndMs) return 1;
        if (ms <= beat.StartMs) return 0;
        return beat.Curve().Evaluate((float)((ms - beat.StartMs) / (beat.EndMs - beat.StartMs)));
    }

    internal static Vector2 Flip(float x, float y) => new(x, -y);

    internal sealed class SpineTrack
    {
        internal readonly double DurationMs;
        private readonly Bone[] _bones;

        internal SpineTrack(JsonElement data)
        {
            var animation = data.GetProperty("animation");
            var keys = animation.GetProperty("bones");
            DurationMs = animation.GetProperty("duration").GetDouble() * 1000;
            _bones = data.GetProperty("bones").EnumerateArray().Select(bone =>
            {
                string name = bone.GetProperty("name").GetString()!;
                keys.TryGetProperty(name, out var anim);
                return new Bone(name, bone.TryGetProperty("parent", out var parent) ? parent.GetString() : null,
                    Flip(Number(bone, "x"), Number(bone, "y")),
                    new(Number(bone, "scaleX", 1), Number(bone, "scaleY", 1)), -Number(bone, "rotation"),
                    Read(anim, "translate", 0, flipY: true), Read(anim, "scale", 1), Read(anim, "rotate", 0));
            }).ToArray();
        }

        internal Transform2D Sample(string boneName, double ms)
        {
            var bone = Array.Find(_bones, b => b.Name == boneName);
            if (bone == null)
                return Transform2D.Identity;
            var transform = new Transform2D(
                Mathf.DegToRad(bone.Rotation - Sample(bone.Rotate, ms, Vector2.Zero).X),
                bone.Scale * Sample(bone.Scaling, ms, Vector2.One), 0,
                bone.Offset + Sample(bone.Translation, ms, Vector2.Zero));
            return bone.Parent == null ? transform : Sample(bone.Parent, ms) * transform;
        }

        private static TrackKey[] Read(JsonElement bone, string track, float fallback, bool flipY = false)
        {
            if (bone.ValueKind != JsonValueKind.Object || !bone.TryGetProperty(track, out var keys))
                return [];
            return keys.EnumerateArray().Select(key =>
            {
                key.TryGetProperty("curve", out var curve);
                bool stepped = curve.ValueKind == JsonValueKind.String && curve.GetString() == "stepped";
                var bezier = curve.ValueKind == JsonValueKind.Number
                    ? new Curve(curve.GetSingle(), Number(key, "c2"), Number(key, "c3", 1), Number(key, "c4", 1))
                    : Curve.Linear;
                return new TrackKey(Number(key, "time") * 1000,
                    new(Number(key, track == "rotate" ? "angle" : "x", fallback),
                        Number(key, "y", fallback) * (flipY ? -1 : 1)), stepped, bezier);
            }).ToArray();
        }

        private static Vector2 Sample(TrackKey[] keys, double ms, Vector2 fallback)
        {
            if (keys.Length == 0 || ms < keys[0].Ms)
                return fallback;
            for (int i = 1; i < keys.Length; i++)
            {
                if (ms >= keys[i].Ms) continue;
                var first = keys[i - 1];
                if (first.Stepped) return first.Value;
                return first.Value.Lerp(keys[i].Value,
                    first.Curve.Evaluate((float)((ms - first.Ms) / (keys[i].Ms - first.Ms))));
            }
            return keys[^1].Value;
        }

        private static float Number(JsonElement item, string name, float fallback = 0) =>
            item.TryGetProperty(name, out var value) ? value.GetSingle() : fallback;

        private sealed record Bone(string Name, string? Parent, Vector2 Offset, Vector2 Scale, float Rotation,
            TrackKey[] Translation, TrackKey[] Scaling, TrackKey[] Rotate);
        private readonly record struct TrackKey(double Ms, Vector2 Value, bool Stepped, Curve Curve);
    }
}
