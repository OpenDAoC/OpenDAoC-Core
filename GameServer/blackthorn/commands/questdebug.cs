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

using System.Collections.Generic;
using System.Linq;
using BlackthornLauncher;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;

namespace DOL.GS.Commands
{
    [Cmd(
        "&questdebug",
        ePrivLevel.Admin,
        "Shows quests available in your current zone.",
        "questdebug"
        )]
    public class QuestDebugCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private sealed class ZoneQuestEntry
        {
            public RewardQuestTemplate Quest { get; set; }
            public GameObject Giver { get; set; }
        }

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client?.Player as BTPlayer;
            if (player == null)
            {
                return;
            }

            if (player.CurrentZone == null)
            {
                player.Out.SendMessage("You are not in a valid zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            ushort zoneId = player.CurrentZone.ID;
            string zoneName = player.CurrentZone.Description;

            List<ZoneQuestEntry> zoneQuests = GameObject.DataQuestCache
                .Where(quest => quest != null && quest.Givers != null && quest.Givers.Count > 0)
                .SelectMany(quest => quest.Givers
                    .Where(giver => giver != null && giver.CurrentZone != null && giver.CurrentZone.ID == zoneId)
                    .Select(giver => new ZoneQuestEntry
                    {
                        Quest = quest,
                        Giver = giver
                    }))
                .OrderBy(entry => entry.Quest.Level)
                .ThenBy(entry => entry.Quest.Name)
                .ThenBy(entry => entry.Giver.Name)
                .ToList();


            HashSet<string> addedNames = new HashSet<string>();
            foreach (GameNPC npc in NpcMgr.GetNPCOfZoneID(player.CurrentZone.ID))
            {
                if (npc.QuestTemplatesTargetingNpc.Count > 0 && !addedNames.Contains(npc.Name))
                {
                    addedNames.Add(npc.Name);
                    zoneQuests.Add(new ZoneQuestEntry()
                    {
                        Quest = npc.QuestTemplatesTargetingNpc.FirstOrDefault(),
                        Giver = npc
                    });
                    if (zoneQuests.Count > 10) break;
                }
            }
            if (zoneQuests.Count == 0)
            {
                player.Out.SendMessage($"No quest givers found in this zoneeee ({zoneName}).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            Dictionary<string, BTDialogMenu> actions = new();
            List<string> lines = new()
            {
                $"Quest Debug - {zoneName}",
                "Click a giver name to teleport:",
                " "
            };

            foreach (ZoneQuestEntry entry in zoneQuests)
            {
                string clickLabel = entry.Giver.Name;
                if (actions.ContainsKey(clickLabel))
                {
                    clickLabel = $"{entry.Giver.Name} ({entry.Quest.ID})";
                }

                GameObject giver = entry.Giver;
                actions[clickLabel] = new BTDialogMenu
                {
                    Action = (BTPlayer p, BTDialogMenu previousMenu) =>
                    {
                        if (giver == null)
                        {
                            p.Out.SendMessage("That quest giver is no longer available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        p.MoveTo(giver.CurrentRegionID, giver.X, giver.Y, giver.Z, giver.Heading);
                        p.Out.SendMessage($"Teleported to {giver.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                };

                lines.Add($"{entry.Quest.Name} | Lv {entry.Quest.Level}-{entry.Quest.MaxLevel} | [{clickLabel}]");
            }

            string menuText = string.Join("\n", lines);
            player.TargetObject = player;
            player.Out.SendMessage(menuText, eChatType.CT_System, eChatLoc.CL_PopupWindow);
            player.TempProperties.SetProperty("currentmenu", actions);
        }
    }
}
