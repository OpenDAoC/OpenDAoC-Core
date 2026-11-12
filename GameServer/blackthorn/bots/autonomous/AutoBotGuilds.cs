using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Autonomous bots found and fill guilds with silly names. Each realm gets at most one bot guild for
    /// every <see cref="BotsPerGuild"/> live autobots of that realm (so fewer than 100 bots: none). A bot
    /// founds a guild here; everything after that goes through the BTUI guild routes from
    /// <see cref="BotHabits"/>: every member reads /guild/window once a minute, and members whose rank may
    /// invite send /guild/members/invite for guildless bots of their realm, which accept on their own.
    /// </summary>
    internal static class AutoBotGuilds
    {
        /// <summary>Kept in the guild row's DiscordID (unused for guilds) to tell bot guilds apart after restarts.</summary>
        internal const string Marker = "autobot";
        internal const int BotsPerGuild = 100;
        /// <summary>Bots that never join a guild, so the world keeps some guildless characters.</summary>
        internal const int GuildlessPercent = 15;
        internal const long CheckMilliseconds = 15_000;

        internal static bool Enabled = true;

        private static readonly string[] Firsts =
        {
            "Sons of", "Order of the", "Knights of the", "Brotherhood of", "Church of the", "Cult of the",
            "Friends of the", "Ministry of", "League of", "Society of", "Fellowship of the", "Council of",
            "Disciples of the", "Keepers of the", "Guardians of the", "Defenders of the", "Children of the",
        };

        private static readonly string[] Adjectives =
        {
            "Moist", "Sleepy", "Confused", "Damp", "Soggy", "Lukewarm", "Tactical", "Overcooked", "Grumpy",
            "Unwashed", "Expired", "Wobbly", "Feral", "Haunted", "Underpaid", "Spicy", "Bewildered", "Chunky",
            "Lost", "Crunchy", "Suspicious", "Leftover", "Forgotten", "Dramatic", "Clumsy", "Sticky",
        };

        private static readonly string[] Nouns =
        {
            "Turnip", "Badger", "Goblet", "Mushroom", "Potato", "Sock", "Spoon", "Goose", "Teapot", "Pudding",
            "Biscuit", "Ferret", "Pebble", "Cabbage", "Bucket", "Muffin", "Noodle", "Walrus", "Pickle", "Kettle",
            "Haddock", "Pancake", "Sandal", "Llama", "Doorknob", "Crumpet",
        };

        private static readonly string[] Wholes =
        {
            "Aggro Is A Lifestyle", "Pull Fewer Mobs", "We Ran Out Of Pots", "Mostly Harmless", "Not A Zerg",
            "Behind You", "Rez Me Maybe", "Bring Back Buffbots", "Free Hugs For Mids", "Ask Me About Spec",
            "LFG Forever", "Lag Was My Fault", "Professional Corpses", "Accidental Heroes", "Wrong Keep Again",
            "The Snack Tank", "Loot Goblins", "Huddle Of Healers", "Fear The Bard", "Running Away Club",
        };

        private static readonly string[] Motds =
        {
            "Remember: aggro is a group activity.", "Whoever took the loot, we know.",
            "Raid night is whenever the healer wakes up.", "Please stop pulling the dragon.",
            "Dues are paid in mushrooms.", "If lost, run toward the keep. Any keep.",
        };

        private static long _nextCheck;

        /// <summary>Called from <see cref="AutoBotManager.Tick"/> on the game loop.</summary>
        internal static void Tick(long now)
        {
            if (!Enabled || now < _nextCheck)
                return;
            _nextCheck = now + CheckMilliseconds;

            foreach (IGrouping<eRealm, BotPlayer> realm in AutoBotManager.AllBots
                         .Where(bot => bot.ObjectState == GameObject.eObjectState.Active)
                         .GroupBy(bot => bot.Realm))
            {
                List<BotPlayer> bots = realm.ToList();
                List<Guild> guilds = GuildsOf(realm.Key);
                foreach (Guild guild in guilds)
                    KeepALeader(guild);

                // One new guild per realm per check, so the cap is reached over a few minutes.
                if (guilds.Count >= MaxGuilds(bots.Count))
                    continue;
                BotPlayer founder = bots.FirstOrDefault(bot => bot.IsAlive && WantsGuild(bot));
                if (founder != null)
                    Found(founder);
            }
        }

        internal static int MaxGuilds(int realmBots) => realmBots / BotsPerGuild;

        internal static bool IsBotGuild(Guild guild) => guild != null && guild.DiscordID == Marker;

        internal static List<Guild> GuildsOf(eRealm realm)
            => GuildMgr.GetGuilds().Where(guild => IsBotGuild(guild) && guild.Realm == realm).ToList();

        /// <summary>Guildless (or still in the starting guild) and not one of the bots that stay guildless.</summary>
        internal static bool WantsGuild(BotPlayer bot)
        {
            if (bot?.AutoBot == null || (bot.Guild != null && !bot.Guild.IsStartingGuild))
                return false;
            return (uint) StableHash(bot.InternalID) % 100 >= GuildlessPercent;
        }

        /// <summary>How big a realm's bot guilds should grow: its guild-wanting bots shared out between them.</summary>
        internal static int TargetSize(eRealm realm, int guildCount)
        {
            int bots = AutoBotManager.AllBots.Count(bot => bot.Realm == realm);
            return Math.Max(5, (int) Math.Ceiling(bots * (100 - GuildlessPercent) / 100.0 / Math.Max(1, guildCount)));
        }

        /// <summary>A same-realm bot for <paramref name="inviter"/> to invite, or null.</summary>
        internal static BotPlayer FindRecruit(BotPlayer inviter)
        {
            Guild guild = inviter.Guild;
            if (!IsBotGuild(guild))
                return null;
            List<BotPlayer> candidates = AutoBotManager.AllBots
                .Where(bot => bot != inviter && bot.Realm == guild.Realm && bot.IsAlive
                              && bot.ObjectState == GameObject.eObjectState.Active && WantsGuild(bot))
                .ToList();
            if (candidates.Count == 0)
                return null;
            // Party mates first, then anyone.
            BotPlayer mate = candidates.FirstOrDefault(bot => bot.Party != null && bot.Party == inviter.Party);
            return mate ?? candidates[Util.Random(candidates.Count - 1)];
        }

        /// <summary>The invite went through the BTUI route; the invited bot says yes on the game loop.</summary>
        internal static void Accept(string targetName, Guild guild)
        {
            GameLoopService.Instance.Post(static state =>
            {
                var (name, guild) = state;
                if (ClientService.Instance.GetPlayerByExactName(name) is not BotPlayer bot || !WantsGuild(bot))
                    return;
                LeaveStartingGuild(bot);
                guild.AddPlayer(bot);
            }, (targetName, guild));
        }

        internal static string FunnyName(Func<int, int> pick)
        {
            for (int attempt = 0; attempt < 20; attempt++)
            {
                string name = pick(4) switch
                {
                    0 => Wholes[pick(Wholes.Length)],
                    1 => $"The {Adjectives[pick(Adjectives.Length)]} {Nouns[pick(Nouns.Length)]}s",
                    _ => $"{Firsts[pick(Firsts.Length)]} {Adjectives[pick(Adjectives.Length)]} {Nouns[pick(Nouns.Length)]}",
                };
                if (name.Length <= GuildMgr.GUILD_NAME_MAX_LENGTH && GuildMgr.IsValidGuildName(name) && !GuildMgr.DoesGuildExist(name))
                    return name;
            }
            return null;
        }

        private static void Found(BotPlayer founder)
        {
            string name = FunnyName(n => Util.Random(n - 1));
            if (name == null)
                return;
            Guild guild = GuildMgr.CreateGuild(founder.Realm, name, founder);
            if (guild == null)
                return;
            guild.DiscordID = Marker;
            guild.Emblem = Util.Random(1, 0x3FFF);
            guild.Motd = Motds[Util.Random(Motds.Length - 1)];
            guild.SaveIntoDatabase();
            LeaveStartingGuild(founder);
            guild.AddPlayer(founder, guild.GetRankByID(0));
            log.Info($"Autobot {founder.Name} founded guild \"{name}\" ({founder.Realm}).");
        }

        /// <summary>If no online member can invite, the highest ranked online bot becomes guild master.</summary>
        private static void KeepALeader(Guild guild)
        {
            List<GamePlayer> online = guild.GetListOfOnlineMembers();
            if (online.Count == 0 || online.Any(member => member.GuildRank?.RankLevel == 0))
                return;
            if (online.OrderBy(member => member.GuildRank?.RankLevel ?? 99).FirstOrDefault(member => member is BotPlayer) is not BotPlayer heir)
                return;
            heir.GuildRank = guild.GetRankByID(0);
            heir.SaveIntoDatabase();
        }

        private static void LeaveStartingGuild(BotPlayer bot)
        {
            if (bot.Guild != null && bot.Guild.IsStartingGuild)
                bot.Guild.RemovePlayer(bot.Name, bot);
        }

        private static int StableHash(string text)
        {
            unchecked
            {
                int hash = 17;
                foreach (char c in text ?? string.Empty)
                    hash = hash * 31 + c;
                return hash & int.MaxValue;
            }
        }

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
    }
}
