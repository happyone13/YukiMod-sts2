using chizuruCharacter.chizuruCharacterCode.Character;
using chizuruCharacter.chizuruCharacterCode.Services;
using chizuruCharacter.chizuruCharacterCode.Settings;
using chizuruCharacter.chizuruCharacterCode.Timeline;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;

namespace chizuruCharacter.chizuruCharacterCode.Patches;

internal static class ChizuruCharacterHoverEffect
{
    private const string VfxIdleToBIdleB = "res://YukiMod/skins/chizuru/scenes/vfx/idle/chizuru_1060_idle_to_b_idle_b/chizuru_1060_idle_to_b_idle_b.tscn";
    private const string VfxIdleToBIdleF = "res://YukiMod/skins/chizuru/scenes/vfx/idle/chizuru_1060_idle_to_b_idle_f/chizuru_1060_idle_to_b_idle_f.tscn";
    private const string VfxBIdleToIdleB = "res://YukiMod/skins/chizuru/scenes/vfx/idle/chizuru_1060_b_idle_to_idle_b.tscn";
    private const string VfxBIdleToIdleF = "res://YukiMod/skins/chizuru/scenes/vfx/idle/chizuru_1060_b_idle_to_idle_f.tscn";

    private const string VfxIdleToBIdleParticles = "res://YukiMod/skins/chizuru/scenes/vfx/idle/chizuru_1060_idle_to_b_idle_particles.tscn";
    private const string VfxBIdleToIdleParticles = "res://YukiMod/skins/chizuru/scenes/vfx/idle/chizuru_1060_b_idle_to_idle_particles.tscn";

    private static PackedScene? _cachedIdleToBIdleB;
    private static PackedScene? _cachedIdleToBIdleF;
    private static PackedScene? _cachedBIdleToIdleB;
    private static PackedScene? _cachedBIdleToIdleF;
    private static PackedScene? _cachedIdleToBIdleParticles;
    private static PackedScene? _cachedBIdleToIdleParticles;

    private static Node? _selectVfxB;
    private static Node? _selectVfxF;
    private static Node? _selectVfxParticles;
    private static Node? _deselectVfxB;
    private static Node? _deselectVfxF;
    private static Node? _deselectVfxParticles;
    private static bool _uxCardPlaying;

    private static bool IsChizuruCard(CardModel? card)
    {
        if (card == null) return false;
        if (!LocalContext.IsMine(card)) return false;
        if (SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant) return false;
        var owner = card.Owner;
        if (owner == null) return false;
        return ChizuruSkin.IsActiveFor(owner);
    }

    private static bool IsChizuruOffensiveCard(CardModel card)
    {
        if (!IsChizuruCard(card)) return false;
        return card is YukiMod.YukiModCode.Cards.JuHe;
    }

    private static NCreature? GetCreatureNode(CardModel card)
    {
        var room = NCombatRoom.Instance;
        if (room == null) return null;

        var owner = card.Owner;
        if (owner == null) return null;

        var creature = owner.Creature;
        if (creature == null) return null;

        foreach (var node in room.CreatureNodes)
        {
            if (node.Entity == creature)
                return node;
        }

        return null;
    }

    private static void PlaySpineAnimation(NCreature creatureNode, string animName, bool loop)
    {
        var spineBody = creatureNode.Visuals?.SpineBody;
        if (spineBody == null) return;
        try
        {
            spineBody.GetAnimationState().SetAnimation(animName, loop);
        }
        catch (Exception ex)
        {
            GD.PushError($"[ChizuruCharacterHover] Spine anim failed: {animName}, {ex.Message}");
        }
    }

    private static void QueueSpineAnimation(NCreature creatureNode, string animName, bool loop)
    {
        var spineBody = creatureNode.Visuals?.SpineBody;
        if (spineBody == null) return;
        try
        {
            spineBody.GetAnimationState().AddAnimation(animName, 0f, loop);
        }
        catch (Exception ex)
        {
            GD.PushError($"[ChizuruCharacterHover] Spine queue anim failed: {animName}, {ex.Message}");
        }
    }

