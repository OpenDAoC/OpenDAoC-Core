using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Threading;
using DOL.Database;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public sealed class GuildMgr
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public const long COST_RE_EMBLEM = 2000000; // 200 gold.
        public const int GUILD_FORM_COST_GOLD = 10;
        public static readonly long GuildFormCost = Money.GetMoney(0, 0, GUILD_FORM_COST_GOLD, 0, 0);
        public const int GUILD_NAME_MAX_LENGTH = 30;

        private static readonly Regex GuildNameRegex = new(@"^[a-zA-Z àâäèéêëîïôœùûüÿçÀÂÄÈÉÊËÎÏÔŒÙÛÜŸÇ]+$");

        public static bool IsValidGuildName(string name)
        {
            return !string.IsNullOrWhiteSpace(name)
                && name.Length <= GUILD_NAME_MAX_LENGTH
                && GuildNameRegex.IsMatch(name)
                && !name.Equals("None", StringComparison.OrdinalIgnoreCase)
                && !(GameServer.Instance?.PlayerManager?.InvalidNames[name] ?? false);
        }

        private static readonly Lock _lock = new();
        private static readonly Dictionary<string, Guild> _nameToGuilds = new();
        private static readonly Dictionary<string, Guild> _idToGuild = new();
        private static readonly Dictionary<Guild, Dictionary<string, GuildMemberView>> _guildMemberViews = new();
        private static int _lastID;

        // Used by the hack to make pets untargetable with tab on a PvP server. Effectively creates a dummy guild to get a unique ID.
        public static Guild DummyGuild { get; private set; }

        public static void AddPlayerToGuildMemberViews(GamePlayer player)
        {
            if (player?.Guild == null)
                return;

            lock (_lock)
            {
                if (!_guildMemberViews.TryGetValue(player.Guild, out Dictionary<string, GuildMemberView> value))
                    return;

                GuildMemberView member = new(
                    player.InternalID,
                    player.Name,
                    player.Level.ToString(),
                    player.CharacterClass.ID.ToString(),
                    player.GuildRank.RankLevel.ToString(),
                    player.Group != null ? player.Group.MemberCount.ToString() : "1",
                    GuildMemberView.GetSharedZoneLabel(player),
                    player.GuildNote,
                    player.GuildName,
                    player.RealmLevel.ToString());
                value[player.InternalID] = member;
            }
        }

        public static void AddCharacterToGuildMemberViews(Guild guild, DbCoreCharacter character)
        {
            if (guild == null || character == null)
                return;

            lock (_lock)
            {
                if (!_guildMemberViews.TryGetValue(guild, out Dictionary<string, GuildMemberView> value))
                    return;

                GuildMemberView member = new(
                    character.ObjectId,
                    character.Name,
                    character.Level.ToString(),
                    character.Class.ToString(),
                    character.GuildRank.ToString(),
                    "0",
                    character.LastPlayed.ToShortDateString(),
                    character.GuildNote,
                    null,
                    character.RealmLevel.ToString())
                {
                    LastPlayed = character.LastPlayed
                };
                value[character.ObjectId] = member;
            }
        }

        public static void RemovePlayerFromGuildMemberViews(GamePlayer player)
        {
            if (player?.Guild == null)
                return;

            lock (_lock)
            {
                if (!_guildMemberViews.TryGetValue(player.Guild, out Dictionary<string, GuildMemberView> value))
                    return;

                value.Remove(player.InternalID);
            }
        }

        public static void RemoveCharacterFromGuildMemberViews(Guild guild, string characterId)
        {
            if (guild == null || string.IsNullOrEmpty(characterId))
                return;

            lock (_lock)
            {
                if (_guildMemberViews.TryGetValue(guild, out Dictionary<string, GuildMemberView> value))
                    value.Remove(characterId);
            }
        }

        // Null when the guild's member list is not loaded, so callers can tell "unknown" from "not a member".
        public static bool? IsInGuildMemberViews(Guild guild, string characterId)
        {
            if (guild == null || string.IsNullOrEmpty(characterId))
                return null;

            lock (_lock)
            {
                return _guildMemberViews.TryGetValue(guild, out Dictionary<string, GuildMemberView> value) ? value.ContainsKey(characterId) : null;
            }
        }

        public static Dictionary<string, GuildMemberView> GetGuildMemberViews(Guild guild)
        {
            if (guild == null)
                return null;

            lock (_lock)
            {
                return !_guildMemberViews.TryGetValue(guild, out Dictionary<string, GuildMemberView> value) ?  null : new(value);
            }
        }

        /// <param name="founderAccount">Account founding the guild; checked against guild name
        /// bindings. Null for GM and system guilds, which skip that check.</param>
        public static Guild CreateGuild(eRealm realm, string guildName, GamePlayer creator = null, string founderAccount = null)
        {
            if (!IsValidGuildName(guildName))
                return null;

            lock (_lock)
            {
                if (DoesGuildExist(guildName) || (founderAccount != null && !GuildNameBindingService.IsAllowed(guildName, founderAccount)))
                {
                    creator?.Out.SendMessage($"{guildName} already exists. Please choose a different name.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return null;
                }

                DbGuild dbGuild = new()
                {
                    GuildName = guildName,
                    GuildID = Guid.NewGuid().ToString(),
                    Realm = (byte) realm
                };

                Guild guild = new(dbGuild);

                if (!guild.AddToDatabase())
                {
                    creator?.Out.SendMessage("Database error, unable to add a new guild.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return null;
                }

                AddGuild(guild);
                CreateRanks(guild);

                if (log.IsDebugEnabled)
                    log.Debug($"Create guild; guild name=\"{guildName}\" Realm={GlobalConstants.RealmToName(guild.Realm)}");

                return guild;

                static void CreateRanks(Guild guild)
                {
                    DbGuildRank rank;

                    for (int i = 0; i < 10; i++)
                    {
                        rank = CreateRank(guild, i);
                        GameServer.Database.AddObject(rank);
                        guild.Ranks[i] = rank;
                    }
                }
            }
        }

        public static bool DeleteGuild(string guildName)
        {
            if (string.IsNullOrEmpty(guildName))
                return false;

            lock (_lock)
            {
                Guild guild = GetGuildByName(guildName);

                if (guild == null)
                    return false;

                IList<DbGuild> dbGuilds = DOLDB<DbGuild>.SelectObjects(DB.Column("GuildID").IsEqualTo(guild.GuildID));
                List<DbCoreCharacter> members = new();

                foreach (DbGuild dbGuild in dbGuilds)
                {
                    foreach (DbCoreCharacter character in DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("GuildID").IsEqualTo(dbGuild.GuildID)))
                    {
                        members.Add(character);
                        character.GuildID = string.Empty;
                        GameServer.Database.SaveObject(character);
                    }
                }

                House guildHouse = guild.GuildHouseNumber > 0 ? HouseMgr.GetHouse(guild.GuildHouseNumber) : null;

                if (guildHouse == null)
                {
                    foreach (House house in HouseMgr.GetHouses())
                    {
                        if (house.DatabaseItem.OwnerID == guild.GuildID)
                        {
                            guildHouse = house;
                            break;
                        }
                    }
                }

                if (guildHouse != null)
                    HouseMgr.RemoveHouse(guildHouse, null, "guild_disbanded");

                DbCoreCharacter successor = members.OrderBy(x => x.GuildRank).ThenByDescending(x => x.LastPlayed).FirstOrDefault();

                if (successor != null)
                    HouseMgr.ReKeyHouseStorage(guild.GuildID, successor.ObjectId, true);

                GameServer.Database.DeleteObject(dbGuilds);
                IList<DbGuildRank> ranks = DOLDB<DbGuildRank>.SelectObjects(DB.Column("GuildID").IsEqualTo(guild.GuildID));
                GameServer.Database.DeleteObject(ranks);

                foreach (GamePlayer onlineMember in guild.GetListOfOnlineMembers())
                {
                    onlineMember.Guild = null;
                    onlineMember.GuildID = string.Empty;
                    onlineMember.GuildName = string.Empty;
                    onlineMember.GuildRank = null;
                }

                RemoveGuild(guild);
            }

            return true;
        }

        public static bool RenameGuild(string oldName, string newName)
        {
            if (string.IsNullOrEmpty(oldName) || !IsValidGuildName(newName))
                return false;

            lock (_lock)
            {
                Guild guild = GetGuildByName(oldName);

                if (guild == null)
                    return false;

                if (DoesGuildExist(newName))
                    return false;

                guild.Name = newName;
                _nameToGuilds.Remove(oldName);
                _nameToGuilds.Add(newName, guild);

                foreach (GamePlayer player in guild.GetListOfOnlineMembers())
                    player.GuildName = newName;
            }

            return true;
        }

        public static bool DoesGuildExist(string guildName)
        {
            if (string.IsNullOrEmpty(guildName))
                return false;

            lock (_lock)
            {
                return _nameToGuilds.ContainsKey(guildName);
            }
        }

        public static void ChangeGuildEmblem(GamePlayer player, int oldEmblem, int newEmblem)
        {
            Guild guild = player?.Guild;

            if (guild == null)
                return;

            lock (_lock)
            {
                foreach (Guild otherGuild in _nameToGuilds.Values)
                {
                    if (otherGuild.Emblem == newEmblem)
                    {
                        player.Out.SendMessage("This emblem is already in use by another guild, please choose another one.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                }

                guild.Emblem = newEmblem;

                if (oldEmblem != 0)
                {
                    player.RemoveMoney(EMoneySink.GuildEmblem, COST_RE_EMBLEM, null);
                    InventoryLogging.LogInventoryAction(player, $"(GUILD;{guild.Name})", eInventoryActionType.Other, COST_RE_EMBLEM);
                }

                // Update guild house emblem.
                if (guild.GuildOwnsHouse && guild.GuildHouseNumber > 0)
                {
                    House guildHouse = HouseMgr.GetHouse(guild.GuildHouseNumber);
                    guildHouse?.SetEmblem(guild.Emblem);
                }

                // Update the guild emblem of every personal house.
                // Houses of offline members will be updated when they log in.
                foreach (GamePlayer member in player.Guild.GetListOfOnlineMembers())
                    RefreshPersonalHouseEmblem(member, guild);
            }
        }

        public static void RefreshPersonalHouseEmblem(GamePlayer player)
        {
            RefreshPersonalHouseEmblem(player, player.Guild);
        }

        public static void RefreshPersonalHouseEmblem(GamePlayer player, Guild guild)
        {
            int newEmblem = guild == null ? 0 : guild.Emblem;
            RefreshPersonalHouseEmblem(player, newEmblem);
        }

        public static void RefreshPersonalHouseEmblem(GamePlayer player, int newEmblem)
        {
            House house = HouseMgr.GetHouseByPlayer(player);

            // Personal house emblems belong to the character that owns the house.
            // Another character on the same account may have a different guild.
            if (house != null && house.OwnerID != player.ObjectId)
                return;

            RefreshPersonalHouseEmblem(house, newEmblem);
        }

        private static void RefreshPersonalHouseEmblem(House personalHouse, int newEmblem)
        {
            if (personalHouse == null || personalHouse.Emblem == newEmblem)
                return;

            personalHouse.SetEmblem(newEmblem);
        }

        public static Guild GetGuildByName(string guildName)
        {
            if (string.IsNullOrEmpty(guildName))
                return null;

            lock (_lock)
            {
                if (_nameToGuilds.TryGetValue(guildName, out Guild guild))
                    return guild;
            }

            return null;
        }

        public static Guild GetGuildByGuildID(string guildId)
        {
            if (string.IsNullOrEmpty(guildId))
                return null;

            lock (_lock)
            {
                if (_idToGuild.TryGetValue(guildId, out Guild guild))
                    return guild;
            }

            return null;
        }

        public static bool LoadAllGuilds()
        {
            lock (_lock)
            {
                _nameToGuilds.Clear();
                _lastID = 0;
                LoadGuilds();
                LoadAlliances();
            }

            return true;

            static void LoadGuilds()
            {
                IList<DbGuild> dbGuilds = GameServer.Database.SelectAllObjects<DbGuild>();
                var membersByGuild = LoadGuildMemberRows(GameServer.Database, dbGuilds);

                foreach (DbGuild dbGuild in dbGuilds)
                {
                    Guild guild = new(dbGuild);

                    if (dbGuild.Ranks == null ||
                        dbGuild.Ranks.Length < 10 ||
                        dbGuild.Ranks[0] == null ||
                        dbGuild.Ranks[1] == null ||
                        dbGuild.Ranks[2] == null ||
                        dbGuild.Ranks[3] == null ||
                        dbGuild.Ranks[4] == null ||
                        dbGuild.Ranks[5] == null ||
                        dbGuild.Ranks[6] == null ||
                        dbGuild.Ranks[7] == null ||
                        dbGuild.Ranks[8] == null ||
                        dbGuild.Ranks[9] == null)
                    {
                        if (log.IsErrorEnabled)
                            log.ErrorFormat($"GuildMgr: Ranks missing for {guild.Name}, creating new ones!");

                        RepairRanks(guild);

                        // Reload the guild to fix the relations.
                        guild = new Guild(DOLDB<DbGuild>.SelectObjects(DB.Column("GuildID").IsEqualTo(dbGuild.GuildID)).FirstOrDefault());
                    }

                    // Ensure guild houses have the correct emblem.
                    House guildHouse = HouseMgr.GetHouse(guild.GuildHouseNumber);

                    if (guildHouse != null)
                    {
                        int houseEmblem = guildHouse.Emblem;
                        int guildEmblem = guild.Emblem;

                        if (houseEmblem != guildEmblem)
                        {
                            if (log.IsWarnEnabled)
                            {
                                log.Warn($"Guild house emblem for '{guild.Name}' was incorrect. Fixing it. " +
                                    $"(Previous: {houseEmblem}) (New: {guildEmblem}) (House: {guildHouse.HouseNumber})");
                            }

                            guildHouse.SetEmblem(houseEmblem);
                        }
                    }

                    membersByGuild.TryGetValue(guild.GuildID, out List<StartupGuildMember> members);
                    AddGuild(guild, members ?? (IReadOnlyList<StartupGuildMember>)Array.Empty<StartupGuildMember>());

                    static void RepairRanks(Guild guild)
                    {
                        DbGuildRank rank;
                        guild.Ranks ??= new DbGuildRank[10];

                        for (int i = 0; i < 10; i++)
                        {
                            bool foundRank = false;

                            foreach (DbGuildRank dbRank in guild.Ranks)
                            {
                                if (dbRank == null)
                                    break;

                                if (dbRank.RankLevel == i)
                                {
                                    foundRank = true;
                                    break;
                                }
                            }

                            if (foundRank == false)
                            {
                                rank = CreateRank(guild, i);
                                rank.Title = rank.Title.Replace("Rank", "Repaired Rank");
                                GameServer.Database.AddObject(rank);
                            }
                        }
                    }
                }

                if (GameServer.Instance.Configuration.ServerType is EGameServerType.GST_PvP)
                    DummyGuild = GetGuildByName("DummyGuildToMakePetsUntargetable") ?? CreateGuild(0, "DummyGuildToMakePetsUntargetable");
            }

            static void LoadAlliances()
            {
                IList<DbGuildAlliance> dbAlliances = GameServer.Database.SelectAllObjects<DbGuildAlliance>();

                foreach (DbGuildAlliance dbAlliance in dbAlliances)
                {
                    Alliance alliance = new();
                    alliance.LoadFromDatabase(dbAlliance);

                    if (dbAlliance != null && dbAlliance.DBguilds != null)
                    {
                        foreach (DbGuild dbGuild in dbAlliance.DBguilds)
                        {
                            Guild guild = GetGuildByName(dbGuild.GuildName);
                            alliance.AddGuildOnLoad(guild);
                            guild.alliance = alliance;
                        }
                    }
                }
            }
        }

        public static int SaveAllGuilds()
        {
            int count = 0;

            try
            {
                lock (_lock)
                {
                    foreach (Guild guild in _nameToGuilds.Values)
                    {
                        guild.SaveIntoDatabase();
                        count++;
                    }
                }
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error("Error saving guilds.", e);
            }

            return count;
        }

        public static List<Guild> GetGuilds()
        {
            return _nameToGuilds.Values.ToList();
        }

        internal readonly record struct StartupGuildMember(string Id, string Name, int Level, int ClassId, int Rank,
            DateTime LastPlayed, string Note, int RealmLevel);

        internal static Dictionary<string, List<StartupGuildMember>> LoadGuildMemberRows(IObjectDatabase database, IList<DbGuild> guilds)
        {
            Dictionary<string, List<StartupGuildMember>> result = new(StringComparer.OrdinalIgnoreCase);
            if (guilds.Count == 0) return result;
            List<string> guildIds = new(guilds.Count);
            foreach (DbGuild guild in guilds) guildIds.Add(guild.GuildID);
            WhereClause where = DB.Column("GuildID").IsIn(guildIds);
            ExceptionDispatchInfo failure = null;
            // Rosters need nine columns, rather than every character stat and
            // serialized payload. Keep this projection local to startup.
            database.ExecuteReader("SELECT `GuildID`, `DOLCharacters_ID`, `Name`, `Level`, `Class`, `GuildRank`, `LastPlayed`, `GuildNote`, `RealmLevel` FROM `DOLCharacters` " + where.ParameterizedText,
                where.Parameters, reader =>
            {
                try
                {
                    while (reader.Read())
                    {
                        string guildId = reader.GetString(0);
                        if (!result.TryGetValue(guildId, out List<StartupGuildMember> members))
                        {
                            members = new();
                            result.Add(guildId, members);
                        }
                        members.Add(new(reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2),
                            reader.GetInt32(3), reader.GetInt32(4), reader.GetInt32(5),
                            // LastPlayed allows NULL; the ORM left such rows at the default.
                            reader.IsDBNull(6) ? default : reader.GetDateTime(6),
                            reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetInt32(8)));
                    }
                }
                catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
            });
            // The raw reader implementation logs callback exceptions. Rethrow
            // outside it so a failed projection cannot publish partial rosters.
            failure?.Throw();
            return result;
        }

        private static void AddGuild(Guild guild, IReadOnlyList<StartupGuildMember> startupMembers = null)
        {
            _nameToGuilds.Add(guild.Name, guild);
            _idToGuild.Add(guild.GuildID, guild);
            guild.ID = ++_lastID;

            // Ordinary guild creation still loads its own roster. Startup passes
            // the bulk-loaded group, including an explicit empty roster.
            if (startupMembers == null)
            {
                var characters = DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("GuildID").IsEqualTo(guild.GuildID));
                List<StartupGuildMember> members = new(characters.Count);
                foreach (DbCoreCharacter character in characters)
                    members.Add(new(character.ObjectId, character.Name, character.Level, character.Class,
                        character.GuildRank, character.LastPlayed, character.GuildNote, character.RealmLevel));
                startupMembers = members;
            }
            Dictionary<string, GuildMemberView> guildMemberViews = new(startupMembers.Count);

            foreach (StartupGuildMember character in startupMembers)
            {
                GuildMemberView member = new(
                    character.Id,
                    character.Name,
                    character.Level.ToString(),
                    character.ClassId.ToString(),
                    character.Rank.ToString(),
                    "0",
                    character.LastPlayed.ToShortDateString(),
                    character.Note,
                    null,
                    character.RealmLevel.ToString())
                {
                    LastPlayed = character.LastPlayed
                };

                guildMemberViews.Add(character.Id, member);
            }

            _guildMemberViews.Add(guild, guildMemberViews);
        }

        private static void RemoveGuild(Guild guild)
        {
            guild.ClearOnlineMemberList();
            _nameToGuilds.Remove(guild.Name);
            _idToGuild.Remove(guild.GuildID);
            _guildMemberViews.Remove(guild);
        }

        private static DbGuildRank CreateRank(Guild guild, int rankLevel)
        {
            DbGuildRank rank = new()
            {
                GcHear = true,
                GuildID = guild.GuildID,
                RankLevel = (byte) rankLevel,
                Title = $"Rank {rankLevel}",
            };

            if (rankLevel >= 9)
                return rank;

            rank.GcSpeak = true;
            rank.View = true;

            if (rankLevel >= 8)
                return rank;

            rank.Emblem = true;

            if (rankLevel >= 7)
                return rank;

            rank.AcHear = true;

            if (rankLevel >= 6)
                return rank;

            rank.AcSpeak = true;

            if (rankLevel >= 5)
                return rank;

            rank.OcHear = true;

            if (rankLevel >= 4)
                return rank;

            rank.OcSpeak = true;

            if (rankLevel >= 3)
                return rank;

            rank.Invite = true;
            rank.Promote = true;

            if (rankLevel >= 2)
                return rank;

            rank.Release = true;
            rank.Upgrade = true;
            rank.Claim = true;

            if (rankLevel >= 1)
                return rank;

            rank.Remove = true;
            rank.Alli = true;
            rank.Dues = true;
            rank.Withdraw = true;
            rank.SelfInvite = true;
            rank.Title = "Guildmaster";
            rank.Buff = true;
            return rank;
        }

        public class GuildMemberView
        {
            public string InternalID { get; }
            public string Name { get; }
            public string Level { get; set; }
            public string ClassID { get; set; }
            public string Rank { get; set; }
            public string GroupSize { get; set; }
            public string ZoneOrOnline { get; set; }
            public string Note { get; set; }
            public string Guild { get; }
            public string RealmLevel { get; set; }
            /// <summary>Server-local time the character was last saved; default when unknown.</summary>
            public DateTime LastPlayed { get; set; }

            public string this[eSocialWindowSortColumn i] => i switch
            {
                eSocialWindowSortColumn.NAME => Name,
                eSocialWindowSortColumn.LEVEL => Level,
                eSocialWindowSortColumn.CLASS_ID => ClassID,
                eSocialWindowSortColumn.RANK => Rank,
                eSocialWindowSortColumn.GROUP => GroupSize,
                eSocialWindowSortColumn.ZONE_OR_ONLINE => ZoneOrOnline,
                eSocialWindowSortColumn.NOTE => Note,
                eSocialWindowSortColumn.GUILD => Guild,
                _ => string.Empty
            };

            public GuildMemberView(
                string internalID,
                string name,
                string level,
                string classID,
                string rank,
                string group,
                string zoneOrOnline,
                string note,
                string guild,
                string realmLevel = "0")
            {
                InternalID = internalID;
                Name = name;
                Level = level;
                ClassID = classID;
                Rank = rank;
                GroupSize = group;
                ZoneOrOnline = zoneOrOnline;
                Note = note;
                Guild = string.IsNullOrEmpty(guild) ? "(Unknown)" : guild;
                RealmLevel = realmLevel;
            }

            public string ToString(int position, int guildPop, eSocialWindowTab tab)
            {
                if (tab is eSocialWindowTab.ALLIANCE)
                    return $"A,{position},{guildPop},{Name},{Level},{ClassID},{Rank},{GroupSize},\"{ZoneOrOnline}\",\"{Guild}\"";

                return $"E,{position},{guildPop},{Name},{Level},{ClassID},{Rank},{GroupSize},\"{ZoneOrOnline}\",\"{Note}\"";
            }

            /// <summary>
            /// Zone label for the guild roster. This view is cached once and shown to every
            /// guild member, so it uses the observer-independent anonymity rule and withholds
            /// the zone from the whole guild rather than picking a viewer.
            /// </summary>
            public static string GetSharedZoneLabel(GamePlayer player)
            {
                /*
                if (player.HidesLocationFromOthers)
                    return "Unknown";
                */
                return player.CurrentZone?.Description ?? "Unknown";
            }

            public void UpdateMember(GamePlayer player)
            {
                Level = player.Level.ToString();
                ClassID = player.CharacterClass.ID.ToString();
                Rank = player.GuildRank.RankLevel.ToString();
                GroupSize = player.Group == null ? "1" : "2";
                ZoneOrOnline = GetSharedZoneLabel(player);
                Note = player.GuildNote;
                RealmLevel = player.RealmLevel.ToString();
            }

            public enum eSocialWindowSort : int
            {
                NAME_DESC = -1,
                NAME_ASC = 1,
                LEVEL_DESC = -2,
                LEVEL_ASC = 2,
                CLASS_DESC = -3,
                CLASS_ASC = 3,
                RANK_DESC = -4,
                RANK_ASC = 4,
                GROUP_DESC = -5,
                GROUP_ASC = 5,
                ZONE_OR_ONLINE_DESC = 6,
                ZONE_OR_ONLINE_ASC = -6,
                NOTE_DESC = 7,
                NOTE_ASC = -7,
                GUILD_DESC = 8,
                GUILD_ASC = -8
            }

            public enum eSocialWindowSortColumn : int
            {
                NAME = 0,
                LEVEL = 1,
                CLASS_ID = 2,
                RANK = 3,
                GROUP = 4,
                ZONE_OR_ONLINE = 5,
                NOTE = 6,
                GUILD = 7
            }

            public enum eSocialWindowTab
            {
                GUILD,
                ALLIANCE
            }
        }
    }
}
