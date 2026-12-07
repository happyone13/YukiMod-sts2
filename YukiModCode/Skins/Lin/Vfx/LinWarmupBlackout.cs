using Godot;

namespace lin.Vfx;

internal partial class LinWarmupBlackout : CanvasLayer
{
    public override void _Ready()
    {
        var curtain = new ColorRect { Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Stop };
        AddChild(curtain);
        curtain.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }

    public override void _Input(InputEvent input)
    {
        if (Visible)
            GetViewport().SetInputAsHandled();
    }
}
