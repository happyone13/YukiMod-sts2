using chizuruCharacter.chizuruCharacterCode.Character;
using chizuruCharacter.chizuruCharacterCode.Services;
using chizuruCharacter.chizuruCharacterCode.Timeline;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using YukiMod.YukiModCode.Services;

namespace chizuruCharacter.chizuruCharacterCode.Patches;

/// <summary>
/// Patch CreatureCmd.TriggerAnim：完全接管千鹤角色的攻击动画。
/// 
/// 核心设计：
/// - 拦截所有 TriggerAnim 调用（单体 + 群体）
/// - 播放原版 SFX
/// - 增加段数到序列管理器
/// - 等待该段动画完成后再返回
/// - AttackCommand.Execute 会 await 这个等待，所以伤害判定和动画同步
/// </summary>
[HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.TriggerAnim))]
public static class ChizuruTriggerAnimPatch
{
    /// <summary>
    /// 解析当前攻击目标。优先从 AttackCommand.Execute Patch 记录的目标获取，
    /// 而不是默认取第一个敌人。
    /// </summary>
    private static Creature? ResolveAttackTarget()
    {
        var room = NCombatRoom.Instance;
        if (room == null) return null;

        // 方法1：从 AttackCommand.Execute Patch 获取当前攻击目标（最准确）
        var recordedTarget = ChizuruGenericAttackPatch.GetCurrentAttackTarget();
        if (recordedTarget != null)
            return recordedTarget;

        // 方法2：获取玩家当前选中的目标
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

    public static bool Prefix(Creature creature, string triggerName, float waitTime, ref Task __result)
    {
        if (!creature.IsPlayer)
            return true;

        if (!ChizuruSkin.IsActiveFor(creature))
            return true;

        if (SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant)
            return true;

        var nCreature = NCombatRoom.Instance?.GetCreatureNode(creature);
        if (nCreature == null || nCreature.Visuals is not ChizuruCreatureVisuals)
            return true;

        // ===== 攻击动画处理 =====
        if (triggerName == "Attack" || triggerName == "AttackSingle" || triggerName == "AttackTriple")
        {
            if (UxTimeline.UxTimelineActive || YukiReplayVisuals.ShouldSkip(creature))
            {
                __result = Task.CompletedTask;
                return false;
            }

            if (ChizuruAttackSequenceManager.IsCustomCardHandlingAttack)
            {
                __result = Task.CompletedTask;
                return false;
            }

            bool isAllEnemies = ChizuruGenericAttackPatch.IsAllEnemiesAttackActive();
            if (!isAllEnemies && !creature.IsDead)
            {
                ChizuruAudioService.TryPlayAttackVoice();
            }

            if (isAllEnemies)
            {
                __result = ChizuruAllEnemiesSequenceManager.TriggerAttackAndWaitAsync(nCreature);
            }
            else
            {
                Creature? targetCreature = ResolveAttackTarget();
                __result = ChizuruAttackSequenceManager.TriggerAttackAndWaitAsync(nCreature, targetCreature);
            }

            return false;
        }

        // ===== Skill/Cast 动画处理 =====
        if (triggerName == "Cast")
        {
            __result = Task.CompletedTask;
            return false;
        }

        return true;
    }
}

#region 单体攻击序列管理器

/// <summary>
/// 千鹤角色单体攻击序列管理器。
/// </summary>
public static class ChizuruAttackSequenceManager
{
    public static bool IsInSequence => _currentSequence != null;
    private static AttackSequence? _currentSequence;
    private const int SequenceTimeoutMs = 8000;

    /// <summary>
    /// 自定义卡牌（如 chizuruStrike）是否正在处理攻击动画。
    /// 当为 true 时，TriggerAnim Patch 跳过 AttackCommand 的 TriggerAnim，
    /// 避免重复注册 hit 到序列管理器。
    /// </summary>
    public static bool IsCustomCardHandlingAttack { get; set; }

    public static void RequestEndCurrentSequence()
    {
        _currentSequence?.RequestEnd();
    }

