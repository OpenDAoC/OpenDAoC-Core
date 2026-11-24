using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Threading;
using DOL.Database;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS.Services;

/// <summary>
/// Keeps the realm money supply in memory and performs cross-realm account-wallet settlements.
/// The only normal supply read is the aggregate query during server startup. All later changes are
/// fed from successful wallet mutation paths, so opening the NPC does not touch the database.
/// </summary>
public static class RealmMoneyExchangeService
{
    internal const int RateScale = 10_000;
    internal const int DefaultMinimumRateBps = 5_000;
    internal const int DefaultMaximumRateBps = 20_000;
    internal const int DefaultQuoteSeconds = 30;

    private const string AggregateSupplySql = """
        SELECT `Realm`,
               SUM(
                   CAST(`Mithril` AS DECIMAL(30, 0)) * 10000000000 +
                   CAST(`Platinum` AS DECIMAL(30, 0)) * 10000000 +
                   CAST(`Gold` AS DECIMAL(30, 0)) * 10000 +
                   CAST(`Silver` AS DECIMAL(30, 0)) * 100 +
                   CAST(`Copper` AS DECIMAL(30, 0))
               ) AS `TotalCopper`
        FROM `AccountXMoney`
        WHERE `Realm` IN (1, 2, 3)
        GROUP BY `Realm`
        """;

    private static readonly Logger Log = LoggerManager.Create(typeof(RealmMoneyExchangeService));
    private static readonly object InitializationSync = new();
    private static readonly object[] SupplyLocks = [new(), new(), new(), new()];
    private static readonly decimal[] SupplyByRealm = new decimal[(int)eRealm._LastPlayerRealm + 1];
    private static int _initialized;

    public static bool IsAvailable => Volatile.Read(ref _initialized) != 0
        && Properties.REALM_MONEY_TRANSFER_ENABLED;

    public static bool Init()
    {
        lock (InitializationSync)
        {
            if (Volatile.Read(ref _initialized) != 0)
                return true;

            if (!Properties.REALM_MONEY_TRANSFER_ENABLED)
            {
                Volatile.Write(ref _initialized, 1);
                Log.Info("Realm money exchange is disabled by server property.");
                return true;
            }

            decimal[] totals = new decimal[SupplyByRealm.Length];
            ExceptionDispatchInfo failure = null;

            try
            {
                // This deliberately projects only the five denomination columns and returns one
                // row per realm instead of materialising every account wallet at startup.
                GameServer.Database.ExecuteReader(AggregateSupplySql, Array.Empty<QueryParameter>(), reader =>
                {
                    try
                    {
                        while (reader.Read())
                        {
                            int realm = reader.GetInt32(0);
                            if (realm < (int)eRealm._FirstPlayerRealm || realm > (int)eRealm._LastPlayerRealm
                                || reader.IsDBNull(1))
                                continue;

                            totals[realm] = Convert.ToDecimal(reader.GetValue(1), CultureInfo.InvariantCulture);
                        }
                    }
                    catch (Exception ex)
                    {
                        failure = ExceptionDispatchInfo.Capture(ex);
                    }
                });

                failure?.Throw();

                for (int realm = (int)eRealm._FirstPlayerRealm; realm <= (int)eRealm._LastPlayerRealm; realm++)
                    SupplyByRealm[realm] = Math.Max(0m, totals[realm]);

                Volatile.Write(ref _initialized, 1);
                Log.Info($"Realm money exchange supply cache initialized: Albion={SupplyByRealm[(int)eRealm.Albion]:N0}, Midgard={SupplyByRealm[(int)eRealm.Midgard]:N0}, Hibernia={SupplyByRealm[(int)eRealm.Hibernia]:N0} copper.");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Realm money exchange supply cache initialization failed.", ex);
                return false;
            }
        }
    }

