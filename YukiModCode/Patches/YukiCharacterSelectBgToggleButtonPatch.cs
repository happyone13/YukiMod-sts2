using System.Runtime.CompilerServices;
using cznlib.SelectUi;
using cznlib.Skins;
using System;
using System.Collections.Generic;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using YukiMod.YukiModCode.Mechanics.Skins;
using YukiMod.YukiModCode.Services;

namespace YukiMod.YukiModCode.Patches;

[HarmonyPatch]
public static class YukiCharacterSelectBgToggleButtonPatch
{
	private const string BgContainerNodeName = "AnimatedBg";
	private const string YukiCharacterId = YukiModInfo.CharacterId;
	private const string Bg1NodeName = "YukiCharSelectBg1";
	private const string Bg2NodeName = "YukiCharSelectBg2";
	private const string CustomSkinBgPrefix = "YukiSkinSelectBg_";
	private const string Bg1Path = YukiSkinRegistry.MainBackground;
	private const string Bg2Path = YukiSkinRegistry.AltBackground;
	private const string LoopAnimName = "animation";
	private const string FallbackLoopAnimName = "idle";
	private static bool _forceLoopWarned;
	private static bool _bgContainerMissingWarned;
	private static bool _bgPairInjectedLogged;
	private static bool _bgLoadFailedWarned;
	private static readonly ConditionalWeakTable<NCharacterSelectScreen, Selection> Screens = new();

	private sealed class Selection
	{
		private readonly NCharacterSelectScreen _screen;
		private readonly CznSelectToolbarController _toolbar;
		private NCharacterSelectButton? _selected;
		private string? _skinId;

		internal Selection(NCharacterSelectScreen screen)
		{
			_screen = screen;
			_toolbar = new CznSelectToolbarController(screen);
			CznSkins.ChoiceChanged += OnChoiceChanged;
			YukiSkinRegistry.SkinsChanged += UpdateVisibility;
			screen.VisibilityChanged += UpdateVisibility;
			screen.TreeExiting += Detach;
		}

		internal void Select(NCharacterSelectButton? button)
		{
			_selected = button;
			UpdateVisibility();
			if (button == null) return;
			Callable.From(() =>
			{
				if (ReferenceEquals(_selected, button) && GodotObject.IsInstanceValid(button) &&
					GodotObject.IsInstanceValid(_screen) && _screen.IsVisibleInTree())
					ApplyBackground(_screen);
			}).CallDeferred();
		}

		private void UpdateVisibility()
		{
			bool visible = _selected != null && GodotObject.IsInstanceValid(_selected) &&
						   !_selected.IsLocked && _screen.IsVisibleInTree();
			_toolbar.ConfigureForCharacter(YukiCharacterId, visible, YukiModInfo.ModId);
			if (!visible)
			{
				if (_skinId != null)
				{
					StopCustomSkinBgFeedback(_screen);
					YukiAudioService.StopSelectVoice();
				}
				_skinId = null;
				return;
			}
			_skinId = YukiSkinRegistry.ActiveSkin.Id;
			ApplyBackground(_screen);
		}

		private void OnChoiceChanged(CznSkinChoice choice)
		{
			if (_selected == null || !_screen.IsVisibleInTree() ||
				!choice.CharacterId.Equals(YukiCharacterId, StringComparison.OrdinalIgnoreCase) ||
				!choice.ModId.Equals(YukiModInfo.ModId, StringComparison.OrdinalIgnoreCase)) return;
			bool changed = _skinId != choice.SkinId;
			_skinId = choice.SkinId;
			if (changed) YukiAudioService.StopSelectVoice();
			ApplyBackground(_screen);
			if (changed && !YukiSkinRegistry.ActiveUsesCustomAudio) YukiAudioService.TryPlaySelectVoice();
		}

		private void Detach()
		{
			if (_skinId != null)
			{
				StopCustomSkinBgFeedback(_screen);
				YukiAudioService.StopSelectVoice();
			}
			_selected = null;
			CznSkins.ChoiceChanged -= OnChoiceChanged;
			YukiSkinRegistry.SkinsChanged -= UpdateVisibility;
			_screen.VisibilityChanged -= UpdateVisibility;
			_screen.TreeExiting -= Detach;
			Screens.Remove(_screen);
		}
	}

