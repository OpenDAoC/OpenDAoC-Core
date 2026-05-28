using System;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&mode",
        ePrivLevel.Player,
        "View or activate character modes.",
        "/mode",
        "/mode list",
        "/mode <hardcore|permadeath|nightmare|i50> on")]
    public class ModeCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const string PendingModeProperty = "PENDING_CHARACTER_MODE";

        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "mode"))
                return;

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

            if (!TryParseMode(args[1], out CharacterMode mode) || args.Length < 3 || !args[2].Equals("on", StringComparison.OrdinalIgnoreCase))
            {
                DisplaySyntax(client);
                return;
            }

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

            player.Out.SendMessage($"{GetModeName(mode)} mode is now active.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static bool CanActivateMode(GamePlayer player, CharacterMode mode)
        {
            if (player.RealmPoints > 0)
            {
                player.Out.SendMessage("Character modes must be activated before earning realm points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (player.Level != 1)
            {
                player.Out.SendMessage("Character modes must be activated at level 1.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (mode == CharacterMode.Hardcore && player.HCCompleted)
            {
                player.Out.SendMessage("You have already completed Hardcore mode.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            return true;
        }

        private static void DisplayModeStatus(GamePlayer player)
        {
            player.Out.SendMessage($"Active modes: {GetActiveModeText(player)}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("Use /mode list to see available modes.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void DisplayAvailableModes(GamePlayer player)
        {
            player.Out.SendMessage("Available modes:", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("hardcore - Death is permanent until you complete level 50.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("permadeath - Death is always permanent.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("nightmare - Nightmare character mode flag.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("i50 - Instant-50 character mode flag.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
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
                _ => "Unknown"
            };
        }

        private static string GetConfirmationText(CharacterMode mode)
        {
            return mode switch
            {
                CharacterMode.Hardcore => "Do you really want to activate Hardcore mode? Death will be permanent until you complete level 50.",
                CharacterMode.Permadeath => "Do you really want to activate Permadeath mode? Death will always be permanent.",
                CharacterMode.Nightmare => "Do you really want to activate Nightmare mode?",
                CharacterMode.I50 => "Do you really want to activate i50 mode?",
                _ => "Do you really want to activate this mode?"
            };
        }
    }
}
