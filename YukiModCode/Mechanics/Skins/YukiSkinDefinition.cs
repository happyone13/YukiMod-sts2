using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace YukiMod.YukiModCode.Mechanics.Skins;

public sealed class YukiSkinDefinition
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public Func<string>? GetDisplayName { get; init; }

    public string? VisualsPath { get; init; }
    public string? MerchantAnimPath { get; init; }
    public string? RestSiteAnimPath { get; init; }
    public string? CharacterSelectBgPath { get; init; }
    public string? IconPath { get; init; }
    public string? PortraitPath { get; init; }
    public string? PreviewTexturePath { get; init; }
    public string? IconTexturePath { get; init; }
    public string? MapMarkerPath { get; init; }

    public bool UsesCustomCombatRuntime { get; init; }
    public bool UsesCustomAudio { get; init; }

    public Func<MegaSprite, CreatureAnimator?>? CreateAnimator { get; init; }
    public Func<Creature, IReadOnlyList<Creature>, Func<bool, Task>, Task>? PlayUgAsync { get; init; }
    public Func<Creature, IReadOnlyList<Creature>, Func<bool, Task>, Task>? PlayUxAsync { get; init; }
    public Action<Control>? OnSelectBgHidden { get; init; }
    public Action? OnActivated { get; init; }
    public Action? OnPreloadCombat { get; init; }

    public bool HasCustomSelectBg => !string.IsNullOrWhiteSpace(CharacterSelectBgPath);

    public string ResolvedDisplayName
    {
        get
        {
            try
            {
                string? dynamicName = GetDisplayName?.Invoke();
                if (!string.IsNullOrWhiteSpace(dynamicName))
                {
                    return dynamicName;
                }
            }
            catch
            {
            }

            return DisplayName;
        }
    }
}
