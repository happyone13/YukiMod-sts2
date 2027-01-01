using System;
using System.Collections.Generic;
using cznlib.Audio;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using YukiMod.YukiModCode.Mechanics.Settings;
using YukiMod.YukiModCode.Mechanics.Skins;
using YukiCharacterModel = YukiMod.YukiModCode.Character.YukiMod;

namespace YukiMod.YukiModCode.Services;

public static class YukiAudioService
{
    private static readonly string[] FmodPrefixes = ["event:/", "snapshot:/", "bus:/", "vca:/", "parameter:/"];

    private static readonly string[] AttackPool =
    [
        "res://YukiMod/sound/yuki_attack_01.mp3",
        "res://YukiMod/sound/yuki_attack_02.mp3",
        "res://YukiMod/sound/yuki_attack_03.mp3"
    ];

    private static readonly string[] CastPool =
    [
        "res://YukiMod/sound/yuki_cast_01.mp3",
        "res://YukiMod/sound/yuki_cast_02.mp3",
        "res://YukiMod/sound/yuki_cast_03.mp3",
        "res://YukiMod/sound/yuki_cast_04.mp3",
        "res://YukiMod/sound/yuki_cast_05.mp3",
        "res://YukiMod/sound/yuki_cast_06.mp3"
    ];

    private const string DiePath = "res://YukiMod/sound/yuki_die.mp3";
    private const string SelectPath = "res://YukiMod/sound/yuki_select.mp3";
    private const string CombatStartVoicePath = "res://YukiMod/ArtWorks/sound/chaos_yuki_v/vo_chaos_yuki_start_01.ogg";
    private const string VictoryVoicePath = "res://YukiMod/ArtWorks/sound/chaos_yuki_v/vo_chaos_yuki_victory_01.ogg";
    private const string RestSiteVoicePath = "res://YukiMod/ArtWorks/sound/chaos_yuki_v/vo_chaos_yuki_rest_01.ogg";
    private const string UgVoicePath = "res://YukiMod/sound/vo_1057_ug.wav";
    private const string UgSoundPath = "res://YukiMod/sound/se_1057_ug_all_attack.wav";
    private const string UxVoicePath = "res://YukiMod/sound/vo_1057_ux.wav";
    private const string UxSoundPath = "res://YukiMod/sound/se_1057_ux_all_attack.wav";

