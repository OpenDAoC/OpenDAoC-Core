using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using DOL.Database;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;

namespace DOL.GS.Scripts
{
    public class UnlockTeleporter : GameNPC
    {
        private List<string> hibLocationsToCheck = new List<string>
        {
            "Druim Ligen", "Druim Cain", "Tir na Nog", "Mag Mell", "Connla", "Howth", "Ardee",
            "Shannon Estuary", "Basar", "Tir na mBeo", "Mardagh", "Ardagh", "Brynach", "Innis Carthaig", "Culraid", "Tir Urphost",
            "Cursed Forest Encampment", "Siopa", "Housing"
        };

        private List<string> albLocationsToCheck = new List<string>
        {
            "Castle Sauvage", "Snowdonia Fortress", "Camelot", "Avalon Marsh", "Cotswold Village", "Ludlow Village",
            "Humberton", "Prydwen Keep", "West Downs", "Caer Ulfwych", "Campacorentin Station", "Adribard's Retreat", "Caer Witrin",
            "Cornwall Station", "Swanton Keep", "Yarley's Farm", "Llyn Barfog Encampment", "Housing"
        };

        private List<string> midLocationsToCheck = new List<string>
        {
            "Svasud Faste", "Vindsaul Faste", "Jordheim", "Nalliten", "Mularn", "Haggerfel", "Vasudheim", "Fort Veldon",
            "Audliten", "Huginfell", "Fort Atla", "Galplen", "Gna Faste", "Raumarik Encampment", "West Skona", "Vanern Swamp Encampment", "Housing"
        };

        private static readonly ConcurrentDictionary<string, HashSet<UnlockTeleporter>> unLock
            = new();

        /// <summary>
        /// The type of teleporter; this is used in order to be able to handle
        /// identical TeleportIDs differently, depending on the actual teleporter.
        /// </summary>
        protected virtual String Type
        {
            get { return string.Empty; }
        }

        /// <summary>
        /// The destination realm. 
        /// </summary>
        protected virtual eRealm DestinationRealm
        {
            get { return Realm; }
        }

        public override bool AddToWorld()
        {
            switch (Realm)
            {
                case eRealm.Albion:
                    Name = "Visur Acolyte";
                    Model = 61;

                    GameNpcInventoryTemplate templateAlb = new GameNpcInventoryTemplate();
                    templateAlb.AddNPCEquipment(eInventorySlot.Cloak, 57, 66);
                    templateAlb.AddNPCEquipment(eInventorySlot.TorsoArmor, 1005, 86);
                    templateAlb.AddNPCEquipment(eInventorySlot.LegsArmor, 140, 6);
                    templateAlb.AddNPCEquipment(eInventorySlot.ArmsArmor, 141, 6);
                    templateAlb.AddNPCEquipment(eInventorySlot.HandsArmor, 142, 6);
                    templateAlb.AddNPCEquipment(eInventorySlot.FeetArmor, 143, 6);
                    templateAlb.AddNPCEquipment(eInventorySlot.TwoHandWeapon, 1166);
                    Inventory = templateAlb.CloseTemplate();
                    break;
                case eRealm.Midgard:
                    Name = "Nyr Gothi";
                    Model = 215;

                    GameNpcInventoryTemplate templateMid = new GameNpcInventoryTemplate();
                    templateMid.AddNPCEquipment(eInventorySlot.Cloak, 57, 26);
                    templateMid.AddNPCEquipment(eInventorySlot.TorsoArmor, 245, 26);
                    templateMid.AddNPCEquipment(eInventorySlot.LegsArmor, 246, 26);
                    templateMid.AddNPCEquipment(eInventorySlot.HandsArmor, 248, 26);
                    templateMid.AddNPCEquipment(eInventorySlot.FeetArmor, 249, 26);
                    Inventory = templateMid.CloseTemplate();
                    break;
                case eRealm.Hibernia:
                    Name = "Channeler Apprentice";
                    Model = 342;

                    GameNpcInventoryTemplate templateHib = new GameNpcInventoryTemplate();
                    templateHib.AddNPCEquipment(eInventorySlot.TorsoArmor, 66, 7);
                    templateHib.AddNPCEquipment(eInventorySlot.HandsArmor, 381);
                    templateHib.AddNPCEquipment(eInventorySlot.FeetArmor, 402);
                    templateHib.AddNPCEquipment(eInventorySlot.TwoHandWeapon, 468);
                    Inventory = templateHib.CloseTemplate();
                    break;
            }


            unLock.AddOrUpdate(
                this.GuildName,
                _ => new HashSet<UnlockTeleporter> { this as UnlockTeleporter },
                (key, existingSet) =>
                {
                    existingSet.Add(this as UnlockTeleporter);
                    return existingSet;
                }
            );


            Level = 60;
            Size = 50;
            Flags |= GameNPC.eFlags.PEACE;

            return base.AddToWorld();
        }

        /// <summary>
        /// Display the teleport indicator around this teleporters feet
        /// </summary>
        public override bool ShowTeleporterIndicator
        {
            get { return true; }
        }

        private void dbAddTeleportLocation(BTPlayer player, UnlockTeleporter npc)
        {

            if (!player.ExploreList.Contains(npc.InternalID))
            {
                DBPlayerExplored dbEntity = new DBPlayerExplored()
                {
                    PlayerID = player.DBCharacter.ObjectId,
                    EntityID = npc.InternalID,
                    Type = "teleport",
                    Dirty = true
                };
                if (GameServer.Database != null)
                {
                    GameServer.Database.AddObject(dbEntity);
                    player.ExploreList.Add(npc.InternalID);
                    player.Out.SendMessage(
                        $"You have unlocked {npc.GuildName} teleport location.",
                        PacketHandler.eChatType.CT_ScreenCenter,
                        PacketHandler.eChatLoc.CL_SystemWindow);
                }
            }
        }