    public static RealmMoneySupplySnapshot GetSnapshot()
    {
        // Take the three small locks in a fixed order so the returned quote sees a coherent
        // cross-realm snapshot without making every money mutation contend on one global lock.
        lock (SupplyLocks[(int)eRealm.Albion])
        lock (SupplyLocks[(int)eRealm.Midgard])
        lock (SupplyLocks[(int)eRealm.Hibernia])
        {
            return new(
                SupplyByRealm[(int)eRealm.Albion],
                SupplyByRealm[(int)eRealm.Midgard],
                SupplyByRealm[(int)eRealm.Hibernia]);
        }
    }

    public static int GetRateBps(RealmMoneySupplySnapshot snapshot, eRealm sourceRealm, eRealm targetRealm)
    {
        return RealmMoneyExchangePolicy.CalculateRateBps(
            snapshot.GetSupply(sourceRealm),
            snapshot.GetSupply(targetRealm),
            GetMinimumRateBps(),
            GetMaximumRateBps());
    }

    public static bool TryParseRealm(string value, out eRealm realm)
    {
        realm = value?.Trim().ToLowerInvariant() switch
        {
            "alb" or "albion" or "1" => eRealm.Albion,
            "mid" or "midgard" or "2" => eRealm.Midgard,
            "hib" or "hibernia" or "3" => eRealm.Hibernia,
            _ => eRealm.None
        };
        return IsPlayerRealm(realm);
    }

    public static bool TryParseAmount(string value, out long copper)
    {
        copper = 0;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        string normalized = value.Trim().ToLowerInvariant();
        long multiplier = 1;
        string numeric = normalized;

        if (normalized.EndsWith("mithril", StringComparison.Ordinal))
        {
            multiplier = Money.GetMoney(1, 0, 0, 0, 0);
            numeric = normalized[..^7];
        }
        else if (normalized.EndsWith("mith", StringComparison.Ordinal))
        {
            multiplier = Money.GetMoney(1, 0, 0, 0, 0);
            numeric = normalized[..^4];
        }
        else if (normalized.EndsWith("platinum", StringComparison.Ordinal))
        {
            multiplier = Money.GetMoney(0, 1, 0, 0, 0);
            numeric = normalized[..^8];
        }
        else if (normalized.EndsWith("plat", StringComparison.Ordinal))
        {
            multiplier = Money.GetMoney(0, 1, 0, 0, 0);
            numeric = normalized[..^4];
        }
        else if (normalized.EndsWith("gold", StringComparison.Ordinal))
        {
            multiplier = Money.GetMoney(0, 0, 1, 0, 0);
            numeric = normalized[..^4];
        }
        else if (normalized.EndsWith("silver", StringComparison.Ordinal))
        {
            multiplier = Money.GetMoney(0, 0, 0, 1, 0);
            numeric = normalized[..^6];
        }
        else if (normalized.EndsWith("silv", StringComparison.Ordinal))
        {
            multiplier = Money.GetMoney(0, 0, 0, 1, 0);
            numeric = normalized[..^4];
        }
        else if (normalized.EndsWith("copper", StringComparison.Ordinal))
        {
            numeric = normalized[..^6];
        }
        else if (normalized.EndsWith("copp", StringComparison.Ordinal))
        {
            numeric = normalized[..^4];
        }
        else if (normalized.Length > 1)
        {
            char suffix = normalized[^1];
            multiplier = suffix switch
            {
                'm' => Money.GetMoney(1, 0, 0, 0, 0),
                'p' => Money.GetMoney(0, 1, 0, 0, 0),
                'g' => Money.GetMoney(0, 0, 1, 0, 0),
                's' => Money.GetMoney(0, 0, 0, 1, 0),
                'c' => 1L,
                _ => 0L
            };
            if (multiplier != 0)
                numeric = normalized[..^1];
        }

        if (multiplier == 0
            || !decimal.TryParse(numeric, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out decimal amount)
            || amount <= 0m)
            return false;

        if (amount > Money.MaximumBalance / (decimal)multiplier)
            return false;

        decimal total = amount * multiplier;
        if (total != decimal.Truncate(total) || total > Money.MaximumBalance)
            return false;

        copper = (long)total;
        return copper > 0;
    }

