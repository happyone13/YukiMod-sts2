using chizuruCharacter.chizuruCharacterCode.Patches;
using chizuruCharacter.chizuruCharacterCode.Services;
using chizuruCharacter.chizuruCharacterCode.Settings;
using Godot;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace chizuruCharacter.chizuruCharacterCode.Timeline;

public partial class ZoomAnimator : Node
{
    public Viewport? Viewport;
    public Vector2 ScreenCenter;
    public Vector2 StartOrigin;
    public Vector2 EndOrigin;
    public float StartZoom = 1.0f;
    public float EndZoom;
    public float DurationSec;
    public Transform2D SavedTransform;
    public bool IsFinished;

    private float _elapsed;

    public override void _Process(double delta)
    {
        if (Viewport == null || IsFinished) return;

        _elapsed += (float)delta;
        float t = Mathf.Min(_elapsed / DurationSec, 1.0f);
        t = t < 0.5f ? 4 * t * t * t : 1 - Mathf.Pow(-2 * t + 2, 3) / 2;

        var zoom = Mathf.Lerp(StartZoom, EndZoom, t);
        var origin = StartOrigin.Lerp(EndOrigin, t);
        var transform = new Transform2D(
            zoom, 0f, 0f, zoom,
            ScreenCenter.X - origin.X * zoom,
            ScreenCenter.Y - origin.Y * zoom
        );
        Viewport.CanvasTransform = transform;

        if (_elapsed >= DurationSec)
        {
            IsFinished = true;
        }
    }
}

public static class UxTimeline
{
    private const string VfxUxAttack = "res://YukiMod/skins/chizuru/scenes/vfx/chizuru_1060_ux_attack/chizuru_1060_ux_attack.tscn";
    private const string VfxSkillXCutin = "res://YukiMod/skins/chizuru/scenes/vfx/chizuru_1060_skill_x_cutin/chizuru_1060_skill_x_cutin.tscn";

    private const string VfxUxAttack02Pati = "res://YukiMod/skins/chizuru/scenes/vfx/skill/chizuru_1060_ux_attack_02_pati_01_particles.tscn";
    private const string VfxUxAttack03Pati = "res://YukiMod/skins/chizuru/scenes/vfx/skill/chizuru_1060_ux_attack_03_pati_01_particles.tscn";
    private const string VfxUxAttack04Pati = "res://YukiMod/skins/chizuru/scenes/vfx/skill/chizuru_1060_ux_attack_04_pati_particles.tscn";
    private const string VfxCutinWebp = "res://YukiMod/skins/chizuru/scenes/vfx/chizuru_1060_cutin_webp/chizuru_1060_cutin_webp.tscn";

    private const string VoiceUx = "res://YukiMod/skins/chizuru/audio/voices/ux/vo_1060_ux.wav";
    private const string SfxUxAttack = "res://YukiMod/skins/chizuru/audio/sfx/se_1060_ux_attack.wav";

    private const int CamMoveDurationMs = 1000;
    private const int Vfx01DurationMs = 1433;
    private const int CutinWebpDurationMs = 1000;

    private const int T_ZoomRestore = CamMoveDurationMs;
    private const int T_CutinWebp = Vfx01DurationMs;
    private const int T_Vfx02 = 1 + Vfx01DurationMs + CutinWebpDurationMs;
    private const int T_BgBlend1 = 566 + Vfx01DurationMs + CutinWebpDurationMs;
    private const int T_Vfx03 = 1289 + Vfx01DurationMs + CutinWebpDurationMs;
    private const int T_AniEnd = 1433 + Vfx01DurationMs + CutinWebpDurationMs;
    // Damage 触发时机：根据原版视频，伤害在 VFX03 启动后 Phase 2 期间触发
    // 原版视频中伤害数字与紫色能量爆发同步弹出，约在 VFX03 后 600ms~1500ms
    private const int T_Damage1 = 1889 + Vfx01DurationMs + CutinWebpDurationMs; // 4322ms (VFX03+600ms)
    private const int T_CameraReset = 2500 + Vfx01DurationMs + CutinWebpDurationMs;
    private const int T_Damage2 = 1989 + Vfx01DurationMs + CutinWebpDurationMs; // 4422ms (VFX03+700ms)
    private const int T_Damage3 = 2089 + Vfx01DurationMs + CutinWebpDurationMs; // 4522ms (VFX03+800ms)
    private const int T_Damage4 = 2189 + Vfx01DurationMs + CutinWebpDurationMs; // 4622ms (VFX03+900ms)
    private const int T_Damage5 = 2289 + Vfx01DurationMs + CutinWebpDurationMs; // 4722ms (VFX03+1000ms)
    private const int T_Hit = 2789 + Vfx01DurationMs + CutinWebpDurationMs;     // 5222ms (VFX03+1500ms)
    private const int Vfx03MaxDurationMs = 2567;
    private const int T_VfxCleanup = T_Vfx03 + Vfx03MaxDurationMs;

    private const string Vfx01Prefix = "chizuru_1060_ux_attack_01_";
    private const string Vfx02Prefix = "chizuru_1060_ux_attack_02_";
    private const string Vfx03Prefix = "chizuru_1060_ux_attack_03_";
    private const string Vfx04Prefix = "chizuru_1060_ux_attack_04";
    private const string CutinPrefix = "chizuru_1060_skill_x_cutin_";

    private static PackedScene? _cachedUxAttack;
    private static PackedScene? _cachedUxAttackSelf;
    private static PackedScene? _cachedSkillXCutin;
    private static PackedScene? _cached02Pati;
    private static PackedScene? _cached04Pati;
    private static PackedScene? _cachedCutinWebp;

    private const int CutinWebpFrameCount = 19;
    private static readonly int[] CutinWebpFrameDelaysCs = { 7, 3, 7, 7, 7, 3, 7, 7, 3, 7, 3, 7, 7, 7, 3, 3, 3, 7, 3 };
    private static readonly Texture2D?[] _cachedCutinWebpFrames = new Texture2D?[CutinWebpFrameCount];

    internal static void ClearCachedAssets()
    {
        _cachedUxAttack = null;
        _cachedUxAttackSelf = null;
        _cachedSkillXCutin = null;
        _cached02Pati = null;
        _cached04Pati = null;
        _cachedCutinWebp = null;
        _cachedDamageNumAtlas = null;
        Array.Clear(_cachedCutinWebpFrames, 0, _cachedCutinWebpFrames.Length);
    }

    private static long _timelineStartMs;

