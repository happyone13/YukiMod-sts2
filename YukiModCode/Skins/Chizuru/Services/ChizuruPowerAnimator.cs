using chizuruCharacter.chizuruCharacterCode.Settings;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace chizuruCharacter.chizuruCharacterCode.Services;

/// <summary>
/// 千鹤角色 Power 卡牌 VFX + SFX + Spine 动画时间轴控制器
///
/// 时间轴：
/// 一阶段（0.47s）：
///   - Spine: u3_buff_ready
///   - 语音：power/ 文件夹随机一个（异步）
///   - VFX: u3_buff_ready_f + u3_buff_ready_b（同步播放）
///   - SFX: power_1.wav（u3_buff_ready 开始 0.29s 后）
///
/// 二阶段（~1.41s）：
///   - Spine: u3_buff_play
///   - VFX: u3_buff_play_f + u3_buff_play_b（同步播放）
///   - VFX: u3_buff_play_inner（u3_buff_play_f 开始 0.40s 后播放，持续 0.61s）
///   - 人物身体变金黄 + 屏幕闪烁一次金黄色（与 inner 同时开始）
///
/// 三阶段：
///   - Spine: b_idle(loop)（带 0.20s mix 过渡）
///   - 人物身体颜色恢复
/// </summary>
public static class ChizuruPowerAnimator
{
    // VFX 场景路径
    private const string VfxU3BuffReadyF = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_u3_buff_ready_f/chizuru_1060_u3_buff_ready_f.tscn";
    private const string VfxU3BuffReadyB = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_u3_buff_ready_b/chizuru_1060_u3_buff_ready_b.tscn";
    private const string VfxU3BuffPlayF = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_u3_buff_play_f/chizuru_1060_u3_buff_play_f.tscn";
    private const string VfxU3BuffPlayB = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_u3_buff_play_b/chizuru_1060_u3_buff_play_b.tscn";
    private const string VfxU3BuffPlayInner = "res://YukiMod/skins/chizuru/scenes/vfx/buff/chizuru_1060_u3_buff_play_inner/chizuru_1060_u3_buff_play_inner.tscn";

    // SFX 路径
    private const string SfxPowerPath = "res://YukiMod/skins/chizuru/audio/voices/sfx/power/power_1.wav";

    // 屏幕闪光资源
    private const string ScreenFlashTexturePath = "res://YukiMod/skins/chizuru/images/vfx/screenflash.png";

    // 动画时长 (秒) —— 基于 VFX 实际长度
    private const float U3BuffReadyDuration = 0.47f;   // u3_buff_ready VFX 时长
    private const float SfxDelay = 0.1f;              // SFX 在 u3_buff_ready 开始后的延迟
    private const float U3BuffPlayDuration = 0.77f;    // u3_buff_play VFX 时长
    private const float InnerVfxDelay = 0.30f;         // inner VFX 在 u3_buff_play_f 开始后的延迟
    private const float InnerVfxDuration = 0.61f;      // inner VFX 完整播放时长
    private const float InnerVfxYOffset = -52f;        // inner VFX Y 轴上移量（贴近人物模型中间）
    private const float ScreenFlashDelay = 0.20f;      // 屏幕闪烁在 u3_buff_play 开始后的延迟（提前到 play_f/b 播放 0.2s 后）
    private const float BIdleMixDuration = 0.10f;      // u3_buff_play → b_idle 的过渡时间

    // 金黄特效参数
    private static readonly Color GoldenBodyTint = new(1.4f, 1.2f, 0.4f);  // 人物身体金黄色
    private static readonly Color GoldenScreenFlash = new(1.0f, 0.85f, 0.3f); // 屏幕闪光金黄色
    private const float GoldenEffectExtraDuration = 0.40f; // inner 播放完毕后金黄特效额外持续时间
    private const float ScreenFlashFadeIn = 0.12f;
    private const float ScreenFlashDuration = 0.7f;

    // 缓存
    private static PackedScene? _cachedReadyF;
    private static PackedScene? _cachedReadyB;
    private static PackedScene? _cachedPlayF;
    private static PackedScene? _cachedPlayB;
    private static PackedScene? _cachedPlayInner;

    internal static void ClearCachedAssets()
    {
        _cachedReadyF = null;
        _cachedReadyB = null;
        _cachedPlayF = null;
        _cachedPlayB = null;
        _cachedPlayInner = null;
    }

