using cznlib.Warmup;
using chizuruCharacter.chizuruCharacterCode.Patches;
using chizuruCharacter.chizuruCharacterCode.Services;
using chizuruCharacter.chizuruCharacterCode.Settings;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace chizuruCharacter.chizuruCharacterCode.Timeline;

/// <summary>
/// 妖魔狩猎（DemonHunt）三段攻击时间轴
/// 
/// 动画流程：
/// attack_ready (0.15s)
///     → 后撤蓄力 (0.08s)
///     → 冲锋 (0.08s)
///     → 【attack_play1 (0.35s) + 第一段伤害 + attack_01 VFX】
///     → 【attack_play2 (0.35s) + 第二段伤害 + attack_02 VFX】
///     → 【u4_all_attack_play + 第三段伤害 + strong_attack VFX】
///     → 返回原位 (0.9s)
///     → attack_end
///     → b_idle
/// </summary>
public static class DemonHuntTimeline
{
    // VFX 场景路径 - 攻击特效
    private const string VfxAttack01 = "res://YukiMod/skins/chizuru/scenes/vfx/attack_play1.tscn";
    private const string VfxAttack02 = "res://YukiMod/skins/chizuru/scenes/vfx/attack_play2.tscn";
    
    // VFX 场景路径 - 目标打击特效
    private const string VfxAttackTarget = "res://YukiMod/skins/chizuru/scenes/vfx/attack_target.tscn";
    private const string VfxAttackTargetGlow = "res://YukiMod/skins/chizuru/scenes/vfx/attack_target_glow.tscn";
    
    // VFX 场景路径 - U4 强攻击
    private const string VfxStrongAttack = "res://YukiMod/skins/chizuru/scenes/vfx/chizuru_1060_strong_attack/chizuru_1060_strong_attack.tscn";
    private const string VfxStrongAttackTargetB = "res://YukiMod/skins/chizuru/scenes/vfx/chizuru_1060_strong_attack/chizuru_1060_strong_attack_target_b.tscn";
    private const string VfxStrongAttackTargetF = "res://YukiMod/skins/chizuru/scenes/vfx/chizuru_1060_strong_attack/chizuru_1060_strong_attack_target_f.tscn";
    private const string VfxStrongAttackTargetGlow = "res://YukiMod/skins/chizuru/scenes/vfx/chizuru_1060_strong_attack/chizuru_1060_strong_attack_target_glow.tscn";
    
    // 粒子特效路径
    private const string VfxAttack01Particles = "res://YukiMod/skins/chizuru/scenes/vfx/attack/chizuru_1060_attack_01_particles.tscn";
    private const string VfxAttack02Particles = "res://YukiMod/skins/chizuru/scenes/vfx/attack/chizuru_1060_attack_02_particles.tscn";
    private const string VfxStrongAttackParticles = "res://YukiMod/skins/chizuru/scenes/vfx/attack/chizuru_1060_strong_attack_particles.tscn";
    
    // 烟雾特效路径
    private const string VfxSmokeB = "res://YukiMod/skins/chizuru/scenes/vfx/attack_smoke_b.tscn";
    private const string VfxSmokeOb = "res://YukiMod/skins/chizuru/scenes/vfx/attack_smoke_ob.tscn";
    private const string VfxSmokeF = "res://YukiMod/skins/chizuru/scenes/vfx/attack_smoke_f.tscn";
    
    // 音效路径
    private const string SfxAttackPlay1 = "res://YukiMod/skins/chizuru/audio/voices/sfx/attack_play1.wav";
    private const string SfxAttackPlay2 = "res://YukiMod/skins/chizuru/audio/voices/sfx/attack_play2.wav";
    private const string SfxAttackEnd = "res://YukiMod/skins/chizuru/audio/voices/sfx/attack_end.wav";
    private const string SfxStrongAttack = "res://YukiMod/skins/chizuru/audio/voices/sfx/attack_play2_u4.wav";
    
