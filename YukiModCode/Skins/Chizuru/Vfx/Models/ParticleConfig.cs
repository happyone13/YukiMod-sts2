using Godot;

namespace chizuruCharacter.chizuruCharacterCode.Vfx.Models;

/// <summary>
/// 粒子发射器类型
/// </summary>
public enum ParticleEmitterType
{
    /// <summary>重力型（点发射，受重力影响）</summary>
    Gravity = 0,
    /// <summary>半径/轨道型（放射状）</summary>
    Radius = 1
}

/// <summary>
/// 单个粒子发射器配置
/// 对应 .particle 文件中 emitters 数组的一个元素
/// </summary>
public class ParticleEmitterConfig
{
    /// <summary>发射器名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>是否禁用</summary>
    public bool Disabled { get; set; }

    // ========== 基础参数 ==========

    /// <summary>发射角度（度）</summary>
    public float Angle { get; set; }

    /// <summary>发射角度变化范围</summary>
    public float AngleVariance { get; set; }

    /// <summary>发射器类型：0=Gravity, 1=Radius</summary>
    public ParticleEmitterType EmitterType { get; set; }

    /// <summary>位置类型</summary>
    public int PositionType { get; set; }

    /// <summary>燃烧类型</summary>
    public int BurningType { get; set; }

    // ========== 发射控制 ==========

    /// <summary>是否预热</summary>
    public bool Prewarm { get; set; }

    /// <summary>启动延迟（秒）</summary>
    public float StartDelay { get; set; }

    /// <summary>启动延迟变化</summary>
    public float StartDelayVariance { get; set; }

    /// <summary>发射间隔（秒）</summary>
    public float Interval { get; set; }

    /// <summary>重复次数</summary>
    public int Repeat { get; set; }

    /// <summary>持续时间（秒，-1 表示无限）</summary>
    public float Duration { get; set; }

    /// <summary>发射速率（每秒粒子数）</summary>
    public float EmissionRate { get; set; }

    /// <summary>最大粒子数</summary>
    public int MaxParticles { get; set; }

    // ========== 粒子生命周期 ==========

    /// <summary>粒子寿命（秒）</summary>
    public float ParticleLifespan { get; set; }

    /// <summary>粒子寿命变化</summary>
    public float ParticleLifespanVariance { get; set; }

    // ========== 颜色 ==========

    /// <summary>起始颜色</summary>
    public Color StartColor { get; set; }

    /// <summary>起始颜色变化</summary>
    public Color StartColorVariance { get; set; }

    /// <summary>结束颜色</summary>
    public Color FinishColor { get; set; }

    /// <summary>结束颜色变化</summary>
    public Color FinishColorVariance { get; set; }

    /// <summary>颜色渐变列表（多组 blend 字符串解析后的结果）</summary>
    public List<ColorBlend> ColorBlends { get; set; } = new();

    // ========== 大小 ==========

    /// <summary>起始粒子大小</summary>
    public float StartParticleSize { get; set; }

    /// <summary>起始粒子大小变化</summary>
    public float StartParticleSizeVariance { get; set; }

    /// <summary>结束粒子大小</summary>
    public float FinishParticleSize { get; set; }

    /// <summary>结束粒子大小变化</summary>
    public float FinishParticleSizeVariance { get; set; }

    // ========== 运动 ==========

    /// <summary>速度</summary>
    public float Speed { get; set; }

    /// <summary>速度变化</summary>
    public float SpeedVariance { get; set; }

    /// <summary>重力向量</summary>
    public Vector2 Gravity { get; set; }

    /// <summary>径向加速度</summary>
    public float RadialAcceleration { get; set; }

    /// <summary>径向加速度变化</summary>
    public float RadialAccelerationVariance { get; set; }

    /// <summary>切向加速度</summary>
    public float TangentialAcceleration { get; set; }

    /// <summary>切向加速度变化</summary>
    public float TangentialAccelerationVariance { get; set; }

    // ========== 半径型专用 ==========

