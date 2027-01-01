using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using chizuruCharacter.chizuruCharacterCode.Patches;
using chizuruCharacter.chizuruCharacterCode.Services;
using chizuruCharacter.chizuruCharacterCode.Timeline;
using chizuruCharacter.chizuruCharacterCode.Vfx;
using chizuruCharacter.chizuruCharacterCode.Vfx.Builders;
using cznlib.Runtime;
using Godot;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using YukiMod.YukiModCode.Mechanics.Settings;
using YukiMod.YukiModCode.Mechanics.Skins;

namespace chizuruCharacter.chizuruCharacterCode.Character;

internal static class ChizuruSkin
{
    internal const string SkinId = "chizuru";
    internal const string CombatScenePath = "res://YukiMod/skins/chizuru/scenes/character/chizuruCharacter.tscn";
    internal const string CharacterSelectBgPath = "res://YukiMod/skins/chizuru/scenes/char_select/char_select.tscn";
    private const string MerchantAnimPath = "res://YukiMod/skins/chizuru/scenes/merchant/merchant.tscn";
    private const string RestSiteAnimPath = "res://YukiMod/skins/chizuru/scenes/rest_site/rest_site.tscn";
    private const string IconPath = "res://YukiMod/skins/chizuru/scenes/ui/character_icons/chizuruCharacter_icon.tscn";
    private const string IconTexturePath = "res://YukiMod/skins/chizuru/images/charui/character_icon.png";
    private const string MapMarkerPath = "res://YukiMod/skins/chizuru/images/charui/character_icon.png";

    private static bool _portraitScheduled;
    private static Node? _trackedRunOwner;

    internal static bool IsActiveSkin() =>
        string.Equals(YukiSkinRegistry.ActiveSkin.Id, SkinId, StringComparison.OrdinalIgnoreCase);

    internal static bool IsActiveFor(CharacterModel? character) =>
        character != null && string.Equals(character.VisualsPath, CombatScenePath, StringComparison.OrdinalIgnoreCase);

    internal static bool IsActiveFor(Player? player)
    {
        if (player == null)
            return false;

        if (NCombatRoom.Instance?.GetCreatureNode(player.Creature)?.Visuals is ChizuruCreatureVisuals)
            return true;

        return IsActiveFor(player.Character);
    }

    internal static bool IsActiveFor(Creature? creature)
    {
        if (creature == null || !creature.IsPlayer)
            return false;

        if (NCombatRoom.Instance?.GetCreatureNode(creature)?.Visuals is ChizuruCreatureVisuals)
            return true;

        return IsActiveFor(creature.Player);
    }

    internal static void EnsurePreloaded(Node? runOwner = null)
    {
        TrackRunExit(runOwner ?? NRun.Instance);

        try
        {
            if (!VfxConfigRegistry.IsLoaded)
            {
                VfxConfigRegistry.LoadAllConfigs();
            }
            if (!cznlib.Warmup.CznWarmup.Enabled) return;
            if (!_portraitScheduled && YukiModSharedSettings.BattleReadyOverlayEnabled)
            {
                ChizuruBattleReady.Preload();
                _portraitScheduled = true;
            }
            if (YukiModSharedSettings.CombatEffectsEnabled)
                VfxPreloader.SchedulePreloadAll();
        }
        catch (Exception ex)
        {
            ChizuruMainFile.Logger.Warn($"[ChizuruSkin] Lazy preload failed: {ex.Message}");
        }
    }

    internal static void ReleaseRunCaches()
    {
        DetachRunExit();
        _portraitScheduled = false;

        try
        {
            ChizuruAnimationCoordinator.OnCombatEnd();
            VfxPreloader.ClearCache();
            CompositeVfxBuilder.ClearCache();
            ParticleSceneBuilder.ClearCache();
            ChizuruBattleReady.ClearCache();
            ChizuruAttackAnimator.ClearCachedAssets();
            ChizuruSkillAnimator.ClearCachedAssets();
            ChizuruPowerAnimator.ClearCachedAssets();
            ChizuruCharacterHoverEffect.ClearCachedAssets();
            DemonHuntTimeline.ClearCachedAssets();
            UxTimeline.ClearCachedAssets();
        }
        catch (Exception ex)
        {
            ChizuruMainFile.Logger.Warn($"[ChizuruSkin] ReleaseRunCaches failed: {ex.Message}");
        }
    }

