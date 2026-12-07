using System.Diagnostics;
using System.IO.Compression;
using Godot;
using lin.Diagnostics;

namespace lin.Vfx;

// The cache replaces rendering only; original Spine nodes still own tracks and lifetime.
internal static class LinSpineGeometryCache
{
    internal const string UgScene = "res://YukiMod/skins/lin/scenes/vfx/czn_1018/ug_skill/rynn_1018_ug_skill_2.tscn";
    private const string UxRoot = "res://YukiMod/skins/lin/scenes/vfx/czn_1018/ux_attack/";
    private const string UgBundle = "res://YukiMod/skins/lin/data/rynn_1018_ug_skill_2.ugmesh";
    private const string UxBundle = "res://YukiMod/skins/lin/data/rynn_1018_ux_attack.uxmesh";
    private const int UgFormat = 0x3147554C;
    private const int UxFormat = 0x3158554C;
    private const string Track = "get_current";
    private const string Pose = "world_transforms_changed";
    private const int MaxBundle = 48 * 1024 * 1024;
    private static Task<Data>? _ugLoading, _uxLoading;
    private static Resident? _ugReady, _uxReady;
    private static long _ugStarted, _uxStarted;
    internal static bool IsUgReady => _ugReady != null;
    internal static bool IsUxReady => _uxReady != null;
    internal static string[] CachedUxScenes => _uxReady?.Data.Scenes.Keys.ToArray() ?? [];
    internal static string[] CachedUxLayers(string scene) =>
        _uxReady?.Data.Scenes.TryGetValue(scene, out var cached) == true
            ? cached.Layers.Select(layer => layer.Name).ToArray()
            : [];
    internal static int ActivePlayers { get; private set; }
    private static bool UgEnabled => !OS.GetCmdlineUserArgs().Contains("--lin-ug-native");
    private static bool UxEnabled => !OS.GetCmdlineUserArgs().Contains("--lin-ux-native");

    private sealed record Command(int Texture, CanvasItemMaterial.BlendModeEnum Blend,
        Vector2[] Positions, Vector2[] Uv, Color[] Colors, int[] Indices);
    private sealed record Sample(float Time, Command[] Commands);
    private sealed record Layer(string Name, string Resource, string Hash, string Clip, int Slots, Sample[] Samples);
    private sealed record SceneData(int SpineCount, Layer[] Layers);
    private sealed record Data(string[] TexturePaths, Dictionary<string, SceneData> Scenes);
    private sealed record Resident(Data Data, Texture2D[] Textures, Dictionary<CanvasItemMaterial.BlendModeEnum, CanvasItemMaterial> Materials);

    internal static void Begin()
    {
        if (DisplayServer.GetName() == "headless")
            return;
        if (UgEnabled && _ugLoading == null && _ugReady == null)
            _ugLoading = BeginLoad(UgBundle, UgFormat, "ug", out _ugStarted);
        if (UxEnabled && _uxLoading == null && _uxReady == null)
            _uxLoading = BeginLoad(UxBundle, UxFormat, "ux", out _uxStarted);
    }

    // False means the cinematic warmup still has work. A failed bundle must not block the map.
    internal static bool Finish()
    {
        bool ugDone = FinishLoad(ref _ugLoading, ref _ugReady, "ug", UgScene, _ugStarted);
        bool uxDone = FinishLoad(ref _uxLoading, ref _uxReady, "ux", UxRoot, _uxStarted);
        return ugDone && uxDone;
    }

    private static Task<Data>? BeginLoad(string bundle, int format, string kind, out long started)
    {
        started = Stopwatch.GetTimestamp();
        using var file = Godot.FileAccess.Open(bundle, Godot.FileAccess.ModeFlags.Read);
        if (file == null || file.GetLength() is 0 or > MaxBundle)
        {
            LinPerformanceDiagnostics.Event($"warmup.{kind}_geometry.unavailable", "reason=missing_bundle");
            return null;
        }
        var bytes = file.GetBuffer((long)file.GetLength());
        return Task.Run(() => Decode(bytes, format));
    }

