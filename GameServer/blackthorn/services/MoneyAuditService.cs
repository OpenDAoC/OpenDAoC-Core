using System;
using DOL.Database;

namespace DOL.GS.Services;

/// <summary>
/// Gold audit trail. One MoneyChanged event per player money change (in or out) with the
/// balance before and after, one GuildBankChanged per guild bank change, and a MoneyBalance
/// at login/logout so balances can be charted for every character that plays.
/// Bots are skipped: autobots earn on every kill and would drown the log.
/// </summary>
public static class MoneyAuditService
{
    public const string MoneyChanged = "MoneyChanged";
    public const string MoneyBalance = "MoneyBalance";
    public const string GuildBankChanged = "GuildBankChanged";
    public const string OfflineMoneyChanged = "OfflineMoneyChanged";

    public static void RecordGain(GamePlayer player, EMoneySource source, long amount, long before, long after, object context = null)
    {
        if (amount == 0 || !ShouldRecord(player))
            return;

        Record(player, "in", source.ToString(), amount, before, after, context);
    }

    public static void RecordSpend(GamePlayer player, EMoneySink sink, long amount, long before, long after, object context = null)
    {
        if (amount == 0 || !ShouldRecord(player))
            return;

        Record(player, "out", sink.ToString(), amount, before, after, context);
    }

    public static void RecordBalance(GamePlayer player, string reason)
    {
        if (!ShouldRecord(player))
            return;

        Emit(player, MoneyBalance, new
        {
            Reason = reason,
            Balance = player.GetCurrentMoney(),
            Account = player.Client?.Account?.Name,
            player.Level,
            Realm = player.Realm.ToString(),
            PrivLevel = player.Client?.Account?.PrivLevel ?? 0
        });
    }

    /// <summary>
    /// Money changed on a character's database row without a GamePlayer (offline seller payouts,
    /// API purchases for offline characters, starting gold).
    /// </summary>
    public static void RecordOffline(DbCoreCharacter character, string direction, string reason, long amount, long before, long after, object context = null)
    {
        if (character == null || amount == 0)
            return;

        Emit(character.ObjectId, character.Name, OfflineMoneyChanged, new
        {
            Direction = direction,
            Reason = reason,
            Amount = Math.Abs(amount),
            Before = before,
            After = after,
            Account = character.AccountName,
            character.Level,
            Realm = ((eRealm)character.Realm).ToString(),
            Context = Describe(context)
        });
    }

    public static void RecordGuildBank(Guild guild, string reason, double before, double after, GamePlayer actor = null)
    {
        if (guild == null || before == after || (actor != null && EconomyGuardService.IsBotPlayer(actor)))
            return;

        Emit(actor != null ? AuditLogService.GetPlayerId(actor) : string.Empty, actor?.Name, GuildBankChanged, new
        {
            GuildId = guild.GuildID,
            GuildName = guild.Name,
            Reason = reason,
            Direction = after > before ? "in" : "out",
            Amount = (long)Math.Abs(after - before),
            Before = (long)before,
            After = (long)after,
            Account = actor?.Client?.Account?.Name
        });
    }

    /// <summary>Unit tests watch emitted events here; null in production.</summary>
    internal static Action<string, object> Observer;

    private static void Emit(GamePlayer player, string type, object details) =>
        Emit(AuditLogService.GetPlayerId(player), player.Name, type, details);

    private static void Emit(string ownerId, string ownerName, string type, object details)
    {
        AuditLogService.Record(ownerId, ownerName, type, details);
        Observer?.Invoke(type, details);
    }

    private static bool ShouldRecord(GamePlayer player) =>
        player?.Client?.Account != null && !EconomyGuardService.IsBotPlayer(player);

    private static void Record(GamePlayer player, string direction, string reason, long amount, long before, long after, object context)
    {
        Emit(player, MoneyChanged, new
        {
            Direction = direction,
            Reason = reason,
            Amount = Math.Abs(amount),
            Before = before,
            After = after,
            Account = player.Client.Account.Name,
            player.Level,
            Realm = player.Realm.ToString(),
            Region = player.CurrentRegionID,
            PrivLevel = player.Client.Account.PrivLevel,
            Context = Describe(context)
        });
    }

    internal static object Describe(object context) => context switch
    {
        null => null,
        EconomyRewardSource origin => new { Kind = "Source", origin.Id, origin.Name },
        DbInventoryItem item => new { Kind = "Item", Id = item.Id_nb, item.Name, item.Count },
        DbItemTemplate template => new { Kind = "Item", Id = template.Id_nb, template.Name },
        GamePlayer other => new { Kind = "Player", Id = AuditLogService.GetPlayerId(other), other.Name },
        GameObject obj => new { Kind = obj.GetType().Name, Id = obj.InternalID, obj.Name },
        Guild guild => new { Kind = "Guild", Id = guild.GuildID, guild.Name },
        DbCoreCharacter character => new { Kind = "Player", Id = character.ObjectId, character.Name },
        MoneyContext custom => new { Kind = custom.Kind, custom.Id, custom.Name, custom.Count },
        string text => new { Kind = "Note", Name = text },
        _ => new { Kind = context.GetType().Name, Name = context.ToString() }
    };
}

/// <summary>Free-form context for a money change (an item bought, a service, a counterparty).</summary>
public readonly record struct MoneyContext(string Kind, string Id, string Name, int Count = 0);
