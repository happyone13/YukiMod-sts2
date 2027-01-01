using cznlib.Runtime;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;

namespace YukiMod.YukiModCode.Mechanics.Vfx;

// Instances stay under their original parent, which owns their native lifetime.
internal static class OneShotVfxPool
{
    private const int MaxIdlePerEffect = 2;
    private static readonly ConditionalWeakTable<Node2D, Lease> Leases = new();

    internal sealed class Lease
    {
        internal readonly Node2D Root;
        internal readonly List<Node> Nodes = new();
        internal readonly List<(Node Node, MegaSprite Sprite)> Spines = new();
        private long _generation;
        private readonly string _path;
        private readonly List<(CanvasItem Item, bool Visible)> _visibility = new();
        private readonly List<(Node Node, MegaSprite Sprite, Callable Callback)> _callbacks = new();
        private bool _active;
        internal int Generation { get; private set; }

        internal Lease(Node2D root, string path)
        {
            Root = root;
            _path = path;
            Collect(root);
        }

        private void Collect(Node node)
        {
            Nodes.Add(node);
            if (node is CanvasItem canvas)
                _visibility.Add((canvas, canvas.Visible));
            if (node.IsClass("SpineSprite"))
                Spines.Add((node, new MegaSprite(node)));
            foreach (Node child in node.GetChildren())
                Collect(child);
        }

        internal void Begin(long generation)
        {
            _generation = generation;
            Generation++;
            _active = true;
            foreach (var pair in _visibility)
                if (GodotObject.IsInstanceValid(pair.Item)) pair.Item.Visible = pair.Visible;
        }

        internal bool IsCurrent(int generation) =>
            _active && generation == Generation &&
            GodotObject.IsInstanceValid(Root) && !Root.IsQueuedForDeletion();

        internal void Connect(Node node, MegaSprite sprite, Callable callback)
        {
            sprite.ConnectAnimationCompleted(callback);
            _callbacks.Add((node, sprite, callback));
        }

        internal void Return(int generation)
        {
            if (!IsCurrent(generation))
                return;
            CznRuntime.ReleasePooledVfx(Root, _path, MaxIdlePerEffect, _generation);
        }

        internal void Stop()
        {
            _active = false;
            foreach (var pair in _callbacks)
                if (GodotObject.IsInstanceValid(pair.Node))
                    pair.Sprite.DisconnectAnimationCompleted(pair.Callback);
            _callbacks.Clear();
            foreach (Node node in Nodes)
                if (node is GpuParticles2D particles && GodotObject.IsInstanceValid(particles))
                    particles.Emitting = false;
        }
    }

    internal static Lease Rent(Node parent, string key, PackedScene scene)
    {
        // Keep native SpineSprite nodes for MegaSprite completion callbacks.
        var root = CznRuntime.AcquireNativeVfx(scene, key, parent, static node => Find(node)?.Stop(),
            out _, out long generation);
        try
        {
            if (!Leases.TryGetValue(root, out var lease))
            {
                lease = new Lease(root, key);
                Leases.Add(root, lease);
            }
            lease.Begin(generation);
            return lease;
        }
        catch
        {
            CznRuntime.ReleasePooledVfx(root, key, 0, generation);
            throw;
        }
    }

    internal static Lease? Find(Node2D root) => Leases.TryGetValue(root, out var lease) ? lease : null;
}
