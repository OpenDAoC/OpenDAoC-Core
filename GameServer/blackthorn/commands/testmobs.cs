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
        "&testmobs",
        ePrivLevel.Admin,
        "testmobs.",
        "testmobs"
        )]
    public class CreateTestMobsHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
             
            List<int> models = new List<int>()
            {

            };
            byte model = 99;
            
            for (byte level = (byte)(player.Level - 5); level <= player.Level + 10; level++)
            {
                for (int i = 1; i <= 3; i++)
                {
                    GameNPC npc = new GameNPC();
                    npc.Name = "pig";
                    npc.Model = model;
                    npc.Level = level;
                    npc.X = player.X + Util.Random(-200, 200);
                    npc.Y = player.Y + Util.Random(-200, 200);
                    npc.Z = player.Z;
                    npc.CurrentRegion = player.CurrentRegion;
                    npc.AddToWorld();
                }

            }

        }
    }
}