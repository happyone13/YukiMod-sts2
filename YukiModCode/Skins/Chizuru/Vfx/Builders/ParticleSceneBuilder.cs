using chizuruCharacter.chizuruCharacterCode.Vfx.Models;
using Godot;

namespace chizuruCharacter.chizuruCharacterCode.Vfx.Builders;

/// <summary>
/// 粒子场景生成器
/// 
/// 根据 ParticleConfig / ParticleEmitterConfig 动态创建 Godot CPUParticles2D 节点
/// 支持颜色渐变、混合模式、发射形状等完整参数映射
/// </summary>
public static class ParticleSceneBuilder
{
    // 纹理缓存：避免重复加载粒子纹理
    private static readonly Dictionary<string, Texture2D> _textureCache = new();

    public static void ClearCache()
    {
        _textureCache.Clear();
    }

    /// <summary>
    /// 从完整 ParticleConfig 构建（多发射器）
    /// 返回一个 Node2D 根节点，每个发射器作为子节点
    /// </summary>
    public static Node2D BuildParticleNode(ParticleConfig config)
    {
        var root = new Node2D();
        root.Name = config.Name;

        foreach (var emitter in config.GetEnabledEmitters())
        {
            var particles = BuildEmitter(emitter);
            if (particles != null)
            {
                particles.Name = emitter.Name;
                root.AddChild(particles);
            }
        }

        return root;
    }

    /// <summary>
    /// 从单个发射器配置构建 CpuParticles2D
    /// </summary>
    public static CpuParticles2D? BuildEmitter(ParticleEmitterConfig emitter)
    {
        if (emitter.Disabled)
            return null;

        var particles = new CpuParticles2D();

        // ========== 基础参数 ==========
        particles.Amount = emitter.GetGodotAmount();
        particles.Lifetime = emitter.ParticleLifespan;
        particles.LifetimeRandomness = emitter.ParticleLifespanVariance / Mathf.Max(emitter.ParticleLifespan, 0.001f);
        particles.Preprocess = emitter.Prewarm ? emitter.ParticleLifespan : 0f;
        particles.SpeedScale = emitter.Scale;

        // 一次性发射（burst）或持续发射
        if (emitter.EmissionRate <= 0 || emitter.Duration < 0 && emitter.Repeat <= 1)
        {
            // 一次性爆发
            particles.OneShot = true;
            particles.Explosiveness = 1f;
        }
        else if (emitter.Duration > 0)
        {
            // 限时发射
            particles.OneShot = true;
            particles.Explosiveness = 0f;
        }
        else
        {
            // 持续发射
            particles.OneShot = false;
            particles.Explosiveness = 0f;
        }

        // ========== 发射形状 ==========
        switch (emitter.EmitterType)
        {
            case ParticleEmitterType.Gravity:
                particles.EmissionShape = CpuParticles2D.EmissionShapeEnum.Point;
                break;

            case ParticleEmitterType.Radius:
                // 半径型：使用 SphereSurface 模拟轨道运动
                particles.EmissionShape = CpuParticles2D.EmissionShapeEnum.SphereSurface;
                particles.EmissionSphereRadius = emitter.MaxRadius > 0 ? emitter.MaxRadius : 100f;
                break;
        }

        // ========== 颜色 ==========
        // 使用 colorBlends 或 start/finish 颜色
        if (emitter.ColorBlends.Count > 0)
        {
            particles.ColorRamp = BuildGradient(emitter.ColorBlends);
        }
        else
        {
            var gradient = new Gradient();
            gradient.AddPoint(0f, emitter.StartColor);
            gradient.AddPoint(1f, emitter.FinishColor);
            particles.ColorRamp = gradient;
        }

        // 颜色变化 - Godot 4.x 使用 ColorInitialRamp (Gradient) 而非直接设置 ColorInitialRandom
        if (emitter.StartColorVariance != default)
        {
            var initialRamp = new Gradient();
            var baseColor = emitter.StartColor;
            var varColor = emitter.StartColorVariance;
            initialRamp.AddPoint(0f, new Color(
                Mathf.Max(baseColor.R - varColor.R, 0f),
                Mathf.Max(baseColor.G - varColor.G, 0f),
                Mathf.Max(baseColor.B - varColor.B, 0f),
                Mathf.Max(baseColor.A - varColor.A, 0f)
            ));
            initialRamp.AddPoint(1f, new Color(
                Mathf.Min(baseColor.R + varColor.R, 1f),
                Mathf.Min(baseColor.G + varColor.G, 1f),
                Mathf.Min(baseColor.B + varColor.B, 1f),
                Mathf.Min(baseColor.A + varColor.A, 1f)
            ));
            particles.ColorInitialRamp = initialRamp;
        }

        // ========== 大小 ==========
        // 原版粒子大小是像素值，Godot ScaleAmount 是相对于纹理的倍数
        // 根据实际纹理大小计算缩放
        float textureBaseSize = 100f; // 默认基准大小
        if (particles.Texture != null)
        {
            var texSize = particles.Texture.GetSize();
            textureBaseSize = Mathf.Max(texSize.X, texSize.Y);
        }
        float startSize = emitter.StartParticleSize / textureBaseSize;
        float startSizeVar = emitter.StartParticleSizeVariance / textureBaseSize;
        particles.ScaleAmountMin = Mathf.Max(startSize - startSizeVar, 0.01f);
        particles.ScaleAmountMax = startSize + startSizeVar;

        // 大小随时间变化（使用 finish size）
        if (emitter.FinishParticleSize != emitter.StartParticleSize)
        {
            float finishSize = emitter.FinishParticleSize / textureBaseSize;
            var scaleCurve = new Curve();
            scaleCurve.AddPoint(new Vector2(0f, startSize));
            scaleCurve.AddPoint(new Vector2(1f, finishSize));
            particles.ScaleAmountCurve = scaleCurve;
        }

        // ========== 速度/方向 ==========
        // Cocos 角度：0=右, 90=上, 180=左, 270=下
        // Godot 角度：0=右, 负值=逆时针
        float godotAngle = -emitter.Angle;
        float spread = Mathf.Abs(emitter.AngleVariance);

        particles.Direction = Vector2.Right.Rotated(Mathf.DegToRad(godotAngle));
        particles.Spread = spread;
        particles.InitialVelocityMin = Mathf.Max(emitter.Speed - emitter.SpeedVariance, 0f);
        particles.InitialVelocityMax = emitter.Speed + emitter.SpeedVariance;

        // ========== 重力与加速度 ==========
        // Cocos Y向上 → Godot Y向下
        particles.Gravity = new Vector2(emitter.Gravity.X, -emitter.Gravity.Y);
        particles.RadialAccelMin = emitter.RadialAcceleration - emitter.RadialAccelerationVariance;
        particles.RadialAccelMax = emitter.RadialAcceleration + emitter.RadialAccelerationVariance;
        particles.TangentialAccelMin = emitter.TangentialAcceleration - emitter.TangentialAccelerationVariance;
        particles.TangentialAccelMax = emitter.TangentialAcceleration + emitter.TangentialAccelerationVariance;

        // ========== 旋转 ==========
        particles.AngleMin = emitter.RotationStart - emitter.RotationStartVariance;
        particles.AngleMax = emitter.RotationStart + emitter.RotationStartVariance;
        particles.AngularVelocityMin = emitter.RotationDir - emitter.RotationDirVariance;
        particles.AngularVelocityMax = emitter.RotationDir + emitter.RotationDirVariance;

        // ========== 源位置变化 ==========
        particles.EmissionRectExtents = new Vector2(
            emitter.SourcePositionVariance.X * 2f,
            emitter.SourcePositionVariance.Y * 2f
        );

        // ========== 混合模式 ==========
        var material = new CanvasItemMaterial
        {
            BlendMode = emitter.GetGodotBlendMode()
        };
        particles.Material = material;

        // ========== 轨道速度（半径型） ==========
        if (emitter.EmitterType == ParticleEmitterType.Radius)
        {
            particles.OrbitVelocityMin = (emitter.RotatePerSecond - emitter.RotatePerSecondVariance) / 360f;
            particles.OrbitVelocityMax = (emitter.RotatePerSecond + emitter.RotatePerSecondVariance) / 360f;
        }

        // ========== 纹理（占位，.sct 需要转换） ==========
        if (!string.IsNullOrEmpty(emitter.TextureFileName))
        {
            // 将原版路径 particle/xxx.sct 映射到 Mod 资源路径
            var textureName = System.IO.Path.GetFileNameWithoutExtension(emitter.TextureFileName);
            var texturePath = $"res://YukiMod/skins/chizuru/images/vfx/{textureName}.png";
            
            // 优先从预加载缓存获取
            var texture = VfxPreloader.GetPreloadedTexture(texturePath);
            
            // 其次从本地缓存获取或加载纹理
            if (texture == null && !_textureCache.TryGetValue(texturePath, out texture))
            {
                texture = GD.Load<Texture2D>(texturePath);
                if (texture != null)
                {
                    _textureCache[texturePath] = texture;
                }
            }
            
            if (texture != null)
            {
                particles.Texture = texture;
            }
            else
            {
                // 回退：尝试直接替换 .sct 为 .png 的原始路径
                var fallbackPath = emitter.TextureFileName.Replace(".sct", ".png");
                texture = VfxPreloader.GetPreloadedTexture(fallbackPath);
                if (texture == null && !_textureCache.TryGetValue(fallbackPath, out texture))
                {
                    texture = GD.Load<Texture2D>(fallbackPath);
                    if (texture != null)
                    {
                        _textureCache[fallbackPath] = texture;
                    }
                }
                if (texture != null)
                {
                    particles.Texture = texture;
                }
                // 否则使用默认粒子形状（白色圆点）
            }
        }

        return particles;
    }

