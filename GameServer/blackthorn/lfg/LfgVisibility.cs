using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS;

// Who may see and apply to an LFG posting. Flags combine: Friends | Guild lets the
// leader's launcher friends and guild mates in. None keeps the posting public.
[Flags]
public enum LfgVisibility
{
    Everyone = 0,
    Friends = 1,
    Guild = 2,
    Alliance = 4,
    All = Friends | Guild | Alliance
}

// Viewer identity resolved once per request: the account plus the guilds of its characters.
public sealed class LfgViewer
{
    private readonly Func<IEnumerable<DbCoreCharacter>> _loadCharacters;
    private HashSet<string> _guildIds;
    private readonly Dictionary<string, bool> _friendOf = new(StringComparer.OrdinalIgnoreCase);

    public string AccountName { get; }

    public LfgViewer(string accountName, Func<IEnumerable<DbCoreCharacter>> loadCharacters)
    {
        AccountName = accountName;
        _loadCharacters = loadCharacters;
    }

    public static LfgViewer ForAccount(string accountName) => new(accountName, () =>
        string.IsNullOrWhiteSpace(accountName)
            ? Array.Empty<DbCoreCharacter>()
            : GameServer.Database.SelectObjects<DbCoreCharacter>(DB.Column("AccountName").IsEqualTo(accountName)));

    public static LfgViewer ForPlayer(GamePlayer player) => ForAccount(player?.Client?.Account?.Name);

    public static LfgViewer ForCharacters(string accountName, IEnumerable<DbCoreCharacter> characters) => new(accountName, () => characters);

    public bool IsFriendOf(string creatorAccount)
    {
        if (!_friendOf.TryGetValue(creatorAccount, out bool friends))
            _friendOf[creatorAccount] = friends = AccountFriendService.AreAccountFriends(creatorAccount, AccountName);
        return friends;
    }

    // Characters are only loaded when a restricted posting needs them.
    public HashSet<string> GuildIds
    {
        get
        {
            if (_guildIds != null) return _guildIds;
            _guildIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var character in _loadCharacters() ?? Array.Empty<DbCoreCharacter>())
            {
                if (character == null) continue;
                // Online players carry their current guild; the row may lag until the next save.
                var online = ClientService.Instance.GetPlayerByID(character.ObjectId);
                string guildId = online != null ? online.GuildID : character.GuildID;
                if (!string.IsNullOrEmpty(guildId)) _guildIds.Add(guildId);
            }
            return _guildIds;
        }
    }
}

public static class LfgVisibilityRules
{
    public static LfgVisibility Parse(int value) => (LfgVisibility)value & LfgVisibility.All;

    public static bool IsRestricted(DbLfgPosting posting) => posting != null && Parse(posting.Visibility) != LfgVisibility.Everyone;

    public static bool IsRestricted(LfgPostingSnapshot posting) => posting != null && Parse(posting.Visibility) != LfgVisibility.Everyone;

    // Labels for list badges, e.g. "Friends, Guild".
    public static string Describe(int value)
    {
        var flags = Parse(value);
        if (flags == LfgVisibility.Everyone) return "Everyone";
        var parts = new List<string>(3);
        if (flags.HasFlag(LfgVisibility.Friends)) parts.Add("Friends");
        if (flags.HasFlag(LfgVisibility.Guild)) parts.Add("Guild");
        if (flags.HasFlag(LfgVisibility.Alliance)) parts.Add("Alliance");
        return string.Join(", ", parts);
    }

    public static bool CanView(LFGPosting posting, LfgViewer viewer)
    {
        var db = posting?.DBPosting;
        if (db == null) return false;
        if (!IsRestricted(db)) return true;
        return CanView(db.Visibility, db.CreatorCharacterId, db.VisibilityGuildId, db.CreatorAccountName, HasAccountRequest(posting, viewer?.AccountName), viewer);
    }

