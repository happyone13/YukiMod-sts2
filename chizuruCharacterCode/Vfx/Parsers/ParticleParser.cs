using System.Xml;
using chizuruCharacter.chizuruCharacterCode.Vfx.Models;
using Godot;

namespace chizuruCharacter.chizuruCharacterCode.Vfx.Parsers;

/// <summary>
/// .particle 粒子特效文件解析器
/// 
/// .particle 是 PLIST XML 格式，包含 emitters 数组
/// 每个 emitter 元素描述一个粒子发射器的完整配置
/// 支持多发射器（一个 .particle 文件可包含多个 emitter）
/// </summary>
public static class ParticleParser
{
    /// <summary>
    /// 解析 .particle 文件
    /// </summary>
    /// <param name="filePath">文件路径</param>
    /// <returns>粒子特效配置</returns>
    public static ParticleConfig? Parse(string filePath)
    {
        if (!File.Exists(filePath))
        {
            GD.PrintErr($"[ParticleParser] File not found: {filePath}");
            return null;
        }

        try
        {
            var doc = new XmlDocument();
            doc.Load(filePath);

            var config = new ParticleConfig
            {
                Name = Path.GetFileNameWithoutExtension(filePath)
            };

            // 查找 emitters 数组
            var emitterNodes = doc.SelectNodes("//key[text()='emitters']/following-sibling::array[1]/dict");
            if (emitterNodes == null || emitterNodes.Count == 0)
            {
                GD.PrintErr($"[ParticleParser] No emitters found in: {filePath}");
                return config;
            }

            foreach (XmlNode dictNode in emitterNodes)
            {
                var emitter = ParseEmitter(dictNode);
                if (emitter != null)
                    config.Emitters.Add(emitter);
            }

            GD.Print($"[ParticleParser] Parsed '{config.Name}' with {config.Emitters.Count} emitters");
            return config;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ParticleParser] Failed to parse {filePath}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 从字符串解析（用于测试或内嵌配置）
    /// </summary>
    public static ParticleConfig? ParseFromString(string xmlContent, string name = "inline")
    {
        try
        {
            var doc = new XmlDocument();
            doc.LoadXml(xmlContent);

            var config = new ParticleConfig { Name = name };

            var emitterNodes = doc.SelectNodes("//key[text()='emitters']/following-sibling::array[1]/dict");
            if (emitterNodes == null) return config;

            foreach (XmlNode dictNode in emitterNodes)
            {
                var emitter = ParseEmitter(dictNode);
                if (emitter != null)
                    config.Emitters.Add(emitter);
            }

            return config;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ParticleParser] Failed to parse inline XML: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 解析单个发射器配置
    /// </summary>
    private static ParticleEmitterConfig? ParseEmitter(XmlNode dictNode)
    {
        var emitter = new ParticleEmitterConfig();
        var keys = dictNode.SelectNodes("key");
        if (keys == null) return null;

        // 临时存储 colorBlends 字符串列表
        var colorBlendStrings = new List<string>();

        foreach (XmlNode keyNode in keys)
        {
            var keyName = keyNode.InnerText.Trim();
            var valueNode = keyNode.NextSibling;
            while (valueNode != null && valueNode.NodeType == XmlNodeType.Whitespace)
                valueNode = valueNode.NextSibling;

            if (valueNode == null) continue;

            // colorBlends 是 array 类型，需要特殊处理
            if (keyName == "colorBlends")
            {
                colorBlendStrings = ParseColorBlendsArray(valueNode);
                continue;
            }

            var valueText = valueNode.InnerText.Trim();
            ParseEmitterProperty(emitter, keyName, valueText, valueNode.Name);
        }

        // 解析 colorBlends
        if (colorBlendStrings.Count > 0)
        {
            emitter.ColorBlends = ColorBlend.MergeBlends(colorBlendStrings);
        }

        return emitter;
    }

    /// <summary>
    /// 解析发射器属性
    /// </summary>
    private static void ParseEmitterProperty(ParticleEmitterConfig emitter, string keyName, string valueText, string nodeType)
    {
        switch (keyName)
        {
            // 基础标识
            case "name":
                emitter.Name = valueText;
                break;

            case "disable":
                emitter.Disabled = valueText.Equals("true", StringComparison.OrdinalIgnoreCase);
                break;

            // 角度
            case "angle":
                emitter.Angle = ParseFloat(valueText);
                break;

            case "angleVariance":
                emitter.AngleVariance = ParseFloat(valueText);
                break;

            // 发射器类型
            case "emitterType":
                if (int.TryParse(valueText, out int et))
                    emitter.EmitterType = (ParticleEmitterType)et;
                break;

            case "positionType":
                if (int.TryParse(valueText, out int pt))
                    emitter.PositionType = pt;
                break;

            case "burningType":
                if (int.TryParse(valueText, out int bt))
                    emitter.BurningType = bt;
                break;

            // 发射控制
            case "prewarm":
                emitter.Prewarm = valueText.Equals("true", StringComparison.OrdinalIgnoreCase);
                break;

            case "startDelay":
                emitter.StartDelay = ParseFloat(valueText);
                break;

            case "startDelayVar":
                emitter.StartDelayVariance = ParseFloat(valueText);
                break;

            case "interval":
                emitter.Interval = ParseFloat(valueText);
                break;

            case "repeat":
                if (int.TryParse(valueText, out int repeat))
                    emitter.Repeat = repeat;
                break;

            case "duration":
                emitter.Duration = ParseFloat(valueText);
                break;

            case "emissionRate":
                emitter.EmissionRate = ParseFloat(valueText);
                break;

            case "maxParticles":
                if (float.TryParse(valueText, out float mp))
                    emitter.MaxParticles = (int)mp;
                break;

            // 生命周期
            case "particleLifespan":
                emitter.ParticleLifespan = ParseFloat(valueText);
                break;

            case "particleLifespanVariance":
                emitter.ParticleLifespanVariance = ParseFloat(valueText);
                break;

            // 起始颜色
            case "startColorRed":
                emitter.StartColor = emitter.StartColor with { R = ParseFloat(valueText) };
                break;
            case "startColorGreen":
                emitter.StartColor = emitter.StartColor with { G = ParseFloat(valueText) };
                break;
            case "startColorBlue":
                emitter.StartColor = emitter.StartColor with { B = ParseFloat(valueText) };
                break;
            case "startColorAlpha":
                emitter.StartColor = emitter.StartColor with { A = ParseFloat(valueText) };
                break;

            // 起始颜色变化
            case "startColorVarianceRed":
                emitter.StartColorVariance = emitter.StartColorVariance with { R = ParseFloat(valueText) };
                break;
            case "startColorVarianceGreen":
                emitter.StartColorVariance = emitter.StartColorVariance with { G = ParseFloat(valueText) };
                break;
            case "startColorVarianceBlue":
                emitter.StartColorVariance = emitter.StartColorVariance with { B = ParseFloat(valueText) };
                break;
            case "startColorVarianceAlpha":
                emitter.StartColorVariance = emitter.StartColorVariance with { A = ParseFloat(valueText) };
                break;

            // 结束颜色
            case "finishColorRed":
                emitter.FinishColor = emitter.FinishColor with { R = ParseFloat(valueText) };
                break;
            case "finishColorGreen":
                emitter.FinishColor = emitter.FinishColor with { G = ParseFloat(valueText) };
                break;
            case "finishColorBlue":
                emitter.FinishColor = emitter.FinishColor with { B = ParseFloat(valueText) };
                break;
            case "finishColorAlpha":
                emitter.FinishColor = emitter.FinishColor with { A = ParseFloat(valueText) };
                break;

            // 结束颜色变化
            case "finishColorVarianceRed":
                emitter.FinishColorVariance = emitter.FinishColorVariance with { R = ParseFloat(valueText) };
                break;
            case "finishColorVarianceGreen":
                emitter.FinishColorVariance = emitter.FinishColorVariance with { G = ParseFloat(valueText) };
                break;
            case "finishColorVarianceBlue":
                emitter.FinishColorVariance = emitter.FinishColorVariance with { B = ParseFloat(valueText) };
                break;
            case "finishColorVarianceAlpha":
                emitter.FinishColorVariance = emitter.FinishColorVariance with { A = ParseFloat(valueText) };
                break;

            // 大小
            case "startParticleSize":
                emitter.StartParticleSize = ParseFloat(valueText);
                break;

            case "startParticleSizeVariance":
                emitter.StartParticleSizeVariance = ParseFloat(valueText);
                break;

            case "finishParticleSize":
                emitter.FinishParticleSize = ParseFloat(valueText);
                break;

            case "finishParticleSizeVariance":
                emitter.FinishParticleSizeVariance = ParseFloat(valueText);
                break;

            // 运动
            case "speed":
                emitter.Speed = ParseFloat(valueText);
                break;

            case "speedVariance":
                emitter.SpeedVariance = ParseFloat(valueText);
                break;

            case "gravityx":
                emitter.Gravity = new Vector2(ParseFloat(valueText), emitter.Gravity.Y);
                break;

            case "gravityy":
                emitter.Gravity = new Vector2(emitter.Gravity.X, ParseFloat(valueText));
                break;

            case "radialAcceleration":
                emitter.RadialAcceleration = ParseFloat(valueText);
                break;

            case "radialAccelVariance":
                emitter.RadialAccelerationVariance = ParseFloat(valueText);
                break;

            case "tangentialAcceleration":
                emitter.TangentialAcceleration = ParseFloat(valueText);
                break;

            case "tangentialAccelVariance":
                emitter.TangentialAccelerationVariance = ParseFloat(valueText);
                break;

            // 半径型专用
            case "maxRadius":
                emitter.MaxRadius = ParseFloat(valueText);
                break;

            case "maxRadiusVariance":
                emitter.MaxRadiusVariance = ParseFloat(valueText);
                break;

            case "minRadius":
                emitter.MinRadius = ParseFloat(valueText);
                break;

            case "minRadiusVariance":
                emitter.MinRadiusVariance = ParseFloat(valueText);
                break;

            case "rotatePerSecond":
                emitter.RotatePerSecond = ParseFloat(valueText);
                break;

            case "rotatePerSecondVariance":
                emitter.RotatePerSecondVariance = ParseFloat(valueText);
                break;

            // 源位置
            case "sourcePositionx":
                emitter.SourcePosition = new Vector2(ParseFloat(valueText), emitter.SourcePosition.Y);
                break;

            case "sourcePositiony":
                emitter.SourcePosition = new Vector2(emitter.SourcePosition.X, ParseFloat(valueText));
                break;

            case "sourcePositionVariancex":
                emitter.SourcePositionVariance = new Vector2(ParseFloat(valueText), emitter.SourcePositionVariance.Y);
                break;

            case "sourcePositionVariancey":
                emitter.SourcePositionVariance = new Vector2(emitter.SourcePositionVariance.X, ParseFloat(valueText));
                break;

            // 旋转
            case "rotationStart":
                emitter.RotationStart = ParseFloat(valueText);
                break;

            case "rotationStartVariance":
                emitter.RotationStartVariance = ParseFloat(valueText);
                break;

            case "rotationDir":
                emitter.RotationDir = ParseFloat(valueText);
                break;

            case "rotationDirVariance":
                emitter.RotationDirVariance = ParseFloat(valueText);
                break;

            // 混合
            case "blendFuncSource":
                if (int.TryParse(valueText, out int bfs))
                    emitter.BlendFuncSource = bfs;
                break;

            case "blendFuncDestination":
                if (int.TryParse(valueText, out int bfd))
                    emitter.BlendFuncDestination = bfd;
                break;

            // 纹理
            case "textureFileName":
                emitter.TextureFileName = valueText;
                break;

            case "scale":
                emitter.Scale = ParseFloat(valueText);
                break;
        }
    }

    /// <summary>
    /// 解析 colorBlends 数组（每个元素是一个分号分隔的字符串）
    /// </summary>
    private static List<string> ParseColorBlendsArray(XmlNode arrayNode)
    {
        var result = new List<string>();
        if (arrayNode?.Name != "array") return result;

        var stringNodes = arrayNode.SelectNodes("string");
        if (stringNodes == null) return result;

        foreach (XmlNode stringNode in stringNodes)
        {
            var text = stringNode.InnerText.Trim();
            if (!string.IsNullOrEmpty(text))
                result.Add(text);
        }

        return result;
    }

    /// <summary>
    /// 安全解析 float（使用 InvariantCulture）
    /// </summary>
    private static float ParseFloat(string text)
    {
        if (float.TryParse(text, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out float result))
        {
            return result;
        }
        return 0f;
    }

    /// <summary>
    /// 批量解析目录中的所有 .particle 文件
    /// </summary>
    public static Dictionary<string, ParticleConfig> ParseDirectory(string directoryPath)
    {
        var result = new Dictionary<string, ParticleConfig>();

        if (!Directory.Exists(directoryPath))
        {
            GD.PrintErr($"[ParticleParser] Directory not found: {directoryPath}");
            return result;
        }

        var files = Directory.GetFiles(directoryPath, "*.particle", SearchOption.TopDirectoryOnly);
        foreach (var file in files)
        {
            var config = Parse(file);
            if (config != null)
            {
                result[config.Name] = config;
            }
        }

        GD.Print($"[ParticleParser] Parsed {result.Count} .particle files from {directoryPath}");
        return result;
    }
}
