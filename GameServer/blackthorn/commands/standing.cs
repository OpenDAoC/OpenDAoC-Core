using System;
using System.Collections.Generic;
using BlackthornLauncher;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&standing",
        ePrivLevel.Player,
        "View and manage your realm standing.",
        "/standing - open the Realm Standing window",
        "/standing status - show your standing in every realm",
        "/standing bonuses [rank] - list the bonuses a rank offers",
        "/standing advance <bonus> - rise one rank and take that rank's bonus",
        "/standing choose <rank> <bonus> - set or change the bonus for a rank you already hold",
        "/standing swear - swear loyalty to your current realm, unlocking the higher ranks",
        "/standing forsake - prepare to break your oath",
        "/standing forsake confirm - break your oath")]
    public class StandingCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const string ForsakeConfirmationProperty = "RealmStandingForsakePending";

        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (!Properties.REALM_STANDING_ENABLED)
            {
                Send(client, "Realm standing is currently disabled.");
                return;
            }

            if (IsSpammingCommand(client.Player, "standing"))
                return;

            if (args.Length == 1)
            {
                OpenWindow(client);
                return;
            }

            string accountName = client.Account?.Name;

            if (string.IsNullOrEmpty(accountName))
                return;

            switch (args[1].ToLowerInvariant())
            {
                case "status":
                    SendStatus(client, accountName);
                    break;
                case "bonuses":
                    SendBonuses(client, args);
                    break;
                case "advance":
                    Advance(client, accountName, args);
                    break;
                case "choose":
                case "rechoose":
                    Choose(client, accountName, args);
                    break;
                case "swear":
                    Swear(client, accountName);
                    break;
                case "forsake":
                    Forsake(client, accountName, args);
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private static void OpenWindow(GameClient client)
        {
            string token = BlackthornWebSocket.GetPlayerToken(client.Player);

            if (string.IsNullOrEmpty(token))
            {
                Send(client, "Please reconnect using the Blackthorn Launcher to open Realm Standing, or use /standing status.");
                return;
            }

            BlackthornWebSocket.PushOpenWindow(token, new WebSocketMessageDto_OpenWindow
            {
                WindowName = "Standing"
            });
        }

        private static void SendStatus(GameClient client, string accountName)
        {
            RealmStandingStatusDto status = RealmStandingStatusBuilder.Build(accountName, client.Player);

            Send(client, status.swornRealm == 0
                ? $"You have sworn no oath. You may reach rank {status.unswornMaxRank} in each realm."
                : $"You are sworn to {status.swornRealmName}.");

            Send(client, $"Earning streak {status.earnDayStreak}/{status.qualifyDays}. Today {status.todayPoints} point(s), cap {status.dailyCap}. Banked {status.pendingPoints}, overflow {status.overflowPoints}{DescribeOverflowRealm(status)}.");

            for (int index = 0; index < status.realms.Count; index++)
            {
                RealmStandingRealmDto realm = status.realms[index];

                if (realm.rank == 0 && realm.standingPoints == 0 && !realm.pendingDecision)
                    continue;

                string next = realm.nextRank == 0
                    ? "at its ceiling"
                    : $"{realm.pointsToNextRank} to rank {realm.nextRank}";

                Send(client, $"{realm.realmName}: {realm.rankName} ({realm.standingPoints} points, {next}).");
            }

            SendPendingPrompt(client, status);
            SendActiveBonuses(client);
        }

        private static string DescribeOverflowRealm(RealmStandingStatusDto status)
        {
            if (status.overflowPoints == 0 || status.overflowRealm == 0)
                return string.Empty;

            return $" tied to {GlobalConstants.RealmToName((eRealm)status.overflowRealm)}";
        }


        /// <summary>
        /// Lists what the player's standing is actually worth in the realm they are standing in,
        /// after per rank scaling, which is the only way to see a tuned value without a debugger.
        /// </summary>
        private static void SendActiveBonuses(GameClient client)
        {
            System.Text.StringBuilder builder = new();

            for (int bonusId = 1; bonusId < (int)EStandingBonus.Count; bonusId++)
            {
                EStandingBonus bonus = (EStandingBonus)bonusId;

                if (!Enum.IsDefined(typeof(EStandingBonus), bonusId))
                    continue;

                if (!RealmStandingBonusMgr.IsEligibleFor(player: client.Player, bonus: bonus, value: out double value))
                    continue;

                if (builder.Length > 0)
                    builder.Append(", ");

                builder.Append(RealmStandingCatalog.GetBonusName(bonus));

                int tier = RealmStandingBonusMgr.GetBonusTier(client.Player, bonus);

                if (tier > 0)
                    builder.Append(" tier ").Append(tier);
                else if (value != RealmStandingBonusMgr.NoBonus)
                    builder.Append(' ').Append(((value - 1.0) * 100.0).ToString("+0.#;-0.#;0")).Append('%');
            }

            Send(client, builder.Length == 0
                ? "You have no active realm standing bonuses in this realm."
                : $"Active here: {builder}");
        }
        private static void SendPendingPrompt(GameClient client, RealmStandingStatusDto status)
        {
            for (int index = 0; index < status.realms.Count; index++)
            {
                RealmStandingRealmDto realm = status.realms[index];

                if (!realm.pendingDecision)
                    continue;

                Send(client, $"You owe a {realm.realmName} standing decision. Use /standing advance <bonus> to rise, or /standing choose <rank> <bonus> to change an earlier pick.");
            }
        }

        private static void SendBonuses(GameClient client, string[] args)
        {
            if (args.Length > 2 && int.TryParse(args[2], out int rank))
            {
                SendRankBonuses(client, rank, detailed: true);
                return;
            }

            for (int currentRank = 1; currentRank <= RealmStandingCatalog.MaxRank; currentRank++)
                SendRankBonuses(client, currentRank, detailed: false);
        }

        /// <summary>
        /// Lists what a rank offers. Asking for one rank is asking for detail, so each option gets
        /// its own line and its full description; listing every rank stays on compact labels.
        /// </summary>
        private static void SendRankBonuses(GameClient client, int rank, bool detailed)
        {
            if (rank < 1 || rank > RealmStandingCatalog.MaxRank)
            {
                Send(client, $"Pick a rank between 1 and {RealmStandingCatalog.MaxRank}.");
                return;
            }

            IReadOnlyList<StandingBonusGrant> automatic = RealmStandingCatalog.GetAutomatic(rank);
            string header = $"Rank {rank} ({RealmStandingCatalog.GetRankName(rank)}, {RealmStandingCatalog.GetThreshold(rank)} points)";

            if (!detailed)
            {
                string automaticText = automatic.Count == 0 ? "none" : DescribeGrants(automatic, numbered: false);
                Send(client, $"{header} grants {automaticText}.");

                IReadOnlyList<StandingBonusGrant> compactChoices = RealmStandingCatalog.GetChoices(rank);

                if (compactChoices.Count > 0)
                    Send(client, $"  Choose one: {DescribeGrants(compactChoices, numbered: true)}");

                return;
            }

            Send(client, header);

            for (int index = 0; index < automatic.Count; index++)
                Send(client, $"  Automatic: {RealmStandingCatalog.DescribeGrant(automatic[index])}");

            if (automatic.Count == 0)
                Send(client, "  Automatic: none.");

            IReadOnlyList<StandingBonusGrant> choices = RealmStandingCatalog.GetChoices(rank);

            for (int index = 0; index < choices.Count; index++)
                Send(client, $"  {index + 1}) {RealmStandingCatalog.DescribeGrant(choices[index])}");
        }

        private static string DescribeGrants(IReadOnlyList<StandingBonusGrant> grants, bool numbered)
        {
            System.Text.StringBuilder builder = new();

            for (int index = 0; index < grants.Count; index++)
            {
                if (index > 0)
                    builder.Append(", ");

                if (numbered)
                    builder.Append(index + 1).Append(") ");

                builder.Append(RealmStandingCatalog.GetShortLabel(grants[index]));
            }

            return builder.ToString();
        }

        private static void Advance(GameClient client, string accountName, string[] args)
        {
            string bonusText = args.Length > 2 ? args[2] : null;
            SendResult(client, RealmStandingService.TryAdvance(accountName, client.Player.Realm, bonusText));
        }

        private static void Choose(GameClient client, string accountName, string[] args)
        {
            if (args.Length < 4 || !int.TryParse(args[2], out int rank))
            {
                Send(client, "Usage: /standing choose <rank> <bonus>");
                return;
            }

            SendResult(client, RealmStandingService.TryChooseBonus(accountName, client.Player.Realm, rank, args[3]));
        }

        private static void Swear(GameClient client, string accountName)
        {
            SendResult(client, RealmStandingService.TrySwear(accountName, client.Player.Realm));
        }

        private static void Forsake(GameClient client, string accountName, string[] args)
        {
            bool confirming = args.Length > 2 && args[2].Equals("confirm", StringComparison.OrdinalIgnoreCase);

            if (!confirming)
            {
                client.Player.TempProperties.SetProperty(ForsakeConfirmationProperty, true);
                Send(client, $"Forsaking your oath drops that realm to rank {RealmStandingService.Settings.UnswornMaxRank}, clears your overflow, and starts a cooldown before you may swear again. Use /standing forsake confirm to continue.");
                return;
            }

            if (!client.Player.TempProperties.GetProperty<bool>(ForsakeConfirmationProperty))
            {
                Send(client, "Use /standing forsake first if you want to break your oath.");
                return;
            }

            client.Player.TempProperties.RemoveProperty(ForsakeConfirmationProperty);
            SendResult(client, RealmStandingService.TryForsake(accountName));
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
