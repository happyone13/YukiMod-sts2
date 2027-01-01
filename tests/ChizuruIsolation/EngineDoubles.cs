// Test doubles at the engine boundary. Link the real coordinator, Harmony entry points,
// four sequence managers, and the same cznlib.dll as the packaged character.
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using chizuruCharacter.chizuruCharacterCode.Patches;
using chizuruCharacter.chizuruCharacterCode.Character;

namespace Godot
{
    public static class GodotObject { public static bool IsInstanceValid(object obj) => true; }
    public static class GD
    {
        public static void Print(string message) { }
        public static void PrintErr(string message) => Errors.Add(message);
        public static readonly List<string> Errors = [];
    }
}
namespace HarmonyLib { class HarmonyPatch : Attribute { public HarmonyPatch(Type type, string name) { } } }
namespace MegaCrit.Sts2.Core.Context { static class LocalContext { public static bool IsMe(Creature c) => c.Player?.NetId == 1; } }
namespace MegaCrit.Sts2.Core.Settings { public enum FastModeType { Normal, Instant } }
namespace MegaCrit.Sts2.Core.Saves
{
    public class SaveManager
    {
        public static SaveManager Instance { get; } = new();
        public SaveManager PrefsSave => this;
        public Settings.FastModeType FastMode => Settings.FastModeType.Normal;
    }
}
namespace MegaCrit.Sts2.Core.Runs
{
    public class RunManager
    {
        public static RunManager? Instance => null;
        public RunManager? ActionQueueSet => null;
        public Entities.Players.Player? NetService => null;
        public bool IsEmpty => true;
        public object? GetReadyAction() => null;
    }
}
namespace MegaCrit.Sts2.Core.Commands { static class CreatureCmd { public static void TriggerAnim() { } } }
namespace MegaCrit.Sts2.Core.Commands.Builders
{
    public class AttackCommand
    {
        public Creature? Attacker, SingleTarget;
        public Models.CardModel? ModelSource;
        public decimal _hitCount;
        public bool IsSingleTargeted => SingleTarget != null;
        public void FromCard() { }
        public void Execute() { }
    }
}
namespace MegaCrit.Sts2.Core.Models { public class CardModel { public TargetType TargetType { get; init; } } }
namespace MegaCrit.Sts2.Core.Entities.Cards { public enum TargetType { Self, AnyPlayer, AnyAlly, Osty, Enemy, AllEnemies } }
namespace MegaCrit.Sts2.Core.Entities.Players { public record Player(ulong NetId); }
namespace MegaCrit.Sts2.Core.Entities.Creatures
{
    public class Creature
    {
        public Players.Player? Player { get; init; }
        public bool IsPlayer => Player != null;
        public bool IsDead { get; set; }
        public bool IsAlive => !IsDead;
    }
}
namespace MegaCrit.Sts2.Core.Nodes.Combat
{
    public class NCreature(ulong id = 1)
    {
        public Creature Entity { get; } = new() { Player = new Entities.Players.Player(id) };
        public ChizuruCreatureVisuals Visuals { get; } = new();
        public event Action? TreeExiting;
        public bool InTree = true;
        public void Exit() { TreeExiting?.Invoke(); InTree = false; }
        public bool IsInsideTree() => InTree;
        public bool IsQueuedForDeletion() => false;
        public void SetAnimationTrigger() { }
    }
}
namespace MegaCrit.Sts2.Core.Nodes.Rooms
{
    public class NCombatRoom
    {
        public static NCombatRoom Instance { get; } = new();
        public List<NCreature> CreatureNodes { get; } = [];
        public NCreature? GetCreatureNode(Creature c) => CreatureNodes.Find(n => n.Entity == c);
    }
}
namespace YukiMod.YukiModCode.Services { static class YukiReplayVisuals { public static bool ShouldSkip(Creature c) => false; } }
namespace chizuruCharacter.chizuruCharacterCode.Character
{
    public class ChizuruCreatureVisuals { public bool HasSpineAnimation => true; }
    public static class ChizuruSkin { public static bool IsActiveFor(Creature c) => true; }
}
namespace chizuruCharacter.chizuruCharacterCode.Timeline
{
    public static class UxTimeline
    {
        public static void ResetOwner() { }
        public static bool IsPlaying(NCreature n) => false;
    }
}
namespace chizuruCharacter.chizuruCharacterCode.Services
{
    public static class ChizuruCameraShake { public static void StopAllShakes() { } }
    public static class ChizuruAudioService { public static void TryPlayAttackVoice() { } public static void TryPlayHitVoice() { } }
    public static class ChizuruAttackAnimator
    {
        // Hold rendering until the test explicitly releases its frame. No real-time animation delays.
        public static TaskCompletionSource Frame = new();
        public static bool Immediate;
        public static void ClearOriginalPositionCache() { }
        public static Task PlayMultiHitSequenceAsync(NCreature n, Creature? c, ChizuruAttackSequenceManager.IAttackSequenceState s) => Frame.Task;
        public static Task PlayAllEnemiesSequenceAsync(NCreature n, ChizuruAllEnemiesSequenceManager.IAllEnemiesSequenceState s) =>
            Immediate ? Task.CompletedTask : Frame.Task;
    }
    public static class ChizuruSkillAnimator
    {
        public static readonly TaskCompletionSource<NCreature> Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public static Task FinishAsync(NCreature n, bool buff, Func<bool> current)
        {
            if (current()) Finished.TrySetResult(n);
            return Task.CompletedTask;
        }
        public static Task PlayDefenseSequenceAsync(NCreature n, ChizuruDefenseSequenceManager.IDefenseSequenceState s) => ChizuruAttackAnimator.Frame.Task;
        public static Task PlaySelfBuffSequenceAsync(NCreature n, Creature? c, ChizuruSkillSequenceManager.ISkillSequenceState s, bool skip) => ChizuruAttackAnimator.Frame.Task;
        public static Task PlayOffensiveSkillSequenceAsync(NCreature n, Creature? c, ChizuruSkillSequenceManager.ISkillSequenceState s, bool skip) => ChizuruAttackAnimator.Frame.Task;
    }
}
