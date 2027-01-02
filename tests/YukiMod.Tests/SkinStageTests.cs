using cznlib.Presentation;
using cznlib.Runtime;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using STS2RitsuLib.Scaffolding.Godot;
using TestTheSpire;
using Xunit;
using YukiMod.YukiModCode.Cards;
using YukiMod.YukiModCode.Mechanics.Skins;
using YukiMod.YukiModCode.Mechanics.Settings;
using YukiMod.YukiModCode.Mechanics.Animation;
using YukiCharacter = YukiMod.YukiModCode.Character.YukiMod;

namespace YukiMod.Tests;

// TestMode omits the combat scene. Supply its containers, but use the shipped NCreature
// scenes, registered skin delegates, Spine models and live combat entities throughout.
public sealed class SkinStageTests : CombatTestSuite
{
    private static NCombatRoom? _room;
    protected override void ConfigureBattle(CombatTestBattleBuilder battle) => battle
        .Player<YukiCharacter>().AddEnemy<BigDummy>().WithSeed("skin-stage");

    private static bool RoomInstance(ref NCombatRoom? __result)
    {
        __result = _room;
        return _room == null;
    }

    private static bool SkipFixture(NCombatRoom __instance) => __instance != _room;

    // Cmd.CustomScaledWait returns synchronously in NonInteractiveMode. Drive the authored
    // delays from the scene clock so the production return waiter can observe a successor.
    private static bool WaitOnSceneClock(float fastSeconds, float standardSeconds,
        CancellationToken cancellationToken, ref Task __result)
    {
        var speed = SaveManager.Instance.PrefsSave.FastMode;
        if (speed == FastModeType.Instant || _room == null) return true;
        var seconds = speed == FastModeType.Fast ? fastSeconds : standardSeconds;
        __result = Delay(seconds).WaitAsync(cancellationToken);
        return false;

        static async Task Delay(float seconds)
        {
            var tree = (SceneTree)Engine.GetMainLoop();
            await tree.ToSignal(tree.CreateTimer(seconds, processAlways: false), SceneTreeTimer.SignalName.Timeout);
        }
    }

    [Theory]
    [InlineData("Normal")]
    [InlineData("Fast")]
    [InlineData("Instant")]
    [InlineData("DirectU3")]
    public Task Default_attacks_play_once_and_restore_after_U2_and_U3(string mode) =>
        RunStage("default", "combo", mode);

    [Theory]
    [InlineData("chizuru", "ux", "busy")]
    [InlineData("lin", "ux", "busy")]
    [InlineData("lin", "ug", "busy")]
    [InlineData("lin", "ug", "borrowed")]
    [InlineData("chizuru", "ux", "instant")]
    [InlineData("chizuru", "ug", "instant")]
    [InlineData("lin", "ux", "instant")]
    [InlineData("lin", "ug", "instant")]
    [InlineData("chizuru", "ux", "leave")]
    [InlineData("chizuru", "ug", "leave")]
    [InlineData("lin", "ux", "leave")]
    [InlineData("lin", "ug", "leave")]
    [InlineData("chizuru", "ux", "play")]
    [InlineData("chizuru", "ug", "play")]
    [InlineData("lin", "ux", "play")]
    [InlineData("lin", "ug", "play")]
    public Task Skin_cinematic_releases_the_camera_and_models(string skinId, string kind, string mode) =>
        RunStage(skinId, kind, mode);