    // 语音路径前缀
    private const string VoicePathPrefix = "res://YukiMod/skins/chizuru/audio/voices/attack/attack_";
    private static readonly Random _random = new();
    
    // 动画时长（秒）- 快节奏
    private const float AttackPlayDuration = 0.15f;  // 第一、二段攻击
    private const float StrongAttackDuration = 0.4f; // 第三段强攻击
    private const float StrongAttackTargetDelay = 0.1f;
    private const float PullBackDuration = 0.05f;    // 后撤蓄力
    private const float ChargeDuration = 0.05f;      // 冲锋
    private const float AttackReadyDelay = 100;      // attack_ready 延迟（毫秒）
    private const float ReturnDelay1 = 80;           // 返回延迟1（毫秒）
    private const float ReturnDelay2 = 350;          // 返回延迟2（毫秒）
    
    // 缓存
    private static PackedScene? _cachedAttack01;
    private static PackedScene? _cachedAttack02;
    private static PackedScene? _cachedAttackTarget;
    private static PackedScene? _cachedAttackTargetGlow;
    private static PackedScene? _cachedStrongAttack;
    private static PackedScene? _cachedStrongAttackTargetB;
    private static PackedScene? _cachedStrongAttackTargetF;
    private static PackedScene? _cachedStrongAttackTargetGlow;
    private static PackedScene? _cachedAttack01Particles;
    private static PackedScene? _cachedAttack02Particles;
    private static PackedScene? _cachedStrongAttackParticles;
    private static PackedScene? _cachedSmokeB;
    private static PackedScene? _cachedSmokeOb;
    private static PackedScene? _cachedSmokeF;

    internal static void ClearCachedAssets()
    {
        _cachedAttack01 = null;
        _cachedAttack02 = null;
        _cachedAttackTarget = null;
        _cachedAttackTargetGlow = null;
        _cachedStrongAttack = null;
        _cachedStrongAttackTargetB = null;
        _cachedStrongAttackTargetF = null;
        _cachedStrongAttackTargetGlow = null;
        _cachedAttack01Particles = null;
        _cachedAttack02Particles = null;
        _cachedStrongAttackParticles = null;
        _cachedSmokeB = null;
        _cachedSmokeOb = null;
        _cachedSmokeF = null;
    }
    