    private static Node? SpawnVfx(Node parent, string path, ref PackedScene? cache, Vector2 globalPosition)
    {
        if (cache == null)
        {
            cache = ResourceLoader.Load<PackedScene>(path, cacheMode: ResourceLoader.CacheMode.Reuse);
            if (cache == null)
            {
                GD.PushError($"[ChizuruCharacterHover] Failed to load VFX: {path}");
                return null;
            }
        }

        var instance = cache.Instantiate();
        if (instance is Node2D node2D)
        {
            node2D.GlobalPosition = globalPosition;
        }
        parent.AddChild(instance);
        return instance;
    }

    private static void PlayVfxAnimation(Node? vfxNode)
    {
        if (vfxNode == null) return;
        var animPlayer = vfxNode.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
        if (animPlayer != null)
        {
            animPlayer.Play("animations/animation");
        }
    }

    private static void QueueFreeVfx(Node? vfxNode)
    {
        if (vfxNode != null && GodotObject.IsInstanceValid(vfxNode))
        {
            vfxNode.QueueFree();
        }
    }

    private static void ClearSelectVfx()
    {
        if (_selectVfxB != null) { QueueFreeVfx(_selectVfxB); _selectVfxB = null; }
        if (_selectVfxF != null) { QueueFreeVfx(_selectVfxF); _selectVfxF = null; }
        if (_selectVfxParticles != null) { QueueFreeVfx(_selectVfxParticles); _selectVfxParticles = null; }
    }

    private static void ClearDeselectVfx()
    {
        if (_deselectVfxB != null) { QueueFreeVfx(_deselectVfxB); _deselectVfxB = null; }
        if (_deselectVfxF != null) { QueueFreeVfx(_deselectVfxF); _deselectVfxF = null; }
        if (_deselectVfxParticles != null) { QueueFreeVfx(_deselectVfxParticles); _deselectVfxParticles = null; }
    }

    private static void TriggerParticleVfx(Node? vfxNode)
    {
        if (vfxNode == null) return;
        var particles = vfxNode.GetChildren().OfType<GpuParticles2D>();
        foreach (var particle in particles)
        {
            particle.Restart();
            particle.Emitting = true;
        }
    }

    private static bool IsPlayingAttackOrSkillAnimation(NCreature creatureNode)
    {
        try
        {
            var spineBody = creatureNode.Visuals?.SpineBody;
            if (spineBody == null) return false;

            var animState = spineBody.GetAnimationState();
            var current = animState?.GetCurrent(0);
            if (current == null) return false;

            var animName = current.GetAnimation()?.GetName() ?? "";
            var skipAnims = new[] { "ux_attack", "u1_attack", "u2_buff", "defense_play", "ug_attack" };
            foreach (var skip in skipAnims)
            {
                if (animName.StartsWith(skip)) return true;
            }
        }
        catch { }
        return false;
    }

