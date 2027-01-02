using cznlib.Presentation;
using HarmonyLib;
using YukiMod.YukiModCode.Mechanics.Animation;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Monsters;
using TestTheSpire;
using Xunit;
using YukiMod.YukiModCode.Cards;
using YukiCharacter = YukiMod.YukiModCode.Character.YukiMod;

namespace YukiMod.Tests;

public sealed class AttackRoutingTests : CombatTestSuite
{
    protected override void ConfigureBattle(CombatTestBattleBuilder battle) => battle
        .Player<YukiCharacter>().AddEnemy<BigDummy>().AddEnemy<BigDummy>().WithSeed("yuki-attack-routing");

    [Fact]
    public async Task Nested_and_consecutive_attacks_use_their_own_target_and_restore_the_caller()
    {
        await Play(await AddToHand<DefendYuki>());
        var trigger = AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.TriggerAnim),
            [typeof(Creature), typeof(string), typeof(float)]);
        Assert.Single(Harmony.GetPatchInfo(trigger).Prefixes,
            patch => patch.PatchMethod.DeclaringType?.DeclaringType == typeof(YukiMeleeTeleportAttackPatch));
        var strike = await AddToHand<StrikeYuki>();
        var baDao = await AddToHand<BaDao>();
        var context = new ThrowingPlayerChoiceContext();
        var seen = new List<AttackCommand?>();
        AttackCommand? Current() => CznAttackContext.CurrentCardAttackFor(Player.Creature);
        var inner = DamageCmd.Attack(2m).FromCard(baDao, null).Targeting(EnemyAt(1))
            .AfterAttackerAnim(async () =>
            {
                await Task.Yield();
                Assert.Null(CznAttackContext.CurrentCardAttackFor(EnemyAt(0)));
                seen.Add(Current());
            });
        var outer = DamageCmd.Attack(3m).FromCard(strike, null).Targeting(EnemyAt(0))
            .AfterAttackerAnim(async () =>
            {
                seen.Add(Current());
                await inner.Execute(context);
                seen.Add(Current());
            });
        var next = DamageCmd.Attack(4m).FromCard(baDao, null).Targeting(EnemyAt(1))
            .AfterAttackerAnim(() =>
            {
                seen.Add(Current());
                return Task.CompletedTask;
            });
        int first = EnemyAt(0).CurrentHp, second = EnemyAt(1).CurrentHp;
        await outer.Execute(context);
        seen.Add(Current());
        await next.Execute(context);
        seen.Add(Current());
        Assert.Equal(first - 3, EnemyAt(0).CurrentHp);
        Assert.Equal(second - 6, EnemyAt(1).CurrentHp);
        Assert.Equal(new[] { "outer", "inner", "outer", "none", "next", "none" },
            seen.Select(command => command == outer ? "outer" : command == inner ? "inner" :
                command == next ? "next" : command == null ? "none" : "unexpected").ToArray());
    }
}
