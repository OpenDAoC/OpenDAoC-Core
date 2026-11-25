using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.Bots;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&autobot",
        ePrivLevel.GM,
        "Autonomous bots that play on their own: solo, duo or in groups of 3-8.",
        "/autobot spawn solo [realm] [level] [class] - a bot that levels alone; your spot is its home town",
        "/autobot spawn duo [realm] [level]",
        "/autobot spawn group [realm] [size 3-8] [level|random] - random: one level from 5 to 45 for the whole group",
        "/autobot spawn wanderer [realm] [level] [count] - lone bots that roam, hunt, and join groups of their level they come across",
        "/autobot spawn crafter [profession] [realm] [count] - dedicated station crafters, each starting with 100 platinum",
        "/autobot list - parties in the world and what they are doing",
        "/autobot leaderboard km [count] - parties killing the most monsters a minute (last 30 min)",
        "/autobot leaderboard time [count] - where groups' time goes, all groups and the top ones by kills a minute",
        "/autobot leaderboard economy [count] - overview of the economy boards",
        "/autobot leaderboard buyers|listers|enhancers|enhanced|crafters|orders|wealth [count] - top individual bots",
        "/autobot stats - monsters killed, horse rides, deaths and PvP kills, all autobots together (saved ones too)",
        "/autobot digs - monster bodies autobots have dug (bestiary) since the server started, and the last few",
        "/autobot report [hours] - write a report on how the bots are doing and what goes wrong (Markdown + JSON, logs/autobot-reports)",
        "/autobot info <name> - one party in detail",
        "/autobot diag [name|party id] [page] - movement diagnostics; defaults to your selected autobot",
        "/autobot goto <name> - go to a bot",
        "/autobot summon <name> - bring a party to you",
        "/autobot portall <realm> - teleport every autobot of that realm in your region to you",
        "/autobot comehere <realm> - every live autobot of that realm in your region walks to you along the navmesh",
        "/autobot come -your targeted autobot walks to you along the navmesh, then waits beside you for a minute",
        "/autobot attack - every bot within 3000 that can attack your target kills it first",
        "/autobot do <name> <hunt|quest|town|trial|idle> - make a party do something now",
        "/autobot objective set <realm> <dragon|npc|keep> - selected target; your position is the safe rally point, level 40+ bots gather then attack at 90%",
        "/autobot objective status|force|clear <realm> - inspect or clear that realm's objective",
        "/autobot objective force <realm> - stop waiting for the rally and attack now",
        "/autobot objective port [realm] - teleport every live autobot heading to an objective (all realms if none given) to its rally point",
        "/autobot objective set <realm> siege - select an enemy keep: a keep raid that also builds and runs a ram, gathers supply piles, destroys enemy siege, then salvages, repairs and delivers, and moves on to the next keep",
        "/autobot objective piles <realm> - drop a supply pile now at that realm's siege keep",
        "/autobot objective news <siege|keep|npc|warfront|assault|all> [count] - the last things autobots did on that kind of objective",
        "/autobot quests <name|all> <on|off> - toggle one party or persist the global quest switch",
        "/autobot economy <name> <on|off|crafter|adventurer> - economy activity and roles",
        "/autobot stopall|startall - freeze every autobot in place (no thinking, moving or fighting), or let them all carry on",
        "/autobot pause|resume <name> - stop or restart a party's plans (they still fight back)",
        "/autobot trials <name> <on|off> - may a group start Time Trials by itself",
        "/autobot despawn <name|all> - take out of the world, keep saved (not respawned at startup)",
        "/autobot restore <name|all> - bring back one party, or queue all saved parties; restored parties return at startup",
        "/autobot delete <name> - remove a party for good",
        "/autobot deletegroup - remove your targeted bot's whole party for good",
        "/autobot delete startedabove <level> - remove for good every party spawned above that level",
        "/autobot save - save every party now")]
    public class AutoBotCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        /// <summary>Parties tracked for less than this are left off the board: a lucky minute isn't a rate.</summary>
        private const int LeaderboardMinimumMilliseconds = 5 * 60_000;

        private const int AttackOrderRadius = 3000;

        private void TimeBoard(GamePlayer player, string countArg)
        {
            int count = int.TryParse(countArg, out int n) ? Math.Clamp(n, 1, 20) : 5;
            long now = GameLoop.GameLoopTime;
            List<BotParty> groups = AutoBotManager.Parties.Where(party => party.Kind == BotPartyKind.Group).ToList();
            if (groups.Count == 0)
            {
                Message(player, "No groups in the world.");
                return;
            }

            Dictionary<string, long> all = new();
            foreach (BotParty party in groups)
            {
                foreach ((string what, long ms) in party.Time.Snapshot())
                    all[what] = all.GetValueOrDefault(what) + ms;
            }
            Message(player, $"All {groups.Count} groups: {TimeLog.Describe(all, 12)}");

            foreach (BotParty party in groups.OrderByDescending(party => party.Kills.PerMinute(now)).Take(count))
                Message(player, $"{party.Kills.PerMinute(now):0.00}/min {party.Leader?.Name} lvl {party.Level}: {TimeLog.Describe(party.Time.Snapshot())}");
        }

        private void Leaderboard(GamePlayer player, string board, string countArg)
        {
            if ("economy".Equals(board, StringComparison.OrdinalIgnoreCase))
            {
                int overviewCount = int.TryParse(countArg, out int overviewLimit) ? Math.Clamp(overviewLimit, 1, 10) : 3;
                IReadOnlyList<BotParty> parties = AutoBotManager.Parties;
                Message(player, BotEconomyLeaderboard.ActivitySummary(parties));
                Message(player, BotEconomyLeaderboard.FacilitySummary(parties));
                foreach (BotEconomyBoard metric in Enum.GetValues<BotEconomyBoard>()) EconomyBoard(player, parties, metric, overviewCount);
                return;
            }
            if (BotEconomyLeaderboard.TryParse(board, out BotEconomyBoard economyBoard))
            {
                int economyCount = int.TryParse(countArg, out int economyLimit) ? Math.Clamp(economyLimit, 1, BotEconomyLeaderboard.MaximumRows) : 10;
                EconomyBoard(player, AutoBotManager.Parties, economyBoard, economyCount);
                return;
            }
            if ("time".Equals(board, StringComparison.OrdinalIgnoreCase))
            {
                TimeBoard(player, countArg);
                return;
            }
            if (!"km".Equals(board, StringComparison.OrdinalIgnoreCase))
            {
                Message(player, BotEconomyLeaderboard.Usage);
                return;
            }

            int count = int.TryParse(countArg, out int n) ? Math.Clamp(n, 1, 50) : 10;
            long now = GameLoop.GameLoopTime;
            var ranked = AutoBotManager.Parties
                .Where(party => party.Kills.TrackedMilliseconds(now) >= LeaderboardMinimumMilliseconds)
                .Select(party => (Party: party, PerMinute: party.Kills.PerMinute(now), Recent: party.Kills.Recent(now)))
                .OrderByDescending(entry => entry.PerMinute)
                .Take(count)
                .ToList();
            if (ranked.Count == 0)
            {
                Message(player, "No party has been hunting for 5 minutes yet.");
                return;
            }

            Message(player, $"Kills per minute, last 30 minutes (or since the server started):");
            int rank = 0;
            foreach ((BotParty party, double perMinute, int recent) in ranked)
            {
                rank++;
                string realm = GlobalConstants.RealmToName((eRealm) party.Row.Realm);
                string members = string.Join(", ", party.Members.Take(3).Select(bot => bot.Name)) + (party.Members.Count > 3 ? $" +{party.Members.Count - 3}" : string.Empty);
                Message(player, $"{rank}. {perMinute:0.00}/min - {realm} {party.Kind.ToString().ToLowerInvariant()} lvl {party.Level} ({recent} kills, {party.Kills.TrackedMilliseconds(now) / 60_000} min): {members}");
            }
        }

        private void Stats(GamePlayer player)
        {
            // Live bots' rows hold counts not yet written; the database has the despawned ones.
            Dictionary<string, DBAutoBot> rows = new();
            try
            {
                foreach (DBAutoBot saved in GameServer.Database.SelectAllObjects<DBAutoBot>())
                    rows[saved.AutoBotId] = saved;
            }
            catch (Exception e)
            {
                Message(player, $"Reading saved autobots failed ({e.Message}); live bots only.");
            }
            foreach (BotPlayer bot in AutoBotManager.AllBots)
                if (bot.AutoBot is DBAutoBot live)
                    rows[live.AutoBotId] = live;

            long mobs = 0, horses = 0, deaths = 0, pvp = 0;
            foreach (DBAutoBot row in rows.Values)
            {
                mobs += row.MobKills;
                horses += row.HorseRides;
                deaths += row.Deaths;
                pvp += row.PvpKills;
            }
            Message(player, $"Autobot stats ({rows.Count} bots, {AutoBotManager.BotCount} in the world):");
            Message(player, $"Monsters killed: {mobs:N0}");
            Message(player, $"Horses taken: {horses:N0}");
            Message(player, $"Bot deaths: {deaths:N0}");
            Message(player, $"PvP kills: {pvp:N0}");
        }

        private void EconomyBoard(GamePlayer player, IReadOnlyList<BotParty> parties, BotEconomyBoard board, int count)
        {
            List<BotEconomyStanding> ranked = BotEconomyLeaderboard.Snapshot(parties, board, count);
            string scope = board == BotEconomyBoard.Wealth ? "current balances" : "since each bot's spawn/restore";
            Message(player, $"Top {BotEconomyLeaderboard.Label(board)} - live bots, {scope}:");
            if (ranked.Count == 0) { Message(player, "No qualifying activity recorded yet."); return; }
            for (int i = 0; i < ranked.Count; i++) Message(player, BotEconomyLeaderboard.Row(ranked[i], board, i + 1));
        }

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;
            if (player == null || player is FakePlayer)
                return;

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            string name = Arg(args, 2);
            switch (args[1].ToLowerInvariant())
            {
                case "objective":
                    Objective(player, args);
                    break;

                case "spawn":
                    Spawn(player, args.Skip(2).ToArray());
                    break;

                case "report":
                    double hours = double.TryParse(name, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double h) ? Math.Clamp(h, 0.1, 168) : 6;
                    try
                    {
                        Message(player, $"Report written: {BotReport.WriteNow(hours)}");
                    }
                    catch (Exception e)
                    {
                        Message(player, $"The report failed: {e.Message}");
                    }
                    break;

                case "leaderboard":
                    Leaderboard(player, name, Arg(args, 3));
                    break;

                case "stats":
                    Stats(player);
                    break;

                case "digs":
                    (int dug, int discovered, int abandoned) = BotParty.DigTotals;
                    Message(player, $"Monster bodies dug by autobots since start: {dug:N0} ({discovered:N0} new species), {abandoned:N0} left undug.");
                    foreach (string line in BotParty.RecentDigLog())
                        Message(player, line);
                    break;

                case "list":
                    IReadOnlyList<BotParty> parties = AutoBotManager.Parties;
                    if (parties.Count == 0)
                        Message(player, "No autonomous bots in the world. /autobot spawn solo|duo|group|wanderer");
                    foreach (BotParty party in parties)
                        Message(player, $"{party.Describe()} - {string.Join(", ", party.Members.Select(bot => bot.Name))}");
                    Message(player, $"{AutoBotManager.BotCount}/{AutoBotManager.MaxBots} autonomous bots.");
                    break;

                case "info":
                    if (TryFind(player, name, out BotParty info))
                        Info(player, info);
                    break;

                case "diag":
                    Diagnostics(player, name, Arg(args, 3));
                    break;

                case "goto":
                    BotPlayer target = AutoBotManager.FindBot(name ?? string.Empty) ?? (TryFind(player, name, out BotParty gotoParty) ? gotoParty.Leader : null);
                    if (target != null)
                        player.MoveTo(target.CurrentRegionID, target.X, target.Y, target.Z, target.Heading);
                    break;

                case "attack":
                    if (player.TargetObject is not GameLiving victim || !victim.IsAlive)
                    {
                        Message(player, "Select a living target first.");
                        break;
                    }
                    int ordered = 0;
                    foreach (BotPlayer bot in AutoBotManager.AllBots)
                    {
                        if (!bot.IsAlive || bot.CurrentRegion != victim.CurrentRegion || !bot.IsWithinRadius(player, AttackOrderRadius)
                            || !GameServer.ServerRules.IsAllowedToAttack(bot, victim, true))
                            continue;
                        bot.Brain.OrderedTarget = victim;
                        ordered++;
                    }
                    Message(player, $"{ordered} bots within {AttackOrderRadius} are going after {victim.Name}.");
                    break;

                case "summon":
                    if (TryFind(player, name, out BotParty summoned))
                    {
                        foreach (BotPlayer bot in summoned.Members)
                            bot.MoveTo(player.CurrentRegionID, player.X, player.Y, player.Z, player.Heading);
                        summoned.SetActivity(BotActivity.Idle, "summoned by a GM");
                    }
                    break;

                case "portall":
                    if (name == null || !TryParseRealm(name, out eRealm portRealm))
                    {
                        Message(player, "/autobot portall <alb|mid|hib>");
                        break;
                    }
                    int ported = 0;
                    HashSet<BotParty> portedParties = new();
                    foreach (BotPlayer bot in AutoBotManager.AllBots.ToList())
                    {
                        if (bot.Realm != portRealm || bot.CurrentRegion != player.CurrentRegion)
                            continue;
                        bot.MoveTo(player.CurrentRegionID, player.X, player.Y, player.Z, player.Heading);
                        if (bot.Party != null)
                            portedParties.Add(bot.Party);
                        ported++;
                    }
                    foreach (BotParty party in portedParties)
                        party.SetActivity(BotActivity.Idle, "ported by a GM");
                    Message(player, $"Ported {ported} {portRealm} autobots ({portedParties.Count} parties) in this region to you.");
                    break;

                case "comehere":
                    if (name == null || !TryParseRealm(name, out eRealm comeRealm))
                    {
                        Message(player, "/autobot comehere <alb|mid|hib>");
                        break;
                    }
                    int coming = 0;
                    foreach (BotPlayer bot in AutoBotManager.AllBots.ToList())
                    {
                        if (bot.Realm != comeRealm || !bot.IsAlive || bot.CurrentRegion != player.CurrentRegion)
                            continue;
                        bot.Brain.OrderedTarget = null;
                        bot.Brain.ComeTo = player;
                        coming++;
                    }
                    Message(player, $"{coming} {comeRealm} autobots in this region are walking to you.");
                    break;

                case "come":
                    if (player.TargetObject is not BotPlayer { Party: not null } comer)
                    {
                        Message(player, "Target an autonomous bot first.");
                        break;
                    }
                    if (comer.CurrentRegion != player.CurrentRegion)
                    {
                        Message(player, $"{comer.Name} is in another region; use /autobot summon instead.");
                        break;
                    }
                    if (!comer.IsAlive)
                    {
                        Message(player, $"{comer.Name} is dead.");
                        break;
                    }
                    comer.Brain.OrderedTarget = null;
                    comer.Brain.ComeTo = player;
                    Message(player, $"{comer.Name} is coming to you ({(int) comer.GetDistanceTo(player)} away).");
                    break;

                case "do":
                    if (TryFind(player, name, out BotParty doParty))
                        Do(player, doParty, Arg(args, 3));
                    break;

                case "stopall":
                case "startall":
                    AutoBotManager.AllFrozen = args[1].Equals("stopall", StringComparison.OrdinalIgnoreCase);
                    Message(player, AutoBotManager.AllFrozen
                        ? "Every autobot is now stopped: they stay in the world and stand still. /autobot startall lets them carry on."
                        : "Every autobot is thinking again.");
                    break;

                case "pause":
                case "resume":
                    if (TryFind(player, name, out BotParty paused))
                    {
                        paused.Paused = args[1].Equals("pause", StringComparison.OrdinalIgnoreCase);
                        Message(player, paused.Describe());
                    }
                    break;

                case "trials":
                    if (TryFind(player, name, out BotParty trials))
                    {
                        trials.TrialsEnabled = !"off".Equals(Arg(args, 3), StringComparison.OrdinalIgnoreCase);
                        Message(player, $"Time Trials {(trials.TrialsEnabled ? "on" : "off")} for {trials.Describe()}");
                    }
                    break;

                case "economy":
                    if (TryFind(player, name, out BotParty economy))
                    {
                        string mode = Arg(args, 3)?.ToLowerInvariant();
                        if (economy.IsDedicatedCrafter && mode is ("adventurer" or "crafter"))
                        { Message(player, "Dedicated crafters use /autobot economy <name> on|off."); break; }
                        if (mode is not ("on" or "off" or "crafter" or "adventurer"))
                        { Message(player, "/autobot economy <name> <on|off|crafter|adventurer>"); break; }
                        economy.EconomyEnabled = mode != "off";
                        foreach (BotPlayer member in economy.Members)
                        {
                            if (mode == "crafter") member.Economy.Role = BotEconomyRole.Crafter;
                            if (mode == "adventurer") member.Economy.Role = BotEconomyRole.Adventurer;
                        }
                        Message(player, $"Economy {(economy.EconomyEnabled ? "on" : "off")}; use /autobot do {economy.Id} town for a workshop visit now.");
                    }
                    break;

                case "quests":
                    if ("all".Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        string mode = Arg(args, 3);
                        if (!"on".Equals(mode, StringComparison.OrdinalIgnoreCase) && !"off".Equals(mode, StringComparison.OrdinalIgnoreCase))
                        { Message(player, "/autobot quests all <on|off>"); break; }
                        bool enabled = "on".Equals(mode, StringComparison.OrdinalIgnoreCase);
                        if (ServerProperties.Properties.TrySetPropertyValue("autobot_quests_enabled", enabled))
                            Message(player, $"Global bot questing {(enabled ? "on (individual party settings still apply)" : "off")}; saved across restarts.");
                        else
                            Message(player, "Failed to save the global bot quest setting.");
                        break;
                    }
                    if (TryFind(player, name, out BotParty questParty))
                    {
                        questParty.QuestsEnabled = !"off".Equals(Arg(args, 3), StringComparison.OrdinalIgnoreCase);
                        Message(player, $"Quests {(questParty.QuestsEnabled ? "on" : "off")} for {questParty.Describe()}");
                    }
                    break;

                case "despawn":
                    if ("all".Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        int count = AutoBotManager.DespawnAll();
                        Message(player, $"Despawned {count} parties and cancelled pending restores. /autobot restore <name|all> brings them back.");
                    }
                    else if (TryFind(player, name, out BotParty despawned))
                    {
                        AutoBotManager.Despawn(despawned, deactivate: true);
                        Message(player, $"Despawned {despawned.Describe()}.");
                    }
                    break;

                case "restore":
                    if ("all".Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        int count = AutoBotManager.QueueRestoreAll();
                        Message(player, $"Queued {count} saved parties for restore (up to four per second, within the bot limit). Online and already queued parties skipped. Restored parties return at startup; failures are logged.");
                        break;
                    }
                    AutoBotManager.TryRestore(name ?? string.Empty, out string restored);
                    Message(player, restored);
                    break;

                case "delete":
                    if ("startedabove".Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!int.TryParse(Arg(args, 3), out int above))
                        {
                            Message(player, "/autobot delete startedabove <level>");
                            break;
                        }
                        int removed = AutoBotManager.DeleteStartedAbove(above);
                        Message(player, $"Deleting {removed} parties spawned above level {above} (parties from before start levels were recorded are kept unless filled in).");
                        break;
                    }
                    if (TryFind(player, name, out BotParty deleted))
                    {
                        AutoBotManager.Delete(deleted);
                        Message(player, $"Deleted {string.Join(", ", deleted.Members.Select(bot => bot.Name))}.");
                    }
                    break;

                case "deletegroup":
                    if (player.TargetObject is not BotPlayer { Party: BotParty targetParty })
                    {
                        Message(player, "Target an autonomous bot first.");
                        break;
                    }
                    AutoBotManager.Delete(targetParty);
                    Message(player, $"Deleted {string.Join(", ", targetParty.Members.Select(bot => bot.Name))}.");
                    break;

                case "save":
                    foreach (BotParty party in AutoBotManager.Parties)
                        AutoBotManager.Save(party);
                    Message(player, "Saved.");
                    break;

                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private static void Objective(GamePlayer player, string[] args)
        {
            string action = Arg(args, 2)?.ToLowerInvariant();
            string realmArg = Arg(args, 3);
            if (action == "news")
            {
                ObjectiveNews(player, realmArg, Arg(args, 4));
                return;
            }
            if (action == "piles")
            {
                if (realmArg == null || !TryParseRealm(realmArg, out eRealm pileRealm))
                    Message(player, "/autobot objective piles <alb|mid|hib> - drop a supply pile now at that realm's siege keep");
                else
                    Message(player, AutoBotObjectives.SpawnPile(pileRealm));
                return;
            }
            if (action == "port")
            {
                if (realmArg != null && !TryParseRealm(realmArg, out _))
                {
                    Message(player, "/autobot objective port [alb|mid|hib]");
                    return;
                }
                eRealm? only = realmArg != null && TryParseRealm(realmArg, out eRealm r) ? r : null;
                Message(player, AutoBotObjectives.PortToRally(only));
                return;
            }
            if (realmArg == null || !TryParseRealm(realmArg, out eRealm realm))
            {
                Message(player, "/autobot objective set <alb|mid|hib> <dragon|npc|keep|siege>, or /autobot objective status|force|clear <alb|mid|hib>");
                return;
            }
            if (action == "clear")
            {
                AutoBotObjectives.Clear(realm);
                Message(player, $"{realm} objective clear queued; bots will resume normal activities.");
            }
            else if (action == "force")
            {
                AutoBotObjectives.Force(realm);
                Message(player, $"{realm} objective forced; bots attack now without waiting for the rally.");
            }
            else if (action == "status")
                Message(player, AutoBotObjectives.Status(realm));
            else if (action == "set" && Arg(args, 4)?.ToLowerInvariant() is "dragon" or "npc" or "keep" or "siege")
            {
                string kind = Arg(args, 4).ToLowerInvariant();
                AutoBotObjectives.TrySet(player, realm, kind == "keep", out string message, siege: kind == "siege");
                Message(player, message);
            }
            else
                Message(player, "/autobot objective set <realm> <dragon|npc|keep|siege>, or /autobot objective status|force|clear <realm>");
        }

        private static void ObjectiveNews(GamePlayer player, string typeArg, string countArg)
        {
            if (!AutoBotObjectiveNews.TryParseType(typeArg, out string type))
            {
                Message(player, $"/autobot objective news <{string.Join("|", AutoBotObjectiveNews.Types)}|all> [count] - what autobots did on that kind of objective, newest last");
                return;
            }
            int count = int.TryParse(countArg, out int n) ? Math.Clamp(n, 1, 100) : 20;
            List<AutoBotObjectiveNews.Entry> news = AutoBotObjectiveNews.Latest(type, count);
            if (news.Count == 0)
            {
                Message(player, $"No {type} objective news since the server started.");
                return;
            }
            DateTime now = DateTime.UtcNow;
            Message(player, $"Last {news.Count} {type} objective events, newest last:");
            foreach (AutoBotObjectiveNews.Entry entry in news)
                Message(player, AutoBotObjectiveNews.Format(entry, now));
        }

        private static void Spawn(GamePlayer player, string[] args)
        {
            string kind = args.FirstOrDefault()?.ToLowerInvariant();
            if (kind == "crafter") { SpawnCrafters(player, args); return; }
            if (kind is not ("solo" or "duo" or "group" or "wanderer"))
            {
                Message(player, "Spawn what? /autobot spawn solo|duo|group|wanderer [realm] [size] [level] [class], or crafter [profession] [realm] [count]");
                return;
            }

            eRealm realm = player.Realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia ? player.Realm : eRealm.Albion;
            eCharacterClass? characterClass = null;
            List<int> numbers = new();
            bool randomLevel = false;
            foreach (string arg in args.Skip(1))
            {
                if (int.TryParse(arg, out int number))
                    numbers.Add(number);
                else if (arg.Equals("random", StringComparison.OrdinalIgnoreCase))
                    randomLevel = true;
                else if (TryParseRealm(arg, out eRealm parsedRealm))
                    realm = parsedRealm;
                else if (Enum.TryParse(arg, true, out eCharacterClass parsedClass))
                    characterClass = parsedClass;
                else
                {
                    Message(player, $"Don't know what '{arg}' is: expected a realm, a class or a number.");
                    return;
                }
            }

            int size = kind switch { "solo" or "wanderer" => 1, "duo" => 2, _ => numbers.Count > 0 ? numbers[0] : 5 };
            int levelIndex = kind == "group" ? 1 : 0;
            // "random": one level from 5 to 45, the same for every member.
            int level = randomLevel ? Util.Random(5, 45) : numbers.Count > levelIndex ? numbers[levelIndex] : 1;

            if (kind == "wanderer")
            {
                // The count follows the level ("random" stands in for the level).
                int countIndex = randomLevel ? 0 : 1;
                int count = numbers.Count > countIndex ? numbers[countIndex] : 1;
                AutoBotManager.TrySpawnWanderers(player, count, realm, (byte) Math.Clamp(level, 0, 255), characterClass, out _, out string spawnedWanderers);
                Message(player, spawnedWanderers);
                return;
            }

            if (size > AutoBotManager.MaxPartySize)
            {
                Message(player, $"Groups hold at most {AutoBotManager.MaxPartySize} (server property group_max_member); spawning {AutoBotManager.MaxPartySize}.");
                size = AutoBotManager.MaxPartySize;
            }

            if (kind == "group" && size < 3)
            {
                Message(player, "A group has 3-8 bots; use solo or duo for fewer.");
                return;
            }

            if (characterClass.HasValue && kind != "solo")
                Message(player, $"The first bot will be a {characterClass}; the rest are picked to fit.");

            bool spawned = AutoBotManager.TrySpawn(player, size, realm, (byte) Math.Clamp(level, 0, 255), characterClass, out _, out string message);
            Message(player, message);
        }

        private static void SpawnCrafters(GamePlayer player, string[] args)
        {
            eRealm realm = player?.Realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia ? player.Realm : eRealm.Albion;
            eCraftingSkill? profession = null;
            int count = 1;
            foreach (string arg in args.Skip(1))
            {
                if (int.TryParse(arg, out int parsedCount)) count = parsedCount;
                else if (TryParseRealm(arg, out eRealm parsedRealm)) realm = parsedRealm;
                else if (TryParseCraftProfession(arg, out eCraftingSkill parsedSkill)) profession = parsedSkill;
                else { Message(player, $"Unknown crafter argument '{arg}'. Use a profession, realm or count."); return; }
            }
            if (count < 1 || count > 50) { Message(player, "Create 1-50 dedicated crafters at a time."); return; }
            int spawned = 0;
            for (; spawned < count; spawned++)
            {
                eCraftingSkill skill = profession ?? BotEconomyPolicy.ProfessionFor(Guid.NewGuid().ToString("N"));
                bool ok = AutoBotManager.TrySpawnCrafter(player, realm, skill, out _, out string message);
                Message(player, message);
                if (!ok) break;
            }
            if (count > 1) Message(player, $"Created {spawned}/{count} dedicated crafters.");
        }

        internal static bool TryParseCraftProfession(string text, out eCraftingSkill skill)
        {
            if (Enum.TryParse(text, true, out skill) && BotEconomyPolicy.IsProfession(skill)) return true;
            skill = text?.ToLowerInvariant() switch
            {
                "weapon" or "weapons" => eCraftingSkill.WeaponCrafting,
                "armor" or "armour" => eCraftingSkill.ArmorCrafting,
                "tailor" => eCraftingSkill.Tailoring,
                "fletch" => eCraftingSkill.Fletching,
                "spellcraft" => eCraftingSkill.SpellCrafting,
                _ => eCraftingSkill.NoCrafting
            };
            return BotEconomyPolicy.IsProfession(skill);
        }

        private static void Do(GamePlayer player, BotParty party, string what)
        {
            switch (what?.ToLowerInvariant())
            {
                case "hunt":
                    party.SetActivity(BotActivity.ChoosingSpot, "told to hunt");
                    break;
                case "quest":
                    party.QuestsEnabled = true;
                    party.SetActivity(BotActivity.Idle, "told to look for quests");
                    break;
                case "town":
                    party.SetActivity(BotActivity.TravellingToTown, "told to go to town");
                    break;
                case "trial":
                    party.Row.LastTrialAt = DateTime.MinValue;
                    party.SetActivity(BotActivity.StartingTrial, "told to run a Time Trial");
                    break;
                case "idle":
                    party.SetActivity(BotActivity.Idle, "told to stop");
                    break;
                default:
                    Message(player, "/autobot do <name> <hunt|quest|town|trial|idle>");
                    return;
            }
            Message(player, party.Describe());
        }

        private static void Diagnostics(GamePlayer player, string name, string pageArg)
        {
            BotPlayer selected = string.IsNullOrEmpty(name)
                ? player.TargetObject as BotPlayer
                : AutoBotManager.FindBot(name);
            BotParty party = string.IsNullOrEmpty(name)
                ? selected?.Party
                : AutoBotManager.Find(name);
            if (party == null)
            {
                Message(player, string.IsNullOrEmpty(name)
                    ? "Select an autonomous bot, or use /autobot diag <bot name|party id>."
                    : $"No autonomous bot or party '{name}'.");
                return;
            }

            long now = GameLoop.GameLoopTime;
            List<string> lines = new() { party.Describe() };
            party.AppendDiagnostics(lines, now);
            foreach (BotPlayer bot in party.Members)
            {
                if (selected != null && bot != selected)
                    continue;
                lines.Add(" ");
                bot.Brain.AppendDiagnostics(lines, now);
            }
            List<List<string>> pages = DiagnosticPages(lines);
            int page = int.TryParse(pageArg, out int requested) ? Math.Clamp(requested, 1, pages.Count) : 1;
            player.Out.SendCustomTextWindow($"Autobot diag {page}/{pages.Count}", pages[page - 1]);
            string lookup = selected?.Name ?? party.Id;
            Message(player, $"Diagnostics page {page}/{pages.Count}. /autobot diag {lookup} <page> to view another page. Use a party id to inspect every member.");
        }

        // DetailWindow packets are limited to 2048 bytes. Leave room for the caption,
        // line framing and non-ASCII names rather than silently dropping later diagnostics.
        internal static List<List<string>> DiagnosticPages(List<string> lines)
        {
            List<List<string>> pages = new();
            List<string> page = new();
            pages.Add(page);
            int bytes = 0;
            foreach (string line in lines)
            {
                for (int offset = 0; offset < line.Length; offset += 150)
                {
                    string part = line.Substring(offset, Math.Min(150, line.Length - offset));
                    int size = System.Text.Encoding.UTF8.GetByteCount(part) + 2;
                    if (bytes + size > 1700)
                    {
                        page = new();
                        pages.Add(page);
                        bytes = 0;
                    }
                    page.Add(part);
                    bytes += size;
                }
            }
            return pages;
        }

        private static void Info(GamePlayer player, BotParty party)
        {
            Message(player, party.Describe());
            Message(player, $"Pull: {party.PullInfo}");
            Message(player, $"Route: {party.RouteInfo}");
            Message(player, $"Quest: {party.QuestInfo}");
            Message(player, $"Town: region {party.Town.Region} ({party.Town.Position.X:0},{party.Town.Position.Y:0}); last town visit at level {party.Row.LevelAtLastTown}; trials {(party.TrialsEnabled ? "on" : "off")}, last {party.Row.LastTrialAt:u}");
            foreach (BotPlayer bot in party.Members)
            {
                Message(player, $"{bot.Name} quest API: {bot.QuestClient.Requests} requests, {bot.QuestClient.Failures} failures, last {bot.QuestClient.LastMilliseconds:0.0} ms; {bot.QuestClient.Status}");
                Message(player, $"{bot.Name} economy: {bot.Economy.Role}, {bot.CraftingPrimarySkill} {bot.GetCraftingSkillValue(bot.CraftingPrimarySkill)}; {bot.Economy.Status}; "
                    + $"{bot.Economy.VisitsStarted} visits, next due in {Math.Max(0, bot.Economy.NextVisitAt - GameLoop.GameLoopTime) / 1000}s; {bot.Economy.Requests} requests/{bot.Economy.Failures} failures; {bot.Economy.Crafted} crafted, {bot.Economy.Purchases} purchases, {bot.Economy.Listed} listed, {bot.Economy.OrdersFulfilled} orders, {bot.Economy.Enhancements} enhancements performed/{bot.Economy.EnhancementsReceived} received");
                if (bot.Economy.VisitsStarted > 0)
                {
                    if (bot.Economy.TrainingSkill != eCraftingSkill.NoCrafting)
                        Message(player, $"{bot.Name} training {bot.Economy.TrainingSkill}: {bot.GetCraftingSkillValue(bot.Economy.TrainingSkill)}/{bot.Economy.TrainingTarget}; primary profession {bot.Economy.Profession}");
                    Message(player, $"{bot.Name} last workshop: {bot.Economy.LastVisitResult}; missing stations {bot.Economy.MissingStations}, suppliers {bot.Economy.MissingSuppliers}, timeouts {bot.Economy.FacilityTimeouts}; last failed action: {bot.Economy.LastFailedAction}");
                }
                long next = bot.GetExperienceNeededForLevel(bot.Level + 1);
                long current = bot.GetExperienceNeededForLevel(bot.Level);
                int percent = next > current ? (int) ((bot.Experience - current) * 100 / (next - current)) : 100;
                Message(player, $"{bot.Name}: {bot.CharacterClass.Name} {bot.Role} lvl {bot.Level} ({percent}%), {(bot.IsAlive ? $"{bot.HealthPercent}% hp, {bot.ManaPercent}% power" : "dead")}, "
                    + $"{Money.GetString(bot.GetCurrentMoney())}, {bot.AutoBot?.Kills} kills, {bot.AutoBot?.Deaths} deaths, region {bot.CurrentRegionID} ({bot.X},{bot.Y}); "
                    + $"said: \"{bot.Brain.LastSaid}\"; path: {bot.Brain.LastPathInfo}");
 if (!string.IsNullOrEmpty(bot.Brain.LastError))
                    Message(player, $"{bot.Name} last error: {bot.Brain.LastError}");
                Message(player, $"{bot.Name} skills: {bot.Brain.SpellSummary}; {bot.Brain.TacticsSummary}; last tactic: {bot.Brain.LastTactic}");
            }
        }

        private static bool TryFind(GamePlayer player, string name, out BotParty party)
        {
            party = AutoBotManager.Find(name);
            if (party == null)
                Message(player, string.IsNullOrEmpty(name) ? "Which bot? Give a member's name or a party id." : $"No autonomous bot or party '{name}'.");
            return party != null;
        }

        private static bool TryParseRealm(string text, out eRealm realm)
        {
            realm = text.ToLowerInvariant() switch
            {
                "alb" or "albion" => eRealm.Albion,
                "mid" or "midgard" => eRealm.Midgard,
                "hib" or "hibernia" => eRealm.Hibernia,
                _ => eRealm.None
            };
            return realm != eRealm.None;
        }

        private static string Arg(string[] args, int index) => args.Length > index ? args[index] : null;

        private static void Message(GamePlayer player, string text)
        {
            player.Out.SendMessage(text, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
