using cznlib.CombatMotion;
using cznlib.Presentation;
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
    private readonly CznAttackSession _chain = new();
    private readonly CznCombatMotion _motion = new();

    internal async Task<bool> Move(NCombatRoom room, NCreature actor, object owner, Func<bool> isCurrent,
        Vector2 destination, double duration, bool returning = false, bool mirrorX = false)
    {
        bool ValidActor() => ReferenceEquals(NCombatRoom.Instance, room) && GodotObject.IsInstanceValid(room) &&
            room.IsInsideTree() && !room.IsQueuedForDeletion() && GodotObject.IsInstanceValid(actor) &&
            actor.IsInsideTree() && !actor.IsQueuedForDeletion() && actor.Entity.IsAlive &&
            ReferenceEquals(actor.Visuals, visuals) && isCurrent();
        if (!ValidActor())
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
        int generation = _chain.Begin();
        _owner = owner;
        try
        {
            LinSingleAttack.SpawnStepEffect(room, returning ? CznCue.DashTargetMove : CznCue.DashPlayerMove,
                visuals.GlobalPosition, mirrorX);
            bool Current() => _chain.IsCurrent(generation) && ReferenceEquals(_owner, owner) && ValidActor();
            var arrived = await _motion.BlinkAsync(visuals, visuals.GetCurrentBody(), destination,
                duration, FadeSeconds, Current,
                () => LinSingleAttack.SpawnStepEffect(room, returning ? CznCue.DashPlayerArrive : CznCue.DashTargetArrive,
                    visuals.GlobalPosition, mirrorX), localDestination: returning);
            if (!arrived)
                return false;
            LinTrace.Info("motion.end",
                $"actor={actor.Entity.Name} returning={returning} x={destination.X:F1} y={destination.Y:F1}");
            return true;
        }
        finally
        {
            if (ReferenceEquals(_owner, owner) && _chain.TryFinish(generation))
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
        _chain.Cancel();
        _motion.Cancel();
        _owner = null;
    }
}
