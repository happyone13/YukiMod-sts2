using Godot;
using lin.Characters;
using lin.Diagnostics;
using lin.Settings;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves;
using STS2RitsuLib;

namespace lin.Audio;

internal static class LinAudio
{
    private const string Root = $"{Entry.ResPath}/audio";
    private const string Effects = $"{Root}/char_1018[0]";
    private const string LobbyVoiceChannel = "LinLobbyVoice";
    private const float SfxGain = 1.10f;
    // char_1018[0] 里的角色音效默认再提 60%。只作用于这一目录（Effect 走的就是它），
    // 不涉及 Common 的通用音效、语音，更不碰原版 FMOD 的 SFX 线路。
    private const float CharacterSfxGain = 1.60f;
    private static readonly HashSet<string> MissingClips = new(StringComparer.Ordinal);

    internal static void Effect(Node parent, string clip, float gain = 1f, string? channel = null) =>
        Play(parent, $"{Effects}/{clip}.wav", gain * CharacterSfxGain, channel: channel);

    internal static void Common(Node parent, string clip, float gain = 1f) =>
        Play(parent, $"{Root}/{clip}.ogg", gain);

    internal static void Voice(NCreature actor, string clip, bool interrupt = true) =>
        PlayVoice(actor, clip, "LinVoice", interrupt);

    internal static void RandomVoice(NCreature actor, string clipPrefix, int variants, bool interrupt = true) =>
        Voice(actor, $"{clipPrefix}_{Random.Shared.Next(1, variants + 1):00}", interrupt);

    internal static void LobbyVoice(Node background, string clip) =>
        PlayVoice(background, clip, LobbyVoiceChannel);

    internal static void StopLobbyVoice(Node background) =>
        background.GetNodeOrNull<AudioStreamPlayer>(LobbyVoiceChannel)?.Stop();

    internal static void PlayDepartureVoice(SceneTree tree) =>
        PlayVoice(tree.Root, "stage_enter_01");

    internal static void Slash(NCreature actor, bool second) =>
        Effect(actor, second ? "se_yisol_attack_play_2" : "se_yisol_attack_play_1", channel: "LinSlashSound");

    private static void PlayVoice(Node parent, string clip, string? channel = null, bool interrupt = true) =>
        Play(
            parent,
            LinVoiceLanguages.ResolveAudioPath(
                LinVisualSettings.Read().VoiceLanguage,
                $"vo_1018_{clip}.wav"),
            1f,
            voice: true,
            channel: channel,
            interrupt: interrupt);

    internal static void SuppressNativeAttackSounds(AttackCommand attack)
    {
        attack.WithAttackerFx(attack._attackerVfx);
        attack.WithHitFx(attack.HitVfx);
    }

    internal static void OnCombatVictory(CombatVictoryEvent evt)
    {
        var localPlayer = LocalContext.GetMe(evt.RunState);
        if (localPlayer != null && NCombatRoom.Instance?.GetCreatureNode(localPlayer.Creature) is
            { Visuals: LinCreatureVisuals, Entity.IsAlive: true } actor)
        {
            Voice(actor, "stage_success_01");
        }
    }

    private static void Play(Node parent, string path, float gain, bool voice = false, string? channel = null,
        bool interrupt = true)
    {
        if (NonInteractiveMode.IsActive || !GodotObject.IsInstanceValid(parent) || !parent.IsInsideTree())
            return;

        try
        {
            var existing = channel != null ? parent.GetNodeOrNull<AudioStreamPlayer>(channel) : null;
            var settings = LinVisualSettings.Read();
            var game = SaveManager.Instance.SettingsSave;
            float volume = game.VolumeMaster * game.VolumeMaster * gain * (voice
                ? (float)settings.VoiceVolume
                : (float)settings.SfxVolume * game.VolumeSfx * game.VolumeSfx * SfxGain);
            if (volume <= 0f)
            {
                existing?.Stop();
                return;
            }
            if (!interrupt && existing is { Playing: true })
                return;

            if (!ResourceLoader.Exists(path) || ResourceLoader.Load<AudioStream>(path) is not { } stream)
            {
                if (MissingClips.Add(path))
                    Entry.Logger.Warn($"Lin audio is missing: {path}");
                return;
            }

            var player = existing ?? new AudioStreamPlayer { Name = channel ?? "LinSound" };
            player.Stream = stream;
            player.VolumeDb = Mathf.LinearToDb(volume);
            if (existing == null)
            {
                if (channel == null)
                    player.Finished += player.QueueFree;
                parent.AddChild(player, forceReadableName: true);
            }
            player.Play();
            string safePath = path.Replace('"', '\'').Replace('\r', ' ').Replace('\n', ' ');
            string channelName = channel ?? "<oneshot>";
            LinTrace.AudioInfo("audio.play",
                $"path=\"{safePath}\" voice={voice} channel={channelName} " +
                $"gain={gain:F3} volume={volume:F3} parent={parent.Name}");
            LinPerformanceDiagnostics.Event("audio.play",
                $"path=\"{safePath}\" voice={voice} channel={channelName} volume={volume:F3}");
        }
        catch (Exception error)
        {
            Entry.Logger.Warn($"Lin audio failed for {path}: {error.Message}");
        }
    }
}
