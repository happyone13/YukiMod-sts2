using chizuruCharacter.chizuruCharacterCode.Patches;
using chizuruCharacter.chizuruCharacterCode.Settings;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using MegaCrit.Sts2.Core.ValueProps;

namespace chizuruCharacter.chizuruCharacterCode.Services;

/// <summary>
/// 千鹤角色的攻击动画控制器 —— 两段式伤害冲撞攻击动画 + Spine VFX
///
/// 动画流程：
/// attack_ready (0.15s)
///     → 后撤蓄力 (0.08s)
///     → 冲锋 (0.08s)
///     → 【attack_play1 (0.67s) + 第一段伤害 + attack_01 VFX】
///     → 【attack_play2 (0.67s) + 第二段伤害 + attack_02 VFX】
///     → 返回原位 (0.9s)
///     → attack_end
///     → b_idle
///
/// VFX 说明：
/// - attack_01: 我方人物正前方播放
/// - attack_02: 我方人物正前方播放
/// - attack_target: 敌人身上播放
/// - attack_target_glow: 敌人身上播放
/// </summary>
public static class ChizuruAttackAnimator
{
    private const string VfxScenePath1 = "res://YukiMod/skins/chizuru/scenes/vfx/attack_play1.tscn";
    private const string VfxScenePath2 = "res://YukiMod/skins/chizuru/scenes/vfx/attack_play2.tscn";
    private const string VfxScenePathTarget = "res://YukiMod/skins/chizuru/scenes/vfx/attack_target.tscn";
    private const string VfxScenePathTargetGlow = "res://YukiMod/skins/chizuru/scenes/vfx/attack_target_glow.tscn";
    private const string VfxScenePathSmokeB = "res://YukiMod/skins/chizuru/scenes/vfx/attack_smoke_b.tscn";
    private const string VfxScenePathSmokeF = "res://YukiMod/skins/chizuru/scenes/vfx/attack_smoke_f.tscn";
    private const string VfxScenePathSmokeOb = "res://YukiMod/skins/chizuru/scenes/vfx/attack_smoke_ob.tscn";
    private const string VoicePathPrefix = "res://YukiMod/skins/chizuru/audio/voices/attack/attack_";
    private const string SfxAttackPlay1 = "res://YukiMod/skins/chizuru/audio/voices/sfx/attack_play1.wav";
    private const string SfxAttackPlay2 = "res://YukiMod/skins/chizuru/audio/voices/sfx/attack_play2.wav";
    private const string SfxAttackEnd = "res://YukiMod/skins/chizuru/audio/voices/sfx/attack_end.wav";
    private static readonly Random _random = new();
    private static PackedScene? _cachedVfxScene1;
    private static PackedScene? _cachedVfxScene2;
    private static PackedScene? _cachedVfxSceneTarget;
    private static PackedScene? _cachedVfxSceneTargetGlow;
    private static PackedScene? _cachedVfxSceneSmokeB;
    private static PackedScene? _cachedVfxSceneSmokeF;
    private static PackedScene? _cachedVfxSceneSmokeOb;
    private static PackedScene? _cachedVfxSceneAll;

    internal static void ClearCachedAssets()
    {
        _cachedVfxScene1 = null;
        _cachedVfxScene2 = null;
        _cachedVfxSceneTarget = null;
        _cachedVfxSceneTargetGlow = null;
        _cachedVfxSceneSmokeB = null;
        _cachedVfxSceneSmokeF = null;
        _cachedVfxSceneSmokeOb = null;
        _cachedVfxSceneAll = null;
    }

    private static bool IsFastModeEnabled()
    {
        try
        {
            return SaveManager.Instance.PrefsSave.FastMode == FastModeType.Fast;
        }
        catch
        {
            return false;
        }
    }

    private static int GetMultiHitDelayMs(int hitIndex, int expectedHitCount, bool isFast)
    {
        bool highHitBurst = expectedHitCount >= 8;
        if (hitIndex < (highHitBurst ? 3 : 4))
            return isFast ? 50 : 80;
        if (hitIndex < (highHitBurst ? 8 : 10))
            return isFast ? 28 : 42;
        return isFast ? 15 : 22;
    }

    private static bool ShouldPlayMultiHitVfxSfx(int hitIndex)
    {
        if (hitIndex < 6)
            return true;
        if (hitIndex < 12)
            return hitIndex % 2 == 0;
        return hitIndex % 3 == 0;
    }

    internal static async Task WaitForTweenWithTimeoutAsync(Node owner, Tween tween, int timeoutMs)
    {
        if (!IsValid(owner) || !tween.IsValid())
            return;

        try
        {
            async Task AwaitFinishedAsync()
            {
                await owner.ToSignal(tween, Tween.SignalName.Finished);
            }

            var signalTask = AwaitFinishedAsync();
            var completed = await Task.WhenAny(signalTask, Task.Delay(timeoutMs));
            if (completed != signalTask)
            {
                GD.PrintErr($"[chizuruCharacter] Tween wait timed out after {timeoutMs}ms; killing tween to prevent softlock.");
                if (tween.IsValid())
                    tween.Kill();
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] Tween wait error: {ex.Message}");
            if (tween.IsValid())
                tween.Kill();
        }
    }

    #region 公共 API

