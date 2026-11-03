using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&standingadmin",
        new[] { "&stadmin" },
        ePrivLevel.GM,
        "Inspect and drive the realm standing system for testing.",
        "/standingadmin status <account> - show the full standing of an account",
        "/standingadmin grant <account> <realm> <points> - add points to today's earnings",
        "/standingadmin remove <account> <realm> <points> - take points off the standing score",
        "/standingadmin uprank <account> <realm> - grant exactly enough points to owe the next rank decision",
        "/standingadmin downrank <account> <realm> - drop one rank and remove the choice made there",
        "/standingadmin setoverflow <account> <realm> <points> - set the overflow bucket and its realm",
        "/standingadmin rollover <account> - close the account's outstanding earning days now",
        "/standingadmin rollover all - close every earning day that has elapsed",
        "/standingadmin swear <account> <realm> - swear an oath on the account's behalf",
        "/standingadmin forsake <account> - break the account's oath",
        "/standingadmin mode <account> <neutral|flexible> - set the account's standing, ignoring where it is standing and what it owes",
        "/standingadmin modecooldown <account> - clear the settling period on standing changes and oaths",
        "/standingadmin reset <account> - wipe all realm standing for an account",
        "/standingadmin conflicts - list open device conflicts",
        "/standingadmin endobjective <realm> [expire|complete] [rvr|pve] - end the realm's running objective now; complete pays everyone with a stake as if it were won, expire (the default) pays nobody",
        "/standingadmin downlevelgrace <minutes|reset> - set how long a dungeon objective waits before downleveling players, until reset or restart; the default is 15")]
    public class StandingAdminCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client == null)
                return;

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLowerInvariant())
            {
                case "status":
                    Status(client, args);
                    break;
                case "grant":
                    RealmPoints(client, args, RealmStandingService.AdminGrantPoints);
                    break;
                case "remove":
                    RealmPoints(client, args, RealmStandingService.AdminRemovePoints);
                    break;
                case "uprank":
                    RealmAction(client, args, RealmStandingService.AdminUpRank);
                    break;
                case "downrank":
                    RealmAction(client, args, RealmStandingService.AdminDownRank);
                    break;
                case "setoverflow":
                    RealmPoints(client, args, RealmStandingService.AdminSetOverflow);
                    break;
                case "rollover":
                    Rollover(client, args);
                    break;
                case "swear":
                    Swear(client, args);
                    break;
                case "forsake":
                    Forsake(client, args);
                    break;
                case "mode":
                    Mode(client, args);
                    break;
                case "modecooldown":
                    ModeCooldown(client, args);
                    break;
                case "reset":
                    Reset(client, args);
                    break;
                case "conflicts":
                    Conflicts(client);
                    break;
                case "endobjective":
                    EndObjective(client, args);
                    break;
                case "downlevelgrace":
                    DownlevelGrace(client, args);
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        /// <summary>Runs a staff action that needs only an account and a realm.</summary>
        private void RealmAction(GameClient client, string[] args, Func<string, eRealm, RealmStandingResult> action)
        {
            if (args.Length < 4 || !TryParseRealm(args[3], out eRealm realm))
            {
                DisplaySyntax(client);
                return;
            }

            SendResult(client, action(args[2], realm));
        }

        private void RealmPoints(GameClient client, string[] args, Func<string, eRealm, int, RealmStandingResult> action)
        {
            if (args.Length < 5 || !TryParseRealm(args[3], out eRealm realm) || !int.TryParse(args[4], out int value))
            {
                DisplaySyntax(client);
                return;
            }

            SendResult(client, action(args[2], realm, value));
        }

        private void Rollover(GameClient client, string[] args)
        {
            if (args.Length < 3)
            {
                DisplaySyntax(client);
                return;
            }

            if (args[2].Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                int applied = RealmStandingRolloverManager.EnsureCurrent();
                int currentDay = RealmStandingService.GetCurrentDayKey();

                Send(client, applied > 0
                    ? $"Rolled over {applied} earning day row(s) that had closed before day {currentDay}."
                    : $"Nothing to roll over. Day {currentDay} is still open, and only closed days are applied here. Use /standingadmin rollover <account> to close the current day for one account.");
                return;
            }

            SendResult(client, RealmStandingRolloverManager.ForceRollover(args[2]));
        }

        private void Swear(GameClient client, string[] args)
        {
            if (args.Length < 4 || !TryParseRealm(args[3], out eRealm realm))
            {
                DisplaySyntax(client);
                return;
            }

            SendResult(client, RealmStandingService.TrySwear(args[2], realm));
        }

        private void Forsake(GameClient client, string[] args)
        {
            if (args.Length < 3)
            {
                DisplaySyntax(client);
                return;
            }

            SendResult(client, RealmStandingService.TryForsake(args[2]));
        }

        /// <summary>
        /// Forces a standing regardless of the rules a player would have to meet. The settling
        /// period is still written, so /standingadmin modecooldown is what a tester reaches for
        /// between back to back changes.
        /// </summary>
        private void Mode(GameClient client, string[] args)
        {
            if (args.Length < 4 || !TryParseMode(args[3], out EStandingMode mode))
            {
                DisplaySyntax(client);
                return;
            }

            SendResult(client, RealmStandingService.TrySetMode(args[2], mode, bypassChecks: true));
        }

        private void ModeCooldown(GameClient client, string[] args)
        {
            if (args.Length < 3)
            {
                DisplaySyntax(client);
                return;
            }

            SendResult(client, RealmStandingService.AdminClearModeCooldown(args[2]));
        }

        private static bool TryParseMode(string text, out EStandingMode mode)
        {
            mode = EStandingMode.Neutral;

            if (string.IsNullOrWhiteSpace(text))
                return false;

            switch (text.Trim().ToLowerInvariant())
            {
                case "neutral":
                    mode = EStandingMode.Neutral;
                    return true;
                case "flexible":
                case "flex":
                    mode = EStandingMode.Flexible;
                    return true;
                default:
                    return false;
            }
        }

        private void Reset(GameClient client, string[] args)
        {
            if (args.Length < 3)
            {
                DisplaySyntax(client);
                return;
            }

            SendResult(client, RealmStandingService.AdminReset(args[2]));
        }

        private void Status(GameClient client, string[] args)
        {
            if (args.Length < 3)
            {
                DisplaySyntax(client);
                return;
            }

            RealmStandingStatusDto status = RealmStandingStatusBuilder.Build(args[2], player: null, includePointTotals: true);

            Send(client, $"{status.accountName}: {status.modeName} standing, sworn to {status.swornRealmName ?? "nothing"}, streak {status.earnDayStreak}/{status.qualifyDays}, today {status.todayPoints}/{status.dailyCap}, banked {status.pendingPoints}, overflow {status.overflowPoints} (realm {status.overflowRealm}).");

            Send(client, $"Realm timer {status.rvrTimerMinutes} minute(s). Chooses own bonuses: {status.canChooseBonuses}.");

            if (status.canSwearAgainAt.HasValue)
                Send(client, $"May swear again on {status.canSwearAgainAt.Value:u}.");

            if (status.canChangeModeAt.HasValue)
                Send(client, $"Standing settles on {status.canChangeModeAt.Value:u}.");

            for (int index = 0; index < status.realms.Count; index++)
            {
                RealmStandingRealmDto realm = status.realms[index];
                Send(client, $"  {realm.realmName}: rank {realm.rank} ({realm.rankName}), {realm.standingPoints} points, ceiling rank {realm.maxReachableRank}{(realm.pendingDecision ? ", DECISION OWED" : string.Empty)}.");

                for (int rankIndex = 0; rankIndex < realm.ranks.Count; rankIndex++)
                {
                    RealmStandingRankDto rank = realm.ranks[rankIndex];

                    if (!rank.earned)
                        continue;

                    Send(client, $"    rank {rank.rank}: {rank.chosenBonus ?? "no choice made"}");
                }
            }
        }

        private void Conflicts(GameClient client)
        {
            IList<DBRealmStandingDeviceConflict> conflicts = RealmStandingDeviceService.GetOpenConflicts();

            if (conflicts == null || conflicts.Count == 0)
            {
                Send(client, "No open device conflicts.");
                return;
            }

            foreach (DBRealmStandingDeviceConflict conflict in conflicts)
                Send(client, $"{conflict.HwidHash}: detected {conflict.FirstDetectedAt:u}, expires {conflict.WarningExpiresAt:u}. {conflict.ConflictSummary}");
        }

        /// <summary>
        /// Ends a realm's objective without waiting out its time or winning it, so a tester can
        /// check the payout and the vote promotion on demand.
        /// </summary>
        private void EndObjective(GameClient client, string[] args)
        {
            if (args.Length < 3 || !TryParseRealm(args[2], out eRealm realm))
            {
                DisplaySyntax(client);
                return;
            }

            bool complete = false;

            if (args.Length > 3)
            {
                switch (args[3].ToLowerInvariant())
                {
                    case "complete":
                    case "win":
                        complete = true;
                        break;
                    case "expire":
                        break;
                    default:
                        DisplaySyntax(client);
                        return;
                }
            }

            ERealmObjectiveCategory category = ERealmObjectiveCategory.RvR;

            if (args.Length > 4 && (!Enum.TryParse(args[4], ignoreCase: true, out category) || category is ERealmObjectiveCategory.None || !Enum.IsDefined(category)))
            {
                DisplaySyntax(client);
                return;
            }

            SendResult(client, RealmObjectiveService.AdminEnd(realm: realm, category: category, complete: complete));
        }

        /// <summary>Shortens the dungeon downlevel grace period so a tester need not wait it out.</summary>
        private void DownlevelGrace(GameClient client, string[] args)
        {
            if (args.Length < 3)
            {
                Send(client, $"The dungeon downlevel grace period is {ObjectiveDownlevel.GracePeriod.TotalMinutes:0.#} minute(s).");
                return;
            }

            if (args[2].Equals("reset", StringComparison.OrdinalIgnoreCase))
                ObjectiveDownlevel.SetGracePeriod(ObjectiveDownlevel.DefaultGracePeriod);
            else if (int.TryParse(args[2], out int minutes) && minutes >= 0)
                ObjectiveDownlevel.SetGracePeriod(TimeSpan.FromMinutes(minutes));
            else
            {
                DisplaySyntax(client);
                return;
            }

            Send(client, $"The dungeon downlevel grace period is now {ObjectiveDownlevel.GracePeriod.TotalMinutes:0.#} minute(s), counted from when each objective started. It returns to {ObjectiveDownlevel.DefaultGracePeriod.TotalMinutes:0} on restart.");
        }

        private static bool TryParseRealm(string text, out eRealm realm)
        {
            realm = eRealm.None;

            if (string.IsNullOrWhiteSpace(text))
                return false;

            switch (text.Trim().ToLowerInvariant())
            {
                case "1":
                case "alb":
                case "albion":
                    realm = eRealm.Albion;
                    return true;
                case "2":
                case "mid":
                case "midgard":
                    realm = eRealm.Midgard;
                    return true;
                case "3":
                case "hib":
                case "hibernia":
                    realm = eRealm.Hibernia;
                    return true;
                default:
                    return false;
            }
        }

        private static void SendResult(GameClient client, RealmStandingResult result)
        {
            client.Out.SendMessage(
                result.Message,
                result.Success ? eChatType.CT_Important : eChatType.CT_System,
                eChatLoc.CL_SystemWindow);
        }

        private static void Send(GameClient client, string message)
        {
            client.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
