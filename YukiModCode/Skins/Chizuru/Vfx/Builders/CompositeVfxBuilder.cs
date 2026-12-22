using chizuruCharacter.chizuruCharacterCode.Vfx.Models;
using Godot;

namespace chizuruCharacter.chizuruCharacterCode.Vfx.Builders;

/// <summary>
/// 复合特效场景构建器
/// 
/// 根据 CompositeVfxConfig 创建完整的特效场景 Node2D
/// 按 ZIndex 排序层级，应用 offset/rotate/scale 变换
/// </summary>
public static class CompositeVfxBuilder
{
    /// <summary>
    /// 构建复合特效场景
    /// </summary>
    /// <param name="config">复合特效配置</param>
    /// <param name="casterNode">施法者节点（用于获取 Spine 资源路径等上下文）</param>
    /// <returns>根 Node2D 节点</returns>
    public static Node2D BuildCompositeVfx(CompositeVfxConfig config, Node2D? casterNode = null)
    {
        var root = new Node2D();
        root.Name = config.Name;

        // 提取目录名：复合特效名去掉 _ready / _play / _target_1 / _target_2 等后缀
        var dirName = ExtractDirName(config.Name);

        foreach (var layer in config.Layers)
        {
            Node? layerNode = layer.Format switch
            {
                VfxFormat.Particle => BuildParticleLayer(layer),
                VfxFormat.Spine => BuildSpineLayer(layer, dirName, casterNode),
                VfxFormat.Sprite => BuildSpriteLayer(layer),
                _ => null
            };

            if (layerNode is Node2D node2D)
            {
                // 应用变换（使用 Godot 坐标系转换）
                node2D.Position = layer.GetGodotOffset();
                node2D.RotationDegrees = layer.GetGodotRotation();
                node2D.Scale = layer.Scale;
                node2D.ZIndex = layer.ZIndex;

                // 应用透明度（不覆盖颜色，只调整 alpha）
                if (layer.Opacity < 1f)
                {
                    var current = node2D.Modulate;
                    node2D.Modulate = new Color(current.R, current.G, current.B, current.A * layer.Opacity);
                }

                // 应用颜色叠加（仅在 .cfx 中明确指定时）
                if (layer.TintColor.HasValue)
                {
                    node2D.Modulate = layer.TintColor.Value;
                }

                root.AddChild(node2D);
            }
        }

        return root;
    }

    /// <summary>
    /// 构建粒子层级
    /// </summary>
    private static Node2D? BuildParticleLayer(VfxLayerConfig layer)
    {
        // 从注册表获取粒子配置
        var particleConfig = VfxConfigRegistry.GetParticle(layer.SourceName);
        if (particleConfig == null)
        {
            GD.PrintErr($"[CompositeVfxBuilder] Particle config not found: {layer.SourceName}");
            return null;
        }

        return ParticleSceneBuilder.BuildParticleNode(particleConfig);
    }

    /// <summary>
    /// 从复合特效名提取目录名
    /// 例如：chizuru_1060_u1_attack_ready → chizuru_1060_u1_attack
    ///       chizuru_1060_u1_attack_play → chizuru_1060_u1_attack
    ///       chizuru_1060_u1_attack_target_1 → chizuru_1060_u1_attack
    ///       chizuru_1060_b_idle_to_idle → idle (特殊处理)
    /// </summary>
    private static string ExtractDirName(string configName)
    {
        // 特殊处理：b_idle_to_idle 和 idle 的场景在 idle/ 目录下
        if (configName.Contains("idle_to_b_idle") || configName.Contains("b_idle_to_idle") || configName == "chizuru_1060_idle")
        {
            return "idle";
        }
        
        // 去掉常见的后缀
        var suffixes = new[] { "_ready", "_play", "_target_1", "_target_2", "_pati_01" };
        foreach (var suffix in suffixes)
        {
            if (configName.EndsWith(suffix))
            {
                return configName[..^suffix.Length];
            }
        }
        return configName;
    }

    // VFX 场景缓存：固化已加载的 PackedScene，避免重复 IO
    private static readonly Dictionary<string, PackedScene> _sceneCache = new();

    public static void ClearCache()
    {
        _sceneCache.Clear();
    }