    public static async Task TriggerAttackAndWaitAsync(NCreature attackerNode, Creature? target)
    {
        var now = DateTime.Now;

        if (_currentSequence != null)
        {
            var elapsed = (now - _currentSequence.LastAttackTime).TotalMilliseconds;
            GD.Print($"[ChizuruAttackSequenceManager] Existing sequence found, elapsed={elapsed:F0}ms, timeout={SequenceTimeoutMs}ms");
            if (elapsed < SequenceTimeoutMs)
            {
                var tcs = _currentSequence.AddHit(target);
                GD.Print($"[ChizuruAttackSequenceManager] AddHit called, waiting for completion...");
                await tcs.Task;
                GD.Print($"[ChizuruAttackSequenceManager] Hit completed");
                return;
            }
            else
            {
                GD.Print($"[ChizuruAttackSequenceManager] Sequence timed out, cancelling...");
                _currentSequence.Cancel();
            }
        }

        GD.Print($"[ChizuruAttackSequenceManager] Creating new sequence for target={target?.Name ?? "null"}");
        int expectedHitCount = ChizuruGenericAttackPatch.GetAndClearExpectedHitCount();
        GD.Print($"[ChizuruAttackSequenceManager] Expected hit count={expectedHitCount}");
        _currentSequence = new AttackSequence(attackerNode, target, expectedHitCount);
        await _currentSequence.WaitForHitAsync(0);
        GD.Print($"[ChizuruAttackSequenceManager] First hit completed");
    }

    public interface IAttackSequenceState
    {
        bool ConsumePendingHit();
        bool IsLastHit { get; }
        int GetCurrentHitIndex();
        bool IsCancelled { get; }
        void CompleteHit(int hitIndex);
        bool HasPendingHits { get; }
        /// <summary>
        /// 纯事件驱动等待新 hit。当 AddHit 被调用时返回 true；
        /// 当 RequestEnd() 被调用时返回 false。
        /// 无超时，完全由外部事件触发。
        /// </summary>
        Task<bool> WaitForNewHitAsync(CancellationToken cancellationToken = default);
        /// <summary>
        /// 序列是否已完成准备阶段（ready + 后撤 + 冲锋）。
        /// 用于连续攻击时跳过重复的准备动画。
        /// </summary>
        bool HasPrepared { get; }
        /// <summary>
        /// 标记准备阶段已完成。
        /// </summary>
        void MarkPrepared();
        /// <summary>
        /// 请求结束序列。会唤醒 WaitForNewHitAsync 并使其返回 false。
        /// </summary>
        void RequestEnd();
    }

    private class AttackSequence : IAttackSequenceState
    {
        private readonly NCreature _attackerNode;
        private Creature? _target;
        private bool _isCancelled;
        private int _pendingHits = 1;
        private int _totalHits = 1;
        private int _completedHits = 0;
        private bool _newHitAdded = false;
        private TaskCompletionSource<bool>? _newHitSignal;
        private readonly List<TaskCompletionSource> _hitCompletionSources = new();
        private readonly object _lock = new();
        private bool _hasPrepared = false;
        private bool _endRequested = false;
        private readonly int _expectedHitCount;

        public DateTime LastAttackTime { get; private set; }

        public AttackSequence(NCreature attackerNode, Creature? target, int expectedHitCount)
        {
            _attackerNode = attackerNode;
            _target = target;
            _expectedHitCount = expectedHitCount > 0 ? expectedHitCount : 1;
            LastAttackTime = DateTime.Now;
            _hitCompletionSources.Add(new TaskCompletionSource());
            _ = PlayAttackSequenceAsync();
        }

        public TaskCompletionSource AddHit(Creature? target)
        {
            lock (_lock)
            {
                if (_isCancelled) return new TaskCompletionSource();
                if (target != null) _target = target;
                LastAttackTime = DateTime.Now;
                _pendingHits++;
                _totalHits++;
                _newHitAdded = true;  // 标记有新的 hit 加入
                _endRequested = false; // 重置结束请求（新 hit 到来，不应该结束）
                // 通知等待的循环有新的 hit 加入
                _newHitSignal?.TrySetResult(true);
                _newHitSignal = null;
                var tcs = new TaskCompletionSource();
                _hitCompletionSources.Add(tcs);
                return tcs;
            }
        }

        public async Task WaitForHitAsync(int hitIndex)
        {
            TaskCompletionSource? tcs;
            lock (_lock)
            {
                if (hitIndex < _hitCompletionSources.Count)
                    tcs = _hitCompletionSources[hitIndex];
                else
                    return;
            }
            await tcs.Task;
        }