    public static int CurrentFeeBps => GetFeeBps();

    public static bool TryCreateQuote(GamePlayer player, eRealm targetRealm, long sourceAmount,
        out RealmMoneyQuote quote, out string error)
    {
        quote = default;
        error = null;

        if (!CanUseExchange(player, out error))
            return false;

        if (!IsPlayerRealm(targetRealm))
        {
            error = "That is not a valid destination realm.";
            return false;
        }

        if (targetRealm == player.Realm)
        {
            error = "You are already in that realm.";
            return false;
        }

        if (sourceAmount <= 0 || sourceAmount > Money.MaximumBalance)
        {
            error = "The transfer amount must be greater than zero and fit in one wallet.";
            return false;
        }

        long available = player.GetCurrentMoney();
        if (sourceAmount > available)
        {
            error = $"You only have {Money.GetString(available)} available in {GlobalConstants.RealmToName(player.Realm)}.";
            return false;
        }

        RealmMoneySupplySnapshot snapshot = GetSnapshot();
        int rateBps = GetRateBps(snapshot, player.Realm, targetRealm);
        if (!RealmMoneyExchangePolicy.TryCalculateOutput(sourceAmount, rateBps, GetFeeBps(),
            out long grossTargetAmount, out long fee, out long targetAmount))
        {
            error = "That transfer would not fit in the destination wallet after the exchange rate and fee.";
            return false;
        }

        int quoteSeconds = Properties.REALM_MONEY_TRANSFER_QUOTE_SECONDS > 0
            ? Properties.REALM_MONEY_TRANSFER_QUOTE_SECONDS
            : DefaultQuoteSeconds;

        quote = new RealmMoneyQuote(
            player.Realm,
            targetRealm,
            sourceAmount,
            grossTargetAmount,
            fee,
            targetAmount,
            rateBps,
            DateTimeOffset.UtcNow.AddSeconds(quoteSeconds),
            snapshot.GetSupply(player.Realm),
            snapshot.GetSupply(targetRealm));
        return true;
    }

