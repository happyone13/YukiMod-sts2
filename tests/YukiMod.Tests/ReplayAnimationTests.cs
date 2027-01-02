using YukiMod.YukiModCode.Mechanics.Settings;
using cznlib.Presentation;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using YukiMod.YukiModCode.Mechanics.Animation;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using MegaCrit.Sts2.Core.Models.Monsters;
using TestTheSpire;
using Xunit;
using YukiMod.YukiModCode.Cards;
using YukiMod.YukiModCode.Mechanics.Vfx;
using YukiMod.YukiModCode.Services;
using YukiCharacter = YukiMod.YukiModCode.Character.YukiMod;

namespace YukiMod.Tests;

public sealed class ReplayAnimationTests : CombatTestSuite
{
    protected override void ConfigureBattle(CombatTestBattleBuilder battle) => battle
        .Player<YukiCharacter>().AddEnemy<BigDummy>().WithSeed("yuki-replay-animation");

    [Theory]
    [InlineData(typeof(BaDao), 1)]
    [InlineData(typeof(BiAnHua), 1)]
    [InlineData(typeof(BingFeng), 2)]
    [InlineData(typeof(BingXue), 2)]
    [InlineData(typeof(DaoQiaoDaJi), 1)]
    [InlineData(typeof(DaoShangWu), 1)]
    [InlineData(typeof(ErShiToken), 1)]
    [InlineData(typeof(GaoSuZhanJi), 1)]
    [InlineData(typeof(HeiYunAoYiHeiWu), 1)]
    [InlineData(typeof(HeiYunAoYiMie), 1)]
    [InlineData(typeof(HeiYunAoYiShang), 1)]
    [InlineData(typeof(HeiYunMiFaJiangLin), 1)]
    [InlineData(typeof(HeiYunMiFaYingFu), 2)]
    [InlineData(typeof(Hua), 1)]
    [InlineData(typeof(HuanBianZhan), 2)]
    [InlineData(typeof(JianWu), 2)]
    [InlineData(typeof(JuHe), 1)]
    [InlineData(typeof(KanPo), 1)]
    [InlineData(typeof(KuaiSuZhan), 2)]
    [InlineData(typeof(LingShi), 1)]
    [InlineData(typeof(LunHuiZhan), 3)]
    [InlineData(typeof(MiHuoYiJi), 1)]
    [InlineData(typeof(MingDing), 3)]
    [InlineData(typeof(NaDao), 2)]
    [InlineData(typeof(PoBingZhan), 2)]
    [InlineData(typeof(RongYu), 1)]
    [InlineData(typeof(SanShiToken), 1)]
    [InlineData(typeof(ShadowMoon), 1)]
    [InlineData(typeof(StrikeYuki), 1)]
    [InlineData(typeof(TouXiZhan), 1)]
    [InlineData(typeof(Xue), 1)]
    [InlineData(typeof(YanHan), 2)]
    [InlineData(typeof(YanHuiFan), 1)]
    [InlineData(typeof(YaoGuaiShouLie), 2)]
    [InlineData(typeof(YeHuo), 1)]
    [InlineData(typeof(YiShan), 1)]
    [InlineData(typeof(YiShi), 1)]
    [InlineData(typeof(YiShiToken), 1)]
    [InlineData(typeof(YiXian), 1)]
    [InlineData(typeof(Yue), 2)]
    [InlineData(typeof(YueYing), 1)]
    [InlineData(typeof(ZhanPoMingYun), 3)]
    public async Task Actual_play_resolves_the_expected_swings_and_damage_batches(Type modelType, int hits)
    {
        if (modelType == typeof(JianWu))
            await CardPileCmd.Draw(new ThrowingPlayerChoiceContext(), 2m, Player);
        if (modelType == typeof(YanHuiFan))
            await Play(await AddToHand<StrikeYuki>(), EnemyAt(0));
        // Keep selection-free cases deterministic without faking the card's OnPlay.
        if (modelType == typeof(HuanBianZhan) || modelType == typeof(PoBingZhan) || modelType == typeof(KanPo))
        {
            var pile = modelType == typeof(KanPo) ? PileType.Draw : PileType.Hand;
            foreach (var other in pile.GetPile(Player).Cards.ToArray())
                await CardPileCmd.Add(other, PileType.Discard, CardPilePosition.Top);
        }
        var card = Combat.CreateCard(ModelDb.GetById<CardModel>(ModelDb.GetId(modelType)), Player);
        await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, Player);
        await PlayerCmd.SetEnergy(3m, Player);
        var enemy = EnemyAt(0);
        int hp = enemy.CurrentHp;
        bool previous = YukiModSharedSettings.UltimateCinematicsEnabled;
        YukiModSharedSettings.SetUltimateCinematicsEnabled(false, persist: false);
        try
        {
            using var probe = new ReplayProbe(Player.Creature);
            await Play(card, card.TargetType == TargetType.AnyEnemy ? enemy : null);
            var attacks = probe.AttackTriggers.OfType<AttackCommand>()
                .Where(command => card is YanHuiFan ? command.ModelSource is StrikeYuki : command.ModelSource == card)
                .ToArray();
            Assert.Equal(hits, attacks.Length);
            var commands = attacks.Distinct().ToArray();
            // Inspiration repeats the complete command for these two cards.
            Assert.Equal(card is BingFeng or YanHan ? 2 : 1, commands.Length);
            Assert.All(commands, command => Assert.Same(Player.Creature, command.Attacker));
            var batches = commands.SelectMany(command => command.Results).ToArray();
            Assert.Equal(hits, batches.Length);
            Assert.All(batches, batch => Assert.NotEmpty(batch));
            Assert.True(enemy.CurrentHp < hp, $"{card.Id} did not damage its target");
            Assert.Null(CznAttackContext.CurrentCardAttackFor(Player.Creature));
        }
        finally { YukiModSharedSettings.SetUltimateCinematicsEnabled(previous, persist: false); }
    }

    [Theory]
    [InlineData("Normal")]
    [InlineData("Fast")]
    [InlineData("Instant")]
    public async Task Multihit_damage_and_command_cleanup_survive_speed_changes(string speed)
    {
        var prefs = SaveManager.Instance.PrefsSave;
        var previous = prefs.FastMode;
        try
        {
            prefs.FastMode = Enum.Parse<FastModeType>(speed);
            await Actual_play_resolves_the_expected_swings_and_damage_batches(typeof(YaoGuaiShouLie), 2);
        }
        finally { prefs.FastMode = previous; }
    }

    [Fact]
    public async Task All_direct_attack_models_expose_the_exact_command_at_the_animation_trigger()
    {
        await Play(await AddToHand<DefendYuki>());
        var models = typeof(DefendYuki).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && (typeof(YukiModCard).IsAssignableFrom(t) || typeof(YukiModTokenCard).IsAssignableFrom(t)))
            .Select(t => ModelDb.GetById<CardModel>(ModelDb.GetId(t)))
            .Where(card => card.Type == CardType.Attack).ToArray();
        Assert.Equal(42, models.Length);
        using var probe = new ReplayProbe(Player.Creature);
        var context = new ThrowingPlayerChoiceContext();
        foreach (var model in models)
        {
            var card = Combat.CreateCard(model, Player);
            if (card is YanHuiFan) continue; // The replayed child owns the attack. Covered below.
            var expected = card switch
            {
                BaDao or YueYing => ChaosTeleportAttackProfiles.U2Attack,
                MiHuoYiJi => ChaosTeleportAttackProfiles.U3Attack,
                _ => ChaosTeleportAttackProfiles.Default
            };
            Assert.Equal(expected.Id, ChaosTeleportAttackProfiles.Resolve(card)?.Id);
            // Isolate routing from the card's own costs, choices, hit count and cinematics.
            var attack = DamageCmd.Attack(1m).FromCard(card, null);
            if (card.TargetType == TargetType.AllEnemies)
                attack.TargetingAllOpponents(Combat);
            else
            {
                Assert.Equal(TargetType.AnyEnemy, card.TargetType);
                attack.Targeting(EnemyAt(0));
            }
            await attack.Execute(context);
            Assert.Same(attack, probe.AttackTriggers.LastOrDefault());
            Assert.Null(CznAttackContext.CurrentCardAttackFor(Player.Creature));
        }
        Assert.Equal(41, probe.AttackTriggers.Count);
    }

    [Fact]
    public async Task Replays_keep_all_damage_and_replaying_the_card_again_starts_a_new_animation()
    {
        var card = await AddToHand<StrikeYuki>();
        card.BaseReplayCount = 2;
        decimal hpBefore = EnemyAt(0).CurrentHp;
        decimal damage = card.DynamicVars.Damage.BaseValue;
        using var probe = new ReplayProbe(Player.Creature);

        await Play(card, EnemyAt(0));
        await CardPileCmd.Add(card, PileType.Hand, CardPilePosition.Top);
        await PlayerCmd.SetEnergy(3m, Player);
        await Play(card, EnemyAt(0));

        Assert.Equal(hpBefore - 6m * damage, (decimal)EnemyAt(0).CurrentHp);
        Assert.Equal(new[] { false, true, true, false, true, true }, probe.Plays.Select(p => p.Skip).ToArray());
        Assert.Equal(new[] { true, false, false, true, false, false }, probe.AttackerAnimations.ToArray());
        Assert.Equal(2, probe.AttackTriggers.Count);
        Assert.All(probe.AttackTriggers, command => Assert.Same(card, command?.ModelSource));
        Assert.Equal(8, probe.ReplayHitCallbacks.Count);
        Assert.All(probe.ReplayHitCallbacks, cinematic => Assert.False(cinematic));
        Assert.False(YukiReplayVisuals.ShouldSkip(Player.Creature));
    }

    [Fact]
    public async Task Auto_played_children_have_their_own_animation_inside_a_replayed_parent()
    {
        await Play(await AddToHand<StrikeYuki>(), EnemyAt(0));
        var parent = await AddToHand<YanHuiFan>();
        parent.BaseReplayCount = 1;
        using var probe = new ReplayProbe(Player.Creature);
        await Play(parent);

        Assert.Equal(new[] { false, true }, probe.Plays.Where(p => p.Card == parent).Select(p => p.Skip).ToArray());
        var children = probe.Plays.Where(p => p.Card != parent).ToArray();
        Assert.Equal(2, children.Length);
        Assert.Equal(2, probe.AttackTriggers.Count);
        Assert.All(probe.AttackTriggers, command => Assert.IsType<StrikeYuki>(command?.ModelSource));
        Assert.All(children, child => Assert.False(child.Skip));
        Assert.False(YukiReplayVisuals.ShouldSkip(Player.Creature));
    }

    private sealed class ReplayProbe : IDisposable
    {
        private static ReplayProbe? _active;
        private readonly Creature _owner;
        private readonly Harmony _harmony = new("YukiMod.Tests.ReplayVisualProbe");
        public List<(CardModel Card, bool Skip)> Plays { get; } = [];
        public List<AttackCommand?> AttackTriggers { get; } = [];
        public List<bool> AttackerAnimations { get; } = [];
        public List<bool> ReplayHitCallbacks { get; } = [];

        public ReplayProbe(Creature owner)
        {
            _owner = owner;
            _active = this;
            _harmony.Patch(AccessTools.Method(typeof(Hook), nameof(Hook.BeforeCardPlayed), [typeof(CombatState), typeof(CardPlay)]),
                postfix: new HarmonyMethod(typeof(ReplayProbe), nameof(AfterBeforeCardPlayed)));
            _harmony.Patch(AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.TriggerAnim),
                [typeof(Creature), typeof(string), typeof(float)]),
                prefix: new HarmonyMethod(typeof(ReplayProbe), nameof(CountTrigger)) { priority = Priority.First });
            _harmony.Patch(AccessTools.Method(typeof(AttackCommand), nameof(AttackCommand.Execute)),
                prefix: new HarmonyMethod(typeof(ReplayProbe), nameof(BeforeAttack)) { priority = Priority.Last });
        }

        private static void AfterBeforeCardPlayed(CardPlay cardPlay, ref Task __result)
        {
            if (_active is { } probe && cardPlay.Card.Owner?.Creature == probe._owner)
                __result = probe.ObserveAsync(__result, cardPlay);
        }

        private async Task ObserveAsync(Task original, CardPlay play)
        {
            await original;
            await Task.Yield();
            bool skip = YukiReplayVisuals.ShouldSkip(_owner);
            Plays.Add((play.Card, skip));
            if (!skip)
                return;
            Task Hit(bool cinematic)
            {
                ReplayHitCallbacks.Add(cinematic);
                return Task.CompletedTask;
            }
            await YukiUgPresentation.PlayAsync(_owner, [], Hit);
            await YukiUxPresentation.PlayAsync(_owner, [], Hit);
        }

        private static void CountTrigger(Creature creature, string triggerName)
        {
            if (_active is { } probe && creature == probe._owner && triggerName == "Attack")
                probe.AttackTriggers.Add(CznAttackContext.CurrentCardAttackFor(creature));
        }

        private static void BeforeAttack(AttackCommand __instance)
        {
            if (_active is { } probe && __instance.CardPlay?.Card.Owner?.Creature == probe._owner)
                probe.AttackerAnimations.Add((bool)AccessTools.Field(typeof(AttackCommand), "_shouldPlayAnimation").GetValue(__instance)!);
        }

        public void Dispose()
        {
            _harmony.UnpatchAll(_harmony.Id);
            _active = null;
        }
    }
}