        public void CompleteHit(int hitIndex)
        {
            lock (_lock)
            {
                if (hitIndex < _hitCompletionSources.Count)
                {
                    _hitCompletionSources[hitIndex].TrySetResult();
                    _completedHits = Math.Max(_completedHits, hitIndex + 1);
                }
            }
        }

        public void Cancel()
        {
            lock (_lock)
            {
                _isCancelled = true;
                _pendingHits = 0;
                _newHitAdded = false;
                foreach (var tcs in _hitCompletionSources)
                    tcs.TrySetCanceled();
                // 同时取消正在等待新 hit 的信号
                _newHitSignal?.TrySetResult(false);
                _newHitSignal = null;
                if (_currentSequence == this)
                    _currentSequence = null;
            }
        }

        private async Task PlayAttackSequenceAsync()
        {
            try
            {
                GD.Print($"[ChizuruAttackSequenceManager] PlayAttackSequenceAsync starting...");
                await ChizuruAttackAnimator.PlayMultiHitSequenceAsync(_attackerNode, _target, this);
                GD.Print($"[ChizuruAttackSequenceManager] PlayAttackSequenceAsync completed, calling EndSequence");
                EndSequence();
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[chizuruCharacter] Attack sequence error: {ex.Message}");
                EndSequence();
            }
        }

        public bool ConsumePendingHit()
        {
            lock (_lock)
            {
                if (_pendingHits > 0)
                {
                    _pendingHits--;
                    _newHitAdded = false;  // 消耗 hit 后重置标志
                    return true;
                }
                // _pendingHits 为 0 但 _newHitAdded 仍为 true 时（异常退出导致），重置标志防止死循环
                if (_newHitAdded)
                {
                    _newHitAdded = false;
                }
                return false;
            }
        }

        public bool IsLastHit => _pendingHits <= 0 && !_newHitAdded;
        public int GetCurrentHitIndex() => _totalHits - _pendingHits;
        public bool IsCancelled => _isCancelled;
        public bool HasPendingHits => _pendingHits > 0;
        public bool HasPrepared => _hasPrepared;

        public void MarkPrepared()
        {
            lock (_lock) { _hasPrepared = true; }
        }

        public void RequestEnd()
        {
            lock (_lock)
            {
                _endRequested = true;
                _newHitSignal?.TrySetResult(false);
                _newHitSignal = null;
            }
        }

        public async Task<bool> WaitForNewHitAsync(CancellationToken cancellationToken = default)
        {
            TaskCompletionSource<bool>? tcs;
            lock (_lock)
            {
                if (_isCancelled || _endRequested) return false;
                if (_pendingHits > 0 || _newHitAdded) return true;

                if (_target != null && _target.IsDead)
                    return false;

                _newHitSignal = new TaskCompletionSource<bool>();
                tcs = _newHitSignal;
            }
            if (tcs != null)
            {
                const int maxRetries = 2;
                for (int retry = 0; retry <= maxRetries; retry++)
                {
                    try
                    {
                        // 事件驱动 + 短超时
                        // 连续攻击时 AddHit 会立即唤醒（零延迟）
                        return await tcs.Task.WaitAsync(TimeSpan.FromMilliseconds(200), cancellationToken);
                    }
                    catch (TimeoutException)
                    {
                        // 超时后检查 ActionQueue：如果队列不为空，说明还有卡牌在处理，继续等待
                        try
                        {
                            var actionQueueSet = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.ActionQueueSet;
                            if (actionQueueSet != null && !actionQueueSet.IsEmpty)
                            {
                                // 队列不为空，还有卡牌在处理，重新创建等待信号
                                lock (_lock)
                                {
                                    if (_isCancelled || _endRequested) return false;
                                    _newHitSignal = new TaskCompletionSource<bool>();
                                    tcs = _newHitSignal;
                                }
                                continue; // 重试
                            }
                        }
                        catch (Exception)
                        {
                            // 异常时保守处理
                        }

                        // 队列为空，没有更多卡牌
                        return false;
                    }
                    catch (OperationCanceledException)
                    {
                        return false;
                    }
                }

                // 重试次数用完，结束序列
                return false;
            }
            return true;
        }

        private int _endSequenceRetryCount = 0;
        private const int MaxEndSequenceRetries = 3;