    /// <summary>
    /// 播放 Power 卡牌动画时间轴。
    /// 适用于千鹤角色打出任何 Power 卡牌（原版 + 千鹤专属）。
    /// </summary>
    public static async Task PlayPowerTimelineAsync(NCreature casterNode)
    {
        // 等待任何正在播放的攻击/Skill动画结束，避免 Spine 动画冲突
        var action = await ChizuruAnimationCoordinator.BeginAsync(casterNode, ChizuruAnimationCoordinator.AnimationType.Skill);
        if (action == null) return;

        var room = NCombatRoom.Instance;
        if (room == null)
        {
            action.End();
            return;
        }

        var powerVfxEnabled = ChizuruVfxSettings.IsPowerVfxEnabled;
        var casterPos = casterNode.GlobalPosition;
        Node? readyF = null;
        Node? readyB = null;
        Node? playF = null;
        Node? playB = null;
        Node? playInner = null;
        Color? originalBodyColor = null;

        try
        {
            // === 阶段 1: u3_buff_ready + 语音 + ready VFX + SFX ===
            _ = ChizuruAudioService.TryPlayPowerVoiceAsync();

            PlaySpineAnimation(casterNode, "u3_buff_ready", loop: false);

            if (powerVfxEnabled)
            {
                readyF = SpawnVfx(room, VfxU3BuffReadyF, ref _cachedReadyF, casterPos);
                readyB = SpawnVfx(room, VfxU3BuffReadyB, ref _cachedReadyB, casterPos);
                PlayVfxAnimation(readyF, "animations/animation");
                PlayVfxAnimation(readyB, "animations/animation");
            }

            // SFX 在 0.29s 后播放
            await Task.Delay((int)(SfxDelay * 1000));
            if (!action.IsCurrent) return;
            ChizuruAudioService.TryPlaySfx(SfxPowerPath);

            // 等待 u3_buff_ready 剩余时间
            var readyRemaining = U3BuffReadyDuration - SfxDelay;
            if (readyRemaining > 0)
            {
                await Task.Delay((int)(readyRemaining * 1000));
                if (!action.IsCurrent) return;
            }

            // 清理 ready VFX
            if (powerVfxEnabled)
            {
                QueueFreeVfx(readyF);
                QueueFreeVfx(readyB);
                readyF = readyB = null;
            }

            // === 阶段 2: u3_buff_play + play VFX + inner VFX + 金黄特效 ===
            PlaySpineAnimation(casterNode, "u3_buff_play", loop: false);

            if (powerVfxEnabled)
            {
                playF = SpawnVfx(room, VfxU3BuffPlayF, ref _cachedPlayF, casterPos);
                playB = SpawnVfx(room, VfxU3BuffPlayB, ref _cachedPlayB, casterPos);
                PlayVfxAnimation(playF, "animations/animation");
                PlayVfxAnimation(playB, "animations/animation");

                // 屏幕闪烁在 u3_buff_play 开始 0.20s 后启动（提前到 play_f/b 播放 0.2s 后）
                await Task.Delay((int)(ScreenFlashDelay * 1000));
                if (!action.IsCurrent) return;
                PlayScreenFlash(GoldenScreenFlash);

                // 同步启动人物身体金黄染色（与屏幕闪烁同时）
                originalBodyColor = ApplyBodyTint(casterNode, GoldenBodyTint);

                // 继续等待到 inner VFX 开始（0.40s 总计）
                var innerWaitRemaining = InnerVfxDelay - ScreenFlashDelay;
                if (innerWaitRemaining > 0)
                {
                    await Task.Delay((int)(innerWaitRemaining * 1000));
                    if (!action.IsCurrent) return;
                }

                // inner VFX 在 0.40s 后开始（Y 轴上移 32px）
                var innerPos = new Vector2(casterPos.X, casterPos.Y + InnerVfxYOffset);
                playInner = SpawnVfx(room, VfxU3BuffPlayInner, ref _cachedPlayInner, innerPos);
                PlayVfxAnimation(playInner, "animations/animation");

                // 等待 inner VFX 完整播放（0.61s）
                await Task.Delay((int)(InnerVfxDuration * 1000));
                if (!action.IsCurrent) return;

                // inner 播放完毕后，金黄特效再持续 0.40s
                await Task.Delay((int)(GoldenEffectExtraDuration * 1000));
                if (!action.IsCurrent) return;

            }
            else
            {
                // VFX 关闭时，只播放 Spine 动画和 SFX，跳过所有 VFX
                await Task.Delay((int)(U3BuffPlayDuration * 1000));
                if (!action.IsCurrent) return;
            }

            // === 阶段 3: 收尾由 Coordinator 统一管理（b_idle_to_idle + VFX → idle） ===
            // 不再播放 b_idle(loop)，由 EndSkill 触发 Coordinator 的 OffensiveSkill 收尾
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[chizuruCharacter] Power timeline error: {ex.Message}");
        }
        finally
        {
            QueueFreeVfx(readyF);
            QueueFreeVfx(readyB);
            QueueFreeVfx(playF);
            QueueFreeVfx(playB);
            QueueFreeVfx(playInner);
            if (originalBodyColor.HasValue && GodotObject.IsInstanceValid(casterNode) &&
                (action.IsCurrent || ChizuruAnimationCoordinator.Find(casterNode) == null))
                ResetBodyTint(casterNode, originalBodyColor);
            // 标记 Power 动画结束（复用 Skill 锁），触发 OffensiveSkill 收尾
            // Power 收尾 = b_idle_to_idle Spine + VFX → idle loop（与对敌 Skill 一样）
            action.End(ChizuruAnimationCoordinator.FinishingType.OffensiveSkill);
        }
    }

