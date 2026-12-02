using Godot;
using lin.Audio;
using lin.Characters;
using lin.Diagnostics;
using lin.Settings;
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

namespace lin.Vfx;

public partial class LinBattleReady : Node2D
{
	internal const string AimTrigger = "LinBattleReadyAim";
	internal const string LowerTrigger = "LinBattleReadyLower";

	internal const string ScenePath = $"{Entry.ResPath}/scenes/vfx/lin_battle_ready.tscn";
	internal bool IsWarmupCopy { get; set; }
	private const float SlideDistance = 300f;
	private const float UgPortraitScale = 1.2f;
	private static readonly Vector2 StandbyOffset = new(-470f, 153f);

	private NCreature _actor = null!;
	private MegaSprite _portrait = null!;
	private Node2D _idleEffect = null!;
	private Vector2 _standbyPosition;
	private Vector2 _ugPosition;
	private Vector2 _baseScale;
	private Tween? _slide;
	private NCardPlay? _selection;
	private string? _playingCardAnimation;
	private bool _ownsAim;
	private LinUgAttack? _ugOwner;
	private CanvasLayer? _ugCanvas;
	private Node2D? _ugStage;
	private CanvasItem? _originalParent;
	private readonly List<Node2D> _ugEffects = [];

	public override void _Ready()
	{
		if (IsWarmupCopy)
		{
			SetProcess(false);
			return;
		}

		_portrait = new MegaSprite(GetNode<Node2D>("Portrait"));
		_idleEffect = GetNode<Node2D>("Portrait/Pivot/IdleEffect");
		_baseScale = Scale;
		_ugPosition = _standbyPosition;
		_portrait.GetAnimationState().SetAnimation("b_idle", loop: true);
		Park();
	}

	internal static void OnCombatStarting(CombatStartingEvent evt)
	{
		var player = LocalContext.GetMe(evt.RunState);
		if (player != null && NCombatRoom.Instance?.GetCreatureNode(player.Creature) is { } actor)
		{
			LinTrace.Info("battle_ready.combat_start", $"actor={actor.Entity.Name}");
			if (LinVisualSettings.Read().BattleReadyPortraitEnabled)
				GetOrCreate(actor);
		}
	}

	internal static void ApplyPortraitSetting(bool enabled)
	{
		if (!enabled && NCombatRoom.Instance is { } room)
			FindReady(room.CombatVfxContainer)?.HideCardPortrait();
	}

	internal static void OnCombatEnded(CombatEndedEvent _)
	{
		var ready = NCombatRoom.Instance is { } room ? FindReady(room.CombatVfxContainer) : null;
		if (ready != null)
		{
			LinTrace.Info("battle_ready.combat_end", $"node={ready.Name}");
			ready._slide?.Kill();
			ready.Park();
		}
	}

	internal static void OnCardPlaying(CardPlayingEvent evt)
	{
		if (!evt.CardPlay.IsFirstInSeries)
			return;

		if (!LinVisualSettings.Read().BattleReadyPortraitEnabled)
		{
			if (NCombatRoom.Instance is { } room)
				FindReady(room.CombatVfxContainer)?.HideCardPortrait();
			return;
		}

		var card = evt.CardPlay.Card;
		var ready = ForCard(card);
		LinTrace.CardPlayInfo("battle_ready.card_play",
			$"{LinTrace.Card(card)} animation={(card.Type == CardType.Attack ? "card_attack" : "card_casting")}");
		ready?.PlayCard(card.Type == CardType.Attack ? "card_attack" : "card_casting");
	}

	internal static void NotifySelected(NCardPlay selection)
	{
		if (!LinVisualSettings.Read().BattleReadyPortraitEnabled)
			return;

		var card = selection.Holder?.CardModel;
		if (card == null || !card.CanPlay() || selection.IsQueuedForDeletion())
			return;
		LinTrace.CardPlayInfo("battle_ready.card_selected", LinTrace.Card(card));

		var ready = ForCard(card);
		if (ready == null || ready._ugOwner != null || ready._playingCardAnimation != null ||
			ready._actor.Visuals is LinCreatureVisuals { SingleAttack: not null } or LinCreatureVisuals { U1Attack: not null }
				or LinCreatureVisuals { UgAttack: not null } or LinCreatureVisuals { UxAttack: not null } ||
			ready._actor.SpineAnimation.GetCurrentAnimationName() is not ("idle" or "idle_to_b_idle" or "b_idle"))
		{
			return;
		}

		ready._selection = selection;
		ready._actor.SetAnimationTrigger(AimTrigger);
		LinAudio.RandomVoice(ready._actor, "idle", 2, interrupt: false);
		ready._ownsAim = true;
		ready.ShowPortrait();
		ready._portrait.GetAnimationState().SetAnimation("b_idle", loop: true);
		ready._idleEffect.Show();
		ready._idleEffect.Call("play");
		selection.Finished += _ => ready.FinishSelection(selection);
	}

