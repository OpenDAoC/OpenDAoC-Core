using System;
using System.Collections.Generic;
using Microsoft.Extensions.Caching.Memory;

namespace DOL.GS.API;

public class Guild
{
    private static IMemoryCache _cache;

    public Guild()
    {
        _cache = new MemoryCache(new MemoryCacheOptions());
    }

    #region Guild Info

    public class GuildInfo
    {
        public string Name { get; set; }
        public int RealmID { get; set; }
        public string Realm { get; set; }
        public int Emblem { get; set; }
        public long RealmPoints { get; set; }
        public long BountyPoints { get; set; }
        public int Members { get; set; }
    }

    public GuildInfo GetGuildInfo(string guildName)
    {
        var _guildInfoCacheKey = "api_guild_info_" + guildName;

        if (!_cache.TryGetValue(_guildInfoCacheKey, out GuildInfo guildInfo))
        {
            var guild = GuildMgr.GetGuildByName(guildName);

            if (guild == null)
                return null;

            var membersCount = 0;
            var members = GuildMgr.GetGuildMemberViews(guild);
            membersCount = members.Count;

            guildInfo = new GuildInfo
            {
                Name = guild.Name,
                RealmID = (int) guild.Realm,
                Realm = guild.Realm.ToString(),
                Emblem = guild.Emblem,
                RealmPoints = guild.RealmPoints,
                BountyPoints = guild.BountyPoints,
                Members = membersCount
            };

            _cache.Set(_guildInfoCacheKey, guildInfo, DateTime.Now.AddMinutes(10));
        }


        return guildInfo;
    }

    public List<GuildInfo> GetAllGuilds()
    {
        var _allGuildsCacheKey = "api_all_guilds";

        if (!_cache.TryGetValue(_allGuildsCacheKey, out List<GuildInfo> allGuilds))
        {
            var guilds = GuildMgr.GetGuilds();

            allGuilds = new List<GuildInfo>(guilds.Count);

            foreach (var guild in guilds)
            {
                if (guild == null)
                    continue;

                var members = GuildMgr.GetGuildMemberViews(guild);
                var membersCount = members.Count;

                var guildInfo = new GuildInfo();
                guildInfo.Name = guild.Name;
                guildInfo.RealmID = (int) guild.Realm;
                guildInfo.Realm = guild.Realm.ToString();
                guildInfo.Emblem = guild.Emblem;
                guildInfo.RealmPoints = guild.RealmPoints;
                guildInfo.BountyPoints = guild.BountyPoints;
                guildInfo.Members = membersCount;

                allGuilds.Add(guildInfo);
            }

            _cache.Set(_allGuildsCacheKey, allGuilds, DateTime.Now.AddMinutes(120));
        }

        return allGuilds;
    }

    public List<GuildInfo> GetTopRPGuilds()
    {
        var _topRPGuildsCacheKey = "api_toprp_guilds";

        if (!_cache.TryGetValue(_topRPGuildsCacheKey, out List<GuildInfo> allGuilds))
        {
            var guilds = GuildMgr.GetGuilds();

            allGuilds = new List<GuildInfo>(guilds.Count);

            guilds.Sort((x, y) => y.RealmPoints.CompareTo(x.RealmPoints));

            foreach (var guild in guilds.GetRange(0, 10))
            {
                if (guild == null)
                    continue;

                var members = GuildMgr.GetGuildMemberViews(guild);
                var membersCount = members.Count;

                var guildInfo = new GuildInfo();
                guildInfo.Name = guild.Name;
                guildInfo.RealmID = (int) guild.Realm;
                guildInfo.Realm = guild.Realm.ToString();
                guildInfo.Emblem = guild.Emblem;
                guildInfo.RealmPoints = guild.RealmPoints;
                guildInfo.BountyPoints = guild.BountyPoints;
                guildInfo.Members = membersCount;

                allGuilds.Add(guildInfo);
            }

            _cache.Set(_topRPGuildsCacheKey, allGuilds, DateTime.Now.AddMinutes(120));
        }

        return allGuilds;
    }

    #endregion
}