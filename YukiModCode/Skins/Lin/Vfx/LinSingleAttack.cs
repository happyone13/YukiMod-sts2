using Godot;
using cznlib.Presentation;
using YukiMod.YukiModCode.Mechanics.Settings;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using STS2RitsuLib;
using lin.Audio;
using lin.Characters;
using lin.Diagnostics;
using lin.Settings;

namespace lin.Vfx;

internal sealed class LinSingleAttack
{
    internal const string ReadyTrigger = "LinSingleReady";
    internal const string FirstTrigger = "LinSinglePlay1";
    internal const string SecondTrigger = "LinSinglePlay2";
    internal const string RecoverTrigger = "LinSingleRecover";

    internal const string CfxRoot = $"{Entry.ResPath}/scenes/vfx/czn_1018/single_attack";
    internal const float DashSeconds = 0.2f;
    internal const float ImpactSeconds = 0.06f;
    internal const float ReturnSeconds = 0.15f;
    internal const string FirstClip = "attack_play1";
    internal const string SecondClip = "attack_play2";
    internal static readonly Vector2 LandingOffset = new(-156, 35);
    // CZN 客户端（decompiled_r166 aninode_component_animation / _united）里 motion_skip 不是冻结帧，
    // 而是「从这个时刻起该动画可以被跳过」的阈值：
    //   chain_order = Loop/LoopFast（循环组中间段）→ skip_duration = motion_skip_fast
    //   chain_order = Solo/LoopEnd（单体或循环组最后一段）→ skip_duration = motion_skip_slow，
    //   且 need_play_ready 时取 max(duration, max(fast+60, slow))，即不早于整条长度。
    // 1018 的 attack_play1/2 都是 duration 666.7、motion_skip_fast 120、motion_skip_slow 500，
    // 所以中间段 120ms 就能切走，最后一段要 500ms 之后才可跳过（实际播满 666.7ms）——
    // 这就是多段攻击「最后一段顿一下」的来源，不是骨架定格。
    internal const float SwingCutSeconds = 0.12f;
    private static readonly ConditionalWeakTable<AttackCommand, LinSingleAttack> Motions = new();
    private readonly NCombatRoom _room;
    private readonly NCreature _attacker;
    private readonly LinCreatureVisuals _visuals;
    private readonly AttackCommand _command;
    private readonly Creature _target;
    private readonly bool _isAoe;
    private readonly float _pace;
    private readonly bool _replacesHitVfx = ResourceLoader.Exists($"{CfxRoot}/yisol_attack_play_target.tscn");
    private bool _nextUsesSecondClip;
    private bool _returning;
    private Task _swingFinished = Task.CompletedTask;
    private Vector2 _home;
    private int _hits;
    private decimal _nativeHitCount;
    private bool _usedU3;
    private bool _useUg;
    private bool _usedUg;
    private bool _hitCountRecorded;
    private LinU3Attack? _u3;
    private LinUgAttack? _ug;

    private LinSingleAttack(NCombatRoom room, NCreature attacker, LinCreatureVisuals visuals,
        AttackCommand command, Creature target, string nativeTrigger)
    {
        _room = room;
        _attacker = attacker;
        _visuals = visuals;
        _command = command;
        _target = target;
        _isAoe = command.IsMultiTargeted;
        _nativeHitCount = command._hitCount;
        _nextUsesSecondClip = nativeTrigger == "heavyAttack";
        _pace = SaveManager.Instance.PrefsSave.FastMode == FastModeType.Fast ? 0.65f : 1f;
    }

    internal static void OnCardPlaying(CardPlayingEvent evt)
    {
        var play = evt.CardPlay;
        if (NCombatRoom.Instance?.GetCreatureNode(play.Card.Owner.Creature)?.Visuals
            is not LinCreatureVisuals visuals)
        {
            return;
        }

        if (play.Card.Type != CardType.Attack || SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant)
            visuals.RestoreAttackPosition(recover: true);
        else if (play.Target == null)
            visuals.SingleAttack?.Restore(recover: true);
    }

    internal static void OnAttackEnded(AttackEndedEvent evt)
    {
        LinTrace.Info("attack.end", LinTrace.CommandId(evt.Attack));
        Motions.Remove(evt.Attack);
        if (evt.Attack.Attacker is { } attacker &&
            NCombatRoom.Instance?.GetCreatureNode(attacker)?.Visuals
                is LinCreatureVisuals { SingleAttack: { } motion } &&
            ReferenceEquals(motion._command, evt.Attack))
        {
            // 收势由 _u3.RecoveryTask（整条播完后）负责，这里只走回位流程。
            TaskHelper.RunSafely(motion.ReturnAfterSwing());
        }
    }

