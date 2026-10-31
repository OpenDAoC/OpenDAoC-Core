using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using DOL.Database;

namespace DOL.GS.Bots
{
    /// <summary>
    /// A report on how the autonomous bots are doing and what keeps going wrong: kills a minute, where
    /// the time goes, deaths and what killed them, incidents with examples, what was learned about camps
    /// and monsters, and where self-tuning has taken the settings. Written as Markdown (to read, or to
    /// paste into an AI model to find what to improve) and JSON beside it, under logs/autobot-reports.
    /// /autobot report writes one; one is also written every few hours.
    /// </summary>
    public static class BotReport
    {
        private const long AutomaticMilliseconds = 6 * 60 * 60_000;
        private const int ExamplesPerKind = 3;
        private static long _nextAutomatic = AutomaticMilliseconds;

        public static string Directory => Path.Combine(AppContext.BaseDirectory, "logs", "autobot-reports");

        internal static void Tick(long now)
        {
            if (now < _nextAutomatic)
                return;
            _nextAutomatic = now + AutomaticMilliseconds;
            (string markdown, string json) = Build(now, hours: 6);
            BotWrites.Enqueue(() => Write(markdown, json));
        }

        /// <summary>Builds and writes a report covering the last <paramref name="hours"/>; returns the Markdown file's path.</summary>
        public static string WriteNow(double hours)
        {
            (string markdown, string json) = Build(GameLoop.GameLoopTime, hours);
            return Write(markdown, json);
        }

        private static string Write(string markdown, string json)
        {
            System.IO.Directory.CreateDirectory(Directory);
            string name = $"autobot-report-{DateTime.UtcNow:yyyyMMdd-HHmm}";
            string path = Path.Combine(Directory, name + ".md");
            File.WriteAllText(path, markdown);
            File.WriteAllText(Path.Combine(Directory, name + ".json"), json);
            return path;
        }