	[HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.SelectCharacter))]
	[HarmonyPostfix]
	[HarmonyPriority(Priority.Last)]
	public static void SelectCharacterPostfix(NCharacterSelectScreen __instance, NCharacterSelectButton charSelectButton)
	{
		if (!charSelectButton.IsLocked && IsYukiCharacter(charSelectButton.Character))
			Screens.GetValue(__instance, static screen => new Selection(screen)).Select(charSelectButton);
		else if (Screens.TryGetValue(__instance, out var selection))
			selection.Select(null);
	}

	[HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.OnSubmenuClosed))]
	[HarmonyPostfix]
	private static void ClosePostfix(NCharacterSelectScreen __instance)
	{
		if (Screens.TryGetValue(__instance, out var selection)) selection.Select(null);
	}

	private static void ApplyBackground(NCharacterSelectScreen screen)
	{
		if (YukiSkinRegistry.ActiveHasCustomSelectBg)
			EnsureCustomSkinBgInjected(screen, YukiSkinRegistry.ActiveSkin);
		else
		{
			EnsureBgPairInjected(screen);
			ApplyBgVisibility(screen);
		}
	}

	private static void StopCustomSkinBgFeedback(NCharacterSelectScreen screen)
	{
		Control? bgContainer = screen.GetNodeOrNull<Control>(BgContainerNodeName);
		if (bgContainer == null)
		{
			return;
		}

		foreach (Node child in bgContainer.GetChildren())
		{
			if (child is Control control)
			{
				YukiSkinRegistry.NotifySelectBgHidden(control);
			}
		}
	}

	private static void EnsureCustomSkinBgInjected(NCharacterSelectScreen screen, YukiSkinDefinition skin)
	{
		Control? bgContainer = screen.GetNodeOrNull<Control>(BgContainerNodeName);
		if (bgContainer == null)
		{
			LogBgContainerMissingOnce();
			return;
		}

		string? path = skin.CharacterSelectBgPath;
		if (string.IsNullOrWhiteSpace(path))
		{
			return;
		}

		string expectedNodeName = CustomSkinBgPrefix + skin.Id;
		Control? existing = null;
		foreach (Node child in bgContainer.GetChildren())
		{
			if (child is Control ctrl &&
			    (string.Equals(ctrl.Name.ToString(), expectedNodeName, StringComparison.Ordinal) ||
			     string.Equals(ctrl.SceneFilePath, path, StringComparison.OrdinalIgnoreCase)))
			{
				existing = ctrl;
				break;
			}
		}

		if (existing != null)
		{
			existing.Visible = true;
			foreach (Node child in bgContainer.GetChildren())
			{
				if (ReferenceEquals(child, existing))
				{
					continue;
				}
				if (child is Control otherCtrl)
				{
					YukiSkinRegistry.NotifySelectBgHidden(otherCtrl);
				}
				bgContainer.RemoveChildSafely(child);
				child.QueueFreeSafely();
			}
			return;
		}

		if (!TryInstantiateBackground(path, expectedNodeName, out Control? customBg) || customBg == null)
		{
			Log.Warn($"[{YukiModInfo.ModId}] Skin '{skin.Id}' character select bg unavailable: {path}");
			return;
		}

		foreach (Node child in bgContainer.GetChildren())
		{
			if (child is Control otherCtrl)
			{
				YukiSkinRegistry.NotifySelectBgHidden(otherCtrl);
			}
			bgContainer.RemoveChildSafely(child);
			child.QueueFreeSafely();
		}

		bgContainer.AddChildSafely(customBg);
	}

	private static bool IsYukiCharacter(CharacterModel? characterModel)
	{
		if (characterModel == null)
		{
			return false;
		}

		try
		{
			return string.Equals(characterModel.Id.Entry, YukiCharacterId, StringComparison.Ordinal);
		}
		catch
		{
			return false;
		}
	}

	private static void EnsureBgPairInjected(NCharacterSelectScreen screen)
	{
		Control? bgContainer = screen.GetNodeOrNull<Control>(BgContainerNodeName);
		if (bgContainer == null)
		{
			LogBgContainerMissingOnce();
			return;
		}

		Control? bg1 = bgContainer.GetNodeOrNull<Control>(Bg1NodeName);
		Control? bg2 = bgContainer.GetNodeOrNull<Control>(Bg2NodeName);
		if ((bg1 != null || !ResourceLoader.Exists(Bg1Path)) &&
		    (bg2 != null || !ResourceLoader.Exists(Bg2Path)) && (bg1 != null || bg2 != null))
			return;

		TryInstantiateBackground(Bg1Path, Bg1NodeName, out bg1);
		TryInstantiateBackground(Bg2Path, Bg2NodeName, out bg2);
		if (bg1 == null && bg2 == null)
		{
			LogBgLoadFailedOnce();
			return;
		}

		foreach (Node child in bgContainer.GetChildren())
		{
			if (child is Control ctrl)
			{
				YukiSkinRegistry.NotifySelectBgHidden(ctrl);
			}
			bgContainer.RemoveChildSafely(child);
			child.QueueFreeSafely();
		}

		if (bg1 != null) bgContainer.AddChildSafely(bg1);
		if (bg2 != null) bgContainer.AddChildSafely(bg2);
		if (bg1 != null && bg2 != null) LogBgPairInjectedOnce(bgContainer);
	}

	private static bool TryInstantiateBackground(string path, string nodeName, out Control? background)
	{
		background = null;
		try
		{
			if (!ResourceLoader.Exists(path))
			{
				return false;
			}

			PackedScene? scene = PreloadManager.Cache.GetScene(path);
			background = scene?.Instantiate<Control>(PackedScene.GenEditState.Disabled);
			if (background == null)
			{
				return false;
			}

			background.Name = nodeName;
			return true;
		}
		catch
		{
			background?.QueueFreeSafely();
			background = null;
			return false;
		}
	}

	private static void LogBgContainerMissingOnce()
	{
		if (_bgContainerMissingWarned)
		{
			return;
		}

		_bgContainerMissingWarned = true;
		Log.Warn($"[{YukiModInfo.ModId}] CharacterSelect bg container missing: {BgContainerNodeName}");
	}

	private static void LogBgLoadFailedOnce()
	{
		if (_bgLoadFailedWarned)
		{
			return;
		}

		_bgLoadFailedWarned = true;
		Log.Warn($"[{YukiModInfo.ModId}] CharacterSelect background resources are unavailable; keeping the existing background.");
	}

	private static void LogBgPairInjectedOnce(Node bgContainer)
	{
		if (_bgPairInjectedLogged)
		{
			return;
		}

		_bgPairInjectedLogged = true;
		Log.Info($"[{YukiModInfo.ModId}] CharacterSelect bg pair injected into {bgContainer.GetPath()}.");
	}

	private static void ApplyBgVisibility(NCharacterSelectScreen screen)
	{
		Control? bgContainer = screen.GetNodeOrNull<Control>(BgContainerNodeName);
		if (bgContainer == null)
		{
			LogBgContainerMissingOnce();
			return;
		}

		Control? bg1 = bgContainer.GetNodeOrNull<Control>(Bg1NodeName);
		Control? bg2 = bgContainer.GetNodeOrNull<Control>(Bg2NodeName);
		bool useAlt = bg2 != null && (bg1 == null || YukiCharacterSelectBgToggleState.UseAltBg);
		if (bg2 != null) bg2.Visible = useAlt;
		if (bg1 != null)
		{
			bg1.Visible = !useAlt;
			if (!useAlt) StartForceLoopRetry(screen, bg1, maxFrames: 90);
		}
	}

	private static int ForceLoopAnimationOnAllSpineSprites(Node root)
	{
		int success = 0;
		var stack = new Stack<Node>();
		stack.Push(root);

		while (stack.Count > 0)
		{
			Node node = stack.Pop();
			foreach (Node child in node.GetChildren())
			{
				stack.Push(child);
			}

			if (!string.Equals(node.GetClass(), "SpineSprite", StringComparison.Ordinal))
			{
				continue;
			}

			try
			{
				MegaSprite sprite = new MegaSprite(node);
				if (sprite.HasAnimation(LoopAnimName))
				{
					sprite.GetAnimationState().SetAnimation(LoopAnimName, loop: true);
					success++;
				}
				else if (sprite.HasAnimation(FallbackLoopAnimName))
				{
					sprite.GetAnimationState().SetAnimation(FallbackLoopAnimName, loop: true);
					success++;
				}
			}
			catch (Exception ex)
			{
				if (!_forceLoopWarned)
				{
					_forceLoopWarned = true;
					Log.Warn($"[{YukiModInfo.ModId}] Force loop bg anim failed: {ex.Message}");
				}
			}
		}

		return success;
	}

	private static async void StartForceLoopRetry(Node host, Node root, int maxFrames)
	{
		if (maxFrames <= 0)
		{
			return;
		}

		for (int i = 0; i < maxFrames; i++)
		{
			if (!GodotObject.IsInstanceValid(host) || !GodotObject.IsInstanceValid(root))
			{
				return;
			}

			SceneTree? tree = host.GetTree();
			if (tree == null)
			{
				return;
			}

			await host.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
			if (!GodotObject.IsInstanceValid(host) || !host.IsInsideTree() || !GodotObject.IsInstanceValid(root) || !root.IsInsideTree())
			{
				return;
			}

			if (ForceLoopAnimationOnAllSpineSprites(root) > 0)
			{
				return;
			}
		}
	}
}
