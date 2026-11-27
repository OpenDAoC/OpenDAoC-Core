using System;
using System.Collections.Generic;
using BlackthornLauncher;
using DOL.GS.PacketHandler;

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
        "/standing choose <rank> <bonus> - set the bonus for a rank you already hold",
        "/standing change <rank> - buy the right to change the bonus you chose at a rank",
        "/standing swear - swear loyalty to your current realm at your class trainer, joining /loyalist and unlocking the higher ranks",
        "/standing flexible - give up choosing your bonuses for a shorter RvR realm wait, at your class trainer",
        "/standing neutral - take back your chosen bonuses and the longer RvR realm wait, at your class trainer",
        "/standing forsake - prepare to break your oath",
        "/standing forsake confirm - break your oath")]
    public class StandingCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const string ForsakeConfirmationProperty = "RealmStandingForsakePending";

        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (!RealmStandingService.IsAllowedFor(client))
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
                case "change":
                    BuyChange(client, args);
                    break;
                case "swear":
                    Swear(client, accountName);
                    break;
                case "flexible":
                    SetMode(client, EStandingMode.Flexible);
                    break;
                case "neutral":
                    SetMode(client, EStandingMode.Neutral);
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
                ? $"Your standing is {status.modeName}. You may reach rank {status.unswornMaxRank} in each realm, and must wait {status.rvrTimerMinutes} minutes after going into RvR in one realm before you can go into RvR in another."
                : $"You are sworn to {status.swornRealmName} and may use /loyalist to speak with your fellow loyalists.");

            if (!status.canChooseBonuses)
                Send(client, "Flexible standing takes its ranks on its own and keeps only the bonuses each rank grants automatically. Any bonuses you had chosen are set aside, and return with you if you go back to neutral standing.");

            if (status.canChangeModeAt.HasValue && status.canChangeModeAt.Value > DateTime.UtcNow)
                Send(client, $"Your standing is still settling. You may change it, or swear an oath, on {status.canChangeModeAt.Value:u}.");

            Send(client, $"Earning streak {status.earnDayStreak}/{status.qualifyDays}. {DescribeOverflow(status)}");

            for (int index = 0; index < status.realms.Count; index++)
            {
                RealmStandingRealmDto realm = status.realms[index];

                if (realm.rank == 0 && realm.progressPercent == 0 && !realm.pendingDecision && realm.todayActions == 0)
                    continue;

                string next = realm.nextRank == 0
                    ? "at its ceiling"
                    : $"{realm.progressPercent}% of the way to rank {realm.nextRank}";

                Send(client, $"{realm.realmName}: {realm.rankName} ({next}). Today's actions: {realm.todayActions}.");
            }

            SendPendingPrompt(client, status);
            SendBoughtChanges(client, status);
            SendActiveBonuses(client);
        }

        /// <summary>
        /// Names the overflow band rather than the total, because a player is never shown how many
        /// points they are actually holding.
        /// </summary>
        private static string DescribeOverflow(RealmStandingStatusDto status)
        {
            EStandingOverflowTier tier = (EStandingOverflowTier)status.overflowTier;
            string realmName = status.overflowRealm == 0
                ? null
                : GlobalConstants.RealmToName((eRealm)status.overflowRealm);

            return RealmStandingPolicy.GetOverflowDescription(tier, realmName);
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

                Send(client, $"You owe a {realm.realmName} standing decision. Use /standing advance <bonus> to take your next rank.");
            }
        }

        /// <summary>
        /// Names any change the player has paid for and not yet spent. Without this a purchase made
        /// before a logout leaves nothing on screen to say the coin bought anything.
        /// </summary>
        private static void SendBoughtChanges(GameClient client, RealmStandingStatusDto status)
        {
            for (int index = 0; index < status.realms.Count; index++)
            {
                RealmStandingRealmDto realm = status.realms[index];

                for (int rankIndex = 0; rankIndex < realm.ranks.Count; rankIndex++)
                {
                    RealmStandingRankDto rank = realm.ranks[rankIndex];

                    if (!rank.changeCredit)
                        continue;

                    Send(client, $"You have paid to change your rank {rank.rank} {realm.realmName} bonus. Use /standing choose {rank.rank} <bonus>.");
                }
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
            string header = $"Rank {rank} ({RealmStandingCatalog.GetRankName(rank)})";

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

            if (choices.Count > 0)
                Send(client, $"  Changing this rank's choice later costs {Money.GetString(RealmStandingCatalog.GetChoiceChangeCost(rank))}.");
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

        /// <summary>
        /// Buys a change of an earlier rank's bonus. The price is quoted and agreed to before any
        /// coin moves, and the purchase re-checks every rule, because the player may have spent the
        /// money or bought the same change elsewhere while the dialog sat open.
        /// </summary>
        private static void BuyChange(GameClient client, string[] args)
        {
            if (args.Length < 3 || !int.TryParse(args[2], out int rank))
            {
                Send(client, "Usage: /standing change <rank>");
                return;
            }

            eRealm realm = client.Player.Realm;

            if (!RealmStandingService.TryQuoteChoiceChange(client.Player, realm, rank, out long cost, out string blocked))
            {
                Send(client, blocked);
                return;
            }

            EStandingBonus current = RealmStandingService.GetChosenBonus(client.Account.Name, realm, rank);

            client.Out.SendCustomDialog(
                $"Change your rank {rank} realm standing bonus in {GlobalConstants.RealmToName(realm)}?\nYou currently have {RealmStandingCatalog.GetBonusName(current)}.\nThis costs {Money.GetString(cost)} and lets you pick again with /standing choose {rank} <bonus>.",
                new CustomDialogResponse((dialogPlayer, response) => OnBuyChangeResponse(dialogPlayer, realm, rank, response)));
        }

        private static void OnBuyChangeResponse(GamePlayer player, eRealm realm, int rank, byte response)
        {
            if (player?.Client == null)
                return;

            if (response != 0x01)
            {
                Send(player.Client, "You keep your current choice.");
                return;
            }

            SendResult(player.Client, RealmStandingService.TryBuyChoiceChange(player, realm, rank));
        }

        /// <summary>
        /// An oath is sworn face to face with the trainer who taught the player their trade, which
        /// is also where a standing is given up or taken back.
        /// </summary>
        private static void Swear(GameClient client, string accountName)
        {
            if (!RealmStandingService.IsAtClassTrainer(client.Player, out string blocked))
            {
                Send(client, blocked);
                return;
            }

            RealmStandingResult result = RealmStandingService.TrySwear(accountName, client.Player.Realm);
            SendResult(client, result);

            if (result.Success)
                RealmStandingService.AnnounceOath(client.Player, client.Player.Realm);
        }

        /// <summary>
        /// Moves between neutral and flexible standing. Both directions are confirmed first, because
        /// each one locks the standing for a week and flexible standing shelves bonuses the player
        /// spent ranks on.
        /// </summary>
        private static void SetMode(GameClient client, EStandingMode mode)
        {
            if (!RealmStandingService.IsAtClassTrainer(client.Player, out string blocked))
            {
                Send(client, blocked);
                return;
            }

            RealmStandingState state = RealmStandingService.GetState(client.Account.Name);

            if (state == null)
            {
                Send(client, "No realm standing was found.");
                return;
            }

            bool toFlexible = mode == EStandingMode.Flexible;

            bool allowed = toFlexible
                ? RealmStandingPolicy.CanEnterFlexible(state.SwornRealm, state.IsFlexible, state.CanChangeModeAt, DateTime.UtcNow, out blocked)
                : RealmStandingPolicy.CanEnterNeutral(state.SwornRealm, state.IsFlexible, state.CanChangeModeAt, DateTime.UtcNow, out blocked);

            if (!allowed)
            {
                Send(client, blocked);
                return;
            }

            client.Out.SendCustomDialog("Are you sure you want to do this?\nSee the Realm Standing window for more info.", new CustomDialogResponse((dialogPlayer, response) => OnSetModeResponse(dialogPlayer, mode, response)));
        }

        private static void OnSetModeResponse(GamePlayer player, EStandingMode mode, byte response)
        {
            if (player?.Client == null)
                return;

            if (response != 0x01)
            {
                Send(player.Client, "You keep your current realm standing.");
                return;
            }

            // Asked again, because the player may have walked away from the trainer while the
            // dialog sat open.
            if (!RealmStandingService.IsAtClassTrainer(player, out string blocked))
            {
                Send(player.Client, blocked);
                return;
            }

            RealmStandingResult result = RealmStandingService.TrySetMode(player.Client.Account.Name, mode);
            SendResult(player.Client, result);

            if (result.Success)
                RealmStandingService.PlayModeEffect(player, mode);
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

            RealmStandingResult result = RealmStandingService.TryForsake(accountName);
            SendResult(client, result);

            if (result.Success)
                RealmStandingService.PlayForsakeEffect(client.Player);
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
