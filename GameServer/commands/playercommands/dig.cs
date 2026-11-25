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
using Blackthorn.GS.QuestDirector;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Services;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
    [CmdAttribute("&dig", ePrivLevel.Player, "Dig through a monster's remains: its possible loot, and it goes into your bestiary (target its body, or the last monster you killed)", "/dig")]
    public class DigCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;

            if (player == null)
                return;

            // [BT] A body on the ground, targeted: dig through that one (as right-clicking it does).
            if (player.TargetObject is MonsterCorpse targetedBody && targetedBody.IsVisibleTo(player))
            {
                targetedBody.Interact(player);
                return;
            }

            // Check if player has killed a monster recently
            string lastMobKill = player.TempProperties.GetProperty<string>("last_mob_kill");
            if (string.IsNullOrEmpty(lastMobKill))
            {
                player.Out.SendMessage("You haven't killed any monsters recently.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            Point3D lastMobKillPoint = player.TempProperties.GetProperty<Point3D>("last_mob_kill_location"); 
            if (lastMobKillPoint.GetDistanceTo(player) > 500)
            {
                player.Out.SendMessage("You are too far away from your last mob kill.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            StartDig(player, lastMobKill, player.TempProperties.GetProperty<string>("last_mob_kill_name"));
        }

        /// <summary>
        /// Digs through the remains of a monster with this loot list: the same as /dig after killing it.
        /// Used by /dig and by right-clicking a monster's body (MonsterCorpse): digging a body adds
        /// its species to the player's bestiary, and the bodies of that species sink for them.
        /// </summary>
        public static void StartDig(GamePlayer player, string lootListId, string mobName, MonsterCorpse body = null)
        {
            // Check if player is already digging
            if (player.TempProperties.GetProperty<ECSGameTimer>("dig_timer") != null)
            {
                player.Out.SendMessage("You are already digging!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }


            player.Emote(eEmote.PlayerPickup);
            // Start the 3-second timer
            player.Out.SendMessage("You begin digging through the remains...", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            ECSGameTimer digTimer = new ECSGameTimer(player, new ECSGameTimer.ECSTimerCallback(DigTimerCallback), 3000);
            player.TempProperties.SetProperty("dig_timer", digTimer);
            player.TempProperties.SetProperty("dig_loot_list", lootListId);
            player.TempProperties.SetProperty("dig_mob_name", mobName);

            if (body != null)
                player.TempProperties.SetProperty("dig_body", body);
        }

        /// <summary>
        /// Timer callback for the dig action
        /// </summary>
        private static int DigTimerCallback(ECSGameTimer timer)
        {
            GamePlayer player = timer.Owner as GamePlayer;
            if (player == null)
                return 0;

            // Clean up timer property
            player.TempProperties.RemoveProperty("dig_timer");

            // Get the loot list ID
            string lootListId = player.TempProperties.GetProperty<string>("dig_loot_list");
            string mobName = player.TempProperties.GetProperty<string>("dig_mob_name");
            MonsterCorpse body = player.TempProperties.GetProperty<MonsterCorpse>("dig_body");
            player.TempProperties.RemoveProperty("dig_loot_list");
            player.TempProperties.RemoveProperty("dig_mob_name");
            player.TempProperties.RemoveProperty("dig_body");

            if (string.IsNullOrEmpty(lootListId))
            {
                player.Out.SendMessage("You couldn't find any useful remains.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return 0;
            }

            // [BT] Digging a body discovers its species (its drops open in /items, so no loot
            // window). Then this body, and any other of the species in sight, sinks into the
            // ground for this player (others still see them).
            if (body != null)
            {
                QuestDirectorNpcBehaviorService.Progress(player, new QuestDirectorObjectiveSignal("use-command", "dig"));
                bool discovered = Bestiary.Discover(player, body.Name);
                if (player is Bots.BotPlayer bot)
                    // Bots have no screen: they react where nearby players can see it.
                    bot.Party?.OnBodyDug(bot, body, discovered);
                else if (discovered)
                    BestiaryDiscoveryFeedback.Celebrate(player, body);
                else
                    player.Out.SendMessage($"You dig through the remains of {body.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                body.SinkFor(player);
                MonsterCorpse.SinkAllFor(player, body.Name);
                return 0;
            }

            // Show the loot window
            if (ShowLootWindow(player, lootListId, mobName))
                QuestDirectorNpcBehaviorService.Progress(player, new QuestDirectorObjectiveSignal("use-command", "dig"));
            return 0;
        }

        /// <summary>
        /// Shows the loot window to the player. Returns true when the window was shown.
        /// </summary>
        private static bool ShowLootWindow(GamePlayer player, string lootListId, string mobName)
        {
            try
            {
                // Get the loot templates for this loot list
                // Either source may have nothing for this list (null).
                var lootTemplates = LootGeneratorTemplateSets.GetLootTemplatesForName(lootListId)?.Values.ToList() ?? new List<DbLootTemplate>();

                var staticLoot = LootGeneratorTemplate.GetLootTemplatesForName(lootListId);
                if (staticLoot != null)
                    lootTemplates.AddRange(staticLoot);

                List<string> lootInfo = new List<string>();
                lootInfo.Add("This shows the possible loot from the creature you killed.");
                lootInfo.Add("");
                lootInfo.Add($"Loot from {lootListId}:");
                lootInfo.Add("");

                if (lootTemplates == null || lootTemplates.Count == 0)
                {
                    lootInfo.Add("No loot information available for this creature.");
                }
                else
                {
                    List<DbItemTemplate> items = new();
                    foreach (var lootTemplate in lootTemplates)
                    {
                        DbItemTemplate item = GameServer.Database.FindObjectByKey<DbItemTemplate>(lootTemplate.ItemTemplateID);
                        if (item != null && (item.Realm == 0 || item.Realm == (int)player.Realm))
                        {
                            items.Add(item);
                        }
                    }
                    foreach (var item in items.OrderBy( b => b.Object_Type))
                    {
                        string itemType = GlobalConstants.ObjectTypeToName(item.Object_Type).Replace(" (weapon)", "").Replace(" (armor)", "").Replace("magical (item)", "jewelry").Replace("generic (item)", "item").Replace("studded leather", "studded");
                        lootInfo.Add($"- {item.Name}");
                        lootInfo.Add($"  {itemType} - Level: {item.Level}");
                        //lootInfo.Add($"  Drop Chance: {lootTemplate.Chance}%");
                        lootInfo.Add("");
                    }
                }

                // Check if mob is rare and can drop exploration kill items
                if (Properties.MOB_DEATH_TRACKING_ENABLED)
                {
                    
                    if (!string.IsNullOrEmpty(mobName))
                    {
                        // Get the zone ID from the player's current location
                        ushort zoneId = player.CurrentZone?.ID ?? 0;
                        string zoneName = player.CurrentZone.Description ?? "these lands";
                        
                        // Check if the mob is considered rare
                        bool isRare = MobDeathTrackingService.IsRareMob(zoneId, mobName);
                        
                        if (!Properties.EXPLORATION_RARE_MOB_ONLY)
                        {
                            lootInfo.Add("");
                            lootInfo.Add("=== Echoes of Adventure ===");
                            
                            lootInfo.Add($"The fallen creature resonates with the echoes of {zoneName}!");
                        }
                        else if (isRare)
                        {
                            lootInfo.Add("");
                            lootInfo.Add("=== Echoes of Adventure ===");
                            
                            lootInfo.Add($"This rare foe's spirit resonates powerfully with {zoneName}!");
                            lootInfo.Add("Its defeat may crystallize into a trophy of your deeds.");
                        }
                    }
                }

                
                
                // Send the custom text window
                player.Out.SendCustomTextWindow($"Loot Analysis - {lootListId}", lootInfo);
                player.Out.SendMessage("You examine the remains and identify potential loot.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"Error showing loot window for player {player.Name}: {ex.Message}", ex);
                player.Out.SendMessage("You couldn't make sense of the remains.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
        }
    }
} 