using chizuruCharacter.chizuruCharacterCode.Patches;
using chizuruCharacter.chizuruCharacterCode.Settings;
using chizuruCharacter.chizuruCharacterCode.Vfx;
using chizuruCharacter.chizuruCharacterCode.Vfx.Builders;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace chizuruCharacter.chizuruCharacterCode.Services;

/// <summary>
/// 千鹤角色 Skill 卡牌 VFX + SFX + Spine 动画时间轴控制器
///
/// 时间轴：
/// 1. 播放语音 (异步)
/// 2. Spine: idle_to_b_idle → u2_buff_ready → u2_buff_play
///    VFX: idle_to_b_idle_b/f (Spine idle_to_b_idle 0.14s 后开始)
/// 3. VFX: ready_1 (u2_buff_ready 开始时) + ready_f/glow (ready_1 0.27s 后)
/// 4. VFX: play_f + play_glow
/// 5. VFX: target_f/b + target_glow/glow1 + Spine: b_idle_to_idle (target 0.30s 后)
/// 6. Spine: idle (循环)
/// </summary>
public static class ChizuruSkillAnimator
{
    // VFX 场景路径
    private const string VfxIdleToBIdleB = "res://YukiMod/skins/chizuru/scenes/vfx/idle/chizuru_1060_idle_to_b_idle_b/chizuru_1060_idle_to_b_idle_b.tscn";
    private const string VfxIdleToBIdleF = "res://YukiMod/skins/chizuru/scenes/vfx/idle/chizuru_1060_idle_to_b_idle_f/chizuru_1060_idle_to_b_idle_f.tscn";
    // b_idle_to_idle 复合特效（包含 b + f + pati）
    // 使用 .cfx 配置统一控制，不再单独加载 b/f tscn
    private const string VfxUniqueBuffReady1 = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_unique_buff_ready_1/chizuru_1060_unique_buff_ready_1.tscn";
    private const string VfxUniqueBuffReadyF = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_unique_buff_ready_f/chizuru_1060_unique_buff_ready_f.tscn";
    private const string VfxUniqueBuffReadyGlow = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_unique_buff_ready_glow/chizuru_1060_unique_buff_ready_glow.tscn";
    private const string VfxUniqueBuffPlayF = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_unique_buff_play_f/chizuru_1060_unique_buff_play_f.tscn";
    private const string VfxUniqueBuffPlayB = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_unique_buff_play_b/chizuru_1060_unique_buff_play_b.tscn";
    private const string VfxUniqueBuffPlayGlow = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_unique_buff_play_glow/chizuru_1060_unique_buff_play_glow.tscn";
    private const string VfxUniqueBuffTargetF = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_unique_buff_target_f/chizuru_1060_unique_buff_target_f.tscn";
    private const string VfxUniqueBuffTargetB = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_unique_buff_target_b/chizuru_1060_unique_buff_target_b.tscn";
    private const string VfxUniqueBuffTargetGlow = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_unique_buff_target_glow/chizuru_1060_unique_buff_target_glow.tscn";
    private const string VfxUniqueBuffTargetGlow1 = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_unique_buff_target_glow1/chizuru_1060_unique_buff_target_glow1.tscn";

    // 动画时长 (秒)
    private const float IdleToBIdleDuration = 0.57f;
    private const float IdleVfxDelay = 0.14f;          // Spine idle_to_b_idle 0.14s 后 idle VFX 开始
    private const float Ready1StartDelay = 0.40f;      // Spine idle_to_b_idle 0.40s 后 ready_1 开始
    private const float Ready1Duration = 0.01f;        // ready_1 播放时长
    private const float ReadyDuration = 0.47f;
    private const float PlayStartDelay = 0.40f;        // ready_f/glow 开始 0.30s 后 play 开始
    private const float PlayDuration = 1.40f;          // play VFX 完整播放 1.30s
    private const float TargetStartDelay = 0.85f;      // play_f 开始 1.05s 后 target 开始
    private const float TargetGlowDelay = 0.18f;
    private const float TargetGlow1Delay = 0.50f;
    private const float TargetDuration = 1.00f;
    private const float BIdleToIdleDelay = 0.30f;      // target 播放 0.30s 后触发 b_idle_to_idle

    // b_idle_to_idle 动画时长
    private const float DurBIdleToIdle = 0.467f;
    private const float DurU2BuffPlay = 1.0f;           // u2_buff_play Spine 动画时长

    // 防御 Shield VFX 路径
    private const string VfxShieldB = "res://YukiMod/skins/chizuru/scenes/vfx/system_buff_shield/system_buff_shield_b.tscn";
    private const string VfxShieldB2 = "res://YukiMod/skins/chizuru/scenes/vfx/system_buff_shield/system_buff_shield_b2.tscn";
    private const string VfxShieldF1 = "res://YukiMod/skins/chizuru/scenes/vfx/system_buff_shield/system_buff_shield_f1.tscn";
    private const string VfxShieldF2 = "res://YukiMod/skins/chizuru/scenes/vfx/system_buff_shield/system_buff_shield_f2.tscn";

    private const string VfxBIdleToIdleB = "res://YukiMod/skins/chizuru/scenes/vfx/idle/chizuru_1060_b_idle_to_idle_b.tscn";
    private const string VfxBIdleToIdleF = "res://YukiMod/skins/chizuru/scenes/vfx/idle/chizuru_1060_b_idle_to_idle_f.tscn";

    // idle_to_b_idle / b_idle_to_idle 粒子特效路径
    private const string VfxIdleToBIdleParticles = "res://YukiMod/skins/chizuru/scenes/vfx/idle/chizuru_1060_idle_to_b_idle_particles.tscn";
    private const string VfxBIdleToIdleParticles = "res://YukiMod/skins/chizuru/scenes/vfx/idle/chizuru_1060_b_idle_to_idle_particles.tscn";

    // u1_attack 粒子特效路径（GPUParticles2D .tscn 文件）
    private const string VfxU1AttackPlayPati1 = "res://YukiMod/skins/chizuru/scenes/vfx/skill/chizuru_1060_u1_attack_play_pati1_particles.tscn";
    private const string VfxU1AttackPlayPati2 = "res://YukiMod/skins/chizuru/scenes/vfx/skill/chizuru_1060_u1_attack_play_pati2_particles.tscn";
    private const string VfxU1AttackReadyPati1 = "res://YukiMod/skins/chizuru/scenes/vfx/skill/chizuru_1060_u1_attack_ready_pati1_particles.tscn";
    private const string VfxU1AttackTargetPati1 = "res://YukiMod/skins/chizuru/scenes/vfx/skill/chizuru_1060_u1_attack_target_pati1_particles.tscn";

    // 防御粒子特效路径
    private const string VfxDebuffResistShadow = "res://YukiMod/skins/chizuru/scenes/vfx/system_buff_shield/system_debuff_resist_shadow.tscn";

    // 防御 SFX 路径
    private const string SfxShieldPath = "res://YukiMod/skins/chizuru/audio/voices/sfx/skill/system_buff_shield.wav";
    private static readonly string[] DefenseVoicePool =
    [
        "res://YukiMod/skins/chizuru/audio/voices/skill/vo_1060_defense_01.wav",
        "res://YukiMod/skins/chizuru/audio/voices/skill/vo_1060_defense_02.wav",
    ];

    // 缓存
    private static PackedScene? _cachedIdleB;
    private static PackedScene? _cachedIdleF;

    private static PackedScene? _cachedShieldB;
    private static PackedScene? _cachedShieldB2;
    private static PackedScene? _cachedShieldF1;
    private static PackedScene? _cachedShieldF2;

    private static PackedScene? _cachedBIdleToIdleB;
    private static PackedScene? _cachedBIdleToIdleF;
    private static PackedScene? _cachedIdleToBIdleParticles;
    private static PackedScene? _cachedBIdleToIdleParticles;

    // u1_attack 粒子特效缓存
    private static PackedScene? _cachedU1AttackPlayPati1;
    private static PackedScene? _cachedU1AttackPlayPati2;
    private static PackedScene? _cachedU1AttackReadyPati1;
    private static PackedScene? _cachedU1AttackTargetPati1;

    private static PackedScene? _cachedDebuffResistShadow;

    private static PackedScene? _cachedReady1;
    private static PackedScene? _cachedReadyF;
    private static PackedScene? _cachedReadyGlow;
    private static PackedScene? _cachedPlayF;
    private static PackedScene? _cachedPlayB;
    private static PackedScene? _cachedPlayGlow;
    private static PackedScene? _cachedTargetF;
    private static PackedScene? _cachedTargetB;
    private static PackedScene? _cachedTargetGlow;
    private static PackedScene? _cachedTargetGlow1;

    /// <summary>
    /// 根据 TargetType 选择并播放对应的 Skill 动画时间轴。
    /// - 对自身/友方/玩家/Osty：播放 Buff 时间轴（原地施法）
    /// - 对敌人/其他目标：播放攻击型时间轴（待实现）
    /// </summary>
    public static async Task PlaySkillTimelineForTargetType(NCreature casterNode, Creature? targetCreature, TargetType targetType)
    {
        // 对自身或友方目标：使用 Buff 时间轴（原地施法）
        if (targetType is TargetType.Self or TargetType.AnyPlayer or TargetType.AnyAlly or TargetType.Osty)
        {
            await PlaySelfBuffTimelineAsync(casterNode, targetCreature);
        }
        else
        {
            // 对敌人或其他目标：使用攻击型时间轴
            await PlayOffensiveSkillTimelineAsync(casterNode, targetCreature);
        }
    }

