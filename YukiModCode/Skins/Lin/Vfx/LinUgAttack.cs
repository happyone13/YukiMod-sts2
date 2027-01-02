using cznlib.Presentation;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using Godot;
using lin.Audio;
using lin.Characters;
using lin.Diagnostics;
using lin.Patches;
using lin.Settings;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;

namespace lin.Vfx;

internal sealed class LinUgAttack
{
    internal const string Trigger = "LinUgAttack";
    internal const string Clip = "ug_attack_1";

    private const string TimelinePath = $"{Entry.ResPath}/data/1018_ug_attack_timeline.json";
    private const string CameraRoot = $"{Entry.ResPath}/data/camera";
    private static readonly Vector2 SourceStageSize = new(1280, 720);
    private const float CenterArtScale = 0.5f;
    internal const int ScreenCanvasLayer = 4110;
    private const int ForegroundCanvasLayer = 4100;
    private const int BackgroundCanvasLayer = 4090;
    private static readonly Lazy<TimelineData> Timeline = new(LoadTimeline);
    private readonly NCombatRoom room;
    private readonly NCreature actor;
    private readonly LinCreatureVisuals visuals;
    private readonly Creature target;
    private readonly Func<bool> isCurrent;
    private readonly List<CameraMoveTrack> _cameraMoves = [];
    private readonly List<CameraZoomTrack> _cameraZooms = [];
    private readonly List<ShakeTrack> _shakes = [];
    private readonly List<AnchoredEffect> _anchoredEffects = [];
    private readonly List<PromotedVisual> _promotedVisuals = [];
    private readonly List<Node2D> _effects = [];
    private readonly TimelineData _timeline;
    private readonly TaskCompletionSource<bool> _battleOpened = new();
    private readonly TaskCompletionSource _damageBeat = new();
    private readonly CanvasItem? _backgroundNode;
    private CanvasLayer? _screenCanvas;
    private Node2D? _screenRoot;
    private CanvasLayer? _foregroundCanvas;
    private CanvasLayer? _backgroundCanvas;
    private Node2D? _selfRoot;
    private Node2D? _centerRoot;
    private Node2D? _backplateRoot;
    private ColorRect? _battleMatte;
    private LinBattleReady? _standby;
    private Task? _standbyCommand;
    private readonly Vector2 _scenePosition;
    private readonly Vector2 _sceneScale;
    private readonly Transform2D _baseSceneCanvas;
    private readonly Transform2D _canvasToSceneParent;
    private readonly Vector2 _centerShotStart;
    private Color _backgroundModulate;
    private Color _targetModulate;
    private ulong _startMsec;
    private double _backgroundOpacityFrom = 1;
    private double _backgroundOpacityTo = 1;
    private double _backgroundStartMs;
    private double _backgroundDurationMs;
    private UgTint _backgroundTintFrom = UgTint.None;
    private UgTint _backgroundTintTo = UgTint.None;
    private double _targetOpacityFrom = 1;
    private double _targetOpacityTo = 1;
    private double _targetStartMs;
    private double _targetDurationMs;
    private UgTint _targetTintFrom = UgTint.None;
    private UgTint _targetTintTo = UgTint.None;
    private int _cancelled;
    private IDisposable? _stageReservation;
    private bool _started;
    private bool _reachedDamage;
    private bool _restored;
    private cznlib.Warmup.CznScenePrewarmer.Playback? _preload;
    private Task _recoveryTask = Task.CompletedTask;

    internal Task RecoveryTask => _recoveryTask;

    /// <summary>
    /// Card-driven UG entry point for YukiMod ultimate cards (ShadowMoon / YueYing).
    /// Plays Lin's full UG cinematic and invokes <paramref name="onHit"/> on the final damage beat
    /// without altering hit counts or card damage rules.
    /// </summary>
    internal static async Task PlayCardCinematicAsync(
        Creature caster,
        IReadOnlyList<Creature> targets,
        Func<bool, Task> onHit)
    {
        if (SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant ||
            NCombatRoom.Instance is not { } room ||
            room.GetCreatureNode(caster) is not { Visuals: LinCreatureVisuals visuals, HasSpineAnimation: true, Entity.IsAlive: true } actor)
        {
            await onHit(false);
            return;
        }

        var target = targets.FirstOrDefault(t => t != null && t.IsAlive && room.GetCreatureNode(t) != null);
        if (target == null)
        {
            await onHit(false);
            return;
        }

        var settings = LinVisualSettings.Read();
        if (LinAttackCooldowns.IsUgCoolingDown(settings.UgCooldownSeconds))
        {
            LinTrace.Info("attack.ug.cooldown", $"cooldown_s={settings.UgCooldownSeconds:F1}");
            await onHit(false);
            return;
        }

        LinUgAttack? ug = null;
        await CznCinematicSession.PlayCustomCombatAsync(room, async beat =>
        {
            using var reservation = CznCinematicSession.TryReserveStage(room);
            if (reservation == null) return;
            try
            {
                visuals.RestoreAttackPosition(recover: false);
                LinSingleAttack.ResetVisualAppearance(visuals);
                ug = new LinUgAttack(room, actor, visuals, target,
                    () => GodotObject.IsInstanceValid(visuals) && visuals.IsInsideTree() && ReferenceEquals(visuals.UgAttack, ug));
                visuals.UgAttack = ug;

                await ug.Begin(reservation);
                await ug.WaitForMergedDamageBeat();
                if (!ug._reachedDamage || !ug.IsCurrent) return;

                using (LinAttackDamagePacingPatch.BeginCardUgScope())
                {
                    await beat();
                }

                await ug.RecoveryTask;
            }
            finally
            {
                ug?.Cancel();
                if (ug != null && ReferenceEquals(visuals.UgAttack, ug))
                    visuals.UgAttack = null;
            }
        }, onHit, message => Entry.Logger.Warn($"Lin card UG {message}"));
    }

