using Godot;
using lin.Audio;
using lin.Characters;
using lin.Diagnostics;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace lin.Vfx;

internal sealed class LinU3Attack(
    AttackCommand command, NCombatRoom room, NCreature actor, LinCreatureVisuals visuals, Creature target,
    Func<bool> isCurrent)
{
    internal const string ReadyTrigger = "LinU3Ready";
    internal const string PlayTrigger = "LinU3Play";
    internal const string EndTrigger = "LinU3End";
    internal const string ReadyClip = "u3_attack_ready";
    internal const string PlayClip = "u3_attack_play";
    internal const string EndClip = "u3_attack_end";

    private const string Root = $"{Entry.ResPath}/scenes/vfx/czn_1018/u3_attack";
    private const float SecondBeat = 0.333f;
    private Task _roundEnd = Task.CompletedTask;
    private const float ReadyWindow = 0.6333f;
    private const float PlayWindow = 1.0663f;
    private static readonly Vector2 LandingOffset = new(-220f, 35f);
    private static string Scene(string part) => $"{Root}/rynn_1018_u3_attack_{part}.tscn";

    private readonly LinU3Trace? _trace = LinU3Trace.Enabled ? new LinU3Trace(((CardModel)command.ModelSource!).Id.Entry) : null;
    private Task _secondBeat = Task.CompletedTask;
    private Task _playStarted = Task.CompletedTask;
    private int _swingIndex;
    private NCreature? _loopTarget;
    private NCreature? _frozenTarget;
    internal Task Completion { get; private set; } = Task.CompletedTask;

    // 单体多段：原版 u3_attack_play 一刀含两段伤害（DAMAGE @0ms 与 @333ms，特效 f2 也在 333ms），
    // 所以每 2 个 STS2 段数对应一次播放；最后一次播放之后收势、再由 LinSingleAttack 回位。
    internal async Task OpenRound(bool first, bool lastRound, bool hasSecondHit, Func<Vector2, Task> move)
    {
        _trace?.Write("command.bind", $"role=loop round={_swingIndex + 1} target={target.CombatId}");
        if (first)
        {
            // 调度文件 1018.srcs 的 u3_attack 定义：ready = attack_ready，play_ready_flag = true，
            // play_ready = u3_attack_ready。原版先播 attack_ready(200ms) 再进 play_ready，
            // 所以冲刺前的原地停留 = 200 + 633 ≈ 833ms；漏掉这段会让角色提前冲出去。
            PlayAnimation(LinSingleAttack.ReadyTrigger, "attack_ready");
            await WaitForTrack("attack_ready");
            if (!isCurrent())
                return;

            PlayAnimation(ReadyTrigger, ReadyClip);
            LinAudio.Effect(actor, "se_1018_u3_attack_ready");
            LinAudio.Voice(actor, "skill_u3_01");
            // 官方转换器 srmd2timeline.py 的口径：attack_ready 200.0ms + u3_attack_ready 633.3ms
            // （ready_f 0→633.3 / ready_b 0→500 / ANI 0→466.7，命令时长取 wue 节点最晚结束）。
            // 这里用不缩放的实时时钟，否则 STS2 的快进档会把这段原地停留压掉，冲刺就会提前。
            var readyWindow = WaitRealtime(ReadyWindow);
            Spawn("ready_f", visuals, visuals.GlobalPosition, 0.7f, "self", zIndex: 3);
            Spawn("ready_b", visuals, visuals.GlobalPosition, 0.57f, "self", zIndex: -3);
            await Task.WhenAll(readyWindow, WaitForTrack(ReadyClip));
            if (!isCurrent() || !target.IsAlive || room.GetCreatureNode(target) is not { } readyTarget)
                return;

            var landing = readyTarget.Visuals.GlobalPosition + LandingOffset;
            _trace?.Write("move.start", FormattableString.Invariant(
                $"from_x={visuals.GlobalPosition.X:F1} to_x={landing.X:F1} to_y={landing.Y:F1}"));
            await move(landing);
            if (!isCurrent() || !GodotObject.IsInstanceValid(readyTarget))
                return;
            _trace?.Write("move.arrive", FormattableString.Invariant(
                $"x={visuals.GlobalPosition.X:F1} y={visuals.GlobalPosition.Y:F1}"));
            _loopTarget = readyTarget;
        }
        else
        {
            // 上一轮的整条 clip 播完再开下一轮，避免第二轮把第一轮中途顶掉。
            await _roundEnd;
        }

        if (!isCurrent() || _loopTarget == null || !GodotObject.IsInstanceValid(_loopTarget))
            return;

        StartSwing(_loopTarget, hasSecondHit);
        _roundEnd = Completion;
        if (lastRound)
        {
            // 最后一轮的整条 clip 任务只给回位用，不参与段间节奏。
            RecoveryTask = Task.WhenAll(_roundEnd, RunVisual(FinishLoop));
        }
        // 等新一轮 clip 确认起播，避免复用同名轨时把上一轮的 track_s 当作本轮时间。
        await _playStarted;
    }

    // 回位等它：整条 clip 播完 + 收势播完。
    internal Task RecoveryTask { get; private set; } = Task.CompletedTask;

    // 伤害与 play_target_f2 共用同一任务，避免两个独立轮询产生帧级漂移。
    internal async Task WaitSecondBeat() => await _secondBeat;

    private async Task FinishLoop()
    {
        // 触发到切轨有一帧延迟，先等 play 轨真正建立，否则 WaitForTrack 会因名字不符立刻返回。
        await WaitForClipStart(PlayClip);
        await WaitForTrack(PlayClip);
        if (!isCurrent())
            return;
        Recover();
    }

    private async Task WaitForClipStart(string animation, float? previousTrackTime = null)
    {
        var tree = visuals.GetTree();
        double elapsed = 0;
        while (isCurrent() && elapsed < 1)
        {
            using (var track = actor.SpineAnimation.GetCurrentTrack())
            {
                bool restarted = !previousTrackTime.HasValue || previousTrackTime.Value <= 0.05f ||
                    (track != null && track.GetTrackTime() + 0.02f < previousTrackTime.Value);
                if (track != null && track.GetAnimationName() == animation && restarted)
                    return;
            }
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (HasActor() && !tree.Paused)
                elapsed += visuals.GetProcessDeltaTime();
        }
        _trace?.Write("body.wait.abort", $"expected={animation} timer_s={elapsed:F3} phase=clip_start");
    }

    internal async Task PlayFinisher(Func<Vector2, Task> move)
    {
        _trace?.Write("command.bind", $"role=final_hit hit={command.Results.Count() + 1} target={target.CombatId}");
        PlayAnimation(ReadyTrigger, ReadyClip);
        LinAudio.Effect(actor, "se_1018_u3_attack_ready");
        LinAudio.Voice(actor, "skill_u3_01");
        var readyWindow = Cmd.Wait(ReadyWindow);
        Spawn("ready_f", visuals, visuals.GlobalPosition, 0.7f, "self", zIndex: 3);
        Spawn("ready_b", visuals, visuals.GlobalPosition, 0.57f, "self", zIndex: -3);
        await Task.WhenAll(readyWindow, WaitForTrack(ReadyClip));
        if (!isCurrent() || !target.IsAlive || room.GetCreatureNode(target) is not { } targetNode)
            return;

        var landing = targetNode.Visuals.GlobalPosition + LandingOffset;
        _trace?.Write("move.start", FormattableString.Invariant(
            $"from_x={visuals.GlobalPosition.X:F1} from_y={visuals.GlobalPosition.Y:F1} to_x={landing.X:F1} to_y={landing.Y:F1}"));
        await move(landing);
        if (!isCurrent() || !target.IsAlive || !GodotObject.IsInstanceValid(targetNode))
            return;

        _trace?.Write("move.arrive", FormattableString.Invariant(
            $"x={visuals.GlobalPosition.X:F1} y={visuals.GlobalPosition.Y:F1}"));
        StartSwing(targetNode, hasSecondBeat: true);
        await _secondBeat;
        if (_trace != null && isCurrent())
        {
            using var track = actor.SpineAnimation.GetCurrentTrack();
            _trace.Write("damage.ready", FormattableString.Invariant(
                $"hit={command.Results.Count() + 1} swing={_swingIndex} clip={track?.GetAnimationName()} track_s={track?.GetTrackTime():F3}"));
        }
    }

    private void StartSwing(NCreature targetNode, bool hasSecondBeat)
    {
        float? previousPlayTime = null;
        using (var track = actor.SpineAnimation.GetCurrentTrack())
        {
            if (track?.GetAnimationName() == PlayClip)
                previousPlayTime = track.GetTrackTime();
        }

        _swingIndex++;
        PlayAnimation(PlayTrigger, PlayClip);
        _playStarted = WaitForClipStart(PlayClip, previousPlayTime);
        LinAudio.Effect(actor, "se_1018_u3_attack_play", channel: "LinSlashSound");
        var playWindow = WaitRealtime(PlayWindow);
        Spawn("play_f", visuals, visuals.GlobalPosition, 0.93f, "self");
        // Anchor the +333ms command clock to the first self CFX root, not to the
        // delayed completion of the actor's hitstop-paused Spine track.
        var secondBeatClock = WaitRealtime(SecondBeat);
        Spawn("play_b", visuals, visuals.GlobalPosition, 0.9f, "self", zIndex: -1);
        ScheduleHitstops(targetNode);

        string id = $"target:{target.CombatId}";
        var position = targetNode.VfxSpawnPosition;
        var bursts = new List<Node2D>();
        Spawn("play_target_b1", targetNode.Visuals, targetNode.Visuals.GlobalPosition, 0.92f, id, zIndex: -3);
        if (Spawn("play_target_f1", room.CombatVfxContainer, position, 1.4f, id) is { } first)
            bursts.Add(first);

        _secondBeat = hasSecondBeat
            ? RunVisual(() => PlaySecondBeat(position, id, bursts, secondBeatClock))
            : Task.CompletedTask;
        Completion = Task.WhenAll(playWindow, RunVisual(() => EndEmissionAtSwingEnd(bursts)));
    }

    // u3_attack_play 的 STOP_ALL（hitstop）：@33ms（FINISH 50 / STRONG 33.3）、@366ms（STRONG 150 / FINISH 133.3）。
    // 同刻多条取最长的那条；STOP_ALL 冻结全场主体（角色 + 目标）的骨架播放，时间轴本身继续走。
    private void ScheduleHitstops(NCreature targetNode)
    {
        FreezeAt(targetNode, 0.033f, 0.050f);
        FreezeAt(targetNode, 0.366f, 0.150f);
    }

    private void FreezeAt(NCreature targetNode, float delay, float duration)
    {
        var tree = visuals.GetTree();
        TaskHelper.RunSafely(FreezeAfter(tree, targetNode, delay, duration));
    }

    private async Task FreezeAfter(SceneTree tree, NCreature targetNode, float delay, float duration)
    {
        await tree.ToSignal(CreateRealtimeTimer(tree, delay), SceneTreeTimer.SignalName.Timeout);
        if (!isCurrent())
            return;
        _trace?.Write("hitstop.start", FormattableString.Invariant(
            $"swing={_swingIndex} at_s={delay:F3} duration_s={duration:F3}"));
        _frozenTarget = targetNode;
        SetTimeScale(0f, targetNode);
        await tree.ToSignal(CreateRealtimeTimer(tree, duration), SceneTreeTimer.SignalName.Timeout);
        if (_frozenTarget == null)
            return;
        ReleaseHitstop();
        _trace?.Write("hitstop.end", $"swing={_swingIndex} at_s={delay + duration:F3}");
    }

    internal void ReleaseHitstop()
    {
        if (_frozenTarget is not { } frozen)
            return;
        _frozenTarget = null;
        SetTimeScale(1f, frozen);
    }

    private void SetTimeScale(float scale, NCreature targetNode)
    {
        if (GodotObject.IsInstanceValid(actor))
            actor.SpineAnimation.SetTimeScale(scale);
        if (targetNode != null && GodotObject.IsInstanceValid(targetNode))
            targetNode.SpineAnimation.SetTimeScale(scale);
    }

    private async Task WaitRealtime(float seconds)
    {
        var tree = visuals.GetTree();
        await tree.ToSignal(CreateRealtimeTimer(tree, seconds), SceneTreeTimer.SignalName.Timeout);
    }

    private static SceneTreeTimer CreateRealtimeTimer(SceneTree tree, double seconds) =>
        tree.CreateTimer(seconds, processAlways: true, processInPhysics: false, ignoreTimeScale: true);

    private async Task PlaySecondBeat(Vector2 position, string id, List<Node2D> bursts, Task secondBeatClock)
    {
        await _playStarted;
        // STOP_ALL 只暂停角色/目标骨架；SRMD 命令时钟继续走，第二拍固定在 +333ms。
        await secondBeatClock;
        if (!isCurrent() || actor.SpineAnimation.GetCurrentAnimationName() != PlayClip)
        {
            _trace?.Write("beat.skip", $"swing={_swingIndex} beat=2 reason=lost_play_track");
            return;
        }

        _trace?.Write("beat.play", $"swing={_swingIndex} beat=2 targets=1");
        if (Spawn("play_target_f2", room.CombatVfxContainer, position, 1.4f, id, scale: 0.85f) is { } second)
            bursts.Add(second);
    }

    private async Task EndEmissionAtSwingEnd(List<Node2D> bursts)
    {
        await _playStarted;
        await WaitForTrack(PlayClip);
        await _secondBeat;
        foreach (var burst in bursts)
        {
            if (!GodotObject.IsInstanceValid(burst) || !burst.IsInsideTree())
                continue;
            foreach (var emitter in burst.FindChildren("*", "GPUParticles2D", owned: false).OfType<GpuParticles2D>())
            {
                if (_trace != null && emitter.Emitting)
                    _trace.Write("particles.stop", $"id={burst.GetInstanceId()} node={emitter.Name} reason=swing_end");
                emitter.Emitting = false;
            }
        }
    }

    private bool _recovered;
    internal void Recover(bool force = false)
    {
        if (_recovered || (!force && !isCurrent()))
            return;
        _recovered = true;
        PlayAnimation(EndTrigger, EndClip);
        if (_trace != null)
            TaskHelper.RunSafely(RunVisual(ObserveRecovery));
    }

    internal void TraceDamageReady(int hit, int beat)
    {
        if (_trace == null)
            return;

        using var track = actor.SpineAnimation.GetCurrentTrack();
        _trace.Write("damage.ready", FormattableString.Invariant(
            $"hit={hit} swing={_swingIndex} beat={beat} clip={track?.GetAnimationName()} track_s={track?.GetTrackTime():F3}"));
    }

    private async Task ObserveRecovery()
    {
        await WaitForTrack(EndClip);
        TraceTrack("body.recovery", "b_idle_to_idle");
        await WaitForTrack("b_idle_to_idle");
        TraceTrack("body.recovery", "idle");
    }

    private void PlayAnimation(string trigger, string clip)
    {
        actor.SetAnimationTrigger(trigger);
        TraceTrack("body.trigger", clip, $"trigger={trigger} ");
    }

    private void TraceTrack(string kind, string expected, string details = "")
    {
        if (_trace == null || !HasActor())
            return;

        using var track = actor.SpineAnimation.GetCurrentTrack();
        _trace.Write(kind, FormattableString.Invariant(
            $"{details}swing={_swingIndex} expected={expected} actual={track?.GetAnimationName()} track_s={track?.GetTrackTime():F3} duration_s={track?.GetAnimationEnd():F3}"));
    }

    private Node2D? Spawn(string part, CanvasItem parent, Vector2 position, float lifetime, string subject,
        float scale = 1, int zIndex = 0)
    {
        var trace = _trace;
        int swing = _swingIndex;
        Action<Node2D>? configure = null;
        if (trace != null)
        {
            configure = node =>
            {
                ulong id = node.GetInstanceId();
                trace.Write("vfx.spawn", FormattableString.Invariant(
                    $"swing={swing} part={part} id={id} subject={subject} x={position.X:F1} y={position.Y:F1} lifetime_s={lifetime:F3}"));
                node.Connect("cfx_trace", Callable.From<string, string, string>((kind, layer, detail) =>
                    trace.Write(kind, $"swing={swing} part={part} id={id} node={layer} {detail}")));
                node.TreeExiting += () => trace.Write("vfx.exit", $"swing={swing} part={part} id={id}");
            };
        }
        var effect = LinSingleAttack.Spawn(parent, Scene(part), position, lifetime,
            scale: scale, zIndex: zIndex, configure: configure);
        if (trace != null && (part is "play_f" or "play_target_f2") && effect != null)
            effect.SetMeta("lin_u3_spawn_ticks_msec", Godot.Time.GetTicksMsec());
        if (effect == null)
            trace?.Write("vfx.missing", $"swing={swing} part={part} subject={subject}");
        return effect;
    }

    private async Task WaitForTrack(string animation, float? beat = null)
    {
        var tree = visuals.GetTree();
        double elapsed = 0;
        while (HasActor() && elapsed < 3)
        {
            using (var track = actor.SpineAnimation.GetCurrentTrack())
            {
                if (track == null || track.GetAnimationName() != animation ||
                    track.IsComplete() || (beat.HasValue && track.GetTrackTime() >= beat.Value))
                {
                    if (_trace != null && !beat.HasValue)
                    {
                        string actual = track?.GetAnimationName() ?? "<none>";
                        string result = track != null && actual == animation && track.IsComplete() ? "complete" : "track_changed";
                        _trace.Write("body.wait.end", FormattableString.Invariant(
                            $"swing={_swingIndex} expected={animation} actual={actual} result={result} track_s={track?.GetTrackTime():F3}"));
                    }
                    return;
                }
            }
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (HasActor() && !tree.Paused)
                elapsed += visuals.GetProcessDeltaTime();
        }
        _trace?.Write("body.wait.abort", $"swing={_swingIndex} expected={animation} timer_s={elapsed:F3}");
    }

    private async Task RunVisual(Func<Task> perform)
    {
        try
        {
            await perform();
        }
        catch (Exception error)
        {
            _trace?.Write("command.visual_error", $"message={error.Message}");
            Entry.Logger.Warn($"Lin U3 visual failed: {error.Message}");
        }
    }

    private bool HasActor() => GodotObject.IsInstanceValid(visuals) && visuals.IsInsideTree() &&
        ReferenceEquals(NCombatRoom.Instance, room) && actor.Entity.IsAlive;
}
