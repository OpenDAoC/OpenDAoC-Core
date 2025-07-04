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
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Friends;
using BlackthornLauncher;
using DOL.GS.API;
using Newtonsoft.Json;
using WebSocketSharp.Server;

namespace DOL.GS.Commands
{
    [Cmd(
        "&questdata",
        ePrivLevel.Admin,
        "questdata.",
        "questdata"
        )]
    public class questdatahandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            List<string> txt = new List<string>()
            {
                "Quests"
            };

            var allQuests = player.GetNPCsInRadius(10000).SelectMany(a => a.RewardQuestList).ToList();
            txt.Add(allQuests.Count + " Quests");
            foreach (var grp in allQuests.Where(a => a.StartObject != null).GroupBy(a => a.StartObject))
            {
            }
            foreach (var grp in allQuests.Where(a => a.StartObject != null).GroupBy(a => a.Level))
            {
                txt.Add($"Level {grp.Key}:");
                foreach (var item in grp)
                {
                    if (item.Givers.Count > 0)
                    {
                        txt.Add($"{item.Givers[0].Name} hp?:{item.QuestPlayer != null}");
                        if (item.Goals.Count > 0)
                        {
                            txt.Add($"First goal {item.Goals[0].Current}/{item.Goals[0].Target}");
                        } else
                        {
                            txt.Add($"no goal");
                        }
                        
                    } 
                }
            }
            Console.WriteLine(txt);
            player.Out.SendCustomTextWindow("Quest Data", txt);


        }
    }
}