    private static void TrackRunExit(Node? runOwner)
    {
        if (runOwner == null || !GodotObject.IsInstanceValid(runOwner))
            return;

        if (ReferenceEquals(_trackedRunOwner, runOwner))
            return;

        DetachRunExit();
        _trackedRunOwner = runOwner;
        runOwner.TreeExiting += OnTrackedRunExiting;
    }

    private static void DetachRunExit()
    {
        if (_trackedRunOwner != null)
        {
            if (GodotObject.IsInstanceValid(_trackedRunOwner))
                _trackedRunOwner.TreeExiting -= OnTrackedRunExiting;
            _trackedRunOwner = null;
        }
    }

    private static void OnTrackedRunExiting()
    {
        _trackedRunOwner = null;
        ReleaseRunCaches();
    }

    internal static void RegisterWithYukiMod()
    {
        YukiSkinRegistry.ActiveSkinChanged += skin =>
        {
            if (skin.Id == SkinId) return;
            // Leave live actors and their callbacks alone until combat ends.
            _portraitScheduled = false;
            VfxPreloader.ClearCache();
            ChizuruBattleReady.ClearCache();
            CznRuntime.ReleaseRunScenes("res://YukiMod/skins/chizuru/");
        };
        YukiSkinRegistry.RegisterSkin(new YukiSkinDefinition
        {
            Id = SkinId,
            DisplayName = "千鹤",
            VisualsPath = CombatScenePath,
            MerchantAnimPath = MerchantAnimPath,
            RestSiteAnimPath = RestSiteAnimPath,
            CharacterSelectBgPath = CharacterSelectBgPath,
            IconPath = IconPath,
            IconTexturePath = IconTexturePath,
            MapMarkerPath = MapMarkerPath,
            UsesCustomCombatRuntime = true,
            UsesCustomAudio = true,
            CreateAnimator = CreateAnimator,
            PlayUgAsync = PlayCardUgAsync,
            PlayUxAsync = PlayCardUxAsync,
            OnSelectBgHidden = StopSelectBgFeedback,
            // 不在启动/选人界面切换皮肤时提前加载战斗 VFX，改为进局（GenerateMap / 进战斗）再后台分帧预热。
            OnPreloadCombat = () => EnsurePreloaded(),
        });
    }

    internal static CreatureAnimator CreateAnimator(MegaSprite controller)
    {
        // 入场: enter_play -> enter_end -> idle
        AnimState enter = new("enter_play");
        AnimState enterEnd = new("enter_end");
        AnimState idle = new("idle", isLooping: true);
        enter.NextState = enterEnd;
        enterEnd.NextState = idle;

        // 攻击: attack_ready -> attack_play1 -> attack_end -> idle
        AnimState attackReady = new("attack_ready");
        AnimState attackPlay = new("attack_play1");
        AnimState attackEnd = new("attack_end");
        attackReady.NextState = attackPlay;
        attackPlay.NextState = attackEnd;
        attackEnd.NextState = idle;

        // 施法: buff_ready -> buff_play -> idle
        AnimState castReady = new("buff_ready");
        AnimState castPlay = new("buff_play");
        castReady.NextState = castPlay;
        castPlay.NextState = idle;

        // 防御: defense_ready -> defense_play -> idle
        AnimState defenseReady = new("defense_ready");
        AnimState defensePlay = new("defense_play");
        defenseReady.NextState = defensePlay;
        defensePlay.NextState = idle;

        // 受击: hit -> idle
        AnimState hit = new("hit");
        hit.NextState = idle;

        // 死亡: death_ready -> death
        AnimState deathReady = new("death_ready");
        AnimState dead = new("death");
        deathReady.NextState = dead;

        // 眩晕/虚弱
        AnimState groggy = new("groggy", isLooping: true);

        // 胜利: victory_ready -> victory (loop)
        AnimState victoryReady = new("victory_ready");
        AnimState victory = new("victory", isLooping: true);
        victoryReady.NextState = victory;

        CreatureAnimator animator = new(enter, controller);
        animator.AddAnyState("Idle", idle);
        animator.AddAnyState("Dead", deathReady);
        animator.AddAnyState("Hit", hit);
        animator.AddAnyState("Attack", attackReady);
        animator.AddAnyState("Cast", castReady);
        animator.AddAnyState("Relaxed", groggy);
        animator.AddAnyState("Victory", victoryReady);
        animator.AddAnyState("Revive", idle);

        return animator;
    }