	private static LinBattleReady? ForCard(CardModel card)
	{
		if (!LinVisualSettings.Read().BattleReadyPortraitEnabled || !card.IsMutable ||
			NCombatRoom.Instance == null || !LocalContext.IsMine(card) ||
			CombatManager.Instance.IsOverOrEnding || SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant)
		{
			return null;
		}

		var actor = NCombatRoom.Instance.GetCreatureNode(card.Owner.Creature);
		return actor is { Entity.IsAlive: true } ? GetOrCreate(actor) : null;
	}

	private static LinBattleReady? GetOrCreate(NCreature actor)
	{
		if (actor.Visuals is not LinCreatureVisuals ||
			NCombatRoom.Instance?.CombatVfxContainer is not { } container)
		{
			return null;
		}

		if (FindReady(container) is { } existing)
			return existing;

		var portrait = (LinPresentationWarmup.Get<PackedScene>(ScenePath) ??
			throw new InvalidOperationException($"Missing Lin battle-ready scene: {ScenePath}")).Instantiate<LinBattleReady>();
		portrait._actor = actor;
		// Use the creature layout anchor so the portrait stays on the left during a lunge.
		portrait._standbyPosition = container.GetGlobalTransform().AffineInverse() *
			(actor.GlobalPosition + StandbyOffset);
		container.AddChild(portrait);
		return portrait;
	}

	private static LinBattleReady? FindReady(CanvasItem container) =>
		container.GetNodeOrNull<LinBattleReady>("LinBattleReady") ??
		container.GetNodeOrNull<LinBattleReady>("LinUgStandbyCanvas/StandbyStage/LinBattleReady");

	private void FinishSelection(NCardPlay selection)
	{
		if (_selection != selection)
			return;

		_selection = null;
		LowerAim();
		SlideOut();
	}

	private void HideCardPortrait()
	{
		if (_ugOwner != null)
			return;

		_selection = null;
		_playingCardAnimation = null;
		SetProcess(false);
		LowerAim();
		SlideOut();
	}

	private void PlayCard(string animation)
	{
		if (_ugOwner != null)
			return;

		_selection = null;
		StopIdleEffect();
		ShowPortrait();
		_playingCardAnimation = animation;
		_portrait.GetAnimationState().SetAnimation(animation, loop: false);
		SetProcess(true);
	}

	internal static LinBattleReady ShowUg(NCreature actor, LinUgAttack owner)
	{
		LinTrace.Info("battle_ready.ug_show", $"actor={actor.Entity.Name}");
		var ready = GetOrCreate(actor) ?? throw new InvalidOperationException("Missing UG portrait");
		ready._ugOwner = owner;
		ready._selection = null;
		ready._playingCardAnimation = null;
		ready.SetProcess(false);
		ready.PromoteUgCanvas();
		ready.ShowPortrait();
		return ready;
	}

	private void PromoteUgCanvas()
	{
		_originalParent = (CanvasItem)GetParent();
		_slide?.Kill();
		_ugCanvas = new CanvasLayer { Name = "LinUgStandbyCanvas", Layer = LinUgAttack.ScreenCanvasLayer + 1 };
		_ugStage = new Node2D { Name = "StandbyStage" };
		_originalParent.AddChild(_ugCanvas);
		_ugCanvas.AddChild(_ugStage);
		SyncUgCanvas();
		Reparent(_ugStage, false);
		_ugPosition = UgPosition();
		Scale = _baseScale * UgPortraitScale;
	}

