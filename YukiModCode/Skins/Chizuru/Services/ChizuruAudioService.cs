using chizuruCharacter.chizuruCharacterCode.Character;
using chizuruCharacter.chizuruCharacterCode.Settings;
using cznlib.Audio;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using YukiMod.YukiModCode.Mechanics.Settings;

namespace chizuruCharacter.chizuruCharacterCode.Services;

public static class ChizuruAudioService
{
    private static readonly string[] AttackPool =
    [
        "res://YukiMod/skins/chizuru/audio/voices/attack/attack_01.wav",
        "res://YukiMod/skins/chizuru/audio/voices/attack/attack_02.wav",
        "res://YukiMod/skins/chizuru/audio/voices/attack/attack_03.wav",
        "res://YukiMod/skins/chizuru/audio/voices/attack/attack_04.wav",
        "res://YukiMod/skins/chizuru/audio/voices/attack/attack_05.wav",
    ];

    private static readonly string[] CastPool =
    [
        "res://YukiMod/skins/chizuru/audio/voices/cast/cast_01.wav",
        "res://YukiMod/skins/chizuru/audio/voices/cast/cast_02.wav",
    ];

    private static readonly string[] HitPool =
    [
        "res://YukiMod/skins/chizuru/audio/voices/hit/hit_01.wav",
        "res://YukiMod/skins/chizuru/audio/voices/hit/hit_02.wav",
    ];

    private const string DeathPath = "res://YukiMod/skins/chizuru/audio/voices/death/death_01.wav";
    private const string SelectPath = "res://YukiMod/skins/chizuru/audio/bgm/char_select.wav";

    private static readonly string[] SkillPool =
    [
        "res://YukiMod/skins/chizuru/audio/voices/skill/skill_01.wav",
        "res://YukiMod/skins/chizuru/audio/voices/skill/skill_02.wav",
        "res://YukiMod/skins/chizuru/audio/voices/skill/skill_03.wav",
        "res://YukiMod/skins/chizuru/audio/voices/skill/skill_04.wav",
        "res://YukiMod/skins/chizuru/audio/voices/skill/skill_05.wav",
    ];

    private const string SkillReadySfxPath = "res://YukiMod/skins/chizuru/audio/voices/sfx/skill/skill_ready.wav";

    private static readonly string[] PowerPool =
    [
        "res://YukiMod/skins/chizuru/audio/voices/power/power_1.wav",
        "res://YukiMod/skins/chizuru/audio/voices/power/power_2.wav",
    ];

    private static Node? _audioHost;
    private static long _playerCounter;

    /// <summary>
    /// 攻击序列跟踪：记录上次攻击语音播放的时间，用于避免连续攻击时重复播放
    /// </summary>
    private static DateTime _lastAttackVoiceTime = DateTime.MinValue;

    /// <summary>
    /// 攻击语音冷却锁，防止多线程竞争导致重复播放
    /// </summary>
    private static readonly object _attackVoiceLock = new();

    /// <summary>
    /// 攻击语音冷却时间（毫秒），在此时间内不重复播放攻击语音
    /// </summary>
    private const int AttackVoiceCooldownMs = 1500;

    /// <summary>
    /// Power 语音冷却跟踪
    /// </summary>
    private static DateTime _lastPowerVoiceTime = DateTime.MinValue;

    /// <summary>
    /// Power 语音冷却锁
    /// </summary>
    private static readonly object _powerVoiceLock = new();

    /// <summary>
    /// Power 语音冷却时间（毫秒）
    /// </summary>
    private const int PowerVoiceCooldownMs = 1500;

    /// <summary>
    /// Skill 语音冷却跟踪
    /// </summary>
    private static DateTime _lastSkillVoiceTime = DateTime.MinValue;

    /// <summary>
    /// Skill 语音冷却锁
    /// </summary>
    private static readonly object _skillVoiceLock = new();

    /// <summary>
    /// Skill 语音冷却时间（毫秒）
    /// </summary>
    private const int SkillVoiceCooldownMs = 1500;