    internal static void NotifySelection(CardModel card, bool selected)
    {
        if (!IsChizuruCard(card)) return;

        if (selected)
        {
            ClearDeselectVfx();

            if (IsChizuruOffensiveCard(card))
            {
                _uxCardPlaying = true;
                GD.Print($"[ChizuruCharacterHover] UX card selected, setting _uxCardPlaying=true, cardId={card.Id?.Entry}");
            }

            var creatureNode = GetCreatureNode(card);
            if (creatureNode == null) return;

            // 如果正在播放攻击/技能动画，不触发 hover 动画（避免打断 Skill Spine）
            if (ChizuruAnimationCoordinator.IsAttackPlaying || ChizuruAnimationCoordinator.IsSkillPlaying
                || UxTimeline.UxTimelineActive || IsPlayingAttackOrSkillAnimation(creatureNode))
            {
                GD.Print($"[ChizuruCharacterHover] Skipping hover animation (attackPlaying={ChizuruAnimationCoordinator.IsAttackPlaying}, skillPlaying={ChizuruAnimationCoordinator.IsSkillPlaying})");
                return;
            }

            PlaySpineAnimation(creatureNode, "idle_to_b_idle", loop: false);
            QueueSpineAnimation(creatureNode, "b_idle", loop: true);

            var room = NCombatRoom.Instance;
            if (room != null && ChizuruVfxSettings.IsAttackVfxEnabled)
            {
                var container = room.CombatVfxContainer;
                if (container != null)
                {
                    var pos = creatureNode.GlobalPosition;
                    _selectVfxB = SpawnVfx(container, VfxIdleToBIdleB, ref _cachedIdleToBIdleB, pos);
                    _selectVfxF = SpawnVfx(container, VfxIdleToBIdleF, ref _cachedIdleToBIdleF, pos);
                    PlayVfxAnimation(_selectVfxB);
                    PlayVfxAnimation(_selectVfxF);

                    var particlePos = new Vector2(pos.X + 120, pos.Y + 100);
                    _selectVfxParticles = SpawnVfx(container, VfxIdleToBIdleParticles, ref _cachedIdleToBIdleParticles, particlePos);
                    TriggerParticleVfx(_selectVfxParticles);
                }
            }
        }
        else
        {
            ClearSelectVfx();

            GD.Print($"[ChizuruCharacterHover] NotifySelection(card, false): cardId={card.Id?.Entry}, _uxCardPlaying={_uxCardPlaying}, UxTimelineActive={UxTimeline.UxTimelineActive}, IsAttackPlaying={ChizuruAnimationCoordinator.IsAttackPlaying}, IsSkillPlaying={ChizuruAnimationCoordinator.IsSkillPlaying}");

            // 如果 UX 时间线或攻击/技能动画真正在播放，跳过结束动画
            if (ChizuruAnimationCoordinator.IsAttackPlaying || ChizuruAnimationCoordinator.IsSkillPlaying
                || UxTimeline.UxTimelineActive)
            {
                GD.Print($"[ChizuruCharacterHover] Skipping b_idle_to_idle deselect animation (attackPlaying={ChizuruAnimationCoordinator.IsAttackPlaying}, skillPlaying={ChizuruAnimationCoordinator.IsSkillPlaying}, uxActive={UxTimeline.UxTimelineActive})");
                return;
            }

            // 重置 UX 卡播放标志（玩家只是选中又取消，没有实际打出）
            if (_uxCardPlaying)
            {
                _uxCardPlaying = false;
            }

            var creatureNode = GetCreatureNode(card);
            if (creatureNode == null) return;

            if (IsPlayingAttackOrSkillAnimation(creatureNode))
            {
                return;
            }

            PlaySpineAnimation(creatureNode, "b_idle_to_idle", loop: false);
            QueueSpineAnimation(creatureNode, "idle", loop: true);

            var room = NCombatRoom.Instance;
            if (room != null && ChizuruVfxSettings.IsAttackVfxEnabled)
            {
                var container = room.CombatVfxContainer;
                if (container != null)
                {
                    var pos = creatureNode.GlobalPosition;
                    _deselectVfxB = SpawnVfx(container, VfxBIdleToIdleB, ref _cachedBIdleToIdleB, pos);
                    _deselectVfxF = SpawnVfx(container, VfxBIdleToIdleF, ref _cachedBIdleToIdleF, pos);
                    PlayVfxAnimation(_deselectVfxB);
                    PlayVfxAnimation(_deselectVfxF);

                    var particlePos = new Vector2(pos.X, pos.Y + 70);
                    _deselectVfxParticles = SpawnVfx(container, VfxBIdleToIdleParticles, ref _cachedBIdleToIdleParticles, particlePos);
                    _ = DelayedTriggerParticleVfx(_deselectVfxParticles, 67);
                }
            }
        }
    }

