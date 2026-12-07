using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;

namespace lin.Characters;

public partial class LinMerchantCharacter : NMerchantCharacter
{
    public override void _Ready()
    {
        LinRoomSpine.PlayPreview(GetNode<Node2D>("Visuals"));
    }
}