        string GetLocationDescription(string location, BTPlayer btplayer, eRealm realm)
        {
            var housingUnlocked = false;
            var tnnUnlocked = false;
            var camelotUnlocked = false;
            var jordUnlocked = false;

            if (!ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER)
            {
                // Force all unlocks to true if the feature is disabled
                housingUnlocked = tnnUnlocked = camelotUnlocked = jordUnlocked = true;
            }
            else
            {
                housingUnlocked = unLock.TryGetValue("Housing", out var housingTeleporter)
                                  && housingTeleporter.Any(npc => btplayer.ExploreList.Contains(npc.InternalID));
                tnnUnlocked = unLock.TryGetValue("Tir na Nog", out var tnnTeleporter)
                              && tnnTeleporter.Any(npc => btplayer.ExploreList.Contains(npc.InternalID));
                camelotUnlocked = unLock.TryGetValue("Camelot", out var camelotTeleporter)
                                  && camelotTeleporter.Any(npc => btplayer.ExploreList.Contains(npc.InternalID));
                jordUnlocked = unLock.TryGetValue("Jordheim", out var jordTeleporter)
                               && jordTeleporter.Any(npc => btplayer.ExploreList.Contains(npc.InternalID));
            }
            
            return location switch
            {
                // Albion (Alb)
                "Housing" when realm == eRealm.Albion => camelotUnlocked
                    ? "\n[Housing]\n"
                    : "\nThe Camelot teleport location is currently locked. Would you like to port to [Camelot] to activate this location?",

                // Midgard (Mid)
                "Housing" when realm == eRealm.Midgard => jordUnlocked
                    ? "\n[Housing]\n"
                    : "\nThe Jordheim teleport location is currently locked. Would you like to port to [Jordheim] to activate this location?",

                // Hibernia (Hib)
                "Housing" when realm == eRealm.Hibernia => tnnUnlocked
                    ? "\n[Housing]\n"
                    : "\nThe Tir na Nog teleport location is currently locked. Would you like to port to [Tir na Nog] to activate this location?",

                //alb
                "Castle Sauvage" => $"\n[Castle Sauvage] in Cammelot Hills ({GetSilverCostForLocation(btplayer, location)}s)",
                "Snowdonia Fortress" => $"[Snowdonia Fortress] in Black Mtns. North ({GetSilverCostForLocation(btplayer, location)}s)",
                "Camelot" => housingUnlocked
                    ? $"\n[Camelot] our glorious capital ({GetFormattedCost(btplayer, location)})"
                    : $"\n[Camelot] our glorious capital ({GetFormattedCost(btplayer, location)}),\nThe Housing teleport location is currently locked. Would you like to port to the [Entrance] of Housing to activate this location?",
                "Cotswold Village" => $"\n[Cotswold Village] in Camelot Hills ({GetSilverCostForLocation(btplayer, location)}s)",
                "Prydwen Keep" => $"[Prydwen Keep] in Camelot Hills ({GetSilverCostForLocation(btplayer, location)}s)",
                "Ludlow Village" => $"[Ludlow Village] in Black Mountains South ({GetSilverCostForLocation(btplayer, location)}s)",
                "Humberton" => $"[Humberton] in Black Mountains South ({GetSilverCostForLocation(btplayer, location)}s)",
                "Adribard's Retreat" => $"[Adribard's Retreat] in Avalon Marsh ({GetSilverCostForLocation(btplayer, location)}s)",
                "Campacorentin Station" => $"[Campacorentin Station] in Campacorentin Forest ({GetSilverCostForLocation(btplayer, location)}s)",
                "Swanton Keep" => $"\n[Swanton Keep] in Black Mountains North ({GetSilverCostForLocation(btplayer, location)}s)",
                "West Downs" => $"[West Downs] in Salisbury Plains ({GetSilverCostForLocation(btplayer, location)}s)",
                "Caer Ulfwych" => $"[Caer Ulfwych] in Campacorentin Forest ({GetSilverCostForLocation(btplayer, location)}s)",
                "Avalon Marsh" => $"[Avalon Marsh] wharf ({GetSilverCostForLocation(btplayer, location)}s)",
                "Caer Witrin" => $"[Caer Witrin] in Avalon Marsh ({GetSilverCostForLocation(btplayer, location)}s)",
                "Cornwall Station" => $"[Cornwall Station] in Cornwall ({GetSilverCostForLocation(btplayer, location)}s)",
                "Yarley's Farm" => $"[Yarley's Farm] in Cornwall ({GetSilverCostForLocation(btplayer, location)}s)",
                "Llyn Barfog Encampment" => $"[Llyn Barfog Encampment] in Llyn Barfog ({GetSilverCostForLocation(btplayer, location)}s)",
                
                //mid
                "Svasud Faste" => $"\n[Svasud Faste] in Vale of Mularn ({GetSilverCostForLocation(btplayer, location)}s)",
                "Vindsaul Faste" => $"[Vindsaul Faste] in West Svealand ({GetSilverCostForLocation(btplayer, location)}s)",
                "Jordheim" => housingUnlocked
                    ? $"\n[Jordheim] our glorious city ({GetFormattedCost(btplayer, location)})"
                    : $"\n[Jordheim] our glorious city ({GetFormattedCost(btplayer, location)}),\nThe Housing teleport location is currently locked. Would you like to port to the [Entrance] of Housing to activate this location?",
                "Mularn" => $"\n[Mularn] in Vale of Mularn ({GetSilverCostForLocation(btplayer, location)}s)",
                "Vasudheim" => $"[Vasudheim] in East Svealand ({GetSilverCostForLocation(btplayer, location)}s)",
                "Fort Atla" => $"[Fort Atla] in Gotar ({GetSilverCostForLocation(btplayer, location)}s)",
                "Galplen" => $"[Galplen] in Myrkwood Forest ({GetSilverCostForLocation(btplayer, location)}s)",
                "Haggerfel" => $"\n[Haggerfel] in Vale of Mularn ({GetSilverCostForLocation(btplayer, location)}s)",
                "Fort Veldon" => $"[Fort Veldon] in Vale of Mularn ({GetSilverCostForLocation(btplayer, location)}s)",
                "Audliten" => $"[Audliten] in East Svealand ({GetSilverCostForLocation(btplayer, location)}s)",
                "Raumarik Encampment" => $"[Raumarik Encampment] in West Svealand ({GetSilverCostForLocation(btplayer, location)}s)",
                "Huginfell" => $"[Huginfell] in West Svealand ({GetSilverCostForLocation(btplayer, location)}s)",
                "Nalliten" => $"[Nalliten] in Gotar ({GetSilverCostForLocation(btplayer, location)}s)",
                "Gna Faste" => $"[Gna Faste] in Myrkwood Forest ({GetSilverCostForLocation(btplayer, location)}s)",
                "West Skona" => $"[West Skona] in Skona Ravine ({GetSilverCostForLocation(btplayer, location)}s)",
                "Vanern Swamp Encampment" => $"[Vanern Swamp Encampment] in Vanern Swamp ({GetSilverCostForLocation(btplayer, location)}s)",
                
                //hib
                "Druim Ligen" => $"\n[Druim Ligen] in Connacht ({GetSilverCostForLocation(btplayer, location)}s)",
                "Druim Cain" => $"[Druim Cain] in Valley of Bri Leith ({GetSilverCostForLocation(btplayer, location)}s)",
                "Tir na Nog" => housingUnlocked
                    ? $"\n[Tir na Nog] our glorious capital ({GetFormattedCost(btplayer, location)})"
                    : $"\n[Tir na Nog] our glorious capital ({GetFormattedCost(btplayer, location)}),\nThe Housing teleport location is currently locked. Would you like to port to the [Entrance] of Housing to activate this location?",
                "Mag Mell" => $"\n[Mag Mell] in Lough Derg ({GetSilverCostForLocation(btplayer, location)}s)",
                "Ardee" => $"[Ardee] in Connacht ({GetSilverCostForLocation(btplayer, location)}s)",
                "Howth" => $"[Howth] in Silvermine Mountains ({GetSilverCostForLocation(btplayer, location)}s)",
                "Connla" => $"[Connla] in Shannon Estuary ({GetSilverCostForLocation(btplayer, location)}s)",
                "Shannon Estuary" => $"\n[Shannon Estuary] watchtower ({GetSilverCostForLocation(btplayer, location)}s)",
                "Basar" => $"[Basar] in Connacht ({GetSilverCostForLocation(btplayer, location)}s)",
                "Tir Urphost" => $"[Tir Urphost] in Cliffs of Moher ({GetSilverCostForLocation(btplayer, location)}s)",
                "Tir na mBeo" => $"[Tir na mBeo] in Lough Derg ({GetSilverCostForLocation(btplayer, location)}s)",
                "Mardagh" => $"[Mardagh] in Lough Derg ({GetSilverCostForLocation(btplayer, location)}s)",
                "Ardagh" => $"[Ardagh] in Silvermine Mountains ({GetSilverCostForLocation(btplayer, location)}s)",
                "Brynach" => $"[Brynach] in Valley of Bri Leith ({GetSilverCostForLocation(btplayer, location)}s)",
                "Cursed Forest Encampment" => $"[Cursed Forest Encampment] in Valley of Bri Leith ({GetSilverCostForLocation(btplayer, location)}s)",
                "Innis Carthaig" => $"[Innis Carthaig] in Lough Gur ({GetSilverCostForLocation(btplayer, location)}s)",
                "Culraid" => $"[Culraid] in Lough Gur ({GetSilverCostForLocation(btplayer, location)}s)",
                "Siopa" => $"[Siopa] in Bog of Cullen ({GetSilverCostForLocation(btplayer, location)}s)",
                
                _ => location
            };
        }
        public override bool Interact(GamePlayer player)
        {
            BTPlayer btplayer = player as BTPlayer;
            if (!base.Interact(btplayer) || GameRelic.IsPlayerCarryingRelic(btplayer)) return false;
            if (btplayer == null)
                return false;
            if (btplayer.Realm != this.Realm && btplayer.Client.Account.PrivLevel == 1) return false;
            
            TurnTo(btplayer, 10000);
            
            var unlockedLocations = new List<string>();
            var lockedLocations = new List<string>();
            var finalMessage = string.Empty;
            var message = string.Empty;
            var mess = string.Empty;
            var unlockMessage = string.Empty;
            
            message = "Greetings, " + btplayer.Name +
                      " I am able to channel energy to transport you to distant lands.";
            
            dbAddTeleportLocation(btplayer, this);
            
            bool unlockSystemEnabled = ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER;
            
            switch (this.Realm)
            {
                case eRealm.Albion:
                    if (unlockSystemEnabled)
                    {
                        if (btplayer.Level >= 1 && !btplayer.ExploreList.Contains("Camelot") && unLock.TryGetValue("Camelot", out var camelotNPC))
                        {
                            foreach (var npc in camelotNPC)
                            {
                                dbAddTeleportLocation(btplayer, npc);
                            }
                        }
                        else
                        {
                            //unlockMessage += "\nTo unlock the teleport location to Camelot, you need to reach level 5.";
                        }
                        if (btplayer.Level >= 10 && !btplayer.ExploreList.Contains("Castle Sauvage") && unLock.TryGetValue("Castle Sauvage", out var castleSauvNPC))
                        {
                            foreach (var npc in castleSauvNPC)
                            {
                                dbAddTeleportLocation(btplayer, npc);
                            }
                        }
                        else if (btplayer.Level >= 10 && !btplayer.ExploreList.Contains("Snowdonia Fortress") && unLock.TryGetValue("Snowdonia Fortress", out var snowFortNPC))
                        {
                            foreach (var npc in snowFortNPC)
                            {
                                dbAddTeleportLocation(btplayer, npc);
                            }
                        }
                        else
                        {
                            //unlockMessage += "\nTo unlock the teleport location to Castle Sauvage and Snowdonia Fortress, you need to reach level 10.";
                        }
                        
                        if (btplayer.ExploreList.Count >= 1)
                        {
                            foreach (string location in albLocationsToCheck)
                            {
                                if (!unLock.TryGetValue(location, out var npcs)) continue;
                                if(npcs.Any((npc => btplayer.ExploreList.Contains(npc.InternalID))))
                                {
                                    unlockedLocations.Add(location);
                                }
                                else
                                {
                                    lockedLocations.Add(location);
                                }

                            }

                            mess += "\nUnlocked Teleport Locations: \n\n";
                                
                        }
                        mess += string.Join(",\n", unlockedLocations.Select(loc => GetLocationDescription(loc, btplayer, btplayer.Realm))) + "\n";
                    }
                    else
                    {
                        unlockedLocations.AddRange(albLocationsToCheck);
                        mess += string.Join(",\n", unlockedLocations.Select(loc => GetLocationDescription(loc, btplayer, btplayer.Realm))) + "\n";
                    }
                    break;
                case eRealm.Midgard:
                    if (unlockSystemEnabled)
                    {
                        if (btplayer.Level >= 1 && !btplayer.ExploreList.Contains("Jordheim") &&
                            unLock.TryGetValue("Jordheim", out var jordheimNPC))
                        {
                            foreach (var npc in jordheimNPC)
                            {
                                dbAddTeleportLocation(btplayer, npc);
                            }
                        }
                        else
                        {
                            //unlockMessage += "\nTo unlock the teleport location to Jordheim, you need to reach level 5.";
                        }

                        if (btplayer.Level >= 10 && !btplayer.ExploreList.Contains("Svasud Faste") &&
                            unLock.TryGetValue("Svasud Faste", out var svasudNPC))
                        {
                            foreach (var npc in svasudNPC)
                            {
                                dbAddTeleportLocation(btplayer, npc);
                            }
                        }
                        else if (btplayer.Level >= 10 && !btplayer.ExploreList.Contains("Vindsaul Faste") &&
                                 unLock.TryGetValue("Vindsaul Faste", out var vindsaulNPC))
                        {
                            foreach (var npc in vindsaulNPC)
                            {
                                dbAddTeleportLocation(btplayer, npc);
                            }
                        }
                        else
                        {
                            //unlockMessage += "\nTo unlock the teleport location to Svasud Faste and Vindsaul Faste, you need to reach level 10.";
                        }

                        if (btplayer.ExploreList.Count >= 1)
                        {
                            foreach (string location in midLocationsToCheck)
                            {
                                if (!unLock.TryGetValue(location, out var npcs)) continue;
                                if (npcs.Any((npc => btplayer.ExploreList.Contains(npc.InternalID))))
                                {
                                    unlockedLocations.Add(location);
                                }
                                else
                                {
                                    lockedLocations.Add(location);
                                }

                            }

                            mess += "\nUnlocked Teleport Locations: \n\n";

                        }
                        mess += string.Join(",\n", unlockedLocations.Select(loc => GetLocationDescription(loc, btplayer, btplayer.Realm))) + "\n";
                    }
                    else
                    {
                        unlockedLocations.AddRange(midLocationsToCheck);
                        mess += string.Join(",\n", unlockedLocations.Select(loc => GetLocationDescription(loc, btplayer, btplayer.Realm))) + "\n";
                    }     
                    break;
                case eRealm.Hibernia:
                    if (unlockSystemEnabled)
                    {
                        if (btplayer.Level >= 1 && !btplayer.ExploreList.Contains("Tir na Nog") &&
                            unLock.TryGetValue("Tir na Nog", out var tirNaNogNPC))
                        {
                            foreach (var npc in tirNaNogNPC)
                            {
                                dbAddTeleportLocation(btplayer, npc);
                            }
                        }
                        else
                        {
                            //unlockMessage += "\nTo unlock the teleport location to Tir na Nog, you need to reach level 5.";
                        }

                        if (btplayer.Level >= 10 && !btplayer.ExploreList.Contains("Druim Ligen") &&
                            unLock.TryGetValue("Druim Ligen", out var druimLigenNPC))
                        {
                            foreach (var npc in druimLigenNPC)
                            {
                                dbAddTeleportLocation(btplayer, npc);
                            }
                        }
                        else if (btplayer.Level >= 10 && !btplayer.ExploreList.Contains("Druim Cain") &&
                                 unLock.TryGetValue("Druim Cain", out var druimCainNPC))
                        {
                            foreach (var npc in druimCainNPC)
                            {
                                dbAddTeleportLocation(btplayer, npc);
                            }
                        }
                        else
                        {
                            //unlockMessage += "\nTo unlock the teleport location to Druim Ligen and Druim Cain, you need to reach level 10.";
                        }


                        if (btplayer.ExploreList.Count >= 1)
                        {
                            foreach (string location in hibLocationsToCheck)
                            {
                                if (!unLock.TryGetValue(location, out var npcs)) continue;
                                if (npcs.Any((npc => btplayer.ExploreList.Contains(npc.InternalID))))
                                {
                                    unlockedLocations.Add(location);
                                }
                                else
                                {
                                    lockedLocations.Add(location);
                                }

                            }

                            mess += "\nUnlocked Teleport Locations: \n\n";

                        }
                        mess += string.Join(",\n", unlockedLocations.Select(loc => GetLocationDescription(loc, btplayer, btplayer.Realm))) + "\n";
                    }
                    else
                    {
                        unlockedLocations.AddRange(hibLocationsToCheck);
                        mess += string.Join(",\n", unlockedLocations.Select(loc => GetLocationDescription(loc, btplayer, btplayer.Realm))) + "\n";
                    }
                    break;
                case eRealm._First:
                    break;
                case eRealm.Door:
                    break;
                default:
                    mess += "\n\nThis Teleporter has no Realm set.";
                    break;
            }
            
            if (unlockSystemEnabled && lockedLocations.Count >= 1)
            {
                mess += "\n\nLocked locations:\n" + string.Join(",\n", lockedLocations);
            }
            
            finalMessage = mess + unlockMessage;
            SayTo(player, message);
            btplayer.Out.SendMessage(finalMessage, eChatType.CT_System, eChatLoc.CL_PopupWindow);

            return true;
        }

