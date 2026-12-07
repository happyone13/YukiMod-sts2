using HarmonyLib;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Models;
using lin.Characters;
using lin.Vfx;

namespace lin.Patches;

[HarmonyPatch(typeof(CharacterModel), nameof(CharacterModel.GenerateAnimator))]
internal static class LinAnimatorPatch
{
    private static bool Prefix(CharacterModel __instance, MegaSprite controller, ref CreatureAnimator __result)
    {
        if (!LinSkin.IsLinCharacter(__instance))
        {
            return true;
        }

        __result = CreateAnimator(controller);
        return false;
    }

    internal static CreatureAnimator CreateAnimator(MegaSprite controller)
    {

        var idle = new AnimState("idle", isLooping: true);
        var backToIdle = new AnimState("b_idle_to_idle") { NextState = idle };
        var combatIdle = new AnimState("b_idle", isLooping: true);
        var aim = new AnimState("idle_to_b_idle") { NextState = combatIdle };
        var attackEnd = new AnimState("attack_end") { NextState = backToIdle };
        var attackPlay = new AnimState("attack_play1") { NextState = attackEnd };
        var attack = new AnimState("attack_ready") { NextState = attackPlay };
        var heavyPlay = new AnimState("attack_play2") { NextState = attackEnd };
        var heavyAttack = new AnimState("attack_ready") { NextState = heavyPlay };
        var hit = new AnimState("hit") { NextState = idle };
        var buff = new AnimState("buff_play") { NextState = idle };
        var cast = new AnimState("buff_ready") { NextState = buff };
        var dead = new AnimState("death");
        var death = new AnimState("death_ready") { NextState = dead };

        // 入场：只播 enter_play 这一段，播完回待机。触发点是 CombatStartingEvent。
        var enter = new AnimState(LinCombatAnimations.EnterClip) { NextState = idle };

        // 胜利：victory_ready → victory(loop)，触发点是 CombatVictoryEvent。
        var victory = new AnimState(LinCombatAnimations.VictoryClip, isLooping: true);
        var victoryReady = new AnimState(LinCombatAnimations.VictoryReadyClip) { NextState = victory };

        var animator = new CreatureAnimator(idle, controller);
        animator.AddAnyState("Idle", idle);
        animator.AddAnyState("Relaxed", idle);
        animator.AddAnyState("Attack", attack);
        animator.AddAnyState("heavyAttack", heavyAttack);
        animator.AddAnyState(LinBattleReady.AimTrigger, aim);
        animator.AddAnyState(LinBattleReady.LowerTrigger, backToIdle);
        animator.AddAnyState(LinSingleAttack.ReadyTrigger, new AnimState("attack_ready"));
        animator.AddAnyState(LinSingleAttack.FirstTrigger, new AnimState("attack_play1"));
        animator.AddAnyState(LinSingleAttack.SecondTrigger, new AnimState("attack_play2"));
        animator.AddAnyState(LinSingleAttack.RecoverTrigger, attackEnd);
        animator.AddAnyState(LinRandomAttack.ReadyTrigger, new AnimState(LinRandomAttack.ReadyClip));
        animator.AddAnyState(LinUgAttack.Trigger, new AnimState(LinUgAttack.Clip) { NextState = backToIdle });
        for (int phase = 1; phase <= 5; phase++)
            animator.AddAnyState(LinUxAttack.ClipTrigger(phase), new AnimState($"ux_attack_{phase}"));
        animator.AddAnyState(LinU3Attack.ReadyTrigger, new AnimState(LinU3Attack.ReadyClip));
        animator.AddAnyState(LinU3Attack.PlayTrigger, new AnimState(LinU3Attack.PlayClip));
        animator.AddAnyState(LinU3Attack.EndTrigger, new AnimState(LinU3Attack.EndClip) { NextState = backToIdle });
        animator.AddAnyState(LinU1Attack.ReadyTrigger, new AnimState(LinU1Attack.ReadyClip));
        animator.AddAnyState(LinU1Attack.PlayTrigger, new AnimState(LinU1Attack.PlayClip));
        animator.AddAnyState(LinU1Attack.EndTrigger, new AnimState(LinU1Attack.EndClip) { NextState = backToIdle });
        animator.AddAnyState(LinSkillVisual.U2ReadyTrigger, new AnimState(LinSkillVisual.U2ReadyClip));
        animator.AddAnyState(LinSkillVisual.U2PlayTrigger, new AnimState(LinSkillVisual.U2PlayClip) { NextState = backToIdle });
        animator.AddAnyState(LinSkillVisual.DefenseReadyTrigger, new AnimState(LinSkillVisual.DefenseReadyClip));
        animator.AddAnyState(LinSkillVisual.DefensePlayTrigger, new AnimState(LinSkillVisual.DefensePlayClip) { NextState = backToIdle });
        animator.AddAnyState(LinSkillVisual.CureReadyTrigger, new AnimState(LinSkillVisual.CureReadyClip));
        animator.AddAnyState(LinSkillVisual.CurePlayTrigger, new AnimState(LinSkillVisual.CurePlayClip) { NextState = backToIdle });
        animator.AddAnyState(LinSkillVisual.DebuffReadyTrigger, new AnimState(LinSkillVisual.DebuffReadyClip));
        animator.AddAnyState(LinSkillVisual.DebuffPlayTrigger, new AnimState(LinSkillVisual.DebuffPlayClip) { NextState = backToIdle });
        animator.AddAnyState(LinU4Buff.ReadyTrigger, new AnimState(LinU4Buff.ReadyClip));
        animator.AddAnyState(LinU4Buff.PlayTrigger, new AnimState(LinU4Buff.PlayClip) { NextState = backToIdle });
        animator.AddAnyState("Hit", hit);
        animator.AddAnyState("Cast", cast);
        animator.AddAnyState("PowerUp", cast);
        animator.AddAnyState("Dead", death);
        animator.AddAnyState(LinCombatAnimations.EnterTrigger, enter);
        animator.AddAnyState(LinCombatAnimations.VictoryTrigger, victoryReady);
        animator.AddAnyState("Revive", idle);
        return animator;
    }
}
