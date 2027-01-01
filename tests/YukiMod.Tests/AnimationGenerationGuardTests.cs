using System.Runtime.CompilerServices;
using Godot;
using YukiMod.YukiModCode.Mechanics.Animation;
using MegaCrit.Sts2.Core.Models.Monsters;
using TestTheSpire;
using Xunit;
using YukiMod.YukiModCode.Cards;
using YukiMod.YukiModCode.Mechanics.Vfx;
using YukiCharacter = YukiMod.YukiModCode.Character.YukiMod;

namespace YukiMod.Tests;

public sealed class AnimationGenerationGuardTests : CombatTestSuite
{
    protected override void ConfigureBattle(CombatTestBattleBuilder battle)
    {
        battle
            .Player<YukiCharacter>()
            .AddEnemy<BigDummy>()
            .WithSeed("yukimod-animation-generation-guards");
    }

    [Fact]
    public async Task Room_exit_discards_deferred_victory_without_blocking_the_next_room()
    {
        await Play(await AddToHand<DefendYuki>());
        var actor = Player.Creature;
        int stale = 0, current = 0;
        YukiVictoryAnimCoordinator.MarkTeleportStart(actor);
        YukiVictoryAnimCoordinator.PlayOrDeferVictory(actor, () => stale++);
        Assert.Equal(0, stale);
        YukiVictoryAnimCoordinator.MarkTeleportEnd(actor);
        typeof(YukiVictoryAnimCoordinator).GetMethod("CancelForRoomExit",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [actor]);
        YukiVictoryAnimCoordinator.PlayOrDeferVictory(actor, () => current++);
        var tree = (SceneTree)Engine.GetMainLoop();
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        Assert.Equal(0, stale);
        Assert.Equal(1, current);
    }

    [Fact]
    public async Task Ready_watchers_are_bound_to_both_request_and_watch_generations()
    {
        var defend = await AddToHand<DefendYuki>();
        await Play(defend);

        ChaosVfxPrewarmReport prewarm =
            new ChaosVfxPrewarmReport(3, 2) + new ChaosVfxPrewarmReport(4, 4);
        Assert.Equal(7, prewarm.Requested);
        Assert.Equal(6, prewarm.Loaded);
        Assert.Equal(1, prewarm.Failed);

        string source = File.ReadAllText(Path.Combine(
            RepositoryRoot(),
            "YukiModCode",
            "Mechanics",
            "Animation",
            "YukiMeleeTeleportAttackPatch.cs"));

        Assert.Contains("StartReadyWatcher(attacker, requestId, watchId)", source);
        Assert.Contains(
            "StartReadyFallbackByTime(attacker, requestId, watchId, len)",
            source);
        Assert.True(
            CountOccurrences(source, "session.LastRequestId != requestId ||") >= 3,
            "Ready event, completion and timed fallback paths must all reject stale requests.");
        Assert.True(
            CountOccurrences(source, "RaiseAboveCombatants(room, attackerNode, session)") >= 3,
            "Every teleport path must raise Yuki above the combatant layer.");
        Assert.True(
            CountOccurrences(source, "RestoreLayer(attackerNode,") >= 3,
            "Every normal, completed, vanilla and chained return path must restore the layer snapshot.");
        Assert.Equal(3, CountOccurrences(source, "FinishMelee(attacker, requestId"));
        Assert.Contains("!session.Chain.TryFinish(requestId)", source);
        Assert.Contains("DisconnectCompletion(session);", source);
        Assert.Contains("session.Teleported || session.HasOriginalLayer || session.ReadyTeleportedByEvent", source);
        Assert.DoesNotContain("pendingOrigin != Vector2.Zero", source);
        Assert.Contains("if (session.RoomId == id) Invalidate();", source);
        Assert.Contains("session.OriginalZIndex = model.ZIndex;", source);
        Assert.Contains("session.OriginalZAsRelative = model.ZAsRelative;", source);
        Assert.Contains("model.ZIndex = session.OriginalZIndex", source);

        int victoryReturn = source.IndexOf("TryReturnToOriginForVictory", StringComparison.Ordinal);
        int invalidateWatchers = source.IndexOf("session.Chain.Cancel();", victoryReturn, StringComparison.Ordinal);
        int restorePosition = source.IndexOf("GetModelRoot(attackerNode).GlobalPosition = origin;", invalidateWatchers, StringComparison.Ordinal);
        int releaseVictory = source.IndexOf("YukiVictoryAnimCoordinator.MarkTeleportEnd(attacker);", restorePosition, StringComparison.Ordinal);
        Assert.True(victoryReturn >= 0);
        Assert.True(invalidateWatchers > victoryReturn);
        Assert.True(restorePosition > invalidateWatchers);
        Assert.True(releaseVictory > restorePosition);

        string victoryCoordinator = File.ReadAllText(Path.Combine(
            RepositoryRoot(),
            "YukiModCode",
            "Mechanics",
            "Animation",
            "YukiVictoryAnimCoordinator.cs"));
        Assert.Contains("s.PendingVictory = playVictory;", victoryCoordinator);
        Assert.Contains("TryReturnToOriginForVictory(creature)", victoryCoordinator);

        string prewarmer = File.ReadAllText(Path.Combine(
            RepositoryRoot(),
            "YukiModCode",
            "Mechanics",
            "Vfx",
            "YukiBattleVfxPrewarmer.cs"));
        Assert.Contains("[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom._Ready))]", prewarmer);
        Assert.Contains("await NextFrame(room);", prewarmer);
        Assert.Contains("ReferenceEquals(NCombatRoom.Instance, room)", prewarmer);
        Assert.Contains("generation == Volatile.Read(ref _generation)", prewarmer);
        Assert.Contains("YukiModSharedSettings.CombatEffectsEnabled", prewarmer);
        Assert.Contains("WarmAlpha = 0.001f", prewarmer);
    }

    private static int CountOccurrences(string value, string pattern)
    {
        int count = 0;
        int offset = 0;
        while ((offset = value.IndexOf(pattern, offset, StringComparison.Ordinal)) >= 0)
        {
            count++;
            offset += pattern.Length;
        }

        return count;
    }

    private static string RepositoryRoot([CallerFilePath] string sourcePath = "")
    {
        string testDirectory = Path.GetDirectoryName(sourcePath)
                               ?? throw new InvalidOperationException(
                                   "CallerFilePath did not provide a source directory.");
        return Path.GetFullPath(Path.Combine(testDirectory, "..", ".."));
    }
}
