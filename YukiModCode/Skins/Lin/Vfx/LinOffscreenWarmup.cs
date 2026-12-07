using Godot;
using lin.Diagnostics;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;

namespace lin.Vfx;

// The viewport is never composited onto the game. Only temporary render copies enter its tree.
internal sealed class LinOffscreenWarmup
{
    internal enum Result { Pending, Drawn, Failed }

    private const string CfxScript = $"{Entry.ResPath}/scenes/vfx/cfx_player.gd";
    private const int BatchSize = 3;
    private SubViewport? _viewport;
    private Node2D? _copy;
    private CanvasItem[] _items = [];
    private string _path = "";
    private int _next, _batchEnd, _draws, _armed, _submitted;
    private ulong _readyDeadline;
    private bool _drew, _failed;
    internal bool Active => _copy != null;

    internal bool Begin(Window root, string path, Resource resource)
    {
        if (DisplayServer.GetName() == "headless")
            return false;
        var stage = new Node2D { Position = new Vector2(320, 180), Scale = new Vector2(0.28f, 0.28f) };
        _copy = stage;
        try
        {
            switch (resource)
            {
                case PackedScene scene:
                    var instance = scene.Instantiate();
                    if (path == LinBattleReady.ScenePath && instance is LinBattleReady portrait)
                        portrait.IsWarmupCopy = true;
                    stage.AddChild(instance);
                    break;
                case Texture2D texture:
                    stage.AddChild(new Sprite2D { Texture = texture, Scale = new Vector2(0.28f, 0.28f) });
                    break;
                default:
                    DropCopy();
                    return false;
            }
            var items = new List<(CanvasItem Item, int Z)>();
            if (!Collect(stage, items, 0) || items.Count == 0)
            {
                DropCopy();
                return false;
            }
            _path = path;
            _items = items.OrderBy(item => item.Z).Select(item => item.Item).ToArray();
            EnsureViewport(root).AddChild(stage);
            return true;
        }
        catch (Exception ex)
        {
            Entry.Logger.Warn($"Lin could not create an offscreen warmup copy for {path}: {ex.Message}");
            DropCopy();
            return false;
        }
    }

    private static bool Collect(Node node, List<(CanvasItem, int)> items, int parentZ)
    {
        using var scriptValue = node.GetScript();
        if (scriptValue.AsGodotObject() is Script script && node is not LinBattleReady { IsWarmupCopy: true })
        {
            if (script.ResourcePath != CfxScript)
                return false;
            node.Set("autoplay", false);
        }
        if (node is Godot.Timer or SubViewport or CanvasLayer or AnimationPlayer or AudioStreamPlayer or
            AudioStreamPlayer2D or AudioStreamPlayer3D or CpuParticles2D)
            return false;

        int z = parentZ;
        if (node is CanvasItem item)
        {
            z = item.ZIndex + (item.ZAsRelative ? parentZ : 0);
            if (node.GetClass() == "SpineSprite")
            {
                node.Set("update_mode", 2); // Manual: build only the poses assigned to this batch.
                items.Add((item, z));
                item.Hide();
            }
            else if (node is Sprite2D or GpuParticles2D)
            {
                if (node is GpuParticles2D particles)
                    particles.Emitting = false;
                items.Add((item, z));
                item.Hide();
            }
        }
        foreach (Node child in node.GetChildren())
            if (!Collect(child, items, z))
                return false;
        return true;
    }

    internal Result Step()
    {
        try
        {
            return StepBatch();
        }
        catch (Exception ex)
        {
            Entry.Logger.Warn($"Lin offscreen warmup failed for {_path}: {ex.Message}");
            DropCopy();
            return Result.Failed;
        }
    }

