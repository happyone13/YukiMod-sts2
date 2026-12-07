using chizuruCharacter.chizuruCharacterCode.Vfx.Models;
using chizuruCharacter.chizuruCharacterCode.Vfx.Parsers;
using Godot;

namespace chizuruCharacter.chizuruCharacterCode.Vfx;

/// <summary>
/// VFX 配置注册表
/// 
/// 从 res://YukiMod/skins/chizuru/vfx_configs/ 目录运行时加载 .cfx 和 .particle 文件
/// 无需内嵌到 DLL 中，修改配置后只需重启游戏即可生效
/// </summary>
public static class VfxConfigRegistry
{
    private static readonly Dictionary<string, CompositeVfxConfig> _compositeConfigs = new();
    private static readonly Dictionary<string, ParticleConfig> _particleConfigs = new();
    private static bool _isLoaded = false;

    /// <summary>
    /// 配置目录路径（Godot res:// 路径）
    /// </summary>
    public static string ConfigRootPath { get; set; } = "res://YukiMod/skins/chizuru/vfx_configs";

    /// <summary>
    /// 是否已加载
    /// </summary>
    public static bool IsLoaded => _isLoaded;

    /// <summary>
    /// 加载所有配置
    /// 优先从 Godot res:// 路径加载，回退到磁盘路径
    /// </summary>
    public static void LoadAllConfigs(string? vfxDirectory = null)
    {
        _compositeConfigs.Clear();
        _particleConfigs.Clear();

        var rootDir = vfxDirectory ?? ConfigRootPath;

        if (rootDir.StartsWith("res://"))
        {
            LoadFromResPath(rootDir);
        }
        else if (Directory.Exists(rootDir))
        {
            LoadFromDiskPath(rootDir);
        }
        else
        {
            GD.PrintErr($"[VfxConfigRegistry] Directory not found: {rootDir}");
        }

        // 注册代码内联配置（target_pati1_only 没有对应的 .cfx 文件）
        RegisterTargetPati1Only();

        _isLoaded = true;
        GD.Print($"[VfxConfigRegistry] Loaded {_compositeConfigs.Count} composite and {_particleConfigs.Count} particle configs from {rootDir}");
    }

    /// <summary>
    /// 从磁盘路径加载配置（编辑器/开发环境）
    /// </summary>
    private static void LoadFromDiskPath(string rootDir)
    {
        // 加载 .cfx 复合特效配置
        var cfxFiles = Directory.GetFiles(rootDir, "*.cfx", SearchOption.TopDirectoryOnly);
        foreach (var file in cfxFiles)
        {
            var config = CfxParser.Parse(file);
            if (config != null)
                _compositeConfigs[config.Name] = config;
        }

        // 加载 .particle 粒子配置
        var particleFiles = Directory.GetFiles(rootDir, "*.particle", SearchOption.TopDirectoryOnly);
        foreach (var file in particleFiles)
        {
            var config = ParticleParser.Parse(file);
            if (config != null)
                _particleConfigs[config.Name] = config;
        }
    }

    /// <summary>
    /// 从 res:// 路径加载配置（游戏运行时）
    /// </summary>
    private static void LoadFromResPath(string resPath)
    {
        var dir = DirAccess.Open(resPath);
        if (dir == null)
        {
            var err = DirAccess.GetOpenError();
            GD.PrintErr($"[VfxConfigRegistry] Failed to open res directory: {resPath}, error: {err}");
            return;
        }

        dir.ListDirBegin();
        string fileName;
        while ((fileName = dir.GetNext()) != "")
        {
            if (dir.CurrentIsDir()) continue;

            var fullPath = resPath.TrimEnd('/') + "/" + fileName;

            if (fileName.EndsWith(".cfx"))
            {
                var content = LoadResFile(fullPath);
                if (!string.IsNullOrEmpty(content))
                {
                    var config = CfxParser.ParseFromString(content, Path.GetFileNameWithoutExtension(fileName));
                    if (config != null)
                        _compositeConfigs[config.Name] = config;
                }
            }
            else if (fileName.EndsWith(".particle"))
            {
                var content = LoadResFile(fullPath);
                if (!string.IsNullOrEmpty(content))
                {
                    var config = ParticleParser.ParseFromString(content, Path.GetFileNameWithoutExtension(fileName));
                    if (config != null)
                        _particleConfigs[config.Name] = config;
                }
            }
        }
        dir.ListDirEnd();
    }