    internal LinUgAttack(NCombatRoom room, NCreature actor, LinCreatureVisuals visuals,
        Creature target, Func<bool> isCurrent)
    {
        this.room = room;
        this.actor = actor;
        this.visuals = visuals;
        this.target = target;
        this.isCurrent = isCurrent;

        _timeline = Timeline.Value;
        _scenePosition = room.SceneContainer.Position;
        _sceneScale = room.SceneContainer.Scale;
        _baseSceneCanvas = room.SceneContainer.GetGlobalTransformWithCanvas();
        _canvasToSceneParent = (room.SceneContainer.GetParent() as CanvasItem)?
            .GetGlobalTransformWithCanvas().AffineInverse() ?? room.GetViewport().CanvasTransform.AffineInverse();
        _backgroundNode = room.Background;
        _backgroundModulate = _backgroundNode?.Modulate ?? Colors.White;
        _targetModulate = room.GetCreatureNode(target)?.Visuals.Modulate ?? Colors.White;
        BuildCameraTracks();
        var centerShot = _timeline.BodyEvents.First(item => item.Type == "EFFECT" && item.String("type") == "CENTER");
        _centerShotStart = EvaluateVector(_cameraMoves, centerShot.StartMs);
        LinTrace.Info("attack.ug.bind",
            $"actor={actor.Entity.Name} target={target.Name} root_ms={_timeline.RootDurationMs:F1} " +
            $"body_ms={_timeline.BodyDurationMs:F1}");
    }

    private bool IsCurrent => Volatile.Read(ref _cancelled) == 0 &&
        GodotObject.IsInstanceValid(room) && room.IsInsideTree() &&
        ReferenceEquals(NCombatRoom.Instance, room) &&
        GodotObject.IsInstanceValid(visuals) && visuals.IsInsideTree() &&
        GodotObject.IsInstanceValid(actor) && actor.Entity.IsAlive && isCurrent();

    internal async Task Begin(IDisposable? reservation = null)
    {
        if (_started || !IsCurrent)
            return;

        _stageReservation = reservation ?? CznCinematicSession.TryReserveStage(room);
        if (_stageReservation == null) return;
        try
        {
            _preload = LinPresentationWarmup.Prefetch(_timeline.RootEvents.Concat(_timeline.BodyEvents)
                .Where(beat => beat.Type == "EFFECT").Select(beat => beat.String("file_name"))
                .Where(name => !string.IsNullOrWhiteSpace(name)).Select(SceneFor));
            BeginRenderLayers();
            if (_promotedVisuals.Count != 2)
            {
                RestoreSceneState();
                return;
            }
        }
        catch
        {
            RestoreSceneState();
            throw;
        }
        _started = true;
        _startMsec = Time.GetTicksMsec();
        LinAttackCooldowns.MarkUgStarted();
        LinPerformanceDiagnostics.MarkOperation("attack.ug.begin");
        LinTrace.Info("attack.ug.begin",
            $"actor={actor.Entity.Name} target={target.Name} start_ms={_startMsec}");
        LinAudio.Effect(actor, "se_1018_ug_attack", channel: "LinUgSound");
        LinAudio.RandomVoice(actor, "skill_ug", 2);
        _recoveryTask = RunTimeline();
        await _battleOpened.Task;
    }

    // CZN's DAMAGE nodes accumulate a visual total. STS2 resolves one packet at the final beat.
    internal Task WaitForMergedDamageBeat() => _started ? _damageBeat.Task : Task.CompletedTask;

    internal void Cancel()
    {
        if (Interlocked.Exchange(ref _cancelled, 1) != 0)
            return;
        LinTrace.Info("attack.ug.cancel",
            $"actor={actor.Entity.Name} target={target.Name} elapsed_ms={ElapsedMs:F1}");
        RestoreSceneState();
        _battleOpened.TrySetResult(false);
        _damageBeat.TrySetResult();
    }

    private double ElapsedMs => _started ? Time.GetTicksMsec() - _startMsec : 0;