    public static bool TryPlayFromSfxCmd(string sfx, float linearVolume)
    {
        if (string.IsNullOrWhiteSpace(sfx))
            return false;

        var key = sfx.Trim().ToLowerInvariant();
        if (!key.Contains("chizuru", StringComparison.Ordinal))
            return false;

        if (!TryResolvePath(key, out var path))
            return false;

        // 如果是攻击语音，检查冷却时间，避免连续攻击时重复播放
        if (key.Contains("attack", StringComparison.Ordinal))
        {
            lock (_attackVoiceLock)
            {
                var now = DateTime.Now;
                var elapsed = (now - _lastAttackVoiceTime).TotalMilliseconds;
                GD.Print($"[chizuruCharacter] DEBUG TryPlayFromSfxCmd: key={key}, elapsed={elapsed:F0}ms, _lastAttackVoiceTime={_lastAttackVoiceTime:O}, now={now:O}");
                if (elapsed < AttackVoiceCooldownMs)
                {
                    // 在冷却时间内，跳过播放
                    GD.Print($"[chizuruCharacter] DEBUG TryPlayFromSfxCmd: SKIPPED (cooldown)");
                    return false;
                }
                _lastAttackVoiceTime = now;
                GD.Print($"[chizuruCharacter] DEBUG TryPlayFromSfxCmd: UPDATED _lastAttackVoiceTime={_lastAttackVoiceTime:O}");
            }
        }

        return TryPlay(path, linearVolume);
    }

    public static bool TryPlayDeath(Player? player, float linearVolume = 1f)
    {
        if (!IsChizuruPlayer(player))
            return false;

        return TryPlay(DeathPath, linearVolume);
    }

    /// <summary>
    /// 播放固定路径的 SFX（用于攻击动画中的专属音效）
    /// </summary>
    public static bool TryPlaySfx(string resourcePath, float linearVolume = 1f)
    {
        if (string.IsNullOrWhiteSpace(resourcePath))
            return false;

        // 如果是攻击语音，检查冷却时间，避免重复播放
        if (resourcePath.Contains("/attack/", StringComparison.OrdinalIgnoreCase))
        {
            lock (_attackVoiceLock)
            {
                var now = DateTime.Now;
                var elapsed = (now - _lastAttackVoiceTime).TotalMilliseconds;
                GD.Print($"[chizuruCharacter] DEBUG TryPlaySfx: path={resourcePath}, elapsed={elapsed:F0}ms, cooldown={AttackVoiceCooldownMs}ms");
                if (elapsed < AttackVoiceCooldownMs)
                {
                    // 在冷却时间内，跳过播放
                    GD.Print($"[chizuruCharacter] DEBUG TryPlaySfx: SKIPPED (cooldown)");
                    return false;
                }
                _lastAttackVoiceTime = now;
            }
        }

        return TryPlay(resourcePath, linearVolume);
    }

    /// <summary>
    /// 重置攻击语音冷却（用于开始新的攻击序列）
    /// </summary>
    public static void ResetAttackVoiceCooldown()
    {
        lock (_attackVoiceLock)
        {
            _lastAttackVoiceTime = DateTime.MinValue;
        }
    }

    private static bool TryResolvePath(string key, out string path)
    {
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

        if (key.Contains("hit", StringComparison.Ordinal))
        {
            path = PickRandom(HitPool);
            return true;
        }

        if (key.Contains("die", StringComparison.Ordinal) || key.Contains("death", StringComparison.Ordinal))
        {
            path = DeathPath;
            return true;
        }

        if (key.Contains("skill", StringComparison.Ordinal))
        {
            path = PickRandom(SkillPool);
            return true;
        }

        if (key.Contains("select", StringComparison.Ordinal))
        {
            path = SelectPath;
            return true;
        }

        path = string.Empty;
        return false;
    }

