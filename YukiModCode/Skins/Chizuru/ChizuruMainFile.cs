using System;
using System.Linq;
using chizuruCharacter.chizuruCharacterCode.Character;
using chizuruCharacter.chizuruCharacterCode.Patches;
using chizuruCharacter.chizuruCharacterCode.Services;
using chizuruCharacter.chizuruCharacterCode.Timeline;
using chizuruCharacter.chizuruCharacterCode.Vfx;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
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
            ChizuruAnimationCoordinator.OnCombatEnd();
            var me = LocalContext.GetMe(evt.RunState);
            if (ChizuruSkin.IsActiveFor(me))
            {
                ChizuruSkin.EnsurePreloaded();
                ChizuruCharacterHoverEffect.NotifyCombatEnded();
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
            if (evt.WasRemovalPrevented || !evt.Creature.IsPlayer)
                return;
            if (NCombatRoom.Instance?.GetCreatureNode(evt.Creature) is { } node)
                ChizuruAnimationCoordinator.Find(node)?.Detach();
            if (!LocalContext.IsMe(evt.Creature) || !ChizuruSkin.IsActiveFor(evt.Creature))
                return;

            ChizuruCharacterHoverEffect.NotifyCombatEnded();
            ChizuruBattleReady.OnCombatEnded();
        });

        RitsuLibFramework.SubscribeLifecycle<CombatEndedEvent>(_ =>
        {
            if (ChizuruSkin.IsActiveSkin())
            {
                ChizuruCharacterHoverEffect.NotifyCombatEnded();
                ChizuruBattleReady.OnCombatEnded();
            }
            ChizuruAnimationCoordinator.OnCombatEnd();
        });

        RitsuLibFramework.SubscribeLifecycle<MainMenuReadyEvent>(_ =>
        {
            ChizuruSkin.ReleaseRunCaches();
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
            if (ChizuruAnimationCoordinator.Live(actor) && Time.GetTicksMsec() < deadline &&
                ChizuruAnimationCoordinator.IsPlaying(actor))
            {
                return;
            }

            tree.ProcessFrame -= Poll;
            if (ChizuruAnimationCoordinator.Live(actor) && NCombatRoom.Instance?.GetCreatureNode(actor.Entity) == actor)
            {
                actor.SetAnimationTrigger("Victory");
            }
        }

        tree.ProcessFrame += Poll;
    }
}

/// <summary>
/// 选好千鹤皮肤真正进入一局生成地图时，启动非阻塞后台分帧预热，
/// 并在本局退出时自动释放缓存（避免启动游戏/选人界面卡顿与移动端内存常驻）。
/// </summary>
[HarmonyPatch(typeof(RunManager), nameof(RunManager.GenerateMap))]
internal static class ChizuruMapWarmupPatch
{
    private static void Postfix(RunManager __instance)
    {
        if (NRun.Instance is { } run &&
            __instance.State?.Players.Any(p => ChizuruSkin.IsActiveFor(p)) == true)
        {
            ChizuruSkin.EnsurePreloaded(run);
        }
    }
}
