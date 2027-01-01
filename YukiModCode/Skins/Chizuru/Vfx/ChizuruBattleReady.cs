using cznlib.Warmup;
using System;
using chizuruCharacter.chizuruCharacterCode.Character;
using chizuruCharacter.chizuruCharacterCode.Timeline;
using Godot;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using STS2RitsuLib;
using YukiMod.YukiModCode.Mechanics.Settings;
using YukiMod.YukiModCode.Mechanics.Vfx;

namespace chizuruCharacter.chizuruCharacterCode.Vfx;

/// <summary>
/// 千鹤（CZN 1060）战斗背身立绘（1060_battle_ready.skel）：
/// - 悬停/拖拽手牌时从左侧平滑滑入并播放 b_idle
/// - 出牌时播放 card_attack（攻击牌）或 card_casting（技能/能力牌）
/// - UX 大招/战斗结束/死亡/即时模式下自动收起，复用 YukiMod 背身立绘开关与缩放/偏移设置
/// </summary>
public partial class ChizuruBattleReady : Node2D
{
    internal const string ScenePath = "res://YukiMod/skins/chizuru/scenes/vfx/chizuru_battle_ready.tscn";
    private const float SlideDistance = 300f;
    private const float HoverOutDelaySec = 0.28f;
    private static readonly Vector2 StandbyOffset = new(-470f, 153f);

    private static PackedScene? _cachedScene;

    private NCreature _actor = null!;
    private MegaSprite _portrait = null!;
    private Vector2 _baseStandbyPosition;
    private Vector2 _baseScale = Vector2.One;
    private Tween? _slide;
    private NCardPlay? _selection;
    private bool _hovered;
    private bool _uiFocused;
    private string? _playingCardAnimation;
    private ulong _hideToken;

    private bool HasActiveHold => _selection != null || _hovered || _uiFocused;

    public override void _Ready()
    {
        var portraitNode = GetNodeOrNull<Node2D>("VisualRoot/Portrait") ?? GetNode<Node2D>("Portrait");
        _portrait = new MegaSprite(portraitNode);
        _baseScale = Scale;
        _portrait.GetAnimationState().SetAnimation("b_idle", loop: true);
        Park();
    }

    internal static void Preload()
    {
        if (_cachedScene != null)
            return;

        try
        {
            CznScenePrewarmer.Enqueue(ScenePath, SeedScene);
        }
        catch (Exception ex)
        {
            ChizuruMainFile.Logger.Warn($"[ChizuruBattleReady] Preload failed: {ex.Message}");
        }
    }

    internal static void SeedScene(PackedScene? scene)
    {
        if (scene != null)
            _cachedScene = scene;
    }

    internal static void ClearCache()
    {
        _cachedScene = null;
    }

    internal static void OnCombatStarting(CombatStartingEvent evt)
    {
        if (!IsEnabled())
            return;

        var player = LocalContext.GetMe(evt.RunState);
        if (player == null || !ChizuruSkin.IsActiveFor(player))
            return;

        if (NCombatRoom.Instance?.GetCreatureNode(player.Creature) is { } actor)
        {
            GetOrCreate(actor);
        }
    }

    internal static void OnCombatEnded()
    {
        var ready = FindLive();
        if (ready != null)
        {
            ready._slide?.Kill();
            ready.Park();
        }
    }

    internal static void HideForCinematic()
    {
        var ready = FindLive();
        if (ready != null)
        {
            ready._slide?.Kill();
            ready.Park();
        }
    }

    internal static void NotifyHovered(CardModel? card, bool hovered)
    {
        if (card == null)
            return;

        if (!hovered)
        {
            var existing = FindLive();
            if (existing != null)
            {
                existing._hovered = false;
                existing.ScheduleSlideOutIfIdle();
            }
            return;
        }

        if (!IsEnabled() || UxTimeline.UxTimelineActive || !card.CanPlay())
            return;

        var ready = ForCard(card);
        if (ready == null)
            return;

        ready._hovered = true;
        ready._hideToken++;
        if (ready._playingCardAnimation == null)
        {
            ready.ShowPortrait();
            ready.EnsureIdleAnimation();
        }
    }

