using Godot;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Saves;
using TestTheSpire;
using Xunit;
using YukiMod.YukiModCode.Cards;
using YukiMod.YukiModCode.Mechanics.Settings;
using YukiMod.YukiModCode.Services;
using YukiCharacter = YukiMod.YukiModCode.Character.YukiMod;

namespace YukiMod.Tests;

public sealed class AudioMixTests : CombatTestSuite
{
    protected override void ConfigureBattle(CombatTestBattleBuilder battle) => battle
        .Player<YukiCharacter>().AddEnemy<BigDummy>().WithSeed("yuki-audio-mix");

    [Fact]
    public async Task Ultimate_effect_combines_character_and_game_sliders_once()
    {
        await Play(await AddToHand<StrikeYuki>(), EnemyAt(0));
        var settings = SaveManager.Instance.SettingsSave;
        var (master, sfx, voice) = (settings.VolumeMaster, settings.VolumeSfx, YukiModSharedSettings.VoiceVolume);
        const string path = "res://YukiMod/sound/se_1057_ug_all_attack.wav";
        try
        {
            settings.VolumeMaster = 0.5f;
            YukiModSharedSettings.SetVoiceVolume(0.8f, persist: false);
            foreach (float level in new[] { 0.5f, 0f, 1f })
            {
                settings.VolumeSfx = level;
                Assert.True(YukiAudioService.TryPlayResource(path));
                var host = ((SceneTree)Engine.GetMainLoop()).Root.GetNode<Node>("YukiAudioHost");
                var player = host.GetChildren().OfType<AudioStreamPlayer>().Last(p => p.Stream?.ResourcePath == path);
                try
                {
                    Assert.Equal(0.8f * Mathf.DbToLinear(-12f) * 0.25f * level * level, player.VolumeLinear, 5);
                }
                finally
                {
                    player.Stop();
                    player.QueueFree();
                }
            }
        }
        finally
        {
            settings.VolumeMaster = master;
            settings.VolumeSfx = sfx;
            YukiModSharedSettings.SetVoiceVolume(voice, persist: false);
        }
    }
}
