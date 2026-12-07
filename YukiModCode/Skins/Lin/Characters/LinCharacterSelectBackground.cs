using Godot;
using lin.Audio;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Nodes;

namespace lin.Characters;

public partial class LinCharacterSelectBackground : Control
{
    private Control _clickArea = null!;
    private MegaSprite _portrait = null!;
    private bool _nextTouchIsSecond;

    public override void _Ready()
    {
        var portrait = GetNode<Node2D>("GachaRoot/Portrait");
        _portrait = new MegaSprite(portrait);
        _clickArea = portrait.GetNode<Control>("ClickArea");
        _clickArea.GuiInput += OnPortraitInput;
        if (NGame.Instance != null)
            LinAudio.LobbyVoice(this, "lobby_enter_01");
    }

    internal void StopLobbyFeedback()
    {
        _clickArea.MouseFilter = MouseFilterEnum.Ignore;
        LinAudio.StopLobbyVoice(this);
    }

    private void OnPortraitInput(InputEvent input)
    {
        if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
            return;

        using var state = _portrait.GetAnimationState();
        state.SetAnimation("touch", loop: false);
        state.AddAnimation("idle");
        if (NGame.Instance != null)
            LinAudio.LobbyVoice(this, _nextTouchIsSecond ? "lobby_touch_02" : "lobby_touch_01");
        _nextTouchIsSecond = !_nextTouchIsSecond;
        _clickArea.AcceptEvent();
    }
}
