using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using lin.Vfx;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.ValueProps;
using STS2RitsuLib.Combat.AttackHits;

namespace lin.Patches;

[HarmonyPatch]
internal static class LinAttackDamagePacingPatch
{
    private static readonly AsyncLocal<IEnumerable<DamageTargetData>?> PacedTargets = new();
    private static readonly AsyncLocal<IEnumerable<DamageTargetData>?> CustomHitTargets = new();
    private static readonly AsyncLocal<HashSet<string>?> NativeHitSfxToSuppress = new();
    private static readonly AsyncLocal<(LinUxAttack Attack, IEnumerable<DamageTargetData> Targets)?> UxNumbers = new();
    private static readonly AsyncLocal<bool> CardUgScope = new();
    private static readonly AsyncLocal<LinUxAttack?> CardUxScope = new();

    internal static IDisposable BeginCardUgScope()
    {
        bool previous = CardUgScope.Value;
        CardUgScope.Value = true;
        return new Scope(() => CardUgScope.Value = previous);
    }

    internal static IDisposable BeginCardUxScope(LinUxAttack ux)
    {
        var previous = CardUxScope.Value;
        CardUxScope.Value = ux;
        return new Scope(() => CardUxScope.Value = previous);
    }

    private sealed class Scope(Action restore) : IDisposable
    {
        private Action? _restore = restore;
        public void Dispose() => Interlocked.Exchange(ref _restore, null)?.Invoke();
    }
    private static readonly MethodInfo Damage = AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.Damage),
        [typeof(PlayerChoiceContext), typeof(IEnumerable<DamageTargetData>), typeof(decimal), typeof(ValueProp),
            typeof(Creature), typeof(CardModel), typeof(CardPlay), typeof(ModifyDamageHookType)]);
    private static readonly MethodInfo TailWait = AccessTools.Method(typeof(Cmd), nameof(Cmd.CustomScaledWait),
        [typeof(float), typeof(float), typeof(bool), typeof(CancellationToken)]);
    private static readonly MethodInfo HitSpark = AccessTools.Method(typeof(NHitSparkVfx), nameof(NHitSparkVfx.Create));
    private static readonly MethodInfo DamageNumber = AccessTools.Method(
        typeof(NDamageNumVfx), nameof(NDamageNumVfx.Create), [typeof(Creature), typeof(DamageResult)]);
    private static readonly MethodInfo AttackHitBody = AccessTools.AsyncMoveNext(
        AccessTools.Method(typeof(AttackHitHook), "DamageAndAfterAttackHit"));
    private static readonly MethodInfo DamageBody = AccessTools.AsyncMoveNext(Damage);

    private static IEnumerable<MethodBase> TargetMethods() => [AttackHitBody, DamageBody];

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
        MethodBase __originalMethod)
    {
        var code = instructions.ToList();
        if (__originalMethod.Equals(AttackHitBody))
        {
            ReplaceCall(code, __originalMethod, Damage, "context", nameof(DamageOnBeat));
        }
        else
        {
            ReplaceCall(code, __originalMethod, TailWait, "targetData", nameof(WaitAfterDamage));
            ReplaceCall(code, __originalMethod, HitSpark, "targetData", nameof(SpawnNativeHitSpark));
            ReplaceCall(code, __originalMethod, DamageNumber, "targetData", nameof(SpawnNativeDamageNumber));
        }
        return code;
    }

    private static void ReplaceCall(List<CodeInstruction> code, MethodBase original, MethodInfo call, string fieldName,
        string replacementName)
    {
        var field = AccessTools.Field(original.DeclaringType, fieldName);
        var sites = Enumerable.Range(0, code.Count).Where(i => code[i].Calls(call)).ToArray();
        if (field == null || sites.Length != 1)
        {
            Entry.Logger.Warn($"Lin attack damage could not patch {original.DeclaringType} at {call.Name}.");
            return;
        }

        int index = sites[0];
        var replacement = AccessTools.Method(typeof(LinAttackDamagePacingPatch), replacementName);
        code[index].opcode = OpCodes.Ldarg_0;
        code[index].operand = null;
        code.Insert(index + 1, new CodeInstruction(OpCodes.Ldfld, field));
        code.Insert(index + 2, new CodeInstruction(OpCodes.Call, replacement));
    }

    private static Task<IEnumerable<DamageResult>> DamageOnBeat(PlayerChoiceContext choiceContext,
        IEnumerable<DamageTargetData> targets, decimal amount, ValueProp props, Creature? dealer,
        CardModel? cardSource, CardPlay? cardPlay, ModifyDamageHookType hookType, AttackHitContext context)
    {
        var cardUx = CardUxScope.Value;
        bool cardUg = CardUgScope.Value;
        var random = LinRandomAttack.Find(context.Attack);
        var aoe = LinU1Attack.FindActive(context.Attack);
        var plain = LinSingleAttack.FindActive(context.Attack);
        var ux = cardUx ?? LinUxAttack.Find(context.Attack);
        bool replacesHitVfx = cardUg || ux != null || random?.ReplacesHitVfx == true || aoe?.ReplacesHitVfx == true ||
            LinSingleAttack.ReplacesHitVfx(context.Attack);

        if (!cardUg && cardUx == null && random == null && aoe == null && !replacesHitVfx)
            return CreatureCmd.Damage(choiceContext, targets, amount, props, dealer, cardSource, cardPlay, hookType);

        return ResolveCustomHit();

        async Task<IEnumerable<DamageResult>> ResolveCustomHit()
        {
            if (random != null)
                await random.PlayHit(context);
            if (cardUx == null && ux != null)
                await ux.WaitForDamage();

            // Custom attack timelines own their hit wait; card-driven UG/UX already awaited their damage beat.
            bool paced = cardUg || ux != null || plain != null ||
                (aoe != null && await aoe.WaitForDamageBeat(context.HitIndex, context.TotalHitCount));
            // Keep the mute scoped to this damage call; nested hooks can start another damage batch.
            var previousPacedTargets = PacedTargets.Value;
            var previousCustomHitTargets = CustomHitTargets.Value;
            var previousMutedSfx = NativeHitSfxToSuppress.Value;
            var previousUxNumbers = UxNumbers.Value;
            try
            {
                PacedTargets.Value = paced ? targets : null;
                CustomHitTargets.Value = replacesHitVfx ? targets : null;
                UxNumbers.Value = ux != null ? (ux, targets) : null;
                NativeHitSfxToSuppress.Value = replacesHitVfx
                    ? targets.Where(data => data.target.IsMonster)
                        .Select(data => data.target.Monster)
                        .Where(monster => monster != null)
                        .SelectMany(monster => new[] { monster!.HurtSfx, monster.TakeDamageSfx })
                        .Where(sfx => !string.IsNullOrEmpty(sfx))
                        .Select(sfx => sfx!)
                        .ToHashSet(StringComparer.Ordinal)
                    : null;
                decimal combinedAmount = plain is { UsesUg: true }
                    ? amount * plain.UgMergedHitCount
                    : amount;
                return await CreatureCmd.Damage(choiceContext, targets, combinedAmount, props, dealer, cardSource, cardPlay, hookType);
            }
            finally
            {
                PacedTargets.Value = previousPacedTargets;
                CustomHitTargets.Value = previousCustomHitTargets;
                NativeHitSfxToSuppress.Value = previousMutedSfx;
                UxNumbers.Value = previousUxNumbers;
            }
        }
    }

    internal static bool ShouldSuppressNativeEnemyHitSfx(string path) =>
        NativeHitSfxToSuppress.Value?.Contains(path) == true;

    private static NHitSparkVfx? SpawnNativeHitSpark(Creature target, bool requireInteractable,
        IEnumerable<DamageTargetData>? targets) =>
        targets != null && ReferenceEquals(CustomHitTargets.Value, targets)
            ? null
            : NHitSparkVfx.Create(target, requireInteractable);

    private static NDamageNumVfx? SpawnNativeDamageNumber(Creature receiver, DamageResult result,
        IEnumerable<DamageTargetData>? targets)
    {
        if (UxNumbers.Value is { } ux && ReferenceEquals(ux.Targets, targets))
        {
            int damage = result.UnblockedDamage;
            if (receiver.Monster is not (Osty or Wuppy))
                damage += result.OverkillDamage;
            if (ux.Attack.Capture(receiver, damage))
                return null;
        }
        return NDamageNumVfx.Create(receiver, result);
    }

    private static Task WaitAfterDamage(float fastSeconds, float normalSeconds, bool ignoreCombatEnd,
        CancellationToken cancellationToken, IEnumerable<DamageTargetData>? targets) =>
        targets != null && ReferenceEquals(PacedTargets.Value, targets)
            ? Task.CompletedTask
            : Cmd.CustomScaledWait(fastSeconds, normalSeconds, ignoreCombatEnd, cancellationToken);
}
