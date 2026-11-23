using System;
using System.Collections;
using System.Text;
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
        private static readonly IReadOnlyList<string> _freeAlbionLocations = new[]
        {
            "Castle Sauvage", "Snowdonia Fortress", "Camelot"
        };

        private static readonly IReadOnlyList<string> _freeMidgardLocations = new[]
        {
            "Svasud Faste", "Vindsaul Faste", "Jordheim"
        };

        private static readonly IReadOnlyList<string> _freeHiberniaLocations = new[]
        {
            "Druim Ligen", "Druim Cain", "Tir na Nog"
        };

        private static readonly IReadOnlyList<string> _unlockableAlbionLocations = new[]
        {
            "Avalon Marsh", "Cotswold Village", "Ludlow Village",
            "Humberton", "Prydwen Keep", "West Downs", "Caer Ulfwych", "Campacorentin Station", "Adribard's Retreat", "Caer Witrin",
            "Cornwall Station", "Swanton Keep", "Yarley's Farm", "Llyn Barfog Encampment"
        };

        private static readonly IReadOnlyList<string> _unlockableMidgardLocations = new[]
        {
            "Nalliten", "Mularn", "Haggerfel", "Vasudheim", "Fort Veldon",
            "Audliten", "Huginfel", "Fort Atla", "Galplen", "Gna Faste", "Raumarik Encampment", "West Skona", "Vanern Swamp Encampment"
        };

        private static readonly IReadOnlyList<string> _unlockableHiberniaLocations = new[]
        {
            "Shannon Estuary",
            "Mag Mell", "Ardee", "Howth", "Connla",
            "Mardagh", "Ardagh", "Tir na mBeo", "Basar",
            "Brynach", "Cursed Forest Encampment", "Innis Carthaig", "Culraid", "Tir Urphost",
            "Siopa"
        };

        private static readonly List<string> albLocationsToCheck = _freeAlbionLocations.Concat(_unlockableAlbionLocations).Append("Housing").ToList();
        private static readonly List<string> midLocationsToCheck = _freeMidgardLocations.Concat(_unlockableMidgardLocations).Append("Housing").ToList();
        private static readonly List<string> hibLocationsToCheck = _freeHiberniaLocations.Concat(_unlockableHiberniaLocations).Append("Housing").ToList();

        private static readonly IReadOnlyList<string> _priorityAlbionLocations = new[]
        {
            "Castle Sauvage", "Snowdonia Fortress", "Camelot", "Cotswold Village"
        };

        private static readonly IReadOnlyList<string> _priorityMidgardLocations = new[]
        {
            "Svasud Faste", "Vindsaul Faste", "Jordheim", "Mularn"
        };

        private static readonly IReadOnlyList<string> _priorityHiberniaLocations = new[]
        {
            "Druim Ligen", "Druim Cain", "Tir na Nog", "Mag Mell"
        };

        private static readonly ConcurrentDictionary<string, HashSet<UnlockTeleporter>> unLock
            = new();

        public static IReadOnlyList<string> GetFreeLocations(eRealm realm) => realm switch
        {
            eRealm.Albion => _freeAlbionLocations,
            eRealm.Midgard => _freeMidgardLocations,
            eRealm.Hibernia => _freeHiberniaLocations,
            _ => Array.Empty<string>()
        };

        public static IReadOnlyList<string> GetUnlockableLocations(eRealm realm) => realm switch
        {
            eRealm.Albion => _unlockableAlbionLocations,
            eRealm.Midgard => _unlockableMidgardLocations,
            eRealm.Hibernia => _unlockableHiberniaLocations,
            _ => Array.Empty<string>()
        };

        internal static bool IsFreeLocation(eRealm realm, string location)
        {
            if (string.IsNullOrEmpty(location))
                return false;

            IReadOnlyList<string> freeLocations = GetFreeLocations(realm);
            for (int i = 0; i < freeLocations.Count; i++)
            {
                if (string.Equals(freeLocations[i], location, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        internal static List<string> OrderLocationsForDisplay(eRealm realm, IEnumerable<string> locations)
        {
            var sortedLocations = new List<string>();
            var seenLocations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool housingIncluded = false;

            if (locations != null)
            {
                foreach (string location in locations)
                {
                    if (string.IsNullOrEmpty(location))
                        continue;

                    if (string.Equals(location, "Housing", StringComparison.OrdinalIgnoreCase))
                    {
                        housingIncluded = true;
                        continue;
                    }

                    if (seenLocations.Add(location))
                        sortedLocations.Add(location);
                }
            }

            sortedLocations.Sort(StringComparer.OrdinalIgnoreCase);

            IReadOnlyList<string> priorityLocations = realm switch
            {
                eRealm.Albion => _priorityAlbionLocations,
                eRealm.Midgard => _priorityMidgardLocations,
                eRealm.Hibernia => _priorityHiberniaLocations,
                _ => Array.Empty<string>()
            };

            var orderedLocations = new List<string>(sortedLocations.Count + (housingIncluded ? 1 : 0));

            for (int priorityIndex = 0; priorityIndex < priorityLocations.Count; priorityIndex++)
            {
                for (int locationIndex = 0; locationIndex < sortedLocations.Count; locationIndex++)
                {
                    if (string.Equals(priorityLocations[priorityIndex], sortedLocations[locationIndex], StringComparison.OrdinalIgnoreCase))
                    {
                        orderedLocations.Add(sortedLocations[locationIndex]);
                        break;
                    }
                }
            }

            for (int locationIndex = 0; locationIndex < sortedLocations.Count; locationIndex++)
            {
                bool isPriorityLocation = false;
                for (int priorityIndex = 0; priorityIndex < priorityLocations.Count; priorityIndex++)
                {
                    if (string.Equals(priorityLocations[priorityIndex], sortedLocations[locationIndex], StringComparison.OrdinalIgnoreCase))
                    {
                        isPriorityLocation = true;
                        break;
                    }
                }

                if (!isPriorityLocation)
                    orderedLocations.Add(sortedLocations[locationIndex]);
            }

            if (housingIncluded)
                orderedLocations.Add("Housing");

            return orderedLocations;
        }

        public static bool IsLocationUnlockedByLevel(GamePlayer player, string locationName)
        {
            switch (locationName.ToLower())
            {
                case "prydwen keep":
                case "cotswold village":
                case "humberton":
                case "adribard's retreat":
                case "ludlow village":
                case "campacorentin station":
                case "mag mell":
                case "ardee":
                case "howth":
                case "connla":
                case "mularn":
                case "vasudheim":
                case "fort atla":
                case "haggerfel":
                case "galplen":
                    return player.Level >= 1;

                case "west downs":
                case "caer ulfwych":
                case "caer witrin":
                case "swanton keep":
                case "mardagh":
                case "ardagh":
                case "tir na mbeo":
                case "basar":
                case "fort veldon":
                case "audliten":
                case "gna faste":
                case "huginfel":
                    return player.Level >= 10;

                case "yarley's farm":
                case "cornwall station":
                case "llyn barfog encampment":
                case "brynach":
                case "cursed forest encampment":
                case "innis carthaig":
                case "culraid":
                case "tir urphost":
                case "west skona":
                case "vanern swamp encampment":
                case "raumarik encampment":
                    return player.Level >= 20;

                case "siopa":
                    return player.Level >= 25;

                default:
                    return true;
            }
        }

        public static List<string> GetUnlockedLocations(GamePlayer player, eRealm realm)
        {
            var free = GetFreeLocations(realm);
            var unlockable = GetUnlockableLocations(realm);
            var result = new List<string>(free);

            if (!ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER)
            {
                result.AddRange(unlockable.Where(loc => IsLocationUnlockedByLevel(player, loc)));
            }
            else if (player is BTPlayer btPlayer)
            {
                result.AddRange(unlockable.Where(loc => IsLocationUnlockedForPlayer(btPlayer, loc)));
            }

            result.Add("Housing");
            return result;
        }

        /// <summary>
        /// The type of teleporter; this is used in order to be able to handle
        /// identical TeleportIDs differently, depending on the actual teleporter.
        /// </summary>
        protected virtual string Type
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
                GuildName,
                _ => new HashSet<UnlockTeleporter> { this },
                (_, existingSet) =>
                {
                    lock (existingSet) { existingSet.Add(this); }
                    return existingSet;
                }
            );


            Level = 60;
            Size = 50;
            Flags |= GameNPC.eFlags.PEACE;

            return base.AddToWorld();
        }

        public override bool RemoveFromWorld()
        {
            if (unLock.TryGetValue(GuildName, out var set))
            {
                lock (set)
                {
                    set.Remove(this);
                    if (set.Count == 0)
                        unLock.TryRemove(GuildName, out _);
                }
            }
            return base.RemoveFromWorld();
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
            UnlockTeleportLocation(player, npc, true);
        }

        private static void UnlockTeleportLocation(BTPlayer player, UnlockTeleporter npc, bool sendMessage)
        {
            if (player == null || npc == null || GameServer.Database == null)
                return;

            if (player.ExploreList.Contains(npc.InternalID))
                return;

            if (!ExplorationProgressService.MarkExplored(player, npc.InternalID, "teleport"))
                return;

            if (sendMessage)
            {
                player.Out.SendMessage(
                    $"You have unlocked {npc.GuildName} teleport location.",
                    PacketHandler.eChatType.CT_ScreenCenter,
                    PacketHandler.eChatLoc.CL_SystemWindow);
            }
        }

        private static bool IsLocationUnlocked(BTPlayer player, string locationName)
        {
            if (player == null || string.IsNullOrEmpty(locationName))
                return false;

            if (IsLocationUnlockedByDefault(player, locationName))
                return true;

            return unLock.TryGetValue(locationName, out var teleporters)
                   && teleporters.Any(npc => player.ExploreList.Contains(npc.InternalID));
        }

        public static bool IsLocationUnlockedByDefault(GamePlayer player, string locationName)
        {
            if (player == null || string.IsNullOrEmpty(locationName))
                return false;

            switch (player.Realm)
            {
                case eRealm.Albion:
                    switch (locationName)
                    {
                        case "Camelot":
                        case "Housing":
                            return player.Level >= 1;
                        case "Castle Sauvage":
                        case "Snowdonia Fortress":
                            return player.Level >= 10;
                    }
                    break;
                case eRealm.Midgard:
                    switch (locationName)
                    {
                        case "Jordheim":
                        case "Housing":
                            return player.Level >= 1;
                        case "Svasud Faste":
                        case "Vindsaul Faste":
                            return player.Level >= 10;
                    }
                    break;
                case eRealm.Hibernia:
                    switch (locationName)
                    {
                        case "Tir na Nog":
                        case "Housing":
                            return player.Level >= 1;
                        case "Druim Ligen":
                        case "Druim Cain":
                            return player.Level >= 10;
                    }
                    break;
            }

            return false;
        }

        public static bool IsLocationUnlockedForPlayer(BTPlayer player, string locationName)
        {
            if (player == null || string.IsNullOrEmpty(locationName))
                return false;

            if (IsLocationUnlockedByDefault(player, locationName))
                return true;

            return unLock.TryGetValue(locationName, out var teleporters)
                   && teleporters.Any(npc => player.ExploreList.Contains(npc.InternalID));
        }

        private static bool UnlockTeleportGroup(BTPlayer player, string locationName, bool sendMessage)
        {
            if (player == null || string.IsNullOrEmpty(locationName))
                return false;

            bool unlockedAny = false;

            if (unLock.TryGetValue(locationName, out var linkedTeleporters))
            {
                lock (linkedTeleporters)
                {
                    foreach (UnlockTeleporter teleporter in linkedTeleporters)
                    {
                        if (teleporter == null)
                            continue;

                        bool wasUnlocked = player.ExploreList.Contains(teleporter.InternalID);
                        UnlockTeleportLocation(player, teleporter, false);
                        if (!wasUnlocked)
                            unlockedAny = true;
                    }
                }
            }

            if (unlockedAny && sendMessage)
            {
                player.Out.SendMessage(
                    $"You have unlocked {locationName} teleport location.",
                    PacketHandler.eChatType.CT_ScreenCenter,
                    PacketHandler.eChatLoc.CL_SystemWindow);
            }

            return unlockedAny;
        }

        public static void UnlockNearestStartupLocation(BTPlayer player, int maxDistance, bool sendMessage = false)
        {
            if (player == null || player.Realm == eRealm.None)
                return;

            if (!ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER)
                return;

            UnlockTeleporter nearest = null;
            int nearestDistance = int.MaxValue;

            foreach (var entry in unLock)
            {
                var set = entry.Value;
                lock (set)
                {
                    foreach (UnlockTeleporter teleporter in set)
                    {
                        if (teleporter == null || teleporter.CurrentRegionID != player.CurrentRegionID || teleporter.Realm != player.Realm)
                            continue;

                        int distance = player.GetDistanceTo(teleporter);
                        if (distance > maxDistance || distance >= nearestDistance)
                            continue;

                        nearest = teleporter;
                        nearestDistance = distance;
                    }
                }
            }

            if (nearest == null)
                return;

            if (!UnlockTeleportGroup(player, nearest.GuildName, sendMessage))
            {
                bool wasUnlocked = player.ExploreList.Contains(nearest.InternalID);
                UnlockTeleportLocation(player, nearest, false);
                if (!wasUnlocked && sendMessage)
                {
                    player.Out.SendMessage(
                        $"You have unlocked {nearest.GuildName} teleport location.",
                        PacketHandler.eChatType.CT_ScreenCenter,
                        PacketHandler.eChatLoc.CL_SystemWindow);
                }
            }
        }

        public static void TryUnlockInitialTeleporter(BTPlayer player)
        {
            if (player?.ExploreList == null || player.Client?.Account == null)
                return;

            if (!ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER)
                return;

            if (player.Client.Account.PrivLevel != 1)
                return;

            if (HasUnlockedRealmTeleporter(player))
                return;

            UnlockTeleporter nearestTeleporter = null;
            int nearestDistance = int.MaxValue;

            foreach (var teleporter in GetRealmTeleporters(player.Realm))
            {
                if (teleporter == null || string.IsNullOrEmpty(teleporter.InternalID))
                    continue;

                if (teleporter.CurrentRegionID != player.CurrentRegionID)
                    continue;

                int distance = teleporter.GetDistanceTo(player);
                if (distance > 1500 || distance >= nearestDistance)
                    continue;

                nearestTeleporter = teleporter;
                nearestDistance = distance;
            }

            nearestTeleporter?.dbAddTeleportLocation(player, nearestTeleporter);
        }

        private static bool HasUnlockedRealmTeleporter(BTPlayer player)
        {
            return GetRealmTeleporters(player.Realm).Any(teleporter =>
                teleporter != null &&
                !string.IsNullOrEmpty(teleporter.InternalID) &&
                player.ExploreList.Contains(teleporter.InternalID));
        }

        internal static IEnumerable<UnlockTeleporter> GetRealmTeleporters(eRealm realm)
        {
            foreach (var set in unLock.Values)
            {
                UnlockTeleporter[] snapshot;
                lock (set)
                {
                    snapshot = set.ToArray();
                }

                foreach (var teleporter in snapshot)
                {
                    if (teleporter?.Realm == realm)
                        yield return teleporter;
                }
            }
        }

        internal static string GetLocationDescription(string location)
        {
            return location switch
            {
                // Housing entries — just the clickable link, no nag text (handled in WhisperReceive)
                "Housing" => "[Housing]",

                //alb
                "Castle Sauvage"           => "[Castle Sauvage] in Camelot Hills",
                "Snowdonia Fortress"       => "[Snowdonia Fortress] in Snowdonia",
                "Camelot"                  => "[Camelot] our glorious capital",
                "Cotswold Village"         => "[Cotswold Village] in Camelot Hills",
                "Prydwen Keep"             => "[Prydwen Keep] in Camelot Hills",
                "Ludlow Village"           => "[Ludlow Village] in Black Mountains South",
                "Humberton"                => "[Humberton] in Black Mountains South",
                "Adribard's Retreat"       => "[Adribard's Retreat] in Avalon Marsh",
                "Campacorentin Station"    => "[Campacorentin Station] in Campacorentin Forest",
                "Swanton Keep"             => "[Swanton Keep] in Black Mountains North",
                "West Downs"               => "[West Downs] in Salisbury Plains",
                "Caer Ulfwych"             => "[Caer Ulfwych] in Campacorentin Forest",
                "Avalon Marsh"             => "[Avalon Marsh] wharf",
                "Caer Witrin"              => "[Caer Witrin] in Avalon Marsh",
                "Cornwall Station"         => "[Cornwall Station] in Cornwall",
                "Yarley's Farm"            => "[Yarley's Farm] in Cornwall",
                "Llyn Barfog Encampment"   => "[Llyn Barfog Encampment] in Llyn Barfog",

                //mid
                "Svasud Faste"             => "[Svasud Faste] in Vale of Mularn",
                "Vindsaul Faste"           => "[Vindsaul Faste] in West Svealand",
                "Jordheim"                 => "[Jordheim] our glorious city",
                "Mularn"                   => "[Mularn] in Vale of Mularn",
                "Vasudheim"                => "[Vasudheim] in East Svealand",
                "Fort Atla"                => "[Fort Atla] in Gotar",
                "Galplen"                  => "[Galplen] in Myrkwood Forest",
                "Haggerfel"                 => "[Haggerfel] in Vale of Mularn",
                "Fort Veldon"              => "[Fort Veldon] in Vale of Mularn",
                "Audliten"                 => "[Audliten] in East Svealand",
                "Raumarik Encampment"      => "[Raumarik Encampment] in West Svealand",
                "Huginfel"                 => "[Huginfel] in West Svealand",
                "Nalliten"                 => "[Nalliten] in Gotar",
                "Gna Faste"                => "[Gna Faste] in Myrkwood Forest",
                "West Skona"               => "[West Skona] in Skona Ravine",
                "Vanern Swamp Encampment"  => "[Vanern Swamp Encampment] in Vanern Swamp",

                //hib
                "Druim Ligen"              => "[Druim Ligen] in Connacht",
                "Druim Cain"               => "[Druim Cain] in Valley of Bri Leith",
                "Tir na Nog"               => "[Tir na Nog] our glorious capital",
                "Mag Mell"                 => "[Mag Mell] in Lough Derg",
                "Ardee"                    => "[Ardee] in Connacht",
                "Howth"                    => "[Howth] in Silvermine Mountains",
                "Connla"                   => "[Connla] in Shannon Estuary",
                "Shannon Estuary"          => "[Shannon Estuary] watchtower",
                "Basar"                    => "[Basar] in Connacht",
                "Tir Urphost"              => "[Tir Urphost] in Cliffs of Moher",
                "Tir na mBeo"              => "[Tir na mBeo] in Lough Derg",
                "Mardagh"                  => "[Mardagh] in Lough Derg",
                "Ardagh"                   => "[Ardagh] in Silvermine Mountains",
                "Brynach"                  => "[Brynach] in Valley of Bri Leith",
                "Cursed Forest Encampment" => "[Cursed Forest Encampment] in Valley of Bri Leith",
                "Innis Carthaig"           => "[Innis Carthaig] in Lough Gur",
                "Culraid"                  => "[Culraid] in Lough Gur",
                "Siopa"                    => "[Siopa] in Bog of Cullen",

                _ => $"[{location}]"
            };
        }

        private string GetLocationDescription(string location, BTPlayer btplayer)
        {
            string description = GetLocationDescription(location);
            if (string.Equals(location, "Housing", StringComparison.OrdinalIgnoreCase))
                return description;

            return $"{description} ({GetFormattedCost(btplayer, location)})";
        }
        public override bool Interact(GamePlayer player)
        {
            if (player is not BTPlayer btplayer) return false;
            if (!base.Interact(btplayer) || GameRelic.IsPlayerCarryingRelic(btplayer)) return false;
            if (btplayer.Realm != Realm && btplayer.Client.Account.PrivLevel == 1) return false;

            TurnTo(btplayer, 10000);

            UnlockTeleportGroup(btplayer, GuildName, true);

            bool unlockSystemEnabled = ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER;

            // Apply level-gated auto-unlocks for capital and frontier NPCs
            switch (this.Realm)
            {
                case eRealm.Albion:
                    if (unlockSystemEnabled)
                    {
                        if (btplayer.Level >= 1 && !IsLocationUnlocked(btplayer, "Camelot"))
                            UnlockTeleportGroup(btplayer, "Camelot", true);
                        if (btplayer.Level >= 1 && !IsLocationUnlocked(btplayer, "Housing"))
                            UnlockTeleportGroup(btplayer, "Housing", true);
                        if (btplayer.Level >= 10 && !IsLocationUnlocked(btplayer, "Castle Sauvage"))
                            UnlockTeleportGroup(btplayer, "Castle Sauvage", true);
                        else if (btplayer.Level >= 10 && !IsLocationUnlocked(btplayer, "Snowdonia Fortress"))
                            UnlockTeleportGroup(btplayer, "Snowdonia Fortress", true);
                    }
                    break;
                case eRealm.Midgard:
                    if (unlockSystemEnabled)
                    {
                        if (btplayer.Level >= 1 && !IsLocationUnlocked(btplayer, "Jordheim"))
                            UnlockTeleportGroup(btplayer, "Jordheim", true);
                        if (btplayer.Level >= 1 && !IsLocationUnlocked(btplayer, "Housing"))
                            UnlockTeleportGroup(btplayer, "Housing", true);
                        if (btplayer.Level >= 10 && !IsLocationUnlocked(btplayer, "Svasud Faste"))
                            UnlockTeleportGroup(btplayer, "Svasud Faste", true);
                        else if (btplayer.Level >= 10 && !IsLocationUnlocked(btplayer, "Vindsaul Faste"))
                            UnlockTeleportGroup(btplayer, "Vindsaul Faste", true);
                    }
                    break;
                case eRealm.Hibernia:
                    if (unlockSystemEnabled)
                    {
                        if (btplayer.Level >= 1 && !IsLocationUnlocked(btplayer, "Tir na Nog"))
                            UnlockTeleportGroup(btplayer, "Tir na Nog", true);
                        if (btplayer.Level >= 1 && !IsLocationUnlocked(btplayer, "Housing"))
                            UnlockTeleportGroup(btplayer, "Housing", true);
                        if (btplayer.Level >= 10 && !IsLocationUnlocked(btplayer, "Druim Ligen"))
                            UnlockTeleportGroup(btplayer, "Druim Ligen", true);
                        else if (btplayer.Level >= 10 && !IsLocationUnlocked(btplayer, "Druim Cain"))
                            UnlockTeleportGroup(btplayer, "Druim Cain", true);
                    }
                    break;
            }

            // Determine the full location list for this realm
            List<string> locationsToCheck = this.Realm switch
            {
                eRealm.Albion   => albLocationsToCheck,
                eRealm.Midgard  => midLocationsToCheck,
                eRealm.Hibernia => hibLocationsToCheck,
                _               => new List<string>()
            };

            // Categorize every location into unlocked or locked
            var unlockedLocations = new List<string>();
            var lockedLocations = new List<string>();

            if (unlockSystemEnabled && btplayer.Client.Account.PrivLevel == 1)
            {
                foreach (string location in locationsToCheck)
                {
                    if (!unLock.TryGetValue(location, out var npcs)) continue;
                    if (IsLocationUnlockedForPlayer(btplayer, location))
                        unlockedLocations.Add(location);
                    else
                        lockedLocations.Add(location);
                }
            }
            else
            {
                unlockedLocations.AddRange(locationsToCheck);
            }

            // Keep locked destinations alphabetical, while available destinations use
            // the shared priority-first ordering used by InlandTeleporter.
            lockedLocations.Sort(StringComparer.OrdinalIgnoreCase);

            var orderedUnlockedLocations = OrderLocationsForDisplay(Realm, unlockedLocations);
            var nonHousingUnlocked = new List<string>();
            bool housingUnlocked = false;
            foreach (string location in orderedUnlockedLocations)
            {
                if (string.Equals(location, "Housing", StringComparison.OrdinalIgnoreCase))
                {
                    housingUnlocked = true;
                    continue;
                }

                nonHousingUnlocked.Add(location);
            }

            // Build popup message
            var sb = new StringBuilder();

            if (nonHousingUnlocked.Count > 0)
            {
                sb.AppendLine("Available Destinations:\n");

                var lines = new List<string>(nonHousingUnlocked.Count + (housingUnlocked ? 1 : 0));
                foreach (string location in nonHousingUnlocked)
                    lines.Add(GetLocationDescription(location, btplayer));

                if (housingUnlocked)
                    lines.Add(GetLocationDescription("Housing", btplayer));

                sb.Append(string.Join("\n", lines));
            }
            else
            {
                // Nothing unlocked yet — show the full list as a preview so the player knows what to explore
                sb.AppendLine("Explore the world to unlock teleport destinations!\n");
                sb.Append(string.Join("\n", lockedLocations));
            }

            if (unlockSystemEnabled && nonHousingUnlocked.Count > 0 && lockedLocations.Count > 0)
            {
                sb.AppendLine("\n\nLocked destinations:");
                sb.Append(string.Join("\n", lockedLocations));
            }

            SayTo(player, "Greetings, " + btplayer.Name + "! I am able to channel energy to transport you to distant lands.");
            btplayer.Out.SendMessage(sb.ToString(), eChatType.CT_System, eChatLoc.CL_PopupWindow);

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

            if (!ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER || btPlayer.Client.Account.PrivLevel > 1)
            {
                // Force all unlocks to true if the feature is disabled or the player is a GM/Admin
                housingUnlocked = tnnUnlocked = camelotUnlocked = jordUnlocked = true;
            }
            else
            {
                housingUnlocked = IsLocationUnlockedForPlayer(btPlayer, "Housing");
                tnnUnlocked = IsLocationUnlockedForPlayer(btPlayer, "Tir na Nog");
                camelotUnlocked = IsLocationUnlockedForPlayer(btPlayer, "Camelot");
                jordUnlocked = IsLocationUnlockedForPlayer(btPlayer, "Jordheim");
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
                                int housingCost = GetSilverCostForLocation(btPlayer, "entrance");
                                btPlayer.Out.SendMessage(camelotUnlocked
                                    ? $"[Entrance] ({housingCost}s)\nThe welcoming entryway to the housing districts, connecting adventurers to their personal and guild spaces. \n[Personal House] ({housingCost}s)\nA private retreat, customized to reflect your style and store personal belongings.\n[Guild House] ({housingCost}s)\nA shared space for guild members to meet, strategize, and strengthen bonds.\n[Hearth] ({housingCost}s)\nA sacred Bindstone, anchoring you to your chosen home."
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
                                    RegionID = OldThidranki.RegionId,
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
                            var houses = HouseMgr.GetHousesCloseToSpot(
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
                            House targetHouse = houses[0];
                            if (targetHouse != null)
                            {
                                var hookpointItems = targetHouse.HousePointItems;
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
                                int housingCost = GetSilverCostForLocation(btPlayer, "entrance");
                                btPlayer.Out.SendMessage(jordUnlocked
                                        ? $"[Entrance] ({housingCost}s)\nThe welcoming entryway to the housing districts in Midgard.\n[Personal House] ({housingCost}s)\nA private retreat with the essence of Norse craftsmanship.\n[Guild House] ({housingCost}s)\nA meeting place for the most honored guilds.\n[Hearth] ({housingCost}s)\nA sacred Bindstone, anchoring you to your chosen home."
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
                                    RegionID = OldThidranki.RegionId,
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
                            var houses = HouseMgr.GetHousesCloseToSpot(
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
                            House targetHouse = houses[0];
                            if (targetHouse != null)
                            {
                                var hookpointItems = targetHouse.HousePointItems;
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
                                int housingCost = GetSilverCostForLocation(btPlayer, "entrance");
                                btPlayer.Out.SendMessage(
                                    tnnUnlocked
                                        ? $"[Entrance] ({housingCost}s)\nThe welcoming entryway to the housing districts, connecting adventurers to their personal and guild spaces.\n[Personal House] ({housingCost}s)\nA retreat harmonized with nature's beauty.\n[Guild House] ({housingCost}s)\nA meeting place for Hibernian guilds.\n[Hearth] ({housingCost}s)\nA sacred Bindstone, anchoring you to your chosen home."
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
                                    RegionID = OldThidranki.RegionId,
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
                            var houses = HouseMgr.GetHousesCloseToSpot(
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
                            House targetHouse = houses[0];
                            if (targetHouse != null)
                            {
                                var hookpointItems = targetHouse.HousePointItems;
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

            DbTeleport port = WorldMgr.GetTeleportLocation(DestinationRealm, $"{Type}:{text}");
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
            var housingUnlocked = IsLocationUnlockedForPlayer(player, "Housing");
            var tnnUnlocked = IsLocationUnlockedForPlayer(player, "Tir na Nog");
            var camelotUnlocked = IsLocationUnlockedForPlayer(player, "Camelot");
            var jordUnlocked = IsLocationUnlockedForPlayer(player, "Jordheim");
            var coreLocationsUnlocked = tnnUnlocked || camelotUnlocked || jordUnlocked;
            
            if (!ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER || player.Client.Account.PrivLevel > 1)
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
            
            return IsLocationUnlockedForPlayer(player, port.TeleportID);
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
            if (player.Client.Account.PrivLevel > 1)
                return true;

            var teleportPrice = GetSilverCostForLocation(player, destination.TeleportID);
            
            if (player.GetCurrentMoney() < teleportPrice*100)
            {
                player.Out.SendMessage("You don't have enough money to teleport.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
            
            return true;
        }

        public static int GetSilverCostForLocation(BTPlayer player, string location)
        {
            // The realm carries a Home Turf holder wherever they have already unlocked.
            if (HomeTurfPolicy.HasFreeTeleports(player))
                return 0;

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
            return location.Equals("Cotswold Village") || location.Equals("Mag Mell") || location.Equals("Mularn") ||
                   location.Equals("entrance") || location.Equals("personal") || location.Equals("guild") || location.Equals("hearth");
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
            Spell spell = SkillBase.GetSpellByID(5999); // UniPortal spell.

            if (spell != null)
            {
                UniPortal portalHandler = new UniPortal(this, spell, spellLine, destination);
                portalHandler.StartSpell(player);
                if (player is BTPlayer btp)
                {
                    if (btp.Client.Account.PrivLevel > 1)
                    {
                        // Admins are never charged for teleports
                    }
                    else if (HomeTurfPolicy.HasFreeTeleports(btp))
                    {
                        // A capital's own first free teleport is left unspent, so giving the bonus
                        // up hands it back rather than finding it already used.
                        btp.Out.SendMessage("Your standing carries you there at no cost.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    else if (IsMainCity(destination.TeleportID))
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
                            player.RemoveMoney(EMoneySink.Teleport, 100); // 1 silver = 100 copper
                            player.Out.SendMessage($"You have been charged 1 silver for the teleport.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    else
                    {
                        var teleportPrice = GetSilverCostForLocation(btp, destination.TeleportID);
                        player.RemoveMoney(EMoneySink.Teleport, teleportPrice * 100);
                        player.Out.SendMessage($"You have been charged {teleportPrice} silver for the teleport.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }
               
                return;
            }

            // Spell not found in the database, fall back on default procedure.

            if (player.Client.Account.PrivLevel > 1)
                player.Out.SendMessage("Uni-Portal spell not found.",
                    eChatType.CT_Items, eChatLoc.CL_SystemWindow);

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
            
            if (GameServer.Database != null)
            {
                ExplorationProgressService.MarkExplored(player, key, "first_free_teleport");
            }
            
            // Also set TempProperty for current session
            player.TempProperties.SetProperty(key, true);
        }

        /// <summary>
        /// Returns formatted cost string for display in teleport list
        /// </summary>
        /// <summary>
        /// What a destination costs, worded for the player. Nothing to pay reads as free, whether
        /// that is a first visit to a capital or the Home Turf realm standing bonus.
        /// </summary>
        private static string GetFormattedCost(BTPlayer player, string location)
        {
            int cost = GetSilverCostForLocation(player, location);
            return cost == 0 ? "free" : $"{cost}s";
        }
    }
}
