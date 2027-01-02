using cznlib.Presentation;
using System.Runtime.CompilerServices;
using Godot;
using lin.Audio;
using lin.Characters;
using lin.Diagnostics;
using lin.Patches;
using lin.Settings;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using STS2RitsuLib;
using Beat = lin.Vfx.LinUgAttack.LinTimelineEvent;

namespace lin.Vfx;

internal sealed class LinUxAttack(NCombatRoom room, NCreature actor, LinCreatureVisuals visuals,
    NCreature[] enemies, LinUxTimeline timeline)
{
    internal const string Trigger = "LinUxAttack";
    private static readonly ConditionalWeakTable<AttackCommand, LinUxAttack> Attacks = new();
    private readonly TaskCompletionSource _damageReady = new();
    private readonly List<CanvasLayer> _layers = [];
    private readonly List<Subject> _targets = [];
    private readonly List<AttachedEffect> _effects = [];
    private Node2D? _finaleFlash;
    private Subject? _self;
    private Node2D? _stage;
    private Node2D? _screen;
    private Node2D? _numbers;
    private ColorRect? _matte;
    private Sprite2D? _cutin;
    private Texture2D[] _sheets = [];
    private cznlib.Warmup.CznScenePrewarmer.Playback? _preload;
    private Motion<Vector2>? _pan;
    private Motion<float>? _zoom;
    private Motion<float>? _background;
    private Beat? _actorTrack;
    private readonly List<Beat> _shakes = [];
    private double _clock;
    private double _cutinClock;
    private IDisposable? _stageReservation;
    private bool _begun;
    private bool _cancelled;
    private bool _damageFinished;
    private bool _returningToBattle;
    private bool _subjectsRestored;
    private int _displayIndex;
    private double _displayStart;
    private Task _playback = Task.CompletedTask;

    internal static string ClipTrigger(int phase) => $"{Trigger}{phase}";

    internal static LinUxAttack? Find(AttackCommand command) =>
        Attacks.TryGetValue(command, out var active) ? active : null;

    /// <summary>
    /// Card-driven UX entry point for YukiMod AoE ultimate card (JuHe).
    /// Plays Lin's full UX cinematic, captures per-enemy damage during <paramref name="onHit"/>,
    /// and displays the split 8-beat damage numbers without altering card rules.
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

        var settings = LinVisualSettings.Read();
        if (LinAttackCooldowns.IsUxCoolingDown(settings.UxCooldownSeconds))
        {
            LinTrace.Info("attack.ux.cooldown", $"cooldown_s={settings.UxCooldownSeconds:F1}");
            await onHit(false);
            return;
        }

        var enemies = targets
            .Where(e => e != null && e.IsAlive && e.IsHittable)
            .Select(room.GetCreatureNode)
            .OfType<NCreature>()
            .OrderBy(e => e.Visuals.GetGlobalTransformWithCanvas().Origin.X)
            .ToArray();
        if (enemies.Length == 0)
        {
            await onHit(false);
            return;
        }

        LinUxAttack? ux = null;
        await CznCinematicSession.PlayCustomCombatAsync(room, async beat =>
        {
            using var reservation = CznCinematicSession.TryReserveStage(room);
            if (reservation == null) return;
            try
            {
                var source = LinUxTimeline.Source.Value;
                ux = new LinUxAttack(room, actor, visuals, enemies, source);
                visuals.UxAttack = ux;
                LinPerformanceDiagnostics.MarkOperation("attack.ux.bind");
                LinTrace.Info("attack.ux.bind",
                    $"source=card enemies={enemies.Length} duration_ms={source.DurationMs:F1}");

                ux.Begin(reservation);
                await ux.WaitForDamage();
                if (!ux.IsCurrent) return;

                using (LinAttackDamagePacingPatch.BeginCardUxScope(ux))
                {
                    await beat();
                }

                ux._damageFinished = true;
                await ux._playback;
            }
            finally
            {
                ux?.Restore();
                if (ux != null && ReferenceEquals(visuals.UxAttack, ux))
                    visuals.UxAttack = null;
            }
        }, onHit, message => Entry.Logger.Warn($"Lin card UX {message}"));
    }

    internal static void OnAttackStarting(AttackStartingEvent evt)
    {
        var command = evt.Attack;
        if (command.ModelSource is not CardModel { Type: CardType.Attack } card ||
            command.Attacker is not { } attacker || !ReferenceEquals(card.Owner.Creature, attacker) ||
            !command.IsMultiTargeted || command.IsRandomlyTargeted || command.TargetSide == attacker.Side ||
            !LinSingleAttack.CanReplaceAnimation(command, attacker) ||
            SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant ||
            NCombatRoom.Instance is not { } room ||
            room.GetCreatureNode(attacker) is not { Visuals: LinCreatureVisuals visuals, HasSpineAnimation: true } actor)
            return;

        var enemies = evt.CombatState.GetOpponentsOf(attacker).Where(e => e.IsAlive && e.IsHittable)
            .Select(room.GetCreatureNode).OfType<NCreature>()
            .OrderBy(e => e.Visuals.GetGlobalTransformWithCanvas().Origin.X).ToArray();
        if (enemies.Length == 0 || attacker.Player is not { } player)
            return;

        try
        {
            var settings = LinVisualSettings.Read();
            decimal total = enemies.Sum(enemy => Math.Max(0, Hook.ModifyDamage(
                player.RunState, evt.CombatState, enemy.Entity, attacker,
                command._calculatedDamageVar?.Calculate(enemy.Entity) ?? command._damagePerHit,
                command.DamageProps, card, command.CardPlay, ModifyDamageHookType.All, CardPreviewMode.None, out _)))
                * command._hitCount;
            LinTrace.Info("attack.ux.evaluate",
                $"{LinTrace.CommandId(command)} {LinTrace.Card(card)} enemies={enemies.Length} " +
                $"hits={command._hitCount} total={total} threshold={settings.UxTriggerDamage}");
            if (total <= settings.UxTriggerDamage)
                return;
            if (LinAttackCooldowns.IsUxCoolingDown(settings.UxCooldownSeconds))
            {
                LinTrace.Info("attack.ux.cooldown", $"cooldown_s={settings.UxCooldownSeconds:F1}");
                return;
            }

            var source = LinUxTimeline.Source.Value;
            var ux = new LinUxAttack(room, actor, visuals, enemies, source);
            Attacks.Remove(command);
            Attacks.Add(command, ux);
            LinPerformanceDiagnostics.MarkOperation("attack.ux.bind");
            LinTrace.Info("attack.ux.bind",
                $"{LinTrace.CommandId(command)} enemies={enemies.Length} duration_ms={source.DurationMs:F1}");
            var after = command._afterAttackerAnim;
            command.WithNoAttackerAnim().WithHitFx().AfterAttackerAnim(async () =>
            {
                ux.Begin();
                if (after != null)
                    await after();
            });
            LinAudio.SuppressNativeAttackSounds(command);
        }
        catch (Exception error)
        {
            Entry.Logger.Warn($"Lin UX setup failed: {error.Message}");
        }
    }

    internal Task WaitForDamage()
    {
        Begin();
        return _damageReady.Task;
    }

    internal async Task Finish(Task native)
    {
        try
        {
            await native;
            _damageFinished = true;
            await _playback;
        }
        finally
        {
            Restore();
        }
    }

    internal bool Capture(Creature target, int damage)
    {
        if (!IsCurrent || damage <= 0 || _damageFinished ||
            _targets.Find(s => ReferenceEquals(s.Creature, target)) is not { } subject)
            return false;
        subject.Total += damage;
        return true;
    }

    private bool IsCurrent => !_cancelled && GodotObject.IsInstanceValid(room) && room.IsInsideTree() &&
        ReferenceEquals(room, NCombatRoom.Instance) && GodotObject.IsInstanceValid(actor) && actor.Entity.IsAlive;

    private void Begin(IDisposable? reservation = null)
    {
        if (_begun || _cancelled)
            return;
        _begun = true;
        LinTrace.Info("attack.ux.begin",
            $"actor={actor.Entity.Name} enemies={enemies.Length}");
        try
        {
            if (!IsCurrent || (_stageReservation = reservation ?? CznCinematicSession.TryReserveStage(room)) == null)
            {
                Restore();
                return;
            }
            foreach (var sheet in timeline.Sheets)
                if (!ResourceLoader.Exists(sheet))
                    throw new InvalidDataException($"Missing UX cut-in sheet: {sheet}");
            if (cznlib.Warmup.CznWarmup.Enabled)
                _preload = LinPresentationWarmup.Prefetch(UpcomingAssets());
            else
                LoadSheets();
            LinAttackCooldowns.MarkUxStarted();
            visuals.RestoreAttackPosition(recover: false);
            LinSingleAttack.ResetVisualAppearance(visuals);
            var matteLayer = NewLayer("LinUxBackground", 4090);
            _matte = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore, Color = Colors.Transparent };
            matteLayer.AddChild(_matte);
            var stageLayer = NewLayer("LinUxStage", 4100);
            _stage = new Node2D { Name = "World" };
            _screen = new Node2D { Name = "Screen" };
            stageLayer.AddChild(_stage);
            stageLayer.AddChild(_screen);
            var front = NewLayer("LinUxForeground", 4110);
            _numbers = new Node2D { Name = "Damage" };
            front.AddChild(_numbers);
            var cutinLayer = NewLayer("LinUxCurtain", 4120);
            _cutin = new Sprite2D { Visible = false, RegionEnabled = true, RegionFilterClipEnabled = true };
            cutinLayer.AddChild(_cutin);

            var (center, unit) = View();
            _stage.Position = center;
            _stage.Scale = Vector2.One * unit;
            _self = new Subject(actor, _stage, 0, 1);
            // Reserve room for the model bodies, not just their hit anchors, at 2.5x zoom.
            float step = enemies.Length <= 1 ? 0 : Math.Min(180f, 360f / (enemies.Length - 1));
            for (int i = 0; i < enemies.Length; i++)
            {
                var hitbox = enemies[i].Hitbox;
                float width = Math.Abs(hitbox.GetGlobalTransformWithCanvas()
                    .BasisXform(Vector2.Right * hitbox.Size.X).X) / unit;
                float fit = step > 0 && width > 0 ? Math.Min(1, step * 0.88f / width) : 1;
                _targets.Add(new Subject(enemies[i], _stage, (i - (enemies.Length - 1) / 2f) * step, fit));
            }

            LinAudio.Effect(actor, "se_1018_ux_attack", channel: "LinUxSound");
            LinAudio.Voice(actor, "skill_ux_01");
            _playback = Play();
        }
        catch (Exception error)
        {
            LinTrace.Info("attack.ux.error",
                $"actor={actor.Entity.Name} message={error.Message.Replace('"', '\'')}");
            Entry.Logger.Warn($"Lin UX opening failed: {error.Message}");
            Restore();
        }
    }

    private void LoadSheets()
    {
        _sheets = timeline.Sheets.Select(path => LinPresentationWarmup.Get<Texture2D>(path, _preload)
            ?? throw new InvalidDataException($"Missing UX cut-in sheet: {path}")).ToArray();
    }

    private IEnumerable<string> UpcomingAssets()
    {
        // The first effects start at 355 ms. The cut-in sheets are only needed at 3036 ms.
        foreach (var beat in timeline.Beats)
        {
            if (beat.Type == "CUTIN")
                foreach (var sheet in timeline.Sheets) yield return sheet;
            if (beat.Type == "EFFECT" && EffectPath(beat) is { } path) yield return path;
        }
    }

    private CanvasLayer NewLayer(string name, int order)
    {
        var layer = new CanvasLayer { Name = name, Layer = order };
        room.AddChild(layer);
        _layers.Add(layer);
        return layer;
    }

    private async Task Play()
    {
        try
        {
            var tree = room.GetTree();
            int index = 0;
            while (IsCurrent)
            {
                if (!_cutin!.Visible)
                {
                    while (index < timeline.Beats.Length && timeline.Beats[index].StartMs <= _clock)
                    {
                        var beat = timeline.Beats[index++];
                        ApplyFrame(beat.StartMs);
                        Dispatch(beat);
                        if (_cutin.Visible) break;
                    }
                }
                ApplyFrame(_clock);
                if (_returningToBattle && _clock >= timeline.Finale.ReleaseMs)
                    RestoreSubjects();

                if (_clock >= timeline.Damage[0].StartMs && !_damageReady.Task.IsCompleted)
                {
                    LinTrace.Info("attack.ux.damage_ready",
                        $"clock_ms={_clock:F1} damage_start_ms={timeline.Damage[0].StartMs:F1}");
                    _damageReady.TrySetResult();
                }
                if (_damageFinished && !_cutin.Visible)
                    ShowDueNumbers();
                if (_clock >= timeline.DurationMs && _damageFinished && _displayIndex >= timeline.Damage.Length)
                    break;
                if (!_damageFinished && _clock > timeline.DurationMs + 3000)
                    break;

                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                if (!IsCurrent || tree.Paused) continue;
                double delta = room.GetProcessDeltaTime() * 1000;
                if (_cutin.Visible)
                {
                    _cutinClock += delta;
                    if (_cutinClock >= timeline.FrameEnds[^1])
                    {
                        _cutin.Hide();
                        _stage!.ProcessMode = _screen!.ProcessMode = Node.ProcessModeEnum.Inherit;
                    }
                }
                else
                    _clock += delta;
            }
        }
        catch (Exception error)
        {
            LinTrace.Info("attack.ux.error",
                $"actor={actor.Entity.Name} message={error.Message.Replace('"', '\'')}");
            Entry.Logger.Warn($"Lin UX timeline failed: {error}");
        }
        finally
        {
            Restore();
        }
    }

    private void Dispatch(Beat beat)
    {
        LinTrace.Info("attack.ux.event",
            $"type={beat.Type} start_ms={beat.StartMs:F1} clock_ms={_clock:F1} guid={beat.Guid}");
        switch (beat.Type)
        {
            case "ANI":
                string clip = beat.String("animation_name");
                actor.SetAnimationTrigger(ClipTrigger(clip[^1] - '0'));
                break;
            case "IDLE":
                actor.SetAnimationTrigger("Idle");
                break;
            case "CUTIN":
                if (_sheets.Length == 0) LoadSheets();
                _stage!.ProcessMode = _screen!.ProcessMode = Node.ProcessModeEnum.Disabled;
                _cutinClock = 0;
                _cutin!.Show();
                _clock = beat.StartMs;
                break;
            case "CAM_MOVE":
                Vector2 delta = LinUxTimeline.Flip((float)beat.Number("x"), (float)beat.Number("y"));
                if (beat.String("pivot") == "SELF")
                    delta -= _self!.Home.Origin;
                _pan = new(beat, Pan(beat.StartMs), delta, Vector2Lerp);
                break;
            case "CAM_ZOOM":
                _zoom = new(beat, Zoom(beat.StartMs), (float)beat.Number("zoom", 1), Mathf.Lerp);
                break;
            case "SHAKE":
                _shakes.Add(beat);
                break;
            case "NODE_ANI":
                _actorTrack = beat;
                break;
            case "MOVE":
                if (beat.String("our_target_type") == "SELF")
                    Move(_self!, beat);
                if (beat.String("for_target_type") == "TARGET")
                    foreach (var target in _targets) Move(target, beat);
                break;
            case "BG_BLEND":
                _background = Blend(beat, _background, 1);
                if (beat.Guid == timeline.Finale.Background.Guid)
                    RetireCinematicScenery();
                break;
            case "COLOR_BLEND":
                if (beat.Guid == timeline.Finale.Reveal.Guid)
                    BeginFinaleReturn();
                if (beat.String("our_target_type") is "SELF" or "ALL")
                    _self!.Blend(beat);
                if (beat.String("for_target_type") is "TARGET" or "ALL")
                    foreach (var target in _targets) target.Blend(beat);
                break;
            case "EFFECT":
                SpawnEffect(beat);
                break;
        }
    }

    private void BeginFinaleReturn()
    {
        _returningToBattle = true;
        // CZN resets the target under the flash. The promoted models must not
        // render at their cinematic positions while the battle is being restored.
        _self!.Root.Hide();
        foreach (var target in _targets)
            target.Root.Hide();
    }

    private void RetireCinematicScenery()
    {
        foreach (var effect in _effects)
        {
            if (effect.Node == _finaleFlash || !GodotObject.IsInstanceValid(effect.Node))
                continue;
            effect.Node.Hide();
            effect.Node.QueueFree();
        }
        _effects.RemoveAll(effect => effect.Node != _finaleFlash);
    }

    private void Move(Subject subject, Beat beat)
    {
        var observed = subject.Sample(beat.StartMs).Origin;
        var offset = beat.Offset("offset_xy");
        string pivot = beat.String("dest_type");
        float scale = (float)beat.Number("scale", 1) * (pivot == "NONE" ? 1 : subject.FormationScale);
        var destination = pivot switch
        {
            "SELF" => _self!.Home.Origin + offset + Vector2.Right * subject.Spread,
            "CENTER" => offset + Vector2.Right * subject.Spread - subject.Home.BasisXform(subject.HitOffset) * scale,
            _ => subject.Home.Origin
        };
        subject.Position = new(beat, observed, destination, Vector2Lerp);
        subject.Size = new(beat, subject.Size?.Sample(beat.StartMs) ?? 1,
            scale, Mathf.Lerp);
    }

    private (Vector2 Center, float Unit) View()
    {
        var viewport = room.GetViewport().GetVisibleRect();
        return (viewport.GetCenter(), Math.Max(viewport.Size.X / 1280, viewport.Size.Y / 720));
    }

    private void ApplyFrame(double ms)
    {
        var (center, unit) = View();
        float zoom = Zoom(ms);
        Vector2 shake = Vector2.Zero;
        for (int i = _shakes.Count - 1; i >= 0; i--)
        {
            var beat = _shakes[i];
            var track = timeline.Tracks[beat.String("file_name")];
            if (ms - beat.StartMs > track.DurationMs)
                _shakes.RemoveAt(i);
            else
                shake += track.Sample("cam", ms - beat.StartMs).Origin;
        }
        _stage!.Position = center + (Pan(ms) + shake) * unit * zoom;
        _stage.Scale = Vector2.One * unit * zoom;
        _screen!.Position = center;
        _screen.Scale = Vector2.One * unit;
        _matte!.Size = room.GetViewport().GetVisibleRect().Size;
        _matte.Color = new Color(0, 0, 0, 1 - (_background?.Sample(ms) ?? 1));
        Transform2D? actorPose = null;
        if (_actorTrack is { } eventTrack)
        {
            var track = timeline.Tracks[eventTrack.String("file_name")];
            if (ms - eventTrack.StartMs < track.DurationMs)
                actorPose = track.Sample("node", ms - eventTrack.StartMs);
        }
        _self!.Apply(ms, actorPose);
        foreach (var target in _targets) target.Apply(ms);
        foreach (var effect in _effects)
        {
            if (!GodotObject.IsInstanceValid(effect.Node) || effect.Node.IsQueuedForDeletion()) continue;
            effect.Update(zoom);
        }
        if (_cutin!.Visible)
        {
            int frame = 0;
            while (frame + 1 < timeline.FrameEnds.Length && _cutinClock >= timeline.FrameEnds[frame]) frame++;
            int slots = timeline.Columns * timeline.Rows;
            int slot = frame % slots;
            _cutin.Texture = _sheets[frame / slots];
            var size = timeline.FrameSize;
            _cutin.RegionRect = new Rect2((slot % timeline.Columns) * size.X, (slot / timeline.Columns) * size.Y,
                size.X, size.Y);
            var viewport = room.GetViewport().GetVisibleRect().Size;
            _cutin.Position = center;
            _cutin.Scale = Vector2.One * Math.Max(viewport.X / size.X, viewport.Y / size.Y);
        }
    }

    private static string? EffectPath(Beat beat) => beat.String("scene") is { Length: > 0 } path
        ? $"{LinUxTimeline.EffectRoot}/{path}" : null;

    private void SpawnEffect(Beat beat)
    {
        if (EffectPath(beat) is not { } path) return;
        string placement = beat.String("type");
        if (placement == "TARGET")
        {
            foreach (var target in _targets)
                Spawn(target, target.HitOffset);
        }
        else
            Spawn(placement == "SELF" ? _self : null, Vector2.Zero);

        void Spawn(Subject? subject, Vector2 anchor)
        {
            string name = beat.String("file_name");
            bool background = name is "rynn_1018_ux_bg" or "rynn_1018_ux_bg2";
            bool screen = placement == "SCREEN" || background;
            bool neutral = beat.Boolean("ignore_map_camera_scale_flag");
            int z = (int)beat.Number("zorder") / 10;
            if (z == 0 && name == "rynn_1018_ux_attack2_1_b") z = -1;
            var offset = beat.Offset("offset_xy");
            float size = (float)beat.Number("scale", 1);
            float lifetime = (float)Math.Max(0.1, (beat.EndMs - beat.StartMs) / 1000 + 0.10);
            var effect = LinSingleAttack.Spawn(screen ? _screen! : _stage!, path, offset, lifetime, size,
                rotation: (float)-beat.Number("rotation"), zIndex: z, parentLocal: true, playback: _preload);
            if (effect != null)
            {
                if (beat.Guid == timeline.Finale.Flash.Guid)
                    _finaleFlash = effect;
                effect.Modulate = new Color(1, 1, 1, (float)beat.Number("opacity", 255) / 255);
                var attached = new AttachedEffect(effect, subject, anchor, offset, size, neutral && !screen);
                _effects.Add(attached);
                attached.Update(Zoom(_clock));
            }
        }
    }

    private void ShowDueNumbers()
    {
        if (_displayIndex == 0) _displayStart = _clock;
        while (_displayIndex < timeline.Damage.Length &&
               _clock >= _displayStart + timeline.Damage[_displayIndex].StartMs - timeline.Damage[0].StartMs)
        {
            for (int i = 0; i < _targets.Count; i++)
            {
                var subject = _targets[i];
                int part = Split(subject.Total, _displayIndex, timeline.Damage.Length);
                if (part == 0) continue;
                Vector2 position = subject.LastHitPosition + new Vector2((_displayIndex % 3 - 1) * 23, -70);
                var viewport = room.GetViewport().GetVisibleRect();
                if (!viewport.Grow(-85).HasPoint(position))
                    position = new Vector2(viewport.Size.X * (0.25f + 0.5f * (i + 0.5f) / _targets.Count),
                        Mathf.Clamp(position.Y, 160, Math.Max(160, viewport.Size.Y - 90)));
                if (NDamageNumVfx.Create(position, part) is { } number)
                {
                    number.SetMeta("lin_ux_target", i);
                    number.SetMeta("lin_ux_part", _displayIndex);
                    _numbers!.AddChild(number);
                }
            }
            _displayIndex++;
        }
    }

    internal static int Split(long total, int index, int count) =>
        (int)Math.Min(int.MaxValue, total / count + (index < total % count ? 1 : 0));

    private void Restore()
    {
        if (_cancelled) return;
        _cancelled = true;
        try
        {
            LinTrace.Info("attack.ux.restore",
                $"clock_ms={_clock:F1} damage_finished={_damageFinished}");
            RestoreSubjects();
            if (GodotObject.IsInstanceValid(actor) && actor.IsInsideTree() && actor.Entity.IsAlive &&
                actor.SpineAnimation.GetCurrentAnimationName()?.StartsWith("ux_attack_", StringComparison.Ordinal) == true)
                actor.SetAnimationTrigger("Idle");
            foreach (var layer in _layers)
                if (GodotObject.IsInstanceValid(layer)) layer.QueueFree();
        }
        finally
        {
            _preload?.Dispose();
            _sheets = [];
            _stageReservation?.Dispose();
            _damageReady.TrySetResult();
        }
    }

    private void RestoreSubjects()
    {
        if (_subjectsRestored) return;
        _subjectsRestored = true;
        _self?.Restore();
        foreach (var target in _targets) target.Restore();
    }

    private Vector2 Pan(double ms) => _pan?.Sample(ms) ?? Vector2.Zero;
    private float Zoom(double ms) => _zoom?.Sample(ms) ?? 1;
    private static Vector2 Vector2Lerp(Vector2 from, Vector2 to, float t) => from.Lerp(to, t);

    private static Motion<float> Blend(Beat beat, Motion<float>? previous, float fallback) =>
        new(beat with { EndMs = beat.StartMs + beat.Number("interval") },
            previous?.Sample(beat.StartMs) ?? fallback, beat.Opacity(), Mathf.Lerp);

    private sealed record Motion<T>(Beat Beat, T From, T To, Func<T, T, float, T> Lerp)
    {
        internal T Sample(double ms) => Lerp(From, To, LinUxTimeline.Progress(Beat, ms));
    }

    private sealed record AttachedEffect(Node2D Node, Subject? Subject, Vector2 Anchor, Vector2 Offset,
        float Size, bool Neutral)
    {
        internal void Update(float zoom)
        {
            if (Subject != null && GodotObject.IsInstanceValid(Subject.Root))
                Node.Position = Subject.Root.Transform * Anchor + Offset;
            Node.Scale = Vector2.One * (Size / (Neutral ? zoom : 1));
        }
    }

    private sealed class Subject
    {
        internal readonly Creature Creature;
        internal readonly Node2D Root;
        internal readonly Transform2D Home;
        internal readonly Vector2 HitOffset;
        internal readonly float Spread;
        internal readonly float FormationScale;
        internal Vector2 LastHitPosition;
        internal long Total;
        internal Motion<Vector2>? Position;
        internal Motion<float>? Size;
        private Motion<float>? _opacity;
        private Motion<Color>? _tint;
        private readonly Node2D _visual;
        private readonly CznCinematicVisual _borrowed;
        private readonly Color _originalColor;

        internal Subject(NCreature node, Node2D stage, float spread, float formationScale)
        {
            Creature = node.Entity;
            Spread = spread;
            FormationScale = formationScale;
            _visual = node.Visuals;
            _originalColor = _visual.Modulate;
            var anchor = node.Visuals.VfxSpawnPosition.GetGlobalTransformWithCanvas().Origin;
            var toStage = stage.GetGlobalTransformWithCanvas().AffineInverse();
            Home = toStage * _visual.GetGlobalTransformWithCanvas();
            HitOffset = Home.AffineInverse() * (toStage * anchor);
            LastHitPosition = anchor;
            Root = new Node2D { Transform = Home };
            stage.AddChild(Root);
            _borrowed = CznCinematicVisual.TryBorrow(_visual, Root)
                ?? throw new InvalidOperationException("Lin UX model already borrowed or detached.");
            _visual.Transform = Transform2D.Identity;
        }

        internal Transform2D Sample(double ms) => Home with
        {
            Origin = Position?.Sample(ms) ?? Home.Origin
        };

        internal void Blend(Beat beat)
        {
            _opacity = LinUxAttack.Blend(beat, _opacity, 1);
            var tint = beat.Tint();
            if (beat.Parameters.GetProperty("color").GetArrayLength() > 0)
                _tint = new(beat with { EndMs = beat.StartMs + beat.Number("interval") },
                    _tint?.Sample(beat.StartMs) ?? Colors.White, Colors.White.Lerp(tint.Color, tint.Strength),
                    static (a, b, t) => a.Lerp(b, t));
        }

        internal void Apply(double ms, Transform2D? track = null)
        {
            if (!_borrowed.IsOnStage) return;
            var pose = Sample(ms);
            float size = Size?.Sample(ms) ?? 1;
            if (track is { } sampled)
            {
                pose.Origin = sampled.Origin;
                size *= sampled.Scale.X;
            }
            pose.X *= size;
            pose.Y *= size;
            Root.Transform = pose;
            var color = _originalColor * (_tint?.Sample(ms) ?? Colors.White);
            color.A *= _opacity?.Sample(ms) ?? 1;
            Root.Modulate = color;
            _visual.Modulate = Colors.White;
            LastHitPosition = Root.GetGlobalTransformWithCanvas() * HitOffset;
            if (!_borrowed.HasHome) Root.Hide();
        }

        internal void Restore() => _borrowed.Dispose();
    }
}