    /// <summary>
    /// 对自身 Buff 的 Skill 动画时间轴（原地施法）。
    /// 适用于 Defend、强化自身等对自身/友方使用的 Skill。
    /// </summary>
    public static async Task PlaySelfBuffTimelineAsync(NCreature casterNode, Creature? targetCreature)
    {
        // 等待任何正在播放的攻击动画结束，避免 Spine 动画冲突
        await ChizuruAnimationCoordinator.BeginSkillAsync();

        var room = NCombatRoom.Instance;
        if (room == null)
        {
            ChizuruAnimationCoordinator.EndSkill();
            return;
        }

        var selfBuffVfxEnabled = ChizuruVfxSettings.IsSelfBuffSkillVfxEnabled;

        try
        {
            var casterPos = casterNode.GlobalPosition;
            var targetPos = targetCreature != null
                ? room.GetCreatureNode(targetCreature)?.GlobalPosition ?? casterPos
                : casterPos;

            // === 阶段 1: 语音 (异步开始，不阻塞) ===
            _ = ChizuruAudioService.TryPlaySkillVoiceAsync();

            // === 阶段 2: 直接从准备阶段开始（u2_buff_ready → u2_buff_play）===
            PlaySpineAnimation(casterNode, "u2_buff_ready", loop: false);
            QueueSpineAnimation(casterNode, "u2_buff_play", delay: 0f, loop: false, mixDuration: 0.15f);

            Node? ready1 = null;
            Node? readyF = null;
            Node? readyGlow = null;
            Node? playF = null;
            Node? playGlow = null;
            Node? targetF = null;
            Node? targetB = null;
            Node? targetGlow = null;
            Node? targetGlow1 = null;

            if (selfBuffVfxEnabled)
            {
                // 直接开始 ready_1
                ready1 = SpawnVfx(room, VfxUniqueBuffReady1, ref _cachedReady1, casterPos);
                PlayAnimation(ready1);

                // SFX 同时触发
                ChizuruAudioService.TryPlaySkillReadySfx();

                // ready_1 播放 0.05s 后，ready_f 和 ready_glow 开始
                await Task.Delay((int)(Ready1Duration * 1000));
                readyF = SpawnVfx(room, VfxUniqueBuffReadyF, ref _cachedReadyF, casterPos);
                readyGlow = SpawnVfx(room, VfxUniqueBuffReadyGlow, ref _cachedReadyGlow, casterPos);
                PlayAnimation(readyF);
                PlayAnimation(readyGlow);

                // ready_f/glow 播放 0.27s 后，play VFX 开始（ready_f/glow 继续播放）
                await Task.Delay((int)(PlayStartDelay * 1000));
                playF = SpawnVfx(room, VfxUniqueBuffPlayF, ref _cachedPlayF, casterPos);
                playGlow = SpawnVfx(room, VfxUniqueBuffPlayGlow, ref _cachedPlayGlow, casterPos);
                PlayAnimation(playF);
                PlayAnimation(playGlow);

                // 等待 ready_f/glow 播放完毕（总 ready 时长 0.47s，已过去 PlayStartDelay）
                var readyRemaining = ReadyDuration - PlayStartDelay;
                if (readyRemaining > 0)
                {
                    await Task.Delay((int)(readyRemaining * 1000));
                }
                // ready_f/glow 播放完毕，独立清理（不影响 play VFX）
                QueueFreeVfx(readyF);
                QueueFreeVfx(readyGlow);

                // play VFX 继续播放
                // 等待 u2_buff_play 播放到 1s 时，触发 target + b_idle_to_idle（mix 衔接）
                var readyDur = GetSpineAnimationDuration(casterNode, "u2_buff_ready");
                var u2PlayDur = GetSpineAnimationDuration(casterNode, "u2_buff_play");
                // u2_buff_play 播放到 1s 的时间点（从 u2_buff_ready 开始）= ready - mix + 1.0s
                var u2PlayTargetTimeFromStart = readyDur - 0.15f + 1.0f;
                // 已过去时间（从 u2_buff_ready 开始）= Ready1Duration + PlayStartDelay + readyRemaining
                var elapsedSinceStart = Ready1Duration + PlayStartDelay + readyRemaining;
                var waitForU2PlayTarget = u2PlayTargetTimeFromStart - elapsedSinceStart;
                if (waitForU2PlayTarget > 0)
                {
                    await Task.Delay((int)(waitForU2PlayTarget * 1000));
                }

                // === 阶段 5: u2_buff_play 播放完毕后，释放锁并触发统一收尾 ===
                // 等待 u2_buff_play 剩余时间（从当前到 u2_buff_play 结束）
                // 已过去时间 = Ready1Duration + PlayStartDelay + readyRemaining + waitForU2PlayTarget
                // u2_buff_play 总时长 = PlayDuration (1.40s)，从 ready 结束后开始
                // 简化：等待 u2_buff_play 剩余部分
                var u2PlayRemaining = PlayDuration - 1.0f; // u2_buff_play 已播放到 1s，还剩 0.4s
                if (u2PlayRemaining > 0)
                {
                    await Task.Delay((int)(u2PlayRemaining * 1000));
                }

                // 清理主动画 VFX
                QueueFreeVfx(playF);
                QueueFreeVfx(playGlow);
                QueueFreeVfx(ready1);

                // 释放 Skill 锁 + 触发统一收尾
                ChizuruAnimationCoordinator.EndSkill(ChizuruAnimationCoordinator.FinishingType.SelfBuffSkill, casterNode);
            }
            else
            {
                // VFX 关闭时，只播放 Spine 动画和 SFX，跳过所有 VFX
                // SFX 同时触发
                ChizuruAudioService.TryPlaySkillReadySfx();

                // 等待完整的 Spine 动画时间（u2_buff_ready + u2_buff_play）
                await Task.Delay((int)((ReadyDuration + PlayDuration) * 1000));

                // 释放 Skill 锁 + 触发统一收尾
                ChizuruAnimationCoordinator.EndSkill(ChizuruAnimationCoordinator.FinishingType.SelfBuffSkill, casterNode);
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruSkillAnimator] PlaySelfBuffTimelineAsync error: {ex.Message}");
        }
        finally
        {
            // 确保锁一定被释放（如果 EndSkill 还没被调用的话）
            if (ChizuruAnimationCoordinator.IsSkillPlaying)
            {
                ChizuruAnimationCoordinator.EndSkill();
            }
        }
    }