    internal static LinSingleAttack? FindActive(AttackCommand command) =>
        Motions.TryGetValue(command, out var motion) ? motion : null;

    internal bool IsAoe => _isAoe;
    internal bool UsesUg => _useUg;
    internal decimal UgMergedHitCount => _nativeHitCount;
    internal LinUgAttack? Ug => _ug;
    private bool UsesU3 => !_isAoe && !_useUg && _nativeHitCount > 1;

    // 群体攻击没有单一目标：冲到手边最近的敌人旁，命中特效由挥砍时刻逐目标扇出。
    private static Creature? NearestOpponent(NCombatRoom room, NCreature self, Creature attacker)
    {
        Creature? nearest = null;
        float best = float.MaxValue;
        foreach (var candidate in room.CreatureNodes)
        {
            if (!candidate.Entity.IsAlive || candidate.Entity.Side == attacker.Side || candidate.Visuals == null)
                continue;
            float distance = candidate.Visuals.GlobalPosition.DistanceTo(self.Visuals.GlobalPosition);
            if (distance >= best)
                continue;
            best = distance;
            nearest = candidate.Entity;
        }
        return nearest;
    }

    private IEnumerable<NCreature> Opponents() => _room.CreatureNodes.Where(candidate =>
        candidate.Entity.IsAlive && candidate.Entity.Side != _attacker.Entity.Side && candidate.Visuals != null);

    internal static void OnAttackStarting(AttackStartingEvent evt)
    {
        var command = evt.Attack;
        if (command.ModelSource is not CardModel { Type: CardType.Attack } card ||
            command.Attacker is not { } attacker || !ReferenceEquals(card.Owner.Creature, attacker) ||
            command.IsRandomlyTargeted || command.TargetSide == attacker.Side ||
            !CanReplaceAnimation(command, attacker) ||
            SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant ||
            NCombatRoom.Instance is not { } room ||
            room.GetCreatureNode(attacker) is not { Visuals: LinCreatureVisuals visuals } node ||
            !node.HasSpineAnimation)
        {
            return;
        }

        // 单段群体攻击归 U1 轴（冲刺时机由 ready 的光效窗口决定），多段群体才走普攻轴。
        if (command.IsMultiTargeted && command._hitCount <= 1)
        {
            return;
        }

        var target = command.SingleTarget ?? NearestOpponent(room, node, attacker);
        if (target == null || room.GetCreatureNode(target) == null)
        {
            return;
        }

        var motion = new LinSingleAttack(room, node, visuals, command, target, command._attackerAnimName!);
        Motions.Remove(command);
        Motions.Add(command, motion);
        LinPerformanceDiagnostics.MarkOperation("attack.start");
        LinTrace.Info("attack.start",
            $"{LinTrace.CommandId(command)} {LinTrace.Card(card)} " +
            $"target={target.Name} aoe={command.IsMultiTargeted} " +
            $"random={command.IsRandomlyTargeted} native_hits={command._hitCount}");
        LinAudio.SuppressNativeAttackSounds(command);
        // The final hit count is available before the first loop iteration's callbacks.
        var original = command._afterAttackerAnim;
        var beforeDamage = command._beforeDamage;
        command.WithNoAttackerAnim().AfterAttackerAnim(async () =>
        {
            // 群体 / 单体多段的挥砍都按段驱动，这里再跑一次会变成「一段两刀」。
            if (!motion._isAoe && !motion.UsesU3)
            {
                if (motion.UsesUg)
                    await motion.BeginUgTimeline();
                else
                    await motion.RunVisual();
            }
            if (original != null)
            {
                await original();
            }
        });
        // UG hit count has already collapsed to one; other AOE/U3/multi-hit attacks keep their per-hit sequence.
        command.BeforeDamage(async () =>
        {
            if (motion._isAoe || motion.UsesU3 || motion.UsesUg || motion.IsFinalMultiHit())
                await motion.RunVisual();
            if (beforeDamage != null)
            {
                await beforeDamage();
            }
        });
        if (motion._replacesHitVfx)
        {
            command.WithHitFx();
            command.WithHitVfxNode(motion.PlayTargetEffects);
        }
    }

