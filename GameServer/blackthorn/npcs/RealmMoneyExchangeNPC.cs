using System;
using System.Text;
using DOL.GS.Services;

namespace DOL.GS;

/// <summary>
/// NPC front end for moving a player's shared account money between realms.
/// Configure an NPC with guild/script name "Realm Money Exchange".
/// </summary>
public sealed class RealmMoneyExchangeNPC : GameNPC
{
    private const string AlbionEquipmentTemplateId = "GuardsmanExeter";
    private const string MidgardEquipmentTemplateId = "MidTownGuard2";
    private const string HiberniaEquipmentTemplateId = "5e18bcd7-2028-4428-8c00-d71ccee331b8";

    public override bool AddToWorld()
    {
        ApplyRealmAppearance();
        return base.AddToWorld();
    }

    public override bool Interact(GamePlayer player)
    {
        if (!base.Interact(player))
            return false;

        if (!CanUse(player, out string error))
        {
            SayTo(player, error);
            return false;
        }

        TurnTo(player);
        SayTo(player, BuildWelcomeMessage(player));
        return true;
    }

    private void ApplyRealmAppearance()
    {
        Name = Realm switch
        {
            eRealm.Albion => "Aldric",
            eRealm.Midgard => "Haldor",
            eRealm.Hibernia => "Caelan",
            _ => "The Realm Exchanger"
        };
        GuildName = "Realm Money Exchange";

        EquipmentTemplateID = null;
        Inventory = null;
        string equipmentTemplateId;

        switch (Realm)
        {
            case eRealm.Albion:
                Model = 92;
                equipmentTemplateId = AlbionEquipmentTemplateId;
                break;

            case eRealm.Midgard:
                Model = 156;
                equipmentTemplateId = MidgardEquipmentTemplateId;
                break;

            case eRealm.Hibernia:
                Model = 318;
                equipmentTemplateId = HiberniaEquipmentTemplateId;
                break;

            default:
                Inventory = null;
                return;
        }

        LoadEquipmentTemplateFromDatabase(equipmentTemplateId);
    }

    public override bool WhisperReceive(GameLiving source, string text)
    {
        if (!base.WhisperReceive(source, text))
            return false;

        if (source is not GamePlayer player)
            return false;

        if (!CanUse(player, out string accessError))
        {
            SayTo(player, accessError);
            return false;
        }

        if (RealmMoneyExchangeService.TryParseRealm(text, out eRealm selectedRealm))
        {
            if (selectedRealm == player.Realm)
            {
                SayTo(player, "That is already your current realm.");
                return true;
            }

            SayTo(player, BuildRateMessage(player));
            return true;
        }

        if (text.Equals("/currency", StringComparison.OrdinalIgnoreCase)
            || text.Equals("currency", StringComparison.OrdinalIgnoreCase))
        {
            SayTo(player, "Use /currency <target_realm> <amount>, for example /currency hib 10p.");
            return true;
        }

        return true;
    }

    private static string BuildWelcomeMessage(GamePlayer player)
    {
        eRealm firstTarget = GetOtherRealm(player.Realm, 0);
        eRealm secondTarget = GetOtherRealm(player.Realm, 1);
        return $"Welcome, {player.Name}. I can move shared account money from {GlobalConstants.RealmToName(player.Realm)} to another realm. Everything is done by using the command [/currency].\n\n"
            + $"To which realm do you want to send money, [{GlobalConstants.RealmToName(firstTarget)}] or [{GlobalConstants.RealmToName(secondTarget)}]?";
    }

    private static string BuildRateMessage(GamePlayer player)
    {
        RealmMoneySupplySnapshot snapshot = RealmMoneyExchangeService.GetSnapshot();
        StringBuilder message = new();
        message.AppendLine($"Currency Rates: (Fee: {RealmMoneyExchangeService.CurrentFeeBps / 100m:0.##}%)");

        eRealm firstTarget = GetOtherRealm(player.Realm, 0);
        eRealm secondTarget = GetOtherRealm(player.Realm, 1);
        AppendRate(message, snapshot, player.Realm, firstTarget);
        AppendRate(message, snapshot, player.Realm, secondTarget);
        return message.ToString().TrimEnd();
    }

    private static void AppendRate(StringBuilder message, RealmMoneySupplySnapshot snapshot,
        eRealm sourceRealm, eRealm targetRealm)
    {
        int rateBps = RealmMoneyExchangeService.GetRateBps(snapshot, sourceRealm, targetRealm);
        decimal multiplier = rateBps / (decimal)RealmMoneyExchangeService.RateScale;
        message.AppendLine($"From {GlobalConstants.RealmToName(sourceRealm)} to {GlobalConstants.RealmToName(targetRealm)}: [{multiplier:0.####}x]");
    }

    private static bool CanUse(GamePlayer player, out string error)
    {
        if (!RealmMoneyExchangeService.IsAvailable)
        {
            error = "Realm money exchange is currently unavailable.";
            return false;
        }

        if (player == null || player.Client?.Account == null)
        {
            error = "A valid account is required for this service.";
            return false;
        }

        if (player.HCFlag)
        {
            error = "Hardcore characters cannot use realm money exchange.";
            return false;
        }

        if (!CharacterModeRules.CanUseSharedEconomy(player, true))
        {
            error = "Race to 50 characters cannot use realm money exchange.";
            return false;
        }

        error = null;
        return true;
    }

    private static eRealm GetOtherRealm(eRealm currentRealm, int index)
    {
        int found = 0;
        foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
        {
            if (realm == currentRealm)
                continue;

            if (found++ == index)
                return realm;
        }

        return eRealm.None;
    }
}
