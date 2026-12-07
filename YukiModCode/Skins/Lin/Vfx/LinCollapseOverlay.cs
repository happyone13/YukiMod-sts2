using Godot;
using lin.Audio;
using lin.Characters;
using lin.Settings;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using STS2RitsuLib;

namespace lin.Vfx;

internal static class LinCollapseOverlay
{
    private const string LayerName = "LinCollapseLayer";
    private const string Images = $"{Entry.ResPath}/images/collapse";
    private const string Effects = $"{Entry.ResPath}/scenes/vfx/czn_1018/collapse";
    private const double HandoffSeconds = 0.35;
    private const double EffectSeconds = 2.05;
    private const double FadeSeconds = 0.35;
    // 1018.srue dazzlement composition; HD illustration pixels are halved.
    private const float FirstIllustrationScale = 1.65f * 0.5f;
    private const float SecondIllustrationScale = 1.5f * 0.5f;
    private const float IllustrationY = 98.08f; // cha_node settled position, with Cocos Y flipped.

    internal static void OnCreatureDied(CreatureDiedEvent evt)
    {
        if (evt.WasRemovalPrevented || evt.CombatState == null ||
            !evt.Creature.IsPlayer || !LocalContext.IsMe(evt.Creature) ||
            NCombatRoom.Instance is not { } room ||
            room.GetCreatureNode(evt.Creature)?.Visuals is not LinCreatureVisuals ||
            room.HasNode(LayerName))
        {
            return;
        }

        try
        {
            var settings = LinVisualSettings.Read();
            if (settings.CollapseEnabled)
            {
                int illustration = settings.CollapseRandom ? Random.Shared.Next(1, 3) : settings.CollapseIllustration;
                Show(room, illustration);
            }
        }
        catch (Exception error)
        {
            Entry.Logger.Warn($"Lin collapse visual failed: {error.Message}");
        }
    }

    private static void Show(NCombatRoom room, int illustration)
    {
        string portraitFile = illustration == 2 ? "collapse_1018_02.png" : "collapse_1018_01.png";
        var portraitTexture = ResourceLoader.Load<Texture2D>($"{Images}/{portraitFile}");
        var titleTexture = ResourceLoader.Load<Texture2D>($"{Images}/collapse_text_dazzlement.png");
        var impulse = LinPresentationWarmup.Get<PackedScene>($"{Effects}/screen_fx_collapse_impulse.tscn");
        var dazzlement = LinPresentationWarmup.Get<PackedScene>($"{Effects}/ui_collapse_screen_eff_dazzlement.tscn");
        if (portraitTexture == null || titleTexture == null || impulse == null || dazzlement == null)
        {
            Entry.Logger.Warn("Lin collapse visual resources failed to load.");
            return;
        }

        var layer = new CanvasLayer { Name = LayerName, Layer = 4130, ProcessMode = Node.ProcessModeEnum.Always };
        room.AddChild(layer);
        var root = new Control
        {
            Name = "Presentation",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Modulate = new Color(1, 1, 1, 0),
            Visible = false,
        };
        layer.AddChild(root);
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var backdrop = new ColorRect
        {
            Name = "Backdrop",
            Color = new Color(0.015f, 0f, 0.005f, 0.98f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ZIndex = -100,
        };
        root.AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var stage = new Node2D { Name = "Stage" };
        root.AddChild(stage);
        void FitStage()
        {
            stage.Position = root.Size * 0.5f;
            stage.Scale = Vector2.One * Mathf.Min(root.Size.X / 1280f, root.Size.Y / 720f);
        }
        root.Resized += FitStage;
        FitStage();

        var portrait = new Sprite2D { Name = "Illustration", Texture = portraitTexture, ZIndex = 5 };
        var title = new Sprite2D { Name = "DazzlementTitle", Texture = titleTexture, ZIndex = 7, Visible = false };
        stage.AddChild(portrait);
        stage.AddChild(title);

        void FreeWhenSilent()
        {
            if ((!GodotObject.IsInstanceValid(root) || root.IsQueuedForDeletion()) &&
                !layer.GetChildren().OfType<AudioStreamPlayer>().Any(player => player.Playing))
                layer.QueueFree();
        }

        var timeline = root.CreateTween();
        timeline.TweenInterval(HandoffSeconds);
        timeline.TweenCallback(Callable.From(() =>
        {
            root.Show();
            stage.AddChild(impulse.Instantiate<Node2D>());
            stage.AddChild(dazzlement.Instantiate<Node2D>());
            PlayIllustration(portrait, illustration == 2 ? SecondIllustrationScale : FirstIllustrationScale);
            PlayTitle(title);
            LinAudio.Effect(layer, "se_1018_collapse");
            LinAudio.Common(layer, "screen_fx_collapse_impulse");
            foreach (var player in layer.GetChildren().OfType<AudioStreamPlayer>())
                player.Finished += FreeWhenSilent;
        }));
        timeline.TweenInterval(EffectSeconds);
        timeline.Parallel().TweenProperty(root, "modulate:a", 1f, 0.10)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
        timeline.TweenProperty(root, "modulate:a", 0f, FadeSeconds)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.In);
        timeline.TweenCallback(Callable.From(() =>
        {
            // Both clips can outlast the picture; the room still owns their lifetime.
            root.QueueFree();
            FreeWhenSilent();
        }));
    }