    /// <summary>
    /// 快捷方法：在卡牌 OnPlay 中直接调用。
    /// </summary>
    public static async Task PlayPowerForCard(Creature caster)
    {
        var room = NCombatRoom.Instance;
        if (room == null) return;

        var casterNode = room.GetCreatureNode(caster);
        if (casterNode == null) return;

        await PlayPowerTimelineAsync(casterNode);
    }

    #region 金黄特效

    /// <summary>
    /// 将角色身体染成指定颜色，返回原始颜色。
    /// </summary>
    private static Color? ApplyBodyTint(NCreature casterNode, Color tintColor)
    {
        try
        {
            var body = casterNode.Body;
            if (body == null) return null;

            var original = body.Modulate;
            body.Modulate = tintColor;
            return original;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruPowerAnimator] ApplyBodyTint error: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 恢复角色身体原始颜色。
    /// </summary>
    private static void ResetBodyTint(NCreature casterNode, Color? originalColor)
    {
        try
        {
            var body = casterNode.Body;
            if (body == null) return;

            body.Modulate = originalColor ?? Colors.White;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruPowerAnimator] ResetBodyTint error: {ex.Message}");
        }
    }

    /// <summary>
    /// 播放全屏金黄色闪烁效果。
    /// 参考 Theresa 的 ScreenFlashEffect 实现。
    /// </summary>
    private static void PlayScreenFlash(Color flashColor)
    {
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root == null) return;

            var flash = new PowerScreenFlashEffect(flashColor);
            tree.Root.AddChild(flash);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruPowerAnimator] PlayScreenFlash error: {ex.Message}");
        }
    }

    #endregion

    #region 私有辅助方法

    private static Node? SpawnVfx(Node parent, string path, ref PackedScene? cache, Vector2 position)
    {
        if (cache == null)
        {
            cache = ResourceLoader.Load<PackedScene>(path, cacheMode: ResourceLoader.CacheMode.Reuse);
            if (cache == null)
            {
                GD.PushError($"[ChizuruPowerAnimator] Failed to load VFX: {path}");
                return null;
            }
        }

        var instance = cache.Instantiate();
        if (instance is Node2D node2D)
        {
            node2D.GlobalPosition = position;
        }
        parent.AddChild(instance);
        return instance;
    }

    private static void PlayVfxAnimation(Node? vfxNode, string animPath)
    {
        if (vfxNode == null) return;

        var animPlayer = vfxNode.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
        if (animPlayer != null)
        {
            animPlayer.Play(animPath);
        }
    }

    private static void QueueFreeVfx(Node? vfxNode)
    {
        if (vfxNode != null && GodotObject.IsInstanceValid(vfxNode))
        {
            vfxNode.QueueFree();
        }
    }

    private static void PlaySpineAnimation(NCreature casterNode, string animName, bool loop, float mixDuration = 0f)
    {
        var spineBody = casterNode.Visuals?.SpineBody;
        if (spineBody == null) return;

        var state = spineBody.GetAnimationState();
        state.SetAnimation(animName, loop);
        if (mixDuration > 0f)
        {
            using var trackEntry = state.GetCurrent(0);
            trackEntry?.SetMixDuration(mixDuration);
        }
    }

    #endregion
}

/// <summary>
/// Power 卡牌专用全屏闪烁效果。
/// 参考 Theresa 的 ScreenFlashEffect 设计：
/// - 使用全屏 TextureRect + Add 混合模式
/// - 淡入 → 保持 → 淡出
/// </summary>
public partial class PowerScreenFlashEffect : CanvasLayer
{
    private const float FadeInDuration = 0.12f;
    private const float FlashDuration = 0.7f;
    private float _elapsed;
    private readonly Color _flashColor;
    private TextureRect? _tex;

    public PowerScreenFlashEffect(Color color)
    {
        _flashColor = color;
        Layer = 100;
    }

    public override void _Ready()
    {
        _tex = new TextureRect();
        _tex.Texture = GD.Load<Texture2D>("res://YukiMod/skins/chizuru/images/vfx/screenflash.png");
        _tex.Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
        _tex.StretchMode = TextureRect.StretchModeEnum.Scale;
        _tex.AnchorRight = 1;
        _tex.AnchorBottom = 1;
        _tex.Modulate = _flashColor;
        AddChild(_tex);
    }

    public override void _Process(double delta)
    {
        _elapsed += (float)delta;
        if (_elapsed >= FlashDuration)
        {
            QueueFree();
            return;
        }

        float alpha;
        if (_elapsed < FadeInDuration)
        {
            alpha = _elapsed / FadeInDuration;
        }
        else
        {
            var fadeOut = (_elapsed - FadeInDuration) / (FlashDuration - FadeInDuration);
            alpha = 1f - fadeOut * fadeOut;
        }

        if (_tex != null)
        {
            _tex.Modulate = new Color(_flashColor.R, _flashColor.G, _flashColor.B, alpha);
        }
    }
}