    private Result StepBatch()
    {
        if (_batchEnd != _next)
        {
            if (Volatile.Read(ref _draws) < 2)
            {
                Arm();
                return Result.Pending;
            }
            Suspend();
            _drew |= _viewport!.GetRenderInfo(Viewport.RenderInfoType.Canvas, Viewport.RenderInfo.DrawCallsInFrame) > 0;
            for (int i = _next; i < _batchEnd; i++)
            {
                if (_items[i] is GpuParticles2D particles)
                    particles.Emitting = false;
                _items[i].Hide();
            }
            _next = _batchEnd;
        }
        if (_next == _items.Length)
        {
            bool success = _drew && !_failed;
            LinPerformanceDiagnostics.Event("warmup.offscreen",
                $"path=\"{_path}\" result={(success ? "drawn" : "incomplete")} drawables={_items.Length} submitted={_submitted}");
            DropCopy();
            return success ? Result.Drawn : Result.Failed;
        }

        int end = Math.Min(_next + BatchSize, _items.Length);
        if (_readyDeadline == 0)
            _readyDeadline = Engine.GetProcessFrames() + 15;
        for (int i = _next; i < end; i++)
        {
            if (_items[i].GetClass() != "SpineSprite")
                continue;
            using var state = _items[i].Call("get_animation_state");
            if (state.AsGodotObject() != null)
                continue;
            if (Engine.GetProcessFrames() < _readyDeadline)
                return Result.Pending;
            _failed = true;
        }
        _readyDeadline = 0;
        for (int i = _next; i < end; i++)
            if (Submit(_items[i]))
                _submitted++;
        _batchEnd = end;
        Interlocked.Exchange(ref _draws, 0);
        Arm();
        return Result.Pending;
    }

    private static bool Submit(CanvasItem item)
    {
        item.Show();
        if (item is GpuParticles2D particles)
        {
            particles.Restart();
            particles.Emitting = true;
        }
        else if (item.GetClass() == "SpineSprite")
        {
            using var native = item.Call("get_animation_state");
            if (native.AsGodotObject() == null)
                return false;
            using var state = new MegaAnimationState(native);
            using var animation = item.HasMeta("cfx_animation")
                ? item.GetMeta("cfx_animation")
                : item.Get("preview_animation");
            if (animation.AsString() is { Length: > 0 } clip)
            {
                state.SetAnimation(clip, true);
                using var track = state.GetCurrent(0);
                if (track != null)
                    track.SetTrackTime(track.GetAnimationDuration() * 0.35f);
            }
            item.Call("update_skeleton", 0.0);
        }
        return true;
    }

    private SubViewport EnsureViewport(Window root)
    {
        if (_viewport != null)
            return _viewport;
        _viewport = new SubViewport
        {
            Name = "LinWarmupViewport", Size = new Vector2I(640, 360), World2D = new World2D(),
            TransparentBg = true, Disable3D = true, HandleInputLocally = false,
            UseHdr2D = root.UseHdr2D, Msaa2D = root.Msaa2D,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };
        root.AddChild(_viewport);
        RenderingServer.FramePostDraw += AfterDraw;
        return _viewport;
    }

    private void AfterDraw()
    {
        if (Volatile.Read(ref _armed) != 0)
            Interlocked.Increment(ref _draws);
    }

    private void Arm()
    {
        Volatile.Write(ref _armed, 1);
        _viewport!.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
    }

    internal void Suspend()
    {
        Volatile.Write(ref _armed, 0);
        if (_viewport != null)
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
    }

    private void DropCopy()
    {
        Suspend();
        if (_copy is { } copy)
        {
            if (copy.IsInsideTree())
            {
                copy.Hide();
                copy.ProcessMode = Node.ProcessModeEnum.Disabled;
                copy.QueueFree();
            }
            else
                copy.Free();
        }
        _copy = null;
        _items = [];
        _next = _batchEnd = _submitted = 0;
        _readyDeadline = 0;
        _drew = _failed = false;
    }

    internal void Stop()
    {
        DropCopy();
        if (_viewport == null)
            return;
        RenderingServer.FramePostDraw -= AfterDraw;
        _viewport.QueueFree();
        _viewport = null;
    }
}
