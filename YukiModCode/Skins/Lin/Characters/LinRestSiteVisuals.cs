using Godot;

namespace lin.Characters;

public partial class LinRestSiteVisuals : Sprite2D
{
    public override void _Ready()
    {
        LinRoomSpine.PlayPreview(GetNode<Node2D>("Spine"));
    }
}