    /// <summary>
    /// 播放妖魔狩猎三段攻击时间轴
    /// </summary>
    public static async Task PlayDemonHuntTimelineAsync(
        NCreature casterNode, 
        Creature? targetCreature,
        Func<int, Task>? onHit = null)
    {
        var actor = ChizuruAnimationCoordinator.For(casterNode);
        if (actor == null) return;
        actor.CancelSequences();
        var action = await ChizuruAnimationCoordinator.BeginAsync(casterNode, ChizuruAnimationCoordinator.AnimationType.Attack);
        if (action == null) return;

        Node2D? spineSprite = null;
        Vector2 originalLocalPos = default;
        var room = NCombatRoom.Instance;
        bool Current() => action.IsCurrent && room != null && NCombatRoom.Instance == room &&
            GodotObject.IsInstanceValid(room) && room.IsInsideTree() && !room.IsQueuedForDeletion() &&
            spineSprite != null && GodotObject.IsInstanceValid(spineSprite) && spineSprite.IsInsideTree();
        try
        {
            if (room == null || !action.IsCurrent) return;
            spineSprite = GetSpineSprite(casterNode);
            if (spineSprite == null) return;
            originalLocalPos = spineSprite.Position;
            var originalGlobalPos = spineSprite.GlobalPosition;
            var casterPos = originalGlobalPos;
            
            // 获取初始目标位置（用于计算冲锋方向）
            var initialTargetPos = GetTargetPositionDynamic(room, targetCreature);
            
            // 计算方向和关键点
            var direction = initialTargetPos != casterPos ? (initialTargetPos - casterPos).Normalized() : Vector2.Right;
            if (direction == Vector2.Zero) direction = Vector2.Right;
            var pullBackPos = casterPos - direction * 15f;
            var impact = new Vector2(initialTargetPos.X - direction.X * 150f, casterPos.Y);
            
            var vfxEnabled = ChizuruVfxSettings.IsSingleAttackVfxEnabled;
            var sfxEnabled = ChizuruVfxSettings.IsSfxEnabled;
            
            // Only this attack needs the heavy third strike. Load it during the first two swings.
            using var preload = vfxEnabled && _cachedStrongAttack == null
                ? new CznScenePrewarmer.Playback([VfxStrongAttack, VfxStrongAttackTargetF,
                    VfxStrongAttackParticles, VfxStrongAttackTargetB, VfxStrongAttackTargetGlow])
                : null;

            // ===== 1. attack_ready + 冲锋烟雾 =====
            ChizuruSkillAnimator.PlaySpineAnimation(casterNode, "attack_ready", loop: false);
            PlayRandomAttackVoice();
            if (vfxEnabled) PlaySmokeVfx(room, spineSprite, VfxSmokeB, ref _cachedSmokeB, 0f);
            await Task.Delay((int)AttackReadyDelay);
            if (!Current()) return;

            
            // ===== 2. 后撤蓄力 =====
            using var tween = spineSprite.CreateTween();
            if (tween == null)
                return;
            
            tween.TweenProperty(spineSprite, "global_position", pullBackPos, PullBackDuration)
                .SetTrans(Tween.TransitionType.Sine)
                .SetEase(Tween.EaseType.Out);
            
            // ===== 3. 冲锋 =====
            tween.TweenProperty(spineSprite, "global_position", impact, ChargeDuration)
                .SetTrans(Tween.TransitionType.Expo)
                .SetEase(Tween.EaseType.In);
            
            await ChizuruAttackAnimator.WaitForTweenWithTimeoutAsync(spineSprite, tween, 600);
            if (!Current()) return;
            
            // ===== 4. 第一段攻击：attack_play1 (0.35s) =====
            // 动态获取目标位置（支持目标移动）
            var targetPos1 = GetTargetPositionDynamic(room, targetCreature);
            await PlayAttackPhaseAsync(room, casterNode, spineSprite, targetPos1, first: true);
            if (!Current()) return;
            
            if (onHit != null) await onHit(1);
            if (!Current()) return;
            
            // ===== 5. 第二段攻击：attack_play2 (0.35s) =====
            var targetPos2 = GetTargetPositionDynamic(room, targetCreature);
            await PlayAttackPhaseAsync(room, casterNode, spineSprite, targetPos2, first: false);
            if (!Current()) return;
            
            if (onHit != null) await onHit(2);
            if (!Current()) return;
            
            // ===== 6. 第三段攻击：u4_all_attack_play =====
            var targetPos3 = GetTargetPositionDynamic(room, targetCreature);
            await PlayStrongAttackPhaseAsync(room, casterNode, spineSprite, targetPos3, targetCreature, Current, preload, onHit);
            if (!Current()) return;
            
            // ===== 7. 返回原位 =====
            ChizuruSkillAnimator.PlaySpineAnimation(casterNode, "attack_end", loop: false);
            if (sfxEnabled) ChizuruAudioService.TryPlaySfx(SfxAttackEnd);
            if (vfxEnabled) PlaySmokeVfx(room, spineSprite, VfxSmokeOb, ref _cachedSmokeOb, 0f);
            
            // 人物瞬移回原始位置
            if (GodotObject.IsInstanceValid(spineSprite))
                spineSprite.Position = originalLocalPos;
            
            await Task.Delay((int)ReturnDelay1);
            if (!Current()) return;
            
            // f1 烟雾
            if (vfxEnabled && GodotObject.IsInstanceValid(spineSprite))
                PlaySmokeVfx(room, spineSprite, VfxSmokeF, ref _cachedSmokeF, 260f, originalGlobalPos.Y);
            
            await Task.Delay((int)ReturnDelay2);
            if (!Current()) return;
            
            // ===== 8. b_idle =====
            if (GodotObject.IsInstanceValid(spineSprite))
                ChizuruSkillAnimator.PlaySpineAnimation(casterNode, "b_idle", loop: true);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[DemonHuntTimeline] Error: {ex.Message}");
        }
        finally
        {
            if (action.IsCurrent && GodotObject.IsInstanceValid(spineSprite) && spineSprite!.IsInsideTree())
                spineSprite.Position = originalLocalPos;
            if (action.IsCurrent) actor.Data.All = false;
            action.End();
        }
    }
    
