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
	private const string ToggleButtonNodeName = "YukiBgToggleButton";
	private const string SkinPanelNodeName = "YukiSkinSwitcherPanel";
	private const string SkinButtonsRowName = "SkinButtonsRow";
	private const string YukiCharacterId = YukiModInfo.CharacterId;
	private const string Bg1NodeName = "YukiCharSelectBg1";
	private const string Bg2NodeName = "YukiCharSelectBg2";
	private const string CustomSkinBgPrefix = "YukiSkinSelectBg_";
	private const string Bg1Path = "res://YukiMod/ArtWorks/scenes/screens/char_select/char_select_bg_chaos_yuki.tscn";
	private const string Bg2Path = "res://YukiMod/ArtWorks/scenes/screens/char_select/char_select_bg_chaos_yuki_2.tscn";
	private const string LoopAnimName = "animation";
	private const string FallbackLoopAnimName = "idle";
	private const string ToggleButtonConnectedMeta = "YukiBgToggleButtonConnected";
	private const string SkinPanelResizeConnectedMeta = "YukiSkinPanelResizeConnected";
	private static bool _forceLoopWarned;
	private static bool _toggleButtonCreatedLogged;
	private static bool _toggleButtonVisibleLogged;
	private static bool _bgContainerMissingWarned;
	private static bool _bgPairInjectedLogged;
	private static bool _bgLoadFailedWarned;
	private static NCharacterSelectButton? _lastSelectedYukiButton;

	[HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen._Ready))]
	[HarmonyPostfix]
	public static void ReadyPostfix(NCharacterSelectScreen __instance)
	{
		EnsureToggleButton(__instance);
		EnsureSkinSwitcherPanel(__instance);
	}

	[HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.SelectCharacter))]
	[HarmonyPostfix]
	[HarmonyPriority(Priority.Last)]
	public static void SelectCharacterPostfix(NCharacterSelectScreen __instance, NCharacterSelectButton charSelectButton)
	{
		CharacterModel characterModel = charSelectButton.Character;
		bool isYuki = !charSelectButton.IsLocked && IsYukiCharacter(characterModel);
		if (isYuki)
		{
			_lastSelectedYukiButton = charSelectButton;
		}
		else
		{
			StopCustomSkinBgFeedback(__instance);
		}

		ApplySelectionUi(__instance, charSelectButton, isYuki);
		if (isYuki)
		{
			Callable.From(() => ApplyDeferredIfStillYuki(__instance, charSelectButton, characterModel)).CallDeferred();
		}
	}

	private static void ApplySelectionUi(NCharacterSelectScreen screen, NCharacterSelectButton charSelectButton, bool isYuki)
	{
		Button? bgBtn = EnsureToggleButton(screen);
		PanelContainer? skinPanel = EnsureSkinSwitcherPanel(screen);

		bool showSkinPanel = isYuki && YukiSkinRegistry.HasExternalSkins;
		bool customSelectBg = isYuki && YukiSkinRegistry.ActiveHasCustomSelectBg;
		bool showBgBtn = isYuki && !customSelectBg;

		if (bgBtn != null)
		{
			bgBtn.Visible = showBgBtn;
			if (showBgBtn)
			{
				bgBtn.Disabled = false;
				bgBtn.Modulate = Colors.White;
				bgBtn.ZIndex = 4096;
				UpdateToggleButtonPosition(bgBtn, charSelectButton);
				MoveToFront(bgBtn);
				LogToggleButtonVisibleOnce(bgBtn);
			}
		}

		if (skinPanel != null)
		{
			skinPanel.Visible = showSkinPanel;
			if (showSkinPanel)
			{
				RefreshSkinSwitcherButtons(screen, skinPanel);
				UpdateSkinPanelPosition(screen, skinPanel);
				skinPanel.ZIndex = 4096;
				MoveToFront(skinPanel);
			}
		}

		if (!isYuki)
		{
			YukiAudioService.StopSelectVoice();
			return;
		}

		if (customSelectBg)
		{
			EnsureCustomSkinBgInjected(screen, YukiSkinRegistry.ActiveSkin);
		}
		else
		{
			EnsureBgPairInjected(screen);
			ApplyBgVisibility(screen);
		}
	}

	private static PanelContainer? EnsureSkinSwitcherPanel(NCharacterSelectScreen screen)
	{
		PanelContainer? panel = FindNodeByName<PanelContainer>(screen, SkinPanelNodeName);
		if (panel == null)
		{
			panel = new PanelContainer
			{
				Name = SkinPanelNodeName,
				Visible = false,
				TopLevel = true,
				MouseFilter = Control.MouseFilterEnum.Stop,
				ZIndex = 4096,
			};

			var panelStyle = new StyleBoxFlat
			{
				BgColor = new Color(0.06f, 0.09f, 0.14f, 0.90f),
				BorderColor = new Color(0.616f, 0.851f, 0.824f, 0.92f),
				BorderWidthLeft = 2,
				BorderWidthTop = 2,
				BorderWidthRight = 2,
				BorderWidthBottom = 2,
				CornerRadiusTopLeft = 10,
				CornerRadiusTopRight = 10,
				CornerRadiusBottomRight = 10,
				CornerRadiusBottomLeft = 10,
				ContentMarginLeft = 16,
				ContentMarginRight = 16,
				ContentMarginTop = 10,
				ContentMarginBottom = 12,
				ShadowColor = new Color(0f, 0f, 0f, 0.50f),
				ShadowSize = 10,
			};
			panel.AddThemeStyleboxOverride("panel", panelStyle);

			var vbox = new VBoxContainer();
			vbox.AddThemeConstantOverride("separation", 8);
			panel.AddChild(vbox);

			var title = new Label
			{
				Text = "✦ 皮肤切换",
				HorizontalAlignment = HorizontalAlignment.Left,
				MouseFilter = Control.MouseFilterEnum.Ignore,
			};
			title.AddThemeFontSizeOverride("font_size", 16);
			title.AddThemeColorOverride("font_color", new Color(0.78f, 0.96f, 0.93f, 1f));
			vbox.AddChild(title);

			var row = new HBoxContainer
			{
				Name = SkinButtonsRowName,
			};
			row.AddThemeConstantOverride("separation", 10);
			vbox.AddChild(row);

			screen.AddChildSafely(panel);
		}
		else if (panel.GetParent() != screen)
		{
			Node? parent = panel.GetParent();
			parent?.RemoveChildSafely(panel);
			screen.AddChildSafely(panel);
		}

		panel.TopLevel = true;
		panel.MouseFilter = Control.MouseFilterEnum.Stop;
		panel.ZIndex = 4096;

		if (!screen.HasMeta(SkinPanelResizeConnectedMeta))
		{
			screen.Resized += () =>
			{
				if (GodotObject.IsInstanceValid(screen) &&
				    FindNodeByName<PanelContainer>(screen, SkinPanelNodeName) is { Visible: true } livePanel)
				{
					UpdateSkinPanelPosition(screen, livePanel);
				}
			};
			screen.SetMeta(SkinPanelResizeConnectedMeta, true);
		}

		return panel;
	}

	private static void RefreshSkinSwitcherButtons(NCharacterSelectScreen screen, PanelContainer panel)
	{
		HBoxContainer? row = FindNodeByName<HBoxContainer>(panel, SkinButtonsRowName);
		if (row == null)
		{
			return;
		}

		foreach (Node child in row.GetChildren())
		{
			row.RemoveChildSafely(child);
			child.QueueFreeSafely();
		}

		IReadOnlyList<YukiSkinDefinition> skins = YukiSkinRegistry.Skins;
		string activeId = YukiSkinRegistry.ActiveSkin.Id;

		foreach (YukiSkinDefinition skin in skins)
		{
			bool isSelected = string.Equals(skin.Id, activeId, StringComparison.OrdinalIgnoreCase);
			string targetSkinId = skin.Id;
			string labelText = isSelected ? $"✓ {skin.ResolvedDisplayName}" : skin.ResolvedDisplayName;

			var btn = new Button
			{
				Text = labelText,
				Disabled = cznlib.Skins.CznSkins.GetSkinStatus(YukiCharacterId, YukiModInfo.ModId, targetSkinId)
					== cznlib.Skins.CznSkinStatus.MissingResources,
				CustomMinimumSize = new Vector2(108f, 40f),
				FocusMode = Control.FocusModeEnum.None,
				MouseFilter = Control.MouseFilterEnum.Stop,
				MouseDefaultCursorShape = Control.CursorShape.PointingHand,
			};
			btn.AddThemeFontSizeOverride("font_size", 18);
			ApplySkinButtonStyle(btn, isSelected);

			btn.Pressed += () =>
			{
				try
				{
					if (string.Equals(YukiSkinRegistry.ActiveSkin.Id, targetSkinId, StringComparison.OrdinalIgnoreCase))
					{
						return;
					}

					var selectedSkin = YukiSkinRegistry.SetSelectedSkin(targetSkinId, persist: true);
					if (!string.Equals(selectedSkin.Id, targetSkinId, StringComparison.OrdinalIgnoreCase))
						return;
					StopCustomSkinBgFeedback(screen);
					YukiAudioService.StopSelectVoice();
					Log.Info($"[{YukiModInfo.ModId}] Switched Yuki skin to '{selectedSkin.Id}' ({selectedSkin.ResolvedDisplayName}).");
					if (_lastSelectedYukiButton != null && GodotObject.IsInstanceValid(_lastSelectedYukiButton))
					{
						ApplySelectionUi(screen, _lastSelectedYukiButton, isYuki: true);
					}
					else
					{
						RefreshSkinSwitcherButtons(screen, panel);
						UpdateSkinPanelPosition(screen, panel);
						if (selectedSkin.HasCustomSelectBg)
						{
							EnsureCustomSkinBgInjected(screen, selectedSkin);
						}
						else
						{
							EnsureBgPairInjected(screen);
							ApplyBgVisibility(screen);
						}
					}

					if (!selectedSkin.UsesCustomAudio)
					{
						YukiAudioService.TryPlaySelectVoice();
					}
				}
				catch (Exception ex)
				{
					Log.Warn($"[{YukiModInfo.ModId}] Switch Yuki skin failed: {ex.Message}");
				}
			};

			row.AddChild(btn);
		}
	}

	private static void ApplySkinButtonStyle(Button btn, bool selected)
	{
		var normal = new StyleBoxFlat
		{
			BgColor = selected
				? new Color(0.24f, 0.56f, 0.54f, 0.92f)
				: new Color(0.11f, 0.15f, 0.22f, 0.92f),
			BorderColor = selected
				? new Color(0.75f, 0.98f, 0.95f, 1f)
				: new Color(0.616f, 0.851f, 0.824f, 0.42f),
			BorderWidthLeft = selected ? 2 : 1,
			BorderWidthTop = selected ? 2 : 1,
			BorderWidthRight = selected ? 2 : 1,
			BorderWidthBottom = selected ? 2 : 1,
			CornerRadiusTopLeft = 7,
			CornerRadiusTopRight = 7,
			CornerRadiusBottomRight = 7,
			CornerRadiusBottomLeft = 7,
			ContentMarginLeft = 12,
			ContentMarginRight = 12,
			ContentMarginTop = 6,
			ContentMarginBottom = 6,
		};

		var hover = (StyleBoxFlat)normal.Duplicate();
		hover.BgColor = selected
			? new Color(0.28f, 0.64f, 0.61f, 0.96f)
			: new Color(0.18f, 0.29f, 0.36f, 0.95f);
		hover.BorderColor = new Color(0.82f, 1f, 0.97f, 1f);

		var pressed = (StyleBoxFlat)hover.Duplicate();
		pressed.BgColor = new Color(0.20f, 0.48f, 0.47f, 0.98f);

		btn.AddThemeStyleboxOverride("normal", normal);
		btn.AddThemeStyleboxOverride("hover", hover);
		btn.AddThemeStyleboxOverride("pressed", pressed);
		btn.AddThemeColorOverride("font_color", selected ? Colors.White : new Color(0.84f, 0.91f, 0.93f, 1f));
		btn.AddThemeColorOverride("font_hover_color", Colors.White);
		btn.AddThemeColorOverride("font_pressed_color", Colors.White);
	}

	private static void UpdateSkinPanelPosition(NCharacterSelectScreen screen, PanelContainer panel)
	{
		panel.ResetSize();
		Vector2 minSize = panel.GetCombinedMinimumSize();
		Vector2 size = new(Mathf.Max(minSize.X, 240f), Mathf.Max(minSize.Y, 82f));
		panel.Size = size;

		Rect2 viewportRect = screen.GetViewportRect();
		// 放在左下角、返回按钮正上方：视觉非常醒目，同时完全避开左下返回键、底部居中的角色栏和左上标题区。
		float marginLeft = 36f;
		float marginBottom = Mathf.Max(136f, viewportRect.Size.Y * 0.145f);
		float x = Mathf.Clamp(marginLeft, 12f, Mathf.Max(12f, viewportRect.Size.X - size.X - 12f));
		float y = Mathf.Clamp(viewportRect.Size.Y - size.Y - marginBottom, 16f, Mathf.Max(16f, viewportRect.Size.Y - size.Y - 16f));
		panel.GlobalPosition = new Vector2(Mathf.Round(x), Mathf.Round(y));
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

	private static Button? EnsureToggleButton(NCharacterSelectScreen screen)
	{
		Button? btn = FindNodeByName<Button>(screen, ToggleButtonNodeName);
		if (btn == null)
		{
			btn = new Button
			{
				Name = ToggleButtonNodeName,
				Text = "切换背景",
				Visible = false,
				TopLevel = true,
				MouseFilter = Control.MouseFilterEnum.Stop,
				FocusMode = Control.FocusModeEnum.None,
				ZIndex = 4096,
			};

			screen.AddChildSafely(btn);
			LogToggleButtonCreatedOnce(screen);
		}
		else if (btn.GetParent() != screen)
		{
			Node? parent = btn.GetParent();
			parent?.RemoveChildSafely(btn);
			screen.AddChildSafely(btn);
		}

		btn.TopLevel = true;
		btn.MouseFilter = Control.MouseFilterEnum.Stop;
		btn.FocusMode = Control.FocusModeEnum.None;
		btn.ZIndex = 4096;
		btn.Size = new Vector2(100, 28);

		if (!btn.HasMeta(ToggleButtonConnectedMeta))
		{
			void OnPressed()
			{
				try
				{
					YukiCharacterSelectBgToggleState.UseAltBg = !YukiCharacterSelectBgToggleState.UseAltBg;
					EnsureBgPairInjected(screen);
					ApplyBgVisibility(screen);
				}
				catch (Exception ex)
				{
					Log.Warn($"[{YukiModInfo.ModId}] Toggle Yuki character select bg failed: {ex.Message}");
				}
			}

			btn.Connect(BaseButton.SignalName.Pressed, Callable.From(new Action(OnPressed)));
			btn.SetMeta(ToggleButtonConnectedMeta, true);
		}

		return btn;
	}

	private static T? FindNodeByName<T>(Node root, string targetName) where T : Node
	{
		var stack = new Stack<Node>();
		stack.Push(root);

		while (stack.Count > 0)
		{
			Node node = stack.Pop();
			if (node is T typed && string.Equals(typed.Name.ToString(), targetName, StringComparison.Ordinal))
			{
				return typed;
			}

			foreach (Node child in node.GetChildren())
			{
				stack.Push(child);
			}
		}

		return null;
	}

	private static void ApplyDeferredIfStillYuki(NCharacterSelectScreen screen, NCharacterSelectButton charSelectButton, CharacterModel characterModel)
	{
		if (!GodotObject.IsInstanceValid(screen) || !GodotObject.IsInstanceValid(charSelectButton))
		{
			return;
		}

		bool visible = !charSelectButton.IsLocked && IsYukiCharacter(characterModel);
		ApplySelectionUi(screen, charSelectButton, visible);
	}

	private static void LogToggleButtonCreatedOnce(NCharacterSelectScreen screen)
	{
		if (_toggleButtonCreatedLogged)
		{
			return;
		}

		_toggleButtonCreatedLogged = true;
		Log.Info($"[{YukiModInfo.ModId}] CharacterSelect bg toggle button created under {screen.GetPath()}.");
	}

	private static void LogToggleButtonVisibleOnce(Button btn)
	{
		if (_toggleButtonVisibleLogged)
		{
			return;
		}

		_toggleButtonVisibleLogged = true;
		Log.Info($"[{YukiModInfo.ModId}] CharacterSelect bg toggle visible at {btn.GlobalPosition} size={btn.Size}.");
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

	private static void UpdateToggleButtonPosition(Button btn, Control selectedButton)
	{
		Rect2 rect = selectedButton.GetGlobalRect();

		float width = Mathf.Max(60, rect.Size.X);
		float height = 28;
		Vector2 size = new Vector2(width, height);
		btn.Size = size;

		Rect2 viewportRect = selectedButton.GetViewportRect();
		float x = Mathf.Clamp(rect.Position.X, 8f, Mathf.Max(8f, viewportRect.Size.X - size.X - 8f));
		float y = rect.Position.Y - size.Y + 6;
		if (y < 8f)
		{
			y = rect.Position.Y + rect.Size.Y - size.Y - 6f;
		}

		y = Mathf.Clamp(y, 8f, Mathf.Max(8f, viewportRect.Size.Y - size.Y - 8f));
		btn.GlobalPosition = new Vector2(Mathf.Round(x), Mathf.Round(y));
	}

	private static void MoveToFront(Node node)
	{
		Node? parent = node.GetParent();
		if (parent == null)
		{
			return;
		}

		parent.MoveChild(node, parent.GetChildCount() - 1);
	}

	private static void EnsureBgPairInjected(NCharacterSelectScreen screen)
	{
		Control? bgContainer = screen.GetNodeOrNull<Control>(BgContainerNodeName);
		if (bgContainer == null)
		{
			LogBgContainerMissingOnce();
			return;
		}

		if (bgContainer.GetNodeOrNull<Control>(Bg1NodeName) != null &&
		    bgContainer.GetNodeOrNull<Control>(Bg2NodeName) != null)
		{
			return;
		}

		Control? bg1 = null;
		Control? bg2 = null;
		if (!TryInstantiateBackground(Bg1Path, Bg1NodeName, out bg1) ||
		    !TryInstantiateBackground(Bg2Path, Bg2NodeName, out bg2))
		{
			bg1?.QueueFreeSafely();
			bg2?.QueueFreeSafely();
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

		bgContainer.AddChildSafely(bg1!);
		bgContainer.AddChildSafely(bg2!);

		LogBgPairInjectedOnce(bgContainer);

		StartForceLoopRetry(screen, bg1!, maxFrames: 90);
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
		if (bg1 == null || bg2 == null)
		{
			return;
		}

		bool useAlt = YukiCharacterSelectBgToggleState.UseAltBg;
		bg1.Visible = !useAlt;
		bg2.Visible = useAlt;

		if (!useAlt)
		{
			StartForceLoopRetry(screen, bg1, maxFrames: 90);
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
			if (!GodotObject.IsInstanceValid(root))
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
