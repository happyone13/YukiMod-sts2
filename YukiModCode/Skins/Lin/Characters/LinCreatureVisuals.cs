using MegaCrit.Sts2.Core.Nodes.Combat;
using lin.Vfx;

namespace lin.Characters;

public partial class LinCreatureVisuals : NCreatureVisuals
{
    private LinCloseCombatMotion? _closeCombatMotion;
    internal LinCloseCombatMotion CloseCombatMotion => _closeCombatMotion ??= new(this);

    internal LinSingleAttack? SingleAttack { get; set; }
    internal LinU1Attack? U1Attack { get; set; }
    internal LinRandomAttack? RandomAttack { get; set; }
    internal LinSkillVisual? SkillVisual { get; set; }
    internal LinU4Buff? U4Buff { get; set; }
    internal LinUgAttack? UgAttack { get; set; }
    internal LinUxAttack? UxAttack { get; set; }

    // End the displaced session before the next timeline records its home or starts a cast.
    internal void RestoreAttackPosition(bool recover)
    {
        U1Attack?.Restore(recover);
        RandomAttack?.RestorePosition();
        SingleAttack?.Restore(recover);
    }

    // 群体攻击的每段可能各自成一个 AttackCommand，交替状态只能挂在角色节点上，否则每段都从 2 开始。
    internal int AoeSwings { get; set; }
}
