using Godot;
using System.Linq;
using lin.Audio;
using lin.Characters;
using lin.Diagnostics;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using STS2RitsuLib;

namespace lin.Vfx;

internal sealed class LinSkillVisual(CardPlay cardPlay, NCombatRoom room, NCreature actor, LinCreatureVisuals visuals)
{
    internal const string U2ReadyTrigger = "LinU2Ready";
    internal const string U2PlayTrigger = "LinU2Play";
    internal const string U2ReadyClip = "u2_defense_ready";
    internal const string U2PlayClip = "u2_defense_play";
    internal const string DefenseReadyTrigger = "LinDefenseReady";
    internal const string DefensePlayTrigger = "LinDefensePlay";
    internal const string DefenseReadyClip = "defense_ready";
    internal const string DefensePlayClip = "defense_play";
    // cure_ready / cure_play：0.467s + 0.967s，HIT(action) 在 play 段第 0 帧，特效是 yisol_debuff_play 组。
    // 现在这条轴只给「罕见（Uncommon）能力牌」用；技能卡的对敌口位改走 debuff 轴。
    internal const string CureReadyTrigger = "LinCureReady";
    internal const string CurePlayTrigger = "LinCurePlay";
    internal const string CureReadyClip = "cure_ready";
    internal const string CurePlayClip = "cure_play";
    internal const float CureReadySec = 0.4667f;
    private const int StrongShieldThreshold = 20;
    private const float U2ActionTime = 0.4f;
    // se_1001006_normal_casting.wav 自带 244ms 前导静音（同目录其它 SE 实测都是 0ms）。
    // 原版这条 SE 属于卡牌演出的时间轴：立绘 card_casting（0.467s）播一半 ≈0.233s 起播，
    // 加上这 244ms 静音，听得见的那一下正好落在 play 段开头、与 yisol_job_defense_play 起播重合。
    // 所以这里在 ready 尾巴前 244ms 调用，让"听感"对上特效，而不是让"调用时刻"对上。
    private const float CastSfxLeadIn = 0.244f;
    private const float EffectSeconds = 1.3f;
    private const float ParticleTailSeconds = 1.45f;
    private const string U2Effect = $"{Entry.ResPath}/scenes/vfx/czn_1018/u2_defense/yisol_job_defense_play.tscn";
    private const string ShieldRoot = $"{Entry.ResPath}/scenes/vfx/common";
    // cure_play 引用的两个 CFX：本体挂角色(ATTACH)、脚底光挂世界坐标(POSITION, offset 20,0)。
    private const string CureRoot = $"{Entry.ResPath}/scenes/vfx/czn_1018/cure";
    private const string CureBodyEffect = $"{CureRoot}/yisol_debuff_play.tscn";
    private const string CureGlowEffect = $"{CureRoot}/yisol_debuff_play_bot_glow.tscn";
    private const float CureEffectSeconds = 0.7f;
    private static readonly Vector2 CureGlowOffset = new(20f, 0f);

    // debuff 轴：CZN 里"对敌/对友释放的技能卡"的原生动作，取代 cure 占住这条槽位。
    // debuff_ready 466.7ms；HIT(action) 在 debuff_play 的 500ms（cure_play 是 0ms）。
    internal const string DebuffReadyTrigger = "LinDebuffReady";
    internal const string DebuffPlayTrigger = "LinDebuffPlay";
    internal const string DebuffReadyClip = "debuff_ready";
    internal const string DebuffPlayClip = "debuff_play";
    internal const float DebuffReadySec = 0.4667f;
    internal const float DebuffHitSec = 0.5f;
    private const float DebuffSelfGlowSeconds = 0.7f;
    // 目标侧三层的原始窗口来自 srmd（wait_until_end 的静态时长），与骨架最长 clip 一致。
    private const float DebuffTargetGlowSeconds = 1.2f;      // 骨骼 1.1333s
    private const float DebuffTargetSeconds = 1.05f;         // 骨骼 1.0s
    private const float DebuffTargetActionSeconds = 1.8f;    // 骨骼 1.1333s + 粒子尾段
    private const float DebuffTargetActionWindow = 1.1333f;  // 到点停发射，尾段自然消散
    private const string DebuffTargetRoot = $"{Entry.ResPath}/scenes/vfx/czn_1018/debuff_target";
    private static readonly Vector2 DebuffGlowOffset = new(20f, 0f);

