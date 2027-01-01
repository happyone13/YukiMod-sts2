using cznlib.Timeline;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace YukiMod.YukiModCode.Mechanics.Vfx;

public static class GloomyTimelineCameraShake
{
    public static Task PlayAsync(NCombatRoom room) => CznCameraShake.PlayImpactAsync(room);
}