    /// <summary>
    /// 构建 Spine 层级
    /// </summary>
    private static Node2D? BuildSpineLayer(VfxLayerConfig layer, string dirName, Node2D? casterNode)
    {
        // 构建 Spine 资源路径
        // 约定：res://YukiMod/skins/chizuru/scenes/vfx/{dirName}/{fileName}.tscn
        var spinePath = $"res://YukiMod/skins/chizuru/scenes/vfx/{dirName}/{layer.SourceName}.tscn";

        // 优先从预加载缓存获取
        var packedScene = VfxPreloader.GetPreloadedScene(spinePath);
        if (packedScene == null)
        {
            // 回退到本地缓存或 GD.Load
            if (!_sceneCache.TryGetValue(spinePath, out packedScene))
            {
                packedScene = GD.Load<PackedScene>(spinePath);
                if (packedScene != null)
                {
                    _sceneCache[spinePath] = packedScene;
                }
            }
        }
        
        if (packedScene == null)
        {
            GD.PrintErr($"[CompositeVfxBuilder] Spine scene not found: {spinePath}");
            return null;
        }

        var instance = packedScene.Instantiate<Node2D>();

        // 尝试播放动画：优先使用配置的动画名，否则尝试默认的 "animations/animation"
        var animName = !string.IsNullOrEmpty(layer.AnimationName) ? layer.AnimationName : "animations/animation";
        TryPlaySpineAnimation(instance, animName);

        // 调试：打印 blend_mode 信息
        if (layer.SourceName.Contains("target3"))
        {
            GD.Print($"[CompositeVfxBuilder] target3_f loaded: {spinePath}, ZIndex={layer.ZIndex}");
            var animPlayer = instance.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
            if (animPlayer != null)
            {
                GD.Print($"[CompositeVfxBuilder] target3_f animations: {string.Join(", ", animPlayer.GetAnimationList())}");
            }
        }

        return instance;
    }

    /// <summary>
    /// 构建精灵图层级
    /// </summary>
    private static Node2D? BuildSpriteLayer(VfxLayerConfig layer)
    {
        var sprite = new Sprite2D();

        // 尝试加载纹理
        var texturePath = $"res://YukiMod/skins/chizuru/scenes/vfx/{layer.SourceName}.png";
        var texture = GD.Load<Texture2D>(texturePath);
        if (texture != null)
        {
            sprite.Texture = texture;
        }
        else
        {
            GD.PrintErr($"[CompositeVfxBuilder] Sprite texture not found: {texturePath}");
        }

        return sprite;
    }

    /// <summary>
    /// 尝试播放 Spine 动画
    /// </summary>
    private static void TryPlaySpineAnimation(Node node, string animationName)
    {
        // 通过反射查找 Spine 动画组件
        // 支持 Skeleton2D 或 Spine 插件的动画节点
        var skeleton = node.GetNodeOrNull("Skeleton2D");
        if (skeleton == null)
        {
            // 尝试直接查找 AnimationPlayer
            var animPlayer = node.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
            if (animPlayer != null && animPlayer.HasAnimation(animationName))
            {
                animPlayer.Play(animationName);
            }
            return;
        }

        // 对于 Skeleton2D，动画通常通过 AnimationPlayer 控制
        var player = node.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
        if (player != null && player.HasAnimation(animationName))
        {
            player.Play(animationName);
        }
    }

    /// <summary>
    /// 生成 .tscn 场景文件（用于缓存）
    /// </summary>
    public static string? GenerateTscn(CompositeVfxConfig config, string outputPath, Node2D? casterNode = null)
    {
        try
        {
            var node = BuildCompositeVfx(config, casterNode);
            var packedScene = new PackedScene();
            var result = packedScene.Pack(node);
            if (result == Error.Ok)
            {
                result = ResourceSaver.Save(packedScene, outputPath);
                if (result == Error.Ok)
                {
                    GD.Print($"[CompositeVfxBuilder] Saved {outputPath}");
                    return outputPath;
                }
            }
            GD.PrintErr($"[CompositeVfxBuilder] Failed to save {outputPath}: {result}");
            return null;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[CompositeVfxBuilder] Exception saving {outputPath}: {ex.Message}");
            return null;
        }
    }
}
