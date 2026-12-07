using Godot;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Helpers;

namespace lin.Characters;

internal static class LinRoomSpine
{
    internal static void PlayPreview(Node2D sprite, bool loop = true, float timeScale = 1f)
    {
        string animation = sprite.Get("preview_animation").AsString();
        var spine = new MegaSprite(sprite);
        sprite.RunWhenSpineReady(spine, state =>
        {
            if (spine.HasAnimation(animation))
            {
                if (timeScale != 1f)
                    state.SetTimeScale(timeScale);
                state.SetAnimation(animation, loop);
            }
            else
            {
                Entry.Logger.Warn($"Lin room animation '{animation}' is missing on {sprite.Name}.");
            }
        });
    }
}
