using STS2RitsuLib;

namespace chizuruCharacter.chizuruCharacterCode.Settings;

/// <summary>
/// 千鹤角色 VFX 特效设置的便捷访问类。
/// 封装从 RitsuLib 数据存储读取设置值的逻辑，供动画系统使用。
/// </summary>
public static class ChizuruVfxSettings
{
    /// <summary>
    /// 获取当前设置数据（从 RitsuLib 数据存储读取）
    /// </summary>
    private static ChizuruSettingsData? GetSettings()
    {
        try
        {
            var store = RitsuLibFramework.GetDataStore(ChizuruMainFile.HostModId);
            return store.Get<ChizuruSettingsData>(ChizuruMainFile.SettingsDataKey);
        }
        catch
        {
            return null;
        }
    }

    #region 音效开关

    /// <summary>
    /// 语音是否启用
    /// </summary>
    public static bool IsVoiceEnabled => GetSettings()?.VoiceEnabled ?? true;

    /// <summary>
    /// SFX 音效是否启用
    /// </summary>
    public static bool IsSfxEnabled => GetSettings()?.SfxEnabled ?? true;

    #endregion

    #region 攻击特效

    /// <summary>
    /// 攻击特效总开关是否开启
    /// </summary>
    public static bool IsAttackVfxEnabled => GetSettings()?.AttackVfxEnabled ?? true;

    /// <summary>
    /// 单体攻击特效是否开启（受总开关控制）
    /// </summary>
    public static bool IsSingleAttackVfxEnabled
    {
        get
        {
            var settings = GetSettings();
            if (settings == null) return true;
            return settings.AttackVfxEnabled && settings.SingleAttackVfxEnabled;
        }
    }

    /// <summary>
    /// 群体攻击特效是否开启（受总开关控制）
    /// </summary>
    public static bool IsAllEnemiesAttackVfxEnabled
    {
        get
        {
            var settings = GetSettings();
            if (settings == null) return true;
            return settings.AttackVfxEnabled && settings.AllEnemiesAttackVfxEnabled;
        }
    }

    #endregion

    #region 技能特效

    /// <summary>
    /// 技能特效总开关是否开启
    /// </summary>
    public static bool IsSkillVfxEnabled => GetSettings()?.SkillVfxEnabled ?? true;

    /// <summary>
    /// 对自身/友方技能特效是否开启（受总开关控制）
    /// </summary>
    public static bool IsSelfBuffSkillVfxEnabled
    {
        get
        {
            var settings = GetSettings();
            if (settings == null) return true;
            return settings.SkillVfxEnabled && settings.SelfBuffSkillVfxEnabled;
        }
    }

    /// <summary>
    /// 对敌技能特效是否开启（受总开关控制）
    /// </summary>
    public static bool IsOffensiveSkillVfxEnabled
    {
        get
        {
            var settings = GetSettings();
            if (settings == null) return true;
            return settings.SkillVfxEnabled && settings.OffensiveSkillVfxEnabled;
        }
    }

    #endregion

    #region 能力特效

    /// <summary>
    /// 能力（Power）特效是否开启
    /// </summary>
    public static bool IsPowerVfxEnabled => GetSettings()?.PowerVfxEnabled ?? true;

    #endregion
}
