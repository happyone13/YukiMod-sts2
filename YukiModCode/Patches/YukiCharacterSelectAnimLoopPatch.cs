using System;
using System.Collections.Generic;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using YukiMod.YukiModCode.Mechanics.Skins;

namespace YukiMod.YukiModCode.Patches;

[HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.SelectCharacter))]
public static class YukiCharacterSelectAnimLoopPatch
{
    private const string BgContainerNodeName = "AnimatedBg";
    private const string Bg1NodeName = "YukiCharSelectBg1";
    private const string LoopAnimName = "animation";
    private const string FallbackLoopAnimName = "idle";
    private const string YukiCharacterId = YukiModInfo.CharacterId;

    [HarmonyPostfix]
    public static void Postfix(NCharacterSelectScreen __instance, NCharacterSelectButton charSelectButton)
    {
        CharacterModel characterModel = charSelectButton.Character;
        if (charSelectButton.IsLocked || !IsYukiCharacter(characterModel) || YukiSkinRegistry.ActiveHasCustomSelectBg)
        {
            return;
        }

        Control? bgContainer = __instance.GetNodeOrNull<Control>(BgContainerNodeName);
        if (bgContainer == null)
        {
            Log.Warn($"[{YukiModInfo.ModId}] CharacterSelect bg container missing: {BgContainerNodeName}");
            return;
        }

        Control? bg1 = bgContainer.GetNodeOrNull<Control>(Bg1NodeName);
        if (bg1 == null || !bg1.Visible)
        {
            return;
        }

        int found = 0;
        int started = 0;
        int missingAnim = 0;
        int failed = 0;
        ForceLoopAnimationOnAllSpineSprites(bg1, ref found, ref started, ref missingAnim, ref failed);
    }

    private static bool IsYukiCharacter(CharacterModel? characterModel)
    {
        if (characterModel == null)
            return false;

        try
        {
            return string.Equals(characterModel.Id.Entry, YukiCharacterId, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static void ForceLoopAnimationOnAllSpineSprites(Node root, ref int found, ref int started, ref int missingAnim, ref int failed)
    {
        Stack<Node> stack = new Stack<Node>();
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
                found++;
                if (sprite.HasAnimation(LoopAnimName))
                {
                    sprite.GetAnimationState().SetAnimation(LoopAnimName, loop: true);
                    started++;
                }
                else if (sprite.HasAnimation(FallbackLoopAnimName))
                {
                    sprite.GetAnimationState().SetAnimation(FallbackLoopAnimName, loop: true);
                    started++;
                }
                else
                {
                    missingAnim++;
                }
            }
            catch (Exception ex)
            {
                failed++;
                Log.Warn($"[{YukiModInfo.ModId}] CharacterSelect bg anim loop failed: {ex.Message}");
            }
        }
    }
}

