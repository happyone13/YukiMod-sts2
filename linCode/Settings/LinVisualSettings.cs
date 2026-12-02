using lin.Audio;
using lin.Vfx;
using STS2RitsuLib;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Utils.Persistence;
using YukiMod.YukiModCode.Mechanics.Settings;

namespace lin.Settings;

internal sealed class LinVisualSettings
{
    private const string DataKey = "linVisualSettings";
    private const string SettingsPageId = "lin-skin-settings";
    private const int DefaultBeats = 2;
    private const int MinBeats = 1;
    private const int MaxBeats = 10;
    private const int DefaultUgTriggerDamage = 40;
    private const int DefaultUxTriggerDamage = 40;
    private const int MinTriggerDamage = 1;
    private const int MaxTriggerDamage = 400;
    private const double DefaultSfxVolume = 0.8;
    private const double DefaultVoiceVolume = 0.8;
    private const double MaxVoiceVolume = 1.3;
    private const double DefaultCooldownSeconds = 0;
    private const double MaxCooldownSeconds = 60;

    private int _u1BeatsPerPlay = DefaultBeats;
    private int _ugTriggerDamage = DefaultUgTriggerDamage;
    private int _uxTriggerDamage = DefaultUxTriggerDamage;
    private double _sfxVolume = DefaultSfxVolume;
    private double _voiceVolume = DefaultVoiceVolume;
    private double _uxCooldownSeconds = DefaultCooldownSeconds;
    private double _ugCooldownSeconds = DefaultCooldownSeconds;
    private int _collapseIllustration = 1;
    private string _voiceLanguage = LinVoiceLanguages.DefaultLanguage;

    public Debug Debug { get; set; } = new();

    public int U1BeatsPerPlay
    {
        get => _u1BeatsPerPlay;
        set => _u1BeatsPerPlay = Math.Clamp(value, MinBeats, MaxBeats);
    }

    public int UgTriggerDamage
    {
        get => _ugTriggerDamage;
        set => _ugTriggerDamage = Math.Clamp(value, MinTriggerDamage, MaxTriggerDamage);
    }

    public int UxTriggerDamage
    {
        get => _uxTriggerDamage;
        set => _uxTriggerDamage = Math.Clamp(value, MinTriggerDamage, MaxTriggerDamage);
    }

    public double SfxVolume
    {
        get => _sfxVolume;
        set => _sfxVolume = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : DefaultSfxVolume;
    }

    public double VoiceVolume
    {
        get => _voiceVolume;
        set => _voiceVolume = double.IsFinite(value) ? Math.Clamp(value, 0, MaxVoiceVolume) : DefaultVoiceVolume;
    }

    public string VoiceLanguage
    {
        get => _voiceLanguage;
        set => _voiceLanguage = LinVoiceLanguages.NormalizeLanguage(value);
    }

    public double UxCooldownSeconds
    {
        get => _uxCooldownSeconds;
        set => _uxCooldownSeconds = double.IsFinite(value)
            ? Math.Clamp(value, 0, MaxCooldownSeconds)
            : DefaultCooldownSeconds;
    }

    public double UgCooldownSeconds
    {
        get => _ugCooldownSeconds;
        set => _ugCooldownSeconds = double.IsFinite(value)
            ? Math.Clamp(value, 0, MaxCooldownSeconds)
            : DefaultCooldownSeconds;
    }

    public bool BattleReadyPortraitEnabled { get; set; } = true;
    public bool CollapseEnabled { get; set; } = true;
    public bool CollapseRandom { get; set; }

    public int CollapseIllustration
    {
        get => _collapseIllustration;
        set => _collapseIllustration = value == 2 ? 2 : 1;
    }

    internal static LinVisualSettings Read()
    {
        LinVisualSettings settings;
        try
        {
            settings = RitsuLibFramework.GetDataStore(Entry.HostModId)
                .Get<LinVisualSettings>(DataKey);
            settings.Debug ??= new Debug();
        }
        catch
        {
            settings = new LinVisualSettings();
        }

        // 以 YukiMod 自身设置为基底：同步背身立绘开关与音量，保留凛的 3 语配音选择。
        settings.BattleReadyPortraitEnabled = YukiModSharedSettings.BattleReadyOverlayEnabled;
        settings.VoiceVolume = YukiModSharedSettings.VoiceVolume;
        settings.SfxVolume = YukiModSharedSettings.VoiceVolume;
        return settings;
    }

    internal static int ReadU1BeatsPerPlay() => Read().U1BeatsPerPlay;
    internal static int ReadUgTriggerDamage() => Read().UgTriggerDamage;
    internal static int ReadUxTriggerDamage() => Read().UxTriggerDamage;

    internal static IModSettingsValueBinding<string> CreateVoiceLanguageBinding() =>
        ModSettingsBindings.Global<LinVisualSettings, string>(
            Entry.HostModId, DataKey, settings => settings.VoiceLanguage,
            (settings, value) => settings.VoiceLanguage = value);

    private static bool _registered;

    internal static void Register()
    {
        if (_registered)
            return;
        _registered = true;

        using (RitsuLibFramework.BeginModDataRegistration(Entry.HostModId))
        {
            RitsuLibFramework.GetDataStore(Entry.HostModId).Register<LinVisualSettings>(
                DataKey,
                "lin_visual_settings.json",
                SaveScope.Global,
                defaultFactory: () => new LinVisualSettings(),
                autoCreateIfMissing: true);
        }
    }
}
