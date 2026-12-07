using Godot;

namespace chizuruCharacter.chizuruCharacterCode.Vfx.Models;

/// <summary>
/// 颜色渐变关键点
/// 对应 .particle 中 colorBlends 的一个时间点
/// </summary>
public readonly struct ColorBlend
{
    /// <summary>时间位置 (0-1)</summary>
    public float Time { get; }

    /// <summary>颜色值</summary>
    public Color Color { get; }

    public ColorBlend(float time, Color color)
    {
        Time = time;
        Color = color;
    }

    /// <summary>
    /// 从 colorBlends 字符串解析
    /// 格式: "time,R,G,B,A;time,R,G,B,A;..."
    /// </summary>
    public static List<ColorBlend> ParseBlends(string blendString)
    {
        var result = new List<ColorBlend>();
        if (string.IsNullOrWhiteSpace(blendString))
            return result;

        var segments = blendString.Split(';', System.StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            var parts = segment.Split(',');
            if (parts.Length >= 5 &&
                float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float time) &&
                float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float r) &&
                float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float g) &&
                float.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float b) &&
                float.TryParse(parts[4], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float a))
            {
                result.Add(new ColorBlend(time, new Color(r, g, b, a)));
            }
        }

        return result;
    }

    /// <summary>
    /// 将多个 colorBlends 字符串合并为一组 Gradient 可用的颜色点
    /// 取所有字符串中颜色数量的最大值，按索引合并
    /// </summary>
    public static List<ColorBlend> MergeBlends(List<string> blendStrings)
    {
        var result = new List<ColorBlend>();
        if (blendStrings == null || blendStrings.Count == 0)
            return result;

        // 解析所有 blend 字符串
        var allBlends = new List<List<ColorBlend>>();
        int maxCount = 0;
        foreach (var bs in blendStrings)
        {
            var blends = ParseBlends(bs);
            allBlends.Add(blends);
            if (blends.Count > maxCount)
                maxCount = blends.Count;
        }

        // 按时间位置合并（取平均颜色）
        for (int i = 0; i < maxCount; i++)
        {
            float timeSum = 0f;
            float rSum = 0f, gSum = 0f, bSum = 0f, aSum = 0f;
            int count = 0;

            foreach (var blends in allBlends)
            {
                if (i < blends.Count)
                {
                    var blend = blends[i];
                    timeSum += blend.Time;
                    rSum += blend.Color.R;
                    gSum += blend.Color.G;
                    bSum += blend.Color.B;
                    aSum += blend.Color.A;
                    count++;
                }
            }

            if (count > 0)
            {
                result.Add(new ColorBlend(
                    timeSum / count,
                    new Color(rSum / count, gSum / count, bSum / count, aSum / count)
                ));
            }
        }

        return result;
    }
}