        private void EndSequence()
        {
            lock (_lock)
            {
                // 如果序列已被取消或请求结束，不再重新启动，直接清理
                if (_isCancelled || _endRequested)
                {
                    if (_currentSequence == this)
                        _currentSequence = null;
                    return;
                }

                // 如果有新的 hit 加入（AddHit 在序列结束时调用），重新启动动画序列
                // 但限制重试次数，防止 PlayMultiHitSequenceAsync 早期返回导致无限递归
                if ((_pendingHits > 0 || _newHitAdded) && _endSequenceRetryCount < MaxEndSequenceRetries)
                {
                    _endSequenceRetryCount++;
                    _newHitAdded = false;
                    _ = PlayAttackSequenceAsync();
                    return;
                }
                
                // 没有 pending hit 或重试次数用尽，请求结束序列
                // 这会唤醒 WaitForNewHitAsync 使其返回 false
                RequestEnd();
                
                // 序列已结束，清理 _currentSequence 防止被错误复用
                if (_currentSequence == this)
                    _currentSequence = null;
            }
        }
    }
}

#endregion

#region 群体攻击序列管理器

/// <summary>
/// 千鹤角色群体攻击序列管理器。
/// 与单体攻击管理器类似，但播放 ug_all_attack_1 动画。
/// </summary>
public static class ChizuruAllEnemiesSequenceManager
{
    public static bool IsInSequence => _currentSequence != null;
    private static AllEnemiesSequence? _currentSequence;
    private const int SequenceTimeoutMs = 8000;

    public static async Task TriggerAttackAndWaitAsync(NCreature attackerNode)
    {
        var now = DateTime.Now;

        if (_currentSequence != null)
        {
            var elapsed = (now - _currentSequence.LastAttackTime).TotalMilliseconds;
            if (elapsed < SequenceTimeoutMs)
            {
                var tcs = _currentSequence.AddHit();
                await tcs.Task;
                return;
            }
            else
            {
                _currentSequence.Cancel();
            }
        }

        _currentSequence = new AllEnemiesSequence(attackerNode);
        await _currentSequence.WaitForHitAsync(0);
    }

    public interface IAllEnemiesSequenceState
    {
        bool ConsumePendingHit();
        bool IsLastHit { get; }
        int GetCurrentHitIndex();
        bool IsCancelled { get; }
        void CompleteHit(int hitIndex);
    }

    private class AllEnemiesSequence : IAllEnemiesSequenceState
    {
        private readonly NCreature _attackerNode;
        private bool _isCancelled;
        private int _pendingHits = 1;
        private int _totalHits = 1;
        private int _completedHits = 0;
        private readonly List<TaskCompletionSource> _hitCompletionSources = new();
        private readonly object _lock = new();

        public DateTime LastAttackTime { get; private set; }

        public AllEnemiesSequence(NCreature attackerNode)
        {
            _attackerNode = attackerNode;
            LastAttackTime = DateTime.Now;
            _hitCompletionSources.Add(new TaskCompletionSource());
            _ = PlayAttackSequenceAsync();
        }

        public TaskCompletionSource AddHit()
        {
            lock (_lock)
            {
                if (_isCancelled) return new TaskCompletionSource();
                LastAttackTime = DateTime.Now;
                _pendingHits++;
                _totalHits++;
                var tcs = new TaskCompletionSource();
                _hitCompletionSources.Add(tcs);
                return tcs;
            }
        }

        public async Task WaitForHitAsync(int hitIndex)
        {
            TaskCompletionSource? tcs;
            lock (_lock)
            {
                if (hitIndex < _hitCompletionSources.Count)
                    tcs = _hitCompletionSources[hitIndex];
                else
                    return;
            }
            await tcs.Task;
        }

        public void CompleteHit(int hitIndex)
        {
            lock (_lock)
            {
                if (hitIndex < _hitCompletionSources.Count)
                {
                    _hitCompletionSources[hitIndex].TrySetResult();
                    _completedHits = Math.Max(_completedHits, hitIndex + 1);
                }
            }
        }

        public void Cancel()
        {
            lock (_lock)
            {
                _isCancelled = true;
                _pendingHits = 0;
                foreach (var tcs in _hitCompletionSources)
                    tcs.TrySetCanceled();
                if (_currentSequence == this)
                    _currentSequence = null;
            }
        }

        private async Task PlayAttackSequenceAsync()
        {
            try
            {
                await ChizuruAttackAnimator.PlayAllEnemiesSequenceAsync(_attackerNode, this);
                EndSequence();
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[chizuruCharacter] All enemies sequence error: {ex.Message}");
                EndSequence();
            }
        }