    /// <summary>
    /// 动态获取目标位置（支持目标移动）
    /// 直接绑定到 CenterPos 节点位置
    /// </summary>
    private static Vector2 GetTargetPositionDynamic(NCombatRoom room, Creature? targetCreature)
    {
        if (targetCreature == null) return Vector2.Zero;
        
        var targetNode = room.GetCreatureNode(targetCreature);
        if (targetNode == null) return Vector2.Zero;
        
        // 尝试从 Visuals 获取 CenterPos
        if (targetNode.Visuals != null)
        {
            var centerPosFromVisuals = targetNode.Visuals.GetNodeOrNull("CenterPos") as Marker2D;
            if (centerPosFromVisuals != null && GodotObject.IsInstanceValid(centerPosFromVisuals))
            {
                return centerPosFromVisuals.GlobalPosition;
            }
        }
        
        // 尝试从根节点获取 CenterPos
        var centerPos = targetNode.GetNodeOrNull("CenterPos") as Marker2D;
        if (centerPos != null && GodotObject.IsInstanceValid(centerPos))
        {
            return centerPos.GlobalPosition;
        }
        
        // fallback: 使用 Visuals 位置
        if (targetNode.Visuals != null && GodotObject.IsInstanceValid(targetNode.Visuals))
            return targetNode.Visuals.GlobalPosition;
        
        return targetNode.GlobalPosition;
    }
    
    private static async Task PlayAttackPhaseAsync(
        NCombatRoom room, NCreature casterNode, Node2D spineSprite, Vector2 targetPos, bool first)
    {
        var currentPos = spineSprite.GlobalPosition;
        ChizuruSkillAnimator.PlaySpineAnimation(casterNode, first ? "attack_play1" : "attack_play2", loop: false);
        Node? vfx = null, particles = null, targetVfx = null, targetGlowVfx = null;
        try
        {
            if (ChizuruVfxSettings.IsSingleAttackVfxEnabled)
            {
                vfx = first
                    ? ChizuruSkillAnimator.SpawnVfx(room, VfxAttack01, ref _cachedAttack01, currentPos)
                    : ChizuruSkillAnimator.SpawnVfx(room, VfxAttack02, ref _cachedAttack02, currentPos);
                if (vfx != null) ChizuruSkillAnimator.PlayAnimation(vfx, first ? "animations/attack1" : "animations/attack2");
                particles = first
                    ? ChizuruSkillAnimator.SpawnVfx(room, VfxAttack01Particles, ref _cachedAttack01Particles, currentPos)
                    : ChizuruSkillAnimator.SpawnVfx(room, VfxAttack02Particles, ref _cachedAttack02Particles, currentPos);
                if (particles != null) TriggerParticleVfx(particles);
                if (targetPos != Vector2.Zero)
                {
                    targetVfx = ChizuruSkillAnimator.SpawnVfx(room, VfxAttackTarget, ref _cachedAttackTarget, targetPos);
                    targetGlowVfx = ChizuruSkillAnimator.SpawnVfx(room, VfxAttackTargetGlow, ref _cachedAttackTargetGlow, targetPos);
                    if (targetVfx != null) ChizuruSkillAnimator.PlayAnimation(targetVfx, "animations/attack_target");
                    if (targetGlowVfx != null) ChizuruSkillAnimator.PlayAnimation(targetGlowVfx, "animations/attack_target_glow");
                }
            }
            if (ChizuruVfxSettings.IsSfxEnabled) ChizuruAudioService.TryPlaySfx(first ? SfxAttackPlay1 : SfxAttackPlay2);
            await Task.Delay((int)(AttackPlayDuration * 1000));
        }
        finally
        {
            ChizuruSkillAnimator.QueueFreeVfx(targetVfx);
            ChizuruSkillAnimator.QueueFreeVfx(targetGlowVfx);
            ChizuruSkillAnimator.QueueFreeVfx(vfx);
            ChizuruSkillAnimator.QueueFreeVfx(particles);
        }
    }

