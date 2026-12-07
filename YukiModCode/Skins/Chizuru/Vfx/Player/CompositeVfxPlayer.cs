using chizuruCharacter.chizuruCharacterCode.Vfx.Builders;
using chizuruCharacter.chizuruCharacterCode.Vfx.Models;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace chizuruCharacter.chizuruCharacterCode.Vfx.Player;

/// <summary>
/// 复合特效播放器
/// 
/// 异步播放复合特效，支持：
/// - 按 delay 分阶段启动
/// - 生命周期自动清理
/// - 对象池复用（可选）
/// - 与 Spine 动画同步
/// </summary>
public static class CompositeVfxPlayer
{
    /// <summary>
    /// 播放复合特效（完整异步控制）
    /// </summary>
    /// <param name="casterNode">施法者节点（用于定位）</param>
    /// <param name="config">复合特效配置</param>
    /// <param name="duration">总持续时间（秒），0 表示自动计算</param>
    /// <param name="ct">取消令牌</param>
    public static async Task PlayAsync(
        Node2D casterNode,
        CompositeVfxConfig config,
        float duration = 0f,
        CancellationToken ct = default)
    {
        var room = NCombatRoom.Instance;
        if (room == null)
        {
            GD.PrintErr($"[CompositeVfxPlayer] NCombatRoom.Instance is null");
            return;
        }

        var casterPos = casterNode.GlobalPosition;
        var spawnedNodes = new List<(Node2D node, float delay, float lifeTime)>();

        // 创建所有层级节点
        foreach (var layer in config.Layers)
        {
            var node = CreateLayerNode(layer);
            if (node == null) continue;

            // 初始隐藏（如果有延迟）
            if (layer.Delay > 0)
                node.Visible = false;

            room.AddChild(node);
            spawnedNodes.Add((node, layer.Delay, layer.LifeTime));
        }

        // 按 delay 启动
        var startTime = DateTime.Now;
        var delayTasks = new List<Task>();

        foreach (var (node, delay, _) in spawnedNodes)
        {
            if (delay <= 0)
            {
                node.Visible = true;
                StartLayerAnimation(node);
            }
            else
            {
                var task = DelayedStartAsync(node, delay, startTime, ct);
                delayTasks.Add(task);
            }
        }

        // 等待所有延迟启动完成
        if (delayTasks.Count > 0)
        {
            try
            {
                await Task.WhenAll(delayTasks);
            }
            catch (OperationCanceledException)
            {
                // 取消时清理所有节点
                CleanupNodes(spawnedNodes);
                return;
            }
        }

        // 计算等待时间
        float totalDuration = duration > 0 ? duration : config.GetTotalDuration();
        var elapsed = (float)(DateTime.Now - startTime).TotalSeconds;
        var remaining = totalDuration - elapsed;

        if (remaining > 0)
        {
            try
            {
                await Task.Delay((int)(remaining * 1000), ct);
            }
            catch (OperationCanceledException)
            {
                // 取消时继续清理
            }
        }

        // 清理
        CleanupNodes(spawnedNodes);
    }

    /// <summary>
    /// 播放复合特效（简化版，不等待完成，立即返回）
    /// 适用于不需要精确同步的场景
    /// </summary>
    public static void Play(
        Node2D casterNode,
        CompositeVfxConfig config,
        float duration = 0f)
    {
        _ = PlayAsync(casterNode, config, duration);
    }

    /// <summary>
    /// 播放复合特效（通过名称）
    /// </summary>
    public static async Task PlayByNameAsync(
        Node2D casterNode,
        string compositeName,
        float duration = 0f,
        CancellationToken ct = default)
    {
        var config = VfxConfigRegistry.GetComposite(compositeName);
        if (config == null)
        {
            GD.PrintErr($"[CompositeVfxPlayer] Composite config not found: {compositeName}");
            return;
        }

        await PlayAsync(casterNode, config, duration, ct);
    }