    private static void PlayIllustration(Sprite2D portrait, float scale)
    {
        // Preserve the first variant's settled top edge for the taller second illustration.
        var y = IllustrationY + (portrait.Texture.GetHeight() * scale - 1096f * FirstIllustrationScale) * 0.5f;
        portrait.Position = new Vector2(0f, y + 46f);
        portrait.Scale = Vector2.One * (scale * 1.34f);
        portrait.RotationDegrees = -1.2f;
        var motion = portrait.CreateTween();
        motion.TweenProperty(portrait, "position", new Vector2(0f, y - 8f), 0.34)
            .SetTrans(Tween.TransitionType.Quart).SetEase(Tween.EaseType.Out);
        motion.Parallel().TweenProperty(portrait, "scale", Vector2.One * scale, 0.42)
            .SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.Out);
        motion.Parallel().TweenProperty(portrait, "rotation_degrees", 0f, 0.42)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
        motion.TweenProperty(portrait, "position", new Vector2(-14f, y), 0.58)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        motion.Parallel().TweenProperty(portrait, "scale", Vector2.One * (scale * 1.025f), 0.58)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        motion.TweenProperty(portrait, "position", new Vector2(0f, y), 0.72)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        motion.Parallel().TweenProperty(portrait, "scale", Vector2.One * scale, 0.72)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
    }

    private static void PlayTitle(Sprite2D title)
    {
        // CFX font_node keys at 0.300, 0.5333, 1.800 and 2.000 s (Cocos Y is up).
        title.Position = new Vector2(-545.01f, 241.92f);
        title.Modulate = new Color(1, 1, 1, 0);
        var motion = title.CreateTween();
        motion.TweenInterval(0.30);
        motion.TweenCallback(Callable.From(title.Show));
        motion.TweenProperty(title, "position:x", -450.5f, 0.2333)
            .SetCustomInterpolator(Callable.From<float, float>(TitleEntranceEase));
        motion.Parallel().TweenProperty(title, "modulate:a", 1f, 0.2333);
        motion.TweenProperty(title, "position:x", -431.66f, 1.2667);
        motion.TweenProperty(title, "position:x", -157.78f, 0.20);
        motion.Parallel().TweenProperty(title, "modulate:a", 0f, 0.20);
        motion.TweenCallback(Callable.From(title.Hide));
    }

    private static float TitleEntranceEase(float progress)
    {
        // Invert the time component of the authored Spine Bezier before sampling its value.
        float low = 0f, high = 1f;
        for (var i = 0; i < 14; i++)
        {
            float mid = (low + high) * 0.5f;
            if (Bezier(mid, 0.104f, 0.318001f) < progress)
                low = mid;
            else
                high = mid;
        }
        return Bezier((low + high) * 0.5f, 0.799996f, 0.97999f);
    }

    private static float Bezier(float t, float first, float second) =>
        3f * (1f - t) * t * ((1f - t) * first + t * second) + t * t * t;
}