    internal static void RecordHitCount(AttackCommand command, ref decimal hits)
    {
        if (!Motions.TryGetValue(command, out var motion))
            return;

        if (!motion._hitCountRecorded)
        {
            motion._hitCountRecorded = true;
            motion._nativeHitCount = Math.Max(0m, decimal.Ceiling(hits));
            // UG 改为由 YukiMod 大招牌（ShadowMoon / YueYing）直接触发，不再按伤害阈值自动替换或合段。
            motion._useUg = false;
            LinTrace.Info("attack.hit_count",
                $"{LinTrace.CommandId(command)} hits={motion._nativeHitCount} use_ug={motion._useUg}");
        }
    }

    internal static bool ReplacesHitVfx(AttackCommand command) =>
        Motions.TryGetValue(command, out var motion) && motion._replacesHitVfx;

    private bool IsFinalMultiHit() => _nativeHitCount > 1 && _command.Results.Count() + 1 >= _nativeHitCount;

    private bool ShouldUseUg(decimal hits)
    {
        if (_isAoe || !_command.IsSingleTargeted || _command.IsRandomlyTargeted ||
            hits <= 0 || !_target.IsAlive)
            return false;

        try
        {
            var combatState = _attacker.Entity.CombatState;
            var runState = _attacker.Entity.Player?.RunState ?? combatState?.RunState;
            if (combatState == null || runState == null)
                return false;

            decimal raw = (_command._calculatedDamageVar?.Calculate(_target) ?? _command._damagePerHit) * hits;
            decimal modified = Hook.ModifyDamage(
                runState,
                combatState,
                _target,
                _attacker.Entity,
                raw,
                _command.DamageProps,
                _command.ModelSource as CardModel,
                _command.CardPlay,
                ModifyDamageHookType.All,
                CardPreviewMode.None,
                out _);
            var settings = LinVisualSettings.Read();
            return Math.Max(0m, modified) > settings.UgTriggerDamage &&
                !LinAttackCooldowns.IsUgCoolingDown(settings.UgCooldownSeconds);
        }
        catch (Exception error)
        {
            Entry.Logger.Warn($"Lin UG damage estimate failed: {error.GetType().Name}");
            return false;
        }
    }

    private async Task RunVisual()
    {
        try
        {
            await PlayHit();
        }
        catch (Exception error)
        {
            Restore(recover: true);
            Entry.Logger.Warn($"Lin attack visual failed: {error.Message}");
        }
    }

    internal static bool CanReplaceAnimation(AttackCommand command, Creature attacker) =>
        command._shouldPlayAnimation &&
        !string.IsNullOrEmpty(command._attackerAnimName) &&
        (command._visualAttacker == null || ReferenceEquals(command._visualAttacker, attacker));

