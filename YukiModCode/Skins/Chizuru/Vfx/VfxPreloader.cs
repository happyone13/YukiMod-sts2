using Godot;
using YukiMod.YukiModCode.Mechanics.Vfx;

namespace chizuruCharacter.chizuruCharacterCode.Vfx;

/// <summary>
/// 千鹤 VFX 按需分帧预加载器：
/// - 仅在开局/进战斗实际使用千鹤皮肤时启动后台分帧预热，避免启动游戏或切换皮肤时卡顿
/// - 跳过重型 UX/Cutin 场景与已被 Spine 引用的 animations/vfx 图集重复缓存，大幅降低移动端内存峰值
/// - 退局或回到主菜单时统一 ClearCache() 释放静态引用
/// </summary>
public static class VfxPreloader
{
    private const string ChizuruAssetPrefix = "res://YukiMod/skins/chizuru/";

    private static readonly Dictionary<string, PackedScene> _sceneCache = new();
    private static readonly Dictionary<string, Texture2D> _textureCache = new();
    private static readonly HashSet<string> _preloadedPaths = new();
    private static bool _scheduled;

    public const string VfxScenesRoot = "res://YukiMod/skins/chizuru/scenes/vfx";
    public const string VfxTexturesRoot = "res://YukiMod/skins/chizuru/images/vfx";
    public const string VfxAnimationsRoot = "res://YukiMod/skins/chizuru/animations/vfx";
    public const string CardScenesRoot = "res://YukiMod/skins/chizuru/scenes/cards";

    /// <summary>
    /// 后台分帧预加载常规战斗 VFX 场景与粒子纹理（不阻塞主线程）。
    /// 重型 UX / Cutin 场景按需加载，不再在开局前一次性塞入内存。
    /// </summary>
    public static void PreloadAll() => SchedulePreloadAll();

    public static void SchedulePreloadAll()
    {
        if (_scheduled)
            return;
        _scheduled = true;

        var logger = ChizuruMainFile.Logger;

        var scenePaths = CollectScenePaths(VfxScenesRoot)
            .Where(path => !IsHeavyCinematicScene(path))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var texturePaths = CollectTexturePaths(VfxTexturesRoot)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        foreach (var path in scenePaths)
        {
            var captured = path;
            YukiBudgetedScenePrewarmer.Enqueue(captured, scene => SeedScene(captured, scene));
        }

        foreach (var path in texturePaths)
        {
            var captured = path;
            YukiBudgetedScenePrewarmer.EnqueueResource(captured, "Texture2D", res =>
            {
                if (res is Texture2D texture)
                    SeedTexture(captured, texture);
            });
        }

        logger.Info($"[VfxPreloader] Scheduled budgeted background prewarm ({scenePaths.Count} ordinary VFX scenes, {texturePaths.Count} particle textures; heavy UX/cutin & atlas PNGs deferred on-demand)");
    }

    public static void SeedScene(string path, PackedScene? scene)
    {
        if (string.IsNullOrWhiteSpace(path) || scene == null)
            return;

        _sceneCache[path] = scene;
        _preloadedPaths.Add(path);
    }

    public static void SeedTexture(string path, Texture2D? texture)
    {
        if (string.IsNullOrWhiteSpace(path) || texture == null)
            return;

        _textureCache[path] = texture;
        _preloadedPaths.Add(path);
    }

    public static void ClearCache()
    {
        int scenes = _sceneCache.Count;
        int textures = _textureCache.Count;
        _scheduled = false;
        _sceneCache.Clear();
        _textureCache.Clear();
        _preloadedPaths.Clear();
        YukiBudgetedScenePrewarmer.CancelAndResetPrefix(ChizuruAssetPrefix);

        if (scenes > 0 || textures > 0)
        {
            ChizuruMainFile.Logger.Info($"[VfxPreloader] Released run caches ({scenes} scenes, {textures} textures)");
        }
    }

    private static bool IsHeavyCinematicScene(string path) =>
        path.Contains("/ux/", StringComparison.OrdinalIgnoreCase) ||
        path.Contains("_ux_", StringComparison.OrdinalIgnoreCase) ||
        path.Contains("cutin", StringComparison.OrdinalIgnoreCase) ||
        path.Contains("strong_attack", StringComparison.OrdinalIgnoreCase);

    private static List<string> CollectScenePaths(string rootPath)
    {
        var result = new List<string>();
        CollectPathsRecursive(rootPath, ".tscn", result);
        return result;
    }

    private static List<string> CollectTexturePaths(string rootPath)
    {
        var result = new List<string>();
        CollectPathsRecursive(rootPath, ".png", result);
        CollectPathsRecursive(rootPath, ".jpg", result);
        return result;
    }

    private static void CollectPathsRecursive(string dirPath, string extension, List<string> result)
    {
        // 优先使用 ResourceLoader.ListDirectory，兼容 PC 与移动端导出 .pck 内置资源
        try
        {
            var entries = ResourceLoader.ListDirectory(dirPath);
            if (entries != null && entries.Length > 0)
            {
                var trimmed = dirPath.TrimEnd('/');
                foreach (var entry in entries)
                {
                    if (string.IsNullOrEmpty(entry))
                        continue;

                    if (entry.EndsWith('/'))
                    {
                        CollectPathsRecursive($"{trimmed}/{entry.TrimEnd('/')}", extension, result);
                    }
                    else if (entry.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add($"{trimmed}/{entry}");
                    }
                }
                return;
            }
        }
        catch
        {
            // Fall back to DirAccess below.
        }

        var dir = DirAccess.Open(dirPath);
        if (dir == null)
            return;

        dir.ListDirBegin();
        string fileName;
        while ((fileName = dir.GetNext()) != "")
        {
            if (fileName == "." || fileName == "..")
                continue;

            var fullPath = dirPath.TrimEnd('/') + "/" + fileName;

            if (dir.CurrentIsDir())
            {
                CollectPathsRecursive(fullPath, extension, result);
            }
            else if (fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(fullPath);
            }
        }
        dir.ListDirEnd();
    }

    public static PackedScene? GetPreloadedScene(string path) =>
        _sceneCache.TryGetValue(path, out var scene) ? scene : null;

    public static Texture2D? GetPreloadedTexture(string path) =>
        _textureCache.TryGetValue(path, out var texture) ? texture : null;
}
