namespace DOL.GS;

/// <summary>
/// Why money left a player. Every <see cref="GamePlayer.RemoveMoney(EMoneySink, long)"/> call names one,
/// so the gold audit log (MoneyChanged events) can say where gold went.
/// </summary>
public enum EMoneySink
{
    MerchantPurchase = 1,
    Trade = 2,
    MarketPurchase = 3,
    ConsignmentPurchase = 4,
    CraftOrder = 5,
    GuildBankDeposit = 6,
    GuildCreation = 7,
    GuildEmblem = 8,
    GuildFinder = 9,
    HousePurchase = 10,
    HouseRent = 11,
    HouseUpgrade = 12,
    Repair = 13,
    Recharge = 14,
    Enchant = 15,
    Healer = 16,
    Buff = 17,
    Travel = 18,
    Teleport = 19,
    Respec = 20,
    LastName = 21,
    BaseStats = 22,
    Bounty = 23,
    SiegeBlueprint = 24,
    KeepHookpoint = 25,
    RealmStanding = 26,
    Quest = 27,
    Trigger = 28,
    Dialog = 29,
    GMCommand = 30,
    RealmTransfer = 31,
    Unknown = 100
}