    /// <summary>
    /// 创建单个层级节点
    /// </summary>
    private static Node2D? CreateLayerNode(VfxLayerConfig layer)
    {
        try
        {
            Node? node = layer.Format switch
            {
                VfxFormat.Particle => CreateParticleNode(layer),
                VfxFormat.Spine => CreateSpineNode(layer),
                VfxFormat.Sprite => CreateSpriteNode(layer),
                _ => null
            };

            if (node is Node2D node2D)
            {
                node2D.Name = $"{layer.SourceName}_{layer.Format}";
                node2D.Position = layer.GetGodotOffset();
                node2D.RotationDegrees = layer.GetGodotRotation();
                node2D.Scale = layer.Scale;
                node2D.ZIndex = layer.ZIndex;
                // 只调整透明度，不覆盖颜色（保留 Spine 动画中的 modulate 颜色动画）
                if (layer.Opacity < 1f)
                {
                    var current = node2D.Modulate;
                    node2D.Modulate = new Color(current.R, current.G, current.B, layer.Opacity);
                }

                // 仅在 .cfx 中明确指定颜色时覆盖
                if (layer.TintColor.HasValue)
                    node2D.Modulate = layer.TintColor.Value;

                return node2D;
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[CompositeVfxPlayer] Failed to create layer {layer.SourceName}: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// 创建粒子节点
    /// </summary>
    private static Node2D? CreateParticleNode(VfxLayerConfig layer)
    {
        var particleConfig = VfxConfigRegistry.GetParticle(layer.SourceName);
        if (particleConfig == null)
        {
            GD.PrintErr($"[CompositeVfxPlayer] Particle config not found: {layer.SourceName}");
            return null;
        }

        return ParticleSceneBuilder.BuildParticleNode(particleConfig);
    }

    /// <summary>
    /// 创建 Spine 节点
    /// </summary>
    private static Node2D? CreateSpineNode(VfxLayerConfig layer)
    {
        // 尝试从已生成的 .tscn 加载（优先预加载缓存）
        var tscnPath = $"res://YukiMod/skins/chizuru/scenes/vfx/{layer.SourceName}/{layer.SourceName}.tscn";
        var packedScene = VfxPreloader.GetPreloadedScene(tscnPath);

        if (packedScene == null)
        {
            // 回退：尝试直接路径（优先预加载缓存）
            tscnPath = $"res://YukiMod/skins/chizuru/scenes/vfx/{layer.SourceName}.tscn";
            packedScene = VfxPreloader.GetPreloadedScene(tscnPath);
        }

        if (packedScene == null)
        {
            // 最终回退：GD.Load
            tscnPath = $"res://YukiMod/skins/chizuru/scenes/vfx/{layer.SourceName}/{layer.SourceName}.tscn";
            packedScene = GD.Load<PackedScene>(tscnPath);
        }

        if (packedScene == null)
        {
            // 回退：尝试直接路径
            tscnPath = $"res://YukiMod/skins/chizuru/scenes/vfx/{layer.SourceName}.tscn";
            packedScene = GD.Load<PackedScene>(tscnPath);
        }

        if (packedScene == null)
        {
            GD.PrintErr($"[CompositeVfxPlayer] Spine scene not found: {layer.SourceName}");
            return null;
        }

        var instance = packedScene.Instantiate<Node2D>();

        // 播放指定动画（优先使用 .cfx 中配置的动画名，否则使用默认的 "animations/animation"）
        var animName = !string.IsNullOrEmpty(layer.AnimationName) ? layer.AnimationName : "animations/animation";
        TryPlayAnimation(instance, animName);

        return instance;
    }

    /// <summary>
    /// 创建精灵图节点
    /// </summary>
    private static Node2D? CreateSpriteNode(VfxLayerConfig layer)
    {
        var sprite = new Sprite2D();

        var texturePath = $"res://YukiMod/skins/chizuru/scenes/vfx/{layer.SourceName}.png";
        var texture = GD.Load<Texture2D>(texturePath);
        if (texture != null)
        {
            sprite.Texture = texture;
        }

        return sprite;
    }

    /// <summary>
    /// 延迟启动节点
    /// </summary>
    private static async Task DelayedStartAsync(Node2D node, float delay, DateTime startTime, CancellationToken ct)
    {
        var elapsed = (float)(DateTime.Now - startTime).TotalSeconds;
        var wait = delay - elapsed;

        if (wait > 0)
        {
            await Task.Delay((int)(wait * 1000), ct);
        }

        if (GodotObject.IsInstanceValid(node))
        {
            node.Visible = true;
            StartLayerAnimation(node);
        }
    }

    /// <summary>
    /// 启动层级动画（粒子发射、Spine 动画等）
    /// </summary>
    private static void StartLayerAnimation(Node2D node)
    {
        // 启动粒子发射
        foreach (var child in node.GetChildren())
        {
            if (child is CpuParticles2D particles)
            {
                particles.Emitting = true;
            }
            else if (child is AnimationPlayer animPlayer && animPlayer.IsPlaying() == false)
            {
                // 优先尝试播放 "animations/animation"，如果不存在则播放默认动画
                if (animPlayer.HasAnimation("animations/animation"))
                    animPlayer.Play("animations/animation");
                else
                    animPlayer.Play();
            }
        }

        // 如果节点本身就是粒子
        if (node is CpuParticles2D directParticles)
        {
            directParticles.Emitting = true;
        }
    }

    /// <summary>
    /// 清理所有节点
    /// </summary>
    private static void CleanupNodes(List<(Node2D node, float delay, float lifeTime)> nodes)
    {
        foreach (var (node, _, _) in nodes)
        {
            if (GodotObject.IsInstanceValid(node) && node.IsInsideTree())
            {
                node.QueueFree();
            }
        }
        nodes.Clear();
    }

    /// <summary>
    /// 尝试播放节点上的动画
    /// </summary>
    private static void TryPlayAnimation(Node node, string animationName)
    {
        var animPlayer = node.GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
        if (animPlayer != null && animPlayer.HasAnimation(animationName))
        {
            animPlayer.Play(animationName);
            return;
        }

        // 尝试查找任何 AnimationPlayer
        foreach (var child in node.GetChildren())
        {
            if (child is AnimationPlayer player && player.HasAnimation(animationName))
            {
                player.Play(animationName);
                return;
            }
        }
    }
}
