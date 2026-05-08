using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using Microsoft.Extensions.Caching.Memory;

namespace DOL.GS.API;

public class Player
{
    private static readonly Logging.Logger log = Logging.LoggerManager.Create(typeof(Player));
    private static IMemoryCache _cache;

    public Player()
    {
        _cache = new MemoryCache(new MemoryCacheOptions());
    }

    #region Player Info

    public class PlayerInfo
    {
        public PlayerInfo()
        {
        }

        public PlayerInfo(DbCoreCharacter player)
        {
            if (player == null)
                return;

            var DBRace = DOLDB<DbRace>.SelectObject(DB.Column("ID").IsEqualTo(player.Race));

            Name = player.Name;
            Lastname = player.LastName;
            Guild = GuildMgr.GetGuildByGuildID(player.GuildID)?.Name;
            Realm = RealmIDtoString(player.Realm);
            RealmID = player.Realm;
            Race = DBRace.Name;
            RaceID = player.Race;
            Class = ScriptMgr.FindCharacterClass(player.Class).Name;
            ClassID = player.Class;
            Level = player.Level;
            RealmPoints = player.RealmPoints;
            RealmRank = GetRR(player.RealmLevel);
            KillsAlbionPlayers = player.KillsAlbionPlayers;
            KillsMidgardPlayers = player.KillsMidgardPlayers;
            KillsHiberniaPlayers = player.KillsHiberniaPlayers;
            KillsAlbionDeathBlows = player.KillsAlbionDeathBlows;
            KillsMidgardDeathBlows = player.KillsMidgardDeathBlows;
            KillsHiberniaDeathBlows = player.KillsHiberniaDeathBlows;
            KillsAlbionSolo = player.KillsAlbionSolo;
            KillsMidgardSolo = player.KillsMidgardSolo;
            KillsHiberniaSolo = player.KillsHiberniaSolo;
            pvpDeaths = player.DeathsPvP;
            lastweekrps = player.LastWeekRps;
            lastweekdeathspvp = player.LastWeekDeathsPvP;
            lastmonthrps = player.LastMonthRps;
            lastmonthdeathspvp = player.LastMonthDeathsPvP;
            currentweekrps = player.CurrentWeekRps;
            currentweekdeathspvp = player.CurrentWeekDeathsPvP;
            currentmonthrps = player.CurrentMonthRps;
            currentmonthdeathspvp = player.CurrentMonthDeathsPvP;

        }

        public string Name { get; }
        public string Lastname { get; }
        public string Guild { get; }
        public string Realm { get; }
        public int RealmID { get; }
        public string Race { get; }
        public int RaceID { get; }
        public string Class { get; }
        public int ClassID { get; }
        public int Level { get; }
        public long RealmPoints { get; }
        public string RealmRank { get; }
        public int KillsAlbionPlayers { get; }
        public int KillsMidgardPlayers { get; }
        public int KillsHiberniaPlayers { get; }
        public int KillsAlbionDeathBlows { get; }
        public int KillsMidgardDeathBlows { get; }
        public int KillsHiberniaDeathBlows { get; }
        public int KillsAlbionSolo { get; }
        public int KillsMidgardSolo { get; }
        public int KillsHiberniaSolo { get; }
        public int pvpDeaths { get; }
        public long lastweekrps { get; }
        public long currentweekrps { get; }
        public long lastmonthrps { get; }
        public long currentmonthrps { get; }
        public long lastmonthdeathspvp { get; }
        public long currentmonthdeathspvp { get; }
        public long lastweekdeathspvp { get; }
        public long currentweekdeathspvp { get; }
    }

    public class PlayerSpec
    {
        public PlayerSpec()
        {
        }
    
