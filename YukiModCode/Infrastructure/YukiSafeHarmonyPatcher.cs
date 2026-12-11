using System;
using System.Reflection;
using HarmonyLib;
using STS2RitsuLib.Patching.Models;

namespace YukiMod.YukiModCode.Infrastructure;

internal static class YukiSafeHarmonyPatcher
{
    public static void PatchAllIsolated(Harmony harmony, Assembly assembly)
    {
        int patchedClasses = 0;
        int failedClasses = 0;

        foreach (Type type in AccessTools.GetTypesFromAssembly(assembly))
        {
            if (type == null || typeof(IPatchMethod).IsAssignableFrom(type))
                continue;

            try
            {
                var processor = harmony.CreateClassProcessor(type);
                var patched = processor.Patch();
                if (patched != null && patched.Count > 0)
                    patchedClasses++;
            }
            catch (Exception ex)
            {
                failedClasses++;
                MainFile.Logger.Error(
                    $"[YukiSafePatcher] Skipping failed Harmony patch class '{type.FullName}' " +
                    $"(likely caused by a third-party mod conflict or invalid IL): {ex}");
            }
        }

        MainFile.Logger.Info(
            $"[YukiSafePatcher] Isolated Harmony patch pass complete. appliedClasses={patchedClasses}, failedClasses={failedClasses}");
    }
}
