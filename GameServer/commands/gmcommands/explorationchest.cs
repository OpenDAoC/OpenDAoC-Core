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
using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute("&explorationchest",
                  ePrivLevel.GM,
                  "Exploration chest management commands",
                  "'/explorationchest enable' - enables exploration chest spawning for the targeted NPC",
                  "'/explorationchest disable' - disables exploration chest spawning for the targeted NPC",
                  "'/explorationchest tag <tag>' - sets an exploration chest tag for the targeted NPC",
                  "'/explorationchest cleartag' - clears the exploration chest tag for the targeted NPC",
                  "'/explorationchest info' - shows exploration chest info for the targeted NPC",
                  "'/explorationchest test' - spawns a test exploration chest for the GM",
                  "'/explorationchest cleanup' - cleans up old reward tracking data")]
    public class ExplorationChestCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLower())
            {
                case "enable":
                    EnableChest(client);
                    break;
                case "disable":
                    DisableChest(client);
                    break;
                case "tag":
                    SetTag(client, args);
                    break;
                case "cleartag":
                    ClearTag(client);
                    break;
                case "info":
                    ShowInfo(client);
                    break;
                case "test":
                    TestChest(client);
                    break;
                case "cleanup":
                    CleanupRewardData(client);
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private void EnableChest(GameClient client)
        {
            if (!(client.Player.TargetObject is GameNPC npc))
            {
                client.Out.SendMessage("You must target an NPC.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            npc.ExplorationChestEnabled = true;
            npc.SaveIntoDatabase();
            client.Out.SendMessage($"Exploration chest enabled for {npc.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void DisableChest(GameClient client)
        {
            if (!(client.Player.TargetObject is GameNPC npc))
            {
                client.Out.SendMessage("You must target an NPC.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            npc.ExplorationChestEnabled = false;
            npc.SaveIntoDatabase();
            client.Out.SendMessage($"Exploration chest disabled for {npc.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void SetTag(GameClient client, string[] args)
        {
            if (!(client.Player.TargetObject is GameNPC npc))
            {
                client.Out.SendMessage("You must target an NPC.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (args.Length < 3)
            {
                client.Out.SendMessage("Usage: /explorationchest tag <tag>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            string tag = string.Join(" ", args, 2, args.Length - 2);
            npc.ExplorationChestTag = tag;
            npc.SaveIntoDatabase();
            client.Out.SendMessage($"Exploration chest tag set to '{tag}' for {npc.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void ClearTag(GameClient client)
        {
            if (!(client.Player.TargetObject is GameNPC npc))
            {
                client.Out.SendMessage("You must target an NPC.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            npc.ExplorationChestTag = string.Empty;
            npc.SaveIntoDatabase();
            client.Out.SendMessage($"Exploration chest tag cleared for {npc.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void ShowInfo(GameClient client)
        {
            if (!(client.Player.TargetObject is GameNPC npc))
            {
                client.Out.SendMessage("You must target an NPC.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            var info = new System.Collections.Generic.List<string>
            {
                $"=== Exploration Chest Info for {npc.Name} ===",
                "",
                $"Enabled: {npc.ExplorationChestEnabled}",
                $"Tag: {(string.IsNullOrEmpty(npc.ExplorationChestTag) ? "(none)" : npc.ExplorationChestTag)}",
                $"Is Named: {npc.IsNamed}",
                $"Zone Type: {(npc.CurrentZone.ZoneRegion.IsDungeon ? "Dungeon" : "Outdoor")}",
                $"Eligible: {npc.ShouldSpawnExplorationChest}",
                ""
            };

            if (npc.ShouldSpawnExplorationChest)
            {
                info.Add("This NPC will spawn exploration chests when killed by eligible players.");
                
                if (npc.IsNamed && npc.CurrentZone.ZoneRegion.IsDungeon)
                    info.Add("Reason: Named mob in dungeon");
                else if (npc.ExplorationChestEnabled)
                    info.Add("Reason: Manually enabled");
                else if (!string.IsNullOrEmpty(npc.ExplorationChestTag))
                    info.Add("Reason: Has exploration chest tag");
            }
            else
            {
                info.Add("This NPC will NOT spawn exploration chests.");
                info.Add("To enable: use '/explorationchest enable' or '/explorationchest tag <tagname>'");
            }

            client.Out.SendCustomTextWindow("Exploration Chest Info", info);
        }

        private void TestChest(GameClient client)
        {
            if (!(client.Player.TargetObject is GameNPC npc))
            {
                client.Out.SendMessage("You must target an NPC to test with.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Create a test exploration chest for the GM
            ExplorationChest testChest = ExplorationChest.CreateForPlayer(npc, client.Player, client.Player);
            if (testChest != null)
            {
                testChest.AddToWorld();
                client.Out.SendMessage($"Test exploration chest created for {npc.Name}. Only you can see it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                client.Out.SendMessage("Failed to create test chest.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void CleanupRewardData(GameClient client)
        {
            try
            {
                ExplorationChest.CleanupOldRewardData();
                client.Out.SendMessage("Exploration chest reward tracking data cleaned up.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            catch (Exception ex)
            {
                client.Out.SendMessage($"Error cleaning up reward data: {ex.Message}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
} 