    /// <summary>
    /// 多段伤害攻击动画：根据伤害段数循环播放 attack_play1 / attack_play2，
    /// 每段对应一个伤害值，最后返回原位。
    /// 
    /// 伤害段数与动画对应：
    /// - 第 1 段：attack_play1 + attack_01 VFX + SFX
    /// - 第 2 段：attack_play2 + attack_02 VFX + SFX
    /// - 第 3 段：attack_play1 + attack_01 VFX + SFX
    /// - 第 4 段：attack_play2 + attack_02 VFX + SFX
    /// - ... 以此类推
    /// </summary>
    public static async Task PlayMultiHitAttack(
        PlayerChoiceContext choiceContext,
        Creature attacker,
        Creature target,
        int[] damages,
        CardModel? card = null)
    {
        if (damages == null || damages.Length == 0) return;

        // 等待任何正在播放的 Skill 动画结束，避免 Spine 动画冲突
        await ChizuruAnimationCoordinator.BeginAttackAsync();

        Node? vfxInstance1 = null;
        Node? vfxInstance2 = null;
        Node? vfxInstanceTarget = null;
        Node? vfxInstanceTargetGlow = null;
        var finishingType = ChizuruAnimationCoordinator.FinishingType.None;
        NCreature? finishingNode = null;

        try
        {
            var room = NCombatRoom.Instance;
            if (room == null)
            {
                foreach (var dmg in damages)
                    await ExecuteDirectDamage(choiceContext, target, dmg, attacker, card);
                return;
            }

            var attackerNode = room.GetCreatureNode(attacker);
            if (attackerNode == null)
            {
                foreach (var dmg in damages)
                    await ExecuteDirectDamage(choiceContext, target, dmg, attacker, card);
                return;
            }

            // 解析目标（支持动态目标获取）
            var resolvedTarget = ResolveAttackTarget(target);
            var targetNode = resolvedTarget != null ? room.GetCreatureNode(resolvedTarget) : null;

            var spineSprite = GetSpineSprite(attackerNode);
            if (spineSprite == null)
            {
                foreach (var dmg in damages)
                    await ExecuteDirectDamage(choiceContext, target, dmg, attacker, card);
                return;
            }

            var hitTarget = targetNode != null ? GetTargetPosition(targetNode) : Vector2.Zero;
            if (hitTarget == Vector2.Zero)
            {
                foreach (var dmg in damages)
                    await ExecuteDirectDamage(choiceContext, target, dmg, attacker, card);
                return;
            }

            // 使用原始位置计算方向，避免累积误差
            var originalGlobalPos = GetOriginalGlobalPosition(attackerNode);
            var originalLocalPos = GetOriginalLocalPosition(attackerNode);
            var start = originalGlobalPos;
            var direction = (hitTarget - start).Normalized();
            if (direction == Vector2.Zero) direction = Vector2.Right;

            // 计算关键点
            var pullBackPos = start - direction * 15f;
            var impact = new Vector2(hitTarget.X - direction.X * 150f, start.Y);

            // 预加载 VFX 场景（使用原始全局位置）
            var singleVfxEnabled = ChizuruVfxSettings.IsSingleAttackVfxEnabled;
            vfxInstance1 = singleVfxEnabled ? InstantiateAndSetupVfx(room, 1, originalGlobalPos, direction) : null;
            vfxInstance2 = singleVfxEnabled ? InstantiateAndSetupVfx(room, 2, originalGlobalPos, direction) : null;
            vfxInstanceTarget = singleVfxEnabled ? InstantiateAndSetupVfx(room, 3, hitTarget, direction) : null;
            vfxInstanceTargetGlow = singleVfxEnabled ? InstantiateAndSetupVfx(room, 4, hitTarget, direction) : null;

            // 1. 播放 attack_ready + 攻击语音
            PlayAnimation(attackerNode, "attack_ready", loop: false);
            PlayRandomAttackVoice();
            await Task.Delay(150);

            if (!IsValid(spineSprite))
            {
                foreach (var dmg in damages)
                    await ExecuteDirectDamage(choiceContext, target, dmg, attacker, card);
                return;
            }

            // 2. 创建 Tween 冲撞动画
            using var tween = spineSprite.CreateTween();
            if (tween == null)
            {
                await PlayFallbackMultiHit(choiceContext, attackerNode, attacker, target, damages, card);
                return;
            }

            // 2a. 后撤蓄力
            tween.TweenProperty(spineSprite, "global_position", pullBackPos, 0.08f)
                .SetTrans(Tween.TransitionType.Sine)
                .SetEase(Tween.EaseType.Out);

            // 2b. 冲向目标
            tween.TweenProperty(spineSprite, "global_position", impact, 0.08f)
                .SetTrans(Tween.TransitionType.Expo)
                .SetEase(Tween.EaseType.In);

            // 2c. 循环播放每段攻击（加快节奏：间隔缩短到 0.5s）
            var damageCompletions = new List<TaskCompletionSource>(damages.Length);
            for (int i = 0; i < damages.Length; i++)
            {
                var damageIndex = i; // 捕获当前索引
                var isOdd = damageIndex % 2 == 0; // 第 1, 3, 5... 段用 attack_play1
                var capturedVfxInstance = isOdd ? vfxInstance1 : vfxInstance2;
                var capturedVfxName = isOdd ? "attack_01" : "attack_02";
                var capturedAnimName = isOdd ? "attack_play1" : "attack_play2";
                var capturedSfxPath = isOdd ? SfxAttackPlay1 : SfxAttackPlay2;
                var capturedDamage = damages[damageIndex];
                var capturedTargetVfx = vfxInstanceTarget;
                var capturedTargetGlowVfx = vfxInstanceTargetGlow;
                var capturedVfxEnabled = singleVfxEnabled && ShouldPlayMultiHitVfxSfx(damageIndex);
                var capturedPlaySfx = ShouldPlayMultiHitVfxSfx(damageIndex);
                var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                damageCompletions.Add(tcs);

                tween.TweenCallback(Callable.From(() =>
                {
                    PlayAnimation(attackerNode, capturedAnimName, loop: false);
                    if (capturedPlaySfx)
                        ChizuruAudioService.TryPlaySfx(capturedSfxPath);

                    if (capturedVfxEnabled)
                    {
                        // 播放我方 VFX（跟随人物当前位置）
                        var currentPos = IsValid(spineSprite) ? spineSprite.GlobalPosition : Vector2.Zero;
                        PlayVfx(capturedVfxInstance, capturedVfxName, currentPos);

                        // 动态更新目标位置（支持目标移动）
                        var dynamicHitTarget = GetTargetPositionDynamic(resolvedTarget);
                        if (dynamicHitTarget != Vector2.Zero)
                        {
                            PlayVfx(capturedTargetVfx, "attack_target", dynamicHitTarget);
                            PlayVfx(capturedTargetGlowVfx, "attack_target_glow", dynamicHitTarget);
                        }
                    }

                    // 在主线程上异步执行伤害，使用 TaskCompletionSource 跟踪完成
                    _ = ExecuteDamageAsync(tcs, choiceContext, resolvedTarget ?? target, capturedDamage, attacker, card);
                }));

                // 等待当前攻击动画播放（高段数自适应提速）
                float intervalSec = damageIndex < 4 ? 0.22f : damageIndex < 10 ? 0.12f : 0.06f;
                tween.TweenInterval(intervalSec);
            }

            // 2d. 播放 attack_end + SFX + ob 烟雾，然后人物立即瞬移回初始位置
            tween.TweenCallback(Callable.From(() =>
            {
                PlayAnimation(attackerNode, "attack_end", loop: false);
                ChizuruAudioService.TryPlaySfx(SfxAttackEnd);

                // 同步播放 ob 烟雾（人物当前位置）
                if (singleVfxEnabled)
                {
                    PlaySmokeVfx(room, spineSprite, VfxScenePathSmokeOb, "ob", ref _cachedVfxSceneSmokeOb);
                }
            }));

            // 人物立即瞬移回原始位置（使用 originalLocalPos 避免累积误差）
            tween.TweenCallback(Callable.From(() =>
            {
                ResetSpineToOriginalPosition(spineSprite, attackerNode, originalLocalPos);
            }));

            // 等待 0.12 秒后播放 f1 烟雾
            tween.TweenInterval(0.12f);

            tween.TweenCallback(Callable.From(() =>
            {
                // f1 在人物右侧播放，贴着地板
                if (singleVfxEnabled)
                {
                    PlaySmokeVfx(room, spineSprite, VfxScenePathSmokeF, "f1", ref _cachedVfxSceneSmokeF, 260f, originalGlobalPos.Y);
                }
            }));

            // 等待 f1 播放完毕
            tween.TweenInterval(0.44f);

            tween.TweenCallback(Callable.From(() =>
            {
                if (IsValid(spineSprite))
                {
                    PlayAnimation(attackerNode, "b_idle", loop: true);
                }
            }));

            // 等待 Tween 完成（带超时保护）
            if (tween.IsValid())
            {
                int timeoutMs = Math.Max(4000, damages.Length * 400 + 2000);
                await WaitForTweenWithTimeoutAsync(spineSprite, tween, timeoutMs);
            }

            // 等待所有伤害计算完成（确保 PlayerChoiceContext 栈平衡）
            foreach (var tcs in damageCompletions)
            {
                await tcs.Task;
            }

            finishingType = ChizuruAnimationCoordinator.FinishingType.Attack;
            finishingNode = attackerNode;
        }
        finally
        {
            CleanupVfx(vfxInstance1);
            CleanupVfx(vfxInstance2);
            CleanupVfx(vfxInstanceTarget);
            CleanupVfx(vfxInstanceTargetGlow);
            ChizuruAnimationCoordinator.EndAttack(finishingType, finishingNode);
        }
    }