    /// <summary>
    /// 从 res:// 路径读取文件内容
    /// </summary>
    private static string LoadResFile(string resPath)
    {
        var file = Godot.FileAccess.Open(resPath, Godot.FileAccess.ModeFlags.Read);
        if (file == null)
        {
            GD.PrintErr($"[VfxConfigRegistry] Failed to read: {resPath}");
            return string.Empty;
        }
        var content = file.GetAsText();
        file.Close();
        return content;
    }

    /// <summary>
    /// 注册 target_pati1_only 复合特效配置（代码内联，无对应 .cfx 文件）
    /// </summary>
    private static void RegisterTargetPati1Only()
    {
        var config = new CompositeVfxConfig
        {
            Name = "chizuru_1060_u1_attack_target_pati1_only"
        };
        config.Layers.Add(new VfxLayerConfig
        {
            SourceName = "chizuru_1060_u1_attack_target_pati1",
            Format = VfxFormat.Particle,
            ZIndex = 12,
            Delay = 0.067f
        });
        _compositeConfigs[config.Name] = config;
    }

    /// <summary>
    /// 获取复合特效配置（支持懒加载）
    /// </summary>
    public static CompositeVfxConfig? GetComposite(string name)
    {
        if (!_isLoaded)
            LoadAllConfigs();

        _compositeConfigs.TryGetValue(name, out var config);
        if (config == null)
        {
            GD.PrintErr($"[VfxConfigRegistry] Composite config not found: '{name}'. Loaded: {_compositeConfigs.Count} configs. Keys: {string.Join(", ", _compositeConfigs.Keys)}");
        }
        return config;
    }

    /// <summary>
    /// 获取粒子配置（支持懒加载）
    /// </summary>
    public static ParticleConfig? GetParticle(string name)
    {
        if (!_isLoaded)
            LoadAllConfigs();

        _particleConfigs.TryGetValue(name, out var config);
        if (config == null)
        {
            GD.PrintErr($"[VfxConfigRegistry] Particle config not found: '{name}'. Loaded: {_particleConfigs.Count} configs.");
        }
        return config;
    }

    /// <summary>
    /// 尝试获取复合特效配置
    /// </summary>
    public static bool TryGetComposite(string name, out CompositeVfxConfig? config)
    {
        config = GetComposite(name);
        return config != null;
    }

    /// <summary>
    /// 尝试获取粒子配置
    /// </summary>
    public static bool TryGetParticle(string name, out ParticleConfig? config)
    {
        config = GetParticle(name);
        return config != null;
    }

    /// <summary>
    /// 获取所有复合特效名称
    /// </summary>
    public static IReadOnlyCollection<string> GetCompositeNames()
    {
        if (!_isLoaded)
            LoadAllConfigs();
        return _compositeConfigs.Keys;
    }

    /// <summary>
    /// 获取所有粒子配置名称
    /// </summary>
    public static IReadOnlyCollection<string> GetParticleNames()
    {
        if (!_isLoaded)
            LoadAllConfigs();
        return _particleConfigs.Keys;
    }

    /// <summary>
    /// 清除所有配置
    /// </summary>
    public static void Clear()
    {
        _compositeConfigs.Clear();
        _particleConfigs.Clear();
        _isLoaded = false;
    }

    /// <summary>
    /// 重新加载所有配置
    /// </summary>
    public static void Reload()
    {
        Clear();
        LoadAllConfigs();
    }

    /// <summary>
    /// 获取复合特效配置数量
    /// </summary>
    public static int CompositeCount => _compositeConfigs.Count;

    /// <summary>
    /// 获取粒子配置数量
    /// </summary>
    public static int ParticleCount => _particleConfigs.Count;
}