    /// <summary>
    /// 播放 U4 强攻击阶段（第三段）
    /// </summary>
    private static async Task PlayStrongAttackPhaseAsync(
        NCombatRoom room,
        NCreature casterNode,
        Node2D spineSprite,
        Vector2 targetPos,
        Creature? targetCreature,
        Func<bool> current,
        CznScenePrewarmer.Playback? preload,
        Func<int, Task>? onHit = null)
    {
        var currentPos = spineSprite.GlobalPosition;
        var vfxEnabled = ChizuruVfxSettings.IsSingleAttackVfxEnabled;
        var sfxEnabled = ChizuruVfxSettings.IsSfxEnabled;
        
        // Spine 动画：只播放 u4_all_attack_play
        ChizuruSkillAnimator.PlaySpineAnimation(casterNode, "u4_all_attack_play", loop: false);
        
        Node? strongAttackVfx = null, particles = null, targetB = null, targetF = null, targetGlow = null;
        
        try
        {
            if (vfxEnabled)
            {
                // 自身 VFX 特效
                _cachedStrongAttack ??= preload?.Get<PackedScene>(VfxStrongAttack);
                strongAttackVfx = ChizuruSkillAnimator.SpawnVfx(room, VfxStrongAttack, ref _cachedStrongAttack, currentPos);
                if (strongAttackVfx != null)
                {
                    ChizuruSkillAnimator.PlayAnimation(strongAttackVfx);
                }

                // 粒子特效
                _cachedStrongAttackParticles ??= preload?.Get<PackedScene>(VfxStrongAttackParticles);
                particles = ChizuruSkillAnimator.SpawnVfx(room, VfxStrongAttackParticles, ref _cachedStrongAttackParticles, currentPos);
                if (particles != null)
                {
                    TriggerParticleVfx(particles);
                }
            }

            // 音效
            if (sfxEnabled) ChizuruAudioService.TryPlaySfx(SfxStrongAttack);

            // 等待后显示目标特效 + 触发伤害
            await Task.Delay((int)(StrongAttackTargetDelay * 1000));

            if (!current()) return;
            // 目标 VFX 特效
            if (vfxEnabled && targetCreature != null)
            {
                _cachedStrongAttackTargetB ??= preload?.Get<PackedScene>(VfxStrongAttackTargetB);
                targetB = ChizuruSkillAnimator.SpawnVfx(room, VfxStrongAttackTargetB, ref _cachedStrongAttackTargetB, targetPos);
                _cachedStrongAttackTargetF ??= preload?.Get<PackedScene>(VfxStrongAttackTargetF);
                targetF = ChizuruSkillAnimator.SpawnVfx(room, VfxStrongAttackTargetF, ref _cachedStrongAttackTargetF, targetPos);
                _cachedStrongAttackTargetGlow ??= preload?.Get<PackedScene>(VfxStrongAttackTargetGlow);
                targetGlow = ChizuruSkillAnimator.SpawnVfx(room, VfxStrongAttackTargetGlow, ref _cachedStrongAttackTargetGlow, targetPos);

                if (targetB != null) ChizuruSkillAnimator.PlayAnimation(targetB);
                if (targetF != null) ChizuruSkillAnimator.PlayAnimation(targetF);
                if (targetGlow != null) ChizuruSkillAnimator.PlayAnimation(targetGlow);
            }

            // 在目标特效出现的时刻触发伤害（攻击命中时机）
            if (onHit != null) await onHit(3);

            // 等待动画完成
            await Task.Delay((int)((StrongAttackDuration - StrongAttackTargetDelay) * 1000));

        }
        finally
        {
            ChizuruSkillAnimator.QueueFreeVfx(strongAttackVfx);
            ChizuruSkillAnimator.QueueFreeVfx(particles);
            ChizuruSkillAnimator.QueueFreeVfx(targetB);
            ChizuruSkillAnimator.QueueFreeVfx(targetF);
            ChizuruSkillAnimator.QueueFreeVfx(targetGlow);
        }
    }
    
