namespace chizuruCharacter.chizuruCharacterCode.Settings;

/// <summary>
/// 千鹤 Mod 的持久化设置数据模型
/// </summary>
public class ChizuruSettingsData
{
    /// <summary>
    /// SFX 音效音量倍率（0.0 ~ 1.0），默认 0.7（70%）
    /// </summary>
    public double SfxVolume { get; set; } = 0.7;

    /// <summary>
    /// 角色语音音量倍率（0.0 ~ 1.0），默认 1.0（100%）
    /// 独立于 SFX 音量，用于调节攻击/受击/技能语音
    /// </summary>
    public double VoiceVolume { get; set; } = 1.0;

    /// <summary>
    /// 卡牌额外特效是否启用（默认开启）
    /// </summary>
    public bool CardEffectsEnabled { get; set; } = true;

    #region 音效开关

    /// <summary>
    /// 语音是否启用（默认开启）
    /// </summary>
    public bool VoiceEnabled { get; set; } = true;

    /// <summary>
    /// SFX 音效是否启用（默认开启）
    /// </summary>
    public bool SfxEnabled { get; set; } = true;

    #endregion

    #region VFX 特效开关

    /// <summary>
    /// 攻击特效总开关（默认开启）
    /// </summary>
    public bool AttackVfxEnabled { get; set; } = true;

    /// <summary>
    /// 单体攻击特效开关（默认开启）
    /// </summary>
    public bool SingleAttackVfxEnabled { get; set; } = true;

    /// <summary>
    /// 群体攻击特效开关（默认开启）
    /// </summary>
    public bool AllEnemiesAttackVfxEnabled { get; set; } = true;

    /// <summary>
    /// 技能特效总开关（默认开启）
    /// </summary>
    public bool SkillVfxEnabled { get; set; } = true;

    /// <summary>
    /// 对自身/友方技能特效开关（默认开启）
    /// </summary>
    public bool SelfBuffSkillVfxEnabled { get; set; } = true;

    /// <summary>
    /// 对敌技能特效开关（默认开启）
    /// </summary>
    public bool OffensiveSkillVfxEnabled { get; set; } = true;

    /// <summary>
    /// 能力（Power）特效开关（默认开启）
    /// </summary>
    public bool PowerVfxEnabled { get; set; } = true;

    #endregion
}