    private async Task RunStage(string skinId, string kind, string mode)
    {
        await Play(await AddToHand<DefendYuki>());
        var skin = kind == "combo" ? null : Assert.Single(YukiSkinRegistry.Skins, s => s.Id == skinId);
        var tree = (SceneTree)Engine.GetMainLoop();
        var prefs = SaveManager.Instance.PrefsSave;
        var speed = prefs.FastMode;
        bool effects = YukiModSharedSettings.CombatEffectsEnabled;
        float volume = YukiModSharedSettings.VoiceVolume;
        var harmony = new Harmony("YukiMod.Tests.SkinStage");
        int beforeRoom = tree.GetNodeCount();
        bool measure = mode == "play" && DisplayServer.GetName() != "headless" &&
            string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("CZN_TEST_SHOTS"));
        var room = _room = new NCombatRoom { Size = tree.Root.GetVisibleRect().Size };
        try
        {
            foreach (var method in new[] { "_EnterTree", "_Ready", "_ExitTree" })
                harmony.Patch(AccessTools.Method(typeof(NCombatRoom), method),
                    prefix: new HarmonyMethod(typeof(SkinStageTests), nameof(SkipFixture)));
            var scene = new Control { Name = "SceneContainer" };
            var back = new Control { Name = "BackCombatVfxContainer" };
            var layer = new Control { Name = "CombatVfxContainer" };
            var ui = new Control { Name = "CombatUi", Visible = false };
            room.AddChild(back);
            room.AddChild(scene);
            room.AddChild(layer);
            room.AddChild(ui);
            AccessTools.Property(typeof(NCombatRoom), "Ui").SetValue(room, new NCombatUi());
            AccessTools.Property(typeof(NCombatRoom), "BackCombatVfxContainer").SetValue(room, back);
            AccessTools.Property(typeof(NCombatRoom), "SceneContainer").SetValue(room, scene);
            AccessTools.Property(typeof(NCombatRoom), "CombatVfxContainer").SetValue(room, layer);
            tree.Root.AddChild(room);
            prefs.FastMode = mode == "instant" ? FastModeType.Instant : FastModeType.Normal;
            YukiModSharedSettings.SetCombatEffectsEnabled(true, persist: false);
            YukiModSharedSettings.SetVoiceVolume(0, persist: false);
            var actor = CreateCreature(Player.Creature, skin?.VisualsPath ?? ((YukiCharacter)Player.Character).CustomVisualsPath!, 310);
            var enemy = CreateCreature(EnemyAt(0), ((YukiCharacter)Player.Character).CustomVisualsPath!, 965);
            harmony.Patch(AccessTools.PropertyGetter(typeof(NCombatRoom), "Instance"),
                prefix: new HarmonyMethod(typeof(SkinStageTests), nameof(RoomInstance)));
            Assert.Same(room, NCombatRoom.Instance);
            Assert.Same(actor, room.GetCreatureNode(Player.Creature));
            Assert.True(actor.HasSpineAnimation);
            if (kind == "combo")
            {
                prefs.FastMode = mode == "DirectU3" ? FastModeType.Fast : Enum.Parse<FastModeType>(mode);
                harmony.Patch(AccessTools.Method(typeof(Cmd), nameof(Cmd.CustomScaledWait)),
                    prefix: new HarmonyMethod(typeof(SkinStageTests), nameof(WaitOnSceneClock)));
                await RunCombo(actor, tree, mode);
                return;
            }
            var play = kind == "ux" ? skin!.PlayUxAsync : skin!.PlayUgAsync;
            Assert.NotNull(play);
            var actorParent = actor.Visuals.GetParent();
            var actorIndex = actor.Visuals.GetIndex();
            var scenePose = scene.GetTransform();
            var pose = enemy.Visuals.Transform;
            var parent = enemy.Visuals.GetParent();
            int index = enemy.Visuals.GetIndex();
            var canvas = room.GetViewport().CanvasTransform;
            var hits = new List<bool>();
            using var blocker = mode == "busy" ? CznCinematicSession.TryReserveStage(room) : null;
            if (mode == "busy") Assert.NotNull(blocker);
            using var occupied = mode == "borrowed" ? CznCinematicVisual.TryBorrow(enemy.Visuals, scene) : null;
            if (mode == "borrowed") Assert.NotNull(occupied);
            using var sample = measure
                ? new StageSample(tree, skinId, kind) : null;
            var playback = play(Player.Creature, [EnemyAt(0)], cinematic =>
            {
                hits.Add(cinematic);
                return Task.CompletedTask;
            });
            if (mode == "leave")
            {
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                Assert.False(playback.IsCompleted);
                _room = null;
            }
            if (mode == "play" && DisplayServer.GetName() != "headless" &&
                System.Environment.GetEnvironmentVariable("CZN_TEST_SHOTS") is { Length: > 0 } folder)
            {
                for (int i = 0; i < 12 && !playback.IsCompleted; i++)
                {
                    await Task.Delay(620);
                    await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var frame = tree.Root.GetTexture().GetImage();
                    Assert.Equal(Error.Ok, frame.SavePng(Path.Combine(folder, $"{skinId}-{kind}-{i:D2}.png")));
                }
            }
            await playback.WaitAsync(TimeSpan.FromSeconds(25));
            _room = room;
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (mode == "leave") Assert.Empty(hits);
            else Assert.Equal(new[] { mode == "play" }, hits);
            if (blocker != null)
            {
                Assert.Null(CznCinematicSession.TryReserveStage(room));
                blocker.Dispose();
            }
            if (occupied != null)
            {
                Assert.True(occupied.IsOnStage);
                occupied.Dispose();
            }
            Assert.Same(actorParent, actor.Visuals.GetParent());
            Assert.Equal(actorIndex, actor.Visuals.GetIndex());
            Assert.True(scene.GetTransform().IsEqualApprox(scenePose));
            Assert.Same(parent, enemy.Visuals.GetParent());
            Assert.Equal(index, enemy.Visuals.GetIndex());
            Assert.True(enemy.Visuals.Transform.IsEqualApprox(pose));
            Assert.True(room.GetViewport().CanvasTransform.IsEqualApprox(canvas));
            Assert.False(ui.Visible);
            using var camera = CznCinematicSession.TryReserveStage(room);
            Assert.NotNull(camera);
            Assert.DoesNotContain(room.GetChildren(), node => node is CanvasLayer && node.Name != "VfxContainer");

            NCreature CreateCreature(Creature entity, string path, float x)
            {
                var node = GD.Load<PackedScene>("res://scenes/combat/creature.tscn").Instantiate<NCreature>();
                var visuals = RitsuGodotNodeFactories.CreateFromScenePath<NCreatureVisuals>(path);
                AccessTools.Property(typeof(NCreature), "Entity").SetValue(node, entity);
                AccessTools.Property(typeof(NCreature), "Visuals").SetValue(node, visuals);
                scene.AddChild(node);
                node.Position = new Vector2(x, 650);
                ((List<NCreature>)AccessTools.Field(typeof(NCombatRoom), "_creatureNodes").GetValue(room)!).Add(node);
                return node;
            }
        }
        finally
        {
            prefs.FastMode = speed;
            YukiModSharedSettings.SetVoiceVolume(volume, persist: false);
            YukiModSharedSettings.SetCombatEffectsEnabled(effects, persist: false);
            _room = room;
            // State displays entered before the synthetic room became Instance. Exit symmetrically.
            harmony.Unpatch(AccessTools.PropertyGetter(typeof(NCombatRoom), "Instance"), HarmonyPatchType.Prefix, harmony.Id);
            room.Ui?.Free();
            room.Free();
            _room = null;
            harmony.UnpatchAll(harmony.Id);
        }
        if (measure)
        {
            for (int i = 0; i < 3; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            double vram = Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576.0;
            GD.Print(FormattableString.Invariant($"[SkinStage] {skinId}/{kind} room_removed nodes={beforeRoom}->{tree.GetNodeCount()} vram_mb={vram:F1}"));
        }
    }

