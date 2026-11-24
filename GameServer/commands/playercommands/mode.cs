using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerTitles;
using DOL.GS.Services;

namespace DOL.GS.Commands
{
    [Cmd(
        "&race",
        new[] { "&mode" },
        ePrivLevel.Player,
        "View or activate character modes.",
        "/mode",
        "/mode list",
        "/mode <hardcore|permadeath|nightmare|i50|raceto50> on",
        "/race",
        "/race finish")]
    public class ModeCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        private const string PendingModeProperty = "PENDING_CHARACTER_MODE";
        private const string PendingRaceFinishProperty = "PENDING_RACE_TO_50_FINISH";
        private const string RaceTo50ActivatedAtUtcKey = "RaceTo50ActivatedAtUtc";
        private static readonly HashSet<string> AllowedRaceTo50ItemTemplates = new(StringComparer.OrdinalIgnoreCase)
        {
            "Personal_Bind_Recall_Stone",
            "plain_mauler_fistwrap",
            "plainwood_mauler_staff",
            "practice_dirk",
            "practice_sword",
            "small_training_shield",
            "training_axe",
            "training_club",
            "training_dirk",
            "training_hammer",
            "training_mace",
            "training_shield",
            "training_staff",
            "training_sword_hib",
            "training_sword_mid",
            "trimmed_branch",
            "trimmed_branch2"
        };

        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "mode"))
                return;

            if (args.Length > 0 && args[0].Equals("&race", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length == 1 || args[1].Equals("on", StringComparison.OrdinalIgnoreCase))
                    RequestModeActivation(client, CharacterMode.RaceTo50);
                else if (args[1].Equals("finish", StringComparison.OrdinalIgnoreCase))
                    RequestRaceTo50Finish(client);
                else if (args[1].Equals("off", StringComparison.OrdinalIgnoreCase))
                    DisplayRaceTo50CannotBeDisabled(client);
                else
                    DisplaySyntax(client);

                return;
            }

            if (args.Length < 2 || args[1].Equals("status", StringComparison.OrdinalIgnoreCase))
            {
                DisplayModeStatus(client.Player);
                return;
            }

            if (args[1].Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                DisplayAvailableModes(client.Player);
                return;
            }

            if (!TryParseMode(args[1], out CharacterMode mode))
            {
                DisplaySyntax(client);
                return;
            }

            if (mode == CharacterMode.RaceTo50 && args.Length >= 3 && args[2].Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                DisplayRaceTo50CannotBeDisabled(client);
                return;
            }

            if (args.Length < 3 || !args[2].Equals("on", StringComparison.OrdinalIgnoreCase))
            {
                DisplaySyntax(client);
                return;
            }

            RequestModeActivation(client, mode);
        }

        private static void RequestRaceTo50Finish(GameClient client)
        {
            if (!CanFinishRaceTo50(client.Player))
                return;

            client.Player.TempProperties.SetProperty(PendingRaceFinishProperty, true);
            client.Out.SendCustomDialog(
                "Do you want to finish your Race to 50? Your race money will be transferred to your shared account balance, Race to 50 mode will be turned off, and you will be logged out.",
                new CustomDialogResponse(RaceTo50FinishResponseHandler));
        }

        private static void RaceTo50FinishResponseHandler(GamePlayer player, byte response)
        {
            bool pending = player.TempProperties.GetProperty<bool>(PendingRaceFinishProperty);
            player.TempProperties.RemoveProperty(PendingRaceFinishProperty);

            if (!pending)
                return;

            if (response != 1)
            {
                player.Out.SendMessage("Your Race to 50 remains active.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!CanFinishRaceTo50(player))
                return;

            DbAccountXMoney accountMoney = DOLDB<DbAccountXMoney>.SelectObject(
                DB.Column("AccountID").IsEqualTo(player.Client.Account.ObjectId)
                    .And(DB.Column("Realm").IsEqualTo(player.Realm)));
            long sharedMoney = accountMoney == null
                ? 0
                : Money.GetMoney(accountMoney.Mithril, accountMoney.Platinum, accountMoney.Gold, accountMoney.Silver, accountMoney.Copper);
            long raceMoney = player.GetCurrentMoney();

            player.Emote(eEmote.StagFrenzy);
            player.AddMoney(EMoneySource.SharedBalanceMerge, sharedMoney);
            if (player.CompleteRaceTo50Mode() && accountMoney != null)
                RealmMoneyExchangeService.RecordMoneyChange(player, raceMoney);
            player.Out.SendMessage(
                $"Race complete! {Money.GetString(raceMoney)} has been transferred to your shared account balance.",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);

            log.Info($"Race to 50 finished by {player.Name} (account {player.Client?.Account?.Name}, character id {player.InternalID}); transferred {raceMoney} copper-equivalent to AccountXMoney.");
            GameServiceUtils.KickPlayerToCharScreen(player);
        }

        private static bool CanFinishRaceTo50(GamePlayer player)
        {
            if (!player.HasCharacterMode(CharacterMode.RaceTo50))
            {
                player.Out.SendMessage("Race to 50 mode is not active.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (player.Level != 50)
            {
                player.Out.SendMessage("You must be level 50 to finish your Race to 50.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            return true;
        }

        private static void RequestModeActivation(GameClient client, CharacterMode mode)
        {
            if (client.Player.HasCharacterMode(mode))
            {
                client.Out.SendMessage($"{GetModeName(mode)} mode is already active.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!CanActivateMode(client.Player, mode))
                return;

            client.Player.TempProperties.SetProperty(PendingModeProperty, mode);
            client.Out.SendCustomDialog(GetConfirmationText(mode), new CustomDialogResponse(ModeResponseHandler));
        }

        private static void ModeResponseHandler(GamePlayer player, byte response)
        {
            CharacterMode mode = player.TempProperties.GetProperty<CharacterMode>(PendingModeProperty);
            player.TempProperties.RemoveProperty(PendingModeProperty);

            if (mode == CharacterMode.None)
                return;

            if (response != 1)
            {
                player.Out.SendMessage("Use the command again if you change your mind.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!CanActivateMode(player, mode))
                return;

            if (mode == CharacterMode.Hardcore)
                player.HCFlag = true;
            else
                player.SetCharacterMode(mode, true);

            if (mode == CharacterMode.RaceTo50)
            {
                TaskmasterService.CancelPlayerTask(player as BTPlayer);
                player.InitializeRaceTo50FreshStart();
                player.CancelRaceTo50ActivationBuffs();
                player.RestedExperience.RestedBuffer = 0;
                player.UpdateRestedEffect();
                RecordRaceTo50ActivationUtc(player);
                ApplyRacerTitle(player);
                RefreshRaceTo50ClientState(player);
                log.Info($"Race to 50 activated by {player.Name} (account {player.Client?.Account?.Name}, character id {player.InternalID}).");
            }

            player.Out.SendMessage($"{GetModeName(mode)} mode is now active.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void RefreshRaceTo50ClientState(GamePlayer player)
        {
            _ = new ECSGameTimer(player, _ =>
            {
                if (player.Client?.Player != player)
                    return 0;

                player.Out.SendUpdateMoney();
                player.Out.SendUpdatePlayer();
                player.Out.SendUpdateCraftingSkills();

                if (player is BTPlayer btPlayer)
                    btPlayer.WebSocket?.SendPlayerMoneyWeight();

                return 0;
            }, 1);
        }

        private static void ApplyRacerTitle(GamePlayer player)
        {
            IPlayerTitle racerTitle = PlayerTitleMgr.GetTitleByTypeName(typeof(RacerTitle).FullName);

            if (racerTitle == null)
                return;

            player.AddTitle(racerTitle);
            player.CurrentTitle = racerTitle;
        }

        private static void DisplayRaceTo50CannotBeDisabled(GameClient client)
        {
            client.Out.SendMessage("Race to 50 mode can only be turned off at level 50 by using /race finish.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void RecordRaceTo50ActivationUtc(GamePlayer player)
        {
            DbCoreCharacterXCustomParam param = Array.Find(player.DBCharacter.CustomParams ?? [], customParam =>
                customParam.KeyName.Equals(RaceTo50ActivatedAtUtcKey, StringComparison.Ordinal));
            string activatedAtUtc = DateTime.UtcNow.ToString("O");

            if (param != null)
            {
                param.Value = activatedAtUtc;
                GameServer.Database.SaveObject(param);
                return;
            }

            param = new DbCoreCharacterXCustomParam(player.ObjectId, RaceTo50ActivatedAtUtcKey, activatedAtUtc);
            GameServer.Database.AddObject(param);
            DbCoreCharacterXCustomParam[] customParams = player.DBCharacter.CustomParams ?? [];
            Array.Resize(ref customParams, customParams.Length + 1);
            customParams[^1] = param;
            player.DBCharacter.CustomParams = customParams;
        }

        private static bool CanActivateMode(GamePlayer player, CharacterMode mode)
        {
            if (mode == CharacterMode.RaceTo50 && HasAnyOtherCharacterMode(player))
            {
                player.Out.SendMessage("You cannot activate Race to 50 while another character mode is active.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (mode != CharacterMode.RaceTo50 && player.HasCharacterMode(CharacterMode.RaceTo50))
            {
                player.Out.SendMessage("Race to 50 characters cannot activate other character modes.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (player.RealmPoints > 0)
            {
                player.Out.SendMessage("Character modes must be activated before earning realm points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (player.Level != 1)
            {
                player.Out.SendMessage(mode == CharacterMode.RaceTo50
                    ? "You must be level 1 to activate Race to 50 mode."
                    : "Character modes must be activated at level 1.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (mode == CharacterMode.RaceTo50 && HasDisallowedRaceTo50Item(player, out DbInventoryItem item))
            {
                player.Out.SendMessage($"You cannot activate Race to 50 while carrying or wearing {item.Name}. Only your Personal Bind Recall Stone and starter training equipment are allowed.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (mode == CharacterMode.RaceTo50 && HasItemsInPersonalVault(player))
            {
                player.Out.SendMessage("You cannot activate Race to 50 while your personal vault contains items.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (mode == CharacterMode.RaceTo50 && player.Guild != null)
            {
                player.Out.SendMessage("You must leave your guild before activating Race to 50.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (mode == CharacterMode.Hardcore && player.HCCompleted)
            {
                player.Out.SendMessage("You have already completed Hardcore mode.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            return true;
        }

        private static bool HasAnyOtherCharacterMode(GamePlayer player)
        {
            return player.HCFlag || (player.CharacterModes & ~CharacterMode.RaceTo50) != CharacterMode.None;
        }

        private static bool HasDisallowedRaceTo50Item(GamePlayer player, out DbInventoryItem item)
        {
            item = player.Inventory.AllItems.FirstOrDefault(inventoryItem => inventoryItem != null && !IsAllowedRaceTo50Item(inventoryItem));
            return item != null;
        }

        private static bool HasItemsInPersonalVault(GamePlayer player)
        {
            return player.Inventory.GetItemRange(eInventorySlot.FirstVault, eInventorySlot.LastVault).Any();
        }

        private static bool IsAllowedRaceTo50Item(DbInventoryItem item)
        {
            string templateId = item.Id_nb;
            if (string.IsNullOrEmpty(templateId))
                return false;

            int uniqueSeparatorIndex = templateId.IndexOf(DbItemUnique.UNIQUE_SEPARATOR, StringComparison.Ordinal);
            if (uniqueSeparatorIndex > 0)
                templateId = templateId.Substring(0, uniqueSeparatorIndex);

            return AllowedRaceTo50ItemTemplates.Contains(templateId);
        }

        private static void DisplayModeStatus(GamePlayer player)
        {
            player.Out.SendMessage($"Active modes: {GetActiveModeText(player)}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("Use /mode list to see available modes.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void DisplayAvailableModes(GamePlayer player)
        {
            player.Out.SendMessage("Available modes:", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("hardcore - Until you complete level 50, death resets your character to a new level 1 character.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("permadeath - Death is always permanent.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("nightmare - Nightmare character mode flag.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("i50 - Instant-50 character mode flag.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("raceto50 - Fresh-start Race to 50 mode. Shared economy, shared crafting, and mixed-player help are blocked.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static string GetActiveModeText(GamePlayer player)
        {
            CharacterMode modes = player.CharacterModes;

            if (player.HCFlag)
                modes |= CharacterMode.Hardcore;

            if (modes == CharacterMode.None)
                return "none";

            string activeModes = string.Empty;
            AppendModeName(ref activeModes, modes, CharacterMode.Hardcore);
            AppendModeName(ref activeModes, modes, CharacterMode.Permadeath);
            AppendModeName(ref activeModes, modes, CharacterMode.Nightmare);
            AppendModeName(ref activeModes, modes, CharacterMode.I50);
            AppendModeName(ref activeModes, modes, CharacterMode.RaceTo50);
            return activeModes;
        }

        private static void AppendModeName(ref string activeModes, CharacterMode modes, CharacterMode mode)
        {
            if ((modes & mode) != mode)
                return;

            if (activeModes.Length > 0)
                activeModes += ", ";

            activeModes += GetModeName(mode);
        }

        private static bool TryParseMode(string text, out CharacterMode mode)
        {
            mode = CharacterMode.None;

            switch (text.ToLowerInvariant())
            {
                case "hardcore":
                case "hc":
                    mode = CharacterMode.Hardcore;
                    return true;
                case "permadeath":
                case "pd":
                    mode = CharacterMode.Permadeath;
                    return true;
                case "nightmare":
                case "nm":
                    mode = CharacterMode.Nightmare;
                    return true;
                case "i50":
                case "instant50":
                case "instant-50":
                    mode = CharacterMode.I50;
                    return true;
                case "raceto50":
                case "race50":
                case "r50":
                    mode = CharacterMode.RaceTo50;
                    return true;
                default:
                    return false;
            }
        }

        private static string GetModeName(CharacterMode mode)
        {
            return mode switch
            {
                CharacterMode.Hardcore => "Hardcore",
                CharacterMode.Permadeath => "Permadeath",
                CharacterMode.Nightmare => "Nightmare",
                CharacterMode.I50 => "i50",
                CharacterMode.RaceTo50 => "Race to 50",
                _ => "Unknown"
            };
        }

        private static string GetConfirmationText(CharacterMode mode)
        {
            return mode switch
            {
                CharacterMode.Hardcore => "Do you really want to activate Hardcore mode? Until you complete level 50, death resets this character to a new level 1 character.",
                CharacterMode.Permadeath => "Do you really want to activate Permadeath mode? Death will always be permanent.",
                CharacterMode.Nightmare => "Do you really want to activate Nightmare mode?",
                CharacterMode.I50 => "Do you really want to activate i50 mode?",
                CharacterMode.RaceTo50 => "Do you really want to activate Race to 50 mode? Shared economy, shared crafting, and mixed-player help will be blocked.",
                _ => "Do you really want to activate this mode?"
            };
        }
    }
}
