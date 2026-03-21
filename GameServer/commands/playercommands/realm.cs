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

using Blackthorn.GS;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerRules;
using DOL.Language;
using System;
using System.Collections;
using System.Collections.Generic;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&realm",
        ePrivLevel.Player,
        "Displays the current realm status.", "/realm")]
    public class RealmCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        /*          Realm status
         *
         * Albion Keeps:
         * Caer Benowyc: OwnerRealm (Guild)
         * Caer Berkstead: OwnerRealm (Guild)
         * Caer Erasleigh: OwnerRealm (Guild)
         * Caer Boldiam: OwnerRealm (Guild)
         * Caer Sursbrooke: OwnerRealm (Guild)
         * Caer Hurbury: OwnerRealm (Guild)
         * Caer Renaris: OwnerRealm (Guild)
         *
         * Midgard Keeps:
         * Bledmeer Faste: OwnerRealm (Guild)
         * Notmoor Faste: OwnerRealm (Guild)
         * Hlidskialf Faste: OwnerRealm (Guild)
         * Blendrake Faste: OwnerRealm (Guild)
         * Glenlock Faste: OwnerRealm (Guild)
         * Fensalir Faste: OwnerRealm (Guild)
         * Arvakr Faste: OwnerRealm (Guild)
         *
         * Hibernia Keeps:
         * Dun Chrauchon: OwnerRealm (Guild)
         * Dun Crimthainn: OwnerRealm (Guild)
         * Dun Bolg: OwnerRealm (Guild)
         * Dun na nGed: OwnerRealm (Guild)
         * Dun da Behnn: OwnerRealm (Guild)
         * Dun Scathaig: OwnerRealm (Guild)
         * Dun Ailinne: OwnerRealm (Guild)
         *
         * Darkness Falls: DFOwnerRealm
         *
         * Type '/relic' to display the relic status.
         */


        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "realm"))
                return;

            string thidKeeps = string.Empty;
            string albKeeps = string.Empty;
            string midKeeps = string.Empty;
            string hibKeeps = string.Empty;
            ICollection<AbstractGameKeep> keepList = GameServer.KeepManager.GetFrontierKeeps();
            ICollection<AbstractGameKeep> thidKeepList = GameServer.KeepManager.GetKeepsOfRegion(238);
            ICollection<AbstractGameKeep> albKeepList = GameServer.KeepManager.GetKeepsOfRegion(239);
            ICollection<AbstractGameKeep> midKeepList = GameServer.KeepManager.GetKeepsOfRegion(240);
            ICollection<AbstractGameKeep> hibKeepList = GameServer.KeepManager.GetKeepsOfRegion(241);

            foreach (AbstractGameKeep keep in thidKeepList)
            {
                if (keep.IsPortalKeep) continue;
                if (keep.CurrentZone?.ID != 299) continue;
                if (keep.Name.ToLower().Contains("myrddin") || keep.Name.ToLower().Contains("excalibur") || keep.Name.ToLower().Contains("braemar"))
                    continue;

                if (keep is GameKeep)
                {
                    thidKeeps += KeepStringBuilder(keep);
                }
            }
            foreach (AbstractGameKeep keep in albKeepList)
            {
                if (keep.IsPortalKeep) continue;
                if (keep.Name.ToLower().Contains("myrddin") || keep.Name.ToLower().Contains("excalibur") || keep.Name.ToLower().Contains("braemar"))
                    continue;

                if (keep is GameKeep)
                {
                    albKeeps += KeepStringBuilder(keep);
                }
            }

            foreach (AbstractGameKeep keep in midKeepList)
            {
                if (keep.IsPortalKeep) continue;
                if (keep.Name.ToLower().Contains("grallarhorn") || keep.Name.ToLower().Contains("mjollner") || keep.Name.ToLower().Contains("wilton"))
                    continue;
                if (keep is GameKeep)
                {
                    midKeeps += KeepStringBuilder(keep);
                }
            }

            foreach (AbstractGameKeep keep in hibKeepList)
            {
                if (keep.IsPortalKeep) continue;
                if (keep.Name.ToLower().Contains("dagda") || keep.Name.ToLower().Contains("lamfhota") || keep.Name.ToLower().Contains("molvik"))
                    continue;

                if (keep is GameKeep)
                {
                    hibKeeps += KeepStringBuilder(keep);
                }
            }

            // foreach (AbstractGameKeep keep in keepList)
            // {
            // 	if (keep is GameKeep)
            // 	{
            // 		switch (keep.OriginalRealm)
            // 		{
            // 			case eRealm.Albion:
            // 				albKeeps += KeepStringBuilder(keep);
            // 				break;
            // 			case eRealm.Hibernia:
            // 				hibKeeps += KeepStringBuilder(keep);
            // 				break;
            // 			case eRealm.Midgard:
            // 				midKeeps += KeepStringBuilder(keep);
            // 				break;
            // 		}
            // 	}
            // }
            var realmInfo = new List<string>();
            realmInfo.Add($"Thidranki:");
            realmInfo.Add(thidKeeps);
            realmInfo.Add(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Realm.AlbKeeps") + ":");
            realmInfo.Add(albKeeps);
            realmInfo.Add(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Realm.MidKeeps") + ":");
            realmInfo.Add(midKeeps);
            realmInfo.Add(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Realm.HibKeeps") + ":");
            realmInfo.Add(hibKeeps);

            if (ServerProperties.Properties.ALLOW_ALL_REALMS_DF)
            {
                realmInfo.Add(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Realm.DarknessFalls") + ": All Realms");
            }
            else
            {
                realmInfo.Add(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Realm.DarknessFalls") + ": " + GlobalConstants.RealmToName(NPCArea_ZonePoint_DF.DarknessFallOwner));
                /* needs to be adapted for the npcarea stuff
                if (DFEnterJumpPoint.LastRealmSwapTick + DFEnterJumpPoint.GracePeriod >= GameLoop.GameLoopTime)
                {
                    var pve = DFEnterJumpPoint.LastRealmSwapTick + DFEnterJumpPoint.GracePeriod - GameLoop.GameLoopTime;
                    string realmName = string.Empty;
                    if (DFEnterJumpPoint.PreviousOwner == eRealm._LastPlayerRealm ||
                        DFEnterJumpPoint.PreviousOwner == eRealm.Hibernia)
                        realmName = "Hibernia";
                    if (DFEnterJumpPoint.PreviousOwner == eRealm._FirstPlayerRealm ||
                        DFEnterJumpPoint.PreviousOwner == eRealm.Albion)
                        realmName = "Albion";
                    if (DFEnterJumpPoint.PreviousOwner == eRealm.Midgard)
                        realmName = "Midgard";
                    if (realmName != string.Empty)
                        realmInfo.Add(realmName + " can enter Darkness Falls for another " + TimeSpan.FromMilliseconds(pve).Minutes + "m " + TimeSpan.FromMilliseconds(pve).Seconds + "s");
                }*/
            }

            if (FrontierPortalService.NextTick > GameLoop.GameLoopTime)
            {
                var portals = FrontierPortalService.NextTick - GameLoop.GameLoopTime;
                realmInfo.Add($"\nNext frontier check in {TimeSpan.FromMilliseconds(portals).Minutes}m {TimeSpan.FromMilliseconds(portals).Seconds}s");
                
                realmInfo.Add("\nTaskmaster Status:");
                if (TaskmasterService.IsTaskmasterActive && TaskmasterService.ActiveTaskmasterBt != null)
                {
                    string location = "";
                    switch (TaskmasterService.ActiveTaskmasterBt.Realm)
                    {
                        case eRealm.Albion:
                            location = "Hadrian's Wall";
                            break;
                        case eRealm.Midgard:
                            location = "Odin's Gate";
                            break;
                        case eRealm.Hibernia:
                            location = "Emain Macha";
                            break;
                    }
    
                    realmInfo.Add($"The Taskmaster is currently in {GlobalConstants.RealmToName(TaskmasterService.ActiveTaskmasterBt.Realm)} seeking adventurers in {location}.");
                    realmInfo.Add("Speak with the Taskmaster to receive a task for bonus rewards!");
                }
                else
                {
                    if (!FrontierPortalService.AlbPrimaryActive || !FrontierPortalService.MidPrimaryActive || !FrontierPortalService.HibPrimaryActive)
                    {
                        realmInfo.Add("The Taskmaster will not appear while secondary frontier zones are open.");
                    }
                    else if (TaskmasterService.AllPrimariesActiveTimestamp > 0)
                    {
                        var timeRemaining = TaskmasterService.RespawnDelayMs - (GameLoop.GameLoopTime - TaskmasterService.AllPrimariesActiveTimestamp);
                        if (timeRemaining > 0)
                        {
                            realmInfo.Add($"The Taskmaster will arrive in approximately {TimeSpan.FromMilliseconds(timeRemaining).Minutes}m {TimeSpan.FromMilliseconds(timeRemaining).Seconds}s.");
                        }
                        else
                        {
                            realmInfo.Add("The Taskmaster will arrive soon to serve the realm that controls the most keeps.");
                        }
                    }
                    else
                    {
                        realmInfo.Add("The Taskmaster is not currently active.");
                    }
                }
                
                realmInfo.Add("\nCurrently available reinforcement location:\n");
                
                realmInfo.Add("Albion: " + (FrontierPortalService.AlbPrimaryActive ? "Hadrian's Wall (Primary)" :
                    FrontierPortalService.AlbSecondaryActive ? "Pennine Mountains (Secondary)" :
                    "The forces of Hibernia and Midgard have overrun the frontiers of Albion and no reinforcement is available."));
                realmInfo.Add("Midgard: " + (FrontierPortalService.MidPrimaryActive ? "Odin's Gate (Primary)" :
                        FrontierPortalService.MidSecondaryActive ? "Jamtland Mountains (Secondary)" :
                        "The forces of Albion and Hibernia have overrun the frontiers of Midgard and no reinforcement is available."));
                realmInfo.Add("Hibernia: " + (FrontierPortalService.HibPrimaryActive ? "Emain Macha (Primary)" :
                        FrontierPortalService.HibSecondaryActive ? "Breifine (Secondary)" :
                        "The forces of Albion and Midgard have overrun the frontiers of Hibernia and no reinforcement is available."));
            }

            realmInfo.Add(" ");
            realmInfo.Add(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Realm.UseRelicCommand"));
            client.Out.SendCustomTextWindow(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Realm.Title"), realmInfo);
        }

        private string KeepStringBuilder(AbstractGameKeep keep)
        {
            string buffer = string.Empty;
            buffer += keep.Name + ": " + GlobalConstants.RealmToName(keep.Realm);
            if (keep.Guild != null)
            {
                buffer += " (" + keep.Guild.Name + ")";
            }

            // Check for active siege
            var pool = KeepSiegeService.GetPoolByKeepID(keep.KeepID);
            if (pool != null && pool.CurrentPool > 0)
            {
                // Determine activity level based on pool size and DAoC engagement scales
                // ~250 RP per kill average
                string activityLevel;
                if (pool.CurrentPool >= 12000)
                    activityLevel = "Massive Siege";
                else if (pool.CurrentPool >= 7000)
                    activityLevel = "Heavy Siege";
                else if (pool.CurrentPool >= 3500)
                    activityLevel = "Major Siege";
                else if (pool.CurrentPool >= 1500)
                    activityLevel = "Active Siege";
                else if (pool.CurrentPool >= 500)
                    activityLevel = "Skirmish";
                else
                    activityLevel = "Minor Activity";

                buffer += $" [{activityLevel}]";
            }

            buffer += "\n";
            return buffer;
        }
    }
}