    private async Task PlayHit()
    {
        if (!CanPlay() || _room.GetCreatureNode(_target) is not { } targetNode)
        {
            return;
        }

        if (UsesUg)
        {
            await PlayUgHit(targetNode);
            return;
        }

        // U3 自己拥有完整的 ready -> close-combat -> play 链。
        // 不能先走下面的通用 attack_ready + player_move，否则会在蓄力前
        // 额外冲一次；后续 U3 的第二拍也会继承错误的前沿状态。
        bool usesU3 = UsesU3;
        var previous = _visuals.SingleAttack;
        if (usesU3)
        {
            if (_hits == 0)
            {
                TakePositionOwnership();
            }

            if (!IsCurrent())
            {
                return;
            }

            await PlayU3Hit();
            return;
        }

        bool chain = previous is { _hits: > 0, _returning: false, _usedU3: false, _usedUg: false } &&
            ReferenceEquals(previous._target, _target) &&
            (ReferenceEquals(previous, this) || (!_isAoe && !previous._isAoe));
        if (chain)
        {
            // Transfer ownership before waiting so the old command cannot start its return.
            _home = previous!._home;
            _nextUsesSecondClip = previous._nextUsesSecondClip;
            _visuals.SingleAttack = this;
            await previous._swingFinished;
        }
        else
        {
            if (_hits > 0)
            {
                return;
            }
            TakePositionOwnership();
            _attacker.SetAnimationTrigger(ReadyTrigger);
            var landing = targetNode.Visuals.GlobalPosition + LandingOffset;
            bool arrived = await _visuals.CloseCombatMotion.Move(
                _room, _attacker, this, () => IsCurrent(), landing, DashSeconds * _pace);
            if (!arrived || !IsCurrent())
            {
                Restore(recover: true);
                return;
            }
        }

        if (!IsCurrent())
        {
            Restore(recover: true);
            return;
        }

        if (!_isAoe && IsFinalMultiHit())
        {
            _usedU3 = true;
            _hits++;
            _u3 = new LinU3Attack(_command, _room, _attacker, _visuals, _target, () => HasLiveVisuals() && _visuals.SingleAttack == this);
            await _u3.PlayFinisher(MoveForU3);
            _swingFinished = _u3.Completion;
            return;
        }

        bool second;
        bool holdFull;
        if (_isAoe)
        {
            // 群体攻击逐段 1/2 交替：每段可能各自成一个 AttackCommand，所以计数挂在角色节点上；
            // 打到本轮段数上限就归零，下一张群体卡重新从攻击1开始。
            if (_visuals.AoeSwings >= (int)_nativeHitCount)
                _visuals.AoeSwings = 0;
            second = (_visuals.AoeSwings++ & 1) == 1;
            // 末段后面没有挥砍接走，按 motion_skip_slow 播满 —— 这就是「最后一段顿一下」。
            holdFull = _visuals.AoeSwings >= (int)_nativeHitCount;
        }
        else
        {
            second = _nextUsesSecondClip;
            _nextUsesSecondClip = !second;
            // 单体多段的末段已交给 U3 分支，走到这里的只有单段或中间段。
            holdFull = _nativeHitCount <= 1;
        }
        if (_hits == 0)
            LinAudio.RandomVoice(_attacker, "attack", 5, interrupt: false);
        _hits++;
        _attacker.SetAnimationTrigger(second ? SecondTrigger : FirstTrigger);
        LinAudio.Slash(_attacker, second);
        _swingFinished = WaitForSwing(second ? SecondClip : FirstClip, holdFull: holdFull);
        SpawnSwingEffect(_attacker, _visuals, second);
        if (_isAoe)
        {
            // 群体：这一刀的命中特效扇到每个存活敌人，与挥砍同帧起播。
            foreach (var opponent in Opponents())
                SpawnHitEffects(_room, opponent, second);
        }
        await Wait(ImpactSeconds);
    }

    private async Task BeginUgTimeline()
    {
        if (_ug != null || _hits > 0 || !CanPlay() || _room.GetCreatureNode(_target) == null)
            return;

        TakePositionOwnership();
        if (!IsCurrent())
            return;

        _usedUg = true;
        _ug = new LinUgAttack(_room, _attacker, _visuals, _target,
            () => HasLiveVisuals() && _visuals.SingleAttack == this);
        await _ug.Begin();
    }

    private void TakePositionOwnership()
    {
        _visuals.RestoreAttackPosition(recover: false);
        _home = _visuals.Position;
        _visuals.SingleAttack = this;
        ResetVisualAppearance(_visuals);
    }

    private async Task PlayUgHit(NCreature targetNode)
    {
        if (_ug == null)
            await BeginUgTimeline();
        if (_ug == null || !IsCurrent() || !GodotObject.IsInstanceValid(targetNode))
            return;

        await _ug.WaitForMergedDamageBeat();
        _hits++;
        _swingFinished = Task.CompletedTask;
    }

    private async Task PlayU3Hit()
    {
        // U3 的目标特效由自己的 play_target_f1/f2 提供；标记为特殊会话，
        // 让原生 WithHitVfxNode 不再补一层普通攻击火花。
        _usedU3 = true;
        _u3 ??= new LinU3Attack(_command, _room, _attacker, _visuals, _target,
            () => HasLiveVisuals() && _visuals.SingleAttack == this);

        int total = (int)_nativeHitCount;
        // 原版 u3_attack_play 一刀两段伤害（0ms / 333ms），所以每 2 个 STS2 段数对应一次播放。
        bool opensRound = _hits % 2 == 0;
        bool lastRound = (_hits / 2 + 1) * 2 >= total;
        bool hasSecondHit = _hits + 1 < total;
        if (opensRound)
            await _u3.OpenRound(first: _hits == 0, lastRound: lastRound,
                hasSecondHit: hasSecondHit, move: MoveForU3);
        else
            await _u3.WaitSecondBeat();

        _u3.TraceDamageReady(_hits + 1, _hits % 2 + 1);
        _hits++;
        // 段间绝不能挂长任务：最后一轮的「整条 + 收势」只在回位路径上等，
        // 否则第二刀会被拖到收势之后。
        _swingFinished = Task.CompletedTask;
    }

