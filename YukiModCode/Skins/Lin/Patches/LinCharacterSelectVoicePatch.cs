using Godot;
using HarmonyLib;
using lin.Audio;
using lin.Characters;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;

namespace lin.Patches;

[HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.BeginRun))]
internal static class LinCharacterSelectVoicePatch
{
    private static void Postfix(NCharacterSelectScreen __instance)
    {
        var foundBackground = false;
        foreach (var background in __instance.GetNode<Control>("AnimatedBg").GetChildren()
                     .OfType<LinCharacterSelectBackground>())
        {
            foundBackground = true;
            background.StopLobbyFeedback();
        }
        if (!foundBackground)
            return;

        // Keep the line playing when the selection screen is removed during the fade.
        LinAudio.PlayDepartureVoice(__instance.GetTree());
    }
}