        public override bool WhisperReceive(GameLiving source, string str) // What to do when a player whispers me
        {
            if (!base.WhisperReceive(source, str)) return false;

            BTPlayer player = source as BTPlayer;
            if (player == null)
                return false;
            if (GameRelic.IsPlayerCarryingRelic(player))
                return false;

            return GetTeleportLocation(player, str);
        }

        protected virtual bool GetTeleportLocation(GamePlayer player, string text)
        {
            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer == null)
                return false;

            var housingUnlocked = false;
            var tnnUnlocked = false;
            var camelotUnlocked = false;
            var jordUnlocked = false;

            if (!ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER)
            {
                // Force all unlocks to true if the feature is disabled
                housingUnlocked = tnnUnlocked = camelotUnlocked = jordUnlocked = true;
            }
            else
            {
                housingUnlocked = unLock.TryGetValue("Housing", out var housingTeleporter)
                                  && housingTeleporter.Any(npc => btPlayer.ExploreList.Contains(npc.InternalID));
                tnnUnlocked = unLock.TryGetValue("Tir na Nog", out var tnnTeleporter)
                              && tnnTeleporter.Any(npc => btPlayer.ExploreList.Contains(npc.InternalID));
                camelotUnlocked = unLock.TryGetValue("Camelot", out var camelotTeleporter)
                                  && camelotTeleporter.Any(npc => btPlayer.ExploreList.Contains(npc.InternalID));
                jordUnlocked = unLock.TryGetValue("Jordheim", out var jordTeleporter)
                               && jordTeleporter.Any(npc => btPlayer.ExploreList.Contains(npc.InternalID));
            }