    internal static void NotifyUiFocused(CardModel? card, bool focused)
    {
        if (card == null)
            return;

        if (!focused)
        {
            var existing = FindLive();
            if (existing != null)
            {
                existing._uiFocused = false;
                existing.ScheduleSlideOutIfIdle();
            }
            return;
        }

        if (!IsEnabled() || UxTimeline.UxTimelineActive || !card.CanPlay())
            return;

        var ready = ForCard(card);
        if (ready == null)
            return;

        ready._uiFocused = true;
        ready._hideToken++;
        if (ready._playingCardAnimation == null)
        {
            ready.ShowPortrait();
            ready.EnsureIdleAnimation();
        }
    }

    internal static void NotifySelected(NCardPlay selection)
    {
        if (!IsEnabled() || UxTimeline.UxTimelineActive)
            return;

        var card = selection.Holder?.CardModel;
        if (card == null || !card.CanPlay() || selection.IsQueuedForDeletion())
            return;

        var ready = ForCard(card);
        if (ready == null)
            return;

        ready._selection = selection;
        ready._hideToken++;
        if (ready._playingCardAnimation == null)
        {
            ready.ShowPortrait();
            ready.EnsureIdleAnimation();
        }

        selection.Finished += _ => ready.FinishSelection(selection);
    }

    internal static void OnCardPlaying(CardPlayingEvent evt)
    {
        if (!evt.CardPlay.IsFirstInSeries)
            return;

        if (!IsEnabled() || UxTimeline.UxTimelineActive)
        {
            HideForCinematic();
            return;
        }

        var card = evt.CardPlay.Card;
        if (card == null)
            return;

        // 居合（UX）即将进入全屏切屏演出，不播普通出牌背身以免抢画面
        if (card is YukiMod.YukiModCode.Cards.JuHe)
        {
            HideForCinematic();
            return;
        }

        var ready = ForCard(card);
        if (ready == null)
            return;

        string anim = card.Type == CardType.Attack ? "card_attack" : "card_casting";
        ready.PlayCard(anim);
    }

    public override void _Process(double delta)
    {
        if (UxTimeline.UxTimelineActive || !IsEnabled())
        {
            Park();
            return;
        }

        using var track = _portrait.GetAnimationState().GetCurrent(0);
        if (_playingCardAnimation != null && track != null &&
            track.GetAnimationName() == _playingCardAnimation && !track.IsComplete())
        {
            return;
        }

        _playingCardAnimation = null;
        SetProcess(false);

        if (HasActiveHold)
        {
            EnsureIdleAnimation();
        }
        else
        {
            SlideOut();
        }
    }

    private void FinishSelection(NCardPlay selection)
    {
        if (!GodotObject.IsInstanceValid(this) || _selection != selection)
            return;

        _selection = null;
        ScheduleSlideOutIfIdle();
    }

    private void PlayCard(string animation)
    {
        _selection = null;
        _hideToken++;
        ShowPortrait();
        _playingCardAnimation = animation;
        _portrait.GetAnimationState().SetAnimation(animation, loop: false);
        SetProcess(true);
    }

    private void EnsureIdleAnimation()
    {
        using var track = _portrait.GetAnimationState().GetCurrent(0);
        if (track == null || !string.Equals(track.GetAnimationName(), "b_idle", StringComparison.Ordinal))
        {
            _portrait.GetAnimationState().SetAnimation("b_idle", loop: true);
        }
    }

    private Vector2 GetTargetStandbyPosition()
    {
        float offsetX = YukiModSharedSettings.BattleReadyOffsetX;
        float offsetY = YukiModSharedSettings.BattleReadyOffsetY;
        return _baseStandbyPosition + new Vector2(offsetX, -offsetY);
    }

    private void ApplyUserScale()
    {
        float userScale = Mathf.Clamp(YukiModSharedSettings.BattleReadyScale, 0.4f, 2.5f);
        Scale = _baseScale * userScale;
    }

