using YukiMod.YukiModCode.Mechanics.Settings;

namespace chizuruCharacter.chizuruCharacterCode.Settings;

/// <summary>
/// 千鹤皮肤 VFX/音频设置适配层：直接遵循 YukiMod 自身设置（不再注册或覆盖独立设置页）。
/// </summary>
public static class ChizuruVfxSettings
{
    public static bool IsVoiceEnabled => YukiModSharedSettings.VoiceVolume > 0.001f;

    public static bool IsSfxEnabled => YukiModSharedSettings.VoiceVolume > 0.001f;

    public static bool IsAttackVfxEnabled => YukiModSharedSettings.CombatEffectsEnabled;

    public static bool IsSingleAttackVfxEnabled => YukiModSharedSettings.CombatEffectsEnabled;

    public static bool IsAllEnemiesAttackVfxEnabled => YukiModSharedSettings.CombatEffectsEnabled;

    public static bool IsSkillVfxEnabled => YukiModSharedSettings.CombatEffectsEnabled;

    public static bool IsSelfBuffSkillVfxEnabled => YukiModSharedSettings.CombatEffectsEnabled;

    public static bool IsOffensiveSkillVfxEnabled => YukiModSharedSettings.CombatEffectsEnabled;

    public static bool IsPowerVfxEnabled => YukiModSharedSettings.CombatEffectsEnabled;
}