    public static bool TryExecuteQuote(GamePlayer player, RealmMoneyQuote quote,
        out long receivedAmount, out string error)
    {
        receivedAmount = 0;
        error = null;

        if (!CanUseExchange(player, out error))
            return false;

        if (quote.SourceAmount <= 0 || quote.TargetAmount <= 0 || quote.SourceRealm != player.Realm)
        {
            error = "That exchange quote is no longer valid for this character.";
            return false;
        }

        if (quote.TargetRealm == quote.SourceRealm || !IsPlayerRealm(quote.TargetRealm))
        {
            error = "That exchange destination is no longer valid.";
            return false;
        }

        if (quote.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            error = "That exchange quote has expired. Please request a new quote.";
            return false;
        }

        if (!IsQuoteCurrent(quote))
        {
            error = "The realm money rate changed while you were deciding. Please request a new quote.";
            return false;
        }

        bool committed = false;
        try
        {
            GamePlayer targetOnline = FindOnlineAccountPlayer(player, quote.TargetRealm);
            if (targetOnline != null && CharacterModeRules.IsRaceTo50(targetOnline))
            {
                error = "The destination realm currently has a Race to 50 character online for this account. Try again after it leaves the world.";
                return false;
            }

            LoadOrCreateWallets(player, quote.TargetRealm, targetOnline,
                out DbAccountXMoney sourceWallet, out DbAccountXMoney targetWallet);
            if (sourceWallet == null || targetWallet == null)
            {
                error = "The shared account wallets could not be prepared. Please try again.";
                return false;
            }

            if (!GamePlayer.TrySettleRealmTransfer(player, targetOnline, sourceWallet, targetWallet,
                quote.SourceAmount, quote.TargetAmount,
                out long sourceBefore, out long sourceAfter,
                out long targetBefore, out long targetAfter))
            {
                error = "The exchange could not be committed. Your balance was not changed; please try again.";
                return false;
            }
            committed = true;

            // The fee leaves the player economy. The cached totals therefore receive the exact
            // same deltas as the committed wallet rows, without another database read.
            RecordRealmMoneyDelta(quote.SourceRealm, -quote.SourceAmount);
            RecordRealmMoneyDelta(quote.TargetRealm, quote.TargetAmount);

            MoneyContext sourceContext = new("RealmTransfer", quote.TargetRealm.ToString(),
                $"to {GlobalConstants.RealmToName(quote.TargetRealm)}");
            MoneyAuditService.RecordSpend(player, EMoneySink.RealmTransfer, quote.SourceAmount,
                sourceBefore, sourceAfter, sourceContext);

            if (targetOnline != null)
            {
                MoneyContext targetContext = new("RealmTransfer", quote.SourceRealm.ToString(),
                    $"from {GlobalConstants.RealmToName(quote.SourceRealm)}");
                EconomyGuardService.RecordMoney(targetOnline, EMoneySource.RealmTransfer,
                    quote.TargetAmount, targetBefore, targetAfter, targetContext);
                MoneyAuditService.RecordGain(targetOnline, EMoneySource.RealmTransfer,
                    quote.TargetAmount, targetBefore, targetAfter, targetContext);
                targetOnline.Out.SendUpdateMoney();
                if (targetOnline is BTPlayer destinationPlayer)
                    destinationPlayer.WebSocket.SendPlayerMoneyWeight();
            }

            receivedAmount = quote.TargetAmount;
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Realm money exchange execution failed.", ex);
            if (committed)
            {
                receivedAmount = quote.TargetAmount;
                return true;
            }

            error = "The exchange service encountered an error. Please try again.";
            return false;
        }
    }

    /// <summary>Feeds a successful online wallet mutation into the in-memory realm supply.</summary>
    public static void RecordMoneyChange(GamePlayer player, long delta)
    {
        if (player == null || EconomyGuardService.IsBotPlayer(player) || CharacterModeRules.IsRaceTo50(player))
            return;

        RecordRealmMoneyDelta(player.Realm, delta);
    }

    /// <summary>Feeds a newly created shared wallet into the in-memory realm supply.</summary>
    public static void RecordWalletCreated(eRealm realm, long balance)
    {
        RecordRealmMoneyDelta(realm, balance);
    }

    /// <summary>Feeds a successful offline shared-wallet settlement into the cache.</summary>
    public static void RecordWalletChange(eRealm realm, long delta)
    {
        RecordRealmMoneyDelta(realm, delta);
    }

    private static void RecordRealmMoneyDelta(eRealm realm, long delta)
    {
        if (delta == 0 || !IsPlayerRealm(realm) || Volatile.Read(ref _initialized) == 0)
            return;

        lock (SupplyLocks[(int)realm])
        {
            int index = (int)realm;
            SupplyByRealm[index] = Math.Max(0m, SupplyByRealm[index] + delta);
        }
    }

