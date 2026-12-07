using System.Xml;
using chizuruCharacter.chizuruCharacterCode.Vfx.Models;
using Godot;

namespace chizuruCharacter.chizuruCharacterCode.Vfx.Parsers;

/// <summary>
/// .cfx 复合特效文件解析器
/// 
/// .cfx 是 PLIST XML 格式，包含 info + primitive 数组
/// 每个 primitive 元素描述一个特效层（粒子/Spine/精灵）
/// </summary>
public static class CfxParser
{
    /// <summary>
    /// 解析 .cfx 文件
    /// </summary>
    /// <param name="filePath">文件路径</param>
    /// <returns>复合特效配置</returns>
    public static CompositeVfxConfig? Parse(string filePath)
    {
        if (!File.Exists(filePath))
        {
            GD.PrintErr($"[CfxParser] File not found: {filePath}");
            return null;
        }

        try
        {
            var doc = new XmlDocument();
            doc.Load(filePath);

            var config = new CompositeVfxConfig
            {
                Name = Path.GetFileNameWithoutExtension(filePath)
            };

            // 查找 primitive 数组
            var primitiveNodes = doc.SelectNodes("//key[text()='primitive']/following-sibling::array[1]/dict");
            if (primitiveNodes == null)
            {
                GD.PrintErr($"[CfxParser] No primitive array found in: {filePath}");
                return null;
            }

            foreach (XmlNode dictNode in primitiveNodes)
            {
                var layer = ParseLayer(dictNode);
                if (layer != null)
                    config.Layers.Add(layer);
            }

            // 按 ZIndex 排序
            config.Layers.Sort((a, b) => a.ZIndex.CompareTo(b.ZIndex));

            GD.Print($"[CfxParser] Parsed '{config.Name}' with {config.Layers.Count} layers");
            return config;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[CfxParser] Failed to parse {filePath}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 从字符串解析（用于测试或内嵌配置）
    /// </summary>
    public static CompositeVfxConfig? ParseFromString(string xmlContent, string name = "inline")
    {
        try
        {
            var doc = new XmlDocument();
            doc.LoadXml(xmlContent);

            var config = new CompositeVfxConfig { Name = name };

            var primitiveNodes = doc.SelectNodes("//key[text()='primitive']/following-sibling::array[1]/dict");
            if (primitiveNodes == null) return config;

            foreach (XmlNode dictNode in primitiveNodes)
            {
                var layer = ParseLayer(dictNode);
                if (layer != null)
                    config.Layers.Add(layer);
            }

            config.Layers.Sort((a, b) => a.ZIndex.CompareTo(b.ZIndex));
            return config;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[CfxParser] Failed to parse inline XML: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 解析单个层级配置
    /// </summary>
    private static VfxLayerConfig? ParseLayer(XmlNode dictNode)
    {
        var layer = new VfxLayerConfig();
        var keys = dictNode.SelectNodes("key");
        if (keys == null) return null;

        foreach (XmlNode keyNode in keys)
        {
            var keyName = keyNode.InnerText.Trim();
            var valueNode = keyNode.NextSibling;
            while (valueNode != null && valueNode.NodeType == XmlNodeType.Whitespace)
                valueNode = valueNode.NextSibling;

            if (valueNode == null) continue;

            var valueText = valueNode.InnerText.Trim();

            switch (keyName)
            {
                case "source":
                    layer.SourceName = valueText;
                    break;

                case "ani":
                    if (!string.IsNullOrEmpty(valueText))
                        layer.AnimationName = valueText;
                    break;

                case "format":
                    layer.Format = valueText.ToLowerInvariant() switch
                    {
                        "particle" => VfxFormat.Particle,
                        "spine" => VfxFormat.Spine,
                        "sprite" => VfxFormat.Sprite,
                        _ => VfxFormat.Sprite
                    };
                    break;

                case "x":
                    if (float.TryParse(valueText, out float x))
                        layer.Offset = new Vector2(x, layer.Offset.Y);
                    break;

                case "y":
                    if (float.TryParse(valueText, out float y))
                        layer.Offset = new Vector2(layer.Offset.X, y);
                    break;

                case "z":
                    if (int.TryParse(valueText, out int z))
                        layer.ZIndex = z;
                    break;

                case "opacity":
                    if (float.TryParse(valueText, out float opacity))
                        layer.Opacity = opacity;
                    break;

                case "scale":
                    layer.Scale = ParseScale(valueText);
                    break;

                case "rotate":
                    if (float.TryParse(valueText, out float rotate))
                        layer.Rotation = rotate;
                    break;

                case "color":
                    layer.TintColor = ParseColor(valueText);
                    break;

                case "delay":
                    // 延迟值是毫秒，转换为秒
                    if (float.TryParse(valueText, out float delay))
                        layer.Delay = delay / 1000f;
                    break;

                case "repeat":
                    if (int.TryParse(valueText, out int repeat))
                        layer.Repeat = repeat > 0;
                    break;

                case "lifeTime":
                    // 生命周期是毫秒，转换为秒
                    if (float.TryParse(valueText, out float lifeTime))
                        layer.LifeTime = lifeTime / 1000f;
                    break;

                case "attach":
                    if (!string.IsNullOrEmpty(valueText))
                        layer.AttachMode = valueText;
                    break;

                case "shader":
                    if (!string.IsNullOrEmpty(valueText))
                        layer.ShaderName = valueText;
                    break;
            }
        }

        // 验证：source 不能为空
        if (string.IsNullOrEmpty(layer.SourceName))
            return null;

        return layer;
    }

    /// <summary>
    /// 解析缩放字符串 "x,y"
    /// </summary>
    private static Vector2 ParseScale(string scaleText)
    {
        if (string.IsNullOrWhiteSpace(scaleText))
            return Vector2.One;

        var parts = scaleText.Split(',');
        if (parts.Length >= 2 &&
            float.TryParse(parts[0], out float sx) &&
            float.TryParse(parts[1], out float sy))
        {
            return new Vector2(sx, sy);
        }

        // 单个值
        if (float.TryParse(scaleText, out float s))
            return new Vector2(s, s);

        return Vector2.One;
    }

    /// <summary>
    /// 解析颜色字符串 "R,G,B,A"
    /// </summary>
    private static Color? ParseColor(string colorText)
    {
        if (string.IsNullOrWhiteSpace(colorText))
            return null;

        var parts = colorText.Split(',');
        if (parts.Length >= 3 &&
            float.TryParse(parts[0], out float r) &&
            float.TryParse(parts[1], out float g) &&
            float.TryParse(parts[2], out float b))
        {
            float a = parts.Length >= 4 && float.TryParse(parts[3], out float alpha) ? alpha : 1f;
            return new Color(r, g, b, a);
        }

        return null;
    }

    /// <summary>
    /// 批量解析目录中的所有 .cfx 文件
    /// </summary>
    public static Dictionary<string, CompositeVfxConfig> ParseDirectory(string directoryPath)
    {
        var result = new Dictionary<string, CompositeVfxConfig>();

        if (!Directory.Exists(directoryPath))
        {
            GD.PrintErr($"[CfxParser] Directory not found: {directoryPath}");
            return result;
        }

        var files = Directory.GetFiles(directoryPath, "*.cfx", SearchOption.TopDirectoryOnly);
        foreach (var file in files)
        {
            var config = Parse(file);
            if (config != null)
            {
                result[config.Name] = config;
            }
        }

        GD.Print($"[CfxParser] Parsed {result.Count} .cfx files from {directoryPath}");
        return result;
    }
}
