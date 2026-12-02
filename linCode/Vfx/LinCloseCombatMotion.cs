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
    private Node2D? _body;
    private float _visibleAlpha;
    private Tween? _tween;

    internal async Task<bool> Move(NCombatRoom room, NCreature actor, object owner, Func<bool> isCurrent,
        Vector2 destination, double duration, bool returning = false, bool mirrorX = false)
    {
        if (!GodotObject.IsInstanceValid(actor) || !actor.Entity.IsAlive ||
            !ReferenceEquals(actor.Visuals, visuals) || !isCurrent())
            return false;

        CancelCurrent();
        var position = returning ? visuals.Position : visuals.GlobalPosition;
        if (position.IsEqualApprox(destination))
            return true;

        LinPerformanceDiagnostics.MarkOperation(returning ? "motion.return" : "motion.dash");
        LinTrace.Info("motion.start",
            $"actor={actor.Entity.Name} returning={returning} from=({position.X:F1},{position.Y:F1}) " +
            $"to=({destination.X:F1},{destination.Y:F1}) duration_s={duration:F3}");
        var body = visuals.GetCurrentBody();
        var tree = visuals.GetTree();
        var tween = visuals.CreateTween();
        var activeTween = tween;
        _owner = owner;
        _body = body;
        _visibleAlpha = body.Modulate.A;
        _tween = tween;

        try
        {
            LinSingleAttack.SpawnStepEffect(room, returning ? "target_move" : "player_move",
                visuals.GlobalPosition, mirrorX);
            // Fade at the departure point. Only the trail is visible between the two anchors.
            double fadeOut = Math.Min(FadeSeconds, duration * 0.5);
            tween.TweenProperty(body, "modulate:a", 0f, fadeOut);
            tween.TweenProperty(visuals, returning ? "position" : "global_position", destination, duration - fadeOut)
                .SetTrans(Tween.TransitionType.Quad)
                .SetEase(returning ? Tween.EaseType.InOut : Tween.EaseType.Out);
            while (ReferenceEquals(_tween, tween) && isCurrent() && tween.IsRunning())
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            if (!ReferenceEquals(_tween, tween) || !isCurrent())
                return false;

            if (returning)
                visuals.Position = destination;
            else
                visuals.GlobalPosition = destination;
            LinSingleAttack.SpawnStepEffect(room, returning ? "player_arrive" : "target_arrive",
                visuals.GlobalPosition, mirrorX);

            var reveal = visuals.CreateTween();
            reveal.TweenProperty(body, "modulate:a", _visibleAlpha, FadeSeconds);
            _tween = activeTween = reveal;
            while (ReferenceEquals(_tween, reveal) && isCurrent() && reveal.IsRunning())
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            if (!ReferenceEquals(_tween, reveal) || !isCurrent())
                return false;
            Clear();
            LinTrace.Info("motion.end",
                $"actor={actor.Entity.Name} returning={returning} x={destination.X:F1} y={destination.Y:F1}");
            return true;
        }
        finally
        {
            if (ReferenceEquals(_tween, activeTween))
                CancelActive();
        }
    }

    internal void Cancel(object owner)
    {
        if (ReferenceEquals(_owner, owner))
            CancelActive();
    }

    internal void CancelCurrent() => CancelActive();

    private void CancelActive()
    {
        if (_tween is { } tween && tween.IsValid())
            tween.Kill();
        if (_body is { } body && GodotObject.IsInstanceValid(body))
        {
            var color = body.Modulate;
            color.A = _visibleAlpha;
            body.Modulate = color;
        }
        Clear();
    }

    private void Clear()
    {
        _tween = null;
        _body = null;
        _owner = null;
    }
}
