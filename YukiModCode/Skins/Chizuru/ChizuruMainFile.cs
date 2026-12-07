using System;
using chizuruCharacter.chizuruCharacterCode.Character;
using chizuruCharacter.chizuruCharacterCode.Patches;
using chizuruCharacter.chizuruCharacterCode.Services;
using chizuruCharacter.chizuruCharacterCode.Timeline;
using chizuruCharacter.chizuruCharacterCode.Vfx;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using STS2RitsuLib;
using Logger = MegaCrit.Sts2.Core.Logging.Logger;

namespace chizuruCharacter;

/// <summary>
/// Built-in Chizuru skin initializer hosted inside YukiMod.
/// Uses YukiMod's own settings directly (does not register or override any RitsuLib settings page).
/// </summary>
public static class ChizuruMainFile
{
    public const string ModId = "chizuruCharacter";
    public const string HostModId = YukiMod.MainFile.ModId;

    public static readonly Logger Logger = new(ModId, LogType.Generic);

    private static bool _initialized;

    public static void Initialize()
    {
        if (_initialized)
            return;
        _initialized = true;

        ChizuruSkin.RegisterWithYukiMod();

        // 仅在千鹤皮肤激活时响应战斗生命周期（清理状态、预热 VFX、背身立绘、播放胜利姿态）
        RitsuLibFramework.SubscribeLifecycle<CombatStartingEvent>(evt =>
        {
            var me = LocalContext.GetMe(evt.RunState);
            if (ChizuruSkin.IsActiveFor(me))
            {
                ChizuruSkin.EnsurePreloaded();
                ChizuruCharacterHoverEffect.NotifyCombatEnded();
                ChizuruAnimationCoordinator.OnCombatEnd();
                ChizuruBattleReady.OnCombatStarting(evt);
            }
        });

        RitsuLibFramework.SubscribeLifecycle<CardPlayingEvent>(ChizuruBattleReady.OnCardPlaying);

        RitsuLibFramework.SubscribeLifecycle<CombatVictoryEvent>(evt =>
        {
            var me = LocalContext.GetMe(evt.RunState);
            if (me == null || !ChizuruSkin.IsActiveFor(me))
                return;

            ChizuruCharacterHoverEffect.NotifyCombatEnded();
            ChizuruBattleReady.OnCombatEnded();
            if (NCombatRoom.Instance?.GetCreatureNode(me.Creature) is { Visuals: ChizuruCreatureVisuals } actor)
            {
                DeferVictory(actor);
            }
        });

        RitsuLibFramework.SubscribeLifecycle<CreatureDiedEvent>(evt =>
        {
            if (evt.WasRemovalPrevented || !evt.Creature.IsPlayer || !LocalContext.IsMe(evt.Creature))
                return;
            if (!ChizuruSkin.IsActiveFor(evt.Creature))
                return;

            ChizuruCharacterHoverEffect.NotifyCombatEnded();
            ChizuruBattleReady.OnCombatEnded();
            ChizuruAnimationCoordinator.OnCombatEnd();
        });

        RitsuLibFramework.SubscribeLifecycle<CombatEndedEvent>(_ =>
        {
            if (ChizuruSkin.IsActiveSkin())
            {
                ChizuruCharacterHoverEffect.NotifyCombatEnded();
                ChizuruBattleReady.OnCombatEnded();
                ChizuruAnimationCoordinator.OnCombatEnd();
            }
        });

        Logger.Info("Chizuru (CZN 1060) initialized as a built-in YukiMod optional skin.");
    }

    private static void DeferVictory(NCreature actor)
    {
        if (actor.GetTree() is not { } tree)
            return;

        ulong deadline = Time.GetTicksMsec() + 4500;
        void Poll()
        {
            if (GodotObject.IsInstanceValid(actor) && Time.GetTicksMsec() < deadline &&
                (ChizuruAnimationCoordinator.IsAttackPlaying || ChizuruAnimationCoordinator.IsSkillPlaying || UxTimeline.UxTimelineActive))
            {
                return;
            }

            tree.ProcessFrame -= Poll;
            if (GodotObject.IsInstanceValid(actor) && actor.Entity.IsAlive)
            {
                actor.SetAnimationTrigger("Victory");
            }
        }

        tree.ProcessFrame += Poll;
    }
}