            switch (btPlayer.Realm)
            {
                case eRealm._First:
                    break;
                case eRealm.Albion:
                    switch (text)
                    {
                        case "Housing":
                            if (housingUnlocked)
                            {
                                btPlayer.Out.SendMessage(camelotUnlocked
                                    ? "[Entrance]\nThe welcoming entryway to the housing districts, connecting adventurers to their personal and guild spaces. \n[Personal House]\nA private retreat, customized to reflect your style and store personal belongings.\n[Guild House]\nA shared space for guild members to meet, strategize, and strengthen bonds.\n[Hearth]\nA sacred Bindstone, anchoring you to your chosen home."
                                    : "The Camelot teleport location is currently locked. Would you like to port to [Camelot] to activate this location?", eChatType.CT_System, eChatLoc.CL_PopupWindow);
                            }
                            break;
                        case "battlegrounds":
                            if (btPlayer.Client.Account.PrivLevel <= 1)
                                break;
                            if (btPlayer.Level is >= 10 and <= 35 || btPlayer.Client.Account.PrivLevel > 1)
                            {
                                DbTeleport teleport = new DbTeleport()
                                {
                                    TeleportID = "Thidranki",
                                    Realm = (int)eRealm.Albion,
                                    RegionID = 238,
                                    X = 554222,
                                    Y = 635086,
                                    Z = 5466,
                                    Heading = 2069
                                };
                                OnDestinationPicked(btPlayer, teleport);
                            }
                            else if (btPlayer.Level < 10)
                            {
                                SayTo(player,
                                    "Greetings, " + btPlayer.Name +
                                    ", please come back when you are strong enough to help your realm in the battlegrounds.");
                                return true;
                            }
                            else if (btPlayer.Level > 35)
                            {
                                SayTo(btPlayer,
                                    "Greetings, " + btPlayer.Name +
                                    ", there are other missions for experienced knights in Old Frontiers, we need everyone to fight for glory.");
                                return true;
                            }
                            break;
                        case "Entrance":
                            text = text.ToLower();
                            break;
                        case "Personal House":
                            House houseP = HouseMgr.GetHouseByPlayer(btPlayer);

                            if (houseP == null)
                            {
                                text = "entrance"; // Fall through, port to housing entrance.
                            }
                            else
                            {
                                IGameLocation location = houseP.OutdoorJumpPoint;
                                DbTeleport teleport = new DbTeleport()
                                {
                                    TeleportID = "personal",
                                    Realm = (int)DestinationRealm,
                                    RegionID = location.RegionID,
                                    X = location.X,
                                    Y = location.Y,
                                    Z = location.Z,
                                    Heading = location.Heading
                                };
                                if (IsTeleporterUnlocked(teleport, btPlayer))
                                {
                                    OnDestinationPicked(btPlayer, teleport);
                                }
                                return true;
                            }
                            break;
                        case "Guild House":
                            House houseG = HouseMgr.GetGuildHouseByPlayer(btPlayer);

                            if (houseG == null)
                            {
                                string guildName = btPlayer.Guild?.Name ?? "your guild";
                                SayTo(btPlayer, $"I'm sorry but {guildName} doesn't own a Guild House.");
                                return false;
                            }
                            else
                            {
                                IGameLocation location = houseG.OutdoorJumpPoint;
                                DbTeleport teleport = new DbTeleport()
                                {
                                    TeleportID = "guild",
                                    Realm = (int)DestinationRealm,
                                    RegionID = location.RegionID,
                                    X = location.X,
                                    Y = location.Y,
                                    Z = location.Z,
                                    Heading = location.Heading
                                };
                                if (IsTeleporterUnlocked(teleport, btPlayer))
                                {
                                    OnDestinationPicked(btPlayer, teleport);
                                }
                                return true;
                            }
                            break;
                        case "Hearth":
                            // Check if player has set a house bind
                            if (!(btPlayer.BindHouseRegion > 0))
                            {
                                SayTo(btPlayer, "Sorry, you haven't set any house bind point yet.");
                                return false;
                            }

                            // Check if the house at the player's house bind location still exists
                            ArrayList houses = (ArrayList)HouseMgr.GetHousesCloseToSpot(
                                (ushort)btPlayer.BindHouseRegion,
                                btPlayer.BindHouseXpos, btPlayer.BindHouseYpos, 700);
                            if (houses.Count == 0)
                            {
                                SayTo(btPlayer,
                                    "I'm afraid I can't teleport you to your hearth since the house at your " +
                                    "house bind location has been torn down.");
                                return false;
                            }

                            // Check if the house at the player's house bind location contains a bind stone
                            House targetHouse = (House)houses[0];
                            if (targetHouse != null)
                            {
                                IDictionary<uint, DbHouseHookPointItem>
                                    hookpointItems = targetHouse.HousepointItems;
                                Boolean hasBindstone = false;

                                foreach (KeyValuePair<uint, DbHouseHookPointItem> targetHouseItem in hookpointItems)
                                {
                                    if (((GameObject)targetHouseItem.Value.GameObject).GetName(0, false).ToLower()
                                        .EndsWith("bindstone"))
                                    {
                                        hasBindstone = true;
                                        break;
                                    }
                                }

                                if (!hasBindstone)
                                {
                                    SayTo(btPlayer,
                                        "I'm sorry to tell that the bindstone of your current house bind location " +
                                        "has been removed, so I'm not able to teleport you there.");
                                    return false;
                                }
                            }

                            // Check if the player has the permission to bind at the house bind stone
                            if (targetHouse != null && !targetHouse.CanBindInHouse(btPlayer))
                            {
                                SayTo(btPlayer,
                                    "You're no longer allowed to bind at the house bindstone you've previously " +
                                    "chosen, hence I'm not allowed to teleport you there.");
                                return false;
                            }

                            DbTeleport teleportH = new DbTeleport()
                            {
                                TeleportID = "hearth",
                                Realm = (int)DestinationRealm,
                                RegionID = btPlayer.BindHouseRegion,
                                X = btPlayer.BindHouseXpos,
                                Y = btPlayer.BindHouseYpos,
                                Z = btPlayer.BindHouseZpos,
                                Heading = btPlayer.BindHouseHeading
                            };
                            if (IsTeleporterUnlocked(teleportH, btPlayer))
                            {
                                OnDestinationPicked(btPlayer, teleportH);
                            }
                            return true;
                    }
                    break;

                case eRealm.Midgard:
                    switch (text)
                    {
                        case "Housing":
                            if (housingUnlocked)
                            {
                                btPlayer.Out.SendMessage(jordUnlocked
                                        ? "[Entrance]\nThe welcoming entryway to the housing districts in Midgard.\n[Personal House]\nA private retreat with the essence of Norse craftsmanship.\n[Guild House]\nA meeting place for the most honored guilds.\n[Hearth]\nA sacred Bindstone, anchoring you to your chosen home."
                                        : "The Jordheim teleport location is currently locked. Would you like to port to [Jordheim] to activate this location?",
                                    eChatType.CT_System, eChatLoc.CL_PopupWindow);
                            }
                            break;
                        case "battlegrounds":
                            if (btPlayer.Client.Account.PrivLevel <= 1)
                                break;
                            if (btPlayer.Level is >= 10 and <= 35 || btPlayer.Client.Account.PrivLevel > 1)
                            {
                                DbTeleport teleport = new DbTeleport()
                                {
                                    TeleportID = "Thidranki",
                                    Realm = (int)eRealm.Midgard,
                                    RegionID = 238,
                                    X = 570761,
                                    Y = 605899,
                                    Z = 5760,
                                    Heading = 649
                                };
                                OnDestinationPicked(btPlayer, teleport);
                            }
                            else if (btPlayer.Level < 10)
                            {
                                SayTo(btPlayer,
                                    "Greetings, " + btPlayer.Name +
                                    ", please come back when you are strong enough to help your realm in the battlegrounds.");
                                return true;
                            }
                            else if (btPlayer.Level > 35)
                            {
                                SayTo(player,
                                    "Greetings, " + btPlayer.Name +
                                    ", there are other missions for experienced warriors in Old Frontiers, we need everyone to fight for glory.");
                                return true;
                            }
                            break;
                        case "Entrance":
                            text = text.ToLower();
                            break;
                        case "Personal House":
                            House houseP = HouseMgr.GetHouseByPlayer(btPlayer);

                            if (houseP == null)
                            {
                                text = "entrance"; // Fall through, port to housing entrance.
                            }
                            else
                            {
                                IGameLocation location = houseP.OutdoorJumpPoint;
                                DbTeleport teleport = new DbTeleport()
                                {
                                    TeleportID = "personal",
                                    Realm = (int)DestinationRealm,
                                    RegionID = location.RegionID,
                                    X = location.X,
                                    Y = location.Y,
                                    Z = location.Z,
                                    Heading = location.Heading
                                };
                                if (IsTeleporterUnlocked(teleport, btPlayer))
                                {
                                    OnDestinationPicked(btPlayer, teleport);
                                }
                                return true;
                            }
                            break;
                        case "Guild House":
                            House house = HouseMgr.GetGuildHouseByPlayer(btPlayer);

                            if (house == null)
                            {
                                string guildName = btPlayer.Guild?.Name ?? "your guild";
                                SayTo(btPlayer, $"I'm sorry but {guildName} doesn't own a Guild House.");
                                return false;
                            }
                            else
                            {
                                IGameLocation location = house.OutdoorJumpPoint;
                                DbTeleport teleport = new DbTeleport()
                                {
                                    TeleportID = "guild",
                                    Realm = (int)DestinationRealm,
                                    RegionID = location.RegionID,
                                    X = location.X,
                                    Y = location.Y,
                                    Z = location.Z,
                                    Heading = location.Heading
                                };
                                if (IsTeleporterUnlocked(teleport, btPlayer))
                                {
                                    OnDestinationPicked(btPlayer, teleport);
                                }
                                return true;
                            }
                            break;
                        case "Hearth":
                            // Check if player has set a house bind
                            if (!(btPlayer.BindHouseRegion > 0))
                            {
                                SayTo(player, "Sorry, you haven't set any house bind point yet.");
                                return false;
                            }

                            // Check if the house at the player's house bind location still exists
                            ArrayList houses = (ArrayList)HouseMgr.GetHousesCloseToSpot(
                                (ushort)btPlayer.BindHouseRegion,
                                btPlayer.BindHouseXpos, btPlayer.BindHouseYpos, 700);
                            if (houses.Count == 0)
                            {
                                SayTo(player,
                                    "I'm afraid I can't teleport you to your hearth since the house at your " +
                                    "house bind location has been torn down.");
                                return false;
                            }

                            // Check if the house at the player's house bind location contains a bind stone
                            House targetHouse = (House)houses[0];
                            if (targetHouse != null)
                            {
                                IDictionary<uint, DbHouseHookPointItem>
                                    hookpointItems = targetHouse.HousepointItems;
                                Boolean hasBindstone = false;

                                foreach (KeyValuePair<uint, DbHouseHookPointItem> targetHouseItem in hookpointItems)
                                {
                                    if (((GameObject)targetHouseItem.Value.GameObject).GetName(0, false).ToLower()
                                        .EndsWith("bindstone"))
                                    {
                                        hasBindstone = true;
                                        break;
                                    }
                                }

                                if (!hasBindstone)
                                {
                                    SayTo(btPlayer,
                                        "I'm sorry to tell that the bindstone of your current house bind location " +
                                        "has been removed, so I'm not able to teleport you there.");
                                    return false;
                                }
                            }

                            // Check if the player has the permission to bind at the house bind stone
                            if (targetHouse != null && !targetHouse.CanBindInHouse(btPlayer))
                            {
                                SayTo(btPlayer,
                                    "You're no longer allowed to bind at the house bindstone you've previously " +
                                    "chosen, hence I'm not allowed to teleport you there.");
                                return false;
                            }

                            DbTeleport teleportH = new DbTeleport()
                            {
                                TeleportID = "hearth",
                                Realm = (int)DestinationRealm,
                                RegionID = btPlayer.BindHouseRegion,
                                X = btPlayer.BindHouseXpos,
                                Y = btPlayer.BindHouseYpos,
                                Z = btPlayer.BindHouseZpos,
                                Heading = btPlayer.BindHouseHeading
                            };
                            if (IsTeleporterUnlocked(teleportH, btPlayer))
                            {
                                OnDestinationPicked(btPlayer, teleportH);
                            }
                            return true;
                    }
                    break;

                case eRealm.Hibernia:
                    switch (text)
                    {
                        case "Housing":
                            if (housingUnlocked)
                            {
                                btPlayer.Out.SendMessage(
                                    tnnUnlocked
                                        ? "[Entrance]\nThe welcoming entryway to the housing districts, connecting adventurers to their personal and guild spaces.\n[Personal House]\nA retreat harmonized with nature's beauty.\n[Guild House]\nA meeting place for Hibernian guilds.\n[Hearth]\nA sacred Bindstone, anchoring you to your chosen home."
                                        : "The Tir na Nog teleport location is currently locked. Would you like to port to [Tir na Nog] to activate this location?",
                                    eChatType.CT_System, eChatLoc.CL_PopupWindow);
                            }
                            break;
                        case "battlegrounds":
                            if (btPlayer.Client.Account.PrivLevel <= 1)
                                break;
                            if (btPlayer.Level is >= 10 and <= 35 || btPlayer.Client.Account.PrivLevel > 1)
                            {
                                DbTeleport teleport = new DbTeleport()
                                {
                                    TeleportID = "Thidranki",
                                    Realm = (int)eRealm.Hibernia,
                                    RegionID = 238,
                                    X = 533604,
                                    Y = 599349,
                                    Z = 5808,
                                    Heading = 3530
                                };
                                OnDestinationPicked(btPlayer, teleport);
                            }
                            else if (btPlayer.Level < 10)
                            {
                                SayTo(btPlayer,
                                    "Greetings, " + btPlayer.Name +
                                    ", please come back when you are strong enough to help your realm in the battlegrounds.");
                                return true;
                            }
                            else if (btPlayer.Level > 35)
                            {
                                SayTo(btPlayer,
                                    "Greetings, " + btPlayer.Name +
                                    ", there are other missions for experienced guardians in Old Frontiers, we need everyone to fight for glory.");
                                return true;
                            }
                            break;
                        case "Entrance":
                            text = text.ToLower();
                            break;
                        case "Personal House":
                            House houseP = HouseMgr.GetHouseByPlayer(btPlayer);

                            if (houseP == null)
                            {
                                text = "entrance"; // Fall through, port to housing entrance.
                            }
                            else
                            {
                                IGameLocation location = houseP.OutdoorJumpPoint;
                                DbTeleport teleport = new DbTeleport()
                                {
                                    TeleportID = "personal",
                                    Realm = (int)DestinationRealm,
                                    RegionID = location.RegionID,
                                    X = location.X,
                                    Y = location.Y,
                                    Z = location.Z,
                                    Heading = location.Heading
                                };
                                if (IsTeleporterUnlocked(teleport, btPlayer))
                                {
                                    OnDestinationPicked(btPlayer, teleport);
                                }
                                return true;
                            }
                            break;
                        case "Guild House":
                            House house = HouseMgr.GetGuildHouseByPlayer(btPlayer);

                            if (house == null)
                            {
                                string guildName = btPlayer.Guild?.Name ?? "your guild";
                                SayTo(btPlayer, $"I'm sorry but {guildName} doesn't own a Guild House.");
                                return false;
                            }
                            else
                            {
                                IGameLocation location = house.OutdoorJumpPoint;
                                DbTeleport teleport = new DbTeleport()
                                {
                                    TeleportID = "guild",
                                    Realm = (int)DestinationRealm,
                                    RegionID = location.RegionID,
                                    X = location.X,
                                    Y = location.Y,
                                    Z = location.Z,
                                    Heading = location.Heading
                                };
                                if (IsTeleporterUnlocked(teleport, btPlayer))
                                {
                                    OnDestinationPicked(btPlayer, teleport);
                                }
                                return true;
                            }
                            break;
                        case "Hearth":
                            // Check if player has set a house bind
                            if (!(btPlayer.BindHouseRegion > 0))
                            {
                                SayTo(btPlayer, "Sorry, you haven't set any house bind point yet.");
                                return false;
                            }

                            // Check if the house at the player's house bind location still exists
                            ArrayList houses = (ArrayList)HouseMgr.GetHousesCloseToSpot(
                                (ushort)btPlayer.BindHouseRegion,
                                btPlayer.BindHouseXpos, btPlayer.BindHouseYpos, 700);
                            if (houses.Count == 0)
                            {
                                SayTo(btPlayer,
                                    "I'm afraid I can't teleport you to your hearth since the house at your " +
                                    "house bind location has been torn down.");
                                return false;
                            }

                            // Check if the house at the player's house bind location contains a bind stone
                            House targetHouse = (House)houses[0];
                            if (targetHouse != null)
                            {
                                IDictionary<uint, DbHouseHookPointItem>
                                    hookpointItems = targetHouse.HousepointItems;
                                Boolean hasBindstone = false;

                                foreach (KeyValuePair<uint, DbHouseHookPointItem> targetHouseItem in hookpointItems)
                                {
                                    if (((GameObject)targetHouseItem.Value.GameObject).GetName(0, false).ToLower()
                                        .EndsWith("bindstone"))
                                    {
                                        hasBindstone = true;
                                        break;
                                    }
                                }

                                if (!hasBindstone)
                                {
                                    SayTo(btPlayer,
                                        "I'm sorry to tell that the bindstone of your current house bind location " +
                                        "has been removed, so I'm not able to teleport you there.");
                                    return false;
                                }
                            }

                            // Check if the player has the permission to bind at the house bind stone
                            if (targetHouse != null && !targetHouse.CanBindInHouse(btPlayer))
                            {
                                SayTo(btPlayer,
                                    "You're no longer allowed to bind at the house bindstone you've previously " +
                                    "chosen, hence I'm not allowed to teleport you there.");
                                return false;
                            }

                            DbTeleport teleportH = new DbTeleport()
                            {
                                TeleportID = "hearth",
                                Realm = (int)DestinationRealm,
                                RegionID = btPlayer.BindHouseRegion,
                                X = btPlayer.BindHouseXpos,
                                Y = btPlayer.BindHouseYpos,
                                Z = btPlayer.BindHouseZpos,
                                Heading = btPlayer.BindHouseHeading
                            };
                            if (IsTeleporterUnlocked(teleportH, btPlayer))
                            {
                                OnDestinationPicked(btPlayer, teleportH);
                            }
                            return true;
                    }
                    break;

                default:
                    throw new ArgumentOutOfRangeException();
            }

