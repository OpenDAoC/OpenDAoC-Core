using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using DOL.Database;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    /// <summary>One account's permanent invite code.</summary>
    [DataTable(TableName = "RecruitCode")]
    public class DbRecruitCode : DataObject
    {
        private string m_account;
        private string m_code;

        [DataElement(AllowDbNull = false, Unique = true, Varchar = 255)]
        public string Account { get => m_account; set { Dirty = true; m_account = value; } }

        [DataElement(AllowDbNull = false, Unique = true, Varchar = 16)]
        public string Code { get => m_code; set { Dirty = true; m_code = value; } }
    }

    /// <summary>
    /// Who recruited an account. An account can be recruited once, ever, so the recruit is unique.
    /// QualifiedAt stays MinValue until a character on the recruit's account reaches the qualifying level.
    /// </summary>
    [DataTable(TableName = "RecruitLink")]
    public class DbRecruitLink : DataObject
    {
        private string m_recruit;
        private string m_inviter;
        private DateTime m_linkedAt;
        private DateTime m_qualifiedAt = DateTime.MinValue;
        private bool m_flagged;
        private string m_flagReason;

        [DataElement(AllowDbNull = false, Unique = true, Varchar = 255)]
        public string RecruitAccount { get => m_recruit; set { Dirty = true; m_recruit = value; } }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string InviterAccount { get => m_inviter; set { Dirty = true; m_inviter = value; } }

        [DataElement(AllowDbNull = false)]
        public DateTime LinkedAt { get => m_linkedAt; set { Dirty = true; m_linkedAt = value; } }

        [DataElement(AllowDbNull = false)]
        public DateTime QualifiedAt { get => m_qualifiedAt; set { Dirty = true; m_qualifiedAt = value; } }

        /// <summary>Held for GM review (shared IP); pays nothing until cleared with /recruit clear.</summary>
        [DataElement(AllowDbNull = false)]
        public bool Flagged { get => m_flagged; set { Dirty = true; m_flagged = value; } }

        [DataElement(AllowDbNull = true, Varchar = 255)]
        public string FlagReason { get => m_flagReason; set { Dirty = true; m_flagReason = value; } }

        public bool IsQualified => QualifiedAt > DateTime.MinValue;
    }

    /// <summary>Account-wide recruit rested bonus and when it runs out.</summary>
    [DataTable(TableName = "RecruitBonus")]
    public class DbRecruitBonus : DataObject
    {
        private string m_account;
        private DateTime m_expiresAt;

        [DataElement(AllowDbNull = false, Unique = true, Varchar = 255)]
        public string Account { get => m_account; set { Dirty = true; m_account = value; } }

        [DataElement(AllowDbNull = false)]
        public DateTime ExpiresAt { get => m_expiresAt; set { Dirty = true; m_expiresAt = value; } }
    }

    public static class RecruitAFriendService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public const int QUALIFYING_LEVEL = 10;
        public const int BONUS_DAYS_PER_RECRUIT = 7;
        public const int BONUS_DAYS_FOR_RECRUIT = 7;
        public const int MAX_BONUS_DAYS = 30;

        /// <summary>Rested bonus while the recruit bonus runs; the normal rested bonus is 50%.</summary>
        public const int BOOSTED_RESTED_PERCENT = 100;
        public const int NORMAL_RESTED_PERCENT = 50;

        /// <summary>Offline time counts this many times over toward the rested pool while the bonus runs.</summary>
        public const double BOOSTED_REFILL_MULTIPLIER = 2.0;

        public static readonly (int Count, string Title)[] Tiers =
        {
            (1, "Friend of Blackthorn"),
            (10, "Blackthorn Recruiter"),
            (25, "Herald of Blackthorn"),
        };

        private const string CODE_ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        private static readonly object _linkLock = new();

        // Rested bonus is read on every kill, so expiry and recruit counts are cached per account.
        private static readonly ConcurrentDictionary<string, DateTime> _bonusCache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, int> _countCache = new(StringComparer.OrdinalIgnoreCase);

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DbRecruitCode));
            GameServer.Database.RegisterDataObject(typeof(DbRecruitLink));
            GameServer.Database.RegisterDataObject(typeof(DbRecruitBonus));
            GameEventMgr.AddHandler(GamePlayerEvent.LevelUp, new DOLEventHandler(OnLevelUp));
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            GameEventMgr.RemoveHandler(GamePlayerEvent.LevelUp, new DOLEventHandler(OnLevelUp));
        }

        public static string GetOrCreateCode(string account)
        {
            DbRecruitCode existing = DOLDB<DbRecruitCode>.SelectObject(DB.Column("Account").IsEqualTo(account));
            if (existing != null)
                return existing.Code;

            for (int attempt = 0; attempt < 10; attempt++)
            {
                string code = new string(Enumerable.Range(0, 8).Select(_ => CODE_ALPHABET[RandomNumberGenerator.GetInt32(CODE_ALPHABET.Length)]).ToArray());
                if (DOLDB<DbRecruitCode>.SelectObject(DB.Column("Code").IsEqualTo(code)) != null)
                    continue;

                var row = new DbRecruitCode { Account = account, Code = code };
                if (GameServer.Database.AddObject(row))
                    return code;

                // Lost a race with a parallel request for the same account.
                existing = DOLDB<DbRecruitCode>.SelectObject(DB.Column("Account").IsEqualTo(account));
                if (existing != null)
                    return existing.Code;
            }

            return null;
        }

        public static DbRecruitLink GetLinkForRecruit(string account)
        {
            return DOLDB<DbRecruitLink>.SelectObject(DB.Column("RecruitAccount").IsEqualTo(account));
        }

        public static IList<DbRecruitLink> GetRecruits(string inviter)
        {
            return DOLDB<DbRecruitLink>.SelectObjects(DB.Column("InviterAccount").IsEqualTo(inviter));
        }

        public static int GetQualifiedCount(string inviter)
        {
            if (string.IsNullOrEmpty(inviter))
                return 0;

            return _countCache.GetOrAdd(inviter, a => GetRecruits(a).Count(l => l.IsQualified && !l.Flagged));
        }

        public static DateTime GetBonusExpiry(string account)
        {
            if (string.IsNullOrEmpty(account))
                return DateTime.MinValue;

            return _bonusCache.GetOrAdd(account, a =>
                DOLDB<DbRecruitBonus>.SelectObject(DB.Column("Account").IsEqualTo(a))?.ExpiresAt ?? DateTime.MinValue);
        }

        public static bool HasBonus(GamePlayer player)
        {
            return GetBonusExpiry(player?.Client?.Account?.Name) > DateTime.Now;
        }

        /// <summary>Percentage of earned XP/RP/BP the rested pool pays on top.</summary>
        public static int GetRestedBonusPercent(GamePlayer player)
        {
            return HasBonus(player) ? BOOSTED_RESTED_PERCENT : NORMAL_RESTED_PERCENT;
        }

        /// <summary>
        /// Links recruitAccount to the owner of code. Returns null on success or a message for the player.
        /// </summary>
        public static string Accept(string recruitAccount, string code, string recruitIp)
        {
            if (string.IsNullOrWhiteSpace(code))
                return "Missing invite code.";

            DbRecruitCode owner = DOLDB<DbRecruitCode>.SelectObject(DB.Column("Code").IsEqualTo(code.Trim().ToUpperInvariant()));
            if (owner == null)
                return "That invite link is not valid.";

            if (string.Equals(owner.Account, recruitAccount, StringComparison.OrdinalIgnoreCase))
                return "You cannot recruit yourself.";

            DbAccount recruit = GameServer.Database.FindObjectByKey<DbAccount>(recruitAccount);
            DbAccount inviter = GameServer.Database.FindObjectByKey<DbAccount>(owner.Account);
            if (recruit == null || inviter == null)
                return "Account not found.";

            lock (_linkLock)
            {
                if (GetLinkForRecruit(recruitAccount) != null)
                    return "This account has already been recruited.";

                // A recruit cannot turn around and recruit the person who recruited them.
                DbRecruitLink inviterLink = GetLinkForRecruit(owner.Account);
                if (inviterLink != null && string.Equals(inviterLink.InviterAccount, recruitAccount, StringComparison.OrdinalIgnoreCase))
                    return "You cannot recruit the player who recruited you.";

                // A recruit has to earn the qualifying level after joining, not bring it with them.
                bool alreadyLevelled = DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("AccountName").IsEqualTo(recruitAccount))
                    .Any(ch => ch.Level >= QUALIFYING_LEVEL);
                if (alreadyLevelled)
                    return $"This account already has a level {QUALIFYING_LEVEL}+ character, so it cannot be recruited.";

                string ip = string.IsNullOrEmpty(recruitIp) ? recruit.LastLoginIP : recruitIp;
                bool sharedIp = !string.IsNullOrEmpty(ip) && string.Equals(ip, inviter.LastLoginIP, StringComparison.OrdinalIgnoreCase);

                var link = new DbRecruitLink
                {
                    RecruitAccount = recruit.Name,
                    InviterAccount = inviter.Name,
                    LinkedAt = DateTime.Now,
                    Flagged = sharedIp,
                    FlagReason = sharedIp ? $"Shared IP {ip}" : null,
                };

                if (!GameServer.Database.AddObject(link))
                    return "Unable to link accounts right now. Please try again.";
            }

            log.Info($"RecruitAFriend: {recruitAccount} linked to {owner.Account}");
            return null;
        }

        private static void OnLevelUp(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is not GamePlayer player || player.Level < QUALIFYING_LEVEL)
                return;

            string account = player.Client?.Account?.Name;
            if (string.IsNullOrEmpty(account))
                return;

            try
            {
                TryQualify(account, player);
            }
            catch (Exception ex)
            {
                log.Error($"RecruitAFriend: failed to qualify {account}", ex);
            }
        }

        public static bool TryQualify(string recruitAccount, GamePlayer recruitPlayer = null)
        {
            DbRecruitLink link;
            lock (_linkLock)
            {
                link = GetLinkForRecruit(recruitAccount);
                if (link == null || link.IsQualified || link.Flagged)
                    return false;

                link.QualifiedAt = DateTime.Now;
                GameServer.Database.SaveObject(link);
            }

            _countCache.TryRemove(link.InviterAccount, out _);
            ExtendBonus(link.InviterAccount, BONUS_DAYS_PER_RECRUIT);
            ExtendBonus(link.RecruitAccount, BONUS_DAYS_FOR_RECRUIT);

            int count = GetQualifiedCount(link.InviterAccount);
            log.Info($"RecruitAFriend: {recruitAccount} qualified for {link.InviterAccount} ({count} total)");

            recruitPlayer?.Out.SendMessage($"You reached level {QUALIFYING_LEVEL}! You and the friend who recruited you gain an empowered rested bonus for {BONUS_DAYS_FOR_RECRUIT} days.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            GamePlayer inviter = ClientService.Instance.GetClientFromAccountName(link.InviterAccount)?.Player;
            if (inviter != null)
            {
                inviter.Out.SendMessage($"A friend you recruited reached level {QUALIFYING_LEVEL}! Your empowered rested bonus has been extended by {BONUS_DAYS_PER_RECRUIT} days. Recruits: {count}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                foreach (var tier in Tiers.Where(t => t.Count == count))
                    inviter.Out.SendMessage($"You have earned the title \"{tier.Title}\"!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            }

            return true;
        }

        public static void ExtendBonus(string account, int days)
        {
            DbRecruitBonus row = DOLDB<DbRecruitBonus>.SelectObject(DB.Column("Account").IsEqualTo(account));
            DateTime now = DateTime.Now;
            DateTime start = row != null && row.ExpiresAt > now ? row.ExpiresAt : now;
            DateTime expires = start.AddDays(days);
            DateTime cap = now.AddDays(MAX_BONUS_DAYS);
            if (expires > cap)
                expires = cap;

            if (row == null)
                GameServer.Database.AddObject(new DbRecruitBonus { Account = account, ExpiresAt = expires });
            else
            {
                row.ExpiresAt = expires;
                GameServer.Database.SaveObject(row);
            }

            _bonusCache[account] = expires;
        }

        public static void InvalidateCaches(string account)
        {
            _bonusCache.TryRemove(account, out _);
            _countCache.TryRemove(account, out _);
        }

        public static object BuildStatus(string account)
        {
            DbRecruitLink invitedBy = GetLinkForRecruit(account);
            var recruits = GetRecruits(account).OrderByDescending(l => l.LinkedAt).ToList();
            DateTime bonus = GetBonusExpiry(account);

            return new
            {
                code = GetOrCreateCode(account),
                qualifyingLevel = QUALIFYING_LEVEL,
                bonusDaysPerRecruit = BONUS_DAYS_PER_RECRUIT,
                maxBonusDays = MAX_BONUS_DAYS,
                qualifiedCount = recruits.Count(l => l.IsQualified && !l.Flagged),
                bonusExpiresAt = bonus > DateTime.Now ? bonus.ToUniversalTime().ToString("o") : null,
                invitedBy = invitedBy != null,
                canAcceptInvite = invitedBy == null,
                tiers = Tiers.Select(t => new { count = t.Count, title = t.Title }),
                // Recruits are shown by their best character, never by account name.
                recruits = recruits.Select(l =>
                {
                    var best = DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("AccountName").IsEqualTo(l.RecruitAccount))
                        .OrderByDescending(ch => ch.Level).FirstOrDefault();
                    return new
                    {
                        name = best?.Name ?? "New recruit",
                        level = best?.Level ?? 0,
                        realm = best?.Realm ?? 0,
                        qualified = l.IsQualified,
                        pending = l.Flagged,
                        linkedAt = l.LinkedAt.ToUniversalTime().ToString("o"),
                    };
                }),
            };
        }
    }

    [APIRoute(APIMethod.GET, "/account/recruit", "Get recruit-a-friend progress")]
    public class GetRecruitStatus : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (string.IsNullOrEmpty(AccountName))
                return;

            await c.Response.WriteAsJsonAsync(new { success = true, recruit = RecruitAFriendService.BuildStatus(AccountName) });
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/account/recruit/accept", "Link this account to a friend's invite")]
    public class AcceptRecruitInvite : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        private class AcceptDto
        {
            public string code { get; set; }
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (string.IsNullOrEmpty(AccountName))
                return;

            using var reader = new StreamReader(c.Request.Body);
            AcceptDto dto = JsonConvert.DeserializeObject<AcceptDto>(await reader.ReadToEndAsync());
            string error = RecruitAFriendService.Accept(AccountName, dto?.code, LoginRouteHandler.GetIpAddress(c));

            await c.Response.WriteAsJsonAsync(new
            {
                success = error == null,
                error = error ?? string.Empty,
                recruit = error == null ? RecruitAFriendService.BuildStatus(AccountName) : null
            });
            taskCompletionSource.SetResult();
        }
    }
}