    /// <summary>最大半径</summary>
    public float MaxRadius { get; set; }

    /// <summary>最大半径变化</summary>
    public float MaxRadiusVariance { get; set; }

    /// <summary>最小半径</summary>
    public float MinRadius { get; set; }

    /// <summary>最小半径变化</summary>
    public float MinRadiusVariance { get; set; }

    /// <summary>每秒旋转角度</summary>
    public float RotatePerSecond { get; set; }

    /// <summary>每秒旋转角度变化</summary>
    public float RotatePerSecondVariance { get; set; }

    // ========== 源位置 ==========

    /// <summary>发射源位置</summary>
    public Vector2 SourcePosition { get; set; }

    /// <summary>发射源位置变化</summary>
    public Vector2 SourcePositionVariance { get; set; }

    // ========== 旋转 ==========

    /// <summary>起始旋转</summary>
    public float RotationStart { get; set; }

    /// <summary>起始旋转变化</summary>
    public float RotationStartVariance { get; set; }

    /// <summary>旋转方向</summary>
    public float RotationDir { get; set; }

    /// <summary>旋转方向变化</summary>
    public float RotationDirVariance { get; set; }

    // ========== 混合与纹理 ==========

    /// <summary>混合源因子（OpenGL 枚举值）</summary>
    public int BlendFuncSource { get; set; }

    /// <summary>混合目标因子（OpenGL 枚举值）</summary>
    public int BlendFuncDestination { get; set; }

    /// <summary>纹理文件名（.sct 格式）</summary>
    public string TextureFileName { get; set; } = string.Empty;

    /// <summary>整体缩放</summary>
    public float Scale { get; set; } = 1f;

    /// <summary>
    /// 获取 Godot 混合模式
    /// </summary>
    public CanvasItemMaterial.BlendModeEnum GetGodotBlendMode()
    {
        // Src=770(GL_SRC_ALPHA), Dst=1(GL_ONE) → Additive
        if (BlendFuncSource == 770 && BlendFuncDestination == 1)
            return CanvasItemMaterial.BlendModeEnum.Add;

        // Src=770, Dst=771(GL_ONE_MINUS_SRC_ALPHA) → Mix (Normal)
        if (BlendFuncSource == 770 && BlendFuncDestination == 771)
            return CanvasItemMaterial.BlendModeEnum.Mix;

        // Src=1(GL_ONE), Dst=771 → Sub
        if (BlendFuncSource == 1 && BlendFuncDestination == 771)
            return CanvasItemMaterial.BlendModeEnum.Sub;

        // 默认 Additive（大多数粒子特效都是）
        return CanvasItemMaterial.BlendModeEnum.Add;
    }

    /// <summary>
    /// 计算 Godot CPUParticles2D 的 Amount
    /// 根据发射率和寿命估算
    /// </summary>
    public int GetGodotAmount()
    {
        if (EmissionRate > 0 && ParticleLifespan > 0)
        {
            int calculated = (int)(EmissionRate * ParticleLifespan);
            return System.Math.Min(calculated, MaxParticles);
        }
        return MaxParticles;
    }
}

/// <summary>
/// 粒子特效配置（完整 .particle 文件）
/// 包含一个或多个发射器
/// </summary>
public class ParticleConfig
{
    /// <summary>配置名称（文件名去掉扩展名）</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>发射器列表</summary>
    public List<ParticleEmitterConfig> Emitters { get; set; } = new();

    /// <summary>
    /// 获取启用的发射器
    /// </summary>
    public List<ParticleEmitterConfig> GetEnabledEmitters()
    {
        return Emitters.FindAll(e => !e.Disabled);
    }

    /// <summary>
    /// 获取最大粒子数（所有发射器之和）
    /// </summary>
    public int GetTotalMaxParticles()
    {
        int total = 0;
        foreach (var e in Emitters)
        {
            if (!e.Disabled)
                total += e.MaxParticles;
        }
        return total;
    }
}