    internal static async Task PlayCardUgAsync(
        Creature caster,
        IReadOnlyList<Creature> targets,
        Func<bool, Task> onHit)
    {
        if (SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant ||
            NCombatRoom.Instance is not { } room ||
            room.GetCreatureNode(caster) is not { Visuals: ChizuruCreatureVisuals, HasSpineAnimation: true, Entity.IsAlive: true } actor)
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

        EnsurePreloaded();
        bool onHitCalled = false;
        try
        {
            // 前两刀为快节奏连斩演出，第三刀强攻（u4_all_attack_play）落点结算友纪大招牌真实伤害
            await DemonHuntTimeline.PlayDemonHuntTimelineAsync(
                actor,
                target,
                async hitNum =>
                {
                    if (hitNum == 3 && !onHitCalled)
                    {
                        onHitCalled = true;
                        await onHit(true);
                    }
                });

            if (!onHitCalled)
            {
                onHitCalled = true;
                await onHit(false);
            }
        }
        catch (Exception ex)
        {
            ChizuruMainFile.Logger.Warn($"[ChizuruSkin] Card UG (DemonHunt) failed: {ex.Message}");
            if (!onHitCalled)
                await onHit(false);
        }
    }

    internal static async Task PlayCardUxAsync(
        Creature caster,
        IReadOnlyList<Creature> targets,
        Func<bool, Task> onHit)
    {
        if (SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant ||
            NCombatRoom.Instance is not { } room ||
            room.GetCreatureNode(caster) is not { Visuals: ChizuruCreatureVisuals, HasSpineAnimation: true, Entity.IsAlive: true } actor)
        {
            await onHit(false);
            return;
        }

        var primaryTarget = targets.FirstOrDefault(t => t != null && t.IsAlive && t.IsHittable && room.GetCreatureNode(t) != null);
        if (primaryTarget == null)
        {
            await onHit(false);
            return;
        }

        EnsurePreloaded();
        ChizuruBattleReady.HideForCinematic();
        bool onHitCalled = false;
        try
        {
            // 在相机复位后的终结命中拍（hitNum == 6）触发全敌结算，保留 JuHe 原版伤害与回合末 Buff
            await UxTimeline.PlayUxTimelineAsync(
                actor,
                primaryTarget,
                async hitNum =>
                {
                    if (hitNum == 6 && !onHitCalled)
                    {
                        onHitCalled = true;
                        await onHit(true);
                    }
                },
                damagePerHit: 0);

            if (!onHitCalled)
            {
                onHitCalled = true;
                await onHit(false);
            }
        }
        catch (Exception ex)
        {
            ChizuruMainFile.Logger.Warn($"[ChizuruSkin] Card UX failed: {ex.Message}");
            if (!onHitCalled)
                await onHit(false);
        }
    }

    private static void StopSelectBgFeedback(Control bg)
    {
        if (bg == null || !GodotObject.IsInstanceValid(bg))
            return;

        if (!string.Equals(bg.SceneFilePath, CharacterSelectBgPath, StringComparison.OrdinalIgnoreCase) &&
            !bg.Name.ToString().Contains(SkinId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (Node child in bg.GetChildren())
        {
            if (child is AudioStreamPlayer player && player.Playing)
            {
                player.Stop();
            }
        }
    }
}