            DbTeleport port = WorldMgr.GetTeleportLocation(DestinationRealm, String.Format("{0}:{1}", Type, text));
            if (port != null && IsTeleporterUnlocked(port, btPlayer))
            {
                if (port.RegionID == 0 && port.X == 0 && port.Y == 0 && port.Z == 0)
                {
                    OnSubSelectionPicked(btPlayer, port);
                }
                else
                {
                    OnDestinationPicked(btPlayer, port);
                }

                return false;
            }

            return true;
        }

        private bool IsTeleporterUnlocked(DbTeleport port, BTPlayer player)
        {
            var housingUnlocked = unLock.TryGetValue("Housing", out var housingTeleporter)
                                  && housingTeleporter.Any(npc => player.ExploreList.Contains(npc.InternalID));
            var tnnUnlocked = unLock.TryGetValue("Tir na Nog", out var tnnTeleporter)
                              && tnnTeleporter.Any(npc => player.ExploreList.Contains(npc.InternalID));
            var camelotUnlocked = unLock.TryGetValue("Camelot", out var camelotTeleporter)
                                  && camelotTeleporter.Any(npc => player.ExploreList.Contains(npc.InternalID));
            var jordUnlocked = unLock.TryGetValue("Jordheim", out var jordTeleporter)
                               && jordTeleporter.Any(npc => player.ExploreList.Contains(npc.InternalID));
            var coreLocationsUnlocked = tnnUnlocked || camelotUnlocked || jordUnlocked;
            
            if (!ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER)
            {
                return true;
            }
            
            switch (port.TeleportID.Trim().ToLower())
            {
                case "thidranki":
                    if (!(player.Level is >= 10 and <= 35 && player.Client.Account.PrivLevel > 1))
                    {
                        SayTo(player, "You are not allowed to teleport to Thidranki.");
                        return false; 
                    }
                    return true;
                case "entrance":
                    if (!coreLocationsUnlocked && !housingUnlocked) return false;
                    return true;
                case "guild":
                    if (!housingUnlocked || !coreLocationsUnlocked || HouseMgr.GetGuildHouseByPlayer(player) == null)
                    {
                        SayTo(player, "You are not allowed to teleport to your guild house. You have to unlock your housing and capital city teleport locations.");
                        return false;
                    }
                    return true;
                case "personal":
                    if (!housingUnlocked && !coreLocationsUnlocked && HouseMgr.GetHouseByPlayer(player) != null)
                    {
                        SayTo(player, "You are not allowed to teleport to your personal house. You have to unlock your housing and capital city teleport locations.");
                        return false;
                    }
                    return true;
                case "hearth":
                    if (!housingUnlocked && !coreLocationsUnlocked && player.BindHouseRegion <= 0)
                    {
                        SayTo(player, "You are not allowed to teleport to your hearth bindstone. You have to unlock your housing and capital city teleport locations.");
                    }
                    return true;
                
                default:
                    break;
            }
            
            return unLock.TryGetValue(port.TeleportID, out var teleporters)
                   && teleporters.Any(npc => player.ExploreList.Contains(npc.InternalID));
        }

