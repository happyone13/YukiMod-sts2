using Godot;

namespace chizuruCharacter.chizuruCharacterCode.Vfx;

/// <summary>
/// VFX 资源预加载器
/// 
/// 在 Mod 初始化时预加载所有 VFX 场景和纹理到独立的静态缓存中，
/// 避免被 PreloadManager 的资源卸载机制清理，从而防止战斗中的首次加载卡顿。
/// </summary>
public static class VfxPreloader
{
    // 独立的静态缓存，不受 PreloadManager 资源卸载的影响
    private static readonly Dictionary<string, PackedScene> _sceneCache = new();
    private static readonly Dictionary<string, Texture2D> _textureCache = new();
    private static readonly HashSet<string> _preloadedPaths = new();

    /// <summary>
    /// VFX 场景根目录
    /// </summary>
    public const string VfxScenesRoot = "res://YukiMod/skins/chizuru/scenes/vfx";

    /// <summary>
    /// VFX 纹理根目录
    /// </summary>
    public const string VfxTexturesRoot = "res://YukiMod/skins/chizuru/images/vfx";

    public const string VfxAnimationsRoot = "res://YukiMod/skins/chizuru/animations/vfx";

    public const string CardScenesRoot = "res://YukiMod/skins/chizuru/scenes/cards";

    /// <summary>
    /// 预加载所有 VFX 资源（场景 + 纹理）
    /// </summary>
    public static void PreloadAll()
    {
        var logger = ChizuruMainFile.Logger;
        int count = 0;

        // 1. 预加载所有 .tscn 场景文件
        var scenePaths = CollectScenePaths(VfxScenesRoot);
        foreach (var path in scenePaths)
        {
            if (PreloadScene(path))
                count++;
        }

        // 2. 预加载所有纹理
        var texturePaths = CollectTexturePaths(VfxTexturesRoot);
        foreach (var path in texturePaths)
        {
            if (PreloadTexture(path))
                count++;
        }

        // 3. 预加载动画 VFX 纹理
        var animTexturePaths = CollectTexturePaths(VfxAnimationsRoot);
        foreach (var path in animTexturePaths)
        {
            if (PreloadTexture(path))
                count++;
        }

        logger.Info($"[VfxPreloader] Preloaded {count} VFX assets ({scenePaths.Count} scenes, {texturePaths.Count + animTexturePaths.Count} textures)");
    }

    /// <summary>
    /// 递归收集所有 .tscn 场景路径
    /// </summary>
    private static List<string> CollectScenePaths(string rootPath)
    {
        var result = new List<string>();
        CollectPathsRecursive(rootPath, "*.tscn", result);
        return result;
    }

    /// <summary>
    /// 收集所有纹理路径
    /// </summary>
    private static List<string> CollectTexturePaths(string rootPath)
    {
        var result = new List<string>();
        CollectPathsRecursive(rootPath, "*.png", result);
        CollectPathsRecursive(rootPath, "*.jpg", result);
        return result;
    }

    /// <summary>
    /// 递归收集指定扩展名的文件路径
    /// </summary>
    private static void CollectPathsRecursive(string dirPath, string extensionFilter, List<string> result)
    {
        var dir = DirAccess.Open(dirPath);
        if (dir == null)
        {
            // 目录可能不存在，静默跳过
            return;
        }

        dir.ListDirBegin();
        string fileName;
        while ((fileName = dir.GetNext()) != "")
        {
            if (fileName == "." || fileName == "..")
                continue;

            var fullPath = dirPath.TrimEnd('/') + "/" + fileName;

            if (dir.CurrentIsDir())
            {
                CollectPathsRecursive(fullPath, extensionFilter, result);
            }
            else if (fileName.EndsWith(extensionFilter.TrimStart('*')))
            {
                result.Add(fullPath);
            }
        }
        dir.ListDirEnd();
    }

    /// <summary>
    /// 预加载单个场景到独立缓存
    /// </summary>
    private static bool PreloadScene(string path)
    {
        if (_preloadedPaths.Contains(path))
            return false;

        try
        {
            var scene = ResourceLoader.Load<PackedScene>(path, null, ResourceLoader.CacheMode.Reuse);
            if (scene != null)
            {
                _sceneCache[path] = scene;
                _preloadedPaths.Add(path);
                return true;
            }
        }
        catch (System.Exception ex)
        {
            ChizuruMainFile.Logger.Warn($"[VfxPreloader] Failed to preload scene {path}: {ex.Message}");
        }

        return false;
    }

    /// <summary>
    /// 预加载单个纹理到独立缓存
    /// </summary>
    private static bool PreloadTexture(string path)
    {
        if (_preloadedPaths.Contains(path))
            return false;

        try
        {
            var texture = ResourceLoader.Load<Texture2D>(path, null, ResourceLoader.CacheMode.Reuse);
            if (texture != null)
            {
                _textureCache[path] = texture;
                _preloadedPaths.Add(path);
                return true;
            }
        }
        catch (System.Exception ex)
        {
            ChizuruMainFile.Logger.Warn($"[VfxPreloader] Failed to preload texture {path}: {ex.Message}");
        }

        return false;
    }

    /// <summary>
    /// 尝试从预加载缓存获取场景
    /// </summary>
    public static PackedScene? GetPreloadedScene(string path)
    {
        if (_sceneCache.TryGetValue(path, out var scene))
        {
            return scene;
        }
        return null;
    }

    /// <summary>
    /// 尝试从预加载缓存获取纹理
    /// </summary>
    public static Texture2D? GetPreloadedTexture(string path)
    {
        if (_textureCache.TryGetValue(path, out var texture))
        {
            return texture;
        }
        return null;
    }
}