        public bool ConsumePendingHit()
        {
            lock (_lock)
            {
                if (_pendingHits > 0)
                {
                    _pendingHits--;
                    return true;
                }
                return false;
            }
        }

        public bool IsLastHit => _pendingHits <= 0;
        public int GetCurrentHitIndex() => _totalHits - _pendingHits;
        public bool IsCancelled => _isCancelled;

        private void EndSequence()
        {
            lock (_lock)
            {
                _isCancelled = true;
                foreach (var tcs in _hitCompletionSources)
                    tcs.TrySetResult();
                if (_currentSequence == this)
                    _currentSequence = null;
            }
        }
    }
}

#endregion

#region 群体攻击检测与 SetAnimationTrigger Patch

/// <summary>
/// 千鹤角色通用攻击动画 Patch。
/// 拦截 NCreature.SetAnimationTrigger("Attack")，防止原版动画播放。
/// </summary>
[HarmonyPatch(typeof(NCreature), nameof(NCreature.SetAnimationTrigger))]
public static class ChizuruGenericAttackPatch
{
    public static bool IsAllEnemiesAttack => _isAllEnemiesAttack;
    private static bool _isAllEnemiesAttack;

    public static bool IsAllEnemiesAttackActive()
    {
        // 只有显式标记的群体攻击才返回 true
        // 不再使用时间窗口，避免单体攻击被误判为群体攻击
        return _isAllEnemiesAttack;
    }

    public static void SetAllEnemiesAttack(bool value)
    {
        _isAllEnemiesAttack = value;
    }

    private static DateTime _lastAllEnemiesCardTime = DateTime.MinValue;
    private const int AllEnemiesTimeWindowMs = 10000;

    public static void RecordAllEnemiesCard()
    {
        _lastAllEnemiesCardTime = DateTime.Now;
        _isAllEnemiesAttack = true;
    }

    public static void ClearAllEnemiesAttack()
    {
        _isAllEnemiesAttack = false;
        _lastAllEnemiesCardTime = DateTime.MinValue;
    }

    public static void SetAllEnemiesHitCount(int hitCount)
    {
        _allEnemiesHitCount = hitCount;
    }

    private static int _allEnemiesHitCount = 1;
    public static int AllEnemiesHitCount => _allEnemiesHitCount;

    private static int _expectedHitCount = 0;

    public static void SetExpectedHitCount(int hitCount)
    {
        _expectedHitCount = hitCount;
    }

    public static int GetAndClearExpectedHitCount()
    {
        var count = _expectedHitCount;
        _expectedHitCount = 0;
        return count;
    }

    // 当前攻击目标（由 AttackCommand.Execute Patch 设置，TriggerAnim Patch 读取）
    private static Creature? _currentAttackTarget;
    private static DateTime _currentAttackTargetSetTime = DateTime.MinValue;
    private const int AttackTargetTimeoutMs = 5000; // 5秒超时

    public static void SetCurrentAttackTarget(Creature target)
    {
        _currentAttackTarget = target;
        _currentAttackTargetSetTime = DateTime.Now;
    }

    public static Creature? GetCurrentAttackTarget()
    {
        // 检查目标是否超时
        var elapsed = (DateTime.Now - _currentAttackTargetSetTime).TotalMilliseconds;
        if (elapsed > AttackTargetTimeoutMs)
        {
            _currentAttackTarget = null;
            return null;
        }

        // 检查目标是否仍然存活
        if (_currentAttackTarget != null && (_currentAttackTarget.IsDead || _currentAttackTarget.IsPlayer))
        {
            _currentAttackTarget = null;
            return null;
        }

        return _currentAttackTarget;
    }

    public static bool Prefix(NCreature __instance, string trigger)
    {
        if (__instance?.Visuals is not ChizuruCreatureVisuals)
            return true;

        // ===== 攻击动画拦截 =====
        if (trigger == "Attack" || trigger == "AttackSingle" || trigger == "AttackTriple")
        {
            if (SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant)
                return true;

            var visuals = __instance.Visuals;
            if (visuals == null || !visuals.HasSpineAnimation)
                return true;

            // 所有攻击动画都已被 TriggerAnim Patch 接管
            return false;
        }

        // ===== 受击动画：播放千鹤受击语音 =====
        if (trigger == "Hit")
        {
            ChizuruAudioService.TryPlayHitVoice();
            return true;
        }

        return true;
    }
}

#endregion
