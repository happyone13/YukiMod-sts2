using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using cznlib.Skins;
using Godot;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Logging;
using YukiMod.YukiModCode.Infrastructure;
using YukiMod.YukiModCode.Mechanics.Settings;

namespace YukiMod.YukiModCode.Mechanics.Skins;

/// <summary>
/// Central registry for YukiMod playable character skins.
/// Supports external skin addon mods registering via AppDomain.CurrentDomain
/// using only shared host/BCL/Godot/STS2 types so load order and ALC boundaries never break.
/// </summary>
public static class YukiSkinRegistry
{
    public const string DefaultSkinId = "yuki";
    internal const string MainBackground = "res://YukiMod/ArtWorks/scenes/screens/char_select/char_select_bg_chaos_yuki.tscn";
    internal const string AltBackground = "res://YukiMod/ArtWorks/scenes/screens/char_select/char_select_bg_chaos_yuki_2.tscn";
    public const string ExternalSkinsDomainKey = "YUKIMOD_EXTERNAL_SKINS_V1";
    public const string RegisterCallbackDomainKey = "YUKIMOD_SKIN_REGISTER_CALLBACK_V1";
    public const string ActiveSkinIdDomainKey = "YUKIMOD_ACTIVE_SKIN_ID_V1";

    private static readonly object Sync = new();
    private static readonly YukiSkinDefinition DefaultSkin = new()
    {
        Id = DefaultSkinId,
        DisplayName = "友纪",
        PortraitPath = "res://YukiMod/spine/idle/idle.tres",
        PreviewTexturePath = "res://YukiMod/images/charui/portrait_character_crop_half_1057.png",
        UsesCustomCombatRuntime = false,
        UsesCustomAudio = false,
    };

    private static readonly List<YukiSkinDefinition> SkinsList = [DefaultSkin];
    private static YukiSkinDefinition _activeSkin = DefaultSkin;
    private static bool _initialized;

    public static event Action<YukiSkinDefinition>? ActiveSkinChanged;
    public static event Action? SkinsChanged;

    public static YukiSkinDefinition ActiveSkin
    {
        get
        {
            EnsureInitialized();
            lock (Sync)
            {
                return _activeSkin;
            }
        }
    }

    public static IReadOnlyList<YukiSkinDefinition> Skins
    {
        get
        {
            EnsureInitialized();
            lock (Sync)
            {
                return SkinsList.ToArray();
            }
        }
    }

    public static bool HasExternalSkins
    {
        get
        {
            EnsureInitialized();
            lock (Sync)
            {
                return SkinsList.Count > 1;
            }
        }
    }

    public static bool IsDefaultSkinActive =>
        string.Equals(ActiveSkin.Id, DefaultSkinId, StringComparison.OrdinalIgnoreCase);

    public static bool ActiveUsesCustomCombatRuntime => ActiveSkin.UsesCustomCombatRuntime;
    public static bool ActiveUsesCustomAudio => ActiveSkin.UsesCustomAudio;
    public static bool ActiveHasCustomSelectBg => ActiveSkin.HasCustomSelectBg;