    private static bool FinishLoad(ref Task<Data>? loading, ref Resident? ready, string kind,
        string scope, long started)
    {
        if (loading is not { } task)
            return true;
        if (!task.IsCompleted)
            return false;
        loading = null;
        try
        {
            var data = task.GetAwaiter().GetResult();
            var textures = data.TexturePaths.Select(path => ResourceLoader.Load<Texture2D>(path)
                ?? throw new InvalidDataException($"Missing cached atlas page {path}.")).ToArray();
            var materials = data.Scenes.Values.SelectMany(scene => scene.Layers)
                .SelectMany(layer => layer.Samples).SelectMany(s => s.Commands)
                .Select(c => c.Blend).Distinct().ToDictionary(blend => blend,
                    blend => new CanvasItemMaterial { BlendMode = blend });
            ready = new(data, textures, materials);
            LinPerformanceDiagnostics.TimedEvent($"warmup.{kind}_geometry.ready", scope, started,
                $"scenes={data.Scenes.Count} layers={data.Scenes.Values.Sum(s => s.Layers.Length)} " +
                $"samples={data.Scenes.Values.Sum(s => s.Layers.Sum(l => l.Samples.Length))}");
        }
        catch (Exception ex)
        {
            Entry.Logger.Warn($"Lin {kind.ToUpperInvariant()} geometry cache unavailable, using native Spine: {ex.Message}");
            LinPerformanceDiagnostics.Event($"warmup.{kind}_geometry.unavailable",
                $"reason=decode detail=\"{ex.Message.Replace('"', '\'')}\"");
        }
        return true;
    }

    internal static void Clear()
    {
        ClearLoad(ref _ugLoading, ref _ugReady);
        ClearLoad(ref _uxLoading, ref _uxReady);
    }

    internal static void ClearUx()
    {
        ClearLoad(ref _uxLoading, ref _uxReady);
    }

    private static void ClearLoad(ref Task<Data>? loading, ref Resident? ready)
    {
        if (loading is { } pending)
            _ = pending.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        loading = null;
        ready = null;
    }

    internal static void Attach(string path, Node2D effect)
    {
        bool ug = path == UgScene;
        bool ux = path.StartsWith(UxRoot, StringComparison.Ordinal);
        if ((!ug && !ux) || (ug && !UgEnabled) || (ux && !UxEnabled))
            return;
        var resident = ug ? _ugReady : _uxReady;
        if (resident == null)
        {
            LinPerformanceDiagnostics.Event($"vfx.{(ug ? "ug" : "ux")}_geometry.fallback", "reason=not_ready");
            return;
        }
        if (!resident.Data.Scenes.TryGetValue(path, out var scene))
            return;
        if (scene.Layers.Length == 0)
            return;
        var players = new List<Player>();
        try
        {
            var children = effect.GetChildren().OfType<Node2D>().Where(n => n.GetClass() == "SpineSprite")
                .ToDictionary(n => n.Name.ToString(), StringComparer.Ordinal);
            if (children.Count != scene.SpineCount)
                throw new InvalidDataException($"Spine layer count changed: {children.Count}/{scene.SpineCount}.");
            foreach (var layer in scene.Layers)
            {
                if (!children.TryGetValue(layer.Name, out var spine))
                    throw new InvalidDataException($"Cached Spine layer disappeared: {layer.Name}.");
                players.Add(new Player(spine, resident, layer));
            }
            foreach (var player in players)
                player.Start();
            ActivePlayers++;
            string kind = ug ? "ug" : "ux";
            effect.SetMeta("lin_cached_geometry", kind);
            effect.SetMeta("lin_cached_geometry_layers", players.Count);
            if (ug)
                effect.SetMeta("lin_cached_ug_geometry", true);
            effect.TreeExiting += () =>
            {
                foreach (var player in players)
                    player.Stop(restore: false);
                ActivePlayers--;
                LinPerformanceDiagnostics.Event($"vfx.{kind}_geometry.release", $"active={ActivePlayers}");
            };
            LinPerformanceDiagnostics.Event($"vfx.{kind}_geometry.attach",
                $"scene={path} layers={players.Count} native={scene.SpineCount - players.Count} active={ActivePlayers}");
        }
        catch (Exception ex)
        {
            foreach (var player in players)
                player.Stop(restore: true);
            string kind = ug ? "ug" : "ux";
            LinPerformanceDiagnostics.Event($"vfx.{kind}_geometry.fallback", $"reason=bind_mismatch detail=\"{ex.Message}\"");
            Entry.Logger.Warn($"Lin {kind.ToUpperInvariant()} cache could not attach: {ex.Message}");
        }
    }

    private sealed class Player
    {
        private readonly Node2D _spine;
        private readonly Resident _resident;
        private readonly Layer _layer;
        private readonly (CanvasItem Item, uint Mask, bool Process)[] _slots;
        private readonly GodotObject _state;
        private readonly Callable _callback;
        private readonly List<Rid> _items = [];
        private int _previous = -1, _drawn;
        private bool _connected;

        internal Player(Node2D spine, Resident resident, Layer layer)
        {
            _spine = spine;
            _resident = resident;
            _layer = layer;
            _callback = Callable.From<GodotObject>(_ => Draw());
            using var data = spine.Get("skeleton_data_res");
            using var hash = data.AsGodotObject().Call("get_hash");
            using var clip = spine.GetMeta("cfx_animation");
            using var loop = spine.GetMeta("cfx_loop");
            using var delay = spine.GetMeta("cfx_delay");
            if (data.AsGodotObject() is not Resource resource || resource.ResourcePath != layer.Resource ||
                hash.AsString() != layer.Hash || clip.AsString() != layer.Clip || loop.AsBool() ||
                delay.AsVector2().X != delay.AsVector2().Y || !spine.HasSignal(Pose))
                throw new InvalidDataException($"Spine identity changed: {layer.Name}.");
            foreach (string prop in new[] { "normal_material", "additive_material", "multiply_material", "screen_material" })
            {
                using var material = spine.Get(prop);
                if (material.AsGodotObject() != null)
                    throw new InvalidDataException($"Custom material not baked: {layer.Name}.");
            }
            _slots = spine.GetChildren().OfType<CanvasItem>().Where(n => n.GetClass() == "SpineMesh2D")
                .Select(n => (n, n.VisibilityLayer, n.IsProcessingInternal())).ToArray();
            if (_slots.Length != layer.Slots)
                throw new InvalidDataException($"Spine slot count changed: {layer.Name}.");
            using var state = spine.Call("get_animation_state");
            _state = state.AsGodotObject() ?? throw new InvalidDataException($"No Spine state: {layer.Name}.");
        }

        internal void Start()
        {
            if (_spine.Connect(Pose, _callback) != Error.Ok)
                throw new InvalidOperationException("Cannot observe Spine pose.");
            _connected = true;
            foreach (var slot in _slots)
            {
                slot.Item.VisibilityLayer = 0;
                slot.Item.SetProcessInternal(false);
            }
            Draw();
        }

        private void Draw()
        {
            if (!_connected) return;
            try
            {
                using var current = _state.Call(Track, 0);
                using var entry = current.AsGodotObject();
                if (entry == null)
                {
                    ClearDraws();
                    _previous = -1;
                    return;
                }
                if (_previous < 0)
                {
                    using var animation = entry.Call("get_animation");
                    using var clip = animation.AsGodotObject();
                    using var name = clip.Call("get_name");
                    if (name.AsString() != _layer.Clip)
                        throw new InvalidDataException("Unexpected live animation.");
                }
                using var time = entry.Call("get_track_time");
                int index = Nearest(_layer.Samples, time.AsSingle());
                if (index == _previous) return;
                _previous = index;
                var commands = _layer.Samples[index].Commands;
                for (int i = 0; i < commands.Length; i++)
                {
                    var c = commands[i];
                    if (i == _items.Count)
                    {
                        var rid = RenderingServer.CanvasItemCreate();
                        RenderingServer.CanvasItemSetParent(rid, _spine.GetCanvasItem());
                        RenderingServer.CanvasItemSetDrawIndex(rid, i);
                        _items.Add(rid);
                    }
                    Rid item = _items[i];
                    RenderingServer.CanvasItemClear(item);
                    RenderingServer.CanvasItemSetMaterial(item, _resident.Materials[c.Blend].GetRid());
                    RenderingServer.CanvasItemAddTriangleArray(item, c.Indices, c.Positions, c.Colors, c.Uv,
                        texture: _resident.Textures[c.Texture].GetRid());
                }
                for (int i = commands.Length; i < _drawn; i++)
                    RenderingServer.CanvasItemClear(_items[i]);
                _drawn = commands.Length;
            }
            catch (Exception ex)
            {
                Stop(restore: true);
                LinPerformanceDiagnostics.Event("vfx.ug_geometry.fallback", "reason=runtime");
                Entry.Logger.Warn($"Lin UG cache returned to native Spine: {ex.Message}");
            }
        }

        private void ClearDraws()
        {
            for (int i = 0; i < _drawn; i++)
                RenderingServer.CanvasItemClear(_items[i]);
            _drawn = 0;
        }

        internal void Stop(bool restore)
        {
            if (_connected)
            {
                _spine.Disconnect(Pose, _callback);
                _connected = false;
                if (restore)
                    foreach (var slot in _slots)
                    {
                        slot.Item.VisibilityLayer = slot.Mask;
                        slot.Item.SetProcessInternal(slot.Process);
                        slot.Item.QueueRedraw();
                    }
            }
            foreach (Rid item in _items)
                RenderingServer.FreeRid(item);
            _items.Clear();
        }
    }

    private static int Nearest(Sample[] samples, float time)
    {
        int low = 0, high = samples.Length - 1;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if ((samples[mid].Time + samples[mid + 1].Time) * 0.5f < time)
                low = mid + 1;
            else
                high = mid;
        }
        return low;
    }

    private const string LegacyResPrefix = "res://lin/";

    private static string RemapLegacyResPath(string path) =>
        path.StartsWith(LegacyResPrefix, StringComparison.Ordinal)
            ? string.Concat(Entry.ResPath, "/", path.AsSpan(LegacyResPrefix.Length))
            : path;

    private static Data Decode(byte[] bytes, int format)
    {
        using var source = new MemoryStream(bytes, writable: false);
        using var stream = new BrotliStream(source, CompressionMode.Decompress);
        using var reader = new BinaryReader(stream);
        if (reader.ReadInt32() != format)
            throw new InvalidDataException("Unknown Spine geometry format.");
        var textures = new string[Count(reader, 128, allowZero: false)];
        for (int i = 0; i < textures.Length; i++)
        {
            textures[i] = RemapLegacyResPath(reader.ReadString());
            if (!textures[i].StartsWith("res://YukiMod/skins/lin/animations/czn_1018/effect/", StringComparison.Ordinal) ||
                !textures[i].EndsWith(".png", StringComparison.Ordinal))
                throw new InvalidDataException("Unexpected texture path.");
        }
        var scenes = new Dictionary<string, SceneData>(StringComparer.Ordinal);
        int totalVertices = 0, totalIndices = 0;
        if (format == UgFormat)
        {
            var layers = ReadLayers(reader, textures.Length, Count(reader, 16, allowZero: false),
                ref totalVertices, ref totalIndices);
            scenes.Add(UgScene, new(layers.Length, layers));
        }
        else if (format == UxFormat)
        {
            int sceneCount = Count(reader, 64, allowZero: false);
            for (int s = 0; s < sceneCount; s++)
            {
                string path = RemapLegacyResPath(reader.ReadString());
                if (!path.StartsWith(UxRoot, StringComparison.Ordinal) || !path.EndsWith(".tscn", StringComparison.Ordinal))
                    throw new InvalidDataException($"Unexpected UX scene path {path}.");
                int spineCount = Count(reader, 64, allowZero: false);
                var layers = ReadLayers(reader, textures.Length, Count(reader, spineCount), ref totalVertices, ref totalIndices);
                if (layers.Length == 0 || layers.Length > spineCount || !scenes.TryAdd(path, new(spineCount, layers)))
                    throw new InvalidDataException($"Invalid or duplicate UX scene {path}.");
            }
        }
        else
            throw new InvalidDataException("Unsupported Spine geometry format.");
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("Trailing UG geometry data.");
        return new(textures, scenes);
    }

    private static Layer[] ReadLayers(BinaryReader reader, int textureCount, int layerCount,
        ref int totalVertices, ref int totalIndices)
    {
        var layers = new Layer[layerCount];
        for (int l = 0; l < layers.Length; l++)
        {
            string name = reader.ReadString(), path = RemapLegacyResPath(reader.ReadString()), hash = reader.ReadString(), clip = reader.ReadString();
            int slots = Count(reader, 400, allowZero: false);
            var samples = new Sample[Count(reader, 256, allowZero: false)];
            float previous = -1;
            for (int i = 0; i < samples.Length; i++)
            {
                float time = reader.ReadSingle();
                if (!float.IsFinite(time) || time < 0 || time <= previous)
                    throw new InvalidDataException("Invalid sample order.");
                previous = time;
                var commands = new Command[Count(reader, 256)];
                for (int c = 0; c < commands.Length; c++)
                {
                    int texture = Count(reader, textureCount - 1);
                    var blend = (CanvasItemMaterial.BlendModeEnum)reader.ReadByte();
                    if (!Enum.IsDefined(blend))
                        throw new InvalidDataException("Invalid cached blend mode.");
                    int vertices = Count(reader, 16000, allowZero: false), indices = Count(reader, 48000, allowZero: false);
                    if ((totalVertices += vertices) > 2_000_000 || (totalIndices += indices) > 6_000_000 || indices % 3 != 0)
                        throw new InvalidDataException("Spine geometry exceeds limits.");
                    var xy = new Vector2[vertices];
                    var uv = new Vector2[vertices];
                    var colors = new Color[vertices];
                    for (int v = 0; v < vertices; v++)
                    {
                        xy[v] = new(reader.ReadSingle(), reader.ReadSingle());
                        uv[v] = new(reader.ReadSingle(), reader.ReadSingle());
                        colors[v] = Color.Color8(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
                        if (!xy[v].IsFinite() || !uv[v].IsFinite())
                            throw new InvalidDataException("Nonfinite cached vertex.");
                    }
                    var triangles = new int[indices];
                    for (int n = 0; n < indices; n++)
                        triangles[n] = Count(reader, vertices - 1);
                    commands[c] = new(texture, blend, xy, uv, colors, triangles);
                }
                samples[i] = new(time, commands);
            }
            layers[l] = new(name, path, hash, clip, slots, samples);
        }
        return layers;
    }

    private static int Count(BinaryReader reader, int max, bool allowZero = true)
    {
        int value = reader.ReadInt32();
        return value >= (allowZero ? 0 : 1) && value <= max
            ? value : throw new InvalidDataException($"Invalid geometry count {value}.");
    }
}