    /// <summary>
    /// 从颜色混合点构建 Gradient
    /// </summary>
    private static Gradient BuildGradient(List<ColorBlend> blends)
    {
        var gradient = new Gradient();

        // 设置插值模式为线性（默认）
        gradient.InterpolationMode = Gradient.InterpolationModeEnum.Linear;

        // Godot Gradient 默认有 2 个点，且不能删除到少于 2 个
        // 直接覆盖现有点的值，或添加新点
        for (int i = 0; i < blends.Count; i++)
        {
            if (i < gradient.GetPointCount())
            {
                // 覆盖现有点
                gradient.SetOffset(i, blends[i].Time);
                gradient.SetColor(i, blends[i].Color);
            }
            else
            {
                // 添加新点
                gradient.AddPoint(blends[i].Time, blends[i].Color);
            }
        }

        return gradient;
    }

    /// <summary>
    /// 生成 .tscn 场景文件（用于缓存）
    /// </summary>
    public static string? GenerateTscn(ParticleConfig config, string outputPath)
    {
        try
        {
            var node = BuildParticleNode(config);
            var packedScene = new PackedScene();
            var result = packedScene.Pack(node);
            if (result == Error.Ok)
            {
                result = ResourceSaver.Save(packedScene, outputPath);
                if (result == Error.Ok)
                {
                    GD.Print($"[ParticleSceneBuilder] Saved {outputPath}");
                    return outputPath;
                }
            }
            GD.PrintErr($"[ParticleSceneBuilder] Failed to save {outputPath}: {result}");
            return null;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[ParticleSceneBuilder] Exception saving {outputPath}: {ex.Message}");
            return null;
        }
    }
}