    public static void Initialize()
    {
        lock (Sync)
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            YukiModSharedSettings.EnsureSettingsLoaded();

            var callback = new Action<string, Dictionary<string, object?>>(RegisterExternalDescriptor);
            AppDomain.CurrentDomain.SetData(RegisterCallbackDomainKey, callback);

            var bag = GetOrCreateExternalSkinBag();
            foreach (var kv in bag.ToArray())
            {
                TryUpsertExternalLocked(kv.Key, kv.Value);
            }

            AppDomain.CurrentDomain.SetData(ActiveSkinIdDomainKey, _activeSkin.Id);
        }
        PublishSkins();
    }

    private static void EnsureInitialized()
    {
        if (!_initialized)
        {
            Initialize();
        }
    }

    public static void RegisterSkin(YukiSkinDefinition definition)
    {
        if (definition == null || string.IsNullOrWhiteSpace(definition.Id))
        {
            return;
        }

        string id = definition.Id.Trim();
        if (string.Equals(id, DefaultSkinId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        EnsureInitialized();
        lock (Sync)
        {
            int existingIndex = SkinsList.FindIndex(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
            if (existingIndex >= 0)
            {
                SkinsList[existingIndex] = definition;
            }
            else
            {
                SkinsList.Add(definition);
            }

            Log.Info($"[{YukiModInfo.ModId}] Registered skin '{definition.Id}' ({definition.DisplayName}).");
        }

        PublishSkins();
        try
        {
            SkinsChanged?.Invoke();
        }
        catch
        {
        }
    }

    public static void RegisterExternalDescriptor(string skinId, Dictionary<string, object?> descriptor)
    {
        if (string.IsNullOrWhiteSpace(skinId) || descriptor == null)
        {
            return;
        }

        EnsureInitialized();
        bool addedOrUpdated;
        lock (Sync)
        {
            addedOrUpdated = TryUpsertExternalLocked(skinId, descriptor);
        }

        if (addedOrUpdated)
        {
            PublishSkins();
            try
            {
                SkinsChanged?.Invoke();
            }
            catch
            {
            }
        }
    }

    public static YukiSkinDefinition SetSelectedSkin(string? skinId, bool persist = true)
    {
        EnsureInitialized();
        string normalized = string.IsNullOrWhiteSpace(skinId) ? DefaultSkinId : skinId.Trim();
        if (!CznSkins.TryEquip(YukiModInfo.CharacterId, YukiModInfo.ModId, normalized, persist, out var error))
            Log.Warn($"[{YukiModInfo.ModId}] {error}");
        return ActiveSkin;
    }

    public static YukiSkinDefinition CycleSkin(bool persist = true)
    {
        var skins = Skins;
        var current = ActiveSkin;
        int index = skins.ToList().FindIndex(s => s.Id.Equals(current.Id, StringComparison.OrdinalIgnoreCase));
        for (int offset = 1; offset <= skins.Count; offset++)
        {
            var next = skins[(index + offset) % skins.Count];
            if (!next.Id.Equals(current.Id, StringComparison.OrdinalIgnoreCase) &&
                CznSkins.GetSkinStatus(YukiModInfo.CharacterId, YukiModInfo.ModId, next.Id) == CznSkinStatus.Available)
                return SetSelectedSkin(next.Id, persist);
        }
        return current;
    }

    public static bool TryCreateAnimator(MegaSprite controller, out CreatureAnimator? animator)
    {
        animator = null;
        var factory = ActiveSkin.CreateAnimator;
        if (factory == null)
        {
            return false;
        }

        try
        {
            animator = factory(controller);
            return animator != null;
        }
        catch (Exception ex)
        {
            Log.Warn($"[{YukiModInfo.ModId}] Skin '{ActiveSkin.Id}' CreateAnimator failed: {ex.Message}");
            animator = null;
            return false;
        }
    }

    public static bool TryGetUgHandler(
        out Func<Creature, IReadOnlyList<Creature>, Func<bool, Task>, Task>? handler)
    {
        handler = ActiveSkin.PlayUgAsync;
        return handler != null;
    }

    public static bool TryGetUxHandler(
        out Func<Creature, IReadOnlyList<Creature>, Func<bool, Task>, Task>? handler)
    {
        handler = ActiveSkin.PlayUxAsync;
        return handler != null;
    }

    public static void NotifyPreloadCombat()
    {
        try
        {
            ActiveSkin.OnPreloadCombat?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Warn($"[{YukiModInfo.ModId}] Skin '{ActiveSkin.Id}' OnPreloadCombat failed: {ex.Message}");
        }
    }

    public static void NotifySelectBgHidden(Control bg)
    {
        if (bg == null || !GodotObject.IsInstanceValid(bg))
        {
            return;
        }

        YukiSkinDefinition[] snapshot;
        lock (Sync)
        {
            snapshot = SkinsList.ToArray();
        }

        foreach (var skin in snapshot)
        {
            if (skin.OnSelectBgHidden == null)
            {
                continue;
            }

            try
            {
                skin.OnSelectBgHidden(bg);
            }
            catch
            {
            }
        }
    }

    private static bool TryUpsertExternalLocked(string skinId, Dictionary<string, object?> d)
    {
        string id = skinId.Trim();
        if (string.IsNullOrEmpty(id) || string.Equals(id, DefaultSkinId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var def = new YukiSkinDefinition
        {
            Id = id,
            DisplayName = GetString(d, "display_name") ?? id,
            GetDisplayName = Get<Func<string>>(d, "get_display_name"),
            VisualsPath = GetString(d, "visuals_path"),
            MerchantAnimPath = GetString(d, "merchant_anim_path"),
            RestSiteAnimPath = GetString(d, "rest_site_anim_path"),
            CharacterSelectBgPath = GetString(d, "character_select_bg_path"),
            IconPath = GetString(d, "icon_path"),
            IconTexturePath = GetString(d, "icon_texture_path"),
            PortraitPath = GetString(d, "portrait_path"),
            PreviewTexturePath = GetString(d, "preview_texture_path"),
            MapMarkerPath = GetString(d, "map_marker_path"),
            UsesCustomCombatRuntime = GetBool(d, "uses_custom_combat_runtime"),
            UsesCustomAudio = GetBool(d, "uses_custom_audio"),
            CreateAnimator = Get<Func<MegaSprite, CreatureAnimator?>>(d, "create_animator"),
            PlayUgAsync = Get<Func<Creature, IReadOnlyList<Creature>, Func<bool, Task>, Task>>(d, "play_ug_async"),
            PlayUxAsync = Get<Func<Creature, IReadOnlyList<Creature>, Func<bool, Task>, Task>>(d, "play_ux_async"),
            OnSelectBgHidden = Get<Action<Control>>(d, "on_select_bg_hidden"),
            OnActivated = Get<Action>(d, "on_activated"),
            OnPreloadCombat = Get<Action>(d, "on_preload_combat"),
        };

        int existingIndex = SkinsList.FindIndex(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
        {
            SkinsList[existingIndex] = def;
        }
        else
        {
            SkinsList.Add(def);
        }

        Log.Info($"[{YukiModInfo.ModId}] Registered external skin '{def.Id}' ({def.DisplayName}).");
        return true;
    }

    private static void PublishSkins()
    {
        // A custom selection scene owns its background. Skins without one reuse Yuki's pair.
        var pair = new[]
        {
            new CznSkinBackground("alt", "背景 2", CznBackgroundKind.Portrait) { ScenePath = AltBackground },
            new CznSkinBackground("main", "背景 1", CznBackgroundKind.Portrait) { ScenePath = MainBackground },
        }.Where(bg => ResourceLoader.Exists(bg.ScenePath!)).ToArray();
        var definitions = Skins.Select(s => new CznSkinDefinition(s.Id, s.ResolvedDisplayName,
            PortraitPath: !string.IsNullOrWhiteSpace(s.PortraitPath) &&
                ResourceLoader.Exists(s.PortraitPath, "SpineSkeletonDataResource") ? s.PortraitPath : null,
            Backgrounds: s.HasCustomSelectBg ? [] : pair)
        {
            PreviewTexturePath = s.PreviewTexturePath ?? s.IconTexturePath,
            ThumbnailTexturePath = s.PreviewTexturePath ?? s.IconTexturePath,
            CznCharacterId = s.Id == DefaultSkinId ? "1057" : null,
            RequiredPaths = new[] { s.VisualsPath, s.CharacterSelectBgPath, s.RestSiteAnimPath, s.MerchantAnimPath,
                s.IconPath, s.IconTexturePath, s.MapMarkerPath }.OfType<string>().Distinct().ToArray()
        }).ToArray();
        CznSkins.Register(new CznSkinProvider
        {
            CharacterId = YukiModInfo.CharacterId,
            ModId = YukiModInfo.ModId,
            DisplayName = DefaultSkin.DisplayName,
            IsStandaloneCharacter = true,
            SettingsPageId = "yuki-settings",
            Skins = definitions,
            OnActivated = Activate
        });
    }

    private static void Activate(CznSkinChoice choice)
    {
        YukiSkinDefinition next;
        YukiSkinDefinition previous;
        lock (Sync)
        {
            next = SkinsList.First(s => s.Id.Equals(choice.SkinId, StringComparison.OrdinalIgnoreCase));
            previous = _activeSkin;
            if (ReferenceEquals(previous, next)) return;
            _activeSkin = next;
            AppDomain.CurrentDomain.SetData(ActiveSkinIdDomainKey, next.Id);
        }
        try
        {
            next.OnActivated?.Invoke();
        }
        catch
        {
            lock (Sync)
            {
                _activeSkin = previous;
                AppDomain.CurrentDomain.SetData(ActiveSkinIdDomainKey, previous.Id);
            }
            throw;
        }
        NotifyActiveSkinChanged(next);
    }

    private static void NotifyActiveSkinChanged(YukiSkinDefinition active)
    {
        try
        {
            ActiveSkinChanged?.Invoke(active);
        }
        catch
        {
        }
    }

    private static ConcurrentDictionary<string, Dictionary<string, object?>> GetOrCreateExternalSkinBag()
    {
        if (AppDomain.CurrentDomain.GetData(ExternalSkinsDomainKey) is
            ConcurrentDictionary<string, Dictionary<string, object?>> existing)
        {
            return existing;
        }

        var created = new ConcurrentDictionary<string, Dictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);
        AppDomain.CurrentDomain.SetData(ExternalSkinsDomainKey, created);
        return created;
    }

    private static string? GetString(Dictionary<string, object?> d, string key) =>
        d.TryGetValue(key, out var value) && value is string s && !string.IsNullOrWhiteSpace(s) ? s : null;

    private static bool GetBool(Dictionary<string, object?> d, string key) =>
        d.TryGetValue(key, out var value) && value is bool b && b;

    private static T? Get<T>(Dictionary<string, object?> d, string key) where T : class =>
        d.TryGetValue(key, out var value) ? value as T : null;
}