        internal static (string Markdown, string Json) Build(long now, double hours)
        {
            DateTime since = DateTime.UtcNow.AddHours(-hours);
            List<BotParty> parties = AutoBotManager.Parties.ToList();
            List<DBAutoBotIncident> incidents = BotLearning.Incidents.Where(incident => incident.At >= since).ToList();
            StringBuilder md = new();
            Dictionary<string, object> json = new();

            int questRequests = 0, questFailures = 0, questParties = 0;
            List<object> questDetails = new();
            foreach (BotParty party in parties)
            {
                if (party.Planner.Activity == BotActivity.Questing) questParties++;
                foreach (BotPlayer member in party.Members)
                {
                    BotQuestClient client = member.QuestClient;
                    questRequests += client.Requests;
                    questFailures += client.Failures;
                    questDetails.Add(new { name = member.Name, party = party.Id, quest = party.QuestInfo,
                        requests = client.Requests, failures = client.Failures,
                        lastMilliseconds = client.LastMilliseconds, status = client.Status });
                }
            }
            json["questApi"] = new { requests = questRequests, failures = questFailures, questingParties = questParties, players = questDetails };
            List<object> economyDetails = new();
            foreach (BotParty party in parties)
                foreach (BotPlayer member in party.Members)
                    economyDetails.Add(new { name = member.Name, party = party.Id, role = member.Economy.Role.ToString(),
                        profession = member.CraftingPrimarySkill.ToString(), skill = member.GetCraftingSkillValue(member.CraftingPrimarySkill),
                        money = member.GetCurrentMoney(), status = member.Economy.Status, requests = member.Economy.Requests,
                        visitsStarted = member.Economy.VisitsStarted, nextVisitSeconds = Math.Max(0, member.Economy.NextVisitAt - GameLoop.GameLoopTime) / 1000,
                        visitsCompleted = member.Economy.VisitsCompleted, visitsInterrupted = member.Economy.VisitsInterrupted,
                        missingStations = member.Economy.MissingStations, missingSuppliers = member.Economy.MissingSuppliers,
                        facilityTimeouts = member.Economy.FacilityTimeouts, lastVisitResult = member.Economy.LastVisitResult,
                        lastFailedAction = member.Economy.LastFailedAction,
                        failures = member.Economy.Failures, crafted = member.Economy.Crafted, purchases = member.Economy.Purchases,
                        listed = member.Economy.Listed, orders = member.Economy.OrdersFulfilled, enhancements = member.Economy.Enhancements,
                        enhancementsReceived = member.Economy.EnhancementsReceived });
            json["economy"] = economyDetails;

            md.AppendLine($"# Autonomous bot report, {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC");
            md.AppendLine();

            md.AppendLine($"Quest API: {questRequests} requests, {questFailures} failures; {questParties} parties currently questing. " +
                "Per-player request counts, last latency and quest status are in the JSON report and /autobot info.");
            md.AppendLine();
            md.AppendLine($"Covers the last {hours:0.#} hours (incidents) and the {KillRate.WindowMilliseconds / 60_000} minutes before now (kill rates). " +
                "Bots are server-run DAoC characters in solos, duos, groups of 3-8 and lone wanderers that hunt, level, rest and travel on their own.");
            md.AppendLine();

            // Summary and kill rates
            md.AppendLine("## Kills a minute");
            md.AppendLine();
            md.AppendLine("| Kind | Parties | Bots | Median | Top 10% | Best |");
            md.AppendLine("|---|---|---|---|---|---|");
            Dictionary<string, object> rates = new();
            foreach (IGrouping<BotPartyKind, BotParty> kind in parties.GroupBy(party => party.Kind).OrderBy(group => group.Key))
            {
                List<double> perMinute = kind.Where(party => party.Kills.TrackedMilliseconds(now) >= 10 * 60_000)
                    .Select(party => party.Kills.PerMinute(now)).OrderBy(rate => rate).ToList();
                int bots = kind.Sum(party => party.Members.Count);
                string median = perMinute.Count == 0 ? "-" : $"{perMinute[perMinute.Count / 2]:0.00}";
                string top = perMinute.Count == 0 ? "-" : $"{perMinute[(int) (perMinute.Count * 0.9)]:0.00}";
                string best = perMinute.Count == 0 ? "-" : $"{perMinute[^1]:0.00}";
                md.AppendLine($"| {kind.Key} | {kind.Count()} | {bots} | {median} | {top} | {best} |");
                rates[kind.Key.ToString()] = new { parties = kind.Count(), bots, median, top10 = top, best };
            }
            json["killsPerMinute"] = rates;
            md.AppendLine();

            List<BotParty> groups = parties.Where(party => party.Kind == BotPartyKind.Group).ToList();
            if (groups.Count > 0)
            {
                md.AppendLine("### Groups by level band");
                md.AppendLine();
                md.AppendLine("| Levels | Groups | Kills a minute (average) | Deaths in the window |");
                md.AppendLine("|---|---|---|---|");
                foreach (IGrouping<int, BotParty> band in groups.GroupBy(party => party.Level / 5).OrderBy(group => group.Key))
                {
                    int deaths = incidents.Count(incident => incident.Kind == nameof(IncidentKind.Death) && band.Any(party => party.Id == incident.PartyId));
                    md.AppendLine($"| {band.Key * 5}-{band.Key * 5 + 4} | {band.Count()} | {band.Average(party => party.Kills.PerMinute(now)):0.00} | {deaths} |");
                }
                md.AppendLine();
            }

            // Where the time goes
            md.AppendLine("## Where the time goes");
            md.AppendLine();
            Dictionary<string, object> times = new();
            foreach (IGrouping<BotPartyKind, BotParty> kind in parties.GroupBy(party => party.Kind).OrderBy(group => group.Key))
            {
                Dictionary<string, long> all = new();
                foreach (BotParty party in kind)
                {
                    foreach ((string what, long ms) in party.Time.Snapshot())
                        all[what] = all.GetValueOrDefault(what) + ms;
                }
                md.AppendLine($"- **{kind.Key}**: {TimeLog.Describe(all, 14)}");
                long total = Math.Max(1, all.Values.Sum());
                times[kind.Key.ToString()] = all.ToDictionary(entry => entry.Key, entry => Math.Round(entry.Value * 100.0 / total, 1));
            }
            json["timeShare"] = times;
            md.AppendLine();

            // Deaths
            List<DBAutoBotIncident> deathsList = incidents.Where(incident => incident.Kind == nameof(IncidentKind.Death)).ToList();
            md.AppendLine($"## Deaths ({deathsList.Count} in the window)");
            md.AppendLine();
            if (deathsList.Count > 0)
            {
                md.AppendLine("By class: " + string.Join(", ", deathsList.GroupBy(d => d.ClassName).OrderByDescending(g => g.Count()).Take(12).Select(g => $"{g.Key} {g.Count()}")));
                md.AppendLine();
                md.AppendLine("Doing what: " + string.Join(", ", deathsList.GroupBy(d => d.Activity).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}")));
                md.AppendLine();
                md.AppendLine("By the con of the killer: " + string.Join(", ", deathsList.Where(d => d.MobName != string.Empty).GroupBy(d => d.MobCon).OrderBy(g => g.Key).Select(g => $"{ConName(g.Key)} {g.Count()}")));
                md.AppendLine();
                md.AppendLine("| Killer | Deaths | Killer level - party level | Named |");
                md.AppendLine("|---|---|---|---|");
                foreach (IGrouping<string, DBAutoBotIncident> killer in deathsList.Where(d => d.MobName != string.Empty).GroupBy(d => d.MobName).OrderByDescending(g => g.Count()).Take(15))
                    md.AppendLine($"| {killer.Key} | {killer.Count()} | {killer.Average(d => d.MobLevel - d.PartyLevel):+0.0;-0.0;0} | {(killer.Any(d => d.MobNamed) ? "yes" : "no")} |");
                md.AppendLine();
            }
            json["deaths"] = new
            {
                total = deathsList.Count,
                byClass = deathsList.GroupBy(d => d.ClassName).ToDictionary(g => g.Key, g => g.Count()),
                byActivity = deathsList.GroupBy(d => d.Activity).ToDictionary(g => g.Key, g => g.Count()),
                byKiller = deathsList.Where(d => d.MobName != string.Empty).GroupBy(d => d.MobName).OrderByDescending(g => g.Count()).Take(30).ToDictionary(g => g.Key, g => g.Count())
            };

            // Incidents with examples
            md.AppendLine("## Incidents");
            md.AppendLine();
            md.AppendLine(string.Join(", ", Enum.GetNames<IncidentKind>().Select(kind => $"{kind} {incidents.Count(incident => incident.Kind == kind)}")));
            md.AppendLine();
            foreach (IGrouping<string, DBAutoBotIncident> kind in incidents.GroupBy(incident => incident.Kind).OrderByDescending(group => group.Count()))
            {
                md.AppendLine($"### {kind.Key} ({kind.Count()})");
                md.AppendLine();
                foreach (DBAutoBotIncident example in kind.OrderByDescending(incident => incident.At).Take(ExamplesPerKind))
                {
                    string mob = example.MobName == string.Empty ? string.Empty : $" vs {example.MobName} (level {example.MobLevel}, {ConName(example.MobCon)}{(example.MobNamed ? ", named" : string.Empty)})";
                    md.AppendLine($"- {example.At:HH:mm:ss} {example.PartyKind} lvl {example.PartyLevel} ({example.PartySize}): {example.BotName} the {example.ClassName} ({example.Role}, lvl {example.BotLevel}) while {example.Activity} in {example.Zone}{mob}. {example.Detail}");
                }
                md.AppendLine();
            }
            json["incidents"] = incidents.GroupBy(incident => incident.Kind).ToDictionary(g => g.Key, g => g.Count());

            // Learned
            md.AppendLine("## Learned");
            md.AppendLine();
            List<DBAutoBotCamp> camps = BotLearning.JudgedCamps();
            if (camps.Count > 0)
            {
                md.AppendLine($"Camps hunted long enough to judge: {camps.Count}.");
                md.AppendLine();
                md.AppendLine("| Camp | Levels | Kills a minute | Deaths an hour | Wipes | Ran dry / visits | Travel a visit |");
                md.AppendLine("|---|---|---|---|---|---|---|");
                IEnumerable<DBAutoBotCamp> shown = camps.OrderByDescending(CampRate).Take(5).Concat(camps.OrderBy(CampRate).Take(5)).Distinct();
                foreach (DBAutoBotCamp camp in shown)
                {
                    double minutes = camp.HuntMilliseconds / 60_000.0;
                    md.AppendLine($"| region {camp.Region} cell {camp.CellX},{camp.CellY} | {camp.LevelBand * 5}-{camp.LevelBand * 5 + 4} | {CampRate(camp):0.00} | {camp.Deaths / (minutes / 60):0.0} | {camp.Wipes} | {camp.Empties}/{camp.Visits} | {(camp.Visits == 0 ? "-" : $"{camp.TravelMilliseconds / camp.Visits / 1000} s")} |");
                }
                md.AppendLine();
            }
            List<DBAutoBotMob> killers = BotLearning.KnownKillers();
            md.AppendLine($"Monsters learned to be too dangerous (avoided by parties of that level and size): {killers.Count}.");
            if (killers.Count > 0)
                md.AppendLine(string.Join(", ", killers.OrderByDescending(mob => mob.Deaths).Take(20).Select(mob => $"{mob.Name} ({mob.SizeKind} {mob.LevelBand * 5}-{mob.LevelBand * 5 + 4}: {mob.Deaths} deaths, {mob.Kills} kills)")));
            md.AppendLine();
            json["learned"] = new { judgedCamps = camps.Count, knownKillers = killers.Select(mob => new { mob.Name, mob.SizeKind, levels = mob.LevelBand * 5, mob.Deaths, mob.Kills }) };

            // Self-tuning
            md.AppendLine($"## Self-tuning (generation {BotEvolution.Generation}, every {BotEvolution.GenerationMilliseconds / 60_000} minutes; a death costs {BotEvolution.DeathCostInKills} kills)");
            md.AppendLine();
            foreach (IGrouping<BotPartyKind, BotParty> kind in parties.GroupBy(party => party.Kind).OrderBy(group => group.Key))
                md.AppendLine($"- **{kind.Key}** settings now average: {BotEvolution.Average(kind)}");
            md.AppendLine();
            foreach (string line in BotEvolution.Log.TakeLast(8))
                md.AppendLine($"- {line}");
            md.AppendLine();
            json["tuning"] = new
            {
                generation = BotEvolution.Generation,
                log = BotEvolution.Log.TakeLast(20),
                averages = parties.GroupBy(party => party.Kind).ToDictionary(g => g.Key.ToString(), g => BotPolicy.Knobs.ToDictionary(knob => knob.Name, knob => Math.Round(g.Average(party => party.Policy[knob]), 1)))
            };

            // Best and worst groups
            if (groups.Count > 0)
            {
                md.AppendLine("## Best and worst groups");
                md.AppendLine();
                List<BotParty> ranked = groups.Where(party => party.Kills.TrackedMilliseconds(now) >= 10 * 60_000).OrderByDescending(party => party.Kills.PerMinute(now)).ToList();
                foreach (BotParty party in ranked.Take(5).Concat(ranked.TakeLast(5)).Distinct())
                {
                    string classes = string.Join(", ", party.Members.Select(member => member.CharacterClass?.Name));
                    md.AppendLine($"- {party.Kills.PerMinute(now):0.00}/min, {party.Describe()}. Classes: {classes}. Time: {TimeLog.Describe(party.Time.Snapshot())}. Settings: {party.Policy}");
                }
                md.AppendLine();
            }

            md.AppendLine("## Questions for whoever reads this");
            md.AppendLine();
            md.AppendLine("What are the three biggest causes of lost kills a minute or deaths above, what in the bots' behaviour most likely causes each, and what change to the bot code would fix it?");

            json["generatedUtc"] = DateTime.UtcNow;
            json["windowHours"] = hours;
            return (md.ToString(), JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true }));
        }

        private static double CampRate(DBAutoBotCamp camp) => camp.Kills / Math.Max(1.0, camp.HuntMilliseconds / 60_000.0);

        private static string ConName(int con) => con switch
        {
            <= -3 => "grey",
            -2 => "green",
            -1 => "blue",
            0 => "yellow",
            1 => "orange",
            2 => "red",
            _ => "purple"
        };
    }
}