    private Node2D? PlayTargetEffects(Creature target)
    {
        if (_isAoe || _hits == 0 || _usedU3 || _usedUg || (!_isAoe && IsFinalMultiHit()) || !IsCurrent() ||
            _room.GetCreatureNode(target) is not { } node)
        {
            return null;
        }

        try
        {
            SpawnHitEffects(_room, node, second: !_nextUsesSecondClip);
        }
        catch (Exception error)
        {
            Entry.Logger.Warn($"Lin hit visual failed: {error.Message}");
        }
        return null;
    }

    internal static void SpawnSwingEffect(NCreature attacker, LinCreatureVisuals visuals, bool second, bool mirrorX = false) =>
        Spawn(visuals, $"{CfxRoot}/yisol_attack_play{(second ? 2 : 1)}.tscn",
            visuals.GlobalPosition, 0.95f, 0.6f * Math.Abs(attacker.Body.Scale.X), mirrorX: mirrorX);

    internal static void SpawnHitEffects(NCombatRoom room, NCreature target, bool second, bool mirrorX = false)
    {
        float rotation = second ? -40f : 150f;
        Spawn(room.CombatVfxContainer, $"{CfxRoot}/yisol_attack_play_target.tscn",
            target.VfxSpawnPosition, 1.5f, rotation: mirrorX ? -rotation : rotation, mirrorX: mirrorX);
        Spawn(room.BackCombatVfxContainer, $"{CfxRoot}/yisol_attack_play_target_bot_glow.tscn",
            target.GetBottomOfHitbox(), 0.55f);
    }

    private async Task MoveForU3(Vector2 landing)
    {
        await _visuals.CloseCombatMotion.Move(
            _room, _attacker, this, () => IsCurrent(), landing, DashSeconds * _pace);
    }

    private async Task WaitForSwing(string animation, bool holdFull = true)
    {
        var tree = _visuals.GetTree();
        double elapsed = 0;
        while (HasLiveVisuals() && elapsed < 3.0)
        {
            using (var track = _attacker.SpineAnimation.GetCurrentTrack())
            {
                if (track == null || track.GetAnimationName() != animation || track.IsComplete())
                {
                    return;
                }
                if (!holdFull && track.GetTrackTime() >= SwingCutSeconds)
                {
                    return;
                }
            }
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (HasLiveVisuals() && !tree.Paused)
            {
                elapsed += _visuals.GetProcessDeltaTime();
            }
        }
    }

    private async Task ReturnAfterSwing()
    {
        bool returned = false;
        try
        {
            if (_ug != null)
                await _ug.RecoveryTask;
            // 单体多段：等最后一轮整条播完 + 收势播完，再走回原位。
            if (_u3 != null)
                await _u3.RecoveryTask;
            await _swingFinished;
            if (!HasLiveVisuals() || _visuals.SingleAttack != this)
                return;

            _returning = true;
            if (!_usedUg)
                returned = await _visuals.CloseCombatMotion.Move(
                    _room, _attacker, this,
                    () => HasLiveVisuals() && _visuals.SingleAttack == this,
                    _home, ReturnSeconds * _pace, returning: true);
        }
        finally
        {
            Restore(recover: true, preserveAppearance: returned);
        }
    }

    internal void Restore(bool recover, bool preserveAppearance = false)
    {
        if (!GodotObject.IsInstanceValid(_visuals) || _visuals.SingleAttack != this)
        {
            return;
        }

        _visuals.SingleAttack = null;
        _visuals.CloseCombatMotion.Cancel(this);
        _u3?.ReleaseHitstop();
        _ug?.Cancel();
        _visuals.Position = _home;
        if (!preserveAppearance)
            ResetVisualAppearance(_visuals);
        if (!recover || !HasLiveVisuals())
            return;

        bool shouldRecoverUg = _usedUg &&
            _attacker.SpineAnimation.GetCurrentAnimationName() == LinUgAttack.Clip;
        if (shouldRecoverUg)
        {
            _attacker.SetAnimationTrigger(RecoverTrigger);
            return;
        }
        bool shouldRecoverU3 = _usedU3 &&
            _attacker.SpineAnimation.GetCurrentAnimationName() is LinU3Attack.ReadyClip or LinU3Attack.PlayClip;
        if (shouldRecoverU3)
        {
            _u3?.Recover(force: true);
            return;
        }
        if (_attacker.SpineAnimation.GetCurrentAnimationName()
            is "attack_ready" or FirstClip or SecondClip)
        {
            _attacker.SetAnimationTrigger(RecoverTrigger);
        }
    }

