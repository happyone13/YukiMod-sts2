using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
using STS2RitsuLib;
using lin.Diagnostics;

namespace lin.Characters;

// 战斗开场 / 胜利的 Spine 姿态，挂点与触发器名沿用 arabella 已验证的实现：
//   入场：CombatStartingEvent → trigger "Enter"   → enter_play（单次）→ idle
//   胜利：CombatVictoryEvent  → trigger "Victory" → victory_ready → victory(loop)
//
// CombatStartingEvent 由 RitsuLib 在 Hook.BeforeCombatStart 前缀发布；此时 NCombatRoom._Ready
// 已创建我方 NCreature（其 _Ready 里调用 GenerateAnimator），节点和状态机都已就绪。
// 取不到节点时静默跳过，不阻塞战斗流程。
internal static class LinCombatAnimations
{
    // 触发器名与 arabella 保持一致。
    internal const string EnterTrigger = "Enter";
    internal const string VictoryTrigger = "Victory";

    // 动画名取自 1018 骨架；CZN 完整入场链是 enter_ready → enter_play → enter_end，
    // 本 mod 只接中段 enter_play。
    internal const string EnterClip = "enter_play";
    internal const string VictoryReadyClip = "victory_ready";
    internal const string VictoryClip = "victory";

    // 胜利姿态的等待上限。普通攻击约 0.9s，大招 UG/UX 收尾可能需要更长时间。
    private const ulong VictoryDeferLimitMs = 2000;
    private const ulong CinematicVictoryDeferLimitMs = 5000;

    internal static void OnCombatStarting(CombatStartingEvent evt)
    {
        try
        {
            Trigger(evt.RunState, EnterTrigger);
            LinTrace.Info("combat.enter", "trigger=Enter");
        }
        catch
        {
            // 入场姿态失败不能影响战斗开始。
        }
    }

    internal static void OnCombatVictory(CombatVictoryEvent evt)
    {
        try
        {
            var player = LocalContext.GetMe(evt.RunState);
            if (player != null &&
                NCombatRoom.Instance?.GetCreatureNode(player.Creature) is { Visuals: LinCreatureVisuals } actor)
            {
                DeferVictory(actor);
            }
        }
        catch
        {
            // 胜利姿态失败不能影响结算。
        }
    }

    private static void Trigger(IRunState runState, string trigger)
    {
        var player = LocalContext.GetMe(runState);
        if (player != null &&
            NCombatRoom.Instance?.GetCreatureNode(player.Creature) is { Visuals: LinCreatureVisuals } actor)
        {
            actor.SetAnimationTrigger(trigger);
        }
    }

    // CombatVictoryEvent 是在最后一击的结算里发出的，此时挥砍 / 施法可能还在播。
    // 直接切 victory_ready 会把终结一击的动作和回位吃掉（实测 attack_play1 只走到 7.5%，
    // 角色还没回原位就进了胜利姿态），所以等 LinCreatureVisuals 上所有出招 VFX 收尾
    // （回位完成、标记清空）后再切；带 2s 上限兜底，避免异常状态卡住。
    private static void DeferVictory(NCreature actor)
    {
        if (actor.GetTree() is not { } tree)
            return;

        var limit = HasActiveCinematic(actor) ? CinematicVictoryDeferLimitMs : VictoryDeferLimitMs;
        var deadline = Time.GetTicksMsec() + limit;

        void Poll()
        {
            if (GodotObject.IsInstanceValid(actor) && Time.GetTicksMsec() < deadline && IsBusy(actor))
                return;

            tree.ProcessFrame -= Poll;
            if (GodotObject.IsInstanceValid(actor) && actor.Entity.IsAlive)
            {
                actor.SetAnimationTrigger(VictoryTrigger);
                LinTrace.Info("combat.victory", $"actor={actor.Entity.Name} trigger=Victory");
            }
        }

        tree.ProcessFrame += Poll;
    }

    private static bool HasActiveCinematic(NCreature actor) =>
        actor.Visuals is LinCreatureVisuals { UgAttack: not null } or LinCreatureVisuals { UxAttack: not null };

    private static bool IsBusy(NCreature actor)
    {
        if (actor.Visuals is not LinCreatureVisuals visuals)
            return false;

        return visuals.SingleAttack != null || visuals.U1Attack != null || visuals.RandomAttack != null ||
            visuals.SkillVisual != null || visuals.U4Buff != null ||
            visuals.UgAttack != null || visuals.UxAttack != null;
    }
}