        public PlayerSpec(DbCoreCharacter player)
        {
            if (player == null)
                return;
            var specs = new Dictionary<string,int>();
            var realmAbilities = new Dictionary<string,int>();
            
            var DBRace = DOLDB<DbRace>.SelectObject(DB.Column("ID").IsEqualTo(player.Race));

            player.SerializedSpecs.Split(';').ToList().ForEach(x =>
            {
                var spec = x.Split('|');
                if (spec.Length == 2)
                {
                    specs.Add(spec[0], int.Parse(spec[1]));
                }
            });
            
            player.SerializedRealmAbilities.Split(';').ToList().ForEach(x =>
            {
                var spec = x.Split('|');
                if (spec.Length == 2)
                {
                    realmAbilities.Add(spec[0], int.Parse(spec[1]));
                }
            });
            
            Name = player.Name;
            Level = player.Level;
            Realm = RealmIDtoString(player.Realm);
            Class = ScriptMgr.FindCharacterClass(player.Class).Name;
            Race = DBRace.Name;
            Specializations = specs;
            RealmAbilities = realmAbilities;
            
        }
        
        public string Name { get; }
        public int Level { get; }
        
        public string Realm { get; }
        public string Class { get; }
        
        public string Race { get; }
        public Dictionary<string, int> Specializations { get; }
        public Dictionary<string, int> RealmAbilities { get; }
    }
    public class PlayerTradeSkills
    {
        public PlayerTradeSkills()
        {
        }
        
        public PlayerTradeSkills(DbCoreCharacter player)
        {
            if (player == null)
                return;
            var skills = new Dictionary<string,int>();

            if (!string.IsNullOrEmpty(player.SerializedCraftingSkills))
            {
                player.SerializedCraftingSkills.Split(';').ToList().ForEach(x =>
                {
                    var spec = x.Split('|');
                    if (spec.Length == 2 && int.TryParse(spec[1], out int skillValue))
                    {
                        eCraftingSkill skillType;
                        if (int.TryParse(spec[0], out int skillId))
                            skillType = (eCraftingSkill)skillId;
                        else if (!Enum.TryParse(spec[0], out skillType))
                            return;

                        skills.Add(CraftingMgr.getSkillbyEnum(skillType).Name, skillValue);
                    }
                });
            }
            
            Tradeskills = skills;
        }
        
        public Dictionary<string, int> Tradeskills { get; }
    }

    private static string GetRR(int realmLevel)
    {
        var RR = realmLevel + 10;

        var realmRank = string.Empty;

        if (RR >= 100)
            realmRank = $"{RR.ToString().Substring(0, 2)}L{RR.ToString().Substring(2, 1)}";
        else
            realmRank = $"{RR.ToString().Substring(0, 1)}L{RR.ToString().Substring(1, 1)}";

        return realmRank;
    }

    public static bool GetDiscord(string accountName)
    {
        var account = DOLDB<DbAccount>.SelectObject(DB.Column("Name").IsEqualTo(accountName));
        return account.DiscordID is not (null or "");
    }

    private static string RealmIDtoString(int realm)
    {
        switch (realm)
        {
            case 0: return "None";
            case 1: return "Albion";
            case 2: return "Midgard";
            case 3: return "Hibernia";
            default: return "None";
        }
    }

    public PlayerInfo GetPlayerInfo(string playerName)
    {
        var _playerInfoCacheKey = "api_player_info_" + playerName;

        if (_cache.TryGetValue(_playerInfoCacheKey, out PlayerInfo playerInfo)) return playerInfo;
        if (log.IsWarnEnabled)
            log.WarnFormat("[DBTRACE_CONTEXT] API player info: SelectObject<DbCoreCharacter> by name before building player info DTO. playerName={0}", playerName);

        var player = DOLDB<DbCoreCharacter>.SelectObject(DB.Column("Name").IsEqualTo(playerName));

        if (player == null)
            return null;

        playerInfo = new PlayerInfo(player);

        _cache.Set(_playerInfoCacheKey, playerInfo, DateTime.Now.AddMinutes(1));

        return playerInfo;
    }
    