    private async Task RunTimeline()
    {
        try
        {
            var tree = visuals.GetTree();
            int rootIndex = 0;
            int bodyIndex = 0;
            double? bodyStart = null;
            while (IsCurrent)
            {
                double elapsed = ElapsedMs;
                DispatchDue(_timeline.RootEvents, ref rootIndex, elapsed);
                if (bodyStart == null && _standbyCommand is { IsCompleted: true })
                {
                    await _standbyCommand;
                    bodyStart = ElapsedMs;
                }

                if (bodyStart is { } start)
                {
                    double bodyElapsed = ElapsedMs - start;
                    ApplyCameraFrame(bodyElapsed);
                    DispatchDue(_timeline.BodyEvents, ref bodyIndex, bodyElapsed);
                    _battleOpened.TrySetResult(true);
                    if (bodyElapsed >= _timeline.BodyDurationMs && elapsed >= _timeline.RootDurationMs)
                        break;
                }
                else
                {
                    ApplyCameraFrame(-1);
                }
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }
        }
        catch (Exception error)
        {
            LinTrace.Info("attack.ug.error",
                $"actor={actor.Entity.Name} message={error.Message.Replace('"', '\'')}");
            Entry.Logger.Warn($"Lin UG timeline failed: {error}");
        }
        finally
        {
            RestoreSceneState();
            _battleOpened.TrySetResult(false);
            _damageBeat.TrySetResult();
        }
    }

    private void DispatchDue(IReadOnlyList<LinTimelineEvent> events, ref int index, double elapsed)
    {
        while (index < events.Count && events[index].StartMs <= elapsed && IsCurrent)
            Dispatch(events[index++]);
    }

    private void Dispatch(LinTimelineEvent timelineEvent)
    {
        if (!IsCurrent)
            return;

        LinTrace.Info("attack.ug.event",
            $"type={timelineEvent.Type} guid={timelineEvent.Guid} start_ms={timelineEvent.StartMs:F1} " +
            $"elapsed_ms={ElapsedMs:F1}");
        switch (timelineEvent.Type)
        {
            case "STANDBY_ON":
                _standby = LinBattleReady.ShowUg(actor, this);
                break;
            case "STANDBY_ACTION":
                _standbyCommand = PlayStandbyCommand();
                break;
            case "STANDBY_OFF":
                HideStandby();
                break;
            case "ANI":
                if (timelineEvent.String("animation_name") == Clip)
                    actor.SetAnimationTrigger(Trigger);
                break;
            case "HIT":
            case "HIT_EX":
                if (target.IsAlive && room.GetCreatureNode(target) is { } targetNode)
                    targetNode.SetAnimationTrigger("Hit");
                break;
            case "DAMAGE" when timelineEvent.Guid == _timeline.FinalDamageGuid:
                _reachedDamage = true;
                _damageBeat.TrySetResult();
                break;
            case "EFFECT":
                SpawnEffect(timelineEvent);
                break;
            case "BG_BLEND":
                StartBackgroundBlend(timelineEvent);
                break;
            case "COLOR_BLEND":
                StartTargetBlend(timelineEvent);
                break;
            case "IDLE" when timelineEvent.String("type") == "SELF":
                if (actor.Entity.IsAlive)
                    actor.SetAnimationTrigger(LinSingleAttack.RecoverTrigger);
                break;
        }
    }

    private async Task PlayStandbyCommand()
    {
        var standby = _standby ?? throw new InvalidOperationException("UG standby command has no portrait");
        var tree = visuals.GetTree();
        double started = ElapsedMs;
        var clips = new List<string>();
        var effects = new List<Node2D>();
        foreach (var beat in _timeline.StandbyEvents)
        {
            while (IsCurrent && ElapsedMs - started < beat.StartMs)
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (!IsCurrent)
                return;
            if (!GodotObject.IsInstanceValid(standby) || !standby.OwnsUg(this))
                throw new InvalidOperationException("UG portrait was interrupted");

            switch (beat.Type)
            {
                case "ANI":
                    var clip = beat.String("animation_name");
                    standby.StartUgClip(clip);
                    if (beat.WaitUntilEnd)
                        clips.Add(clip);
                    break;
                case "CONTROL_EFF" when beat.String("type") == "DELETE":
                    standby.DeleteUgIdleEffect();
                    break;
                case "EFFECT":
                    var effect = standby.StartUgEffect(StandbySceneFor(beat.String("file_name")),
                        (int)beat.Number("zorder", 0));
                    if (beat.WaitUntilEnd)
                        effects.Add(effect);
                    break;
            }
        }

        while (IsCurrent)
        {
            if (!GodotObject.IsInstanceValid(standby) || !standby.OwnsUg(this))
                throw new InvalidOperationException("UG portrait was interrupted");
            clips.RemoveAll(standby.UgClipComplete);
            effects.RemoveAll(StandbyEffectComplete);
            if (clips.Count == 0 && effects.Count == 0)
                return;
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    private static bool StandbyEffectComplete(Node2D effect)
    {
        if (GodotObject.IsInstanceValid(effect))
        {
            switch (effect.Call("get_command_status").AsInt32())
            {
                case 1: // CommandStatus.PLAYING in cfx_player.gd
                    return false;
                case 2: // CommandStatus.FINISHED
                    return true;
            }
        }
        throw new InvalidOperationException("UG standby effect was interrupted");
    }

    private void HideStandby()
    {
        if (_standby != null && GodotObject.IsInstanceValid(_standby))
            _standby.EndUg(this);
        _standby = null;
    }

    private void ApplyCameraFrame(double bodyElapsed)
    {
        if (!GodotObject.IsInstanceValid(room.SceneContainer))
            return;

        var viewport = room.GetViewport().GetVisibleRect();
        Vector2 center = viewport.GetCenter();
        float units = Mathf.Max(viewport.Size.X / SourceStageSize.X, viewport.Size.Y / SourceStageSize.Y);
        Vector2 move = EvaluateVector(_cameraMoves, bodyElapsed);
        float zoom = EvaluateScalar(_cameraZooms, bodyElapsed);
        // Lin's large composite plates use a separate art scale and follow the shot's camera pan.
        var centerPlateOrigin = center + (move - _centerShotStart) * (units * CenterArtScale);
        SetStageTransform(_screenRoot, center, units);
        SetStageTransform(_selfRoot, center, units);
        SetStageTransform(_centerRoot, centerPlateOrigin, units * CenterArtScale);
        SetStageTransform(_backplateRoot, centerPlateOrigin, units * CenterArtScale);

        Vector2 shake = Vector2.Zero;
        foreach (var track in _shakes)
            shake += track.Sample(bodyElapsed);

        var pivot = _baseSceneCanvas * room.SceneContainer.PivotOffset;
        // Convert a canvas displacement to the Control parent's space without applying its origin.
        var translation = (move + shake) * (units * zoom) + (pivot - center) * (zoom - 1f);
        room.SceneContainer.Position = _scenePosition + _canvasToSceneParent.BasisXform(translation);
        room.SceneContainer.Scale = _sceneScale * zoom;
        SyncPromotedVisuals(bodyElapsed, center, units);
        _standby?.SyncUgCanvas();

        double elapsed = ElapsedMs;
        float backgroundProgress = (float)EvaluateBlend(0, 1,
            _backgroundStartMs, _backgroundDurationMs, elapsed);
        var backgroundTint = UgTint.Lerp(_backgroundTintFrom, _backgroundTintTo, backgroundProgress);
        float backgroundOpacity = Mathf.Lerp((float)_backgroundOpacityFrom,
            (float)_backgroundOpacityTo, backgroundProgress);
        if (_backgroundNode != null && GodotObject.IsInstanceValid(_backgroundNode))
            _backgroundNode.Modulate = ApplyTint(_backgroundModulate, backgroundTint, backgroundOpacity);
        if (_battleMatte != null)
        {
            _battleMatte.Position = viewport.Position;
            _battleMatte.Size = viewport.Size;
            _battleMatte.Visible = bodyElapsed >= 0 && backgroundOpacity < 1f;
        }

        // Do not tint a replacement model or a model moved by a death handler.
        if (_promotedVisuals.Count == 2 && _promotedVisuals[1].Borrowed.IsOnStage)
        {
            var targetVisuals = _promotedVisuals[1].Visual;
            float targetProgress = (float)EvaluateBlend(0, 1, _targetStartMs, _targetDurationMs, elapsed);
            var targetTint = UgTint.Lerp(_targetTintFrom, _targetTintTo, targetProgress);
            float targetOpacity = Mathf.Lerp((float)_targetOpacityFrom, (float)_targetOpacityTo, targetProgress);
            targetVisuals.Modulate = ApplyTint(_targetModulate, targetTint, targetOpacity);
        }

        for (int i = _anchoredEffects.Count - 1; i >= 0; i--)
        {
            var effect = _anchoredEffects[i];
            if (!GodotObject.IsInstanceValid(effect.Node) || !GodotObject.IsInstanceValid(effect.Anchor))
            {
                if (GodotObject.IsInstanceValid(effect.Node))
                    effect.Node.QueueFree();
                _anchoredEffects.RemoveAt(i);
                continue;
            }
            var anchor = effect.Anchor.GetGlobalTransformWithCanvas().Origin;
            effect.Node.Position = effect.Stage.GetGlobalTransformWithCanvas().AffineInverse() * anchor + effect.Offset * zoom;
            effect.Node.Scale = Vector2.One * (effect.Scale * zoom);
        }
    }

    private static void SetStageTransform(Node2D? stage, Vector2 center, float units)
    {
        if (stage != null)
            stage.GlobalTransform = new Transform2D(0, Vector2.One * units, 0, center);
    }

    private void StartBackgroundBlend(LinTimelineEvent timelineEvent)
    {
        float progress = (float)EvaluateBlend(0, 1,
            _backgroundStartMs, _backgroundDurationMs, ElapsedMs);
        _backgroundTintFrom = UgTint.Lerp(_backgroundTintFrom, _backgroundTintTo, progress);
        _backgroundOpacityFrom = Mathf.Lerp((float)_backgroundOpacityFrom, (float)_backgroundOpacityTo, progress);
        _backgroundTintTo = timelineEvent.Tint();
        _backgroundOpacityTo = timelineEvent.Opacity();
        _backgroundStartMs = ElapsedMs;
        _backgroundDurationMs = timelineEvent.Number("interval", 0);
    }

    private void StartTargetBlend(LinTimelineEvent timelineEvent)
    {
        string ourType = timelineEvent.String("our_target_type");
        if (ourType is "SELF" or "ALL")
        {
            var source = _promotedVisuals.Find(item => item.Visual == visuals);
            if (source != null && source.Borrowed.IsOnStage)
                visuals.Visible = timelineEvent.Opacity() > 0 && source.OriginalVisible;
        }
        string targetType = timelineEvent.String("for_target_type");
        if (targetType is not ("TARGET" or "ALL"))
            return;

        float progress = (float)EvaluateBlend(0, 1,
            _targetStartMs, _targetDurationMs, ElapsedMs);
        _targetTintFrom = UgTint.Lerp(_targetTintFrom, _targetTintTo, progress);
        _targetOpacityFrom = Mathf.Lerp((float)_targetOpacityFrom, (float)_targetOpacityTo, progress);
        _targetTintTo = timelineEvent.Tint();
        _targetOpacityTo = timelineEvent.Opacity();
        _targetStartMs = ElapsedMs;
        _targetDurationMs = timelineEvent.Number("interval", 0);
    }

    private void SpawnEffect(LinTimelineEvent timelineEvent)
    {
        string name = timelineEvent.String("file_name");
        if (string.IsNullOrWhiteSpace(name))
            return;

        var targetNode = room.GetCreatureNode(target);
        string effectType = timelineEvent.String("type");
        Vector2 offset = timelineEvent.Offset("offset_xy");
        float scale = (float)timelineEvent.Number("scale", 1);
        float rotation = (float)-timelineEvent.Number("rotation", 0);
        int zIndex = Math.Clamp((int)timelineEvent.Number("zorder", 0), -4096, 4096);
        double lifetime = Math.Max(0.25, (timelineEvent.EndMs - timelineEvent.StartMs) / 1000d + 0.1);

        CanvasItem parent;
        Vector2 position;
        Node2D? stage = null;
        Node2D? anchor = null;
        bool cameraNeutralSize = timelineEvent.Boolean("ignore_map_camera_scale_flag") ||
            timelineEvent.Boolean("ignore_map_camera_scale");
        if (effectType == "SELF")
        {
            if (cameraNeutralSize)
            {
                stage = _selfRoot!;
                parent = stage;
                anchor = visuals.GetCurrentBody();
                position = stage.GetGlobalTransformWithCanvas().AffineInverse() *
                    anchor.GetGlobalTransformWithCanvas().Origin;
            }
            else
            {
                parent = visuals;
                position = visuals.GlobalPosition + offset;
            }
        }
        else if (effectType == "TARGET" && targetNode != null && name.EndsWith("_bot_glow", StringComparison.Ordinal))
        {
            parent = room.BackCombatVfxContainer;
            position = targetNode.GetBottomOfHitbox() + offset;
        }
        else if (effectType == "TARGET" && targetNode != null)
        {
            parent = targetNode.Visuals;
            position = targetNode.VfxSpawnPosition + offset;
        }
        else if (effectType == "CENTER")
        {
            stage = zIndex < 0 ? _backplateRoot! : _centerRoot!;
            parent = stage;
            position = offset / CenterArtScale;
        }
        else if (effectType == "SCREEN")
        {
            stage = _screenRoot!;
            parent = stage;
            position = offset;
        }
        else
        {
            parent = room.CombatVfxContainer;
            position = room.GetGlobalRect().GetCenter() + offset;
        }

        float opacity = (float)Math.Clamp(timelineEvent.Number("opacity", 255) / 255d, 0, 1);
        // The SELF flag excludes map scale while retaining the authored focus zoom.
        float spawnScale = scale;
        if (anchor != null)
        {
            float zoom = room.SceneContainer.Scale.X / _sceneScale.X;
            position += offset * zoom;
            spawnScale *= zoom;
        }
        var spawned = LinSingleAttack.Spawn(parent, SceneFor(name), position, (float)lifetime,
            spawnScale, rotation, zIndex: zIndex, parentLocal: stage != null, playback: _preload,
            configure: node =>
            {
                var modulate = node.Modulate;
                modulate.A *= opacity;
                node.Modulate = modulate;
            });
        if (spawned != null)
        {
            _effects.Add(spawned);
            if (stage != null && anchor != null)
                _anchoredEffects.Add(new AnchoredEffect(spawned, stage, anchor, offset, scale));
        }
        else
            Entry.Logger.Warn($"Lin UG effect scene missing for {name}.");
    }

    private static string SceneFor(string effectName) =>
        effectName.StartsWith("rynn_1018_ug_skill_", StringComparison.Ordinal)
            ? $"{Entry.ResPath}/scenes/vfx/czn_1018/ug_skill/{effectName}.tscn"
            : $"{LinSingleAttack.CfxRoot}/{effectName}.tscn";

    private static string StandbySceneFor(string effectName) =>
        $"{Entry.ResPath}/scenes/vfx/czn_1018/battle_ready/{effectName}.tscn";

    private void BuildCameraTracks()
    {
        Vector2 moveTo = Vector2.Zero;
        foreach (var timelineEvent in _timeline.BodyEvents.Where(item => item.Type == "CAM_MOVE"))
        {
            double start = timelineEvent.StartMs;
            var track = new CameraMoveTrack(
                start,
                timelineEvent.EndMs,
                moveTo,
                new Vector2((float)timelineEvent.Number("x", 0), -(float)timelineEvent.Number("y", 0)),
                timelineEvent.Curve());
            _cameraMoves.Add(track);
            moveTo = track.To;
        }

        float zoomTo = 1;
        foreach (var timelineEvent in _timeline.BodyEvents.Where(item => item.Type == "CAM_ZOOM"))
        {
            var track = new CameraZoomTrack(
                timelineEvent.StartMs,
                timelineEvent.EndMs,
                zoomTo,
                (float)timelineEvent.Number("zoom", 1),
                timelineEvent.Curve());
            _cameraZooms.Add(track);
            zoomTo = track.To;
        }

        foreach (var timelineEvent in _timeline.BodyEvents.Where(item => item.Type == "SHAKE"))
        {
            if (LoadShakePattern(timelineEvent.String("file_name")) is { } pattern)
                _shakes.Add(new ShakeTrack(timelineEvent.StartMs, pattern));
        }
    }

    private void BeginRenderLayers()
    {
        _screenCanvas = new CanvasLayer
        {
            Name = "LinUgScreenCanvas",
            Layer = ScreenCanvasLayer,
            FollowViewportEnabled = false,
        };
        room.AddChild(_screenCanvas);
        _screenRoot = new Node2D { Name = "ScreenStage" };
        _screenCanvas.AddChild(_screenRoot);

        _backgroundCanvas = new CanvasLayer { Name = "LinUgBackgroundCanvas", Layer = BackgroundCanvasLayer };
        room.AddChild(_backgroundCanvas);
        _battleMatte = new ColorRect
        {
            Name = "BattleMatte",
            Color = Colors.Black,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            ZIndex = -4096,
        };
        _backgroundCanvas.AddChild(_battleMatte);
        _backplateRoot = new Node2D { Name = "BackplateStage" };
        _backgroundCanvas.AddChild(_backplateRoot);

        _foregroundCanvas = new CanvasLayer
        {
            Name = "LinUgForegroundCanvas",
            Layer = ForegroundCanvasLayer,
        };
        room.AddChild(_foregroundCanvas);
        _selfRoot = new Node2D { Name = "SelfStage" };
        _foregroundCanvas.AddChild(_selfRoot);
        _centerRoot = new Node2D { Name = "CenterStage" };
        _foregroundCanvas.AddChild(_centerRoot);
        PromoteVisual(visuals, "our_target_type", "SELF");
        if (room.GetCreatureNode(target)?.Visuals is Node2D targetVisuals &&
            GodotObject.IsInstanceValid(targetVisuals))
            PromoteVisual(targetVisuals, "for_target_type", "TARGET");
    }

    private void PromoteVisual(Node2D visual, string selector, string subject)
    {
        if (_foregroundCanvas == null || !GodotObject.IsInstanceValid(visual) ||
            visual.GetParent() is not CanvasItem originalParent)
            return;

        var layerRoot = new Node2D { Name = $"{visual.Name}UgLayerRoot" };
        _foregroundCanvas.AddChild(layerRoot);
        layerRoot.GlobalTransform = originalParent.GetGlobalTransformWithCanvas();
        var moves = _timeline.BodyEvents.Where(item => item.Type == "MOVE" && item.String(selector) == subject).ToArray();
        bool visible = visual.Visible;
        var local = visual.Transform;
        var borrowed = CznCinematicVisual.TryBorrow(visual, layerRoot);
        if (borrowed == null)
        {
            layerRoot.QueueFree();
            return;
        }
        _promotedVisuals.Add(new PromotedVisual(visual, originalParent, layerRoot, local, visible, borrowed, moves));
        visual.Transform = local;
    }

    private void SyncPromotedVisuals(double elapsed, Vector2 center, float units)
    {
        var sceneCanvas = room.SceneContainer.GetGlobalTransformWithCanvas();
        var toBaseScene = _baseSceneCanvas.AffineInverse();
        var toScene = sceneCanvas.AffineInverse();
        foreach (var promoted in _promotedVisuals)
        {
            if (!promoted.Borrowed.IsOnStage || !promoted.Borrowed.HasHome)
                continue;

            var parent = promoted.OriginalParent.GetGlobalTransformWithCanvas();
            promoted.Root.GlobalTransform = parent;
            // The original parent already contains the live camera. Recover home in unzoomed scene space.
            var home = toScene * (parent * promoted.OriginalLocal.Origin);
            Vector2 from = home;
            Vector2 position = home;
            float fromRotation = promoted.OriginalLocal.Rotation;
            float rotation = fromRotation;
            foreach (var move in promoted.Moves)
            {
                if (elapsed < move.StartMs)
                    break;
                bool restore = move.String("dest_type") == "NONE";
                var destination = restore ? home : toBaseScene * (center + move.Offset("offset_xy") * units);
                float destinationRotation = promoted.OriginalLocal.Rotation -
                    Mathf.DegToRad((float)move.Number("rotation"));
                float progress = TrackProgress(move.StartMs, move.EndMs, elapsed, move.Curve());
                position = from.Lerp(destination, progress);
                rotation = Mathf.Lerp(fromRotation, destinationRotation, progress);
                from = destination;
                fromRotation = destinationRotation;
            }
            promoted.Visual.Position = parent.AffineInverse() * (sceneCanvas * position);
            promoted.Visual.Rotation = rotation;
        }
    }

    private void RestoreRenderLayers()
    {
        foreach (var promoted in _promotedVisuals)
            promoted.Borrowed.Dispose();
        _promotedVisuals.Clear();

        if (_screenCanvas != null && GodotObject.IsInstanceValid(_screenCanvas))
            _screenCanvas.QueueFree();
        if (_foregroundCanvas != null && GodotObject.IsInstanceValid(_foregroundCanvas))
            _foregroundCanvas.QueueFree();
        if (_backgroundCanvas != null && GodotObject.IsInstanceValid(_backgroundCanvas))
            _backgroundCanvas.QueueFree();
        _screenCanvas = null;
        _screenRoot = null;
        _foregroundCanvas = null;
        _backgroundCanvas = null;
        _battleMatte = null;
        _selfRoot = null;
        _centerRoot = null;
        _backplateRoot = null;
    }

    private static double EvaluateBlend(double from, double to, double startMs, double durationMs, double elapsed)
    {
        if (durationMs <= 0 || elapsed >= startMs + durationMs)
            return to;
        if (elapsed <= startMs)
            return from;
        return from + (to - from) * Math.Clamp((elapsed - startMs) / durationMs, 0, 1);
    }

    private static Color ApplyTint(Color original, UgTint tint, float opacity)
    {
        var color = original.Lerp(original * tint.Color, tint.Strength);
        color.A = original.A * opacity;
        return color;
    }

    private static Vector2 EvaluateVector(IReadOnlyList<CameraMoveTrack> tracks, double elapsed)
    {
        Vector2 result = Vector2.Zero;
        foreach (var track in tracks)
        {
            if (elapsed < track.StartMs)
                break;
            float progress = TrackProgress(track.StartMs, track.EndMs, elapsed, track.Curve);
            result = track.From.Lerp(track.To, progress);
        }
        return result;
    }

    private static float EvaluateScalar(IReadOnlyList<CameraZoomTrack> tracks, double elapsed)
    {
        float result = 1;
        foreach (var track in tracks)
        {
            if (elapsed < track.StartMs)
                break;
            float progress = TrackProgress(track.StartMs, track.EndMs, elapsed, track.Curve);
            result = Mathf.Lerp(track.From, track.To, progress);
        }
        return result;
    }

    private static float TrackProgress(double start, double end, double elapsed, BezierCurve curve)
    {
        if (end <= start || elapsed >= end)
            return 1;
        if (elapsed <= start)
            return 0;
        return curve.Evaluate((float)((elapsed - start) / (end - start)));
    }

    private void RestoreSceneState()
    {
        if (_restored || _stageReservation == null) return;
        _restored = true;
        using var reservation = _stageReservation;
        _stageReservation = null;
        _preload?.Dispose();
        HideStandby();
        if (GodotObject.IsInstanceValid(room) && room.IsInsideTree() && !room.IsQueuedForDeletion())
        {
            room.SceneContainer.Position = _scenePosition;
            room.SceneContainer.Scale = _sceneScale;
            if (_backgroundNode != null && GodotObject.IsInstanceValid(_backgroundNode))
                _backgroundNode.Modulate = _backgroundModulate;
        }
        foreach (var effect in _effects)
        {
            if (GodotObject.IsInstanceValid(effect))
                effect.QueueFree();
        }
        _effects.Clear();
        _anchoredEffects.Clear();
        RestoreRenderLayers();
    }

    private static TimelineData LoadTimeline()
    {
        using var json = JsonDocument.Parse(Godot.FileAccess.GetFileAsString(TimelinePath));
        var rawEvents = json.RootElement.GetProperty("events");
        var events = rawEvents.EnumerateArray().Select(LinTimelineEvent.FromJson).ToArray();
        var gate = events.Single(item => item.Type == "STANDBY_ACTION");
        var standby = rawEvents.EnumerateArray()
            .Single(item => GetString(item, "guid") == gate.Guid)
            .GetProperty("standby_command").GetProperty("events");
        var graph = events.ToDictionary(item => item.Guid);
        var rootEvents = new List<LinTimelineEvent>();
        var bodyEvents = new List<LinTimelineEvent>();
        foreach (var item in events)
        {
            if (WaitsForStandby(item))
            {
                // Remove the preview's estimated gate end; the live completion supplies this clock's origin.
                bodyEvents.Add(item with { StartMs = item.StartMs - gate.EndMs, EndMs = item.EndMs - gate.EndMs });
            }
            else
            {
                rootEvents.Add(item);
            }
        }

        if (rootEvents.Any(item => item.Type is "CAM_MOVE" or "CAM_ZOOM" or "SHAKE"))
            throw new InvalidOperationException("UG has a camera track outside the standby completion branch");
        return new TimelineData(
            SortEvents(rootEvents), SortEvents(bodyEvents),
            SortEvents(standby.EnumerateArray().Select(LinTimelineEvent.FromJson)),
            EndOf(rootEvents.Where(item => item.Guid != gate.Guid)), EndOf(bodyEvents),
            events.Last(item => item.Type == "DAMAGE").Guid);

        bool WaitsForStandby(LinTimelineEvent item)
        {
            for (int depth = 0; item.FromGuid.Length != 0; depth++)
            {
                if (depth >= graph.Count || !graph.TryGetValue(item.FromGuid, out var parent))
                    throw new InvalidOperationException($"UG timeline has an invalid parent for {item.Guid}");
                if (parent.Guid == gate.Guid)
                    return item.Sequence == 0;
                item = parent;
            }
            return false;
        }
    }

    private static LinTimelineEvent[] SortEvents(IEnumerable<LinTimelineEvent> events) => events
        .OrderBy(item => item.StartMs)
        .ThenBy(item => item.Type switch
        {
            "STANDBY_ON" or "STANDBY_OFF" => -1,
            "BG_BLEND" or "COLOR_BLEND" => item.Number("interval", 0),
            _ => 0
        }).ToArray();

    private static double EndOf(IEnumerable<LinTimelineEvent> events) =>
        events.Where(item => item.WaitUntilEnd).Select(item => item.EndMs).DefaultIfEmpty().Max();

    private static ShakePattern? LoadShakePattern(string name)
    {
        string path = $"{CameraRoot}/{name}.json";
        if (!Godot.FileAccess.FileExists(path))
            return null;

        try
        {
            using var json = JsonDocument.Parse(Godot.FileAccess.GetFileAsString(path));
            var root = json.RootElement;
            var rootBone = root.GetProperty("bones").EnumerateArray()
                .FirstOrDefault(bone => bone.GetProperty("name").GetString() == "root");
            float rootRotation = rootBone.ValueKind == JsonValueKind.Undefined
                ? 0
                : (float)GetNumber(rootBone, "rotation", 0);
            float rootScaleX = rootBone.ValueKind == JsonValueKind.Undefined
                ? 1
                : (float)GetNumber(rootBone, "scaleX", 1);
            var animation = root.GetProperty("animations").GetProperty("animation");
            double durationMs = animation.GetProperty("duration").GetDouble() * 1000;
            var keys = animation.GetProperty("bones").GetProperty("cam").GetProperty("translate")
                .EnumerateArray().Select(ShakeKey.FromJson).ToArray();
            return new ShakePattern(durationMs, rootRotation, rootScaleX, keys);
        }
        catch (Exception error)
        {
            Entry.Logger.Warn($"Lin UG shake data unreadable ({name}): {error.GetType().Name}");
            return null;
        }
    }

    private static double GetNumber(JsonElement element, string name, double fallback) =>
        element.TryGetProperty(name, out var value) && value.TryGetDouble(out var number)
            ? number
            : fallback;

    private static string GetString(JsonElement element, string name, string fallback = "") =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;

    private static UgTint ParseTint(string color)
    {
        if (color.Equals("Black", StringComparison.OrdinalIgnoreCase))
            return new UgTint(Colors.Black, 1);
        if (color.Equals("Transparent", StringComparison.OrdinalIgnoreCase))
            return UgTint.None;

        var channels = color.Split(',', StringSplitOptions.TrimEntries);
        if (channels.Length is not (3 or 4) ||
            !float.TryParse(channels[0], out float red) ||
            !float.TryParse(channels[1], out float green) ||
            !float.TryParse(channels[2], out float blue))
            return UgTint.None;

        float strength = 1;
        if (channels.Length == 4)
        {
            if (!float.TryParse(channels[3], out float alpha))
                return UgTint.None;
            strength = Math.Clamp(alpha / 127f, 0, 1);
        }

        var tint = new Color(red / 255f, green / 255f, blue / 255f, 1);
        return strength <= 0 ? UgTint.None : new UgTint(tint, strength);
    }

    private sealed record TimelineData(LinTimelineEvent[] RootEvents, LinTimelineEvent[] BodyEvents,
        LinTimelineEvent[] StandbyEvents, double RootDurationMs, double BodyDurationMs, string FinalDamageGuid);

    internal sealed record LinTimelineEvent(JsonElement Parameters, string Type, string Guid, string FromGuid,
        int Sequence, bool WaitUntilEnd, double StartMs, double EndMs)
    {
        internal string String(string name, string fallback = "") => GetString(Parameters, name, fallback);
        internal double Number(string name, double fallback = 0) => GetNumber(Parameters, name, fallback);
        internal float Opacity() => (float)Math.Clamp(Number("opacity", 1), 0, 1);
        internal bool Boolean(string name) =>
            Parameters.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

        internal Vector2 Offset(string name)
        {
            string raw = String(name);
            var pair = raw.Split(',', StringSplitOptions.TrimEntries);
            if (pair.Length != 2 ||
                !float.TryParse(pair[0], CultureInfo.InvariantCulture, out float x) ||
                !float.TryParse(pair[1], CultureInfo.InvariantCulture, out float y))
                return Vector2.Zero;
            return new Vector2(x, -y);
        }

        internal UgTint Tint()
        {
            if (!Parameters.TryGetProperty("color", out var colors) ||
                colors.ValueKind != JsonValueKind.Array ||
                colors.GetArrayLength() == 0)
                return UgTint.None;
            var palette = colors[0].GetProperty("Colors");
            if (palette.ValueKind != JsonValueKind.Array || palette.GetArrayLength() == 0)
                return UgTint.None;
            return ParseTint(palette[palette.GetArrayLength() - 1].GetString() ?? "");
        }

        internal BezierCurve Curve()
        {
            string[] parts = String("curve", "0,0,1,1")
                .Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length != 4 ||
                !float.TryParse(parts[0], CultureInfo.InvariantCulture, out float x1) ||
                !float.TryParse(parts[1], CultureInfo.InvariantCulture, out float y1) ||
                !float.TryParse(parts[2], CultureInfo.InvariantCulture, out float x2) ||
                !float.TryParse(parts[3], CultureInfo.InvariantCulture, out float y2))
                return BezierCurve.Linear;
            return new BezierCurve(x1, y1, x2, y2);
        }

        internal static LinTimelineEvent FromJson(JsonElement value) =>
            new(value.GetProperty("params").Clone(),
                GetString(value, "type"), GetString(value, "guid"), GetString(value, "from_guid"),
                (int)GetNumber(value, "sequence", 0), value.GetProperty("wait_until_end").ValueKind == JsonValueKind.True,
                GetNumber(value, "start_ms", 0),
                GetNumber(value, "end_ms", 0));
    }

    private sealed record CameraMoveTrack(double StartMs, double EndMs, Vector2 From, Vector2 To, BezierCurve Curve);
    private sealed record CameraZoomTrack(double StartMs, double EndMs, float From, float To, BezierCurve Curve);
    private sealed record AnchoredEffect(Node2D Node, Node2D Stage, Node2D Anchor, Vector2 Offset, float Scale);
    private sealed record PromotedVisual(Node2D Visual, CanvasItem OriginalParent, Node2D Root,
        Transform2D OriginalLocal, bool OriginalVisible, CznCinematicVisual Borrowed, LinTimelineEvent[] Moves);
    internal readonly record struct UgTint(Color Color, float Strength)
    {
        internal static UgTint None => new(Colors.White, 0);

        internal static UgTint Lerp(UgTint from, UgTint to, float progress) =>
            new(from.Color.Lerp(to.Color, progress), Mathf.Lerp(from.Strength, to.Strength, progress));
    }

    private sealed record ShakeTrack(double StartMs, ShakePattern Pattern)
    {
        internal Vector2 Sample(double elapsed)
        {
            double local = elapsed - StartMs;
            if (local < 0 || local > Pattern.DurationMs)
                return Vector2.Zero;
            return Pattern.Sample(local);
        }
    }

    private sealed record ShakePattern(double DurationMs, float RootRotation, float RootScaleX, ShakeKey[] Keys)
    {
        internal Vector2 Sample(double timeMs)
        {
            if (Keys.Length == 0 || timeMs <= Keys[0].TimeMs)
                return Vector2.Zero;

            for (int i = 1; i < Keys.Length; i++)
            {
                var next = Keys[i];
                if (timeMs > next.TimeMs)
                    continue;
                var previous = Keys[i - 1];
                double span = next.TimeMs - previous.TimeMs;
                float progress = span <= 0
                    ? 1
                    : previous.Curve.Evaluate((float)((timeMs - previous.TimeMs) / span));
                var value = previous.Value.Lerp(next.Value, progress);
                value = new Vector2(value.X * RootScaleX, value.Y)
                    .Rotated(Mathf.DegToRad(RootRotation));
                return new Vector2(value.X, -value.Y);
            }

            return Vector2.Zero;
        }
    }

    private sealed record ShakeKey(double TimeMs, Vector2 Value, BezierCurve Curve)
    {
        internal static ShakeKey FromJson(JsonElement value) =>
            new(GetNumber(value, "time", 0) * 1000,
                new Vector2((float)GetNumber(value, "x", 0), (float)GetNumber(value, "y", 0)),
                new BezierCurve(
                    (float)GetNumber(value, "curve", 0),
                    (float)GetNumber(value, "c2", 0),
                    (float)GetNumber(value, "c3", 1),
                    (float)GetNumber(value, "c4", 1)));
    }

    internal readonly record struct BezierCurve(float X1, float Y1, float X2, float Y2)
    {
        internal static BezierCurve Linear => new(0, 0, 1, 1);

        internal float Evaluate(float x)
        {
            x = Mathf.Clamp(x, 0, 1);
            float low = 0;
            float high = 1;
            for (int i = 0; i < 12; i++)
            {
                float t = (low + high) * 0.5f;
                if (Cubic(t, X1, X2) < x)
                    low = t;
                else
                    high = t;
            }
            return Cubic((low + high) * 0.5f, Y1, Y2);
        }

        private static float Cubic(float t, float p1, float p2)
        {
            float inverse = 1f - t;
            return 3f * inverse * inverse * t * p1 + 3f * inverse * t * t * p2 + t * t * t;
        }
    }
}