namespace DOL.GS.PlayerTitles
{
    public abstract class RecruiterTitleBase : SimplePlayerTitle
    {
        protected abstract int Tier { get; }
        private string Name => RecruitAFriendService.Tiers[Tier].Title;

        public override string GetDescription(GamePlayer player) => $"{Name} ({RecruitAFriendService.Tiers[Tier].Count} recruits)";
        public override string GetValue(GamePlayer source, GamePlayer player) => Name;

        public override bool IsSuitable(GamePlayer player)
        {
            return RecruitAFriendService.GetQualifiedCount(player?.Client?.Account?.Name) >= RecruitAFriendService.Tiers[Tier].Count;
        }
    }

    public class FriendOfBlackthornTitle : RecruiterTitleBase { protected override int Tier => 0; }
    public class BlackthornRecruiterTitle : RecruiterTitleBase { protected override int Tier => 1; }
    public class HeraldOfBlackthornTitle : RecruiterTitleBase { protected override int Tier => 2; }
}

namespace DOL.GS.Commands
{
    [Cmd(
        "&recruit",
        ePrivLevel.GM,
        "Recruit-a-friend admin",
        "/recruit info <account>",
        "/recruit flagged - list links held for review",
        "/recruit clear <recruitAccount> - release a flagged link (qualifies it if already level 10)",
        "/recruit unlink <recruitAccount>")]
    public class RecruitCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLowerInvariant())
            {
                case "flagged":
                {
                    var rows = DOLDB<DbRecruitLink>.SelectObjects(DB.Column("Flagged").IsEqualTo(true));
                    DisplayMessage(client, $"{rows.Count} flagged links:");
                    foreach (var r in rows.Take(50))
                        DisplayMessage(client, $"{r.RecruitAccount} <- {r.InviterAccount} ({r.FlagReason})");
                    return;
                }
                case "info" when args.Length > 2:
                {
                    string account = args[2];
                    var by = RecruitAFriendService.GetLinkForRecruit(account);
                    DisplayMessage(client, by == null ? $"{account} was not recruited." : $"{account} recruited by {by.InviterAccount}, qualified={by.IsQualified}, flagged={by.Flagged}");
                    var recruits = RecruitAFriendService.GetRecruits(account);
                    DisplayMessage(client, $"{account} recruited {recruits.Count} ({recruits.Count(r => r.IsQualified && !r.Flagged)} qualified). Bonus until {RecruitAFriendService.GetBonusExpiry(account)}.");
                    foreach (var r in recruits.Take(50))
                        DisplayMessage(client, $" - {r.RecruitAccount} qualified={r.IsQualified} flagged={r.Flagged}");
                    return;
                }
                case "clear" when args.Length > 2:
                {
                    var link = RecruitAFriendService.GetLinkForRecruit(args[2]);
                    if (link == null)
                    {
                        DisplayMessage(client, "No link found.");
                        return;
                    }

                    link.Flagged = false;
                    GameServer.Database.SaveObject(link);
                    bool levelled = DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("AccountName").IsEqualTo(link.RecruitAccount))
                        .Any(ch => ch.Level >= RecruitAFriendService.QUALIFYING_LEVEL);
                    bool qualified = levelled && RecruitAFriendService.TryQualify(link.RecruitAccount);
                    RecruitAFriendService.InvalidateCaches(link.InviterAccount);
                    DisplayMessage(client, $"Cleared {link.RecruitAccount}." + (qualified ? " Qualified and rewarded." : string.Empty));
                    return;
                }
                case "unlink" when args.Length > 2:
                {
                    var link = RecruitAFriendService.GetLinkForRecruit(args[2]);
                    if (link == null)
                    {
                        DisplayMessage(client, "No link found.");
                        return;
                    }

                    GameServer.Database.DeleteObject(link);
                    RecruitAFriendService.InvalidateCaches(link.InviterAccount);
                    DisplayMessage(client, $"Unlinked {link.RecruitAccount} from {link.InviterAccount}.");
                    return;
                }
                default:
                    DisplaySyntax(client);
                    return;
            }
        }
    }
}
