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

using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using System;
using System.Collections.Generic;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&active",
        ePrivLevel.Player,
        "Explains how active frontier zones and reinforcement portals work.",
        "/active")]
    public class ActiveCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "active"))
                return;

            var lines = new List<string>();
            lines.Add("Active Zone Status");
            lines.Add($"Your current active zone: {GetActiveFrontierZoneName(client.Player.Realm)}");
            lines.Add($"Next frontier check: {GetNextFrontierCheckText()}");
            lines.Add(" ");
            lines.Add("How it works:");
            lines.Add("Each realm has a primary frontier reinforcement zone and a secondary fallback zone.");
            lines.Add("Albion: Hadrian's Wall, then Pennine Mountains.");
            lines.Add("Midgard: Odin's Gate, then Jamtland Mountains.");
            lines.Add("Hibernia: Emain Macha, then Breifine.");
            lines.Add(" ");
            lines.Add("Enemy pressure controls which reinforcement zone is active. The server watches level 50 enemies in Old Frontiers zones, averages that pressure over time, and weights deeper enemy movement more heavily.");
            lines.Add($"Primary zones remain active while weighted enemy pressure is at or below {Properties.FRONTIER_PRIMARY_PORT_THRESHOLD}.");
            lines.Add($"If pressure rises above {Properties.FRONTIER_PRIMARY_PORT_THRESHOLD}, your primary reinforcement portal closes and your realm falls back to its secondary zone.");
            lines.Add($"Secondary zones remain active while weighted enemy pressure is at or below {Properties.FRONTIER_SECONDARY_PORT_THRESHOLD}.");
            lines.Add($"If pressure stays above {Properties.FRONTIER_SECONDARY_PORT_THRESHOLD} after the primary has already closed, the secondary portal can close too.");
            lines.Add(" ");
            lines.Add("Pressure weighting:");
            lines.Add("Enemies in your primary frontier count lightly.");
            lines.Add("Enemies in your secondary frontier count normally.");
            lines.Add("Enemies deeper in your frontier count heavily.");
            lines.Add(" ");
            lines.Add("Timing:");
            lines.Add($"Enemy counts refresh every {Properties.FRONTIER_ROLLING_AVERAGE_WINDOW} minute(s).");
            lines.Add($"Portal state is checked every {Properties.FRONTIER_PORTAL_CHECK_INTERVAL} minute(s).");
            lines.Add("When a portal changes, your realm is notified and the current active zone shown by /realm updates.");
            lines.Add(" ");
            lines.Add("Current realm status:");
            lines.Add(GetRealmStatusLine(eRealm.Albion));
            lines.Add(GetRealmStatusLine(eRealm.Midgard));
            lines.Add(GetRealmStatusLine(eRealm.Hibernia));

            client.Out.SendCustomTextWindow("Active Zones", lines);
        }

        public static string GetActiveFrontierZoneName(eRealm realm)
        {
            switch (realm)
            {
                case eRealm.Albion:
                    return FrontierPortalService.AlbPrimaryActive ? "Hadrian's Wall" :
                        FrontierPortalService.AlbSecondaryActive ? "Pennine Mountains" :
                        "None";
                case eRealm.Midgard:
                    return FrontierPortalService.MidPrimaryActive ? "Odin's Gate" :
                        FrontierPortalService.MidSecondaryActive ? "Jamtland Mountains" :
                        "None";
                case eRealm.Hibernia:
                    return FrontierPortalService.HibPrimaryActive ? "Emain Macha" :
                        FrontierPortalService.HibSecondaryActive ? "Breifine" :
                        "None";
                default:
                    return "None";
            }
        }

        private static string GetNextFrontierCheckText()
        {
            if (FrontierPortalService.NextTick <= GameLoop.GameLoopTime)
                return "soon";

            TimeSpan timeRemaining = TimeSpan.FromMilliseconds(FrontierPortalService.NextTick - GameLoop.GameLoopTime);
            return $"{timeRemaining.Minutes}m {timeRemaining.Seconds}s";
        }

        public static string GetRealmStatusLine(eRealm realm)
        {
            return $"{GlobalConstants.RealmToName(realm)}: {GetActiveFrontierZoneName(realm)}";
        }
    }
}