    private static async System.Threading.Tasks.Task DelayedTriggerParticleVfx(Node? vfxNode, int delayMs)
    {
        await System.Threading.Tasks.Task.Delay(delayMs);
        if (vfxNode != null && GodotObject.IsInstanceValid(vfxNode))
        {
            TriggerParticleVfx(vfxNode);
        }
    }

    internal static void NotifyCombatEnded()
    {
        ClearSelectVfx();
        ClearDeselectVfx();
    }

    internal static void Preload() { }

    internal static void ClearUxCardPlaying()
    {
        _uxCardPlaying = false;
    }
}

// ==================== Harmony Patches ====================

[HarmonyPatch(typeof(NHandCardHolder), "OnMousePressed")]
internal static class NHandCardHolder_OnMousePressed_CharHover_Patch
{
    private static void Postfix(NHandCardHolder __instance, InputEvent inputEvent)
    {
        try
        {
            if (inputEvent is InputEventMouseButton mouseButton
                && mouseButton.ButtonIndex == MouseButton.Left
                && mouseButton.Pressed)
            {
                if (__instance.CardModel != null)
                    ChizuruCharacterHoverEffect.NotifySelection(__instance.CardModel, true);
            }
        }
        catch (Exception ex)
        {
            GD.PushError($"[ChizuruCharacterHover] Input failed: {ex.Message}");
        }
    }
}

[HarmonyPatch(typeof(NMouseCardPlay), "Start")]
internal static class NMouseCardPlay_Start_CharHover_Patch
{
    private static void Postfix(NMouseCardPlay __instance)
    {
        try
        {
            var holder = __instance.Holder;
            var card = holder?.CardModel;
            if (card != null && card.CanPlay())
                ChizuruCharacterHoverEffect.NotifySelection(card, true);
        }
        catch (Exception ex)
        {
            GD.PushError($"[ChizuruCharacterHover] Start failed: {ex.Message}");
        }
    }
}

[HarmonyPatch(typeof(NCardPlay), "CancelPlayCard")]
internal static class NCardPlay_CancelPlayCard_CharHover_Patch
{
    private static void Postfix(NCardPlay __instance)
    {
        try
        {
            var holder = __instance.Holder;
            var card = holder?.CardModel;
            if (card != null)
                ChizuruCharacterHoverEffect.NotifySelection(card, false);
        }
        catch (Exception ex)
        {
            GD.PushError($"[ChizuruCharacterHover] CancelPlayCard failed: {ex.Message}");
        }
    }
}

[HarmonyPatch(typeof(NControllerCardPlay), "Start")]
internal static class NControllerCardPlay_Start_CharHover_Patch
{
    private static void Postfix(NControllerCardPlay __instance)
    {
        try
        {
            var holder = __instance.Holder;
            var card = holder?.CardNode?.Model;
            if (card != null && card.CanPlay())
                ChizuruCharacterHoverEffect.NotifySelection(card, true);
        }
        catch (Exception ex)
        {
            GD.PushError($"[ChizuruCharacterHover] Controller start failed: {ex.Message}");
        }
    }
}

[HarmonyPatch(typeof(NControllerCardPlay), "_Input")]
internal static class NControllerCardPlay_Input_CharHover_Patch
{
    private static void Postfix(NControllerCardPlay __instance, InputEvent inputEvent)
    {
        try
        {
            if (inputEvent is InputEventAction actionEvent
                && actionEvent.Pressed
                && actionEvent.Action == MegaInput.cancel)
            {
                var holder = __instance.Holder;
                var card = holder?.CardModel;
                if (card != null)
                    ChizuruCharacterHoverEffect.NotifySelection(card, false);
            }
        }
        catch (Exception ex)
        {
            GD.PushError($"[ChizuruCharacterHover] Controller input failed: {ex.Message}");
        }
    }
}

[HarmonyPatch(typeof(NCombatRoom), "_ExitTree")]
internal static class NCombatRoom_ExitTree_CharHover_Patch
{
    private static void Prefix()
    {
        try
        {
            ChizuruCharacterHoverEffect.NotifyCombatEnded();
        }
        catch { }
    }
}