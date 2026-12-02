using lin.Audio;
using lin.Vfx;
using STS2RitsuLib;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Utils.Persistence;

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
        try
        {
            var settings = RitsuLibFramework.GetDataStore(Entry.HostModId)
                .Get<LinVisualSettings>(DataKey);
            settings.Debug ??= new Debug();
            return settings;
        }
        catch
        {
            return new LinVisualSettings();
        }
    }

    internal static int ReadU1BeatsPerPlay() => Read().U1BeatsPerPlay;
    internal static int ReadUgTriggerDamage() => Read().UgTriggerDamage;
    internal static int ReadUxTriggerDamage() => Read().UxTriggerDamage;

    internal static void Register()
    {
        using (RitsuLibFramework.BeginModDataRegistration(Entry.HostModId))
        {
            RitsuLibFramework.GetDataStore(Entry.HostModId).Register<LinVisualSettings>(
                DataKey,
                "lin_visual_settings.json",
                SaveScope.Global,
                defaultFactory: () => new LinVisualSettings(),
                autoCreateIfMissing: true);
        }

        var beats = ModSettingsBindings.Global<LinVisualSettings, int>(
            Entry.HostModId, DataKey, settings => settings.U1BeatsPerPlay,
            (settings, value) => settings.U1BeatsPerPlay = value);
        var sfx = ModSettingsBindings.Global<LinVisualSettings, double>(
            Entry.HostModId, DataKey, settings => settings.SfxVolume,
            (settings, value) => settings.SfxVolume = value);
        var voice = ModSettingsBindings.Global<LinVisualSettings, double>(
            Entry.HostModId, DataKey, settings => settings.VoiceVolume,
            (settings, value) => settings.VoiceVolume = value);
        var voiceLanguage = ModSettingsBindings.Global<LinVisualSettings, string>(
            Entry.HostModId, DataKey, settings => settings.VoiceLanguage,
            (settings, value) => settings.VoiceLanguage = value);
        var uxCooldown = ModSettingsBindings.Global<LinVisualSettings, double>(
            Entry.HostModId, DataKey, settings => settings.UxCooldownSeconds,
            (settings, value) => settings.UxCooldownSeconds = value);
        var ugCooldown = ModSettingsBindings.Global<LinVisualSettings, double>(
            Entry.HostModId, DataKey, settings => settings.UgCooldownSeconds,
            (settings, value) => settings.UgCooldownSeconds = value);
        var battleReadyPortrait = ModSettingsBindings.Global<LinVisualSettings, bool>(
            Entry.HostModId, DataKey, settings => settings.BattleReadyPortraitEnabled, (settings, value) =>
            {
                settings.BattleReadyPortraitEnabled = value;
                LinBattleReady.ApplyPortraitSetting(value);
            });
        var collapse = ModSettingsBindings.Global<LinVisualSettings, bool>(
            Entry.HostModId, DataKey, settings => settings.CollapseEnabled,
            (settings, value) => settings.CollapseEnabled = value);
        var random = ModSettingsBindings.Global<LinVisualSettings, bool>(
            Entry.HostModId, DataKey, settings => settings.CollapseRandom,
            (settings, value) => settings.CollapseRandom = value);
        var illustration = ModSettingsBindings.Global<LinVisualSettings, int>(
            Entry.HostModId, DataKey, settings => settings.CollapseIllustration,
            (settings, value) => settings.CollapseIllustration = value);
        var performanceDiagnostics = ModSettingsBindings.Global<LinVisualSettings, bool>(
            Entry.HostModId, DataKey, settings => settings.Debug.PerformanceDiagnosticsEnabled,
            (settings, value) => settings.Debug.PerformanceDiagnosticsEnabled = value);
        var vfxDiagnostics = ModSettingsBindings.Global<LinVisualSettings, bool>(
            Entry.HostModId, DataKey, settings => settings.Debug.VfxDiagnosticsEnabled,
            (settings, value) => settings.Debug.VfxDiagnosticsEnabled = value);
        var cardPlayDiagnostics = ModSettingsBindings.Global<LinVisualSettings, bool>(
            Entry.HostModId, DataKey, settings => settings.Debug.CardPlayDiagnosticsEnabled,
            (settings, value) => settings.Debug.CardPlayDiagnosticsEnabled = value);
        var spineDiagnostics = ModSettingsBindings.Global<LinVisualSettings, bool>(
            Entry.HostModId, DataKey, settings => settings.Debug.SpineDiagnosticsEnabled,
            (settings, value) => settings.Debug.SpineDiagnosticsEnabled = value);
        var audioDiagnostics = ModSettingsBindings.Global<LinVisualSettings, bool>(
            Entry.HostModId, DataKey, settings => settings.Debug.AudioDiagnosticsEnabled,
            (settings, value) => settings.Debug.AudioDiagnosticsEnabled = value);

        RitsuLibFramework.RegisterModSettings(Entry.HostModId, page => page
            .WithTitle(Text("page.title", "琳"))
            .WithModDisplayName(Text("page.display_name", "琳"))
            .WithVisibleOnHostSurfaces(ModSettingsHostSurface.MainMenu | ModSettingsHostSurface.RunPause)
            .AddSection("visual", section => section
                .WithTitle(Text("section.visual.title", "视觉"))
                .AddToggle(
                    "battle_ready_portrait_enabled",
                    Text("entry.battle_ready_portrait_enabled.title", "显示背身立绘"),
                    battleReadyPortrait,
                    Text(
                        "entry.battle_ready_portrait_enabled.description",
                        "卡牌选中或打出时在角色旁显示背身立绘；默认开启。")))
            .AddSection("combat", section => section
                .WithTitle(Text("section.combat.title", "战斗演出"))
                .AddIntSlider(
                    "u1_beats_per_play",
                    Text("entry.u1_beats_per_play.title", "U1 每次演出的群攻段数"),
                    beats,
                    minValue: MinBeats,
                    maxValue: MaxBeats,
                    description: Text(
                        "entry.u1_beats_per_play.description",
                        "设为 1 时每段都播放 U1。默认每 2 段播放一次。"))
                .AddSlider(
                    "ug_cooldown_seconds",
                    Text("entry.ug_cooldown_seconds.title", "UG 演出冷却（秒）"),
                    ugCooldown,
                    minValue: 0,
                    maxValue: MaxCooldownSeconds,
                    step: 1,
                    valueFormatter: value => $"{value:0}s",
                    description: Text(
                        "entry.ug_cooldown_seconds.description",
                        "UG 演出由友纪大招牌触发。0 表示关闭冷却（每次释放均播放，默认 0 秒）；与 UX 冷却独立计时。"))
                .AddSlider(
                    "ux_cooldown_seconds",
                    Text("entry.ux_cooldown_seconds.title", "UX 演出冷却（秒）"),
                    uxCooldown,
                    minValue: 0,
                    maxValue: MaxCooldownSeconds,
                    step: 1,
                    valueFormatter: value => $"{value:0}s",
                    description: Text(
                        "entry.ux_cooldown_seconds.description",
                        "UX 演出由友纪大招牌触发。0 表示关闭冷却（每次释放均播放，默认 0 秒）；与 UG 冷却独立计时。")))
            .AddSection("collapse", section => section
                .WithTitle(Text("section.collapse.title", "死亡崩坏"))
                .AddToggle("collapse_enabled", Text("entry.collapse_enabled.title", "崩坏演出"), collapse)
                .AddToggle("collapse_random", Text("entry.collapse_random.title", "随机立绘"), random)
                .AddChoice(
                    "collapse_illustration",
                    Text("entry.collapse_illustration.title", "固定立绘"),
                    illustration,
                    [new(1, ModSettingsText.Literal("01")), new(2, ModSettingsText.Literal("02"))],
                    presentation: ModSettingsChoicePresentation.Dropdown)
                .WithEntryEnabledWhen("collapse_random", () => collapse.Read())
                .WithEntryEnabledWhen("collapse_illustration", () => collapse.Read() && !random.Read()))
            .AddSection("audio", section => section
                .WithTitle(Text("section.audio.title", "音频"))
                .AddSlider(
                    "sfx_volume",
                    Text("entry.sfx_volume.title", "音效音量"),
                    sfx, 0, 1, 0.05,
                    value => $"{value * 100:0}%")
                .AddSlider(
                    "voice_volume",
                    Text("entry.voice_volume.title", "语音音量"),
                    voice, 0, MaxVoiceVolume, 0.05,
                    value => $"{value * 100:0}%")
                .AddChoice(
                    "voice_language",
                    Text("entry.voice_language.title", "语音语言"),
                    voiceLanguage,
                    LinVoiceLanguages.CreateSettingsOptions(),
                    Text(
                        "entry.voice_language.description",
                        "缺少对应语音的条目会使用日语语音。"),
                    presentation: ModSettingsChoicePresentation.Dropdown))
            .AddSection("debug", section => section
                .WithTitle(Text("section.debug.title", "诊断"))
                .WithDescription(Text(
                    "section.debug.description",
                    "按需打开对应诊断日志；普通游戏建议保持关闭。"))
                .AddToggle(
                    "performance_diagnostics_enabled",
                    Text("entry.performance_diagnostics_enabled.title", "启用性能统计日志"),
                    performanceDiagnostics,
                    Text(
                        "entry.performance_diagnostics_enabled.description",
                        "记录两秒帧耗时窗口、慢帧、GC、显存和渲染阶段。"))
                .AddToggle(
                    "vfx_diagnostics_enabled",
                    Text("entry.vfx_diagnostics_enabled.title", "启用 VFX 诊断日志"),
                    vfxDiagnostics,
                    Text(
                        "entry.vfx_diagnostics_enabled.description",
                        "记录攻击、时间轴、特效生成和收尾事件。"))
                .AddToggle(
                    "card_play_diagnostics_enabled",
                    Text("entry.card_play_diagnostics_enabled.title", "启用出牌诊断日志"),
                    cardPlayDiagnostics,
                    Text(
                        "entry.card_play_diagnostics_enabled.description",
                        "记录卡牌实际开始出牌、目标和当前时间轴。"))
                .AddToggle(
                    "spine_diagnostics_enabled",
                    Text("entry.spine_diagnostics_enabled.title", "启用 Spine 动画监控"),
                    spineDiagnostics,
                    Text(
                        "entry.spine_diagnostics_enabled.description",
                        "记录动画触发、动画切换和人物坐标变化。"))
                .AddToggle(
                    "audio_diagnostics_enabled",
                    Text("entry.audio_diagnostics_enabled.title", "启用音频诊断日志"),
                    audioDiagnostics,
                    Text(
                        "entry.audio_diagnostics_enabled.description",
                        "记录琳实际启动的语音和音效资源."))),
            SettingsPageId);
    }

    private static ModSettingsText Text(string key, string fallback) =>
        LinSettingsLoc.Text(key, fallback);
}
