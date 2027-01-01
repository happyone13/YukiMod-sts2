using cznlib.Cards;
using MegaCrit.Sts2.Core.Models;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Cards;
using TestTheSpire;
using Xunit;
using YukiMod.YukiModCode.Cards;
using YukiMod.YukiModCode.Mechanics.Settings;
using Character = YukiMod.YukiModCode.Character.YukiMod;

namespace YukiMod.Tests;

public sealed class CardVisualOwnershipTests : CombatTestSuite
{
    private const string FacePath = "%CardContainer/" + CznCardSkinFace.FaceNodeName;

    protected override void ConfigureBattle(CombatTestBattleBuilder battle) =>
        battle.Player<Character>().AddEnemy<BigDummy>().WithSeed("yuki-card-ownership");

    [Fact]
    public async Task All_registered_models_have_card_local_art_and_known_dynamic_scenes()
    {
        await Play(await AddToHand<DefendYuki>());
        var types = typeof(DefendYuki).Assembly.GetTypes().Where(t => !t.IsAbstract && (typeof(YukiModCard).IsAssignableFrom(t) || typeof(YukiModTokenCard).IsAssignableFrom(t))).ToArray();
        Assert.Equal(107, types.Length);
        var live = new List<string>();
        foreach (var type in types)
        {
            string key = ModelDb.GetId(type).Entry;
            var choice = Assert.Single(CznCardSkinRegistry.GetChoices(key), c => c.SkinId == "YukiMod:base");
            var spec = Assert.IsType<CznCardSkinSpec>(choice.Spec);
            Assert.True(ResourceLoader.Exists(spec.StaticTexturePath!), key);
            Assert.Equal(type == typeof(GloomyEscape), spec.StaticTexturePath!.EndsWith("/card.png"));
            if (spec.SpineScenePath == null) continue;
            Assert.True(ResourceLoader.Exists(spec.SpineScenePath), key);
            live.Add(type.Name);
        }
        Assert.Equal(new[] { "BaDao", "BingDianZhiRen", "HeiYunAoYiCan", "HeiYunAoYiHeiWu", "HeiYunAoYiMie", "HeiYunXinFa", "HuangHunDeJiBan", "MiHuoYiJi", "PoBingZhan", "TouXiZhan", "YaZhiZhunBei", "YaoGuaiShouLie", "YeHuo", "YueDu", "YueYing", "ZhaoJia" }, live.OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Shared_face_reuses_controls_updates_cost_and_returns_vanilla_card_cleanly()
    {
        await Play(await AddToHand<DefendYuki>());
        var owned = await AddToHand<DefendYuki>();
        var vanilla = await AddToHand<StrikeIronclad>();
        var card = CreateCard();
        var reference = CreateCard();
        try
        {
            reference.Model = vanilla;
            Refresh(reference);
            card.Model = owned;
            Refresh(card);
            var face = card.GetNode<CznCardSkinFace>(FacePath);
            Assert.True(face.Visible);
            var cost = face.GetNode<Label>("Header/EnergyGroup/EnergyLabel");
            owned.UpgradeInternal();
            owned.EnergyCost.SetThisTurn(0);
            Refresh(card);
            Assert.Same(face, card.GetNode<CznCardSkinFace>(FacePath));
            Assert.Same(cost, face.GetNode<Label>("Header/EnergyGroup/EnergyLabel"));
            Assert.Equal("0", cost.Text);
            Assert.NotEmpty(face.GetNode<Label>("Header/CategoryRow/CategoryLabel").Text);
            Assert.NotEmpty(face.GetNode<Label>("Header/TitleLabel").Text);
            card.Model = vanilla;
            Refresh(card);
            Assert.Null(card.GetNodeOrNull<Node>(FacePath));
            Assert.Equal(reference.GetNode<TextureRect>("%Portrait").Texture, card.GetNode<TextureRect>("%Portrait").Texture);
            foreach (string path in new[] { "%TitleLabel", "%EnergyIcon", "%TypeLabel", "%Frame" })
            {
                var expected = reference.GetNode<Control>(path);
                var actual = card.GetNode<Control>(path);
                Assert.Equal(expected.Position, actual.Position);
                Assert.Equal(expected.Visible, actual.Visible);
                Assert.Equal(expected.GetIndex(), actual.GetIndex());
            }
        }
        finally
        {
            card.Free();
            reference.Free();
        }
    }

    [Fact]
    public async Task Dynamic_portrait_reuses_one_viewport_and_releases_it_on_toggle_and_pool_return()
    {
        await Play(await AddToHand<DefendYuki>());
        var owned = await AddToHand<BaDao>();
        var card = CreateCard();
        bool previous = YukiModSharedSettings.DynamicCardPortraitsEnabled;
        try
        {
            YukiModSharedSettings.SetDynamicCardPortraitsEnabled(true, persist: false);
            card.Model = owned;
            Refresh(card);
            var face = card.GetNode<CznCardSkinFace>(FacePath);
            var slot = face.GetNode<Control>("LiveArtSlot");
            var art = face.GetNode<TextureRect>("Art");
            var root = Assert.Single(slot.GetChildren());
            Assert.NotNull(root.GetNode<SubViewport>("ViewportContainer/SubViewport"));
            Refresh(card);
            Assert.Same(root, Assert.Single(slot.GetChildren()));
            YukiModSharedSettings.SetDynamicCardPortraitsEnabled(false, persist: false);
            Assert.Empty(slot.GetChildren());
            Assert.True(art.Visible);
            Assert.NotNull(art.Texture);
            YukiModSharedSettings.SetDynamicCardPortraitsEnabled(true, persist: false);
            Assert.Single(slot.GetChildren());
            card.OnFreedToPool();
            Assert.Null(card.GetNodeOrNull<Node>(FacePath));
            Assert.Empty(slot.GetChildren());
            Assert.Null(card.GetNode<TextureRect>("%Portrait").Texture);
        }
        finally
        {
            card.Free();
            YukiModSharedSettings.SetDynamicCardPortraitsEnabled(previous, persist: false);
        }
    }

    private static NCard CreateCard()
    {
        var result = ResourceLoader.Load<PackedScene>("res://scenes/cards/card.tscn").Instantiate<NCard>();
        result.Scale = Vector2.One * 1.2f;
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(result);
        return result;
    }

    private static void Refresh(NCard card) => card.UpdateVisuals(PileType.Hand, CardPreviewMode.Normal);
}