    private void ShowPortrait()
    {
        _slide?.Kill();
        ApplyUserScale();
        Vector2 targetPosition = GetTargetStandbyPosition();
        if (!Visible)
        {
            Position = targetPosition - Vector2.Right * SlideDistance;
            Modulate = new Color(1f, 1f, 1f, 0f);
        }

        ProcessMode = ProcessModeEnum.Inherit;
        Show();
        _slide = CreateTween().SetParallel()
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        _slide.TweenProperty(this, "position", targetPosition, 0.2);
        _slide.TweenProperty(this, "modulate", Colors.White, 0.2);
    }

    private async void ScheduleSlideOutIfIdle()
    {
        if (HasActiveHold || _playingCardAnimation != null)
            return;

        ulong token = ++_hideToken;
        if (GetTree() is not { } tree)
            return;

        await ToSignal(tree.CreateTimer(HoverOutDelaySec), SceneTreeTimer.SignalName.Timeout);
        if (!GodotObject.IsInstanceValid(this) || token != _hideToken)
            return;

        if (!HasActiveHold && _playingCardAnimation == null && Visible)
        {
            SlideOut();
        }
    }

    private void SlideOut()
    {
        _slide?.Kill();
        Vector2 targetPosition = GetTargetStandbyPosition();
        _slide = CreateTween().SetParallel()
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.In);
        _slide.TweenProperty(this, "position", targetPosition - Vector2.Right * SlideDistance, 0.25);
        _slide.TweenProperty(this, "modulate:a", 0f, 0.25);
        _slide.Chain().TweenCallback(Callable.From(Park));
    }

    private void Park()
    {
        ApplyUserScale();
        Position = GetTargetStandbyPosition();
        _selection = null;
        _hovered = false;
        _uiFocused = false;
        _playingCardAnimation = null;
        _hideToken++;
        SetProcess(false);
        Hide();
        ProcessMode = ProcessModeEnum.Disabled;
    }

    private static bool IsEnabled() =>
        YukiModSharedSettings.BattleReadyOverlayEnabled &&
        SaveManager.Instance.PrefsSave.FastMode != FastModeType.Instant;

    private static ChizuruBattleReady? FindLive() =>
        NCombatRoom.Instance?.CombatVfxContainer?.GetNodeOrNull<ChizuruBattleReady>("ChizuruBattleReady");

    private static ChizuruBattleReady? ForCard(CardModel card)
    {
        if (!IsEnabled() || !card.IsMutable ||
            NCombatRoom.Instance == null || !LocalContext.IsMine(card) ||
            CombatManager.Instance.IsOverOrEnding)
        {
            return null;
        }

        var owner = card.Owner;
        if (owner == null || !ChizuruSkin.IsActiveFor(owner))
            return null;

        var actor = NCombatRoom.Instance.GetCreatureNode(owner.Creature);
        return actor is { Entity.IsAlive: true, Visuals: ChizuruCreatureVisuals } ? GetOrCreate(actor) : null;
    }

    private static ChizuruBattleReady? GetOrCreate(NCreature actor)
    {
        if (actor.Visuals is not ChizuruCreatureVisuals ||
            NCombatRoom.Instance?.CombatVfxContainer is not { } container)
        {
            return null;
        }

        if (container.GetNodeOrNull<ChizuruBattleReady>("ChizuruBattleReady") is { } existing)
        {
            existing._actor = actor;
            return existing;
        }

        _cachedScene ??= ResourceLoader.Load<PackedScene>(ScenePath, cacheMode: ResourceLoader.CacheMode.Reuse);
        if (_cachedScene == null)
        {
            ChizuruMainFile.Logger.Warn($"[ChizuruBattleReady] Missing scene: {ScenePath}");
            return null;
        }

        var visual = _cachedScene.Instantiate<Node2D>();
        visual.Name = "VisualRoot";

        var portrait = new ChizuruBattleReady
        {
            Name = "ChizuruBattleReady",
            ZIndex = 4,
        };
        portrait.AddChild(visual);
        portrait._actor = actor;
        portrait._baseStandbyPosition = container.GetGlobalTransform().AffineInverse() *
            (actor.GlobalPosition + StandbyOffset);
        container.AddChild(portrait);
        return portrait;
    }
}