    private async Task RunCombo(NCreature actor, SceneTree tree, string mode)
    {
        var strike = await AddToHand<StrikeYuki>();
        strike.BaseReplayCount = 1;
        var draw = await AddToHand<BaDao>();
        var jump = await AddToHand<MiHuoYiJi>();
        await PlayerCmd.SetEnergy(4m, Player);
        var model = (Node2D)AccessTools.Method(typeof(YukiMeleeTeleportAttackPatch), "GetModelRoot")
            .Invoke(null, [actor])!;
        var home = model.GlobalPosition;
        float maxX = home.X;
        var clips = new List<string>();
        void Sample()
        {
            var clip = actor.SpineAnimation.GetCurrentAnimationName();
            if (clip != null && clips.LastOrDefault() != clip) clips.Add(clip);
            maxX = Math.Max(maxX, model.GlobalPosition.X);
        }
        tree.ProcessFrame += Sample;
        try
        {
            var target = EnemyAt(0);
            YukiModCard[] cards = mode == "DirectU3" ? [strike, jump] : [strike, draw, jump];
            foreach (var card in cards)
            {
                int before = target.CurrentHp;
                await Play(card, target);
                Assert.True(target.CurrentHp < before);
            }
            var deadline = Time.GetTicksMsec() + 3000;
            do
            {
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            } while (!model.GlobalPosition.IsEqualApprox(home) && Time.GetTicksMsec() < deadline);
            GD.Print($"[ComboStage] {mode} home={home} maxX={maxX} end={model.GlobalPosition} clips={string.Join(',', clips)}");
            Assert.True(model.GlobalPosition.IsEqualApprox(home));
            if (mode == "Instant")
            {
                Assert.Equal(home.X, maxX);
                Assert.DoesNotContain(clips, clip => clip.Contains("attack", StringComparison.Ordinal));
                return;
            }
            Assert.True(maxX > home.X + 100);
            Assert.Single(clips, clip => clip.StartsWith("attack_play", StringComparison.Ordinal));
            if (mode != "DirectU3") Assert.Single(clips, clip => clip == "u2_attack_play");
            Assert.Single(clips, clip => clip == "u3_attack_ready");
            Assert.Single(clips, clip => clip == "u3_attack_play");
        }
        finally { tree.ProcessFrame -= Sample; }
    }

    // Local frame data for the rendered fixture only. PNG readback invalidates frame timings.
    private sealed class StageSample : IDisposable
    {
        private readonly CznBenchmarkRecorder _frames = new() { Enabled = true };
        private readonly SceneTree _tree;
        private readonly string _name;
        private readonly int _nodes;
        private readonly double _vram;
        private ulong _last;

        public StageSample(SceneTree tree, string skin, string kind)
        {
            _name = $"{skin}/{kind}";
            _tree = tree;
            _nodes = tree.GetNodeCount();
            _vram = VramMb();
            _last = Time.GetTicksUsec();
            _tree.ProcessFrame += Measure;
        }

        private static double VramMb() => Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576.0;

        private void Measure()
        {
            ulong now = Time.GetTicksUsec();
            double elapsed = (now - _last) / 1000.0;
            _last = now;
            _frames.RecordComboFrame(elapsed);
            _frames.RecordFirstCinematicFrame(elapsed);
        }

        public void Dispose()
        {
            _tree.ProcessFrame -= Measure;
            var s = _frames.Snapshot();
            GD.Print(FormattableString.Invariant($"[SkinStage] {_name} frames={s.ComboFrames} p99_ms={s.ComboP99Ms:F2} max_ms={s.FirstCinematicMaxMs:F2} nodes={_nodes}->{_tree.GetNodeCount()} vram_mb={_vram:F1}->{VramMb():F1}"));
        }
    }
}