    public List<PlayerSpec> GetPlayerSpec(string playerName)
    {
        var _playerSpecsCacheKey = "api_player_specs_" + playerName;

        if (_cache.TryGetValue(_playerSpecsCacheKey, out List<PlayerSpec> specs)) return specs;
        if (log.IsWarnEnabled)
            log.WarnFormat("[DBTRACE_CONTEXT] API player specs: SelectObject<DbCoreCharacter> by name before building specs DTO. playerName={0}", playerName);

        var player = DOLDB<DbCoreCharacter>.SelectObject(DB.Column("Name").IsEqualTo(playerName));

        if (player == null)
            return null;

        if (player.HideSpecializationAPI)
            return null;

        specs = new List<PlayerSpec> {new (player)};
        
        _cache.Set(_playerSpecsCacheKey, specs, DateTime.Now.AddMinutes(2));

        return specs;
    }
    
    public PlayerTradeSkills GetPlayerTradeSkills(string playerName)
    {
        var _playerTradesCacheKey = "api_player_tradeskills_" + playerName;

        if (_cache.TryGetValue(_playerTradesCacheKey, out PlayerTradeSkills tradeskills)) return tradeskills;
        if (log.IsWarnEnabled)
            log.WarnFormat("[DBTRACE_CONTEXT] API player tradeskills: SelectObject<DbCoreCharacter> by name before building tradeskills DTO. playerName={0}", playerName);

        var player = DOLDB<DbCoreCharacter>.SelectObject(DB.Column("Name").IsEqualTo(playerName));

        tradeskills = new PlayerTradeSkills(player);
        
        _cache.Set(_playerTradesCacheKey, tradeskills, DateTime.Now.AddMinutes(2));

        return tradeskills;
    }

    public List<PlayerInfo> GetAllPlayers()
    {
        var _allPlayersCacheKey = "api_all_players";

        if (_cache.TryGetValue(_allPlayersCacheKey, out List<PlayerInfo> allPlayers)) return allPlayers;
        var dayLimit = DateTime.Now.Subtract(TimeSpan.FromDays(31));
        if (log.IsWarnEnabled)
            log.WarnFormat("[DBTRACE_CONTEXT] API all players: SelectObjects<DbCoreCharacter> for recently played characters. since={0:O}", dayLimit);

        var players = GameServer.Database.SelectObjects<DbCoreCharacter>(DB.Column("LastPlayed").IsGreaterThan(dayLimit));

        allPlayers = new List<PlayerInfo>(players.Count);

        allPlayers.AddRange(players.Select(x => new PlayerInfo(x)));

        _cache.Set(_allPlayersCacheKey, allPlayers, DateTime.Now.AddMinutes(120));

        return allPlayers;
    }

    public IList<PlayerInfo> GetPlayersByGuild(string guildName)
    {
        var _allPlayerByGuildCacheKey = "api_all_players_" + guildName;
        
        if (_cache.TryGetValue(_allPlayerByGuildCacheKey, out IList<PlayerInfo> allPlayers)) return allPlayers;
        
        if (guildName == null)
            return null;

        var guild = GuildMgr.GetGuildByName(guildName);
        if (guild == null)
            return null;

        var guildId = guild.GuildID;
        
        allPlayers = new List<PlayerInfo>();
        if (log.IsWarnEnabled)
            log.WarnFormat("[DBTRACE_CONTEXT] API players by guild: SelectObjects<DbCoreCharacter> by GuildID before building guild player list. guildName={0} guildId={1}", guildName, guildId);

        var players = DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("GuildID").IsEqualTo(guildId));

        foreach (var player in players)
        {
            var thisPlayer = GetPlayerInfo(player.Name);
            if (thisPlayer == null)
                continue;
            allPlayers.Add(thisPlayer);
        }

        _cache.Set(_allPlayerByGuildCacheKey, allPlayers, DateTime.Now.AddMinutes(120));

        return allPlayers;
    }

    #endregion
}
