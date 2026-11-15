/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 *
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */

using System;
using System.Linq;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&ofbolster",
        ePrivLevel.GM,
        "Toggle Old Frontiers bolster (level 50) on or off.",
        "/ofbolster - Toggle OF bolster on/off",
        "/ofbolster on - Enable OF bolster",
        "/ofbolster off - Disable OF bolster"
        )]
    public class OFBolsterCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            if (client.Account == null || client.Account.PrivLevel < (uint)ePrivLevel.GM)
            {
                client.Out.SendMessage("You do not have permission to use this command.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            BTPlayer player = client.Player as BTPlayer;

            if (player == null)
            {
                client.Out.SendMessage("This command is only available to players.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (player.Settings == null)
            {
                client.Out.SendMessage("Player settings not loaded. Please try again.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (CharacterModeRules.IsRaceTo50(player))
            {
                client.Out.SendMessage("Race to 50 characters cannot use Old Frontiers bolster.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Cannot use in Thidranki
            if (client.Player.CurrentRegionID == OldThidranki.RegionId)
            {
                client.Out.SendMessage("This command is disabled in Thidranki.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Must be level 10+
            if (client.Player.Level < 10)
            {
                client.Out.SendMessage("You must be at least level 10 to use Old Frontiers bolster.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Cannot use while casting
            if (client.Player.IsCasting)
            {
                client.Out.SendMessage("You can't use this command while casting!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Cannot use in recent combat
            if (player.InCombatInLast(1000 * 60 * 2) && player.Client.Account.PrivLevel == (uint) ePrivLevel.Player)
            {
                client.Out.SendMessage("You cannot use this command while in combat.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Must be in a border keep or within 1500 units of a friendly keep
            if (!IsInBorderKeepOrNearFriendlyKeep(player) && player.Client.Account.PrivLevel == (uint)ePrivLevel.Player)
            {
                client.Out.SendMessage("You must be in a border keep or near a friendly keep to use this command.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Parse command arguments
            bool enableBolster;

            if (args.Length < 2)
            {
                // No argument - toggle current state
                enableBolster = !player.Settings.OFBolsterEnabled;
            }
            else
            {
                string action = args[1].ToLower();

                switch (action)
                {
                    case "on":
                    case "enable":
                        enableBolster = true;
                        break;

                    case "off":
                    case "disable":
                        enableBolster = false;
                        break;

                    default:
                        client.Out.SendMessage("Usage: /ofbolster [on|off]", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                }
            }

            // Check if currently in an OF zone
            bool inOFZone = player.CurrentZone != null && player.CurrentZone.IsOF &&
                           (player.CurrentRegionID == 239 || player.CurrentRegionID == 240 || player.CurrentRegionID == 241);

            if (enableBolster)
            {
                // Update the setting
                player.Settings.OFBolsterEnabled = enableBolster;
                player.Settings.Dirty = true;

                client.Out.SendMessage("Old Frontiers bolster has been enabled.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                if (inOFZone && player.Level >= 10 && player.Level <= 50)
                {
                    // Apply the bolster effect immediately
                    player.StartOFBolsterEffect();
                    client.Out.SendMessage("You have been bolstered to level 50!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                else if (!inOFZone)
                {
                    client.Out.SendMessage("You will be bolstered when you enter an Old Frontiers RvR zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else if (player.Level > 50)
                {
                    client.Out.SendMessage("You are already level 50, bolster has no effect.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            else
            {
                client.Out.SendMessage("Old Frontiers bolster has been disabled.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                // Check if player is in Contender system - must DQ them before removing bolster
                // This prevents exploiting level changes while in the system
                if (ContenderHuntState.PlayerIsActive(player))
                {
                    client.Out.SendMessage("You have been removed from the Contender system because you disabled bolster.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    var contenderUnit = ContenderHuntState.GetBountyForContender(player);

                    if (contenderUnit != null)
                        ContenderRoster.RemoveMemberFromUnit(contenderUnit, player, false);
                    else
                        ContenderRoster.RemovePlayer(player);
                }

                // Remove the bolster effect if currently active (check BEFORE changing setting!)
                ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(player, eEffect.BGBolster);
                bool removeOldFrontiersBolster = bolsterEffect != null && player.BolsterType == EBolsterType.OldFrontiers;

                // Update the setting before ending the effect so all display refreshes
                // performed by the effect see the unbolstered effective level.
                player.Settings.OFBolsterEnabled = enableBolster;
                player.Settings.Dirty = true;

                if (removeOldFrontiersBolster)
                {
                    bolsterEffect.End();
                    player.PlayerObjectCache.Clear();
                    client.Out.SendMessage("Your bolster has been removed.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            player.RefreshNearbyPlayerDisplayLevels();
        }

        private static bool IsInBorderKeepOrNearFriendlyKeep(BTPlayer player)
        {
            // Check if player is in any of the border keep areas
            foreach (var area in player.CurrentAreas.OfType<AbstractArea>())
            {
                switch (area.Description)
                {
                    case "Castle Sauvage":
                    case "Snowdonia Fortress":
                    case "Svasud Faste":
                    case "Vindsaul Faste":
                    case "Druim Ligen":
                    case "Druim Cain":
                        return true;
                }
            }

            // Check if player is within 1500 units of a friendly keep
            var nearbyKeep = GameServer.KeepManager.GetClosestKeepToSpot(player.CurrentRegionID, player, 1500);
            if (nearbyKeep != null && nearbyKeep.Realm == player.Realm)
            {
                return true;
            }

            return false;
        }
    }
}