    /// <summary>
    /// 播放烟雾特效
    /// </summary>
    private static void PlaySmokeVfx(NCombatRoom room, Node2D spineSprite, string scenePath, ref PackedScene? cachedScene, float offsetX, float? floorY = null)
    {
        try
        {
            if (cachedScene == null)
            {
                cachedScene = ResourceLoader.Load<PackedScene>(scenePath);
            }
            if (cachedScene == null) return;
            
            var instance = cachedScene.Instantiate<Node2D>();
            if (instance == null) return;
            
            var vfxContainer = room.GetNodeOrNull("VfxContainer");
            if (vfxContainer == null)
            {
                var canvasLayer = new CanvasLayer { Name = "VfxContainer", Layer = 10 };
                room.AddChild(canvasLayer);
                vfxContainer = canvasLayer;
            }
            vfxContainer.AddChild(instance);
            
            instance.TopLevel = true;
            var basePos = spineSprite.GlobalPosition;
            var posY = floorY ?? basePos.Y;
            instance.GlobalPosition = new Vector2(basePos.X + offsetX, posY);
            instance.Visible = true;
            
            var animPlayer = instance.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
            if (animPlayer != null)
            {
                var animName = System.IO.Path.GetFileNameWithoutExtension(scenePath).Replace("attack_smoke_", "");
                animPlayer.Play($"animations/{animName}");
                animPlayer.AnimationFinished += (_) => instance.QueueFree();
            }
            else
            {
                var timer = new Godot.Timer { WaitTime = 3.0, OneShot = true, Autostart = true };
                instance.AddChild(timer);
                timer.Timeout += () => instance.QueueFree();
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[DemonHuntTimeline] PlaySmokeVfx error: {ex.Message}");
        }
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
    
    private static Node2D? GetSpineSprite(NCreature creature)
    {
        try
        {
            var bodyProp = creature.Visuals?.GetType().GetProperty("Body", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (bodyProp != null)
            {
                var body = bodyProp.GetValue(creature.Visuals) as Node2D;
                if (body != null && GodotObject.IsInstanceValid(body))
                    return body;
            }
        }
        catch { }
        
        try
        {
            if (creature.Visuals != null && GodotObject.IsInstanceValid(creature.Visuals))
                return creature.Visuals;
        }
        catch { }
        
        return null;
    }
    
    /// <summary>
    /// 随机播放攻击语音 (attack_01.wav ~ attack_05.wav)
    /// </summary>
    private static void PlayRandomAttackVoice()
    {
        if (!ChizuruVfxSettings.IsVoiceEnabled) return;
        
        var index = _random.Next(1, 6);
        var path = $"{VoicePathPrefix}{index:D2}.wav";
        
        // 使用 ChizuruAudioService 播放，自动处理音量和冷却
        ChizuruAudioService.TryPlaySfx(path, 1.0f);
    }
}