    /// <summary>
    /// 在 Tween 回调中异步执行伤害，并通过 TaskCompletionSource 通知完成。
    /// 必须在主线程上执行，以确保 PlayerChoiceContext 栈平衡。
    /// 如果目标已死亡，会尝试寻找新目标；如果没有可用目标，则跳过伤害。
    ///
    /// 使用 DamageCmd.Attack().WithNoAttackerAnim().Execute() 确保所有遗物/Power 加成生效
    /// （某些遗物通过 Patch AttackCommand 实现加成，不走 Hook.ModifyDamage）。
    /// 设置 IsCustomCardHandlingAttack 防止 TriggerAnimPatch 拦截导致动画重复。
    /// </summary>
    private static async Task ExecuteDamageAsync(
        TaskCompletionSource tcs,
        PlayerChoiceContext choiceContext,
        Creature target,
        int damage,
        Creature attacker,
        CardModel? card)
    {
        try
        {
            // 检查目标是否仍然存活，如果已死则尝试寻找新目标
            var actualTarget = target;
            if (target.IsDead)
            {
                actualTarget = ResolveAttackTarget(null) ?? target;
                if (actualTarget.IsDead)
                {
                    // 没有可用目标，跳过伤害但正常完成
                    tcs.SetResult();
                    return;
                }
            }

            // 使用 DamageCmd.Attack 确保所有遗物/Power 加成生效（包括 Patch AttackCommand 的遗物）
            // 设置 IsCustomCardHandlingAttack 防止 TriggerAnimPatch 拦截导致动画重复
            ChizuruAttackSequenceManager.IsCustomCardHandlingAttack = true;
            try
            {
                await DamageCmd.Attack(damage)
                    .FromCard(card, null)
                    .Targeting(actualTarget)
                    .WithNoAttackerAnim()
                    .Execute(choiceContext);
            }
            finally
            {
                ChizuruAttackSequenceManager.IsCustomCardHandlingAttack = false;
            }

            tcs.SetResult();
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] Damage error: {ex.Message}");
            tcs.SetException(ex);
        }
    }

    /// <summary>
    /// 群体攻击序列动画（AllEnemies）
    /// 与单体攻击序列类似，每段重复播放 Spine 动画 + VFX + SFX
    /// Spine 动画可被打断（新的段覆盖旧的）
    /// 语音只播放一次
    /// </summary>
    public static async Task PlayAllEnemiesSequenceAsync(
        NCreature attackerNode, ChizuruAllEnemiesSequenceManager.IAllEnemiesSequenceState sequenceState)
    {
        // 等待任何正在播放的 Skill 动画结束，避免 Spine 动画冲突
        await ChizuruAnimationCoordinator.BeginAttackAsync();

        var finishingType = ChizuruAnimationCoordinator.FinishingType.None;
        NCreature? finishingNode = null;

        try
        {
            var room = NCombatRoom.Instance;
            var spineSprite = GetSpineSprite(attackerNode);
            if (spineSprite == null)
                return;

            // 使用原始全局位置计算，群体攻击不需要局部位置复位（直接回到 b_idle）
            var originalGlobalPos = GetOriginalGlobalPosition(attackerNode);
            var originalLocalPos = GetOriginalLocalPosition(attackerNode);
            var start = originalGlobalPos;
            var isFast = IsFastModeEnabled();

            // 播放攻击语音（只播放一次）
            ChizuruAudioService.TryPlaySfx("res://YukiMod/skins/chizuru/audio/voices/attack/attack_01.wav");

            // 循环攻击段（与单体攻击相同的结构）
            var emptyLoopCount = 0;
            while (true)
            {
                if (sequenceState.IsCancelled || !IsValid(spineSprite)) break;

                // 原子消耗一段攻击并获取精确 hitIndex
                if (!sequenceState.ConsumePendingHit(out int hitIndex))
                {
                    if (sequenceState.IsLastHit)
                    {
                        emptyLoopCount++;
                        if (emptyLoopCount >= 10) // 等待约 200ms 确认没有新段
                        {
                            break;
                        }
                        await Task.Delay(20);
                        continue;
                    }

                    await Task.Delay(20);
                    continue;
                }

                emptyLoopCount = 0;

                // 播放 Spine 动画（可被打断，新的段会覆盖旧的）
                PlayAnimation(attackerNode, "ug_all_attack_1", loop: false);

                bool playVfxSfx = ShouldPlayMultiHitVfxSfx(hitIndex);
                if (playVfxSfx)
                {
                    // 播放 VFX
                    if (room != null && ChizuruVfxSettings.IsAllEnemiesAttackVfxEnabled)
                    {
                        var vfxPos = new Vector2(start.X + 650f, start.Y - 340f);
                        PlayAllEnemiesVfx(room, vfxPos);
                    }

                    // 播放 SFX
                    ChizuruAudioService.TryPlaySfx("res://YukiMod/skins/chizuru/audio/voices/sfx/attack_all.wav");
                }

                // 等待伤害判定时间点（高段数/快速模式自适应提速）
                int hitDelayMs = hitIndex < 4
                    ? (isFast ? 140 : 210)
                    : (isFast ? 65 : 100);
                await Task.Delay(hitDelayMs);

                // 通知该段动画已完成
                sequenceState.CompleteHit(hitIndex);

                if (sequenceState.IsCancelled) break;

                // 段间隔：10ms（几乎无间隔）
                if (!sequenceState.IsLastHit)
                {
                    await Task.Delay(10);
                }
            }

            // 回到 idle
            if (IsValid(spineSprite))
            {
                // 确保回到原始位置
                ResetSpineToOriginalPosition(spineSprite, attackerNode, originalLocalPos);
                PlayAnimation(attackerNode, "b_idle", loop: true);
            }

            if (!sequenceState.IsCancelled)
            {
                finishingType = ChizuruAnimationCoordinator.FinishingType.Attack;
                finishingNode = attackerNode;
            }
        }
        finally
        {
            // 清除群体攻击标记
            ChizuruGenericAttackPatch.ClearAllEnemiesAttack();

            // 标记攻击动画结束（确保 BeginAttackAsync 锁总是释放）
            ChizuruAnimationCoordinator.EndAttack(finishingType, finishingNode);
        }
    }

    /// <summary>
    /// 播放群体攻击 VFX
    /// </summary>
    private static void PlayAllEnemiesVfx(NCombatRoom room, Vector2 position)
    {
        try
        {
            const string scenePath = "res://YukiMod/skins/chizuru/scenes/vfx/attack_all.tscn";
            _cachedVfxSceneAll ??= ResourceLoader.Load<PackedScene>(scenePath);
            var scene = _cachedVfxSceneAll;
            if (scene == null)
            {
                GD.PrintErr($"[chizuruCharacter] Failed to load attack_all VFX scene");
                return;
            }

            var instance = scene.Instantiate<Node2D>();
            if (instance == null) return;

            var vfxContainer = room.GetNodeOrNull("VfxContainer");
            if (vfxContainer == null)
            {
                var canvasLayer = new CanvasLayer
                {
                    Name = "VfxContainer",
                    Layer = 10
                };
                room.AddChild(canvasLayer);
                vfxContainer = canvasLayer;
            }
            vfxContainer.AddChild(instance);

            instance.TopLevel = true;
            instance.GlobalPosition = position;
            instance.Visible = true;

            var animPlayer = instance.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
            if (animPlayer != null)
            {
                animPlayer.Play("animations/attack_all");
            }

            // 动画完成后自动释放
            if (animPlayer != null)
            {
                animPlayer.AnimationFinished += (_) => instance.QueueFree();
            }
            else
            {
                var timer = new Godot.Timer
                {
                    WaitTime = 3.0,
                    OneShot = true,
                    Autostart = true
                };
                instance.AddChild(timer);
                timer.Timeout += () => instance.QueueFree();
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] PlayAllEnemiesVfx error: {ex.Message}");
        }
    }

    /// <summary>
    /// 两段式攻击动画（兼容旧接口，内部调用 PlayMultiHitAttack）
    /// </summary>
    public static async Task PlayDualAttackWithDamage(
        PlayerChoiceContext choiceContext,
        Creature attacker,
        Creature target,
        int firstDamage,
        int secondDamage,
        CardModel? card = null)
    {
        await PlayMultiHitAttack(choiceContext, attacker, target, [firstDamage, secondDamage], card);
    }

    /// <summary>
    /// 对所有敌人的攻击动画（群体攻击时间轴）
    /// </summary>
    public static async Task PlayAllEnemiesAttack(Creature attacker, int hitCount = 1)
    {
        var room = NCombatRoom.Instance;
        if (room == null) return;

        var attackerNode = room.GetCreatureNode(attacker);
        if (attackerNode == null) return;

        await ChizuruAllEnemiesSequenceManager.TriggerAttackAndWaitAsync(attackerNode);
    }
    

    /// <summary>
    /// 通用攻击动画（含 VFX + SFX）—— 所有攻击的标准入口
    /// 
    /// 根据伤害段数自动循环 attack_play1 / attack_play2：
    /// - 1 段：attack_play1 → attack_end
    /// - 2 段：attack_play1 → attack_play2 → attack_end
    /// - 3 段：attack_play1 → attack_play2 → attack_play1 → attack_end
    /// - ... 以此类推
    /// 
    /// 动画流程：
    /// attack_ready (0.15s) + 随机语音
    ///     → 后撤蓄力 (0.08s)
    ///     → 冲锋 (0.08s)
    ///     → 【循环攻击段】
    ///     → 返回原位 (0.9s)
    ///     → attack_end + SFX
    ///     → b_idle
    /// </summary>
    public static async Task PlayGenericAttackAnimation(Creature attacker, Creature? target, int hitCount = 1)
    {
        var room = NCombatRoom.Instance;
        if (room == null) return;

        var attackerNode = room.GetCreatureNode(attacker);
        if (attackerNode == null) return;

        await PlayGenericAttackAnimation(attackerNode, target, hitCount);
    }

    /// <summary>
    /// 通用攻击动画（直接传入 NCreature，用于 Patch 场景）
    /// 
    /// 支持连续攻击模式（用于原版多段攻击卡牌如 TwinStrike）：
    /// - isFirstHit=true, isLastHit=false: 完整流程（后撤 → 冲锋 → attack_play1），不返回
    /// - isFirstHit=false, isLastHit=false: 只播 attack_play2（或 attack_play1），不后撤不返回
    /// - isFirstHit=true, isLastHit=true: 完整流程（后撤 → 冲锋 → attack_play1 → 返回）
    /// </summary>
    public static async Task PlayGenericAttackAnimation(
        NCreature attackerNode, Creature? target, int hitCount = 1,
        bool isFirstHit = true, bool isLastHit = true, bool forceAttack1 = true)
    {
        var room = NCombatRoom.Instance;
        var spineSprite = GetSpineSprite(attackerNode);
        if (spineSprite == null) return;

        // 解析目标（支持动态目标获取）
        var resolvedTarget = ResolveAttackTarget(target);

        // 使用原始全局位置作为所有计算的基准，使用原始局部位置复位
        var originalGlobalPos = GetOriginalGlobalPosition(attackerNode);
        var originalLocalPos = GetOriginalLocalPosition(attackerNode);
        Vector2 start = originalGlobalPos;
        Vector2 direction;
        Vector2 pullBackPos;
        Vector2 impact;
        Vector2 hitTarget = Vector2.Zero;

        if (resolvedTarget != null)
        {
            var targetNode = room?.GetCreatureNode(resolvedTarget);
            hitTarget = targetNode != null ? GetTargetPosition(targetNode) : Vector2.Zero;
            if (hitTarget != Vector2.Zero)
            {
                direction = (hitTarget - start).Normalized();
                if (direction == Vector2.Zero) direction = Vector2.Right;
                pullBackPos = start - direction * 15f;
                impact = new Vector2(hitTarget.X - direction.X * 150f, start.Y);
            }
            else
            {
                direction = Vector2.Right;
                pullBackPos = start - direction * 15f;
                impact = start + direction * 100f;
            }
        }
        else
        {
            direction = Vector2.Right;
            pullBackPos = start - direction * 15f;
            impact = start + direction * 100f;
        }

        // 预加载 VFX（使用原始全局位置）
        var singleVfxEnabled = ChizuruVfxSettings.IsSingleAttackVfxEnabled;
        var vfxInstance1 = room != null && singleVfxEnabled ? InstantiateAndSetupVfx(room, 1, originalGlobalPos, direction) : null;
        var vfxInstance2 = room != null && singleVfxEnabled ? InstantiateAndSetupVfx(room, 2, originalGlobalPos, direction) : null;
        var vfxInstanceTarget = room != null && hitTarget != Vector2.Zero && singleVfxEnabled
            ? InstantiateAndSetupVfx(room, 3, hitTarget, direction) : null;
        var vfxInstanceTargetGlow = room != null && hitTarget != Vector2.Zero && singleVfxEnabled
            ? InstantiateAndSetupVfx(room, 4, hitTarget, direction) : null;

        // 只有第一次攻击才播放 attack_ready + 冲锋烟雾
        // 语音由全局播放系统接管，不在此处播放
        if (isFirstHit)
        {
            PlayAnimation(attackerNode, "attack_ready", loop: false);
            // 在 attack_ready 时同步播放冲锋烟雾（在人物初始位置）
            if (room != null && singleVfxEnabled)
            {
                PlaySmokeVfx(room, spineSprite, VfxScenePathSmokeB, "b1", ref _cachedVfxSceneSmokeB);
            }
            await Task.Delay(150);

            if (!IsValid(spineSprite))
            {
                CleanupVfx(vfxInstance1);
                CleanupVfx(vfxInstance2);
                CleanupVfx(vfxInstanceTarget);
                CleanupVfx(vfxInstanceTargetGlow);
                return;
            }
        }

        // 2. 创建 Tween
        using var tween = spineSprite.CreateTween();
        if (tween == null)
        {
            CleanupVfx(vfxInstance1);
            CleanupVfx(vfxInstance2);
            CleanupVfx(vfxInstanceTarget);
            CleanupVfx(vfxInstanceTargetGlow);
            // fallback：直接播攻击动画
            for (int i = 0; i < hitCount; i++)
            {
                var useAttack1 = forceAttack1 && i == 0 || !forceAttack1 && i % 2 == 0;
                var anim = useAttack1 ? "attack_play1" : "attack_play2";
                PlayAnimation(attackerNode, anim, loop: false);
                await Task.Delay(670);
            }
            if (isLastHit && IsValid(spineSprite))
            {
                PlayAnimation(attackerNode, "attack_end", loop: false);
                await Task.Delay(200);
                PlayAnimation(attackerNode, "b_idle", loop: true);
            }
            return;
        }

        // 只有第一次攻击才后撤蓄力
        if (isFirstHit)
        {
            // 2a. 后撤蓄力
            tween.TweenProperty(spineSprite, "global_position", pullBackPos, 0.08f)
                .SetTrans(Tween.TransitionType.Sine)
                .SetEase(Tween.EaseType.Out);

            // 2b. 冲向目标
            tween.TweenProperty(spineSprite, "global_position", impact, 0.08f)
                .SetTrans(Tween.TransitionType.Expo)
                .SetEase(Tween.EaseType.In);
        }

        // 2c. 【循环攻击段】
        for (int i = 0; i < hitCount; i++)
        {
            // forceAttack1=true 时第一段用 attack_play1，后续交替
            // forceAttack1=false 时第一段用 attack_play2，后续交替
            var useAttack1 = forceAttack1 ? (i % 2 == 0) : (i % 2 != 0);
            GD.Print($"[chizuruCharacter] DEBUG: forceAttack1={forceAttack1}, i={i}, useAttack1={useAttack1}");
            // 必须在循环内捕获当前值，避免闭包共享变量
            var capturedVfxInstance = useAttack1 ? vfxInstance1 : vfxInstance2;
            var capturedVfxName = useAttack1 ? "attack_01" : "attack_02";
            var capturedAnimName = useAttack1 ? "attack_play1" : "attack_play2";
            var capturedSfxPath = useAttack1 ? SfxAttackPlay1 : SfxAttackPlay2;
            var capturedTargetVfx = vfxInstanceTarget;
            var capturedTargetGlowVfx = vfxInstanceTargetGlow;

            tween.TweenCallback(Callable.From(() =>
            {
                GD.Print($"[chizuruCharacter] DEBUG: Playing anim={capturedAnimName}, vfx={capturedVfxName}");
                PlayAnimation(attackerNode, capturedAnimName, loop: false);
                ChizuruAudioService.TryPlaySfx(capturedSfxPath);

                if (singleVfxEnabled)
                {
                    // 播放我方 VFX（跟随人物当前位置）
                    var currentPos = IsValid(spineSprite) ? spineSprite.GlobalPosition : Vector2.Zero;
                    PlayVfx(capturedVfxInstance, capturedVfxName, currentPos);

                    // 动态更新目标位置（支持目标移动）
                    var dynamicHitTarget = GetTargetPositionDynamic(resolvedTarget);
                    if (dynamicHitTarget != Vector2.Zero)
                    {
                        PlayVfx(capturedTargetVfx, "attack_target", dynamicHitTarget);
                        PlayVfx(capturedTargetGlowVfx, "attack_target_glow", dynamicHitTarget);
                    }
                }
            }));

            // 等待当前攻击动画播放 (0.67s)
            tween.TweenInterval(0.67f);
        }

        // 2d. 播放 attack_end + SFX + ob 烟雾，然后人物立即瞬移回初始位置
        if (isLastHit)
        {
            tween.TweenCallback(Callable.From(() =>
            {
                PlayAnimation(attackerNode, "attack_end", loop: false);
                ChizuruAudioService.TryPlaySfx(SfxAttackEnd);
                
                // 同步播放 ob 烟雾（人物当前位置）
                if (room != null && singleVfxEnabled)
                {
                    PlaySmokeVfx(room, spineSprite, VfxScenePathSmokeOb, "ob", ref _cachedVfxSceneSmokeOb);
                }
            }));

            // 人物立即瞬移回原始位置（使用 originalLocalPos 避免累积误差）
            tween.TweenCallback(Callable.From(() =>
            {
                ResetSpineToOriginalPosition(spineSprite, attackerNode, originalLocalPos);
            }));
            
            // 等待 0.12 秒后播放 f1 烟雾
            tween.TweenInterval(0.12f);
            
            tween.TweenCallback(Callable.From(() =>
            {
                // f1 在人物右侧播放，贴着地板
                if (room != null && singleVfxEnabled)
                {
                    PlaySmokeVfx(room, spineSprite, VfxScenePathSmokeF, "f1", ref _cachedVfxSceneSmokeF, 260f, originalGlobalPos.Y);
                }
            }));
            
            // 等待 f1 播放完毕
            tween.TweenInterval(0.44f);
            
            tween.TweenCallback(Callable.From(() =>
            {
                if (IsValid(spineSprite))
                {
                    PlayAnimation(attackerNode, "b_idle", loop: true);
                }
            }));
        }

        // 等待 Tween 完成
        if (tween.IsValid())
        {
            if (isLastHit)
            {
                // 最后一次攻击：等待完整 Tween（包括返回，带超时保护）
                await WaitForTweenWithTimeoutAsync(spineSprite, tween, 2500);
            }
            else
            {
                // 非最后一次攻击：只等待攻击动画播放（0.67s），不等待 Tween 完成
                // 使用 Task.Delay 而不是 ToSignal，因为我们不需要等待 Tween 结束
                await Task.Delay(670);
            }
        }

        // 清理 VFX（只有最后一次攻击才清理，否则 VFX 可能在后续攻击中复用）
        if (isLastHit)
        {
            CleanupVfx(vfxInstance1);
            CleanupVfx(vfxInstance2);
            CleanupVfx(vfxInstanceTarget);
            CleanupVfx(vfxInstanceTargetGlow);
        }
    }

    /// <summary>
    /// 多段攻击序列动画（用于原版多段攻击卡牌如 TwinStrike、Skewer）
    /// 
    /// 流程：
    /// 1. 播放 attack_ready + 冲锋烟雾（只在序列第一次时执行）
    /// 2. 后撤蓄力 → 冲锋到目标（只在序列第一次时执行）
    /// 3. 循环播放 attack_play1 / attack_play2（根据序列状态决定段数）
    /// 4. 返回原位 + attack_end + 烟雾特效（只在真正没有后续攻击时执行）
    /// 
    /// 连续攻击优化：
    /// - 准备阶段只执行一次，后续 AddHit 直接继续攻击循环
    /// - WaitForNewHitAsync 纯事件驱动，无超时，由 AddHit 直接唤醒
    /// - 返回动画可被新 hit 取消，实现无缝连续攻击
    /// </summary>
    public static async Task PlayMultiHitSequenceAsync(
        NCreature attackerNode, Creature? target, ChizuruAttackSequenceManager.IAttackSequenceState sequenceState)
    {
        // 等待任何正在播放的 Skill 动画结束，避免 Spine 动画冲突
        await ChizuruAnimationCoordinator.BeginAttackAsync();

        Node? vfxInstance1 = null;
        Node? vfxInstance2 = null;
        Node? vfxInstanceTarget = null;
        Node? vfxInstanceTargetGlow = null;
        var finishingType = ChizuruAnimationCoordinator.FinishingType.None;
        NCreature? finishingNode = null;

        try
        {
            var room = NCombatRoom.Instance;
            var spineSprite = GetSpineSprite(attackerNode);
            if (spineSprite == null)
                return;

            var isFast = IsFastModeEnabled();

            // 使用原始全局位置计算方向，使用原始局部位置复位
            var originalGlobalPos = GetOriginalGlobalPosition(attackerNode);
            var originalLocalPos = GetOriginalLocalPosition(attackerNode);

            // 解析目标（支持动态目标获取）
            var resolvedTarget = ResolveAttackTarget(target);

            Vector2 start = originalGlobalPos;
            Vector2 direction;
            Vector2 pullBackPos;
            Vector2 impact;
            Vector2 hitTarget = Vector2.Zero;

            if (resolvedTarget != null)
            {
                var targetNode = room?.GetCreatureNode(resolvedTarget);
                hitTarget = targetNode != null ? GetTargetPosition(targetNode) : Vector2.Zero;
                if (hitTarget != Vector2.Zero)
                {
                    direction = (hitTarget - start).Normalized();
                    if (direction == Vector2.Zero) direction = Vector2.Right;
                    pullBackPos = start - direction * 15f;
                    impact = new Vector2(hitTarget.X - direction.X * 150f, start.Y);
                }
                else
                {
                    direction = Vector2.Right;
                    pullBackPos = start - direction * 15f;
                    impact = start + direction * 100f;
                }
            }
            else
            {
                direction = Vector2.Right;
                pullBackPos = start - direction * 15f;
                impact = start + direction * 100f;
            }

            // 预加载 VFX（使用原始全局位置）
            var singleVfxEnabled = ChizuruVfxSettings.IsSingleAttackVfxEnabled;
            vfxInstance1 = room != null && singleVfxEnabled ? InstantiateAndSetupVfx(room, 1, originalGlobalPos, direction) : null;
            vfxInstance2 = room != null && singleVfxEnabled ? InstantiateAndSetupVfx(room, 2, originalGlobalPos, direction) : null;
            vfxInstanceTarget = room != null && hitTarget != Vector2.Zero && singleVfxEnabled
                ? InstantiateAndSetupVfx(room, 3, hitTarget, direction) : null;
            vfxInstanceTargetGlow = room != null && hitTarget != Vector2.Zero && singleVfxEnabled
                ? InstantiateAndSetupVfx(room, 4, hitTarget, direction) : null;

            // ===== 准备阶段（只执行一次） =====
            if (!sequenceState.HasPrepared)
            {
                // 1. 播放 attack_ready + 冲锋烟雾
                PlayAnimation(attackerNode, "attack_ready", loop: false);
                if (room != null && singleVfxEnabled)
                {
                    PlaySmokeVfx(room, spineSprite, VfxScenePathSmokeB, "b1", ref _cachedVfxSceneSmokeB);
                }
                await Task.Delay(isFast ? 50 : 80);

                if (!IsValid(spineSprite) || sequenceState.IsCancelled)
                    return;

                // 2. 后撤蓄力（使用 Tween）
                using var tween = spineSprite.CreateTween();
                if (tween == null)
                    return;

                tween.TweenProperty(spineSprite, "global_position", pullBackPos, 0.08f)
                    .SetTrans(Tween.TransitionType.Sine)
                    .SetEase(Tween.EaseType.Out);

                tween.TweenProperty(spineSprite, "global_position", impact, 0.08f)
                    .SetTrans(Tween.TransitionType.Expo)
                    .SetEase(Tween.EaseType.In);

                await WaitForTweenWithTimeoutAsync(spineSprite, tween, 600);

                if (!IsValid(spineSprite) || sequenceState.IsCancelled)
                    return;

                sequenceState.MarkPrepared();
            }
            else if (spineSprite.GlobalPosition.DistanceTo(impact) > 50f)
            {
                // 序列被复用但人物已不在 impact 位置，先瞬移回原始位置再冲锋到目标
                // 避免从错误的位置开始冲锋导致累积偏移
                ResetSpineToOriginalPosition(spineSprite, attackerNode, originalLocalPos);

                using var tween = spineSprite.CreateTween();
                if (tween != null)
                {
                    tween.TweenProperty(spineSprite, "global_position", impact, 0.08f)
                        .SetTrans(Tween.TransitionType.Expo)
                        .SetEase(Tween.EaseType.In);
                    await WaitForTweenWithTimeoutAsync(spineSprite, tween, 500);
                }

                if (!IsValid(spineSprite) || sequenceState.IsCancelled)
                    return;
            }

            // ===== 攻击循环（原子消耗精确 hitIndex + 高段数自适应提速/节流） =====
            while (true)
            {
                if (sequenceState.IsCancelled || !IsValid(spineSprite)) break;

                if (!sequenceState.ConsumePendingHit(out int hitIndex))
                {
                    if (sequenceState.IsLastHit)
                    {
                        var hasNewHit = await sequenceState.WaitForNewHitAsync();
                        if (!hasNewHit) break;
                        continue;
                    }

                    await Task.Delay(15);
                    continue;
                }

                var useAttack1 = hitIndex % 2 == 0;
                var vfxInstance = useAttack1 ? vfxInstance1 : vfxInstance2;
                var vfxName = useAttack1 ? "attack_01" : "attack_02";
                var animName = useAttack1 ? "attack_play1" : "attack_play2";
                var sfxPath = useAttack1 ? SfxAttackPlay1 : SfxAttackPlay2;
                var playVfxSfx = ShouldPlayMultiHitVfxSfx(hitIndex);

                PlayAnimation(attackerNode, animName, loop: false);
                if (playVfxSfx)
                {
                    ChizuruAudioService.TryPlaySfx(sfxPath);

                    if (IsValid(spineSprite) && singleVfxEnabled)
                    {
                        var currentPos = spineSprite.GlobalPosition;
                        PlayVfx(vfxInstance, vfxName, currentPos);

                        var activeTarget = sequenceState.CurrentTarget ?? resolvedTarget;
                        var dynamicHitTarget = GetTargetPositionDynamic(activeTarget);
                        if (dynamicHitTarget != Vector2.Zero)
                        {
                            PlayVfx(vfxInstanceTarget, "attack_target", dynamicHitTarget);
                            PlayVfx(vfxInstanceTargetGlow, "attack_target_glow", dynamicHitTarget);
                        }
                    }
                }

                int hitDelayMs = GetMultiHitDelayMs(hitIndex, sequenceState.ExpectedHitCount, isFast);
                await Task.Delay(hitDelayMs);

                sequenceState.CompleteHit(hitIndex);

                if (sequenceState.IsCancelled) break;
            }

            if (sequenceState.IsCancelled || !IsValid(spineSprite))
                return;

            // ===== 返回原位（只在真正结束时执行） =====
            if (sequenceState.HasPendingHits)
                return;

            PlayAnimation(attackerNode, "attack_end", loop: false);
            ChizuruAudioService.TryPlaySfx(SfxAttackEnd);

            if (room != null && singleVfxEnabled)
            {
                PlaySmokeVfx(room, spineSprite, VfxScenePathSmokeOb, "ob", ref _cachedVfxSceneSmokeOb);
            }

            if (IsValid(spineSprite))
            {
                ResetSpineToOriginalPosition(spineSprite, attackerNode, originalLocalPos);
            }

            await Task.Delay(isFast ? 80 : 120);
            if (sequenceState.IsCancelled || sequenceState.HasPendingHits || !IsValid(spineSprite))
                return;

            if (room != null && IsValid(spineSprite) && singleVfxEnabled)
            {
                PlaySmokeVfx(room, spineSprite, VfxScenePathSmokeF, "f1", ref _cachedVfxSceneSmokeF, 260f, originalGlobalPos.Y);
            }

            await Task.Delay(isFast ? 260 : 440);
            if (sequenceState.IsCancelled || sequenceState.HasPendingHits || !IsValid(spineSprite))
                return;

            if (IsValid(spineSprite))
            {
                PlayAnimation(attackerNode, "b_idle", loop: true);
            }

            finishingType = ChizuruAnimationCoordinator.FinishingType.Attack;
            finishingNode = attackerNode;
        }
        finally
        {
            CleanupVfx(vfxInstance1);
            CleanupVfx(vfxInstance2);
            CleanupVfx(vfxInstanceTarget);
            CleanupVfx(vfxInstanceTargetGlow);
            ChizuruAnimationCoordinator.EndAttack(finishingType, finishingNode);
        }
    }

    /// <summary>
    /// 播放返回原位并回到 idle 的动画（用于连续攻击序列结束后）
    /// 播放返回烟雾特效（f1 + ob），然后人物直接瞬移到初始位置
    /// </summary>
    public static async Task PlayReturnToIdleAsync(NCreature attackerNode)
    {
        var spineSprite = GetSpineSprite(attackerNode);
        if (spineSprite == null) return;

        var room = NCombatRoom.Instance;
        if (room == null) return;

        var attackerNodeInRoom = room.GetCreatureNode(attackerNode.Entity);
        if (attackerNodeInRoom == null) return;

        // 获取原始位置（从 NCreature 的初始位置）
        Vector2 startPos = spineSprite.GlobalPosition;
        Vector2 originalPos = attackerNodeInRoom.GlobalPosition;

        // 如果已经在原位附近，不需要返回
        if (startPos.DistanceTo(originalPos) < 5f)
        {
            PlayAnimation(attackerNode, "attack_end", loop: false);
            await Task.Delay(200);
            if (IsValid(spineSprite))
            {
                PlayAnimation(attackerNode, "b_idle", loop: true);
            }
            return;
        }

        // 播放 attack_end + 返回烟雾特效
        PlayAnimation(attackerNode, "attack_end", loop: false);
        ChizuruAudioService.TryPlaySfx(SfxAttackEnd);
        
        // 先播放 ob（人物位置），然后人物立即瞬移回初始位置
        PlaySmokeVfx(room, spineSprite, VfxScenePathSmokeOb, "ob", ref _cachedVfxSceneSmokeOb);
        
        // 人物立即瞬移回初始位置（不让玩家看到人物还在怪物那边）
        ResetSpineToOriginalPosition(spineSprite, attackerNode, originalPos);
        
        // 等待x秒后播放 f1（在人物右侧，贴着地板）
        await Task.Delay(120);
        
        // f1 在人物右侧约260像素处播放，贴着地板（使用初始Y坐标）
        PlaySmokeVfx(room, spineSprite, VfxScenePathSmokeF, "f1", ref _cachedVfxSceneSmokeF, 260f, originalPos.Y);
        
        // 等待 f1 播放完毕，然后回到 idle
        await Task.Delay(440);
        
        if (IsValid(spineSprite))
        {
            PlayAnimation(attackerNode, "b_idle", loop: true);
        }
    }

    #endregion

    #region VFX 方法

    /// <summary>
    /// 实例化 VFX 场景
    /// </summary>
    private static Node? InstantiateVfx(NCombatRoom room, int vfxIndex)
    {
        try
        {
            PackedScene? scene = null;
            if (vfxIndex == 1)
            {
                if (_cachedVfxScene1 == null)
                {
                    _cachedVfxScene1 = ResourceLoader.Load<PackedScene>(VfxScenePath1);
                }
                scene = _cachedVfxScene1;
            }
            else if (vfxIndex == 2)
            {
                if (_cachedVfxScene2 == null)
                {
                    _cachedVfxScene2 = ResourceLoader.Load<PackedScene>(VfxScenePath2);
                }
                scene = _cachedVfxScene2;
            }
            else if (vfxIndex == 3)
            {
                if (_cachedVfxSceneTarget == null)
                {
                    _cachedVfxSceneTarget = ResourceLoader.Load<PackedScene>(VfxScenePathTarget);
                }
                scene = _cachedVfxSceneTarget;
            }
            else if (vfxIndex == 4)
            {
                if (_cachedVfxSceneTargetGlow == null)
                {
                    _cachedVfxSceneTargetGlow = ResourceLoader.Load<PackedScene>(VfxScenePathTargetGlow);
                }
                scene = _cachedVfxSceneTargetGlow;
            }
            if (scene == null) return null;

            var instance = scene.Instantiate<Node2D>();
            if (instance == null) return null;

            // 添加到战斗场景的 VFX 容器
            // 优先使用专门的 VfxContainer，如果没有则创建一个 CanvasLayer
            var vfxContainer = room.GetNodeOrNull("VfxContainer");
            if (vfxContainer == null)
            {
                // 创建 CanvasLayer 作为 VFX 容器，确保 VFX 在正确的渲染层
                var canvasLayer = new CanvasLayer();
                canvasLayer.Name = "VfxContainer";
                canvasLayer.Layer = 10; // 较高的层，确保在角色之上
                room.AddChild(canvasLayer);
                vfxContainer = canvasLayer;
            }
            vfxContainer.AddChild(instance);

            // 将根节点移到远离画面的位置，避免显示任何背景/边框
            instance.GlobalPosition = new Vector2(-9999, -9999);
            instance.Visible = true;
            
            // 禁用裁剪，防止子节点的边界框影响父节点
            instance.ClipChildren = CanvasItem.ClipChildrenMode.Disabled;

            // 子节点在 ChizuruVfxSpineSprite._Ready() 中会被隐藏

            return instance;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] Failed to instantiate VFX: {ex.Message}");
            return null;
        }
    }


    /// <summary>
    /// 实例化并预设置 VFX（位置、方向、可见性）
    /// </summary>
    private static Node? InstantiateAndSetupVfx(NCombatRoom room, int vfxIndex, Vector2 position, Vector2 direction)
    {
        var instance = InstantiateVfx(room, vfxIndex);
        if (instance is not Node2D vfxNode2D)
            return instance;

        try
        {
            // 设置位置 - 使用全局坐标
            vfxNode2D.TopLevel = true;
            vfxNode2D.GlobalPosition = position;

            // 根据方向翻转（如果敌人在左边）
            vfxNode2D.Scale = new Vector2(direction.X >= 0 ? 1f : -1f, 1f);

            // 初始隐藏，等播放时再显示
            vfxNode2D.Visible = false;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] VFX setup error: {ex.Message}");
        }

        return instance;
    }

    /// <summary>
    /// 播放 VFX（跟随指定位置）
    /// 支持两种 VFX 场景结构：
    /// 1. 含 AnimationPlayer 的节点（传统 Godot 动画）
    /// 2. 含 Skeleton2D 的 Spine 骨骼动画节点
    /// </summary>
    private static void PlayVfx(Node? vfxRoot, string vfxName, Vector2? position = null)
    {
        if (vfxRoot == null) return;

        try
        {
            if (vfxRoot is not Node2D vfxNode2D) return;

            // 如果指定了新位置，更新到该位置（跟随人物）
            if (position.HasValue)
            {
                vfxNode2D.GlobalPosition = position.Value;
            }

            // 显示 VFX 节点
            vfxNode2D.Visible = true;

            // 尝试通过 AnimationPlayer 播放动画
            var animPlayer = vfxNode2D.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
            if (animPlayer != null)
            {
                var animPath = GetVfxAnimPath(vfxRoot.SceneFilePath);
                animPlayer.Stop();
                animPlayer.Seek(0, true);
                animPlayer.Play(animPath);
                return;
            }

            // 如果没有 AnimationPlayer，尝试通过 Spine 骨骼动画播放
            // 查找 Skeleton2D 节点并触发动画
            var skeleton = vfxNode2D.GetNodeOrNull("Skeleton2D");
            if (skeleton != null)
            {
                return;
            }

            GD.PrintErr($"[chizuruCharacter] VFX {vfxName}: No AnimationPlayer or Skeleton2D found!");
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] VFX play error ({vfxName}): {ex.Message}");
        }
    }

    /// <summary>
    /// 随机播放攻击语音 (attack_01.wav ~ attack_05.wav)
    /// 使用 ChizuruAudioService 统一音量管理
    /// </summary>
    private static void PlayRandomAttackVoice()
    {
        try
        {
            var index = _random.Next(1, 6); // 1~5
            var path = $"{VoicePathPrefix}{index:D2}.wav";
            // 使用 ChizuruAudioService 播放，统一应用 SFX 音量设置
            ChizuruAudioService.TryPlaySfx(path, 1.0f);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] PlayRandomAttackVoice error: {ex.Message}");
        }
    }

    /// <summary>
    /// 根据 VFX 场景路径获取对应的动画路径
    /// </summary>
    private static string GetVfxAnimPath(string sceneFilePath)
    {
        if (sceneFilePath.Contains("attack_play2"))
            return "animations/attack2";
        if (sceneFilePath.Contains("attack_play1"))
            return "animations/attack1";
        if (sceneFilePath.Contains("attack_target_glow"))
            return "animations/attack_target_glow";
        if (sceneFilePath.Contains("attack_target"))
            return "animations/attack_target";
        return "animations/attack1";
    }

    /// <summary>
    /// 播放烟雾 VFX（冲锋/返回时同步播放，不需要等待结束）
    /// </summary>
    /// <param name="offsetX">X轴偏移量，正数向右，负数向左</param>
    /// <param name="floorY">地板Y坐标，如果传入则使用此Y坐标，否则跟随人物当前Y</param>
    private static void PlaySmokeVfx(NCombatRoom room, Node2D spineSprite, string scenePath, string animName, ref PackedScene? cachedScene, float offsetX = 0f, float? floorY = null)
    {
        try
        {
            if (cachedScene == null)
            {
                cachedScene = ResourceLoader.Load<PackedScene>(scenePath);
            }
            if (cachedScene == null)
            {
                GD.PrintErr($"[chizuruCharacter] Failed to load smoke VFX scene: {scenePath}");
                return;
            }

            var instance = cachedScene.Instantiate<Node2D>();
            if (instance == null) return;

            // 添加到战斗场景
            var vfxContainer = room.GetNodeOrNull("VfxContainer");
            if (vfxContainer == null)
            {
                var canvasLayer = new CanvasLayer
                {
                    Name = "VfxContainer",
                    Layer = 10
                };
                room.AddChild(canvasLayer);
                vfxContainer = canvasLayer;
            }
            vfxContainer.AddChild(instance);

            // 设置位置
            instance.TopLevel = true;
            var basePos = spineSprite.GlobalPosition;
            // 如果指定了地板Y坐标，则使用地板Y，否则跟随人物当前Y
            var posY = floorY ?? basePos.Y;
            var finalX = basePos.X + offsetX;
            GD.Print($"[chizuruCharacter] DEBUG PlaySmokeVfx: basePos={basePos}, offsetX={offsetX}, finalX={finalX}, posY={posY}");
            instance.GlobalPosition = new Vector2(finalX, posY);
            instance.Visible = true;

            // 根据人物朝向翻转
            var direction = Vector2.Right; // 默认向右
            instance.Scale = new Vector2(direction.X >= 0 ? 1f : -1f, 1f);

            // 播放动画
            var animPlayer = instance.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
            if (animPlayer != null)
            {
                animPlayer.Play($"animations/{animName}");
                GD.Print($"[chizuruCharacter] Smoke VFX played: {animName} at {instance.GlobalPosition}");
            }
            else
            {
                GD.PrintErr($"[chizuruCharacter] Smoke VFX {animName}: No AnimationPlayer found!");
            }

            // 动画播放完成后自动释放
            if (animPlayer != null)
            {
                animPlayer.AnimationFinished += (_) => instance.QueueFree();
            }
            else
            {
                // 如果没有 AnimationPlayer，3秒后自动释放
                var timer = new Godot.Timer
                {
                    WaitTime = 3.0,
                    OneShot = true,
                    Autostart = true
                };
                instance.AddChild(timer);
                timer.Timeout += () => instance.QueueFree();
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] PlaySmokeVfx error ({animName}): {ex.Message}");
        }
    }

    /// <summary>
    /// 清理 VFX
    /// </summary>
    private static void CleanupVfx(Node? vfxRoot)
    {
        if (vfxRoot == null) return;

        try
        {
            vfxRoot.QueueFree();
        }
        catch { }
    }

    #endregion

    #region 目标解析

    /// <summary>
    /// 解析攻击目标。优先使用传入的目标，如果为 null 则尝试从游戏状态获取。
    /// 支持动态目标：在攻击序列中每段攻击前调用，可跟踪目标移动或切换目标。
    /// </summary>
    private static Creature? ResolveAttackTarget(Creature? preferredTarget)
    {
        // 优先使用传入的目标
        if (preferredTarget != null && !preferredTarget.IsDead)
            return preferredTarget;

        var room = NCombatRoom.Instance;
        if (room == null) return null;

        // 尝试获取当前正在执行的 CardModel 的目标
        // 通过遍历房间中的战斗状态来找到当前攻击目标
        try
        {
            // 方法1：尝试从 CombatState 获取当前目标
            var combatStateType = Type.GetType("MegaCrit.Sts2.Core.Combat.CombatState, MegaCrit.Sts2");
            if (combatStateType != null)
            {
                var instanceProp = combatStateType.GetProperty("Instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (instanceProp != null)
                {
                    var combatState = instanceProp.GetValue(null);
                    if (combatState != null)
                    {
                        // 尝试获取 CurrentTarget 或 SelectedTarget
                        var currentTargetProp = combatStateType.GetProperty("CurrentTarget");
                        if (currentTargetProp != null)
                        {
                            var currentTarget = currentTargetProp.GetValue(combatState) as Creature;
                            if (currentTarget != null && !currentTarget.IsDead && !currentTarget.IsPlayer)
                                return currentTarget;
                        }
                    }
                }
            }
        }
        catch { }

        // 方法2：获取玩家当前选中的目标（通过 SelectionReticle）
        try
        {
            var playerNode = room.CreatureNodes.FirstOrDefault(c => c.Entity.IsPlayer);
            var player = playerNode?.Entity;
            if (player != null)
            {
                var selectionProp = player.GetType().GetProperty("Selection");
                if (selectionProp != null)
                {
                    var selection = selectionProp.GetValue(player);
                    if (selection != null)
                    {
                        var targetProp = selection.GetType().GetProperty("TargetCreature");
                        if (targetProp != null)
                        {
                            var targetCreature = targetProp.GetValue(selection) as Creature;
                            if (targetCreature != null && !targetCreature.IsDead && !targetCreature.IsPlayer)
                                return targetCreature;
                        }
                    }
                }
            }
        }
        catch { }

        // 方法3：回退到第一个活着的敌人
        var enemyNode = room.CreatureNodes.FirstOrDefault(c => !c.Entity.IsPlayer && !c.Entity.IsDead);
        if (enemyNode != null)
            return enemyNode.Entity;

        return null;
    }

    /// <summary>
    /// 获取目标当前位置（实时更新，支持目标移动）
    /// </summary>
    private static Vector2 GetTargetPositionDynamic(Creature? target)
    {
        if (target == null) return Vector2.Zero;

        var room = NCombatRoom.Instance;
        if (room == null) return Vector2.Zero;

        var targetNode = room.GetCreatureNode(target);
        if (targetNode == null) return Vector2.Zero;

        return GetTargetPosition(targetNode);
    }

    #endregion

    #region 私有方法

    /// <summary>
    /// Tween 创建失败时的 fallback：原地播放多段攻击动画并造成伤害
    /// </summary>
    private static async Task PlayFallbackMultiHit(
        PlayerChoiceContext choiceContext,
        NCreature attackerNode,
        Creature attacker,
        Creature target,
        int[] damages,
        CardModel? card)
    {
        PlayAnimation(attackerNode, "attack_ready", loop: false);
        await Task.Delay(150);

        for (int i = 0; i < damages.Length; i++)
        {
            var animName = i % 2 == 0 ? "attack_play1" : "attack_play2";
            PlayAnimation(attackerNode, animName, loop: false);
            await ExecuteDirectDamage(choiceContext, target, damages[i], attacker, card);
            await Task.Delay(670);
        }

        PlayAnimation(attackerNode, "attack_end", loop: false);
        await Task.Delay(200);
        PlayAnimation(attackerNode, "b_idle", loop: true);
    }

    /// <summary>
    /// 手动计算 Power 加成后执行伤害。用于自定义动画路径（不走 DamageCmd.Attack 避免 TriggerAnim 递归）。
    /// 在 Skill 时间轴内部调用时使用，避免 TriggerAnimPatch 拦截导致死锁。
    /// </summary>
    public static async Task ExecuteDirectDamage(
        PlayerChoiceContext choiceContext,
        Creature target,
        int damage,
        Creature attacker,
        CardModel? card)
    {
        decimal finalDamage = damage;
        if (card?.Owner?.Creature != null && card.Owner.RunState != null && target.CombatState != null)
        {
            finalDamage = Hook.ModifyDamage(
                card.Owner.RunState,
                target.CombatState,
                target,
                attacker,
                damage,
                ValueProp.Move,
                card,
                null,
                ModifyDamageHookType.All,
                CardPreviewMode.None,
                out _);
        }
        await CreatureCmd.Damage(choiceContext, target, finalDamage, ValueProp.Move | ValueProp.Unpowered, card, null);
    }

    /// <summary>
    /// 播放指定动画
    /// </summary>
    private static void PlayAnimation(NCreature attackerNode, string animName, bool loop)
    {
        var spineBody = attackerNode.Visuals?.SpineBody;
        if (spineBody == null) return;

        var state = spineBody.GetAnimationState();
        state.SetAnimation(animName, loop);
    }

    /// <summary>
    /// 角色的原始 Spine 位置缓存。在战斗开始时记录，用于避免多次攻击后的累积位移。
    /// 缓存两个值：
    /// - LocalPosition: Spine Sprite 相对于 Visuals 的 Position（用于精确复位）
    /// - GlobalPosition: Spine Sprite 的世界坐标（用于计算方向和 impact）
    /// Key: Creature.CombatId (uint)
    /// </summary>
    private static readonly Dictionary<uint, (Vector2 Local, Vector2 Global)> _originalPositionCache = new();

    /// <summary>
    /// 获取角色的原始 Spine 局部位置（相对于 Visuals 的 Position）。用于复位。
    /// </summary>
    private static Vector2 GetOriginalLocalPosition(NCreature creature)
    {
        var cache = GetOriginalPositionCache(creature);
        return cache.Local;
    }

    /// <summary>
    /// 获取角色的原始 Spine 世界位置（GlobalPosition）。用于计算方向和 impact。
    /// </summary>
    private static Vector2 GetOriginalGlobalPosition(NCreature creature)
    {
        var cache = GetOriginalPositionCache(creature);
        return cache.Global;
    }

    private static (Vector2 Local, Vector2 Global) GetOriginalPositionCache(NCreature creature)
    {
        var entity = creature.Entity;
        var combatId = entity.CombatId;

        // 如果已缓存，直接返回缓存值
        if (combatId.HasValue && _originalPositionCache.TryGetValue(combatId.Value, out var cached))
        {
            return cached;
        }

        // 第一次调用：获取 Spine Sprite 的位置并缓存
        var spine = GetSpineSprite(creature);
        if (spine != null && IsValid(spine))
        {
            var local = spine.Position;
            var global = spine.GlobalPosition;
            var result = (local, global);
            if (combatId.HasValue)
                _originalPositionCache[combatId.Value] = result;
            return result;
        }

        return (Vector2.Zero, Vector2.Zero);
    }

    /// <summary>
    /// 清除位置缓存（战斗结束时调用）
    /// </summary>
    public static void ClearOriginalPositionCache()
    {
        _originalPositionCache.Clear();
    }

    /// <summary>
    /// 将 Spine Sprite 复位到原始位置。
    /// originalPos 是缓存的局部 Position（相对于 Visuals），直接赋值即可。
    /// </summary>
    private static void ResetSpineToOriginalPosition(Node2D spineSprite, NCreature attackerNode, Vector2 originalPos)
    {
        if (!IsValid(spineSprite)) return;

        // originalPos 是局部 Position，直接设置
        spineSprite.Position = originalPos;
        GD.Print($"[chizuruCharacter] DEBUG ResetSpine: position={originalPos}, result={spineSprite.GlobalPosition}");
    }

    /// <summary>
    /// 获取角色的 Spine 身体节点
    /// </summary>
    private static Node2D? GetSpineSprite(NCreature creature)
    {
        try
        {
            var bodyProp = creature.Visuals?.GetType().GetProperty("Body", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (bodyProp != null)
            {
                var body = bodyProp.GetValue(creature.Visuals) as Node2D;
                if (body != null && IsValid(body))
                    return body;
            }
        }
        catch { }

        try
        {
            var sprite = creature.Visuals?.GetNodeOrNull("Visuals/SpineSprite") as Node2D;
            if (sprite != null && IsValid(sprite))
                return sprite;
        }
        catch { }

        try
        {
            if (creature.Visuals != null && IsValid(creature.Visuals))
                return creature.Visuals;
        }
        catch { }

        return null;
    }

    /// <summary>
    /// 获取目标位置
    /// </summary>
    private static Vector2 GetTargetPosition(NCreature targetNode)
    {
        try
        {
            var centerPos = targetNode.Visuals?.GetNodeOrNull("CenterPos") as Marker2D;
            if (centerPos != null && IsValid(centerPos))
                return centerPos.GlobalPosition;
        }
        catch { }

        try
        {
            if (targetNode.Visuals != null && IsValid(targetNode.Visuals))
                return targetNode.Visuals.GlobalPosition;
        }
        catch { }

        return Vector2.Zero;
    }

    /// <summary>
    /// 获取 MegaSprite 控制器
    /// </summary>
    private static MegaCrit.Sts2.Core.Bindings.MegaSpine.MegaSprite? GetMegaSprite(NCreature creature)
    {
        try
        {
            var body = creature.Visuals?.GetCurrentBody();
            if (body != null)
            {
                return new MegaCrit.Sts2.Core.Bindings.MegaSpine.MegaSprite(body);
            }
        }
        catch { }

        return null;
    }

    /// <summary>
    /// 检查 Godot 对象是否有效
    /// </summary>
    private static bool IsValid(GodotObject? obj)
    {
        return obj != null && GodotObject.IsInstanceValid(obj);
    }

    #endregion
}
