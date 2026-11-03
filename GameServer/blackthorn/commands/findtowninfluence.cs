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
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using Blackthorn.GS;

namespace DOL.GS.Commands
{
    [Cmd(
        "&findtowninfluence",
        ePrivLevel.GM,
        "Finds if there's a mob with NPCArea_TownInfluence ClassType within 2k radius of a given mob.",
        "/findtowninfluence <mobID> - Checks if there's a town influence area near the specified mob"
        )]
    public class FindTownInfluenceCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            string mobID = client.Player.TargetObject.InternalID;
            
            // Find the mob in the database
            DbMob sourceMob = GameServer.Database.FindObjectByKey<DbMob>(mobID);
            
            if (sourceMob == null)
            {
                client.Player.Out.SendMessage($"Mob with ID '{mobID}' not found in the database.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Get the source mob's position and region
            int sourceX = sourceMob.X;
            int sourceY = sourceMob.Y;
            int sourceZ = sourceMob.Z;
            ushort sourceRegion = sourceMob.Region;
            
            // Find all mobs with ClassType NPCArea_TownInfluence
            List<DbMob> townInfluenceMobs = GameServer.Database.SelectObjects<DbMob>(
                DB.Column("ClassType").IsEqualTo("Blackthorn.GS.NPCArea_TownInfluence")
            ).ToList();
            
            client.Player.Out.SendMessage($"Found {townInfluenceMobs.Count} town influence areas in the database.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            // Check if any of them are within 2k radius of the source mob
            bool foundNearby = false;
            const int RADIUS_SQUARED = 2000 * 2000; // 2000 units = 2k radius, squared for distance comparison
            
            foreach (DbMob townMob in townInfluenceMobs)
            {
                // Only check mobs in the same region
                if (townMob.Region != sourceRegion)
                    continue;

                /*
                // Calculate distance (squared) between the mobs
                int deltaX = townMob.X - sourceX;
                int deltaY = townMob.Y - sourceY;
                int distanceSquared = (deltaX * deltaX) + (deltaY * deltaY);
                */
                //  if (distanceSquared <= RADIUS_SQUARED)
                double distance = townMob.GetDistanceTo(sourceMob);
                if (distance < 10000)
                {
                    client.Player.Out.SendMessage($"Found town influence area '{townMob.Name}' (ID: {townMob.ObjectId}) at distance {distance:F0} ({RADIUS_SQUARED}) units.", 
                        eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    foundNearby = true;
                }
            }
            
            if (!foundNearby)
            {
                client.Player.Out.SendMessage($"No town influence areas found within 2000 units of mob '{sourceMob.Name}' (ID: {mobID}).", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