    private bool HasLiveVisuals() => GodotObject.IsInstanceValid(_visuals) && _visuals.IsInsideTree() &&
        ReferenceEquals(NCombatRoom.Instance, _room) && GodotObject.IsInstanceValid(_attacker) && _attacker.Entity.IsAlive;

    private bool CanPlay() => HasLiveVisuals() && _target.IsAlive;

    private bool IsCurrent() => CanPlay() && _visuals.SingleAttack == this;

    private Task Wait(float seconds) => Cmd.Wait(seconds * _pace);

    internal static void SpawnStepEffect(NCombatRoom room, CznCue phase, Vector2 position, bool mirrorX = false)
    {
        if (!YukiModSharedSettings.CombatEffectsEnabled || SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant)
            return;
        CznPresentation.TryPlayDashStepAt(phase, room.CombatVfxContainer, position, out _,
            new() { Volume = NonInteractiveMode.IsActive ? 0 : 0.55f * (float)LinVisualSettings.Read().SfxVolume }, mirrorX);
    }

    internal static void ResetVisualAppearance(Node2D visuals)
    {
        if (!GodotObject.IsInstanceValid(visuals))
            return;

        if (visuals is LinCreatureVisuals linVisuals)
        {
            linVisuals.CloseCombatMotion.CancelCurrent();
            var body = linVisuals.GetCurrentBody();
            var bodyModulate = body.Modulate;
            bodyModulate.A = 1f;
            body.Modulate = bodyModulate;
            return;
        }

        var modulate = visuals.Modulate;
        modulate.A = 1f;
        visuals.Modulate = modulate;
    }

    internal static Node2D? Spawn(CanvasItem parent, string path, Vector2 position, float lifetime,
        float scale = 1, float rotation = 0, bool startSpine = false, int zIndex = 0,
        Action<Node2D>? configure = null, bool mirrorX = false, bool parentLocal = false,
        cznlib.Warmup.CznScenePrewarmer.Playback? playback = null)
    {
        long started = Stopwatch.GetTimestamp();
        if (LinPresentationWarmup.Get<PackedScene>(path, playback) is not { } scene)
        {
            LinTrace.Info("vfx.missing", $"path={path}");
            LinPerformanceDiagnostics.Event("vfx.missing", $"path={path}");
            return null;
        }

        var effect = scene.Instantiate<Node2D>();
        double instantiateMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        effect.ZIndex = zIndex;
        var transform = new Transform2D(Mathf.DegToRad(rotation), new Vector2(mirrorX ? -scale : scale, scale), 0f, position);
        effect.Transform = parentLocal ? transform : parent.GetGlobalTransform().AffineInverse() * transform;
        configure?.Invoke(effect);
        parent.AddChild(effect);
        LinSpineGeometryCache.Attach(path, effect);
        double addMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (startSpine)
        {
            foreach (var sprite in effect.GetChildren().OfType<Node2D>())
            {
                if (sprite.GetClass() == "SpineSprite")
                {
                    LinRoomSpine.PlayPreview(sprite, loop: false);
                }
            }
        }
        double startupMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        LinTrace.Info("vfx.spawn",
            $"id={effect.GetInstanceId()} path={path} parent={parent.Name} " +
            $"x={position.X:F1} y={position.Y:F1} lifetime_s={lifetime:F3} " +
            $"scale={scale:F3} rotation={rotation:F1} mirror={mirrorX} z={zIndex}");
        LinPerformanceDiagnostics.RecordSpawn(path, started, instantiateMs,
            Math.Max(0, addMs - instantiateMs), Math.Max(0, startupMs - addMs));
        if (LinTrace.IsVfxDiagnosticsEnabled)
        {
            effect.TreeExiting += () => LinTrace.Info("vfx.exit",
                $"id={effect.GetInstanceId()} path={path}");
        }
        var cleanup = effect.CreateTween();
        cleanup.TweenInterval(lifetime);
        cleanup.TweenCallback(Callable.From(effect.QueueFree));
        return effect;
    }
}
