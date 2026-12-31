using cznlib.CombatMotion;
using Godot;
using lin.Characters;
using lin.Diagnostics;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace lin.Vfx;

internal sealed class LinCloseCombatMotion(LinCreatureVisuals visuals)
{
    private const double FadeSeconds = 0.08;
    private object? _owner;
    private int _generation;
    private readonly CznCombatMotion _motion = new();

    internal async Task<bool> Move(NCombatRoom room, NCreature actor, object owner, Func<bool> isCurrent,
        Vector2 destination, double duration, bool returning = false, bool mirrorX = false)
    {
        if (!GodotObject.IsInstanceValid(actor) || !actor.Entity.IsAlive ||
            !ReferenceEquals(actor.Visuals, visuals) || !isCurrent())
            return false;

        CancelCurrent();
        if (!returning) cznlib.Runtime.CznBenchmarkRuntime.MarkCombatAction();
        var position = returning ? visuals.Position : visuals.GlobalPosition;
        if (position.IsEqualApprox(destination))
            return true;

        LinPerformanceDiagnostics.MarkOperation(returning ? "motion.return" : "motion.dash");
        LinTrace.Info("motion.start",
            $"actor={actor.Entity.Name} returning={returning} from=({position.X:F1},{position.Y:F1}) " +
            $"to=({destination.X:F1},{destination.Y:F1}) duration_s={duration:F3}");
        int generation = ++_generation;
        _owner = owner;
        try
        {
            LinSingleAttack.SpawnStepEffect(room, returning ? "target_move" : "player_move",
                visuals.GlobalPosition, mirrorX);
            bool Current() => GodotObject.IsInstanceValid(actor) && actor.Entity.IsAlive &&
                ReferenceEquals(actor.Visuals, visuals) && ReferenceEquals(_owner, owner) && isCurrent();
            var arrived = await _motion.BlinkAsync(visuals, visuals.GetCurrentBody(), destination,
                duration, FadeSeconds, Current,
                () => LinSingleAttack.SpawnStepEffect(room, returning ? "player_arrive" : "target_arrive",
                    visuals.GlobalPosition, mirrorX), localDestination: returning);
            if (!arrived)
                return false;
            LinTrace.Info("motion.end",
                $"actor={actor.Entity.Name} returning={returning} x={destination.X:F1} y={destination.Y:F1}");
            return true;
        }
        finally
        {
            if (ReferenceEquals(_owner, owner) && _generation == generation)
                _owner = null;
        }
    }

    internal void Cancel(object owner)
    {
        if (ReferenceEquals(_owner, owner))
            CancelCurrent();
    }

    internal void CancelCurrent()
    {
        _motion.Cancel();
        _owner = null;
    }
}