    private static bool CanUseExchange(GamePlayer player, out string error)
    {
        error = null;
        if (!IsAvailable)
        {
            error = "Realm money exchange is currently unavailable.";
            return false;
        }

        if (player?.Client?.Account == null)
        {
            error = "A valid account is required for realm money exchange.";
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

        if (!IsPlayerRealm(player.Realm))
        {
            error = "Your current realm is not eligible for exchange.";
            return false;
        }

        return true;
    }

    private static GamePlayer FindOnlineAccountPlayer(GamePlayer source, eRealm targetRealm)
    {
        string accountId = source.Client?.Account?.ObjectId;
        if (string.IsNullOrEmpty(accountId) || ClientService.Instance == null)
            return null;

        return ClientService.Instance.GetPlayer(static (player, key) =>
            player.Realm == key.Realm
            && string.Equals(player.Client?.Account?.ObjectId, key.AccountId, StringComparison.Ordinal),
            (AccountId: accountId, Realm: targetRealm));
    }

    private static void LoadOrCreateWallets(GamePlayer source, eRealm targetRealm,
        GamePlayer targetOnline, out DbAccountXMoney sourceWallet, out DbAccountXMoney targetWallet)
    {
        string accountId = source.Client.Account.ObjectId;
        List<DbAccountXMoney> wallets = DOLDB<DbAccountXMoney>.SelectObjects(
            DB.Column("AccountID").IsEqualTo(accountId)
                .And(DB.Column("Realm").IsIn(new[] { (int)source.Realm, (int)targetRealm })));

        sourceWallet = null;
        targetWallet = null;
        foreach (DbAccountXMoney wallet in wallets)
        {
            if (wallet.Realm == (int)source.Realm)
                sourceWallet = wallet;
            else if (wallet.Realm == (int)targetRealm)
                targetWallet = wallet;
        }

        sourceWallet = EnsureWallet(source, source.Realm, null, sourceWallet);
        targetWallet = EnsureWallet(source, targetRealm, targetOnline, targetWallet);
    }

    private static DbAccountXMoney EnsureWallet(GamePlayer source, eRealm realm,
        GamePlayer onlinePlayer, DbAccountXMoney wallet)
    {
        if (wallet != null)
            return wallet;

        string accountId = source.Client.Account.ObjectId;
        long initialBalance = onlinePlayer != null
            ? onlinePlayer.GetCurrentMoney()
            : SumAccountCharacters(source, realm);

        wallet = new DbAccountXMoney
        {
            AccountId = accountId,
            Realm = (int)realm
        };
        GamePlayer.SetSettlementWallet(wallet, initialBalance);

        if (GameServer.Database.AddObject(wallet))
        {
            RecordWalletCreated(realm, initialBalance);
            return wallet;
        }

        // A concurrent login or save may have created the row between the select and insert.
        return DOLDB<DbAccountXMoney>.SelectObject(
            DB.Column("AccountID").IsEqualTo(accountId)
                .And(DB.Column("Realm").IsEqualTo((int)realm)));
    }

    private static long SumAccountCharacters(GamePlayer source, eRealm realm)
    {
        long total = 0;
        if (source.Client?.Account?.Characters == null)
            return total;

        foreach (DbCoreCharacter character in source.Client.Account.Characters)
        {
            if (character != null && (eRealm)character.Realm == realm)
                total = SaturatingAdd(total, Money.GetMoney(character.Mithril, character.Platinum,
                    character.Gold, character.Silver, character.Copper));
        }

        return total;
    }

    private static long SaturatingAdd(long left, long right)
    {
        if (right > 0 && left > long.MaxValue - right)
            return long.MaxValue;
        if (right < 0 && left < long.MinValue - right)
            return long.MinValue;
        return left + right;
    }

    private static bool IsPlayerRealm(eRealm realm) =>
        realm >= eRealm._FirstPlayerRealm && realm <= eRealm._LastPlayerRealm;

    private static bool IsQuoteCurrent(RealmMoneyQuote quote)
    {
        RealmMoneySupplySnapshot snapshot = GetSnapshot();
        if (snapshot.GetSupply(quote.SourceRealm) != quote.SourceSupply
            || snapshot.GetSupply(quote.TargetRealm) != quote.TargetSupply)
            return false;

        int rateBps = GetRateBps(snapshot, quote.SourceRealm, quote.TargetRealm);
        return RealmMoneyExchangePolicy.TryCalculateOutput(quote.SourceAmount, rateBps, GetFeeBps(),
                   out long grossTargetAmount, out long fee, out long targetAmount)
            && rateBps == quote.RateBps
            && grossTargetAmount == quote.GrossTargetAmount
            && fee == quote.Fee
            && targetAmount == quote.TargetAmount;
    }

    private static int GetFeeBps()
    {
        return Math.Clamp(Properties.REALM_MONEY_TRANSFER_FEE_BPS, 0, RateScale - 1);
    }

    private static int GetMinimumRateBps()
    {
        int minimum = Properties.REALM_MONEY_TRANSFER_MIN_RATE_BPS;
        return minimum > 0 ? Math.Min(minimum, RateScale) : DefaultMinimumRateBps;
    }

    private static int GetMaximumRateBps()
    {
        int maximum = Properties.REALM_MONEY_TRANSFER_MAX_RATE_BPS;
        return maximum > 0 ? Math.Max(maximum, RateScale) : DefaultMaximumRateBps;
    }
}

public readonly record struct RealmMoneySupplySnapshot(
    decimal AlbionCopper,
    decimal MidgardCopper,
    decimal HiberniaCopper)
{
    public decimal GetSupply(eRealm realm) => realm switch
    {
        eRealm.Albion => AlbionCopper,
        eRealm.Midgard => MidgardCopper,
        eRealm.Hibernia => HiberniaCopper,
        _ => 0m
    };
}

public readonly record struct RealmMoneyQuote(
    eRealm SourceRealm,
    eRealm TargetRealm,
    long SourceAmount,
    long GrossTargetAmount,
    long Fee,
    long TargetAmount,
    int RateBps,
    DateTimeOffset ExpiresAtUtc,
    decimal SourceSupply,
    decimal TargetSupply);

internal static class RealmMoneyExchangePolicy
{
    internal static int CalculateRateBps(decimal sourceSupply, decimal targetSupply, int minimumRateBps, int maximumRateBps)
    {
        int minimum = Math.Clamp(minimumRateBps > 0 ? minimumRateBps : RealmMoneyExchangeService.DefaultMinimumRateBps, 1, RealmMoneyExchangeService.RateScale);
        int maximum = Math.Max(maximumRateBps > 0 ? maximumRateBps : RealmMoneyExchangeService.DefaultMaximumRateBps, RealmMoneyExchangeService.RateScale);
        if (maximum < minimum)
            maximum = minimum;

        decimal ratio = sourceSupply <= 0m
            ? (targetSupply <= 0m ? 1m : maximum / (decimal)RealmMoneyExchangeService.RateScale)
            : targetSupply / sourceSupply;
        decimal rate = decimal.Round(ratio * RealmMoneyExchangeService.RateScale, 0, MidpointRounding.AwayFromZero);
        if (rate < minimum)
            rate = minimum;
        if (rate > maximum)
            rate = maximum;
        return (int)Math.Min(rate, int.MaxValue);
    }

    internal static bool TryCalculateOutput(long sourceAmount, int rateBps, int feeBps,
        out long grossTargetAmount, out long fee, out long targetAmount)
    {
        grossTargetAmount = 0;
        fee = 0;
        targetAmount = 0;

        if (sourceAmount <= 0 || sourceAmount > Money.MaximumBalance)
            return false;

        int safeRate = Math.Max(0, rateBps);
        int safeFee = Math.Clamp(feeBps, 0, RealmMoneyExchangeService.RateScale - 1);
        decimal gross = decimal.Floor((decimal)sourceAmount * safeRate / RealmMoneyExchangeService.RateScale);
        if (gross <= 0m || gross > Money.MaximumBalance)
            return false;

        decimal feeDecimal = decimal.Ceiling(gross * safeFee / RealmMoneyExchangeService.RateScale);
        decimal target = gross - feeDecimal;
        if (target <= 0m || target > Money.MaximumBalance)
            return false;

        grossTargetAmount = (long)gross;
        fee = (long)feeDecimal;
        targetAmount = (long)target;
        return true;
    }
}