    private readonly CardPlay _cardPlay = cardPlay;
    private readonly bool _gainsBlock = cardPlay.Card.GainsBlock;
    private readonly bool _targetsOther = TargetsOther(cardPlay.Card.TargetType);
    private readonly HashSet<Creature> _shielded = [];
    private CombatHistory? _history;

    // 对敌 / 对友的技能卡走 debuff_*；Self / None 仍走 u2_defense_*。
    private static bool TargetsOther(TargetType target) => target is
        TargetType.AnyEnemy or TargetType.AllEnemies or TargetType.RandomEnemy or
        TargetType.AnyPlayer or TargetType.AnyAlly or TargetType.AllAllies;

    // 能力牌按稀有度分两条轴：罕见走这条 cure 轴，稀有/先古仍是 LinU4Buff 的 u4 轴。
    internal static bool UsesCureAxis(CardModel card) =>
        card is { Type: CardType.Power, Rarity: CardRarity.Uncommon };

    private static bool UsesTimeline(CardModel card) =>
        card.Type == CardType.Skill || UsesCureAxis(card);

    internal static LinSkillVisual? TryCreate(CardPlay play)
    {
        if (!play.IsFirstInSeries ||
            !UsesTimeline(play.Card) ||
            CombatManager.Instance.IsOverOrEnding ||
            SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant ||
            NCombatRoom.Instance is not { } room ||
            room.GetCreatureNode(play.Card.Owner.Creature) is not
                { Visuals: LinCreatureVisuals visuals, HasSpineAnimation: true, Entity.IsAlive: true } actor)
        {
            return null;
        }

        return new LinSkillVisual(play, room, actor, visuals);
    }

    internal static bool OwnsCastAnimation(NCreature actor) =>
        actor.Visuals is LinCreatureVisuals { SkillVisual: not null } &&
        actor.SpineAnimation.GetCurrentAnimationName() is
            U2ReadyClip or U2PlayClip or DefenseReadyClip or DefensePlayClip or
            CureReadyClip or CurePlayClip or DebuffReadyClip or DebuffPlayClip;

    // 卡牌自带的 TriggerAnim("Cast") 等待会和本时间轴并发，必须对齐到同一条轴的真实动作点，
    // 否则两边收尾时刻不一致，数值结算就会早于或晚于特效。返回 null 表示这条轴不接管等待。
    internal static float? CastWaitFor(NCreature actor)
    {
        if (actor.Visuals is not LinCreatureVisuals { SkillVisual: not null })
            return null;

        return actor.SpineAnimation.GetCurrentAnimationName() switch
        {
            // cure_play 的 HIT(action) 在 0ms：等到 cure_ready 播完即可结算。
            CureReadyClip or CurePlayClip => CureReadySec,
            // debuff_play 的 HIT(action) 在 500ms：结算必须落在出招中段。
            DebuffReadyClip or DebuffPlayClip => DebuffReadySec + DebuffHitSec,
            _ => null,
        };
    }

    internal static bool ReplacesBlockVfx(CardPlay play, Creature receiver)
    {
        if (NCombatRoom.Instance is not { } room ||
            room.GetCreatureNode(play.Card.Owner.Creature)?.Visuals is not
                LinCreatureVisuals { SkillVisual: { _history: not null } skill } ||
            !ReferenceEquals(skill._cardPlay, play) ||
            room.GetCreatureNode(receiver)?.Visuals == null)
        {
            return false;
        }

        return ResourceLoader.Exists($"{ShieldRoot}/{ShieldName(receiver.Block)}.tscn");
    }

    private static string ShieldName(int heldBlock) =>
        heldBlock > StrongShieldThreshold ? "system_buff_shield_strong" : "system_buff_shield";

