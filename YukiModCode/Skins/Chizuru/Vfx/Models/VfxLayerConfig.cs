using Godot;

namespace chizuruCharacter.chizuruCharacterCode.Vfx.Models;

/// <summary>
/// VFX 层格式类型
/// </summary>
public enum VfxFormat
{
    Particle,
    Spine,
    Sprite
}

/// <summary>
/// 复合特效中的单个层级配置
/// 对应 .cfx 文件中 primitive 数组的一个元素
/// </summary>
public class VfxLayerConfig
{
    /// <summary>资源源名称（如粒子文件名或 Spine 动画名）</summary>
    public string SourceName { get; set; } = string.Empty;

    /// <summary>Spine 动画名（仅 Spine 格式使用）</summary>
    public string? AnimationName { get; set; }

    /// <summary>格式类型：particle / spine / sprite</summary>
    public VfxFormat Format { get; set; }

    /// <summary>相对于施法者的位置偏移（Cocos 坐标系，Y向上）</summary>
    public Vector2 Offset { get; set; }

    /// <summary>旋转角度（度，Cocos 逆时针为正，需转换）</summary>
    public float Rotation { get; set; }

    /// <summary>缩放</summary>
    public Vector2 Scale { get; set; } = Vector2.One;

    /// <summary>Z轴层级（越大越靠前）</summary>
    public int ZIndex { get; set; }

    /// <summary>透明度 (0-1)</summary>
    public float Opacity { get; set; } = 1f;

    /// <summary>颜色叠加（如果有）</summary>
    public Color? TintColor { get; set; }

    /// <summary>延迟启动时间（毫秒 → 转换为秒）</summary>
    public float Delay { get; set; }

    /// <summary>生命周期（毫秒 → 转换为秒），0 表示自动</summary>
    public float LifeTime { get; set; }

    /// <summary>是否循环重复</summary>
    public bool Repeat { get; set; }

    /// <summary>附着模式（如果有）</summary>
    public string? AttachMode { get; set; }

    /// <summary>Shader 名称（如果有）</summary>
    public string? ShaderName { get; set; }

    /// <summary>
    /// 获取转换到 Godot 坐标系后的偏移
    /// Cocos Y向上 → Godot Y向下
    /// </summary>
    public Vector2 GetGodotOffset()
    {
        return new Vector2(Offset.X, -Offset.Y);
    }

    /// <summary>
    /// 获取转换到 Godot 坐标系后的旋转
    /// Cocos 逆时针为正 → Godot 顺时针为正
    /// </summary>
    public float GetGodotRotation()
    {
        return -Rotation;
    }
}