    private static readonly Dictionary<string, string> CustomCardClipMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ba_dao"] = "res://YukiMod/sound/ba_dao.mp3",
        ["bing_dian_zhi_ren"] = "res://YukiMod/sound/bing_dian_zhi_ren.mp3",
        ["mi_huo_yi_ji"] = "res://YukiMod/sound/mi_huo_yi_ji.mp3",
        ["po_bing_zhan"] = "res://YukiMod/sound/po_bing_zhan.mp3",
        ["tian_ji_zhan_ji"] = "res://YukiMod/sound/tian_ji_zhan_ji.mp3",
        ["tou_xi_zhan"] = "res://YukiMod/sound/tou_xi_zhan.mp3",
        ["ya_zhi_zhun_bei"] = "res://YukiMod/sound/ya_zhi_zhun_bei.mp3"
    };

    private static Node? _audioHost;
    private static AudioStreamPlayer? _activeSelectPlayer;
    private static long _playerCounter;
    private static int _suppressNextAttackSfxCount;
    private static int _suppressNextCastSfxCount;

    public static bool TryPlayFromSfxCmd(string sfx, float linearVolume)
    {
        if (string.IsNullOrWhiteSpace(sfx))
            return false;

        var key = sfx.Trim();
        var lower = key.ToLowerInvariant();

        foreach (var prefix in FmodPrefixes)
        {
            if (lower.StartsWith(prefix, StringComparison.Ordinal) && !lower.Contains("yuki"))
                return false;
        }

        if (!TryResolvePath(lower, out var path))
            return false;

        if (YukiSkinRegistry.ActiveUsesCustomAudio)
            return true;

        if (YukiReplayVisuals.ShouldSkip() && (lower.Contains("attack") || lower.Contains("cast")))
            return true;

        if (string.Equals(path, SelectPath, StringComparison.Ordinal))
            return TryPlaySelectVoice(linearVolume);

        return TryPlay(path, linearVolume);
    }

    public static bool TryPlaySelectVoice(float linearVolume = 1f)
    {
        if (YukiSkinRegistry.ActiveUsesCustomAudio)
            return false;

        StopSelectVoice();
        var player = TryPlayAndReturnPlayer(SelectPath, linearVolume);
        if (player == null)
            return false;

        _activeSelectPlayer = player;
        return true;
    }

    public static void StopSelectVoice()
    {
        if (_activeSelectPlayer == null)
            return;

        try
        {
            if (GodotObject.IsInstanceValid(_activeSelectPlayer))
            {
                _activeSelectPlayer.Stop();
                _activeSelectPlayer.QueueFree();
            }
        }
        catch
        {
        }
        finally
        {
            _activeSelectPlayer = null;
        }
    }

    public static bool TryPlayDeath(Player? player, float linearVolume = 1f)
    {
        if (YukiSkinRegistry.ActiveUsesCustomAudio || !IsYukiPlayer(player))
            return false;

        return TryPlay(DiePath, linearVolume);
    }

    public static bool TryPlayCombatStartVoice(Player? player, float linearVolume = 1f)
    {
        if (YukiSkinRegistry.ActiveUsesCustomAudio || !IsYukiPlayer(player))
            return false;

        return TryPlay(CombatStartVoicePath, linearVolume);
    }

    public static bool TryPlayVictoryVoice(Player? player, float linearVolume = 1f)
    {
        if (YukiSkinRegistry.ActiveUsesCustomAudio || !IsYukiPlayer(player))
            return false;

        return TryPlay(VictoryVoicePath, linearVolume);
    }

    public static bool TryPlayRestSiteVoice(float linearVolume = 1f)
    {
        if (YukiSkinRegistry.ActiveUsesCustomAudio)
            return false;

        return TryPlay(RestSiteVoicePath, linearVolume);
    }

    public static bool TryPlayResource(string resourcePath, float linearVolume = 1f)
    {
        return TryPlay(resourcePath, linearVolume);
    }

    public static bool TryPlayUgAttackVoice(Player? player = null, float linearVolume = 1f)
    {
        return !YukiSkinRegistry.ActiveUsesCustomAudio && IsYukiPlayer(player) && TryPlay(UgVoicePath, linearVolume);
    }

    public static bool TryPlayUgAttackSound(Player? player = null, float linearVolume = 1f)
    {
        return !YukiSkinRegistry.ActiveUsesCustomAudio && IsYukiPlayer(player) && TryPlay(UgSoundPath, linearVolume);
    }
    public static bool TryPlayUxVoice(Player? player = null, float linearVolume = 1f)
    {
        return !YukiSkinRegistry.ActiveUsesCustomAudio && IsYukiPlayer(player) && TryPlay(UxVoicePath, linearVolume);
    }

    public static bool TryPlayUxSound(Player? player = null, float linearVolume = 1f)
    {
        return !YukiSkinRegistry.ActiveUsesCustomAudio && IsYukiPlayer(player) && TryPlay(UxSoundPath, linearVolume);
    }

    public static bool TryPlayCustomCardClip(string clipKey, Player? player = null, float linearVolume = 1f)
    {
        if (YukiSkinRegistry.ActiveUsesCustomAudio)
            return false;

        if (YukiReplayVisuals.ShouldSkip(player?.Creature))
            return false;

        if (!IsYukiPlayer(player))
            return false;

        if (!CustomCardClipMap.TryGetValue(clipKey, out var path))
            return false;

        return TryPlay(path, linearVolume);
    }

    public static bool TryPlayCustomAttackCardClip(string clipKey, Player? player = null, float linearVolume = 1f)
    {
        if (YukiSkinRegistry.ActiveUsesCustomAudio || !IsYukiPlayer(player) || !CustomCardClipMap.ContainsKey(clipKey))
            return false;

        SuppressNextDefaultAttackSfx(player);
        return TryPlayCustomCardClip(clipKey, player, linearVolume);
    }

    public static bool TryPlayCustomCastCardClip(string clipKey, Player? player = null, float linearVolume = 1f)
    {
        if (YukiSkinRegistry.ActiveUsesCustomAudio || !IsYukiPlayer(player) || !CustomCardClipMap.ContainsKey(clipKey))
            return false;

        SuppressNextDefaultCastSfx(player);
        return TryPlayCustomCardClip(clipKey, player, linearVolume);
    }

    public static void SuppressNextDefaultAttackSfx(Player? player = null)
    {
        if (YukiReplayVisuals.ShouldSkip(player?.Creature))
            return;

        if (!IsYukiPlayer(player))
            return;

        _suppressNextAttackSfxCount++;
    }

    public static void SuppressNextDefaultCastSfx(Player? player = null)
    {
        if (YukiReplayVisuals.ShouldSkip(player?.Creature))
            return;

        if (!IsYukiPlayer(player))
            return;

        _suppressNextCastSfxCount++;
    }

    public static bool ShouldSuppressDefaultSfx(string sfx)
    {
        if (string.IsNullOrWhiteSpace(sfx))
            return false;

        var key = sfx.Trim().ToLowerInvariant();
        if (key.Contains("attack", StringComparison.Ordinal) && _suppressNextAttackSfxCount > 0)
        {
            _suppressNextAttackSfxCount--;
            return true;
        }

        if (key.Contains("cast", StringComparison.Ordinal) && _suppressNextCastSfxCount > 0)
        {
            _suppressNextCastSfxCount--;
            return true;
        }

        return false;
    }

    private static bool TryResolvePath(string key, out string path)
    {
        if (!key.Contains("yuki", StringComparison.Ordinal))
        {
            path = string.Empty;
            return false;
        }

        if (key.Contains("attack", StringComparison.Ordinal))
        {
            path = PickRandom(AttackPool);
            return true;
        }

        if (key.Contains("cast", StringComparison.Ordinal))
        {
            path = PickRandom(CastPool);
            return true;
        }

        if (key.Contains("die", StringComparison.Ordinal) || key.Contains("death", StringComparison.Ordinal))
        {
            path = DiePath;
            return true;
        }

        if (key.Contains("select", StringComparison.Ordinal) || key.Contains("pick", StringComparison.Ordinal))
        {
            path = SelectPath;
            return true;
        }

        path = string.Empty;
        return false;
    }

    private static bool TryPlay(string resourcePath, float linearVolume)
    {
        return TryPlayAndReturnPlayer(resourcePath, linearVolume) != null;
    }

    private static AudioStreamPlayer? TryPlayAndReturnPlayer(string resourcePath, float linearVolume)
    {
        var stream = ResourceLoader.Load<AudioStream>(resourcePath, cacheMode: ResourceLoader.CacheMode.Reuse);
        if (stream == null)
        {
            GD.PushWarning($"[YukiAudio] Failed to load stream: {resourcePath}");
            return null;
        }

        var host = EnsureHostNode();
        if (host == null)
            return null;

        var player = new AudioStreamPlayer
        {
            Name = $"YukiSfx_{++_playerCounter}",
            Stream = stream,
            VolumeLinear = CznAudioMix.GameSfx(linearVolume * YukiModSharedSettings.VoiceVolume, TrimDb(resourcePath))
        };

        host.AddChild(player);
        player.Finished += () =>
        {
            if (ReferenceEquals(_activeSelectPlayer, player))
                _activeSelectPlayer = null;
            player.QueueFree();
        };
        player.Play();
        return player;
    }

    private static Node? EnsureHostNode()
    {
        if (_audioHost != null && GodotObject.IsInstanceValid(_audioHost) && _audioHost.IsInsideTree())
            return _audioHost;

        if (Engine.GetMainLoop() is not SceneTree tree || tree.Root == null)
            return null;

        _audioHost = tree.Root.GetNodeOrNull<Node>("YukiAudioHost");
        if (_audioHost != null)
            return _audioHost;

        _audioHost = new Node
        {
            Name = "YukiAudioHost",
            ProcessMode = Node.ProcessModeEnum.Always
        };
        tree.Root.AddChild(_audioHost);
        return _audioHost;
    }

    private static string PickRandom(string[] pool)
    {
        var index = (int)GD.RandRange(0, pool.Length - 1);
        return pool[index];
    }

    // Trim in dB at the shared slider's default 0.8. The event OGGs are much quieter than the MP3s.
    private static float TrimDb(string path) => path switch
    {
        SelectPath => -3f,
        DiePath => -6.5f,
        CombatStartVoicePath or VictoryVoicePath or RestSiteVoicePath => 6f,
        UgVoicePath or UxVoicePath => -6.5f,
        UgSoundPath => -12f,
        UxSoundPath => -10f,
        _ when path.StartsWith("res://YukiMod/sound/yuki_attack_", StringComparison.Ordinal) => -3.5f,
        _ when path.StartsWith("res://YukiMod/sound/yuki_cast_", StringComparison.Ordinal) => -14.5f,
        _ when path.StartsWith("res://YukiMod/sound/gloomy_monsters/", StringComparison.Ordinal) => -10f,
        _ when path.StartsWith("res://YukiMod/sound/", StringComparison.Ordinal) => -5f,
        _ => 0f
    };

    private static bool IsYukiPlayer(Player? player)
    {
        return player?.Character is YukiCharacterModel;
    }
}
