using DOL.GS.PacketHandler;
using DOL.GS.Services;

namespace DOL.GS.Commands;

[CmdAttribute(
    "&currency",
    ePrivLevel.Player,
        "Transfer shared account money through the targeted Realm Money Exchange NPC.",
    "/currency <target_realm> <amount>")]
public sealed class CurrencyCommandHandler : AbstractCommandHandler, ICommandHandler
{
    private const string PendingQuoteProperty = "RealmMoneyExchangeCommand.PendingQuote";

    public void OnCommand(GameClient client, string[] args)
    {
        if (client?.Player == null)
            return;

        GamePlayer player = client.Player;
        if (args.Length != 3)
        {
            SendUsage(player);
            return;
        }

        if (player.TargetObject is not RealmMoneyExchangeNPC exchangeNpc)
        {
            player.Out.SendMessage("You must target a Realm Money Exchange NPC before using /currency.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return;
        }

        if (!player.IsWithinRadius(exchangeNpc, WorldMgr.INTERACT_DISTANCE))
        {
            player.Out.SendMessage("You are too far away to use the Realm Money Exchange NPC.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return;
        }

        if (!RealmMoneyExchangeService.TryParseRealm(args[1], out eRealm targetRealm))
        {
            player.Out.SendMessage("Usage: /currency <albion|midgard|hibernia> <amount>",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return;
        }

        if (!RealmMoneyExchangeService.TryParseAmount(args[2], out long sourceAmount))
        {
            player.Out.SendMessage("Enter an amount such as 1p, 250g, 12s, or 500c. Use m for mithril.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return;
        }

        if (!RealmMoneyExchangeService.TryCreateQuote(player, targetRealm, sourceAmount,
            out RealmMoneyQuote quote, out string error))
        {
            player.Out.SendMessage(error, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return;
        }

        SetPendingQuote(player, quote);
        player.Out.SendCustomDialog(BuildConfirmation(quote), new CustomDialogResponse(OnTransferResponse));
    }

    private static void OnTransferResponse(GamePlayer player, byte response)
    {
        RealmMoneyQuote quote = player.TempProperties.GetProperty<RealmMoneyQuote>(PendingQuoteProperty);
        player.TempProperties.RemoveProperty(PendingQuoteProperty);

        if (response != 0x01 || quote.SourceAmount <= 0)
        {
            SendSystemMessage(player, "As you wish. No money was moved.");
            return;
        }

        if (!RealmMoneyExchangeService.TryCreateQuote(player, quote.TargetRealm, quote.SourceAmount,
            out RealmMoneyQuote currentQuote, out string currentQuoteError))
        {
            SendSystemMessage(player, currentQuoteError);
            return;
        }

        if (currentQuote.SourceSupply != quote.SourceSupply
            || currentQuote.TargetSupply != quote.TargetSupply
            || currentQuote.RateBps != quote.RateBps
            || currentQuote.GrossTargetAmount != quote.GrossTargetAmount
            || currentQuote.Fee != quote.Fee
            || currentQuote.TargetAmount != quote.TargetAmount)
        {
            SetPendingQuote(player, currentQuote);
            player.Out.SendCustomDialog(
                "The realm supply changed while you were deciding. Please confirm the updated quote.\n\n"
                + BuildConfirmation(currentQuote),
                new CustomDialogResponse(OnTransferResponse));
            return;
        }

        if (!RealmMoneyExchangeService.TryExecuteQuote(player, quote, out long receivedAmount, out string error))
        {
            SendSystemMessage(player, error);
            return;
        }

        player.Out.SendUpdateMoney();
        if (player is BTPlayer sourcePlayer)
            sourcePlayer.WebSocket.SendPlayerMoneyWeight();
        SendSystemMessage(player,
            $"The exchange is complete. {Money.GetString(receivedAmount)} was credited to your {GlobalConstants.RealmToName(quote.TargetRealm)} account balance.");
    }

    private static void SetPendingQuote(GamePlayer player, RealmMoneyQuote quote)
    {
        player.TempProperties.SetProperty(PendingQuoteProperty, quote);
    }

    private static string BuildConfirmation(RealmMoneyQuote quote)
    {
        return $"Move {Money.GetString(quote.SourceAmount)} from {GlobalConstants.RealmToName(quote.SourceRealm)}?\n"
            + $"Destination: {GlobalConstants.RealmToName(quote.TargetRealm)}\n"
            + $"Gross credit: {Money.GetString(quote.GrossTargetAmount)}\n"
            + $"Exchange fee: {Money.GetString(quote.Fee)}\n"
            + $"You receive: {Money.GetString(quote.TargetAmount)}\n\n"
            + "Do you accept?";
    }

    private static void SendUsage(GamePlayer player)
    {
        player.Out.SendMessage(
            "Usage: /currency <target_realm> <amount> (for example: /currency hib 10p)",
            eChatType.CT_System, eChatLoc.CL_SystemWindow);
    }

    private static void SendSystemMessage(GamePlayer player, string message)
    {
        player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
    }
}
