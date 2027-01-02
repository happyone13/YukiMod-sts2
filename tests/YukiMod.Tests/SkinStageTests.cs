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
    // The test runner discovers suites before starting a run. For an isolated skin-order
    // run select Lin here, via the same registry entry point as the character picker.
    private static bool CheckLin => System.Environment.GetEnvironmentVariable("CZN_TEST_LIN") == "1";
    protected override void ConfigureBattle(CombatTestBattleBuilder battle)
    {
        if (CheckLin) YukiSkinRegistry.SetSelectedSkin("lin", persist: false);
        battle.Player<YukiCharacter>().AddEnemy<BigDummy>().WithSeed("skin-stage");
    }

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
    public Task Equipped_skin_attacks_and_recovery(string mode) =>
        RunStage(CheckLin ? "lin" : "default", "combo", mode);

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
            var selected = ((YukiCharacter)Player.Character).CustomVisualsPath!;
            if (kind == "combo" && CheckLin)
            {
                GD.Print($"[LinOrder] active={YukiSkinRegistry.ActiveSkin.Id} path={selected}");
                Assert.Equal("lin", YukiSkinRegistry.ActiveSkin.Id);
                Assert.Equal("res://YukiMod/skins/lin/scenes/characters/lin_character.tscn", selected);
            }
            var actor = CreateCreature(Player.Creature, skin?.VisualsPath ?? selected, 310);
            var enemy = CreateCreature(EnemyAt(0), selected, 965);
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
                if (CheckLin) await RunLinCombo(actor, tree, mode);
                else await RunCombo(actor, tree, mode);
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
            if (measure && System.Environment.GetEnvironmentVariable("CZN_TRACE_SPAWNS") == "1")
            {
                var assembly = typeof(StrikeYuki).Assembly;
                var spawn = skinId == "lin"
                    ? AccessTools.Method(assembly.GetType("lin.Vfx.LinSingleAttack"), "Spawn")
                    : AccessTools.Method(assembly.GetType("chizuruCharacter.chizuruCharacterCode.Services.ChizuruSkillAnimator"),
                        "SpawnVfx", [typeof(Node), typeof(string), typeof(PackedScene).MakeByRefType(), typeof(Vector2), typeof(Vector2)]);
                harmony.Patch(spawn, prefix: new HarmonyMethod(typeof(SkinStageTests), nameof(BeforeSpawn)),
                    postfix: new HarmonyMethod(typeof(SkinStageTests), nameof(AfterSpawn)));
            }
            using var sample = measure
                ? new StageSample(tree, skinId, kind) : null;
            var playback = play(Player.Creature, [EnemyAt(0)], cinematic =>
            {
                hits.Add(cinematic);
                return Task.CompletedTask;
            });
            sample?.MarkStart();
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
                // Creature.CreateVisuals returns null in TestMode. Use the model factories for
                // equipped skins. Cinematic tests also need to load non-equipped skins explicitly.
                var visuals = kind == "combo"
                    ? entity.Player?.Character.CreateVisuals() ?? entity.Monster!.CreateVisuals()
                    : RitsuGodotNodeFactories.CreateFromScenePath<NCreatureVisuals>(path);
                AccessTools.Property(typeof(NCreature), "Entity").SetValue(node, entity);
                AccessTools.Property(typeof(NCreature), "Visuals").SetValue(node, visuals);
                scene.AddChild(node);
                // TestMode does not create the normal hover UI.
                node.Hitbox.MouseFilter = Control.MouseFilterEnum.Ignore;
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

    private async Task RunLinCombo(NCreature actor, SceneTree tree, string mode)
    {
        var clips = new (string Trigger, string Clip)[]
        {
            ("Enter", "enter_play"), ("Idle", "idle"), ("Attack", "attack_ready"),
            ("LinSinglePlay1", "attack_play1"), ("LinSinglePlay2", "attack_play2"),
            ("LinSingleRecover", "attack_end"), ("LinDefensePlay", "defense_play"),
            ("LinU1Play", "u1_attack_play"), ("LinU2Play", "u2_defense_play"),
            ("LinU3Play", "u3_attack_play"), ("LinUgAttack", "ug_attack_1"),
            ("LinUxAttack1", "ux_attack_1"), ("LinUxAttack5", "ux_attack_5"),
            ("Hit", "hit"), ("Cast", "buff_ready"), ("Victory", "victory_ready"), ("Idle", "idle")
        };
        var body = actor.Visuals.SpineBody!;
        var missing = new List<string>();
        foreach (var (trigger, clip) in clips)
        {
            bool exists = body.HasAnimation(clip);
            actor.SetAnimationTrigger(trigger);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            using var track = actor.SpineAnimation.GetCurrentTrack();
            string? current = track?.GetAnimationName();
            float elapsed = track?.GetTrackTime() ?? 0;
            if (!exists || current != clip || elapsed <= 0)
                missing.Add($"{trigger} expected={clip} exists={exists} actual={current} time={elapsed:F3}");
            if (mode == "Normal" && trigger is "Enter" or "LinSinglePlay1" or "Victory" &&
                DisplayServer.GetName() != "headless" &&
                System.Environment.GetEnvironmentVariable("CZN_TEST_SHOTS") is { Length: > 0 } folder)
            {
                await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var frame = tree.Root.GetTexture().GetImage();
                frame.Resize(960, 540);
                Assert.Equal(Error.Ok, frame.SavePng(Path.Combine(folder, $"lin-{trigger}.png")));
            }
        }

        var targets = new List<string>();
        void Sample()
        {
            var clip = actor.SpineAnimation.GetCurrentAnimationName();
            if (clip != null && targets.LastOrDefault() != clip) targets.Add(clip);
        }
        tree.ProcessFrame += Sample;
        try
        {
            var enemy = EnemyAt(0);
            int before = enemy.CurrentHp;
            await PlayerCmd.SetEnergy(4m, Player);
            await Play(await AddToHand<StrikeYuki>(), enemy);
            if (mode == "DirectU3")
                await Play(await AddToHand<Yue>(), enemy);
            await tree.ToSignal(tree.CreateTimer(1.2), SceneTreeTimer.SignalName.Timeout);
            await Play(await AddToHand<DefendYuki>());
            await tree.ToSignal(tree.CreateTimer(1.2), SceneTreeTimer.SignalName.Timeout);
            GD.Print($"[LinOrder] cards={string.Join(',', targets)} damage={before - enemy.CurrentHp} missing={missing.Count}");
            Assert.Empty(missing);
            Assert.Equal(mode == "DirectU3" ? 18 : 6, before - enemy.CurrentHp);
            if (SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant)
            {
                Assert.DoesNotContain(targets, clip => clip.StartsWith("attack_play", StringComparison.Ordinal));
                return;
            }
            Assert.Contains(targets, clip => clip.StartsWith("attack_play", StringComparison.Ordinal));
            Assert.Contains("defense_play", targets);
            if (mode == "DirectU3") Assert.Contains("u3_attack_play", targets);
        }
        finally { tree.ProcessFrame -= Sample; }
    }

    private async Task RunCombo(NCreature actor, SceneTree tree, string mode)
    {
        actor.SetAnimationTrigger("Idle");
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        Assert.Equal("b_idle", actor.SpineAnimation.GetCurrentAnimationName());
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

    private static void BeforeSpawn(out ulong __state) => __state = Time.GetTicksUsec();
    private static void AfterSpawn(string path, ulong __state)
    {
        double ms = (Time.GetTicksUsec() - __state) / 1000.0;
        if (ms > 4) GD.Print(FormattableString.Invariant($"[StageSpawn] {Path.GetFileName(path)} {ms:F2}ms"));
    }

    // Local frame data for the rendered fixture only. PNG readback invalidates frame timings.
    private sealed class StageSample : IDisposable
    {
        private readonly CznBenchmarkRecorder _frames = new() { Enabled = true };
        private readonly SceneTree _tree;
        private readonly string _name;
        private readonly int _nodes;
        private readonly double _vram;
        private readonly ulong _started;
        private ulong _last;
        private double _startup, _max, _peakAt;

        public void MarkStart() => _startup = (Time.GetTicksUsec() - _started) / 1000.0;

        public StageSample(SceneTree tree, string skin, string kind)
        {
            _name = $"{skin}/{kind}";
            _tree = tree;
            _nodes = tree.GetNodeCount();
            _vram = VramMb();
            _started = _last = Time.GetTicksUsec();
            _tree.ProcessFrame += Measure;
        }

        private static double VramMb() => Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576.0;

        private void Measure()
        {
            ulong now = Time.GetTicksUsec();
            double elapsed = (now - _last) / 1000.0;
            if (elapsed > _max)
            {
                _max = elapsed;
                _peakAt = (_last - _started) / 1000.0;
            }
            _last = now;
            _frames.RecordComboFrame(elapsed);
            _frames.RecordFirstCinematicFrame(elapsed);
        }

        public void Dispose()
        {
            _tree.ProcessFrame -= Measure;
            var s = _frames.Snapshot();
            GD.Print(FormattableString.Invariant($"[SkinStage] {_name} frames={s.ComboFrames} p99_ms={s.ComboP99Ms:F2} max_ms={s.FirstCinematicMaxMs:F2} peak_at_ms={_peakAt:F1} startup_ms={_startup:F2} nodes={_nodes}->{_tree.GetNodeCount()} vram_mb={_vram:F1}->{VramMb():F1}"));
        }
    }
}