    /// <summary>
    /// 对自身 Buff 的 Skill 动画序列（支持连续多张 Skill 牌循环播放）。
    /// 
    /// 参考攻击序列的设计：
    /// - 准备阶段（u2_buff_ready + 前置VFX）只执行一次
    /// - 循环阶段：循环播放 u2_buff_play Spine + play_b VFX（每段覆盖上一段）
    /// - 收尾阶段：等确认没有新段后，才执行 target VFX → b_idle_to_idle → idle
    /// </summary>
    public static async Task PlaySelfBuffSequenceAsync(
        NCreature casterNode, Creature? targetCreature, ChizuruSkillSequenceManager.ISkillSequenceState sequenceState,
        bool skipReadyPhase = false)
    {
        // 注意：不调用 BeginSkillAsync()，锁由 SkillSequence.PlaySkillSequenceAsync() 管理

        var room = NCombatRoom.Instance;
        if (room == null)
        {
            return;
        }

        var selfBuffVfxEnabled = ChizuruVfxSettings.IsSelfBuffSkillVfxEnabled;

        // 用于在循环结束后执行收尾的 VFX 引用
        Node? ready1 = null;
        Node? playF = null;
        Node? playGlow = null;

        try
        {
            var casterPos = casterNode.GlobalPosition;
            var targetPos = targetCreature != null
                ? room.GetCreatureNode(targetCreature)?.GlobalPosition ?? casterPos
                : casterPos;

            // === 阶段 1: 语音 (异步开始，不阻塞，只播放一次) ===
            _ = ChizuruAudioService.TryPlaySkillVoiceAsync();

            // === 准备阶段（只执行一次）：播放到 u2_buff_play 开始 ===
            if (!sequenceState.HasPrepared)
            {
                // Spine: u2_buff_ready → u2_buff_play（直接从 u2_buff_ready 开始）
                PlaySpineAnimation(casterNode, "u2_buff_ready", loop: false);
                QueueSpineAnimation(casterNode, "u2_buff_play", delay: 0f, loop: false, mixDuration: 0.15f);

                if (selfBuffVfxEnabled)
                {
                    // ready_1 在 u2_buff_ready 开始时立即播放
                    ready1 = SpawnVfx(room, VfxUniqueBuffReady1, ref _cachedReady1, casterPos);
                    PlayAnimation(ready1);

                    // SFX 同时触发（只播放一次）
                    ChizuruAudioService.TryPlaySkillReadySfx();

                    // ready_1 播放 0.05s 后，ready_f 和 ready_glow 开始
                    await Task.Delay((int)(Ready1Duration * 1000));
                    var readyF = SpawnVfx(room, VfxUniqueBuffReadyF, ref _cachedReadyF, casterPos);
                    var readyGlow = SpawnVfx(room, VfxUniqueBuffReadyGlow, ref _cachedReadyGlow, casterPos);
                    PlayAnimation(readyF);
                    PlayAnimation(readyGlow);

                    // ready_f/glow 播放 0.27s 后，play VFX 开始
                    await Task.Delay((int)(PlayStartDelay * 1000));
                    playF = SpawnVfx(room, VfxUniqueBuffPlayF, ref _cachedPlayF, casterPos);
                    playGlow = SpawnVfx(room, VfxUniqueBuffPlayGlow, ref _cachedPlayGlow, casterPos);
                    PlayAnimation(playF);
                    PlayAnimation(playGlow);

                    // 等待 ready_f/glow 播放完毕
                    var readyRemaining = ReadyDuration - PlayStartDelay;
                    if (readyRemaining > 0)
                    {
                        await Task.Delay((int)(readyRemaining * 1000));
                    }
                    QueueFreeVfx(readyF);
                    QueueFreeVfx(readyGlow);
                }
                else
                {
                    // VFX 关闭时，只播放 SFX
                    ChizuruAudioService.TryPlaySkillReadySfx();
                    // 等待到 u2_buff_play 开始
                    await Task.Delay((int)(ReadyDuration * 1000));
                }

                sequenceState.MarkPrepared();
            }

            // ===== Skill 循环（事件驱动，循环播放 u2_buff_play + play_b VFX）=====
            var hitIndex = sequenceState.GetCurrentHitIndex();
            while (true)
            {
                if (sequenceState.IsCancelled) break;

                // 尝试消耗一段 Skill
                if (!sequenceState.ConsumePendingHit())
                {
                    if (sequenceState.IsLastHit)
                    {
                        var hasNewHit = await sequenceState.WaitForNewHitAsync();
                        if (!hasNewHit) break;
                        continue;
                    }

                    await Task.Delay(20);
                    continue;
                }

                // 循环播放 u2_buff_play Spine 动画（覆盖上一段）
                PlaySpineAnimation(casterNode, "u2_buff_play", loop: false);

                // 每段都播放 chizuru_1060_unique_buff_play_b VFX
                Node? playBVfx = null;
                if (selfBuffVfxEnabled)
                {
                    playBVfx = SpawnVfx(room, VfxUniqueBuffPlayB, ref _cachedPlayB, casterPos);
                    PlayAnimation(playBVfx);
                }

                // 等待 u2_buff_play 播放完毕
                await Task.Delay((int)(DurU2BuffPlay * 1000));

                // 清理本段的 play_b VFX
                QueueFreeVfx(playBVfx);

                // 通知该段动画已完成
                sequenceState.CompleteHit(hitIndex);

                if (sequenceState.IsCancelled) break;

                hitIndex++;

                // 小段间隔
                if (!sequenceState.IsLastHit)
                {
                    await Task.Delay(10);
                }
            }

            if (sequenceState.IsCancelled)
            {
                // 取消时清理已生成的 VFX
                QueueFreeVfx(ready1);
                QueueFreeVfx(playF);
                QueueFreeVfx(playGlow);
                return;
            }

            // 返回前检查：是否有新 hit 在收尾动画开始前加入
            if (sequenceState.HasPendingHits)
            {
                return;
            }

            // 循环结束后，不播放收尾动画，由 Coordinator 统一管理
            // 收尾 = b_idle_to_idle + target VFX + glow VFX + b_idle_to_idle VFX + idle
            // 清理所有 VFX
            QueueFreeVfx(ready1);
            QueueFreeVfx(playF);
            QueueFreeVfx(playGlow);

            // 不调用 EndSkill()，锁由 SkillSequence.PlaySkillSequenceAsync() 统一管理
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruSkillAnimator] PlaySelfBuffSequenceAsync error: {ex.Message}");
        }
    }

    /// <summary>
    /// 千鹤防御 Skill 时间轴。
    /// 
    /// 播放 defense_ready → defense_play Spine 动画，同步 system_buff_shield VFX。
    /// 在格挡瞬间（~0.700s）触发护盾音效和防御语音。
    /// 不包含粒子特效（按项目需求跳过粒子部分）。
    /// 
    /// 时间轴：
    ///   0.000s   defense_ready 开始 + shield VFX（b/b2/f1/f2）启动
    ///   0.467s   defense_play 开始
    ///   0.700s   格挡瞬间 → 护盾音效（system_buff_shield.wav）
    ///   1.167s   defense_play 结束
    ///   1.634s   shield VFX 播放完毕（收尾 + 回到 idle）
    /// </summary>
    public static async Task PlayDefenseTimelineAsync(NCreature casterNode)
    {
        await ChizuruAnimationCoordinator.BeginSkillAsync();

        var room = NCombatRoom.Instance;
        if (room == null)
        {
            ChizuruAnimationCoordinator.EndSkill();
            return;
        }

        try
        {
            var casterPos = casterNode.GlobalPosition;

            // === 获取 Spine 动画时长 ===
            float durDefenseReady = GetSpineAnimationDuration(casterNode, "defense_ready");
            float durDefensePlay  = GetSpineAnimationDuration(casterNode, "defense_play");
            float durBIdleToIdle  = GetSpineAnimationDuration(casterNode, "b_idle_to_idle");

            // === [0ms] Spine: defense_ready → defense_play ===
            PlaySpineAnimation(casterNode, "defense_ready", loop: false);
            QueueSpineAnimation(casterNode, "defense_play", delay: 0f, loop: false, mixDuration: 0.15f);

            // === [0ms] VFX: system_buff_shield（b/b2/f1/f2，不含粒子）===
            Node? shieldB = null;
            Node? shieldB2 = null;
            Node? shieldF1 = null;
            Node? shieldF2 = null;

            shieldB = SpawnVfx(room, VfxShieldB, ref _cachedShieldB, casterPos);
            shieldB2 = SpawnVfx(room, VfxShieldB2, ref _cachedShieldB2, casterPos);
            shieldF1 = SpawnVfx(room, VfxShieldF1, ref _cachedShieldF1, casterPos);
            shieldF2 = SpawnVfx(room, VfxShieldF2, ref _cachedShieldF2, casterPos);
            PlayAnimation(shieldB);
            PlayAnimation(shieldB2);
            PlayAnimation(shieldF1);
            PlayAnimation(shieldF2);

            // === 防御语音（异步，不阻塞主时间轴）===
            // 语音选择不影响游戏状态，使用 System.Environment.TickCount 避免联机差异
            var voicePath = DefenseVoicePool[System.Environment.TickCount % DefenseVoicePool.Length];
            _ = ChizuruAudioService.TryPlaySfx(voicePath, 0.8f);

            // === 等待 defense_ready 播放完毕（约 0.467s）===
            await Task.Delay((int)(durDefenseReady * 1000));

            // === defense_play 进行中 ===
            // 格挡瞬间在 defense_play ~0.233s 处（即总时间 0.467 + 0.233 = 0.700s）
            float blockMomentDelay = 0.233f;
            await Task.Delay((int)(blockMomentDelay * 1000));

            // 格挡瞬间：护盾音效
            ChizuruAudioService.TryPlaySfx(SfxShieldPath);

            // === 等待 defense_play 剩余时间 ===
            float remainingPlayTime = durDefensePlay - blockMomentDelay;
            if (remainingPlayTime > 0)
            {
                await Task.Delay((int)(remainingPlayTime * 1000));
            }

            // === defense_play 结束 → b_idle_to_idle → idle ===
            PlaySpineAnimation(casterNode, "b_idle_to_idle", loop: false, mixDuration: 0.167f);

            var bIdleToIdleB = SpawnVfx(room, VfxBIdleToIdleB, ref _cachedBIdleToIdleB, casterPos);
            var bIdleToIdleF = SpawnVfx(room, VfxBIdleToIdleF, ref _cachedBIdleToIdleF, casterPos);
            PlayAnimation(bIdleToIdleB);
            PlayAnimation(bIdleToIdleF);

            // b_idle_to_idle 粒子特效（延迟 67ms）
            _ = DelayedSpawnAndTriggerParticleVfx(room, VfxBIdleToIdleParticles,
                new Vector2(casterPos.X, casterPos.Y + 70), 0.6f, 0f, 67);

            await Task.Delay((int)(durBIdleToIdle * 1000));

            PlaySpineAnimation(casterNode, "idle", loop: true);

            // === 清理 VFX ===
            QueueFreeVfx(shieldB);
            QueueFreeVfx(shieldB2);
            QueueFreeVfx(shieldF1);
            QueueFreeVfx(shieldF2);
            QueueFreeVfx(bIdleToIdleB);
            QueueFreeVfx(bIdleToIdleF);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruSkillAnimator] PlayDefenseTimelineAsync error: {ex.Message}");
        }
        finally
        {
            ChizuruAnimationCoordinator.EndSkill();
        }
    }

    /// <summary>
    /// 千鹤防御 Skill 序列时间轴（支持短时间内连续打出多张 Defend 时循环播放）。
    ///
    /// 参考 PlaySelfBuffSequenceAsync 的序列模式：
    /// - 准备阶段（defense_ready + VFX 启动）只执行一次
    /// - 循环阶段：循环播放 defense_play Spine，每段触发防御语音和护盾音效
    /// - 收尾阶段：等确认没有新段后，回到 idle + 清理 VFX
    ///
    /// 时间轴：
    ///   准备阶段（只执行一次）：
    ///     0.000s   defense_ready 开始 + shield VFX（b/b2/f1/f2）启动
    ///     0.467s   defense_play 开始
    ///
    ///   每个防御段：
    ///     0.000s   defense_play（覆盖上一段）
    ///     0.000s   防御语音（异步）
    ///     0.700s   格挡瞬间 → 护盾音效（system_buff_shield.wav）
    ///     1.167s   段结束（最后一段会进行收尾）
    ///
    ///   收尾阶段（只在最后一段）：
    ///     1.167s   defense_play 结束 → b_idle_to_idle→idle
    ///     1.634s   shield VFX 清理完毕
    /// </summary>
    public static async Task PlayDefenseSequenceAsync(
        NCreature casterNode, ChizuruDefenseSequenceManager.IDefenseSequenceState sequenceState)
    {
        await ChizuruAnimationCoordinator.BeginSkillAsync();

        var room = NCombatRoom.Instance;
        if (room == null)
        {
            ChizuruAnimationCoordinator.EndSkill();
            return;
        }

        Node? shieldB = null;
        Node? shieldB2 = null;
        Node? shieldF1 = null;
        Node? shieldF2 = null;

        try
        {
            var casterPos = casterNode.GlobalPosition;
            float durDefenseReady = GetSpineAnimationDuration(casterNode, "defense_ready");
            float durDefensePlay  = GetSpineAnimationDuration(casterNode, "defense_play");
            float durBIdleToIdle  = GetSpineAnimationDuration(casterNode, "b_idle_to_idle");

            // === 准备阶段（只执行一次）===
            if (!sequenceState.HasPrepared)
            {
                // Spine: defense_ready → defense_play
                PlaySpineAnimation(casterNode, "defense_ready", loop: false);
                QueueSpineAnimation(casterNode, "defense_play", delay: 0f, loop: false, mixDuration: 0.15f);

                // VFX: system_buff_shield（b/b2/f1/f2，不含粒子）
                shieldB = SpawnVfx(room, VfxShieldB, ref _cachedShieldB, casterPos);
                shieldB2 = SpawnVfx(room, VfxShieldB2, ref _cachedShieldB2, casterPos);
                shieldF1 = SpawnVfx(room, VfxShieldF1, ref _cachedShieldF1, casterPos);
                shieldF2 = SpawnVfx(room, VfxShieldF2, ref _cachedShieldF2, casterPos);
                PlayAnimation(shieldB);
                PlayAnimation(shieldB2);
                PlayAnimation(shieldF1);
                PlayAnimation(shieldF2);

                // 等待 defense_ready 播放完毕
                await Task.Delay((int)(durDefenseReady * 1000));

                sequenceState.MarkPrepared();
            }

            // ===== 防御循环（事件驱动，循环播放 defense_play）=====
            var hitIndex = sequenceState.GetCurrentHitIndex();
            GD.Print($"[ChizuruSkillAnimator] Defense loop starting, hitIndex={hitIndex}, HasPendingHits={sequenceState.HasPendingHits}");
            while (true)
            {
                if (sequenceState.IsCancelled)
                {
                    GD.Print($"[ChizuruSkillAnimator] Defense loop cancelled");
                    break;
                }

                if (!sequenceState.ConsumePendingHit())
                {
                    if (sequenceState.IsLastHit)
                    {
                        GD.Print($"[ChizuruSkillAnimator] Defense loop: IsLastHit=true, waiting for new hit...");
                        var hasNewHit = await sequenceState.WaitForNewHitAsync();
                        GD.Print($"[ChizuruSkillAnimator] Defense loop: WaitForNewHitAsync returned {hasNewHit}");
                        if (!hasNewHit) break;
                        continue;
                    }

                    await Task.Delay(20);
                    continue;
                }

                GD.Print($"[ChizuruSkillAnimator] Defense loop: playing defense_play for hitIndex={hitIndex}");

                // 循环播放 defense_play Spine（覆盖上一段）
                PlaySpineAnimation(casterNode, "defense_play", loop: false);

                // 每次防御段都重新触发 shield VFX（b/b2/f1/f2）
                if (shieldB != null) PlayAnimation(shieldB);
                if (shieldB2 != null) PlayAnimation(shieldB2);
                if (shieldF1 != null) PlayAnimation(shieldF1);
                if (shieldF2 != null) PlayAnimation(shieldF2);

                // 防御语音（异步，不阻塞主时间轴）
                // 语音选择不影响游戏状态，使用 System.Environment.TickCount 避免联机差异
                var voicePath = DefenseVoicePool[System.Environment.TickCount % DefenseVoicePool.Length];
                _ = ChizuruAudioService.TryPlaySfx(voicePath, 0.8f);

                // 等待格挡瞬间（defense_play ~0.233s处，即总时间 ~0.700s）
                await Task.Delay((int)(0.233f * 1000));

                // 格挡瞬间：护盾音效 + 粒子特效
                ChizuruAudioService.TryPlaySfx(SfxShieldPath);

                // 播放粒子特效（pat2 + pat3），根据 cfx 配置播放两次
                // 第一次：立即播放
                var shadowVfx1 = SpawnVfx(room, VfxDebuffResistShadow, ref _cachedDebuffResistShadow, casterPos);
                if (shadowVfx1 != null)
                {
                    TriggerParticleVfx(shadowVfx1);
                    // 833ms 后播放第二次，使用 Godot Timer 在主线程执行，避免 Task.Run 后台线程访问节点
                    var tree = room.GetTree();
                    if (tree != null)
                    {
                        _ = ScheduleParticleVfxReplay(tree, shadowVfx1, 833, 800);
                    }
                    else
                    {
                        // 回退：直接清理
                        QueueFreeVfx(shadowVfx1);
                    }
                }

                // 等待 defense_play 剩余时间
                float remainingPlayTime = durDefensePlay - 0.233f;
                if (remainingPlayTime > 0)
                {
                    await Task.Delay((int)(remainingPlayTime * 1000));
                }

                // 动画完成后释放锁，让当前防御卡完成执行
                // 下一张防御卡可以通过 AddHit 进入序列
                GD.Print($"[ChizuruSkillAnimator] Defense loop: CompleteHit({hitIndex})");
                sequenceState.CompleteHit(hitIndex);

                hitIndex++;
            }

            GD.Print($"[ChizuruSkillAnimator] Defense loop ended, hitIndex={hitIndex}, IsCancelled={sequenceState.IsCancelled}");

            // 循环结束（无新段）→ 收尾
            if (!sequenceState.IsCancelled)
            {
                GD.Print($"[ChizuruSkillAnimator] Defense: entering cleanup phase");
                // defense_play 结束 → b_idle_to_idle → idle loop
                PlaySpineAnimation(casterNode, "b_idle_to_idle", loop: false, mixDuration: 0.167f);

                var bIdleToIdleB = SpawnVfx(room, VfxBIdleToIdleB, ref _cachedBIdleToIdleB, casterPos);
                var bIdleToIdleF = SpawnVfx(room, VfxBIdleToIdleF, ref _cachedBIdleToIdleF, casterPos);
                PlayAnimation(bIdleToIdleB);
                PlayAnimation(bIdleToIdleF);

                // b_idle_to_idle 粒子特效（延迟 67ms）
                _ = DelayedSpawnAndTriggerParticleVfx(room, VfxBIdleToIdleParticles,
                    new Vector2(casterPos.X, casterPos.Y + 70), 0.6f, 0f, 67);

                // === 在收尾动画开始时释放锁，让下一张牌可以开始 ===
                ChizuruAnimationCoordinator.EndSkill();

                await Task.Delay((int)(durBIdleToIdle * 1000));

                PlaySpineAnimation(casterNode, "idle", loop: true);

                // 等待 VFX 残留（467ms），满足 1634ms VFX 清理完毕
                await Task.Delay((int)(durDefenseReady * 1000));

                // 清理 VFX
                QueueFreeVfx(shieldB);
                QueueFreeVfx(shieldB2);
                QueueFreeVfx(shieldF1);
                QueueFreeVfx(shieldF2);
                QueueFreeVfx(bIdleToIdleB);
                QueueFreeVfx(bIdleToIdleF);
                GD.Print($"[ChizuruSkillAnimator] Defense: cleanup completed");
            }
            else
            {
                // 如果被取消，也要释放锁
                GD.Print($"[ChizuruSkillAnimator] Defense: cancelled, releasing skill lock");
                ChizuruAnimationCoordinator.EndSkill();
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruSkillAnimator] PlayDefenseSequenceAsync error: {ex.Message}\n{ex.StackTrace}");
            ChizuruAnimationCoordinator.EndSkill();
        }
    }

    /// <summary>
    /// 对敌人的 Skill 动画时间轴（攻击型/指向型），带效果回调。
    /// 基于 Spine 动画时长自动计算，适用于对敌人使用的 Skill。
    /// 在 u1_attack_play 阶段调用 <paramref name="onEffect"/> 执行卡牌效果（伤害、Power 等）。
    /// 收尾阶段由 ChizuruAnimationCoordinator 统一管理。
    /// </summary>
    /// <param name="skipReadyPhase">为 true 时跳过 u1_attack_ready 阶段，直接从 u1_attack_play 开始，用于攻击动画后快速衔接。</param>
    public static async Task PlayOffensiveSkillTimelineAsync(NCreature casterNode, Creature? targetCreature, Func<Task>? onEffect = null, bool skipReadyPhase = false)
    {
        await ChizuruAnimationCoordinator.BeginSkillAsync();

        // 攻击→Skill 衔接时，Coordinator 已设置 skipReadyPhase 标志
        if (!skipReadyPhase)
        {
            skipReadyPhase = ChizuruAnimationCoordinator.ConsumeSkipReadyPhase();
        }

        var room = NCombatRoom.Instance;
        if (room == null)
        {
            ChizuruAnimationCoordinator.EndSkill();
            return;
        }

        var offensiveVfxEnabled = ChizuruVfxSettings.IsOffensiveSkillVfxEnabled;

        try
        {
            var casterPos = casterNode.GlobalPosition;
            Vector2 targetPos = casterPos;
            
            // 回退获取目标
            if (targetCreature == null)
            {
                var enemyNode = room.CreatureNodes.FirstOrDefault(c => !c.Entity.IsPlayer);
                if (enemyNode != null) targetCreature = enemyNode.Entity;
            }
            
            if (targetCreature != null)
            {
                var targetNode = room.GetCreatureNode(targetCreature);
                if (targetNode != null) targetPos = GetTargetPosition(targetNode);
            }

            // === 获取 Spine 动画时长 ===
            float durU1Ready     = GetSpineAnimationDuration(casterNode, "u1_attack_ready");
            float durU1Play      = GetSpineAnimationDuration(casterNode, "u1_attack_play");
            float durU1End       = GetSpineAnimationDuration(casterNode, "u1_attack_end");
            
            GD.Print($"[ChizuruSkillAnimator] Spine durations: u1_ready={durU1Ready:F3}s, u1_play={durU1Play:F3}s, u1_end={durU1End:F3}s");

            // === [0ms] 语音 + Spine 序列 ===
            _ = ChizuruAudioService.TryPlaySkillVoiceAsync();

            if (skipReadyPhase)
            {
                // 快速衔接模式：跳过 u1_attack_ready，直接从 u1_attack_play 开始
                PlaySpineAnimation(casterNode, "u1_attack_play", loop: false);
                QueueSpineAnimation(casterNode, "u1_attack_end", delay: 0f, loop: false, mixDuration: 0.15f);
            }
            else
            {
                // 标准模式：完整时间轴 u1_attack_ready → u1_attack_play → u1_attack_end
                PlaySpineAnimation(casterNode, "u1_attack_ready", loop: false);
                QueueSpineAnimation(casterNode, "u1_attack_play", delay: 0f, loop: false, mixDuration: 0.15f);
                QueueSpineAnimation(casterNode, "u1_attack_end", delay: 0f, loop: false, mixDuration: 0.15f);
            }
            
            Node2D? readyVfx = null;
            Node2D? target1Vfx = null;
            Node2D? targetPati1Vfx = null;
            Node2D? target2Vfx = null;
            Node2D? playVfx = null;
            
            // 粒子特效节点
            Node2D? readyPati1Particles = null;
            Node2D? targetPati1Particles = null;
            Node2D? playPati1Particles = null;
            Node2D? playPati2Particles = null;

            // SFX 在 u1_attack_ready 开始时立即播放（同步执行确保生效）
            float sfxDelay = 0.15f;
            _ = Task.Run(async () =>
            {
                await Task.Delay((int)(sfxDelay * 1000));
                // 使用 CallDeferred 确保在主线程执行音频播放
                Callable.From(() =>
                {
                    ChizuruAudioService.TryPlaySfx("res://YukiMod/skins/chizuru/audio/voices/sfx/skill/skill_attack_ready.wav");
                }).CallDeferred();
            });

            if (offensiveVfxEnabled)
            {
                // 计算目标 VFX 缩放（基于 Bounds）
                var targetScale = Vector2.One;
                if (targetCreature != null)
                {
                    var targetNode = room.GetCreatureNode(targetCreature);
                    if (targetNode != null)
                    {
                        targetPos = GetTargetPosition(targetNode);
                        var boundsSize = GetTargetBoundsSize(targetNode);
                        targetScale = CalculateVfxScaleFromBounds(boundsSize);
                    }
                }

                if (skipReadyPhase)
                {
                    // 快速衔接模式：跳过 ready 阶段 VFX，直接播放 play VFX + target_2
                    if (targetCreature != null)
                    {
                        target2Vfx = SpawnCompositeVfx(room, "chizuru_1060_u1_attack_target_2", targetPos, targetScale);
                    }
                    playVfx = SpawnCompositeVfx(room, "chizuru_1060_u1_attack_play", casterPos);
                    
                    playPati1Particles = SpawnVfx(room, VfxU1AttackPlayPati1, ref _cachedU1AttackPlayPati1, casterPos) as Node2D;
                    if (playPati1Particles != null) TriggerParticleVfx(playPati1Particles);
                    
                    playPati2Particles = SpawnVfx(room, VfxU1AttackPlayPati2, ref _cachedU1AttackPlayPati2, casterPos) as Node2D;
                    if (playPati2Particles != null) TriggerParticleVfx(playPati2Particles);
                }
                else
                {
                    // 标准模式：完整 VFX 时间轴
                    // === u1_attack_ready 播放到 0.15s，spawn ready VFX + target_1 ===
                    float readyVfxDelay = 0.15f;
                    await Task.Delay((int)(readyVfxDelay * 1000));
                    readyVfx = SpawnCompositeVfx(room, "chizuru_1060_u1_attack_ready", casterPos);
                    
                    // === ready_pati1 粒子特效 ===
                    readyPati1Particles = SpawnVfx(room, VfxU1AttackReadyPati1, ref _cachedU1AttackReadyPati1, casterPos) as Node2D;
                    if (readyPati1Particles != null) TriggerParticleVfx(readyPati1Particles);

                    // === [与 ready 同步] Target VFX: target_1 在目标位置播放 ===
                    if (targetCreature != null)
                    {
                        target1Vfx = SpawnCompositeVfx(room, "chizuru_1060_u1_attack_target_1", targetPos, targetScale);
                        
                        // === target_pati1 粒子特效 ===
                        targetPati1Particles = SpawnVfx(room, VfxU1AttackTargetPati1, ref _cachedU1AttackTargetPati1, targetPos, targetScale) as Node2D;
                        if (targetPati1Particles != null) TriggerParticleVfx(targetPati1Particles);
                    }

                    // ready VFX 播放 u1_attack_ready 剩余时间 + mix 时间
                    float readyVfxDuration = durU1Ready - 0.15f + 0.15f;
                    await Task.Delay((int)(readyVfxDuration * 1000));
                    QueueFreeVfx(readyVfx);
                    QueueFreeVfx(readyPati1Particles);

                    // target_1 动画时长 0.467s，与 ready 同时开始
                    float target1Duration = 0.467f;
                    float target1Elapsed = readyVfxDuration; // target_1 与 ready 同时开始，已播放了 readyVfxDuration
                    float target1Remaining = target1Duration - target1Elapsed;
                    
                    // target_pati1 烟雾特效：与 target_1 同步生成，不阻塞主时间轴
                    if (targetCreature != null)
                    {
                        targetPati1Vfx = SpawnCompositeVfx(room, "chizuru_1060_u1_attack_target_pati1_only", targetPos, targetScale);
                    }
                    
                    // 异步清理 target_pati1（不阻塞 target_1 → target_2 衔接）
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(1500);
                        Callable.From(() => QueueFreeVfx(targetPati1Vfx)).CallDeferred();
                        Callable.From(() => QueueFreeVfx(targetPati1Particles)).CallDeferred();
                    });
                    
                    // 等待 target_1 播放完毕后立即衔接 target_2
                    if (target1Remaining > 0)
                    {
                        await Task.Delay((int)(target1Remaining * 1000));
                    }
                    QueueFreeVfx(target1Vfx);

                    // === target_1 播放完毕后，同步播放 target_2 + u1_attack_play VFX ===
                    if (targetCreature != null)
                    {
                        target2Vfx = SpawnCompositeVfx(room, "chizuru_1060_u1_attack_target_2", targetPos, targetScale);
                    }
                    playVfx = SpawnCompositeVfx(room, "chizuru_1060_u1_attack_play", casterPos);
                    
                    // === play_pati1 + play_pati2 粒子特效 ===
                    playPati1Particles = SpawnVfx(room, VfxU1AttackPlayPati1, ref _cachedU1AttackPlayPati1, casterPos) as Node2D;
                    if (playPati1Particles != null) TriggerParticleVfx(playPati1Particles);
                    
                    playPati2Particles = SpawnVfx(room, VfxU1AttackPlayPati2, ref _cachedU1AttackPlayPati2, casterPos) as Node2D;
                    if (playPati2Particles != null) TriggerParticleVfx(playPati2Particles);
                }
            }

            // === u1_attack_play 阶段：执行卡牌效果（伤害、Power 等）===
            if (onEffect != null)
            {
                await onEffect();
            }

            // 计算 u1_attack_end 在 Spine 序列中的开始时间
            float u1EndStartTime = skipReadyPhase ? durU1Play : durU1Ready + durU1Play;
            
            // 当前时间轴位置（从 u1_attack_ready 开始到现在）
            float currentTimeline;
            if (skipReadyPhase)
            {
                // 快速衔接模式：直接从 u1_attack_play 开始，VFX 已同步生成
                currentTimeline = offensiveVfxEnabled ? 0f : durU1Play;
            }
            else
            {
                currentTimeline = offensiveVfxEnabled
                    ? 0.15f + (durU1Ready - 0.15f + 0.15f) + Mathf.Max(0.467f - (durU1Ready - 0.15f + 0.15f), 0f)
                    : durU1Ready + durU1Play;
            }
            
            // === 等待 u1_attack_end 播放到 0.37s，释放锁并触发统一收尾 ===
            const float U1EndFinishingTrigger = 0.37f;
            float waitFinishingFromNow = (u1EndStartTime + U1EndFinishingTrigger) - currentTimeline;
            if (waitFinishingFromNow > 0)
            {
                await Task.Delay((int)(waitFinishingFromNow * 1000));
            }

            // 清理主动画 VFX
            QueueFreeVfx(readyVfx);
            QueueFreeVfx(target1Vfx);
            QueueFreeVfx(targetPati1Vfx);
            QueueFreeVfx(target2Vfx);
            QueueFreeVfx(playVfx);
            QueueFreeVfx(readyPati1Particles);
            QueueFreeVfx(targetPati1Particles);
            QueueFreeVfx(playPati1Particles);
            QueueFreeVfx(playPati2Particles);

            // 释放 Skill 锁 + 触发统一收尾（Coordinator 检查队列后决定是否执行收尾）
            ChizuruAnimationCoordinator.EndSkill(ChizuruAnimationCoordinator.FinishingType.OffensiveSkill, casterNode);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruSkillAnimator] PlayOffensiveSkillTimelineAsync error: {ex.Message}");
            // 异常时确保锁被释放
            if (ChizuruAnimationCoordinator.IsSkillPlaying)
            {
                ChizuruAnimationCoordinator.EndSkill();
            }
        }
    }

    /// <summary>
    /// 对敌人的 Skill 动画序列（支持连续多张 Skill 牌循环播放）。
    /// 
    /// 参考 PlaySelfBuffSequenceAsync 的设计：
    /// - 准备阶段（idle_to_b_idle + u1_attack_ready + 前置VFX）只执行一次
    /// - 循环阶段：循环播放 u1_attack_play Spine + play VFX + target_2 VFX（每段覆盖上一段）
    /// - 收尾阶段由 ChizuruAnimationCoordinator 统一管理
    /// </summary>
    public static async Task PlayOffensiveSkillSequenceAsync(
        NCreature casterNode, Creature? targetCreature, ChizuruSkillSequenceManager.ISkillSequenceState sequenceState,
        bool skipReadyPhase = false)
    {
        var offensiveVfxEnabled = ChizuruVfxSettings.IsOffensiveSkillVfxEnabled;

        // 用于在循环结束后清理的 VFX 引用
        Node? idleToBIdleBVfx = null;
        Node? idleToBIdleFVfx = null;
        Node2D? target2Vfx = null;
        Node2D? playVfx = null;

        try
        {
            var room = NCombatRoom.Instance;
            if (room == null)
            {
                return;
            }

            var casterPos = casterNode.GlobalPosition;
            Vector2 targetPos = casterPos;

            // 回退获取目标
            if (targetCreature == null)
            {
                var enemyNode = room.CreatureNodes.FirstOrDefault(c => !c.Entity.IsPlayer);
                if (enemyNode != null) targetCreature = enemyNode.Entity;
            }

            if (targetCreature != null)
            {
                var targetNode = room.GetCreatureNode(targetCreature);
                if (targetNode != null) targetPos = GetTargetPosition(targetNode);
            }

            // === 获取 Spine 动画时长 ===
            float durIdleToBIdle = GetSpineAnimationDuration(casterNode, "idle_to_b_idle");
            float durU1Ready     = GetSpineAnimationDuration(casterNode, "u1_attack_ready");
            float durU1Play      = GetSpineAnimationDuration(casterNode, "u1_attack_play");
            float durU1End       = GetSpineAnimationDuration(casterNode, "u1_attack_end");

            // 计算目标 VFX 缩放（基于 Bounds）
            var targetScale = Vector2.One;
            if (targetCreature != null)
            {
                var targetNode = room.GetCreatureNode(targetCreature);
                if (targetNode != null)
                {
                    targetPos = GetTargetPosition(targetNode);
                    var boundsSize = GetTargetBoundsSize(targetNode);
                    targetScale = CalculateVfxScaleFromBounds(boundsSize);
                }
            }

            // === 阶段 1: 语音 (异步开始，不阻塞，只播放一次) ===
            _ = ChizuruAudioService.TryPlaySkillVoiceAsync();

            // === 准备阶段（只执行一次）：播放到 u1_attack_play 开始 ===
            if (!sequenceState.HasPrepared)
            {
                if (!skipReadyPhase)
                {
                    // Spine: idle_to_b_idle → u1_attack_ready → u1_attack_play
                    PlaySpineAnimation(casterNode, "idle_to_b_idle", loop: false);
                    QueueSpineAnimation(casterNode, "u1_attack_ready", delay: 0f, loop: false);
                    QueueSpineAnimation(casterNode, "u1_attack_play", delay: 0f, loop: false, mixDuration: 0.15f);

                    if (offensiveVfxEnabled)
                    {
                        // === idle_to_b_idle VFX (b + f) ===
                        idleToBIdleBVfx = SpawnVfx(room, VfxIdleToBIdleB, ref _cachedIdleB, casterPos);
                        idleToBIdleFVfx = SpawnVfx(room, VfxIdleToBIdleF, ref _cachedIdleF, casterPos);
                        PlayAnimation(idleToBIdleBVfx);
                        PlayAnimation(idleToBIdleFVfx);
                    }

                    // SFX 在 u1_attack_ready 开始时立即播放
                    float sfxDelay = durIdleToBIdle + 0.15f;
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay((int)(sfxDelay * 1000));
                        Callable.From(() =>
                        {
                            ChizuruAudioService.TryPlaySfx("res://YukiMod/skins/chizuru/audio/voices/sfx/skill/skill_attack_ready.wav");
                        }).CallDeferred();
                    });

                    if (offensiveVfxEnabled)
                    {
                        // === 等待 idle_to_b_idle + u1_attack_ready 播放到 0.15s，spawn ready VFX + target_1 ===
                        float readyVfxDelay = durIdleToBIdle + 0.15f;
                        await Task.Delay((int)(readyVfxDelay * 1000));
                        var readyVfx = SpawnCompositeVfx(room, "chizuru_1060_u1_attack_ready", casterPos);

                        // === [与 ready 同步] Target VFX: target_1 在目标位置播放 ===
                        Node2D? target1Vfx = null;
                        if (targetCreature != null)
                        {
                            target1Vfx = SpawnCompositeVfx(room, "chizuru_1060_u1_attack_target_1", targetPos, targetScale);
                        }

                        // ready VFX 播放 u1_attack_ready 剩余时间 + mix 时间
                        float readyVfxDuration = durU1Ready - 0.15f + 0.15f;
                        await Task.Delay((int)(readyVfxDuration * 1000));
                        QueueFreeVfx(readyVfx);

                        // target_1 动画时长 0.467s，与 ready 同时开始
                        float target1Duration = 0.467f;
                        float target1Elapsed = readyVfxDuration;
                        float target1Remaining = target1Duration - target1Elapsed;

                        // target_pati1 烟雾特效：与 target_1 同步生成，不阻塞主时间轴
                        Node2D? targetPati1Vfx = null;
                        if (targetCreature != null)
                        {
                            targetPati1Vfx = SpawnCompositeVfx(room, "chizuru_1060_u1_attack_target_pati1_only", targetPos, targetScale);
                        }

                        // 异步清理 target_pati1
                        _ = Task.Run(async () =>
                        {
                            await Task.Delay(1500);
                            Callable.From(() => QueueFreeVfx(targetPati1Vfx)).CallDeferred();
                        });

                        // 等待 target_1 播放完毕
                        if (target1Remaining > 0)
                        {
                            await Task.Delay((int)(target1Remaining * 1000));
                        }
                        QueueFreeVfx(target1Vfx);
                    }
                    else
                    {
                        // VFX 关闭时，等待到 u1_attack_play 开始
                        await Task.Delay((int)((durIdleToBIdle + durU1Ready) * 1000));
                    }
                }
                else
                {
                    // skipReadyPhase: 直接从 u1_attack_play 开始，跳过 idle_to_b_idle + u1_attack_ready
                    PlaySpineAnimation(casterNode, "u1_attack_play", loop: false);
                }

                sequenceState.MarkPrepared();
            }

            // ===== Skill 循环（事件驱动，循环播放 u1_attack_play + play VFX + target_2 VFX）=====
            var hitIndex = sequenceState.GetCurrentHitIndex();
            while (true)
            {
                if (sequenceState.IsCancelled) break;

                // 尝试消耗一段 Skill
                if (!sequenceState.ConsumePendingHit())
                {
                    if (sequenceState.IsLastHit)
                    {
                        var hasNewHit = await sequenceState.WaitForNewHitAsync();
                        if (!hasNewHit) break;  // 没有新 hit，退出循环
                        continue;  // 新 Skill 加入，继续循环
                    }

                    await Task.Delay(20);
                    continue;
                }

                // 循环播放 u1_attack_play Spine 动画（覆盖上一段）
                PlaySpineAnimation(casterNode, "u1_attack_play", loop: false);
                QueueSpineAnimation(casterNode, "u1_attack_end", delay: 0f, loop: false, mixDuration: 0.15f);

                // 每段都播放 play VFX + target_2 VFX
                if (offensiveVfxEnabled)
                {
                    QueueFreeVfx(playVfx);
                    QueueFreeVfx(target2Vfx);

                    if (targetCreature != null)
                    {
                        target2Vfx = SpawnCompositeVfx(room, "chizuru_1060_u1_attack_target_2", targetPos, targetScale);
                    }
                    playVfx = SpawnCompositeVfx(room, "chizuru_1060_u1_attack_play", casterPos);
                }

                // 等待 u1_attack_play 播放完毕
                await Task.Delay((int)(durU1Play * 1000));

                // 清理本段的 play VFX
                QueueFreeVfx(playVfx);
                playVfx = null;

                // 完成当前 hit
                sequenceState.CompleteHit(hitIndex);

                // 最后一段：检查是否有新 hit
                if (sequenceState.IsLastHit)
                {
                    var hasNewSkillHit = await sequenceState.WaitForNewHitAsync();
                    if (hasNewSkillHit)
                    {
                        // 清理当前 target_2 VFX，继续循环
                        QueueFreeVfx(target2Vfx);
                        target2Vfx = null;
                        hitIndex++;
                        continue;
                    }

                    // 没有新 hit，退出循环
                    break;
                }

                hitIndex++;
            }

            if (sequenceState.IsCancelled)
            {
                // 取消时清理已生成的 VFX
                QueueFreeVfx(idleToBIdleBVfx);
                QueueFreeVfx(idleToBIdleFVfx);
                QueueFreeVfx(target2Vfx);
                QueueFreeVfx(playVfx);
                return;
            }

            // ===== 等待 u1_attack_end 0.37s，释放锁并触发统一收尾 =====
            const float U1EndFinishingTrigger = 0.37f;
            await Task.Delay((int)(U1EndFinishingTrigger * 1000));

            // 清理主动画 VFX
            QueueFreeVfx(idleToBIdleBVfx);
            QueueFreeVfx(idleToBIdleFVfx);
            QueueFreeVfx(target2Vfx);
            QueueFreeVfx(playVfx);

            // 释放 Skill 锁 + 触发统一收尾
            // 不调用 EndSkill()，锁由 SkillSequence.PlaySkillSequenceAsync() 统一管理
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruSkillAnimator] PlayOffensiveSkillSequenceAsync error: {ex.Message}");
        }
    }

    // ===== 统一收尾阶段方法（由 ChizuruAnimationCoordinator 调用）=====

    /// <summary>
    /// 对敌 Skill 收尾：b_idle_to_idle Spine + VFX
    /// </summary>
    public static async Task PlayOffensiveSkillFinishingAsync(NCreature casterNode)
    {
        var room = NCombatRoom.Instance;
        if (room == null) return;

        var casterPos = casterNode.GlobalPosition;

        // 1. 播放 b_idle_to_idle Spine
        PlaySpineAnimation(casterNode, "b_idle_to_idle", loop: false, mixDuration: 0.167f);

        // 2. 延迟 50ms，生成 b_idle_to_idle VFX + 粒子
        Node? bIdleVfxB = null;
        Node? bIdleVfxF = null;
        Node? bIdleParticles = null;

        await Task.Delay(50);
        if (ChizuruAnimationCoordinator.IsFinishingCancelled) return;

        bIdleVfxB = SpawnVfx(room, VfxBIdleToIdleB, ref _cachedBIdleToIdleB, casterPos);
        bIdleVfxF = SpawnVfx(room, VfxBIdleToIdleF, ref _cachedBIdleToIdleF, casterPos);
        PlayAnimation(bIdleVfxB);
        PlayAnimation(bIdleVfxF);

        var particlePos = new Vector2(casterPos.X, casterPos.Y + 70);
        bIdleParticles = SpawnVfx(room, VfxBIdleToIdleParticles, ref _cachedBIdleToIdleParticles, particlePos);
        if (bIdleParticles is Node2D particleNode2D)
        {
            TriggerParticleVfx(particleNode2D);
        }

        // 3. 等待 b_idle_to_idle 播放完毕
        await Task.Delay((int)(DurBIdleToIdle * 1000));
        if (ChizuruAnimationCoordinator.IsFinishingCancelled) return;

        // 4. 切换到 idle
        PlaySpineAnimation(casterNode, "idle", loop: true);

        // 5. 清理 VFX
        QueueFreeVfx(bIdleVfxB);
        QueueFreeVfx(bIdleVfxF);
        QueueFreeVfx(bIdleParticles);
    }

    /// <summary>
    /// 自buff Skill 收尾：target VFX (200ms延迟) + b_idle_to_idle Spine + VFX
    /// </summary>
    public static async Task PlaySelfBuffSkillFinishingAsync(NCreature casterNode)
    {
        var room = NCombatRoom.Instance;
        if (room == null) return;

        var casterPos = casterNode.GlobalPosition;

        // 1. 播放 b_idle_to_idle Spine
        PlaySpineAnimation(casterNode, "b_idle_to_idle", loop: false, mixDuration: 0.167f);

        // 2. 延迟 200ms，生成 target_f/b VFX
        Node? targetFVfx = null;
        Node? targetBVfx = null;
        Node? targetGlowVfx = null;
        Node? targetGlow1Vfx = null;

        await Task.Delay(200);
        if (ChizuruAnimationCoordinator.IsFinishingCancelled) return;

        targetFVfx = SpawnVfx(room, VfxUniqueBuffTargetF, ref _cachedTargetF, casterPos);
        targetBVfx = SpawnVfx(room, VfxUniqueBuffTargetB, ref _cachedTargetB, casterPos);
        PlayAnimation(targetFVfx);
        PlayAnimation(targetBVfx);

        // target_glow 在 target_f 0.18s 后播放
        await Task.Delay((int)(TargetGlowDelay * 1000));
        if (ChizuruAnimationCoordinator.IsFinishingCancelled) return;

        targetGlowVfx = SpawnVfx(room, VfxUniqueBuffTargetGlow, ref _cachedTargetGlow, casterPos);
        PlayAnimation(targetGlowVfx);

        // target_glow1 在 target_f 0.50s 后播放
        await Task.Delay((int)((TargetGlow1Delay - TargetGlowDelay) * 1000));
        if (ChizuruAnimationCoordinator.IsFinishingCancelled) return;

        targetGlow1Vfx = SpawnVfx(room, VfxUniqueBuffTargetGlow1, ref _cachedTargetGlow1, casterPos);
        PlayAnimation(targetGlow1Vfx);

        // 3. 延迟 50ms，生成 b_idle_to_idle VFX + 粒子
        Node? bIdleVfxB = null;
        Node? bIdleVfxF = null;
        Node? bIdleParticles = null;

        await Task.Delay(50);
        if (ChizuruAnimationCoordinator.IsFinishingCancelled) return;

        bIdleVfxB = SpawnVfx(room, VfxBIdleToIdleB, ref _cachedBIdleToIdleB, casterPos);
        bIdleVfxF = SpawnVfx(room, VfxBIdleToIdleF, ref _cachedBIdleToIdleF, casterPos);
        PlayAnimation(bIdleVfxB);
        PlayAnimation(bIdleVfxF);

        var particlePos = new Vector2(casterPos.X, casterPos.Y + 70);
        bIdleParticles = SpawnVfx(room, VfxBIdleToIdleParticles, ref _cachedBIdleToIdleParticles, particlePos);
        if (bIdleParticles is Node2D particleNode2D)
        {
            TriggerParticleVfx(particleNode2D);
        }

        // 4. 等待 b_idle_to_idle 播放完毕
        await Task.Delay((int)(DurBIdleToIdle * 1000));
        if (ChizuruAnimationCoordinator.IsFinishingCancelled) return;

        // 5. 切换到 idle
        PlaySpineAnimation(casterNode, "idle", loop: true);

        // 6. 清理 VFX
        QueueFreeVfx(targetFVfx);
        QueueFreeVfx(targetBVfx);
        QueueFreeVfx(targetGlowVfx);
        QueueFreeVfx(targetGlow1Vfx);
        QueueFreeVfx(bIdleVfxB);
        QueueFreeVfx(bIdleVfxF);
        QueueFreeVfx(bIdleParticles);
    }

    /// <summary>
    /// 攻击收尾：b_idle_to_idle Spine + VFX
    /// （攻击方法自身已处理 attack_end + 烟雾 + 回原位）
    /// </summary>
    public static async Task PlayAttackFinishingAsync(NCreature casterNode)
    {
        var room = NCombatRoom.Instance;
        if (room == null) return;

        var casterPos = casterNode.GlobalPosition;

        // 1. 播放 b_idle_to_idle Spine
        PlaySpineAnimation(casterNode, "b_idle_to_idle", loop: false, mixDuration: 0.167f);

        // 2. 延迟 50ms，生成 b_idle_to_idle VFX + 粒子
        Node? bIdleVfxB = null;
        Node? bIdleVfxF = null;
        Node? bIdleParticles = null;

        await Task.Delay(50);
        if (ChizuruAnimationCoordinator.IsFinishingCancelled) return;

        bIdleVfxB = SpawnVfx(room, VfxBIdleToIdleB, ref _cachedBIdleToIdleB, casterPos);
        bIdleVfxF = SpawnVfx(room, VfxBIdleToIdleF, ref _cachedBIdleToIdleF, casterPos);
        PlayAnimation(bIdleVfxB);
        PlayAnimation(bIdleVfxF);

        var particlePos = new Vector2(casterPos.X, casterPos.Y + 70);
        bIdleParticles = SpawnVfx(room, VfxBIdleToIdleParticles, ref _cachedBIdleToIdleParticles, particlePos);
        if (bIdleParticles is Node2D particleNode2D)
        {
            TriggerParticleVfx(particleNode2D);
        }

        // 3. 等待 b_idle_to_idle 播放完毕
        await Task.Delay((int)(DurBIdleToIdle * 1000));
        if (ChizuruAnimationCoordinator.IsFinishingCancelled) return;

        // 4. 切换到 idle
        PlaySpineAnimation(casterNode, "idle", loop: true);

        // 5. 清理 VFX
        QueueFreeVfx(bIdleVfxB);
        QueueFreeVfx(bIdleVfxF);
        QueueFreeVfx(bIdleParticles);
    }

    /// <summary>
    /// 获取目标位置（参考 ChizuruAttackAnimator.GetTargetPosition）
    /// 以房间地板为参照，Y轴使用敌人底部位置
    /// </summary>
    internal static Vector2 GetTargetPosition(NCreature targetNode)
    {
        try
        {
            // 优先使用 CenterPos 的 X，但 Y 使用 Visuals 的 Y（更接近地板）
            var centerPos = targetNode.Visuals?.GetNodeOrNull("CenterPos") as Marker2D;
            var visuals = targetNode.Visuals;
            if (centerPos != null && GodotObject.IsInstanceValid(centerPos) && 
                visuals != null && GodotObject.IsInstanceValid(visuals))
            {
                // CenterPos 通常偏高（腰部/胸部），Visuals 更接近地板
                // 使用 CenterPos 的 X 和 Visuals 的 Y，确保 VFX 在地板上
                return new Vector2(centerPos.GlobalPosition.X, visuals.GlobalPosition.Y);
            }
        }
        catch { }

        try
        {
            if (targetNode.Visuals != null && GodotObject.IsInstanceValid(targetNode.Visuals))
                return targetNode.Visuals.GlobalPosition;
        }
        catch { }

        return targetNode.GlobalPosition;
    }

    /// <summary>
    /// 辅助方法：从复合特效配置生成并放置 VFX
    /// </summary>
    private static Node2D? SpawnCompositeVfx(Node parent, string configName, Vector2 position)
    {
        return SpawnCompositeVfx(parent, configName, position, Vector2.One);
    }
    
    /// <summary>
    /// 辅助方法：从复合特效配置生成并放置 VFX（带缩放）
    /// </summary>
    private static Node2D? SpawnCompositeVfx(Node parent, string configName, Vector2 position, Vector2 scale)
    {
        var vfxConfig = VfxConfigRegistry.GetComposite(configName);
        if (vfxConfig == null)
        {
            GD.PrintErr($"[ChizuruSkillAnimator] VFX config not found: {configName}");
            return null;
        }

        var vfxNode = CompositeVfxBuilder.BuildCompositeVfx(vfxConfig);
        if (vfxNode == null)
        {
            GD.PrintErr($"[ChizuruSkillAnimator] Failed to build VFX: {configName}");
            return null;
        }

        vfxNode.GlobalPosition = position;
        vfxNode.Scale = scale;
        parent.AddChild(vfxNode);
        
        // 启动所有子 AnimationPlayer
        foreach (var child in vfxNode.GetChildren())
        {
            if (child is AnimationPlayer animPlayer && !animPlayer.IsPlaying())
            {
                if (animPlayer.HasAnimation("animations/animation"))
                    animPlayer.Play("animations/animation");
            }
        }
        
        GD.Print($"[ChizuruSkillAnimator] Spawned VFX: {configName} at {position}, scale: {scale}");
        return vfxNode;
    }
    
    /// <summary>
    /// 获取目标 Bounds 的大小（用于调整 VFX 缩放）
    /// </summary>
    private static Vector2 GetTargetBoundsSize(NCreature targetNode)
    {
        try
        {
            var bounds = targetNode.GetNodeOrNull("Bounds") as Control;
            if (bounds != null && GodotObject.IsInstanceValid(bounds))
            {
                var rect = bounds.GetRect();
                return rect.Size;
            }
        }
        catch { }
        
        return new Vector2(244f, 288f);
    }
    
    /// <summary>
    /// 根据 Bounds 大小计算 VFX 缩放比例
    /// 基准大小：244x288（默认敌人大小）
    /// </summary>
    private static Vector2 CalculateVfxScaleFromBounds(Vector2 boundsSize, float baseWidth = 244f, float baseHeight = 288f)
    {
        if (boundsSize.X <= 0 || boundsSize.Y <= 0)
            return Vector2.One;
        
        var scaleX = boundsSize.X / baseWidth;
        var scaleY = boundsSize.Y / baseHeight;
        
        return new Vector2(scaleX, scaleY);
    }

    /// <summary>
    /// 快捷方法：在卡牌 OnPlay 中调用（已废弃，请使用 OnPlayWrapper Prefix 统一启动）
    /// </summary>
    [Obsolete("请使用 ChizuruSkillCardVfxPatch 统一启动 VFX，不要在卡牌 OnPlay 中直接调用")]
    public static async Task PlaySkillForCard(Creature caster, Creature? target)
    {
        var room = NCombatRoom.Instance;
        if (room == null) return;

        var casterNode = room.GetCreatureNode(caster);
        if (casterNode == null) return;

        await PlaySelfBuffTimelineAsync(casterNode, target);
    }

    internal static Node? SpawnVfx(Node parent, string path, ref PackedScene? cache, Vector2 position)
    {
        return SpawnVfx(parent, path, ref cache, position, Vector2.One);
    }

    internal static Node? SpawnVfx(Node parent, string path, ref PackedScene? cache, Vector2 position, Vector2 scale)
    {
        if (cache == null)
        {
            cache = ResourceLoader.Load<PackedScene>(path, cacheMode: ResourceLoader.CacheMode.Reuse);
            if (cache == null)
            {
                GD.PushError($"[ChizuruSkillAnimator] Failed to load VFX: {path}");
                return null;
            }
        }

        var instance = cache.Instantiate();
        if (instance is Node2D node2D)
        {
            node2D.GlobalPosition = position;
            node2D.Scale = scale;
        }
        parent.AddChild(instance);
        return instance;
    }

    internal static void PlayAnimation(Node? vfxNode)
    {
        if (vfxNode == null) return;

        var animPlayer = vfxNode.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
        if (animPlayer != null)
        {
            // VFX 场景的动画存放在 "animations" 库中
            animPlayer.Play("animations/animation");
        }
    }

    internal static void PlayAnimation(Node? vfxNode, string animName)
    {
        if (vfxNode == null) return;

        var animPlayer = vfxNode.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
        if (animPlayer != null)
        {
            animPlayer.Play(animName);
        }
    }

    internal static void QueueFreeVfx(Node? vfxNode)
    {
        if (vfxNode != null && GodotObject.IsInstanceValid(vfxNode))
        {
            vfxNode.QueueFree();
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

    private static async Task DelayedSpawnAndTriggerParticleVfx(NCombatRoom room, string vfxPath, Vector2 position, float scale, float rotation, int delayMs)
    {
        await Task.Delay(delayMs);
        PackedScene? cachedScene = null;
        var vfxNode = SpawnVfx(room, vfxPath, ref cachedScene, position);
        if (vfxNode is Node2D vfxNode2D)
        {
            vfxNode2D.Scale = new Vector2(scale, scale);
            vfxNode2D.Rotation = rotation;
            TriggerParticleVfx(vfxNode);
        }
    }

    /// <summary>
    /// 使用 Godot SceneTreeTimer 在主线程延迟重放粒子特效并清理，避免 Task.Run 后台线程访问 Godot 节点。
    /// </summary>
    private static async Task ScheduleParticleVfxReplay(SceneTree tree, Node shadowVfx, int replayDelayMs, int cleanupDelayMs)
    {
        try
        {
            await Task.Delay(replayDelayMs);
            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(shadowVfx))
                {
                    TriggerParticleVfx(shadowVfx);
                }
            }).CallDeferred();

            await Task.Delay(cleanupDelayMs);
            Callable.From(() => QueueFreeVfx(shadowVfx)).CallDeferred();
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruSkillAnimator] ScheduleParticleVfxReplay error: {ex.Message}");
            Callable.From(() => QueueFreeVfx(shadowVfx)).CallDeferred();
        }
    }

    // 千鹤 Spine 动画时长缓存（从 model/1060.json 提取）
    private static readonly Dictionary<string, float> SpineAnimationDurations = new()
    {
        ["idle"] = 2.667f,
        ["b_idle"] = 1.333f,
        ["idle_to_b_idle"] = 0.467f,
        ["b_idle_to_idle"] = 0.467f,
        ["attack_ready"] = 0.200f,
        ["attack_play1"] = 0.667f,
        ["attack_play2"] = 0.667f,
        ["attack_end"] = 0.467f,
        ["u1_attack_ready"] = 0.467f,
        ["u1_attack_play"] = 0.667f,
        ["u1_attack_end"] = 0.600f,
        ["u2_buff_ready"] = 0.467f,
        ["u2_buff_play"] = 1.167f,
        ["u3_buff_ready"] = 0.467f,
        ["u3_buff_play"] = 1.200f,
        ["u5_attack_ready"] = 0.200f,
        ["u5_attack_play"] = 0.667f,
        ["u5_attack_end"] = 0.467f,
        ["buff_ready"] = 0.467f,
        ["buff_play"] = 1.167f,
        ["defense_ready"] = 0.467f,
        ["defense_play"] = 1.167f,
        ["debuff_ready"] = 0.467f,
        ["debuff_play"] = 1.133f,
        ["hit"] = 0.667f,
        ["death"] = 0.167f,
        ["death_ready"] = 0.800f,
    };

    /// <summary>
    /// 获取 Spine 动画时长（秒）
    /// </summary>
    private static float GetSpineAnimationDuration(NCreature casterNode, string animName)
    {
        // 优先从缓存获取
        if (SpineAnimationDurations.TryGetValue(animName, out var cachedDuration))
        {
            return cachedDuration;
        }

        // 尝试从运行时获取
        try
        {
            var spineBody = casterNode.Visuals?.SpineBody;
            if (spineBody == null) return 0f;

            var skeleton = spineBody.GetType().GetProperty("Skeleton")?.GetValue(spineBody);
            if (skeleton == null) return 0f;

            var data = skeleton.GetType().GetProperty("Data")?.GetValue(skeleton);
            if (data == null) return 0f;

            var findAnimation = data.GetType().GetMethod("FindAnimation", new[] { typeof(string) });
            if (findAnimation == null) return 0f;

            var animation = findAnimation.Invoke(data, new object[] { animName });
            if (animation == null) return 0f;

            var durationProp = animation.GetType().GetProperty("Duration");
            if (durationProp == null) return 0f;

            return (float)durationProp.GetValue(animation);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruSkillAnimator] Failed to get animation duration for {animName}: {ex.Message}");
            return 0f;
        }
    }

    /// <summary>
    /// 播放 Spine 角色动画（立即设置）
    /// </summary>
    internal static void PlaySpineAnimation(NCreature casterNode, string animName, bool loop, float mixDuration = 0f)
    {
        var spineBody = casterNode.Visuals?.SpineBody;
        if (spineBody == null) return;

        var state = spineBody.GetAnimationState();
        state.SetAnimation(animName, loop);
        if (mixDuration > 0f)
        {
            using var trackEntry = state.GetCurrent(0);
            trackEntry?.SetMixDuration(mixDuration);
        }
    }

    /// <summary>
    /// 排队 Spine 角色动画（接在当前动画之后）
    /// </summary>
    internal static void QueueSpineAnimation(NCreature casterNode, string animName, float delay, bool loop, float mixDuration = 0f)
    {
        var spineBody = casterNode.Visuals?.SpineBody;
        if (spineBody == null) return;

        var state = spineBody.GetAnimationState();
        state.AddAnimation(animName, delay, loop);
        if (mixDuration > 0f)
        {
            using var trackEntry = state.GetCurrent(0);
            trackEntry?.SetMixDuration(mixDuration);
        }
    }
}
