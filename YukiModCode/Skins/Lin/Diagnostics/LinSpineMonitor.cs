using Godot;
using lin.Characters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace lin.Diagnostics;

/// <summary>
/// Low-volume animation and position monitor for Lin's combat Spine node.
/// </summary>
internal static class LinSpineMonitor
{
    private const float PositionEpsilon = 0.5f;
    private const ulong PositionLogIntervalMs = 100;

    private sealed class Snapshot
    {
        public string? Animation;
        public Vector2 Position;
        public ulong LastPositionLogMs;
    }

    private static readonly Dictionary<NCreature, Snapshot> Snapshots = new();
    private static bool _processHooked;

    internal static void EnsureProcessHook()
    {
        if (_processHooked || Engine.GetMainLoop() is not SceneTree tree)
            return;

        _processHooked = true;
        tree.ProcessFrame += OnProcessFrame;
    }

    internal static void OnTriggerBefore(NCreature node, string trigger)
    {
        if (!LinTrace.IsSpineDiagnosticsEnabled || !IsLin(node))
            return;

        EnsureProcessHook();
        LinTrace.SpineInfo("spine.trigger.before", Describe(node, $"trigger={trigger}"));
    }

    internal static void OnTriggerAfter(NCreature node, string trigger)
    {
        if (!LinTrace.IsSpineDiagnosticsEnabled || !IsLin(node))
            return;

        EnsureProcessHook();
        var snapshot = Read(node);
        var now = Time.GetTicksMsec();
        Snapshots[node] = new Snapshot
        {
            Animation = snapshot.Animation,
            Position = snapshot.Position,
            LastPositionLogMs = now
        };
        LinTrace.SpineInfo("spine.trigger.after", Describe(node, $"trigger={trigger}"));
    }

    private static void OnProcessFrame()
    {
        if (!LinTrace.IsSpineDiagnosticsEnabled)
        {
            Snapshots.Clear();
            return;
        }

        var room = NCombatRoom.Instance;
        if (room == null)
        {
            Snapshots.Clear();
            return;
        }

        var now = Time.GetTicksMsec();
        var seen = new HashSet<NCreature>();
        foreach (var node in room.CreatureNodes)
        {
            if (!IsLin(node))
                continue;

            seen.Add(node);
            var current = Read(node);
            if (!Snapshots.TryGetValue(node, out var previous))
            {
                Snapshots[node] = new Snapshot
                {
                    Animation = current.Animation,
                    Position = current.Position,
                    LastPositionLogMs = now
                };
                LinTrace.SpineInfo("spine.snapshot",
                    Describe(node, "reason=first-observation"));
                continue;
            }

            bool animationChanged = !string.Equals(
                previous.Animation, current.Animation, StringComparison.Ordinal);
            bool positionChanged = previous.Position.DistanceTo(current.Position) >
                PositionEpsilon;

            if (animationChanged)
            {
                LinTrace.SpineInfo("spine.animation",
                    Describe(node,
                        $"previous={previous.Animation ?? "none"} " +
                        $"current={current.Animation ?? "none"}"));
            }

            if (positionChanged &&
                (animationChanged || now - previous.LastPositionLogMs >= PositionLogIntervalMs))
            {
                LinTrace.SpineInfo("spine.position",
                    Describe(node,
                        $"previous=({previous.Position.X:F1},{previous.Position.Y:F1})"));
                previous.LastPositionLogMs = now;
            }

            previous.Animation = current.Animation;
            previous.Position = current.Position;
        }

        foreach (var node in Snapshots.Keys.Where(node => !seen.Contains(node)).ToArray())
            Snapshots.Remove(node);
    }

    private static bool IsLin(NCreature? node) =>
        node != null && GodotObject.IsInstanceValid(node) &&
        node.Visuals is LinCreatureVisuals;

    private static (string? Animation, Vector2 Position) Read(NCreature node)
    {
        string? animation = null;
        try
        {
            animation = node.SpineAnimation.GetCurrentAnimationName();
        }
        catch
        {
            // The binding can be temporarily unavailable during scene teardown.
        }

        var visuals = node.Visuals as Node2D;
        return (animation, visuals?.GlobalPosition ?? Vector2.Zero);
    }

    private static string Describe(NCreature node, string details)
    {
        var current = Read(node);
        return $"entity={node.Entity.Name} animation={current.Animation ?? "none"} " +
            $"pos=({current.Position.X:F1},{current.Position.Y:F1}) {details}";
    }
}