    private static int ElapsedMs => (int)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - _timelineStartMs);

    private static async Task WaitUntil(int targetMs)
    {
        var remaining = targetMs - ElapsedMs;
        if (remaining > 0) await Task.Delay(remaining);
    }

    private static readonly Dictionary<string, int> UxAttackZIndex = new()
    {
        { "chizuru_1060_ux_attack_01_b", -1000 },
        { "chizuru_1060_ux_attack_01_glow", 3 },
        { "chizuru_1060_ux_attack_01_f", 5 },
        { "chizuru_1060_ux_attack_02_b", 0 },
        { "chizuru_1060_ux_attack_02_f", 1050 },
        { "chizuru_1060_ux_attack_03_2b1_1", -4096 },
        { "chizuru_1060_ux_attack_03_2b2", -4095 },
        { "chizuru_1060_ux_attack_03_2b3", 11 },
        { "chizuru_1060_ux_attack_03_2b1_2", 4094 },
        { "chizuru_1060_ux_attack_03_2f", 4095 },
        { "chizuru_1060_ux_attack_03_1", 4096 },
        { "chizuru_1060_ux_attack_04", 2000 },
    };

    private static readonly Dictionary<string, int> UxAttackSelfGlowZIndex = new()
    {
        { "chizuru_1060_ux_attack_01_glow", 1 },
    };

    private static readonly Dictionary<string, int> CutinZIndex = new()
    {
        { "chizuru_1060_skill_x_cutin_02_2", 1006 },
        { "chizuru_1060_skill_x_cutin_03_3", 1007 },
        { "chizuru_1060_skill_x_cutin_03_2", 1008 },
        { "chizuru_1060_skill_x_cutin_03_1", 1009 },
        { "chizuru_1060_skill_x_cutin_02_1", 1010 },
        { "chizuru_1060_skill_x_cutin_05_5_3", 1029 },
        { "chizuru_1060_skill_x_cutin_05_5_2", 1030 },
        { "chizuru_1060_skill_x_cutin_05_5_1", 1031 },
        { "chizuru_1060_skill_x_cutin_05_4", 1032 },
        { "chizuru_1060_skill_x_cutin_05_3", 1033 },
        { "chizuru_1060_skill_x_cutin_05_1_2", 1034 },
        { "chizuru_1060_skill_x_cutin_05_2_4", 1035 },
        { "chizuru_1060_skill_x_cutin_05_2_3", 1036 },
        { "chizuru_1060_skill_x_cutin_05_2_2", 1037 },
        { "chizuru_1060_skill_x_cutin_05_2_1", 1038 },
        { "chizuru_1060_skill_x_cutin_05_1_1", 1039 },
        { "chizuru_1060_skill_x_cutin_01", 1040 },
        { "chizuru_1060_skill_x_cutin_04_1", 13 },
        { "chizuru_1060_skill_x_cutin_04_2", 15 },
        { "chizuru_1060_skill_x_cutin_04_2_2", 16 },
        { "chizuru_1060_skill_x_cutin_04_3", 17 },
    };

    private static ChizuruAnimationCoordinator.Actor? _owner;
    public static bool UxTimelineActive => _owner != null;
    internal static void ResetOwner() => _owner = null;
    internal static bool IsPlaying(NCreature node) => _owner?.Node == node;

    public static async Task PlayUxTimelineAsync(
        NCreature casterNode,
        Creature? targetCreature,
        Func<int, Task>? onHit = null,
        int damagePerHit = 0)
    {
        // The camera and HUD are shared. A concurrent UX falls back through the skin callback.
        var actor = ChizuruAnimationCoordinator.For(casterNode);
        if (actor == null || _owner != null) return;
        _owner = actor;
        ChizuruAnimationCoordinator.ActionHandle? action = null;
        Tween? restoreTween = null;

        ColorRect? blackBackstopGame = null;
        Control? combatUi = null;
        CanvasLayer? uxOverlay = null;
        Node2D? damageNumContainer = null;
        Node2D? uxAttackVfxSelf = null;
        Node2D? uxAttackVfxSelfGlow = null;
        Node2D? uxAttackVfxCenter = null;
        Node2D? cutinVfx = null;
        TextureRect? cutinWebpRect = null;
        Control? shakeTarget = null;
        Vector2 savedPosition = Vector2.Zero;
        bool nScreenShakeCleared = false;
        Transform2D savedCanvasTransform = Transform2D.Identity;
        ZoomAnimator? zoomAnimator = null;
        Control? combatVfxContainer = null;
        Control? uxVfxContainer = null;
        List<Node> spawnedParticles = new();
        NCreature? targetNode = null;
        Node2D? targetSpine = null;
        Node? targetSpineOriginalParent = null;
        Vector2 targetOriginalGlobalPos = Vector2.Zero;
        Vector2 targetOriginalScale = Vector2.One;
        float targetOriginalRotation = 0f;
        Vector2 screenCenterPos = Vector2.Zero;
        Vector2 enemyTargetPos = Vector2.Zero;
        CanvasLayer? blackOverlay = null;
        NCombatRoom? room = null;

        try
        {
            // Release any lingering normal sequences before taking exclusive UX control.
            actor.CancelSequences();
            action = await ChizuruAnimationCoordinator.BeginAsync(casterNode, ChizuruAnimationCoordinator.AnimationType.Attack);
            if (action == null) return;

            _timelineStartMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            room = NCombatRoom.Instance;
            if (room == null)
                return;

            var spineSprite = GetSpineSprite(casterNode);
            if (spineSprite == null)
                return;
            var vfxEnabled = ChizuruVfxSettings.IsOffensiveSkillVfxEnabled;
            var voiceEnabled = ChizuruVfxSettings.IsVoiceEnabled;
            var sfxEnabled = ChizuruVfxSettings.IsSfxEnabled;

            var casterPos = GetVfxSpawnPosition(casterNode);
            var casterBasePos = casterNode.Visuals != null && GodotObject.IsInstanceValid(casterNode.Visuals)
                ? casterNode.Visuals.GlobalPosition
                : casterPos;
            var targetPos = GetTargetPositionDynamic(room, targetCreature);
            shakeTarget = GetShakeTarget(room);

            combatVfxContainer = room.CombatVfxContainer;

            var viewport = room.GetViewport();
            var viewportSize = viewport.GetVisibleRect().Size;
            screenCenterPos = new Vector2(viewportSize.X / 2f, viewportSize.Y / 2f);

            targetNode = targetCreature != null ? room.GetCreatureNode(targetCreature) : null;
            if (targetNode != null)
            {
                targetSpine = GetSpineSprite(targetNode);
                if (targetSpine != null && GodotObject.IsInstanceValid(targetSpine))
                {
                    targetOriginalGlobalPos = targetSpine.GlobalPosition;
                    targetOriginalScale = targetSpine.Scale;
                    targetOriginalRotation = targetSpine.Rotation;
                    targetSpineOriginalParent = targetSpine.GetParent();
                }
            }

            GD.Print($"[UxTimeline] T={ElapsedMs}ms Init: casterPos={casterPos}, targetPos={targetPos}, screenCenter={screenCenterPos}, targetOriginalPos={targetOriginalGlobalPos}, shakeTarget={(shakeTarget != null ? shakeTarget.Name : "null")}, combatVfxContainer={(combatVfxContainer != null ? combatVfxContainer.Name : "null")}");

            if (shakeTarget != null && GodotObject.IsInstanceValid(shakeTarget))
            {
                savedPosition = shakeTarget.Position;
            }

            uxOverlay = new CanvasLayer();
            uxOverlay.Layer = 100;
            uxOverlay.FollowViewportEnabled = true;
            room.AddChild(uxOverlay);

            // 在 uxOverlay 中创建伤害数字容器，确保伤害数字在 Layer=100 可见
            damageNumContainer = new Node2D();
            damageNumContainer.Name = "DamageNumContainer";
            uxOverlay.AddChild(damageNumContainer);

            // Black overlay in CanvasLayer(Layer=90) to hide player and non-target enemies during VFX03
            // VFX stays in uxOverlay(Layer=100) so it renders above this black overlay
            blackOverlay = new CanvasLayer();
            blackOverlay.Layer = 90;
            blackOverlay.Visible = false;
            room.AddChild(blackOverlay);
            var blackOverlayRect = new ColorRect();
            blackOverlayRect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            blackOverlayRect.Color = new Color(0, 0, 0, 1);
            blackOverlayRect.MouseFilter = Control.MouseFilterEnum.Ignore;
            blackOverlay.AddChild(blackOverlayRect);

            var backCombatVfxContainer = room.GetNodeOrNull<Control>("%BackCombatVfxContainer");
            if (backCombatVfxContainer != null)
            {
                blackBackstopGame = new ColorRect();
                var expand = new Vector2(2000, 2000);
                blackBackstopGame.Position = -expand;
                blackBackstopGame.Size = viewportSize + expand * 2f;
                blackBackstopGame.Color = new Color(0, 0, 0, 1);
                blackBackstopGame.MouseFilter = Control.MouseFilterEnum.Ignore;
                backCombatVfxContainer.AddChild(blackBackstopGame);
            }

            combatUi = room.GetNodeOrNull<Control>("CombatUi");
            if (combatUi != null && GodotObject.IsInstanceValid(combatUi))
            {
                combatUi.Visible = false;
            }

            // Hide global UI (TopBar, RelicInventory) so they don't leak through transparent VFX
            var globalUi = NRun.Instance?.GlobalUi;
            if (globalUi != null)
            {
                globalUi.TopBar?.AnimHide();
                globalUi.RelicInventory?.AnimHide();
            }

            uxVfxContainer = new Control();
            uxVfxContainer.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            uxVfxContainer.MouseFilter = Control.MouseFilterEnum.Ignore;
            uxOverlay.AddChild(uxVfxContainer);

            GD.Print($"[UxTimeline] T={ElapsedMs}ms BlackBackstopGame(BackCombatVfxContainer) + CombatUi hidden + UxVfxContainer(layer=100) created");

            if (shakeTarget != null && GodotObject.IsInstanceValid(shakeTarget))
            {
                NGame.Instance?.ClearScreenShakeTarget();
                nScreenShakeCleared = true;
            }

            // ===== T=0ms: ux_attack_1 + VFX 01 + Zoom 同时启动 =====
            _timelineStartMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            ChizuruSkillAnimator.PlaySpineAnimation(casterNode, "ux_attack_1", loop: false);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms ux_attack_1 + VFX 01 + Zoom START");

            if (vfxEnabled && uxVfxContainer != null)
            {
                uxAttackVfxSelf = SpawnUxAttackVfx(uxVfxContainer, casterBasePos, ref _cachedUxAttackSelf);
                if (uxAttackVfxSelf != null)
                {
                    ApplyZIndex(uxAttackVfxSelf, UxAttackZIndex);
                    ShowVfxPhase(uxAttackVfxSelf, Vfx01Prefix, excludeChild: "chizuru_1060_ux_attack_01_glow");
                    GD.Print($"[UxTimeline] T={ElapsedMs}ms VFX 01(SELF) in uxVfxContainer at casterBasePos={casterBasePos}");
                }

                uxAttackVfxSelfGlow = SpawnUxAttackVfxOnCharacter(casterNode.Visuals, Vector2.Zero, ref _cachedUxAttackSelf);
                if (uxAttackVfxSelfGlow != null)
                {
                    ShowVfxPhase(uxAttackVfxSelfGlow, Vfx01Prefix, onlyChild: "chizuru_1060_ux_attack_01_glow");
                    HideVfxPhase(uxAttackVfxSelfGlow, Vfx01Prefix);
                    _ = DelayedShowVfxGlowAsync(uxAttackVfxSelfGlow);
                    GD.Print($"[UxTimeline] T={ElapsedMs}ms VFX 01(glow) on character Visuals, localPos={GetVfxLocalPosition(casterNode)}, visible delayed 600ms");
                }

                uxAttackVfxCenter = SpawnUxAttackVfx(uxVfxContainer, screenCenterPos, ref _cachedUxAttack);
                // Custom enemy target position for target_node_ani base
                enemyTargetPos = new Vector2(1503.0f, 742.0f);
                if (uxAttackVfxCenter != null)
                {
                    ApplyZIndex(uxAttackVfxCenter, UxAttackZIndex);
                    var marker = uxAttackVfxCenter.GetNodeOrNull<Marker2D>("Marker2D");
                    if (marker != null)
                    {
                        GD.Print($"[UxTimeline] T={ElapsedMs}ms Marker2D found at localPos={marker.Position}, globalPos={marker.GlobalPosition}, tscnRootPos={uxAttackVfxCenter.Position}. enemyTargetPos overridden to {enemyTargetPos}");
                    }
                    GD.Print($"[UxTimeline] T={ElapsedMs}ms VFX CENTER globalPos={screenCenterPos}, actualGlobalPos={uxAttackVfxCenter.GlobalPosition}, actualPos={uxAttackVfxCenter.Position}, enemyTargetPos={enemyTargetPos}");
                }

                cutinVfx = SpawnCutinVfx(uxVfxContainer, screenCenterPos);
                if (cutinVfx != null)
                {
                    ApplyZIndex(cutinVfx, CutinZIndex);
                }
            }

            if (voiceEnabled) ChizuruAudioService.TryPlaySfx(VoiceUx, 1.0f);
            if (sfxEnabled) ChizuruAudioService.TryPlaySfx(SfxUxAttack, 1.0f);

            // ===== Phase 1: Gradual Zoom in (1000ms, srmd cam_zoom[0]) =====
            {
                var zoomViewport = room.GetViewport();
                var targetZoom = 1.7f;
                var camMoveOffset = new Vector2(-45f, -120f);
                var zoomEndOrigin = casterPos + camMoveOffset;

                savedCanvasTransform = zoomViewport.CanvasTransform;

                GD.Print($"[UxTimeline] T={ElapsedMs}ms Gradual Zoom-in START (1.0→1.7x over 1000ms), zoomEndOrigin={zoomEndOrigin}");

                zoomAnimator = new ZoomAnimator();
                zoomAnimator.Viewport = zoomViewport;
                zoomAnimator.ScreenCenter = screenCenterPos;
                zoomAnimator.StartOrigin = screenCenterPos;
                zoomAnimator.EndOrigin = zoomEndOrigin;
                zoomAnimator.StartZoom = 1.0f;
                zoomAnimator.EndZoom = targetZoom;
                zoomAnimator.DurationSec = CamMoveDurationMs / 1000f;
                zoomAnimator.SavedTransform = savedCanvasTransform;
                room.AddChild(zoomAnimator);
            }

            // ===== T=1000ms: Zoom restore (srmd cam_zoom[1]: instant reset) =====
            await WaitUntil(T_ZoomRestore);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_ZoomRestore}ms) Zoom restore (instant)");

            if (zoomAnimator != null && GodotObject.IsInstanceValid(zoomAnimator))
            {
                zoomAnimator.IsFinished = true;
            }
            var zoomVp = room.GetViewport();
            if (zoomVp != null)
            {
                zoomVp.CanvasTransform = savedCanvasTransform;
            }
            if (zoomAnimator != null && GodotObject.IsInstanceValid(zoomAnimator))
            {
                zoomAnimator.QueueFree();
                zoomAnimator = null;
            }

            // ===== T=1433ms: VFX 01 complete =====
            await WaitUntil(T_CutinWebp);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_CutinWebp}ms) VFX 01 complete, starting Cutin Webp");

            if (uxAttackVfxSelf != null && GodotObject.IsInstanceValid(uxAttackVfxSelf))
            {
                HideVfxPhase(uxAttackVfxSelf, Vfx01Prefix);
                uxAttackVfxSelf.QueueFree();
                uxAttackVfxSelf = null;
            }
            if (uxAttackVfxSelfGlow != null && GodotObject.IsInstanceValid(uxAttackVfxSelfGlow))
            {
                uxAttackVfxSelfGlow.QueueFree();
                uxAttackVfxSelfGlow = null;
                GD.Print($"[UxTimeline] T={ElapsedMs}ms VFX 01(SELF) cleaned up after playback complete");
            }

            // ===== T=1433ms: Webp Cutin =====
            if (vfxEnabled)
            {
                if (_cachedCutinWebp == null)
                {
                    _cachedCutinWebp = ResourceLoader.Load<PackedScene>(VfxCutinWebp, cacheMode: ResourceLoader.CacheMode.Reuse);
                }
                if (_cachedCutinWebp != null)
                {
                    cutinWebpRect = _cachedCutinWebp.Instantiate<TextureRect>();
                    if (cutinWebpRect != null)
                    {
                        uxOverlay.AddChild(cutinWebpRect);
                        cutinWebpRect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                        GD.Print($"[UxTimeline] T={ElapsedMs}ms Cutin Webp START (19 frames, 1000ms)");
                        await PlayCutinWebpAsync(cutinWebpRect);
                        GD.Print($"[UxTimeline] T={ElapsedMs}ms Cutin Webp COMPLETE");
                    }
                }
            }

            // ===== T=2434ms: VFX 02 + Cutin 1-5 =====
            await WaitUntil(T_Vfx02);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_Vfx02}ms) VFX 02(CENTER) + Cutin 1-5");

            if (vfxEnabled && uxAttackVfxCenter != null && uxVfxContainer != null)
            {
                ShowVfxPhase(uxAttackVfxCenter, Vfx02Prefix);
                var particles02 = SpawnParticleVfx(uxVfxContainer, VfxUxAttack02Pati, ref _cached02Pati, screenCenterPos);
                if (particles02 != null) { TriggerParticleVfx(particles02); spawnedParticles.Add(particles02); }
            }

            if (cutinVfx != null)
            {
                _ = PlayCutinStages1To5Async(cutinVfx);
            }

            // ===== T=2999ms: bg_blend#1 =====
            await WaitUntil(T_BgBlend1);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_BgBlend1}ms) bg_blend#1");

            // Show black overlay to hide player and non-target enemies during VFX03
            if (blackOverlay != null) blackOverlay.Visible = true;

            if (targetSpine != null && GodotObject.IsInstanceValid(targetSpine) && uxOverlay != null)
            {
                // Reparent to uxOverlay so parent's position updates don't override the Tween
                var currentGlobalPos = targetSpine.GlobalPosition;
                targetSpineOriginalParent?.RemoveChild(targetSpine);
                uxOverlay.AddChild(targetSpine);
                targetSpine.GlobalPosition = currentGlobalPos;

                // Keep target hidden until VFX03 phase2 (chizuru_1060_ux_attack_03_2b1_1)
                targetSpine.Visible = false;

                var targetTween = targetSpine.CreateTween();
                targetTween.TweenProperty(targetSpine, "global_position", enemyTargetPos, 0.3f)
                    .SetTrans(Tween.TransitionType.Sine)
                    .SetEase(Tween.EaseType.InOut);
                GD.Print($"[UxTimeline] T={ElapsedMs}ms Pulling enemy to target pos (reparented to uxOverlay), from={currentGlobalPos} to={enemyTargetPos}, spineGlobalAfterReparent={targetSpine.GlobalPosition}, hidden until VFX03 phase2");
            }

            // ===== T=3722ms: VFX 03+04 + Cutin stage6 + cm1/cm2 + target_node_ani =====
            await WaitUntil(T_Vfx03);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_Vfx03}ms) VFX 03+04 + Cutin stage6 + cm1/cm2 + target_node_ani");

            if (vfxEnabled && uxAttackVfxCenter != null && uxVfxContainer != null)
            {
                _ = PlayVfx03PhasesAsync(uxAttackVfxCenter, uxVfxContainer, targetSpine);

                var particlePos = new Vector2(screenCenterPos.X, screenCenterPos.Y - 300f);
                var particles04 = SpawnParticleVfx(uxVfxContainer, VfxUxAttack04Pati, ref _cached04Pati, particlePos);
                if (particles04 != null) { TriggerParticleVfx(particles04); spawnedParticles.Add(particles04); }
            }

            if (targetSpine != null && GodotObject.IsInstanceValid(targetSpine))
            {
                // Keep target visible during target_node_ani so the distortion is visible
                _ = PlayTargetNodeAniAsync(targetSpine, enemyTargetPos, targetOriginalScale, targetOriginalRotation);
                GD.Print($"[UxTimeline] T={ElapsedMs}ms TargetNodeAni started (target kept visible)");
            }

            if (cutinVfx != null)
            {
                _ = PlayCutinStage6Async(cutinVfx);
            }

            if (shakeTarget != null && GodotObject.IsInstanceValid(shakeTarget))
            {
                _ = ChizuruCameraShake.PlayCameraShakeCm1Async(shakeTarget);
                _ = ChizuruCameraShake.PlayCameraShakeCm2Async(shakeTarget);
            }

            // ===== T=3866ms: ani complete -> b_idle =====
            await WaitUntil(T_AniEnd);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_AniEnd}ms) ani complete -> b_idle");
            ChizuruSkillAnimator.PlaySpineAnimation(casterNode, "b_idle", loop: true);

            // ===== T=5689ms: damage#1 =====
            await WaitUntil(T_Damage1);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_Damage1}ms) damage#1");

            if (_owner == actor && nScreenShakeCleared && shakeTarget != null && GodotObject.IsInstanceValid(shakeTarget))
            {
                NGame.Instance?.SetScreenShakeTarget(shakeTarget);
            }

            ReparentTargetSpine(targetSpine, targetSpineOriginalParent);
            if (onHit != null) await onHit(1);
            if (damagePerHit > 0 && targetSpine != null)
                ShowDamageNumber(damageNumContainer, targetSpine.GlobalPosition + new Vector2(0, -50), damagePerHit);
            ReparentTargetSpine(targetSpine, uxOverlay);

            if (_owner == actor && nScreenShakeCleared && shakeTarget != null && GodotObject.IsInstanceValid(shakeTarget))
            {
                NGame.Instance?.ClearScreenShakeTarget();
            }

            // ===== T=4933ms: stop shakes, restore position =====
            await WaitUntil(T_CameraReset);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_CameraReset}ms) stop shakes + restore position");

            if (shakeTarget != null && GodotObject.IsInstanceValid(shakeTarget))
            {
                ChizuruCameraShake.StopAllShakes();
                shakeTarget.Rotation = 0f;
                shakeTarget.Position = savedPosition;
            }

            if (_owner == actor && nScreenShakeCleared && shakeTarget != null && GodotObject.IsInstanceValid(shakeTarget))
            {
                NGame.Instance?.SetScreenShakeTarget(shakeTarget);
                nScreenShakeCleared = false;
            }

            // Target restore moved to after T_VfxCleanup

            // ===== T=5789ms: damage#2 =====
            await WaitUntil(T_Damage2);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_Damage2}ms) damage#2");
            ReparentTargetSpine(targetSpine, targetSpineOriginalParent);
            if (onHit != null) await onHit(2);
            if (damagePerHit > 0 && targetSpine != null)
                ShowDamageNumber(damageNumContainer, targetSpine.GlobalPosition + new Vector2(0, -50), damagePerHit);
            ReparentTargetSpine(targetSpine, uxOverlay);

            await WaitUntil(T_Damage3);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_Damage3}ms) damage#3");
            ReparentTargetSpine(targetSpine, targetSpineOriginalParent);
            if (onHit != null) await onHit(3);
            if (damagePerHit > 0 && targetSpine != null)
                ShowDamageNumber(damageNumContainer, targetSpine.GlobalPosition + new Vector2(0, -50), damagePerHit);
            ReparentTargetSpine(targetSpine, uxOverlay);

            await WaitUntil(T_Damage4);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_Damage4}ms) damage#4");
            ReparentTargetSpine(targetSpine, targetSpineOriginalParent);
            if (onHit != null) await onHit(4);
            if (damagePerHit > 0 && targetSpine != null)
                ShowDamageNumber(damageNumContainer, targetSpine.GlobalPosition + new Vector2(0, -50), damagePerHit);
            ReparentTargetSpine(targetSpine, uxOverlay);

            await WaitUntil(T_Damage5);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_Damage5}ms) damage#5");
            ReparentTargetSpine(targetSpine, targetSpineOriginalParent);
            if (onHit != null) await onHit(5);
            if (damagePerHit > 0 && targetSpine != null)
                ShowDamageNumber(damageNumContainer, targetSpine.GlobalPosition + new Vector2(0, -50), damagePerHit);
            ReparentTargetSpine(targetSpine, uxOverlay);

            // ===== T=6289ms: VFX cleanup (wait for all VFX to finish playing) =====
            await WaitUntil(T_VfxCleanup);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_VfxCleanup}ms) VFX cleanup after all playback complete");

            if (uxAttackVfxSelf != null && GodotObject.IsInstanceValid(uxAttackVfxSelf))
            {
                uxAttackVfxSelf.QueueFree();
                uxAttackVfxSelf = null;
            }
            if (uxAttackVfxCenter != null && GodotObject.IsInstanceValid(uxAttackVfxCenter))
            {
                uxAttackVfxCenter.QueueFree();
                uxAttackVfxCenter = null;
            }
            if (cutinVfx != null && GodotObject.IsInstanceValid(cutinVfx))
            {
                cutinVfx.QueueFree();
                cutinVfx = null;
            }
            if (cutinWebpRect != null && GodotObject.IsInstanceValid(cutinWebpRect))
            {
                cutinWebpRect.QueueFree();
                cutinWebpRect = null;
            }
            foreach (var particle in spawnedParticles)
            {
                if (particle != null && GodotObject.IsInstanceValid(particle))
                {
                    particle.QueueFree();
                }
            }
            spawnedParticles.Clear();
            if (blackBackstopGame != null && GodotObject.IsInstanceValid(blackBackstopGame))
            {
                blackBackstopGame.QueueFree();
                blackBackstopGame = null;
            }

            // Restore target enemy position cleanly before invoking final hit callback so
            // JuHe damage / kills / card draws never run while CombatUi is hidden or overlays are active.
            if (targetSpine != null && GodotObject.IsInstanceValid(targetSpine))
            {
                restoreTween = targetSpine.CreateTween();
                restoreTween.Parallel().TweenProperty(targetSpine, "global_position", targetOriginalGlobalPos, 0.25f)
                    .SetTrans(Tween.TransitionType.Sine)
                    .SetEase(Tween.EaseType.InOut);
                restoreTween.Parallel().TweenProperty(targetSpine, "scale", targetOriginalScale, 0.25f)
                    .SetTrans(Tween.TransitionType.Sine)
                    .SetEase(Tween.EaseType.InOut);
                restoreTween.Parallel().TweenProperty(targetSpine, "rotation", targetOriginalRotation, 0.25f)
                    .SetTrans(Tween.TransitionType.Sine)
                    .SetEase(Tween.EaseType.InOut);
                await Task.Delay(260);
                if (restoreTween.IsValid())
                    restoreTween.Kill();
                restoreTween = null;

                if (GodotObject.IsInstanceValid(targetSpine))
                {
                    ReparentTargetSpine(targetSpine, targetSpineOriginalParent);
                    targetSpine.GlobalPosition = targetOriginalGlobalPos;
                    targetSpine.Scale = targetOriginalScale;
                    targetSpine.Rotation = targetOriginalRotation;
                    targetSpine.Visible = true;
                }
            }

            if (combatUi != null && GodotObject.IsInstanceValid(combatUi))
                combatUi.Visible = true;
            var globalUiRestore = NRun.Instance?.GlobalUi;
            if (globalUiRestore != null)
            {
                globalUiRestore.TopBar?.AnimShow();
                globalUiRestore.RelicInventory?.AnimShow();
            }
            if (blackOverlay != null && GodotObject.IsInstanceValid(blackOverlay))
            {
                blackOverlay.QueueFree();
                blackOverlay = null;
            }
            if (uxOverlay != null && GodotObject.IsInstanceValid(uxOverlay))
            {
                uxOverlay.QueueFree();
                uxOverlay = null;
            }

            // ===== T=7233ms: hit(final) =====
            await WaitUntil(T_Hit);
            GD.Print($"[UxTimeline] T={ElapsedMs}ms (target={T_Hit}ms) hit(final)");

            ReparentTargetSpine(targetSpine, targetSpineOriginalParent);
            if (onHit != null) await onHit(6);
            if (damagePerHit > 0 && targetSpine != null && GodotObject.IsInstanceValid(targetSpine) &&
                damageNumContainer != null && GodotObject.IsInstanceValid(damageNumContainer))
            {
                ShowDamageNumber(damageNumContainer, targetSpine.GlobalPosition + new Vector2(0, -50), damagePerHit);
            }

            GD.Print($"[UxTimeline] T={ElapsedMs}ms Timeline complete");
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[UxTimeline] T={ElapsedMs}ms Error: {ex.Message}");
        }
        finally
        {
            try { RestoreStage(); }
            finally
            {
                action?.End();
                if (_owner == actor)
                {
                    actor.Data.All = false;
                    ChizuruCharacterHoverEffect.ClearUxCardPlaying();
                    _owner = null;
                }
            }
        }

        void RestoreStage()
        {
            if (restoreTween != null && restoreTween.IsValid())
                restoreTween.Kill();

            if (shakeTarget != null && GodotObject.IsInstanceValid(shakeTarget))
            {
                if (_owner == actor) ChizuruCameraShake.StopAllShakes();
                shakeTarget.Position = savedPosition;
                shakeTarget.Rotation = 0f;
            }

            if (zoomAnimator != null && GodotObject.IsInstanceValid(zoomAnimator))
            {
                zoomAnimator.IsFinished = true;
                try
                {
                    var vp = room?.GetViewport();
                    if (vp != null) vp.CanvasTransform = savedCanvasTransform;
                }
                catch { }
                zoomAnimator.QueueFree();
                zoomAnimator = null;
            }

            if (targetSpine != null && GodotObject.IsInstanceValid(targetSpine))
            {
                if (targetSpineOriginalParent != null && GodotObject.IsInstanceValid(targetSpineOriginalParent))
                {
                    var currentGlobalPos = targetSpine.GlobalPosition;
                    if (targetSpine.GetParent() != targetSpineOriginalParent)
                    {
                        targetSpine.GetParent()?.RemoveChild(targetSpine);
                        targetSpineOriginalParent.AddChild(targetSpine);
                    }
                    targetSpine.GlobalPosition = currentGlobalPos;
                }
                targetSpine.GlobalPosition = targetOriginalGlobalPos;
                targetSpine.Scale = targetOriginalScale;
                targetSpine.Rotation = targetOriginalRotation;
                targetSpine.Visible = true;
            }

            if (uxAttackVfxSelf != null && GodotObject.IsInstanceValid(uxAttackVfxSelf))
                uxAttackVfxSelf.QueueFree();
            if (uxAttackVfxSelfGlow != null && GodotObject.IsInstanceValid(uxAttackVfxSelfGlow))
                uxAttackVfxSelfGlow.QueueFree();
            if (uxAttackVfxCenter != null && GodotObject.IsInstanceValid(uxAttackVfxCenter))
                uxAttackVfxCenter.QueueFree();
            if (cutinVfx != null && GodotObject.IsInstanceValid(cutinVfx))
                cutinVfx.QueueFree();
            if (cutinWebpRect != null && GodotObject.IsInstanceValid(cutinWebpRect))
                cutinWebpRect.QueueFree();
            foreach (var particle in spawnedParticles)
            {
                if (particle != null && GodotObject.IsInstanceValid(particle))
                    particle.QueueFree();
            }
            if (damageNumContainer != null && GodotObject.IsInstanceValid(damageNumContainer))
                damageNumContainer.QueueFree();
            if (blackBackstopGame != null && GodotObject.IsInstanceValid(blackBackstopGame))
                blackBackstopGame.QueueFree();
            if (blackOverlay != null && GodotObject.IsInstanceValid(blackOverlay))
                blackOverlay.QueueFree();
            if (combatUi != null && GodotObject.IsInstanceValid(combatUi))
                combatUi.Visible = true;
            var globalUiFinally = NRun.Instance?.GlobalUi;
            if (_owner == actor && globalUiFinally != null)
            {
                globalUiFinally.TopBar?.AnimShow();
                globalUiFinally.RelicInventory?.AnimShow();
            }
            if (uxOverlay != null && GodotObject.IsInstanceValid(uxOverlay))
                uxOverlay.QueueFree();

            if (_owner == actor && nScreenShakeCleared && shakeTarget != null && GodotObject.IsInstanceValid(shakeTarget))
                NGame.Instance?.SetScreenShakeTarget(shakeTarget);
        }
    }

    #region ZIndex

    private static void ApplyZIndex(Node2D root, Dictionary<string, int> zIndexMap)
    {
        if (root == null || !GodotObject.IsInstanceValid(root)) return;

        foreach (var child in root.GetChildren())
        {
            if (child is not CanvasItem canvasItem) continue;

            var name = child.Name.ToString();
            if (zIndexMap.TryGetValue(name, out var z))
            {
                canvasItem.ZIndex = Mathf.Clamp(z, -4096, 4096);
                canvasItem.ZAsRelative = false;
            }
        }
    }

    #endregion

    #region Zoom + TargetNodeAni

    private static async Task PlayTargetNodeAniAsync(Node2D targetSpine, Vector2 fixedPos, Vector2 originalScale, float originalRotation)
    {
        if (targetSpine == null || !GodotObject.IsInstanceValid(targetSpine)) return;

        const int durationMs = 867;

        targetSpine.GlobalPosition = fixedPos;

        var tween = targetSpine.CreateTween();
        tween.TweenProperty(targetSpine, "scale", originalScale * 0.232f, durationMs / 1000f)
            .SetTrans(Tween.TransitionType.Sine)
            .SetEase(Tween.EaseType.InOut);
        tween.Parallel().TweenProperty(targetSpine, "rotation", originalRotation + Mathf.DegToRad(-7.53f), durationMs / 1000f)
            .SetTrans(Tween.TransitionType.Sine)
            .SetEase(Tween.EaseType.InOut);

        GD.Print($"[UxTimeline] TargetNodeAni: fixed at {fixedPos}, scale/rot tween over {durationMs}ms");

        await Task.Delay(durationMs);
    }

    #endregion

    #region Cutin

    private static async Task PlayCutinWebpAsync(TextureRect cutinRect)
    {
        if (cutinRect == null || !GodotObject.IsInstanceValid(cutinRect)) return;

        cutinRect.Visible = true;

        var startMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var nextFrameMs = 0L;

        for (int i = 0; i < CutinWebpFrameCount; i++)
        {
            if (!GodotObject.IsInstanceValid(cutinRect)) return;

            if (_cachedCutinWebpFrames[i] == null)
            {
                var framePath = $"res://YukiMod/skins/chizuru/images/cutin/frame_{(i + 1):D4}.webp";
                _cachedCutinWebpFrames[i] = ResourceLoader.Load<Texture2D>(framePath, cacheMode: ResourceLoader.CacheMode.Reuse);
            }

            if (_cachedCutinWebpFrames[i] != null)
            {
                cutinRect.Texture = _cachedCutinWebpFrames[i];
            }

            nextFrameMs += CutinWebpFrameDelaysCs[i] * 10L;
            var remaining = nextFrameMs - (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - startMs);
            if (remaining > 0) await Task.Delay((int)remaining);
        }

        cutinRect.Visible = false;
    }

    private static Node2D? SpawnCutinVfx(Control container, Vector2 globalPosition)
    {
        if (_cachedSkillXCutin == null)
        {
            _cachedSkillXCutin = ResourceLoader.Load<PackedScene>(VfxSkillXCutin, cacheMode: ResourceLoader.CacheMode.Reuse);
            if (_cachedSkillXCutin == null)
            {
                GD.PushError($"[UxTimeline] Failed to load Cutin VFX: {VfxSkillXCutin}");
                return null;
            }
        }

        var instance = _cachedSkillXCutin.Instantiate<Node2D>();
        if (instance == null) return null;

        instance.GlobalPosition = globalPosition;
        container.AddChild(instance);

        GD.Print($"[UxTimeline] SpawnCutinVfx: targetGlobalPos={globalPosition}, actualGlobalPos={instance.GlobalPosition}, instancePos={instance.Position}, containerGlobalPos={container.GlobalPosition}, containerPos={container.Position}, containerScale={container.Scale}");

        foreach (var child in instance.GetChildren())
        {
            if (child is CanvasItem canvasItem)
            {
                canvasItem.Visible = false;
            }

            if (child.GetClass() == "SpineSprite")
            {
                try
                {
                    var mega = new MegaSprite(child);
                    var skeleton = mega.GetSkeleton();
                    if (skeleton != null)
                    {
                        var animState = mega.GetAnimationState();
                        animState.Update(0f);
                        animState.Apply(skeleton);
                        GD.Print($"[UxTimeline] SpineSprite '{child.Name}': childPos={(child as Node2D)?.Position}, childGlobalPos={(child as Node2D)?.GlobalPosition}");
                    }
                }
                catch (Exception ex)
                {
                    GD.PrintErr($"[UxTimeline] SpineSprite init failed on '{child.Name}': {ex.Message}");
                }
            }

            var animPlayer = child.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
            if (animPlayer != null)
            {
                animPlayer.Stop();
            }
        }

        return instance;
    }

    private static async Task DelayedPlayCutinStages1To5Async(Node2D cutinRoot, int delayMs)
    {
        await Task.Delay(delayMs);
        await PlayCutinStages1To5Async(cutinRoot);
    }

    private static async Task PlayCutinStages1To5Async(Node2D cutinRoot)
    {
        if (cutinRoot == null || !GodotObject.IsInstanceValid(cutinRoot)) return;

        var stages = new (string[] suffixes, float seekTime, float duration)[]
        {
            (new[] { "01" }, 0f, 0.833f),
            (new[] { "02_1", "03_1", "03_2", "03_3", "02_2" }, 0.733f, 0.1f),
            (new[] { "05_1_1", "05_2_1", "05_2_2", "05_2_3", "05_2_4", "05_1_2" }, 0.833f, 0.267f),
            (new[] { "05_4", "05_5_1", "05_5_2", "05_5_3" }, 1.1f, 0.067f),
            (new[] { "05_3" }, 1.1667f, 0.133f),
        };

        var childMap = BuildCutinChildMap(cutinRoot);

        for (int i = 0; i < stages.Length; i++)
        {
            if (!GodotObject.IsInstanceValid(cutinRoot)) return;

            HideCutinStages1To5(cutinRoot, childMap);

            var (suffixes, seekTime, duration) = stages[i];

            var stageNodes = new List<Node>();
            foreach (var suffix in suffixes)
            {
                if (childMap.TryGetValue(suffix, out var node) && GodotObject.IsInstanceValid(node))
                {
                    stageNodes.Add(node);
                }
            }

            for (int j = 0; j < stageNodes.Count; j++)
            {
                var node = stageNodes[j];
                if (node is CanvasItem canvasItem)
                {
                    canvasItem.Visible = true;
                }

                if (node.GetParent() != null)
                {
                    node.GetParent().MoveChild(node, j);
                }

                PlayVfxChildAnimation(node);

                if (seekTime > 0f && node.GetClass() == "SpineSprite")
                {
                    SeekSpineAnimation(node, seekTime);
                }
            }

            GD.Print($"[UxTimeline] Cutin stage {i + 1}/5 playing ({string.Join("+", suffixes)}), seek={seekTime}s, duration={duration}s");

            await Task.Delay((int)(duration * 1000));
        }

        HideCutinStages1To5(cutinRoot, childMap);
    }

    private static void SeekSpineAnimation(Node node, float time)
    {
        try
        {
            var mega = new MegaSprite(node);
            var skeleton = mega.GetSkeleton();
            var animState = mega.GetAnimationState();
            if (skeleton != null && animState != null)
            {
                animState.Update(time);
                animState.Apply(skeleton);
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[UxTimeline] SeekSpineAnimation failed on '{node.Name}': {ex.Message}");
        }
    }

    private static void ReparentTargetSpine(Node2D targetSpine, Node newParent)
    {
        if (targetSpine == null || !GodotObject.IsInstanceValid(targetSpine) || newParent == null || !GodotObject.IsInstanceValid(newParent))
            return;
        var currentGlobalPos = targetSpine.GlobalPosition;
        targetSpine.GetParent()?.RemoveChild(targetSpine);
        newParent.AddChild(targetSpine);
        targetSpine.GlobalPosition = currentGlobalPos;
    }

    private static readonly string DamageNumAtlasPath = "res://YukiMod/skins/chizuru/fonts/num_combo_0.png";
    private static Texture2D? _cachedDamageNumAtlas;
    // BMFont 数据: width=22, height=29, xadvance=22
    // 但图集中字符起始位置间隔为23px (x=0,23,46,69...)
    private static readonly int DamageNumCharWidth = 22;   // 字符实际宽度
    private static readonly int DamageNumCharHeight = 29;  // 字符高度
    private static readonly int DamageNumCharStep = 23;    // 图集中字符起始位置间隔

    /// <summary>
    /// 使用 AtlasTexture 从 num_combo_0.png 截取数字，在 uxOverlay 中创建伤害数字
    /// 确保在 Layer=100 可见，不会被 VFX 盖住
    /// </summary>
    private static void ShowDamageNumber(Node2D parent, Vector2 globalPosition, int damage)
    {
        if (parent == null || !GodotObject.IsInstanceValid(parent)) return;

        if (_cachedDamageNumAtlas == null)
        {
            _cachedDamageNumAtlas = ResourceLoader.Load<Texture2D>(DamageNumAtlasPath, cacheMode: ResourceLoader.CacheMode.Reuse);
        }
        if (_cachedDamageNumAtlas == null)
        {
            GD.PushError($"[UxTimeline] Failed to load damage number atlas: {DamageNumAtlasPath}");
            return;
        }

        var container = new Node2D();
        container.GlobalPosition = globalPosition;
        container.ZIndex = 4096;
        container.ZAsRelative = false;
        parent.AddChild(container);

        string damageText = damage.ToString();
        float totalWidth = damageText.Length * DamageNumCharWidth;
        float startX = -totalWidth / 2f;

        for (int i = 0; i < damageText.Length; i++)
        {
            char c = damageText[i];
            if (!char.IsDigit(c)) continue;
            int digit = c - '0';

            var atlas = new AtlasTexture();
            atlas.Atlas = _cachedDamageNumAtlas;
            // Region x 使用字符起始位置间隔(23px)，width/height 使用实际字符尺寸(22x29)
            atlas.Region = new Rect2(digit * DamageNumCharStep, 0, DamageNumCharWidth, DamageNumCharHeight);

            var sprite = new Sprite2D();
            sprite.Texture = atlas;
            // sprite 位置使用 xadvance(22px) 作为间隔，保持居中
            sprite.Position = new Vector2(startX + i * DamageNumCharWidth + DamageNumCharWidth / 2f, 0);
            sprite.Centered = true;
            container.AddChild(sprite);
        }

        // 动画：放大 → 上浮 → 淡出
        container.Scale = Vector2.One;
        var tween = container.CreateTween();
        tween.TweenProperty(container, "scale", new Vector2(1.8f, 1.8f), 0.2f)
            .SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Back);
        tween.Parallel().TweenProperty(container, "position:y", container.Position.Y - 60f, 0.8f)
            .SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Quad);
        tween.TweenProperty(container, "modulate:a", 0f, 0.4f)
            .SetEase(Tween.EaseType.In);
        tween.Finished += () =>
        {
            if (container != null && GodotObject.IsInstanceValid(container))
                container.QueueFree();
        };
    }

    private static async Task PlayCutinStage6Async(Node2D cutinRoot)
    {
        if (cutinRoot == null || !GodotObject.IsInstanceValid(cutinRoot)) return;

        var stage6Suffixes = new[] { "04_3", "04_2_2", "04_2", "04_1" };
        var childMap = BuildCutinChildMap(cutinRoot);

        var stageNodes = new List<Node>();
        foreach (var suffix in stage6Suffixes)
        {
            if (childMap.TryGetValue(suffix, out var node) && GodotObject.IsInstanceValid(node))
            {
                stageNodes.Add(node);
            }
        }

        for (int j = 0; j < stageNodes.Count; j++)
        {
            var node = stageNodes[j];
            if (node is CanvasItem canvasItem)
            {
                canvasItem.Visible = true;
            }

            if (node.GetParent() != null)
            {
                node.GetParent().MoveChild(node, j);
            }

            PlayVfxChildAnimation(node);
        }

        GD.Print($"[UxTimeline] Cutin stage 6/6 playing (04_1+04_2+04_2_2+04_3), duration=2.567s");

        await Task.Delay(2567);

        foreach (var suffix in stage6Suffixes)
        {
            if (childMap.TryGetValue(suffix, out var node) && GodotObject.IsInstanceValid(node))
            {
                if (node is CanvasItem canvasItem)
                {
                    canvasItem.Visible = false;
                }
            }
        }
    }

    private static Dictionary<string, Node> BuildCutinChildMap(Node2D cutinRoot)
    {
        var childMap = new Dictionary<string, Node>();
        foreach (var child in cutinRoot.GetChildren())
        {
            var name = child.Name.ToString();
            if (name.StartsWith(CutinPrefix))
            {
                var suffix = name.Substring(CutinPrefix.Length);
                childMap[suffix] = child;
            }
        }
        return childMap;
    }

    private static void HideCutinStages1To5(Node2D cutinRoot, Dictionary<string, Node> childMap)
    {
        var stages1To5Suffixes = new[] { "01", "02_1", "02_2", "03_1", "03_2", "03_3", "05_1_1", "05_1_2", "05_2_1", "05_2_2", "05_2_3", "05_2_4", "05_3", "05_4", "05_5_1", "05_5_2", "05_5_3" };

        foreach (var suffix in stages1To5Suffixes)
        {
            if (childMap.TryGetValue(suffix, out var node) && GodotObject.IsInstanceValid(node))
            {
                if (node is CanvasItem canvasItem)
                {
                    canvasItem.Visible = false;
                }
            }
        }
    }

    #endregion

    #region Helper Methods

    private static Node2D? GetSpineSprite(NCreature creature)
    {
        try
        {
            var bodyProp = creature.Visuals?.GetType().GetProperty("Body",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (bodyProp != null)
            {
                var body = bodyProp.GetValue(creature.Visuals) as Node2D;
                if (body != null && GodotObject.IsInstanceValid(body))
                    return body;
            }
        }
        catch { }

        try
        {
            if (creature.Visuals != null && GodotObject.IsInstanceValid(creature.Visuals))
                return creature.Visuals;
        }
        catch { }

        return null;
    }

    private static Vector2 GetVfxSpawnPosition(NCreature creatureNode)
    {
        try
        {
            if (creatureNode.Visuals != null)
            {
                var centerPos = creatureNode.Visuals.GetNodeOrNull("CenterPos") as Marker2D;
                if (centerPos != null && GodotObject.IsInstanceValid(centerPos))
                {
                    return centerPos.GlobalPosition;
                }
            }
        }
        catch { }

        return creatureNode.GlobalPosition;
    }

    private static Vector2 GetVfxLocalPosition(NCreature creatureNode)
    {
        try
        {
            var talkPos = creatureNode.GetNodeOrNull("TalkPos") as Marker2D;
            if (talkPos != null && GodotObject.IsInstanceValid(talkPos))
            {
                if (creatureNode.Visuals != null && GodotObject.IsInstanceValid(creatureNode.Visuals))
                {
                    return creatureNode.Visuals.ToLocal(talkPos.GlobalPosition);
                }
                return talkPos.Position;
            }
        }
        catch { }

        try
        {
            if (creatureNode.Visuals != null)
            {
                var centerPos = creatureNode.Visuals.GetNodeOrNull("CenterPos") as Marker2D;
                if (centerPos != null && GodotObject.IsInstanceValid(centerPos))
                {
                    return centerPos.Position;
                }
            }
        }
        catch { }

        return Vector2.Zero;
    }

    private static Vector2 GetTargetPositionDynamic(NCombatRoom room, Creature? targetCreature)
    {
        if (targetCreature == null) return Vector2.Zero;

        var targetNode = room.GetCreatureNode(targetCreature);
        if (targetNode == null) return Vector2.Zero;

        if (targetNode.Visuals != null)
        {
            var centerPosFromVisuals = targetNode.Visuals.GetNodeOrNull("CenterPos") as Marker2D;
            if (centerPosFromVisuals != null && GodotObject.IsInstanceValid(centerPosFromVisuals))
            {
                return centerPosFromVisuals.GlobalPosition;
            }
        }

        var centerPos = targetNode.GetNodeOrNull("CenterPos") as Marker2D;
        if (centerPos != null && GodotObject.IsInstanceValid(centerPos))
        {
            return centerPos.GlobalPosition;
        }

        if (targetNode.Visuals != null && GodotObject.IsInstanceValid(targetNode.Visuals))
            return targetNode.Visuals.GlobalPosition;

        return targetNode.GlobalPosition;
    }

    private static Control? GetShakeTarget(NCombatRoom room)
    {
        try
        {
            var sceneContainer = room.GetNodeOrNull<Control>("%CombatSceneContainer");
            if (sceneContainer != null && GodotObject.IsInstanceValid(sceneContainer))
                return sceneContainer;

            var fallback = room.GetNodeOrNull<Control>("SceneContainer");
            if (fallback != null && GodotObject.IsInstanceValid(fallback))
                return fallback;

            foreach (var child in room.GetChildren())
            {
                if (child is Control ctrl && ctrl.Name.ToString().Contains("SceneContainer") && GodotObject.IsInstanceValid(ctrl))
                    return ctrl;
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[UxTimeline] GetShakeTarget error: {ex.Message}");
        }

        return null;
    }

    private static Node2D? SpawnUxAttackVfx(Control container, Vector2 globalPosition, ref PackedScene? cachedScene)
    {
        if (cachedScene == null)
        {
            cachedScene = ResourceLoader.Load<PackedScene>(VfxUxAttack, cacheMode: ResourceLoader.CacheMode.Reuse);
            if (cachedScene == null)
            {
                GD.PushError($"[UxTimeline] Failed to load VFX: {VfxUxAttack}");
                return null;
            }
        }

        var instance = cachedScene.Instantiate<Node2D>();
        if (instance == null) return null;

        // Respect tscn Position offset if explicitly set (X>1, Y>1)
        var tscnOffset = instance.Position;
        if (tscnOffset.X > 1f && tscnOffset.Y > 1f)
        {
            globalPosition += tscnOffset;
        }
        instance.GlobalPosition = globalPosition;
        container.AddChild(instance);

        GD.Print($"[UxTimeline] SpawnUxAttackVfx: name={instance.Name}, globalPos={globalPosition}, actualGlobalPos={instance.GlobalPosition}, instancePos={instance.Position}, containerGlobal={container.GlobalPosition}, containerPos={container.Position}");

        foreach (var child in instance.GetChildren())
        {
            if (child is CanvasItem canvasItem)
            {
                canvasItem.Visible = false;
            }

            if (child.GetClass() == "SpineSprite")
            {
                try
                {
                    var mega = new MegaSprite(child);
                    var skeleton = mega.GetSkeleton();
                    if (skeleton != null)
                    {
                        var animState = mega.GetAnimationState();
                        animState.Update(0f);
                        animState.Apply(skeleton);

                        try
                        {
                            var rootBoneProp = skeleton.GetType().GetProperty("RootBone");
                            if (rootBoneProp != null)
                            {
                                var rootBone = rootBoneProp.GetValue(skeleton);
                                if (rootBone != null)
                                {
                                    var xProp = rootBone.GetType().GetProperty("X");
                                    var yProp = rootBone.GetType().GetProperty("Y");
                                    var wxProp = rootBone.GetType().GetProperty("WorldX");
                                    var wyProp = rootBone.GetType().GetProperty("WorldY");
                                    GD.Print($"[UxTimeline] SpineSprite '{child.Name}' rootBone: x={xProp?.GetValue(rootBone)}, y={yProp?.GetValue(rootBone)}, worldX={wxProp?.GetValue(rootBone)}, worldY={wyProp?.GetValue(rootBone)}");
                                }
                            }
                            else
                            {
                                GD.Print($"[UxTimeline] SpineSprite '{child.Name}': RootBone property not found on {skeleton.GetType().Name}");
                            }
                        }
                        catch (Exception diagEx)
                        {
                            GD.PrintErr($"[UxTimeline] SpineSprite '{child.Name}' rootBone diagnostic error: {diagEx.Message}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    GD.PrintErr($"[UxTimeline] SpineSprite init error for '{child.Name}': {ex.Message}");
                }
            }

            var animPlayer = child.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
            if (animPlayer != null)
            {
                animPlayer.Stop();
            }
        }

        ApplyZIndex(instance, UxAttackSelfGlowZIndex);
        return instance;
    }

    private static Node2D? SpawnUxAttackVfxOnCharacter(Node2D characterVisuals, Vector2 localPosition, ref PackedScene? cachedScene)
    {
        if (cachedScene == null)
        {
            cachedScene = ResourceLoader.Load<PackedScene>(VfxUxAttack, cacheMode: ResourceLoader.CacheMode.Reuse);
            if (cachedScene == null)
            {
                GD.PushError($"[UxTimeline] Failed to load VFX: {VfxUxAttack}");
                return null;
            }
        }

        var instance = cachedScene.Instantiate<Node2D>();
        if (instance == null) return null;

        instance.Position = localPosition;
        characterVisuals.AddChild(instance);

        GD.Print($"[UxTimeline] SpawnUxAttackVfxOnCharacter: name={instance.Name}, localPos={localPosition}, actualPos={instance.Position}, parentGlobal={characterVisuals.GlobalPosition}");

        foreach (var child in instance.GetChildren())
        {
            if (child is CanvasItem canvasItem)
            {
                canvasItem.Visible = false;
            }

            if (child.Name.ToString() == "chizuru_1060_ux_attack_01_glow" && child is CanvasItem glowItem)
            {
                glowItem.ZIndex = 1;
                glowItem.ZAsRelative = true;
            }

            if (child.GetClass() == "SpineSprite")
            {
                try
                {
                    var mega = new MegaSprite(child);
                    var skeleton = mega.GetSkeleton();
                    if (skeleton != null)
                    {
                        var animState = mega.GetAnimationState();
                        animState.Update(0f);
                        animState.Apply(skeleton);
                    }
                }
                catch (Exception ex)
                {
                    GD.PrintErr($"[UxTimeline] SpineSprite init error for '{child.Name}': {ex.Message}");
                }
            }

            var animPlayer = child.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
            if (animPlayer != null)
            {
                animPlayer.Stop();
            }
        }

        return instance;
    }

    private static Node? SpawnParticleVfx(Control container, string vfxPath, ref PackedScene? cachedScene, Vector2 globalPosition)
    {
        if (cachedScene == null)
        {
            cachedScene = ResourceLoader.Load<PackedScene>(vfxPath, cacheMode: ResourceLoader.CacheMode.Reuse);
        }
        if (cachedScene == null) return null;

        var instance = cachedScene.Instantiate();
        if (instance == null) return null;

        if (instance is Node2D node2d)
        {
            node2d.GlobalPosition = globalPosition;
        }
        container.AddChild(instance);

        TriggerParticleVfx(instance);
        return instance;
    }

    private static async Task DelayedSpawnParticleVfx(
        Control container, string vfxPath, Vector2 globalPosition, int delayMs)
    {
        await Task.Delay(delayMs);

        if (container == null || !GodotObject.IsInstanceValid(container)) return;

        var scene = ResourceLoader.Load<PackedScene>(vfxPath, cacheMode: ResourceLoader.CacheMode.Reuse);
        if (scene == null) return;

        var instance = scene.Instantiate();
        if (instance == null) return;

        if (instance is Node2D delayedNode2d)
        {
            delayedNode2d.GlobalPosition = globalPosition;
        }
        container.AddChild(instance);

        TriggerParticleVfx(instance);
    }

    private static void ShowVfxPhase(Node2D root, string prefix, string? excludeChild = null, string? onlyChild = null)
    {
        if (root == null || !GodotObject.IsInstanceValid(root)) return;

        foreach (var child in root.GetChildren())
        {
            if (child is not CanvasItem canvasItem) continue;

            if (child.Name.ToString().StartsWith(prefix))
            {
                if (onlyChild != null && child.Name.ToString() != onlyChild)
                {
                    canvasItem.Visible = false;
                    continue;
                }
                if (excludeChild != null && child.Name.ToString() == excludeChild)
                {
                    canvasItem.Visible = false;
                    continue;
                }
                canvasItem.Visible = true;
                PlayVfxChildAnimation(child);
            }
        }
    }

    private static void HideVfxPhase(Node2D root, string prefix)
    {
        if (root == null || !GodotObject.IsInstanceValid(root)) return;

        foreach (var child in root.GetChildren())
        {
            if (child is not CanvasItem canvasItem) continue;

            if (child.Name.ToString().StartsWith(prefix))
            {
                canvasItem.Visible = false;
            }
        }
    }

    private static void PlaySpecial03_2b3Animation(Node2D root)
    {
        if (root == null || !GodotObject.IsInstanceValid(root)) return;

        foreach (var child in root.GetChildren())
        {
            var childName = child.Name.ToString();
            if (childName.StartsWith(Vfx03Prefix) && childName.Contains("2b3"))
            {
                PlayVfxChildAnimation(child);
            }
        }
    }

    private static async Task DelayedShowVfxGlowAsync(Node2D root)
    {
        await Task.Delay(600);
        if (root != null && GodotObject.IsInstanceValid(root))
        {
            ShowVfxPhase(root, Vfx01Prefix, onlyChild: "chizuru_1060_ux_attack_01_glow");
            GD.Print("[UxTimeline] VFX 01(glow) now visible (600ms delay per slot timeline)");
        }
    }

    private static async Task PlayVfx03PhasesAsync(Node2D root, Control uxVfxContainer, Node2D? targetSpine)
    {
        if (root == null || !GodotObject.IsInstanceValid(root)) return;

        var phase1Names = new[] { "chizuru_1060_ux_attack_03_1", "chizuru_1060_ux_attack_04" };
        var phase2Names = new[] { "chizuru_1060_ux_attack_03_2b1_1", "chizuru_1060_ux_attack_03_2b2", "chizuru_1060_ux_attack_03_2b3", "chizuru_1060_ux_attack_03_2f" };
        var phase3Names = new[] { "chizuru_1060_ux_attack_03_2b1_2" };

        var childMap = new Dictionary<string, CanvasItem>();
        foreach (var child in root.GetChildren())
        {
            if (child is CanvasItem ci)
            {
                childMap[child.Name.ToString()] = ci;
                ci.Visible = false;
            }
        }

        foreach (var name in phase1Names.Concat(phase2Names).Concat(phase3Names))
        {
            if (childMap.TryGetValue(name, out var ci))
            {
                PlayVfxChildAnimation(ci);
            }
        }

        foreach (var name in phase1Names)
        {
            if (childMap.TryGetValue(name, out var ci))
            {
                ci.Visible = true;
            }
        }
        GD.Print("[UxTimeline] VFX03 phase1: 03_1 + 04 visible (0~300ms/533ms)");

        await Task.Delay(267);

        foreach (var name in phase2Names)
        {
            if (childMap.TryGetValue(name, out var ci))
            {
                ci.Visible = true;
            }
        }
        // Show target enemy when chizuru_1060_ux_attack_03_2b1_1 starts playing
        if (targetSpine != null && GodotObject.IsInstanceValid(targetSpine))
        {
            targetSpine.Visible = true;
        }
        GD.Print("[UxTimeline] VFX03 phase2: 03_2b1_1 + 2b2 + 2b3 + 2f visible, target shown (267ms~)");

        _ = DelayedSpawnParticleVfx(uxVfxContainer, VfxUxAttack03Pati, Vector2.Zero, 0);

        await Task.Delay(1433);

        foreach (var name in phase2Names)
        {
            if (childMap.TryGetValue(name, out var ci))
            {
                ci.Visible = false;
            }
        }
        GD.Print("[UxTimeline] VFX03 phase2->3: hiding 2b1_1/2b2/2b3/2f, showing 2b1_2 (1700ms)");

        foreach (var name in phase3Names)
        {
            if (childMap.TryGetValue(name, out var ci))
            {
                ci.Visible = true;
            }
        }

        await Task.Delay(267);

        foreach (var name in phase3Names)
        {
            if (childMap.TryGetValue(name, out var ci))
            {
                ci.Visible = false;
            }
        }
        foreach (var name in phase2Names)
        {
            if (childMap.TryGetValue(name, out var ci))
            {
                ci.Visible = true;
            }
        }
        GD.Print("[UxTimeline] VFX03 phase4: 2b1_1/2b2/2b3/2f re-visible (1967ms~)");
    }

    private static void TriggerParticleVfx(Node? vfxNode)
    {
        if (vfxNode == null) return;

        var particles = vfxNode.GetChildren().OfType<GpuParticles2D>();
        foreach (var particle in particles)
        {
            particle.Restart();
            particle.Emitting = true;
        }
    }

    private static void PlayVfxChildAnimation(Node child)
    {
        if (child == null || !GodotObject.IsInstanceValid(child)) return;

        if (child.GetClass() == "SpineSprite")
        {
            try
            {
                var mega = new MegaSprite(child);
                var animState = mega.GetAnimationState();
                if (mega.HasAnimation("animation"))
                {
                    animState.SetAnimation("animation", loop: false);
                }
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[UxTimeline] SpineSprite play failed on '{child.Name}': {ex.Message}");
            }
        }
        else
        {
            var animPlayer = child.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
            if (animPlayer != null)
            {
                if (animPlayer.HasAnimation("animations/animation"))
                {
                    animPlayer.Play("animations/animation");
                }
                else if (animPlayer.HasAnimation("animation"))
                {
                    animPlayer.Play("animation");
                }
            }
        }
    }

    #endregion
}