    private static bool TryPlay(string resourcePath, float linearVolume)
    {
        var stream = ResourceLoader.Load<AudioStream>(resourcePath, cacheMode: ResourceLoader.CacheMode.Reuse);
        if (stream == null)
        {
            ChizuruMainFile.Logger.Warn($"[Audio] Failed to load stream: {resourcePath}");
            return false;
        }

        var host = EnsureHostNode();
        if (host == null)
            return false;

        var player = new AudioStreamPlayer
        {
            Name = $"ChizuruSfx_{++_playerCounter}",
            Stream = stream,
            VolumeLinear = Mix(resourcePath, linearVolume)
        };

        host.AddChild(player);
        player.Finished += () => player.QueueFree();
        player.Play();
        return true;
    }

    private static Node? EnsureHostNode()
    {
        if (_audioHost != null && GodotObject.IsInstanceValid(_audioHost) && _audioHost.IsInsideTree())
            return _audioHost;

        if (Engine.GetMainLoop() is not SceneTree tree || tree.Root == null)
            return null;

        _audioHost = tree.Root.GetNodeOrNull<Node>("ChizuruAudioHost");
        if (_audioHost != null)
            return _audioHost;

        _audioHost = new Node
        {
            Name = "ChizuruAudioHost",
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

    private static float Mix(string path, float gain)
    {
        const string root = "res://YukiMod/skins/chizuru/audio/voices/";
        float trim = path switch
        {
            DeathPath => -3.5f,
            SelectPath => 0f,
            SkillReadySfxPath => -13.5f,
            $"{root}sfx/attack_end.wav" => 0f,
            $"{root}sfx/skill/system_buff_shield.wav" => -4f,
            $"{root}sfx/power/power_1.wav" => -12f,
            _ when path.Contains("/sfx/", StringComparison.Ordinal) => -9f,
            _ when path.StartsWith(root + "cast/", StringComparison.Ordinal) => -13f,
            _ when path.StartsWith(root + "hit/", StringComparison.Ordinal) => -1f,
            _ when path.StartsWith(root + "ux/", StringComparison.Ordinal) => -6.5f,
            _ => -4f
        };
        return CznAudioMix.GameSfx(gain * YukiModSharedSettings.VoiceVolume, trim);
    }

    public static bool IsChizuruPlayer(Player? player) =>
        ChizuruSkin.IsActiveFor(player);

    public static bool TryPlayAttackVoice(float linearVolume = 1f)
    {
        if (!ChizuruVfxSettings.IsVoiceEnabled)
            return false;

        lock (_attackVoiceLock)
        {
            var now = DateTime.Now;
            var elapsed = (now - _lastAttackVoiceTime).TotalMilliseconds;
            if (elapsed < AttackVoiceCooldownMs)
                return false;
            _lastAttackVoiceTime = now;
        }

        return TryPlay(PickRandom(AttackPool), linearVolume);
    }

    /// <summary>
    /// 播放Skill准备音效
    /// </summary>
    public static bool TryPlaySkillReadySfx(float linearVolume = 1f)
    {
        return TryPlay(SkillReadySfxPath, linearVolume);
    }

    /// <summary>
    /// Hit 语音冷却跟踪
    /// </summary>
    private static DateTime _lastHitVoiceTime = DateTime.MinValue;

    /// <summary>
    /// Hit 语音冷却锁
    /// </summary>
    private static readonly object _hitVoiceLock = new();

    /// <summary>
    /// Hit 语音冷却时间（毫秒）
    /// </summary>
    private const int HitVoiceCooldownMs = 2000;

    /// <summary>
    /// 随机播放受击语音（带冷却检查）
    /// </summary>
    public static bool TryPlayHitVoice(float linearVolume = 1f)
    {
        lock (_hitVoiceLock)
        {
            var now = DateTime.Now;
            var elapsed = (now - _lastHitVoiceTime).TotalMilliseconds;
            if (elapsed < HitVoiceCooldownMs)
            {
                return false;
            }
            _lastHitVoiceTime = now;
        }
        return TryPlay(PickRandom(HitPool), linearVolume);
    }

    /// <summary>
    /// 随机播放 Power 语音（带冷却检查）
    /// </summary>
    public static bool TryPlayPowerVoice(float linearVolume = 1f)
    {
        lock (_powerVoiceLock)
        {
            var now = DateTime.Now;
            var elapsed = (now - _lastPowerVoiceTime).TotalMilliseconds;
            if (elapsed < PowerVoiceCooldownMs)
            {
                return false;
            }
            _lastPowerVoiceTime = now;
        }
        return TryPlay(PickRandom(PowerPool), linearVolume);
    }

    /// <summary>
    /// 异步播放 Power 语音，返回一个可 await 的 Task。
    /// 如果处于冷却期，返回 null。
    /// </summary>
    public static Task? TryPlayPowerVoiceAsync(float linearVolume = 1f)
    {
        lock (_powerVoiceLock)
        {
            var now = DateTime.Now;
            var elapsed = (now - _lastPowerVoiceTime).TotalMilliseconds;
            if (elapsed < PowerVoiceCooldownMs)
            {
                return null;
            }
            _lastPowerVoiceTime = now;
        }

        var path = PickRandom(PowerPool);
        var stream = ResourceLoader.Load<AudioStream>(path, cacheMode: ResourceLoader.CacheMode.Reuse);
        if (stream == null)
        {
            ChizuruMainFile.Logger.Warn($"[Audio] Failed to load stream: {path}");
            return null;
        }

        var host = EnsureHostNode();
        if (host == null)
            return null;

        var tcs = new TaskCompletionSource<bool>();
        var player = new AudioStreamPlayer
        {
            Name = $"ChizuruSfx_{++_playerCounter}",
            Stream = stream,
            VolumeLinear = Mix(path, linearVolume)
        };

        host.AddChild(player);
        player.Finished += () =>
        {
            player.QueueFree();
            tcs.TrySetResult(true);
        };
        player.Play();
        return tcs.Task;
    }

    /// <summary>
    /// 随机播放Skill语音（带冷却检查）
    /// </summary>
    public static bool TryPlaySkillVoice(float linearVolume = 1f)
    {
        lock (_skillVoiceLock)
        {
            var now = DateTime.Now;
            var elapsed = (now - _lastSkillVoiceTime).TotalMilliseconds;
            if (elapsed < SkillVoiceCooldownMs)
            {
                return false;
            }
            _lastSkillVoiceTime = now;
        }
        return TryPlay(PickRandom(SkillPool), linearVolume);
    }

    /// <summary>
    /// 异步播放Skill语音，返回一个可 await 的 Task（语音播放完毕后完成）
    /// 如果处于冷却期，返回 null
    /// </summary>
    public static Task? TryPlaySkillVoiceAsync(float linearVolume = 1f)
    {
        lock (_skillVoiceLock)
        {
            var now = DateTime.Now;
            var elapsed = (now - _lastSkillVoiceTime).TotalMilliseconds;
            if (elapsed < SkillVoiceCooldownMs)
            {
                return null;
            }
            _lastSkillVoiceTime = now;
        }

        var path = PickRandom(SkillPool);
        var stream = ResourceLoader.Load<AudioStream>(path, cacheMode: ResourceLoader.CacheMode.Reuse);
        if (stream == null)
        {
            ChizuruMainFile.Logger.Warn($"[Audio] Failed to load stream: {path}");
            return null;
        }

        var host = EnsureHostNode();
        if (host == null)
            return null;

        var tcs = new TaskCompletionSource<bool>();
        var player = new AudioStreamPlayer
        {
            Name = $"ChizuruSfx_{++_playerCounter}",
            Stream = stream,
            VolumeLinear = Mix(path, linearVolume)
        };

        host.AddChild(player);
        player.Finished += () =>
        {
            player.QueueFree();
            tcs.TrySetResult(true);
        };
        player.Play();
        return tcs.Task;
    }
}
