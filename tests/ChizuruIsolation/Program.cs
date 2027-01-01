using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using chizuruCharacter.chizuruCharacterCode.Patches;
using chizuruCharacter.chizuruCharacterCode.Services;
using C = chizuruCharacter.chizuruCharacterCode.Services.ChizuruAnimationCoordinator;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var timeout = TimeSpan.FromSeconds(2);
var a = new NCreature(1);
var b = new NCreature(2);
NCombatRoom.Instance.CreatureNodes.AddRange([a, b]);
var first = await C.BeginAsync(a, C.AnimationType.Attack) ?? throw new Exception();
var pending = C.BeginAsync(a, C.AnimationType.Skill);
var other = await C.BeginAsync(b, C.AnimationType.Skill).WaitAsync(timeout) ?? throw new Exception();
Check(!pending.IsCompleted && first.IsCurrent && other.IsCurrent, "same actor waits, other actor runs");
first.End(C.FinishingType.Attack);
var next = await pending.WaitAsync(timeout) ?? throw new Exception();
first.End();
Check(next.IsCurrent && next.SkipReadyPhase && !other.SkipReadyPhase, "independent transition and duplicate end");
var waiting = C.BeginAsync(a, C.AnimationType.Attack);
a.Exit();
Check(await waiting.WaitAsync(timeout) == null && !next.IsCurrent && other.IsCurrent, "exit releases one actor");
Check(await C.BeginAsync(a, C.AnimationType.Attack) == null, "detached actor rejected");
a.InTree = true;
var reused = await C.BeginAsync(a, C.AnimationType.Skill) ?? throw new Exception();
next.End();
Check(reused.IsCurrent && !reused.SkipReadyPhase, "re-entry invalidates previous owner");
var queued = Task.WhenAll(C.BeginAsync(a, C.AnimationType.Attack), C.BeginAsync(b, C.AnimationType.Attack));
C.OnCombatEnd();
Check((await queued.WaitAsync(timeout)).All(h => h == null) && !C.Active.Any(), "combat end releases both queues");
Console.WriteLine("PASS action ownership, handoff, exit, re-entry and combat end");

var leftReturn = await C.BeginAsync(a, C.AnimationType.Attack) ?? throw new Exception();
var rightReturn = await C.BeginAsync(b, C.AnimationType.Attack) ?? throw new Exception();
leftReturn.End(C.FinishingType.Attack);
rightReturn.End(C.FinishingType.Attack);
var takeover = await C.BeginAsync(a, C.AnimationType.Skill) ?? throw new Exception();
Check(await ChizuruSkillAnimator.Finished.Task.WaitAsync(timeout) == b && takeover.IsCurrent,
    "new skill cancels only its own pending return");
takeover.End();
C.OnCombatEnd();
Console.WriteLine("PASS independent pending returns");

var red = new Creature();
var blue = new Creature();
static Task Trigger(NCreature node)
{
    Task hit = Task.CompletedTask;
    Check(!ChizuruTriggerAnimPatch.Prefix(node.Entity, "Attack", 0, ref hit), "attack patch handled");
    return hit;
}
static void Record(NCreature node, Creature? target, int hits) => AttackCommandExecutePatch.Prefix(new AttackCommand
{
    Attacker = node.Entity, SingleTarget = target, _hitCount = hits,
    ModelSource = new() { TargetType = target == null ? TargetType.AllEnemies : TargetType.Enemy }
});
Record(a, red, 3);
Record(b, blue, 5);
var aHit = Trigger(a);
var bHit = Trigger(b);
var left = C.Find(a)!;
var right = C.Find(b)!;
Check(left.Attack is { ExpectedHitCount: 3, CurrentTarget: var x } && x == red &&
      right.Attack is { ExpectedHitCount: 5, CurrentTarget: var y } && y == blue, "interleaved attack commands");
left.Data.CustomDepth++;
Check(Trigger(a).IsCompleted && left.Attack!.TotalHitsSoFar == 1, "custom damage suppresses its own duplicate trigger");
var bAgain = Trigger(b);
left.Data.CustomDepth--;
var again = Trigger(a);
Check(left.Attack!.TotalHitsSoFar == 2 && right.Attack!.TotalHitsSoFar == 2, "only same actor appends a hit");
left.Attack.CompleteHit(0);
await aHit.WaitAsync(timeout);
Check(!again.IsCompleted && !bHit.IsCompleted, "hit waiters are independent");
Record(a, null, 4);
Record(b, null, 2);
var leftTasks = new[] { again, Trigger(a), ChizuruSkillSequenceManager.TriggerSkillAndWaitAsync(a, red, TargetType.Enemy),
    ChizuruDefenseSequenceManager.TriggerDefenseAndWaitAsync(a) };
var rightTasks = new[] { bHit, bAgain, Trigger(b), ChizuruSkillSequenceManager.TriggerSkillAndWaitAsync(b, blue, TargetType.Enemy),
    ChizuruDefenseSequenceManager.TriggerDefenseAndWaitAsync(b) };
Check(left.Data.AreaHits == 4 && right.Data.AreaHits == 2 && left.Area != right.Area && left.Skill != right.Skill &&
      left.Defense != right.Defense, "four sequence slots per actor");
left.CancelSequences();
await Task.WhenAll(leftTasks).WaitAsync(timeout);
Check(rightTasks.All(task => !task.IsCompleted) && right.Data.All, "cinematic only cancels its caster");
a.Exit();
b.Exit();
await Task.WhenAll(rightTasks).WaitAsync(timeout);
Check(!C.Active.Any(), "no nodes retained after exit");
a.InTree = true;
var replacement = ChizuruAllEnemiesSequenceManager.TriggerAttackAndWaitAsync(a);
var replacementArea = C.Find(a)!.Area!;
C.Find(a)!.CancelSequences();
await replacement.WaitAsync(timeout);
ChizuruAttackAnimator.Frame.SetResult();
Check(replacementArea.IsCancelled && !ChizuruAllEnemiesSequenceManager.IsInSequence, "late render completion");
ChizuruAttackAnimator.Immediate = true;
await ChizuruAllEnemiesSequenceManager.TriggerAttackAndWaitAsync(a).WaitAsync(timeout);
Check(!ChizuruAllEnemiesSequenceManager.IsInSequence, "synchronous animation completion leaves no stale slot");
C.OnCombatEnd();
Check(Godot.GD.Errors.Count == 0, string.Join("\n", Godot.GD.Errors));
Console.WriteLine("PASS command routing, targets, four sequence types, cancellation and synchronous completion");