	private Vector2 UgPosition()
	{
		if (_originalParent == null || !GodotObject.IsInstanceValid(_actor))
			return _standbyPosition;

		var actorPosition = _originalParent.GetGlobalTransform().AffineInverse() * _actor.GlobalPosition;
		return _standbyPosition + (actorPosition - _standbyPosition) * (1f - UgPortraitScale);
	}

	internal void SyncUgCanvas()
	{
		if (_ugStage != null && _originalParent != null)
			_ugStage.GlobalTransform = _originalParent.GetGlobalTransformWithCanvas();
	}

	internal void StartUgClip(string animation) =>
		_portrait.GetAnimationState().SetAnimation(animation, loop: false);

	internal bool UgClipComplete(string animation)
	{
		using var track = _portrait.GetAnimationState().GetCurrent(0);
		if (track == null || track.GetAnimationName() != animation)
			throw new InvalidOperationException($"UG portrait did not play {animation}");
		return track.IsComplete();
	}

	internal void DeleteUgIdleEffect() => StopIdleEffect();

	internal Node2D StartUgEffect(string path, int zIndex)
	{
		var scene = LinPresentationWarmup.Get<PackedScene>(path) ??
			throw new InvalidOperationException($"Missing UG standby effect {path}");
		var effect = scene.Instantiate<Node2D>();
		effect.ZIndex += zIndex;
		effect.Set("autoplay", false);
		_idleEffect.GetParent().AddChild(effect);
		_ugEffects.Add(effect);
		if (!effect.Call("play_command").AsBool())
			throw new InvalidOperationException($"UG standby effect has no finite completion: {path}");
		return effect;
	}

	internal bool OwnsUg(LinUgAttack owner) => ReferenceEquals(_ugOwner, owner);

	internal void EndUg(LinUgAttack owner)
	{
		if (!OwnsUg(owner))
			return;
		_slide?.Kill();
		LowerAim();
		Park();
	}

	public override void _Process(double delta)
	{
		using var track = _portrait.GetAnimationState().GetCurrent(0);
		if (_playingCardAnimation != null && track != null &&
			track.GetAnimationName() == _playingCardAnimation && !track.IsComplete())
		{
			return;
		}

		_playingCardAnimation = null;
		SetProcess(false);
		LowerAim();
		SlideOut();
	}

	private void ShowPortrait()
	{
		_slide?.Kill();
		Vector2 targetPosition = _ugOwner != null ? _ugPosition : _standbyPosition;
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

	private void SlideOut()
	{
		_slide?.Kill();
		StopIdleEffect();
		_slide = CreateTween().SetParallel()
			.SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.In);
		_slide.TweenProperty(this, "position", _standbyPosition - Vector2.Right * SlideDistance, 0.25);
		_slide.TweenProperty(this, "modulate:a", 0f, 0.25);
		_slide.Chain().TweenCallback(Callable.From(Park));
	}

	private void LowerAim()
	{
		if (_ownsAim && GodotObject.IsInstanceValid(_actor) && _actor.Entity.IsAlive &&
			_actor.SpineAnimation.GetCurrentAnimationName() is "idle_to_b_idle" or "b_idle")
		{
			_actor.SetAnimationTrigger(LowerTrigger);
		}
		_ownsAim = false;
	}

	private void StopIdleEffect()
	{
		if (_idleEffect.Visible)
		{
			_idleEffect.Call("stop");
			_idleEffect.Hide();
		}
	}

	private void Park()
	{
		Scale = _baseScale;
		Position = _standbyPosition;
		_ugPosition = _standbyPosition;
		foreach (var effect in _ugEffects)
		{
			if (!GodotObject.IsInstanceValid(effect))
				continue;
			effect.Call("stop");
			effect.QueueFree();
		}
		_ugEffects.Clear();
		if (_ugCanvas != null)
		{
			if (GodotObject.IsInstanceValid(_originalParent) && GetParent() == _ugStage)
				Reparent(_originalParent, false);
			_ugCanvas.QueueFree();
			_ugCanvas = null;
			_ugStage = null;
			_originalParent = null;
		}
		_ugOwner = null;
		StopIdleEffect();
		_selection = null;
		_playingCardAnimation = null;
		_ownsAim = false;
		SetProcess(false);
		Hide();
		ProcessMode = ProcessModeEnum.Disabled;
	}
}