        /// <summary>
        /// Player has picked a destination.
        /// Override if you need the teleporter to say something to the player
        /// before porting him.
        /// </summary>
        /// <param name="player"></param>
        /// <param name="destination"></param>
       protected virtual void OnDestinationPicked(GamePlayer player, DbTeleport destination)
        {
            Region region = WorldMgr.GetRegion((ushort) destination.RegionID);
            var btPlayer = player as BTPlayer;
            if (btPlayer == null)
                return;
            
            if (region == null || region.IsDisabled)
            {
                btPlayer.Out.SendMessage("This destination is not available.", eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
                return;
            }
            
            if(!CheckMoney(btPlayer, destination))
                return;
            
            var message = $"{Name} says, \"I'm now teleporting you to {destination.TeleportID}.\"";
            
            btPlayer.Out.SendMessage(message, eChatType.CT_Say, eChatLoc.CL_ChatWindow);
            
            OnTeleportSpell(btPlayer, destination);
        }

        
        
        private bool CheckMoney(BTPlayer player, DbTeleport destination)
        {
            var teleportPrice = GetSilverCostForLocation(player, destination.TeleportID);
            
            Console.WriteLine($"Teleport price for {destination.TeleportID} is {teleportPrice*100} | Player has {player.GetCurrentMoney()} gold.");
            if (player.GetCurrentMoney() < teleportPrice*100)
            {
                player.Out.SendMessage("You don't have enough money to teleport.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
            
            return true;
        }

        public static int GetSilverCostForLocation(BTPlayer player, string location)
        {
            if (IsMainCity(location))
            {
                // Check if first time teleport has been used
                string key = $"FirstFreeTeleport_{location}";

                // Check permanent storage first (ExploreList), then temp properties
                bool hasUsedFirstFree = player.ExploreList.Contains(key) ||
                                       player.TempProperties.GetProperty<bool>(key, false);

                if (!hasUsedFirstFree)
                    return 0; // First time is free
                else
                    return 1; // Normal price for main cities after first time
            }
            if (IsPrimaryBorderKeep(location) || IsMainTown(location))
                return player.Level;
            return player.Level * 2;
        }

        private static bool IsMainCity(string location)
        {
            return location.Equals("Tir na Nog") || location.Equals("Jordheim") || location.Equals("Camelot");
        }
        
        private static bool IsPrimaryBorderKeep(string location)
        {
            return location.Equals("Castle Sauvage") || location.Equals("Svasud Faste") || location.Equals("Druim Ligen");
        }
        
        private static bool IsMainTown(string location)
        {
            return location.Equals("Cotswold") || location.Equals("Mag Mell") || location.Equals("Mularn");
        }

        /// <summary>
        /// Player has picked a subselection.
        /// Override to pass teleport options on to the player.
        /// </summary>
        /// <param name="player"></param>
        /// <param name="subSelection"></param>
        protected virtual void OnSubSelectionPicked(GamePlayer player, DbTeleport subSelection)
        {
        }

        /// <summary>
        /// Teleport the player to the designated coordinates using the
        /// portal spell.
        /// </summary>
        /// <param name="player"></param>
        /// <param name="destination"></param>
        protected virtual void OnTeleportSpell(GamePlayer player, DbTeleport destination)
        {
            SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells);
            List<Spell> spellList = SkillBase.GetSpellList(GlobalSpellsLines.Mob_Spells);
            Spell spell = SkillBase.GetSpellByID(5999); // UniPortal spell.

            if (spell != null)
            {
                UniPortal portalHandler = new UniPortal(this, spell, spellLine, destination);
                portalHandler.StartSpell(player);
                if (player is BTPlayer btp)
                {
                    if (IsMainCity(destination.TeleportID))
                    {
                        // Check if this is the first time teleporting to this main city
                        if (!HasUsedFirstFreeTeleport(btp, destination.TeleportID))
                        {
                            MarkFirstFreeTeleportUsed(btp, destination.TeleportID);
                            btp.Out.SendMessage("You used your first free teleport to this main city!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                        else
                        {
                            // Charge normal price for subsequent visits
                            player.RemoveMoney(100); // 1 silver = 100 copper
                            player.Out.SendMessage($"You have been charged 1 silver for the teleport.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    else
                    {
                        var teleportPrice = GetSilverCostForLocation(btp, destination.TeleportID);
                        player.RemoveMoney(teleportPrice * 100);
                        player.Out.SendMessage($"You have been charged {teleportPrice} silver for the teleport.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }
               
                return;
            }

            // Spell not found in the database, fall back on default procedure.

            if (player.Client.Account.PrivLevel > 1)
                player.Out.SendMessage("Uni-Portal spell not found.",
                    eChatType.CT_Skill, eChatLoc.CL_SystemWindow);

            this.OnTeleport(player, destination);
        }

        /// <summary>
        /// Teleport the player to the designated coordinates. 
        /// </summary>
        /// <param name="player"></param>
        /// <param name="destination"></param>
        protected virtual void OnTeleport(GamePlayer player, DbTeleport destination)
        {
            if (player.InCombat == false && GameRelic.IsPlayerCarryingRelic(player) == false)
            {
                player.LeaveHouse();
                GameLocation currentLocation =
                    new GameLocation("TeleportStart", player.CurrentRegionID, player.X, player.Y, player.Z);
                player.MoveTo((ushort) destination.RegionID, destination.X, destination.Y, destination.Z,
                    (ushort) destination.Heading);
                GameServer.ServerRules.OnPlayerTeleport(player, currentLocation, destination);
            }
        }

        /// <summary>
        /// Checks if player has used the first free teleport to a main city
        /// </summary>
        private bool HasUsedFirstFreeTeleport(BTPlayer player, string cityName)
        {
            string key = $"FirstFreeTeleport_{cityName}";

            // Check if it's in the explore list (permanent storage)
            if (player.ExploreList.Contains(key))
                return true;

            // Fallback to TempProperties for current session
            return player.TempProperties.GetProperty<bool>(key, false);
        }

        /// <summary>
        /// Marks that the player has used their first free teleport to a main city
        /// </summary>
        private void MarkFirstFreeTeleportUsed(BTPlayer player, string cityName)
        {
            string key = $"FirstFreeTeleport_{cityName}";
            
            // Save to database using the existing unlock system
            DBPlayerExplored dbEntity = new DBPlayerExplored()
            {
                PlayerID = player.DBCharacter.ObjectId,
                EntityID = key,
                Type = "first_free_teleport",
                Date = DateTime.Now,
                Dirty = true
            };
            
            if (GameServer.Database != null)
            {
                GameServer.Database.AddObject(dbEntity);
                player.ExploreList.Add(key);
            }
            
            // Also set TempProperty for current session
            player.TempProperties.SetProperty(key, true);
        }

        /// <summary>
        /// Returns formatted cost string for display in teleport list
        /// </summary>
        private static string GetFormattedCost(BTPlayer player, string location)
        {
            var cost = GetSilverCostForLocation(player, location);
            if (cost == 0 && IsMainCity(location))
            {
                string key = $"FirstFreeTeleport_{location}";
                // Check permanent storage first, then temp properties
                if (!player.ExploreList.Contains(key) && !player.TempProperties.GetProperty<bool>(key, false))
                    return "free";
            }
            return $"{cost}s";
        }
    }
}
