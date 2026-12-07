namespace chizuruCharacter.chizuruCharacterCode.Vfx.Models;

/// <summary>
/// 复合特效配置
/// 对应一个 .cfx 文件的完整内容
/// </summary>
public class CompositeVfxConfig
{
    /// <summary>特效名称（文件名去掉扩展名）</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>特效层级列表（按 ZIndex 排序）</summary>
    public List<VfxLayerConfig> Layers { get; set; } = new();

    /// <summary>
    /// 获取指定格式的所有层级
    /// </summary>
    public List<VfxLayerConfig> GetLayersByFormat(VfxFormat format)
    {
        return Layers.FindAll(l => l.Format == format);
    }

    /// <summary>
    /// 获取所有粒子层级
    /// </summary>
    public List<VfxLayerConfig> GetParticleLayers()
    {
        return GetLayersByFormat(VfxFormat.Particle);
    }

    /// <summary>
    /// 获取所有 Spine 层级
    /// </summary>
    public List<VfxLayerConfig> GetSpineLayers()
    {
        return GetLayersByFormat(VfxFormat.Spine);
    }

    /// <summary>
    /// 获取最大延迟时间（秒）
    /// </summary>
    public float GetMaxDelay()
    {
        float max = 0f;
        foreach (var layer in Layers)
        {
            if (layer.Delay > max)
                max = layer.Delay;
        }
        return max;
    }

    /// <summary>
    /// 计算特效总持续时间（最大延迟 + 最大生命周期）
    /// </summary>
    public float GetTotalDuration()
    {
        float maxEndTime = 0f;
        foreach (var layer in Layers)
        {
            float endTime = layer.Delay + (layer.LifeTime > 0 ? layer.LifeTime : 1f);
            if (endTime > maxEndTime)
                maxEndTime = endTime;
        }
        return maxEndTime;
    }
}