    internal static void OnCardPlayed(CardPlayedEvent evt)
    {
        if (NCombatRoom.Instance?.GetCreatureNode(evt.CardPlay.Card.Owner.Creature)?.Visuals
                is LinCreatureVisuals { SkillVisual: { } active } && ReferenceEquals(evt.CardPlay, active._cardPlay))
        {
            LinTrace.Info("skill.end", LinTrace.Card(evt.CardPlay.Card));
            active.Clear();
        }
    }

    internal async Task PlayToActionBeat()
    {
        if (!HasActor())
            return;

        visuals.SkillVisual?.Clear();
        visuals.SkillVisual = this;
        LinPerformanceDiagnostics.MarkOperation("skill.timeline");
        LinTrace.Info("skill.begin",
            $"{LinTrace.Card(_cardPlay.Card)} target={_cardPlay.Target?.Name ?? "none"} " +
            $"gains_block={_gainsBlock} targets_other={_targetsOther}");
        bool reachedAction = false;
        try
        {
            visuals.RestoreAttackPosition(recover: false);
            // 罕见能力牌整条走 cure_*；技能卡的对敌 / 对友槽位改走 debuff_*，两者都不能先起 u2 的 ready。
            if (UsesCureAxis(_cardPlay.Card))
            {
                LinTrace.Info("skill.axis", $"{LinTrace.Card(_cardPlay.Card)} axis=cure");
                reachedAction = await PlayCure();
                return;
            }
            if (!_gainsBlock && _targetsOther)
            {
                LinTrace.Info("skill.axis", $"{LinTrace.Card(_cardPlay.Card)} axis=debuff");
                reachedAction = await PlayDebuff();
                return;
            }

            actor.SetAnimationTrigger(_gainsBlock ? DefenseReadyTrigger : U2ReadyTrigger);
            // 施法音在 ready 尾巴前 CastSfxLeadIn 出声，补偿 wav 自带的前导静音（见常量注释）。
            if (!_gainsBlock && await WaitForTrackTail(U2ReadyClip, CastSfxLeadIn))
                LinAudio.Effect(actor, "se_1001006_normal_casting");
            if (!await WaitForTrack(_gainsBlock ? DefenseReadyClip : U2ReadyClip))
                return;

            if (_gainsBlock)
            {
                LinTrace.Info("skill.axis", $"{LinTrace.Card(_cardPlay.Card)} axis=defense");
                actor.SetAnimationTrigger(DefensePlayTrigger);
                LinAudio.RandomVoice(actor, "defense", 2);
                _history = CombatManager.Instance.History;
                _history.Changed += OnHistoryChanged;
                visuals.TreeExiting += Clear;
                reachedAction = true;
                return;
            }

            actor.SetAnimationTrigger(U2PlayTrigger);
            LinTrace.Info("skill.axis", $"{LinTrace.Card(_cardPlay.Card)} axis=u2");
            LinAudio.Voice(actor, "skill_u2_01");
            SpawnU2Effect();
            reachedAction = await WaitForTrack(U2PlayClip, U2ActionTime);
        }
        catch (Exception error)
        {
            LinTrace.Info("skill.error",
                $"{LinTrace.Card(_cardPlay.Card)} message={error.Message.Replace('"', '\'')}");
            Entry.Logger.Warn($"Lin skill visual failed: {error.Message}");
        }
        finally
        {
            if (!reachedAction)
                Clear();
        }
    }

    private void SpawnU2Effect()
    {
        var effect = LinSingleAttack.Spawn(visuals, U2Effect, visuals.GlobalPosition,
            EffectSeconds + ParticleTailSeconds, scale: 0.6f);
        if (effect == null)
            return;

        var stopEmission = effect.CreateTween();
        stopEmission.TweenInterval(EffectSeconds);
        stopEmission.TweenCallback(Callable.From(() => effect.Call("stop")));
    }

    // cure_ready → cure_play →（状态机排队 b_idle_to_idle → idle）。
    // 特效与 SE 都压在第 0 帧：srmd 里两个 EFFECT 的 delay 是 0，HIT(action) 也在 0ms。
    private async Task<bool> PlayCure()
    {
        actor.SetAnimationTrigger(CureReadyTrigger);
        if (!await WaitForTrack(CureReadyClip))
            return false;

        actor.SetAnimationTrigger(CurePlayTrigger);
        LinAudio.Effect(actor, "se_yisol_debuff");
        SpawnCureEffects();
        return await WaitForTrack(CurePlayClip, 0f);
    }

    // yisol_debuff_play = SELF/ATTACH（跟着角色），yisol_debuff_play_bot_glow = SELF/POSITION
    // 且 offset (20,0)（贴脚底、走世界层），与 CFX 里的挂点语义一致。
    private void SpawnCureEffects()
    {
        LinSingleAttack.Spawn(visuals, CureBodyEffect, visuals.GlobalPosition, CureEffectSeconds, scale: 0.6f);
        LinSingleAttack.Spawn(room.BackCombatVfxContainer, CureGlowEffect,
            actor.GetBottomOfHitbox() + CureGlowOffset, CureEffectSeconds, scale: 0.6f);
    }

    // debuff_ready → debuff_play →（状态机排队 b_idle_to_idle → idle）。
    // srmd 里 5 个 EFFECT 的 delay 都是 0、wait_until_end 都是 true；HIT(action) 在 debuff_play 的 500ms，
    // 所以数值结算跟着停在出招中段，而不是像 cure 那样压在第 0 帧。
    private async Task<bool> PlayDebuff()
    {
        actor.SetAnimationTrigger(DebuffReadyTrigger);
        if (!await WaitForTrack(DebuffReadyClip))
            return false;

        actor.SetAnimationTrigger(DebuffPlayTrigger);
        LinAudio.Effect(actor, "se_yisol_debuff");
        SpawnDebuffEffects();
        return await WaitForTrack(DebuffPlayClip, DebuffHitSec);
    }

    // 自身侧两层与 cure 是同一个 CFX、同参数（ATTACH 跟角色 / 脚底光 POSITION +20,0）；
    // 目标侧三层挂在实际受击目标上，scale 取 srmd 的 0.5。
    private void SpawnDebuffEffects()
    {
        LinSingleAttack.Spawn(visuals, CureBodyEffect, visuals.GlobalPosition,
            DebuffSelfGlowSeconds, scale: 0.6f);
        LinSingleAttack.Spawn(room.BackCombatVfxContainer, CureGlowEffect,
            actor.GetBottomOfHitbox() + DebuffGlowOffset, DebuffSelfGlowSeconds, scale: 0.6f);

        foreach (var target in TargetNodes())
        {
            LinSingleAttack.Spawn(room.BackCombatVfxContainer, $"{DebuffTargetRoot}/yisol_debuff_target_bot_glow.tscn",
                target.GetBottomOfHitbox(), DebuffTargetGlowSeconds, scale: 0.5f);
            LinSingleAttack.Spawn(room.CombatVfxContainer, $"{DebuffTargetRoot}/yisol_debuff_play_target.tscn",
                target.VfxSpawnPosition, DebuffTargetSeconds, scale: 0.5f);
            if (LinSingleAttack.Spawn(room.CombatVfxContainer,
                    $"{DebuffTargetRoot}/yisol_debuff_play_target_action.tscn",
                    target.VfxSpawnPosition, DebuffTargetActionSeconds, scale: 0.5f) is { } action)
            {
                StopAfter(action, DebuffTargetActionWindow);
            }
        }
    }

    // 单体卡用 play.Target；全体卡（Target 为 null）铺到对应阵营的每个存活单位上。
    private IEnumerable<NCreature> TargetNodes()
    {
        if (_cardPlay.Target is { } single && room.GetCreatureNode(single) is { } node)
            return [node];

        bool allies = _cardPlay.Card.TargetType is TargetType.AnyAlly or TargetType.AllAllies;
        var side = actor.Entity.Side;
        return room.CreatureNodes.Where(candidate =>
            candidate.Entity.IsAlive && (candidate.Entity.Side == side) == allies &&
            !ReferenceEquals(candidate.Entity, actor.Entity));
    }

    private static void StopAfter(Node2D effect, float seconds)
    {
        var tween = effect.CreateTween();
        tween.TweenInterval(seconds);
        tween.TweenCallback(Callable.From(() => effect.Call("stop")));
    }

    private void OnHistoryChanged()
    {
        if (!HasActor() || _history?.Entries.LastOrDefault() is not BlockGainedEntry { Amount: > 0 } block ||
            !ReferenceEquals(block.CardPlay, _cardPlay) || !_shielded.Add(block.Receiver) ||
            room.GetCreatureNode(block.Receiver)?.Visuals is not { } recipient)
        {
            return;
        }

        try
        {
            // CombatHistory writes this entry immediately after the modified block gain.
            int blockBeforeGain = block.Receiver.Block - block.Amount;
            bool strong = blockBeforeGain > StrongShieldThreshold;
            string scene = ShieldName(blockBeforeGain);
            var shield = LinSingleAttack.Spawn(recipient, $"{ShieldRoot}/{scene}.tscn",
                recipient.GlobalPosition, strong ? 1.15f : 1.3f);
            if (shield != null)
            {
                LinAudio.Common(recipient, "system_buff_shield");
                PlayShieldLayers(shield);
            }
        }
        catch (Exception error)
        {
            Entry.Logger.Warn($"Lin shield visual failed: {error.Message}");
        }
    }

    private static void PlayShieldLayers(Node2D shield)
    {
        foreach (var layer in shield.GetChildren())
        {
            if (layer is Node2D spine && layer.GetClass() == "SpineSprite")
            {
                LinRoomSpine.PlayPreview(spine, loop: false, timeScale: layer.GetMeta("arabella_time_scale", 1f).AsSingle());
            }
            else if (layer is GpuParticles2D particles)
            {
                float delay = layer.GetMeta("arabella_cfx_delay_ms", 0f).AsSingle() / 1000f;
                if (delay > 0f)
                {
                    var tween = shield.CreateTween();
                    tween.TweenInterval(delay);
                    tween.TweenCallback(Callable.From(() => StartParticles(particles)));
                }
                else
                {
                    StartParticles(particles);
                }
            }
        }
    }

    private static void StartParticles(GpuParticles2D particles)
    {
        particles.Restart();
        particles.Emitting = true;
    }

    // 等到当前 clip 播到「结尾前 leadSeconds」的那一刻（同样按轨道时间，不按墙钟）。
    private async Task<bool> WaitForTrackTail(string clip, float leadSeconds)
    {
        var tree = visuals.GetTree();
        double elapsed = 0;
        while (HasActor() && ReferenceEquals(visuals.SkillVisual, this) && elapsed < 2)
        {
            using (var track = actor.SpineAnimation.GetCurrentTrack())
            {
                if (track == null || track.GetAnimationName() != clip)
                    return false;
                if (track.GetTrackTime() >= track.GetAnimationEnd() - leadSeconds)
                    return true;
            }
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (HasActor() && !tree.Paused)
                elapsed += visuals.GetProcessDeltaTime();
        }
        return false;
    }

    private async Task<bool> WaitForTrack(string clip, float? beat = null)
    {
        var tree = visuals.GetTree();
        double elapsed = 0;
        while (HasActor() && ReferenceEquals(visuals.SkillVisual, this) && elapsed < 2)
        {
            using (var track = actor.SpineAnimation.GetCurrentTrack())
            {
                if (track == null || track.GetAnimationName() != clip)
                    return false;
                if (beat.HasValue ? track.GetTrackTime() >= beat.Value : track.IsComplete())
                    return true;
            }
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (HasActor() && !tree.Paused)
                elapsed += visuals.GetProcessDeltaTime();
        }
        return false;
    }

    private bool HasActor() => GodotObject.IsInstanceValid(visuals) && visuals.IsInsideTree() &&
        ReferenceEquals(NCombatRoom.Instance, room) && !CombatManager.Instance.IsOverOrEnding &&
        actor.Entity.IsAlive;

    private void Clear()
    {
        if (_history != null)
        {
            _history.Changed -= OnHistoryChanged;
            _history = null;
            if (GodotObject.IsInstanceValid(visuals))
                visuals.TreeExiting -= Clear;
        }
        if (GodotObject.IsInstanceValid(visuals) && ReferenceEquals(visuals.SkillVisual, this))
            visuals.SkillVisual = null;
    }
}
