using STS2RitsuLib;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Utils;

namespace lin.Settings;

internal static class LinSettingsLoc
{
    private const string InstanceName = "YukiMod-Lin-Settings";
    private const string PckFolder = $"{Entry.ResPath}/localization/settings";

    private static readonly Lazy<I18N> Instance = new(() => RitsuLibFramework.CreateModLocalization(
        modId: Entry.HostModId,
        instanceName: InstanceName,
        pckFolders: [PckFolder]));

    internal static ModSettingsText Text(string key, string fallback)
    {
        try
        {
            return ModSettingsText.I18N(Instance.Value, key, fallback);
        }
        catch (Exception error)
        {
            Entry.Logger.Warn($"[{InstanceName}] I18N unavailable for '{key}': {error.Message}");
            return ModSettingsText.Literal(fallback);
        }
    }
}