    public static bool CanView(LfgPostingSnapshot posting, LfgViewer viewer)
    {
        if (posting == null) return false;
        if (!IsRestricted(posting)) return true;
        bool hasRequest = false;
        // Rejected requests do not count, matching HasAccountRequest for live postings.
        if (!string.IsNullOrEmpty(viewer?.AccountName))
            foreach (var role in posting.Roles ?? new List<LfgPostingRoleSnapshot>())
                foreach (var request in role.JoinRequests ?? new List<LfgJoinRequestSnapshot>())
                    if (!request.IsRejected && SameAccount(request.AccountName, viewer.AccountName)) hasRequest = true;
        return CanView(posting.Visibility, posting.CreatorCharacterId, posting.VisibilityGuildId, posting.CreatorAccountName, hasRequest, viewer);
    }

    private static bool CanView(int visibility, string creatorCharacterId, string storedGuildId, string creatorAccount, bool viewerHasRequest, LfgViewer viewer)
    {
        if (viewer == null || string.IsNullOrWhiteSpace(viewer.AccountName)) return false;
        // The leader and anyone already applied or reserved keep seeing the group.
        if (SameAccount(creatorAccount, viewer.AccountName) || viewerHasRequest) return true;

        var flags = Parse(visibility);
        if (flags.HasFlag(LfgVisibility.Friends) && !string.IsNullOrWhiteSpace(creatorAccount) &&
            viewer.IsFriendOf(creatorAccount))
            return true;

        if ((flags & (LfgVisibility.Guild | LfgVisibility.Alliance)) == 0) return false;
        string guildId = LeaderGuildId(creatorCharacterId, storedGuildId);
        if (string.IsNullOrEmpty(guildId)) return false;
        var viewerGuilds = viewer.GuildIds;
        if (viewerGuilds.Count == 0) return false;
        if (viewerGuilds.Contains(guildId)) return true;
        if (!flags.HasFlag(LfgVisibility.Alliance)) return false;

        var alliance = GuildMgr.GetGuildByGuildID(guildId)?.alliance;
        if (alliance == null) return false;
        foreach (var guild in alliance.Guilds)
            if (guild != null && viewerGuilds.Contains(guild.GuildID)) return true;
        return false;
    }

    // The leader's guild now, not when the posting was made: an online leader carries it live,
    // and an offline leader keeps the stored guild only while its member list still has them.
    private static string LeaderGuildId(string creatorCharacterId, string storedGuildId)
    {
        var online = string.IsNullOrEmpty(creatorCharacterId) ? null : ClientService.Instance.GetPlayerByID(creatorCharacterId);
        if (online != null) return online.GuildID;
        if (string.IsNullOrEmpty(storedGuildId)) return null;
        var guild = GuildMgr.GetGuildByGuildID(storedGuildId);
        if (guild == null) return null;
        return GuildMgr.IsInGuildMemberViews(guild, creatorCharacterId) == false ? null : storedGuildId;
    }

    private static bool HasAccountRequest(LFGPosting posting, string accountName)
    {
        if (string.IsNullOrEmpty(accountName) || posting.Roles == null) return false;
        foreach (var role in posting.Roles)
            foreach (var request in role.JoinRequests)
                if (!request.IsRejected && SameAccount(request.AccountName, accountName)) return true;
        return false;
    }

    // Checks the leader can restrict this way; returns the guild to store, or an error.
    public static string Validate(int requested, DbCoreCharacter leader, bool typedLeader, out string guildId)
    {
        guildId = null;
        if ((requested & ~(int)LfgVisibility.All) != 0) return "Choose who can see this group.";
        var flags = Parse(requested);
        if ((flags & (LfgVisibility.Guild | LfgVisibility.Alliance)) == 0) return null;
        if (typedLeader || leader == null) return "Pick one of your own characters as leader to limit the group to a guild or alliance.";
        var online = ClientService.Instance.GetPlayerByID(leader.ObjectId);
        guildId = online != null ? online.GuildID : leader.GuildID;
        var guild = GuildMgr.GetGuildByGuildID(guildId);
        if (guild == null)
        {
            guildId = null;
            return $"{leader.Name} is not in a guild.";
        }
        if (flags.HasFlag(LfgVisibility.Alliance) && !flags.HasFlag(LfgVisibility.Guild) && guild.alliance == null)
            return $"{guild.Name} is not in an alliance.";
        return null;
    }

    private static bool SameAccount(string a, string b) =>
        !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
