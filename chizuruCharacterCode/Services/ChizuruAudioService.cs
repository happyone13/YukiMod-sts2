using chizuruCharacter.chizuruCharacterCode.Character;
using chizuruCharacter.chizuruCharacterCode.Settings;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using STS2RitsuLib;

namespace chizuruCharacter.chizuruCharacterCode.Services;

public static class ChizuruAudioService
{
    private static readonly string[] AttackPool =
    [
        "res://chizuruCharacter/audio/voices/attack/attack_01.wav",
        "res://chizuruCharacter/audio/voices/attack/attack_02.wav",
        "res://chizuruCharacter/audio/voices/attack/attack_03.wav",
        "res://chizuruCharacter/audio/voices/attack/attack_04.wav",
        "res://chizuruCharacter/audio/voices/attack/attack_05.wav",
    ];

    private static readonly string[] CastPool =
    [
        "res://chizuruCharacter/audio/voices/cast/cast_01.wav",
        "res://chizuruCharacter/audio/voices/cast/cast_02.wav",
    ];

    private static readonly string[] HitPool =
    [
        "res://chizuruCharacter/audio/voices/hit/hit_01.wav",
        "res://chizuruCharacter/audio/voices/hit/hit_02.wav",
    ];

    private const string DeathPath = "res://chizuruCharacter/audio/voices/death/death_01.wav";
    private const string SelectPath = "res://chizuruCharacter/audio/bgm/char_select.wav";

    private static readonly string[] SkillPool =
    [
        "res://chizuruCharacter/audio/voices/skill/skill_01.wav",
        "res://chizuruCharacter/audio/voices/skill/skill_02.wav",
        "res://chizuruCharacter/audio/voices/skill/skill_03.wav",
        "res://chizuruCharacter/audio/voices/skill/skill_04.wav",
        "res://chizuruCharacter/audio/voices/skill/skill_05.wav",
    ];

    private const string SkillReadySfxPath = "res://chizuruCharacter/audio/voices/sfx/skill/skill_ready.wav";

    private static readonly string[] PowerPool =
    [
        "res://chizuruCharacter/audio/voices/power/power_1.wav",
        "res://chizuruCharacter/audio/voices/power/power_2.wav",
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

        // 应用用户设置的 SFX 音量倍率
        linearVolume *= (float)GetSfxVolume();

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

        // 判断是否为角色语音（攻击/受击/技能/Power 语音）
        bool isVoice = resourcePath.Contains("/attack/", StringComparison.OrdinalIgnoreCase)
                       || resourcePath.Contains("/hit/", StringComparison.OrdinalIgnoreCase)
                       || resourcePath.Contains("/skill/", StringComparison.OrdinalIgnoreCase)
                       || resourcePath.Contains("/power/", StringComparison.OrdinalIgnoreCase)
                       || resourcePath.Contains("/death/", StringComparison.OrdinalIgnoreCase);

        // 语音使用独立的 VoiceVolume 设置，其他 SFX 使用 SfxVolume
        if (isVoice)
        {
            linearVolume *= (float)GetVoiceVolume();
        }
        else
        {
            linearVolume *= (float)GetSfxVolume();
        }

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
            VolumeDb = LinearToDb(linearVolume)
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

    private static float LinearToDb(float linearVolume)
    {
        if (linearVolume <= 0f)
            return -80f;

        return Mathf.LinearToDb(Mathf.Max(linearVolume, 0.0001f));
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

        linearVolume *= (float)GetVoiceVolume();
        return TryPlay(PickRandom(AttackPool), linearVolume);
    }

    /// <summary>
    /// 播放Skill准备音效
    /// </summary>
    public static bool TryPlaySkillReadySfx(float linearVolume = 1f)
    {
        linearVolume *= (float)GetSfxVolume();
        return TryPlay(SkillReadySfxPath, linearVolume);
    }

    /// <summary>
    /// 从 RitsuLib 数据存储读取用户设置的 SFX 音量倍率（0.0 ~ 1.0），默认 0.7
    /// </summary>
    private static double GetSfxVolume()
    {
        try
        {
            var store = RitsuLibFramework.GetDataStore(ChizuruMainFile.HostModId);
            var settings = store.Get<ChizuruSettingsData>(ChizuruMainFile.SettingsDataKey);
            return settings?.SfxVolume ?? 0.7;
        }
        catch
        {
            return 0.7;
        }
    }

    /// <summary>
    /// 从 RitsuLib 数据存储读取用户设置的语音音量倍率（0.0 ~ 1.0），默认 1.0
    /// </summary>
    private static double GetVoiceVolume()
    {
        try
        {
            var store = RitsuLibFramework.GetDataStore(ChizuruMainFile.HostModId);
            var settings = store.Get<ChizuruSettingsData>(ChizuruMainFile.SettingsDataKey);
            return settings?.VoiceVolume ?? 1.0;
        }
        catch
        {
            return 1.0;
        }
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
        // 应用语音音量设置
        linearVolume *= (float)GetVoiceVolume();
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
        // 应用语音音量设置
        linearVolume *= (float)GetVoiceVolume();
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

        // 应用语音音量设置
        linearVolume *= (float)GetVoiceVolume();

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
            VolumeDb = LinearToDb(linearVolume)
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
        // 应用语音音量设置
        linearVolume *= (float)GetVoiceVolume();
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

        // 应用语音音量设置
        linearVolume *= (float)GetVoiceVolume();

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
            VolumeDb = LinearToDb(linearVolume)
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
