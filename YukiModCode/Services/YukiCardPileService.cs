using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace YukiMod.YukiModCode.Services;

public static class YukiCardPileService
{
    public static int MaxCardsInHand
    {
        get { return CardPile.MaxCardsInHand; }
    }

    public static IEnumerable<CardModel> GetCombatGeneratablePoolCards(Player player)
    {
        var constraint = player.RunState.CardMultiplayerConstraint;
        var isSingleplayer = player.RunState.Players.Count <= 1
            && constraint != CardMultiplayerConstraint.MultiplayerOnly;

        return player.Character.CardPool
            .GetUnlockedCards(player.UnlockState, constraint)
            .Where(card => IsCombatGeneratableCard(card, isSingleplayer));
    }

    public static bool IsCombatGeneratableCard(CardModel card, bool isSingleplayer)
    {
        if (card.Rarity is not (CardRarity.Basic or CardRarity.Common or CardRarity.Uncommon or CardRarity.Rare))
        {
            return false;
        }

        if (isSingleplayer && card.MultiplayerConstraint == CardMultiplayerConstraint.MultiplayerOnly)
        {
            return false;
        }

        if (!isSingleplayer && card.MultiplayerConstraint == CardMultiplayerConstraint.SingleplayerOnly)
        {
            return false;
        }

        return true;
    }

    public static async Task AddGeneratedCardsToCombat(IEnumerable<CardModel> cards, PileType pileType, Player owner)
    {
        var cardList = cards.ToList();
        await CardPileCmd.AddGeneratedCardsToCombat(cardList, pileType, owner, CardPilePosition.Top);

        if (pileType != PileType.Hand)
        {
            return;
        }

        foreach (var card in cardList)
        {
            YukiInspirationService.ActivateInspiration(card);
        }
    }
}
