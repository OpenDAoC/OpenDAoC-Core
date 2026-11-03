using DOL.Database;
using DOL.GS.PacketHandler;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.Commands
{
    /// <summary>
    /// Command handler for the /wepset command
    /// </summary>
    [CmdAttribute(
        "&wepset",
        ePrivLevel.Player,
        "Saves and loads weapon set configurations",
        "/wepset <1-10> - Save current weapons to set or load saved set.",
        "/wepset clear <1-10> - Clear the specified weapon set.",
        "/wepset 2h - Toggle whether sets manage the two-handed slot.",
        "/wepset ranged - Toggle whether sets manage the ranged slot.",
        "Slots left empty when saving a set are left unchanged when loading it.")]
    public class WeaponSetCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const int MAX_WEAPON_SETS = 10;
        private const int WEAPON_SWITCH_DELAY = 100;
        private const int ENDURANCE_COST = 5;
        private const string WEAPON_SETS_PROPERTY = "CachedWeaponSets";
        private const string TWO_HAND_ENABLED_PROPERTY = "WeaponSets.TwoHandEnabled";
        private const string RANGED_ENABLED_PROPERTY = "WeaponSets.RangedEnabled";

        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "wepset", WEAPON_SWITCH_DELAY))
                return;

            GamePlayer player = client.Player;

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                ShowWeaponSets(player);
                return;
            }

            if (args.Length == 2 && args[1].Equals("2h", StringComparison.OrdinalIgnoreCase))
            {
                ToggleSlot(player, TWO_HAND_ENABLED_PROPERTY, "two-handed");
                return;
            }

            if (args.Length == 2 && args[1].Equals("ranged", StringComparison.OrdinalIgnoreCase))
            {
                ToggleSlot(player, RANGED_ENABLED_PROPERTY, "ranged");
                return;
            }

            bool setValid = ParseWeaponSet(args, out int setNumber, out bool clearSet);
            if (!setValid)
            {
                player.Out.SendMessage($"Invalid set number. Please use a number between 1 and {MAX_WEAPON_SETS}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (clearSet)
            {
                ClearWeaponSet(player, setNumber);
                return;
            }

            if (!player.IsAlive)
            {
                player.Out.SendMessage("You can't switch weapon sets while dead!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (player.IsCasting)
            {
                player.Out.SendMessage("You cannot switch weapon sets while casting!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Get cached weapon sets
            var cachedSets = GetCachedWeaponSets(player);
            
            if (cachedSets.ContainsKey(setNumber))
                LoadWeaponSet(player, cachedSets[setNumber], setNumber);
            else
                SaveWeaponSet(player, setNumber, cachedSets);
        }

        private Dictionary<int, WeaponSetData> GetCachedWeaponSets(GamePlayer player)
        {
            var cached = player.TempProperties.GetProperty<Dictionary<int, WeaponSetData>>(WEAPON_SETS_PROPERTY);
            if (cached == null)
            {
                cached = LoadWeaponSetsFromDatabase(player);
                player.TempProperties.SetProperty(WEAPON_SETS_PROPERTY, cached);
            }
            return cached;
        }

        private Dictionary<int, WeaponSetData> LoadWeaponSetsFromDatabase(GamePlayer player)
        {
            var result = new Dictionary<int, WeaponSetData>();
            var dbSets = GameServer.Database.SelectObjects<DbCharacterWeaponSet>(DB.Column("CharacterId").IsEqualTo(player.ObjectId));
            
            if (dbSets != null)
            {
                foreach (var dbSet in dbSets)
                {
                    result[dbSet.SetNumber] = new WeaponSetData
                    {
                        RightHandItemId = dbSet.RightHandItemId,
                        LeftHandItemId = dbSet.LeftHandItemId,
                        TwoHandItemId = dbSet.TwoHandItemId,
                        RangedItemId = dbSet.RangedItemId,
                        ActiveSlot = (eActiveWeaponSlot)dbSet.ActiveSlot
                    };
                }
            }
            
            return result;
        }

        private void SaveWeaponSet(GamePlayer player, int setNumber, Dictionary<int, WeaponSetData> cachedSets)
        {
            // Get current equipped weapons
            var rightHand = player.Inventory.GetItem(eInventorySlot.RightHandWeapon);
            var leftHand = player.Inventory.GetItem(eInventorySlot.LeftHandWeapon);
            var twoHand = IsSlotEnabled(player, TWO_HAND_ENABLED_PROPERTY) ? player.Inventory.GetItem(eInventorySlot.TwoHandWeapon) : null;
            var ranged = IsSlotEnabled(player, RANGED_ENABLED_PROPERTY) ? player.Inventory.GetItem(eInventorySlot.DistanceWeapon) : null;

            // Check if any weapons equipped
            if (rightHand == null && leftHand == null && twoHand == null && ranged == null)
            {
                player.Out.SendMessage("You don't have any weapons equipped to save!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Create weapon set data
            var setData = new WeaponSetData
            {
                RightHandItemId = rightHand?.ObjectId,
                LeftHandItemId = leftHand?.ObjectId,
                TwoHandItemId = twoHand?.ObjectId,
                RangedItemId = ranged?.ObjectId,
                ActiveSlot = player.ActiveWeaponSlot
            };

            // Update cache
            cachedSets[setNumber] = setData;

            // Update database
            var dbSet = GameServer.Database.SelectObject<DbCharacterWeaponSet>(DB.Column("CharacterId").IsEqualTo(player.ObjectId).And(DB.Column("SetNumber").IsEqualTo(setNumber)));
            if (dbSet != null)
                GameServer.Database.DeleteObject(dbSet);

            GameServer.Database.AddObject(new DbCharacterWeaponSet
            {
                CharacterId = player.ObjectId,
                SetNumber = setNumber,
                RightHandItemId = setData.RightHandItemId,
                LeftHandItemId = setData.LeftHandItemId,
                TwoHandItemId = setData.TwoHandItemId,
                RangedItemId = setData.RangedItemId,
                ActiveSlot = (byte)setData.ActiveSlot
            });

            player.Out.SendMessage($"Weapon set {setNumber} saved: {GetWeaponSetDescription(rightHand, leftHand, twoHand, ranged)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void LoadWeaponSet(GamePlayer player, WeaponSetData setData, int setNumber)
        {
            // Apply preferences without changing the cached set, so it can be re-enabled later.
            setData = ApplySlotPreferences(player, setData);

            if (IsWeaponSetAlreadyActive(player, setData))
            {
                player.Out.SendMessage($"Weapon set {setNumber} is already active.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Find saved items in inventory
            var savedItems = FindSavedItems(player, setData);
            
            // Check for missing items
            var missingItems = GetMissingItems(setData, savedItems);
            if (missingItems.Count > 0)
            {
                player.Out.SendMessage($"Cannot load weapon set {setNumber}: Missing {string.Join(", ", missingItems)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (player.Endurance < ENDURANCE_COST)
            {
                player.Out.SendMessage("You don't have enough endurance to switch weapon sets!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!SwapWeapons(player, savedItems))
            {
                player.Out.SendMessage("Failed to swap weapons. Make sure you have enough inventory space!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Endurance -= ENDURANCE_COST;
            player.SwitchWeapon(setData.ActiveSlot);

            player.Out.SendMessage($"Weapon set {setNumber} loaded: {GetWeaponSetDescription(savedItems.rightHand, savedItems.leftHand, savedItems.twoHand, savedItems.ranged)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        internal static bool IsWeaponSetAlreadyActive(GamePlayer player, WeaponSetData setData)
        {
            return ItemMatches(player.Inventory.GetItem(eInventorySlot.RightHandWeapon), setData.RightHandItemId)
                && ItemMatches(player.Inventory.GetItem(eInventorySlot.LeftHandWeapon), setData.LeftHandItemId)
                && ItemMatches(player.Inventory.GetItem(eInventorySlot.TwoHandWeapon), setData.TwoHandItemId)
                && ItemMatches(player.Inventory.GetItem(eInventorySlot.DistanceWeapon), setData.RangedItemId)
                && player.ActiveWeaponSlot == setData.ActiveSlot;
        }

        private static bool ItemMatches(DbInventoryItem currentItem, string expectedObjectId)
        {
            return string.IsNullOrEmpty(expectedObjectId)
                || (currentItem != null && currentItem.ObjectId == expectedObjectId);
        }

        internal static (DbInventoryItem rightHand, DbInventoryItem leftHand, DbInventoryItem twoHand, DbInventoryItem ranged) FindSavedItems(GamePlayer player, WeaponSetData setData)
        {
            DbInventoryItem rightHand = null, leftHand = null, twoHand = null, ranged = null;
            bool twoHandEnabled = IsSlotEnabled(player, TWO_HAND_ENABLED_PROPERTY);
            bool rangedEnabled = IsSlotEnabled(player, RANGED_ENABLED_PROPERTY);

            foreach (var item in player.Inventory.AllItems)
            {
                if (item == null) continue;

                // Ignored slots must also be protected as move sources (e.g. a saved 1H in 2H).
                if ((!twoHandEnabled && item.SlotPosition == (int)eInventorySlot.TwoHandWeapon)
                    || (!rangedEnabled && item.SlotPosition == (int)eInventorySlot.DistanceWeapon))
                    continue;
                
                if (!string.IsNullOrEmpty(setData.RightHandItemId) && item.ObjectId == setData.RightHandItemId)
                    rightHand = item;
                else if (!string.IsNullOrEmpty(setData.LeftHandItemId) && item.ObjectId == setData.LeftHandItemId)
                    leftHand = item;
                else if (!string.IsNullOrEmpty(setData.TwoHandItemId) && item.ObjectId == setData.TwoHandItemId)
                    twoHand = item;
                else if (!string.IsNullOrEmpty(setData.RangedItemId) && item.ObjectId == setData.RangedItemId)
                    ranged = item;
                
                // Early exit if all found
                if ((string.IsNullOrEmpty(setData.RightHandItemId) || rightHand != null) &&
                    (string.IsNullOrEmpty(setData.LeftHandItemId) || leftHand != null) &&
                    (string.IsNullOrEmpty(setData.TwoHandItemId) || twoHand != null) &&
                    (string.IsNullOrEmpty(setData.RangedItemId) || ranged != null))
                    break;
            }

            return (rightHand, leftHand, twoHand, ranged);
        }

        private List<string> GetMissingItems(WeaponSetData setData, (DbInventoryItem rightHand, DbInventoryItem leftHand, DbInventoryItem twoHand, DbInventoryItem ranged) items)
        {
            var missing = new List<string>();
            
            if (!string.IsNullOrEmpty(setData.RightHandItemId) && items.rightHand == null)
                missing.Add("right hand weapon");
            if (!string.IsNullOrEmpty(setData.LeftHandItemId) && items.leftHand == null)
                missing.Add("left hand item");
            if (!string.IsNullOrEmpty(setData.TwoHandItemId) && items.twoHand == null)
                missing.Add("two-handed weapon");
            if (!string.IsNullOrEmpty(setData.RangedItemId) && items.ranged == null)
                missing.Add("ranged weapon");
            
            return missing;
        }

        internal static bool SwapWeapons(GamePlayer player, (DbInventoryItem rightHand, DbInventoryItem leftHand, DbInventoryItem twoHand, DbInventoryItem ranged) targetItems)
        {
            var slotItems = new Dictionary<eInventorySlot, DbInventoryItem>();
            var itemSlots = new Dictionary<DbInventoryItem, eInventorySlot>();
            var availableBackpackSlots = new HashSet<eInventorySlot>();
            var plannedMoves = new List<(eInventorySlot fromSlot, eInventorySlot toSlot)>();

            AddTrackedItem(player.Inventory.GetItem(eInventorySlot.RightHandWeapon));
            AddTrackedItem(player.Inventory.GetItem(eInventorySlot.LeftHandWeapon));
            AddTrackedItem(player.Inventory.GetItem(eInventorySlot.TwoHandWeapon));
            AddTrackedItem(player.Inventory.GetItem(eInventorySlot.DistanceWeapon));
            AddTrackedItem(targetItems.rightHand);
            AddTrackedItem(targetItems.leftHand);
            AddTrackedItem(targetItems.twoHand);
            AddTrackedItem(targetItems.ranged);

            for (var slot = eInventorySlot.FirstBackpack; slot <= eInventorySlot.LastBackpack; slot++)
            {
                if (player.Inventory.GetItem(slot) == null)
                    availableBackpackSlots.Add(slot);
            }

            if (!PlaceItem(targetItems.rightHand, eInventorySlot.RightHandWeapon))
                return false;

            if (!PlaceItem(targetItems.leftHand, eInventorySlot.LeftHandWeapon))
                return false;

            if (!PlaceItem(targetItems.twoHand, eInventorySlot.TwoHandWeapon))
                return false;

            if (!PlaceItem(targetItems.ranged, eInventorySlot.DistanceWeapon))
                return false;

            player.Inventory.BeginChanges();

            try
            {
                foreach (var move in plannedMoves)
                {
                    // Zero means the entire stack. Splitting would invalidate the simulated moves
                    // and change the identity of saved throwing-weapon stacks.
                    if (!player.Inventory.MoveItem(move.fromSlot, move.toSlot, 0))
                        return false;
                }
            }
            finally
            {
                player.Inventory.CommitChanges();
            }

            return true;

            void AddTrackedItem(DbInventoryItem item)
            {
                if (item == null || itemSlots.ContainsKey(item))
                    return;

                var slot = (eInventorySlot)item.SlotPosition;
                itemSlots[item] = slot;
                slotItems[slot] = item;
            }

            bool PlaceItem(DbInventoryItem desiredItem, eInventorySlot targetSlot)
            {
                if (desiredItem == null)
                    return true;

                while (itemSlots[desiredItem] != targetSlot)
                {
                    var fromSlot = itemSlots[desiredItem];
                    slotItems.TryGetValue(targetSlot, out DbInventoryItem displacedItem);

                    // Move a compatible stack aside too: MoveItem would merge it instead of swapping,
                    // potentially destroying the saved item's identity or leaving a partial stack.
                    if (displacedItem != null && (!CanItemOccupySlot(player, displacedItem, fromSlot)
                        || (displacedItem.IsStackable && displacedItem.Name.Equals(desiredItem.Name))))
                    {
                        if (!TryGetEmptyBackpackSlot(out eInventorySlot tempSlot))
                            return false;

                        SimulateMove(targetSlot, tempSlot);
                    }

                    SimulateMove(fromSlot, targetSlot);
                }

                return true;
            }

            bool TryGetEmptyBackpackSlot(out eInventorySlot emptySlot)
            {
                for (var slot = eInventorySlot.FirstBackpack; slot <= eInventorySlot.LastBackpack; slot++)
                {
                    if (availableBackpackSlots.Contains(slot))
                    {
                        emptySlot = slot;
                        availableBackpackSlots.Remove(slot);
                        return true;
                    }
                }

                emptySlot = eInventorySlot.Invalid;
                return false;
            }

            void SimulateMove(eInventorySlot fromSlot, eInventorySlot toSlot)
            {
                plannedMoves.Add((fromSlot, toSlot));

                slotItems.TryGetValue(fromSlot, out DbInventoryItem fromItem);
                slotItems.TryGetValue(toSlot, out DbInventoryItem toItem);

                if (toItem != null)
                {
                    slotItems[fromSlot] = toItem;
                    itemSlots[toItem] = fromSlot;
                }
                else
                {
                    slotItems.Remove(fromSlot);
                }

                if (fromItem != null)
                {
                    slotItems[toSlot] = fromItem;
                    itemSlots[fromItem] = toSlot;
                }
                else
                {
                    slotItems.Remove(toSlot);
                }

                if (fromSlot >= eInventorySlot.FirstBackpack && fromSlot <= eInventorySlot.LastBackpack)
                {
                    if (!slotItems.ContainsKey(fromSlot))
                        availableBackpackSlots.Add(fromSlot);
                }

                if (toSlot >= eInventorySlot.FirstBackpack && toSlot <= eInventorySlot.LastBackpack)
                {
                    if (slotItems.ContainsKey(toSlot))
                        availableBackpackSlots.Remove(toSlot);
                    else
                        availableBackpackSlots.Add(toSlot);
                }
            }
        }

        private static bool CanItemOccupySlot(GamePlayer player, DbInventoryItem item, eInventorySlot slot)
        {
            if (item == null)
                return true;

            if (slot >= eInventorySlot.FirstBackpack && slot <= eInventorySlot.LastBackpack)
                return true;

            switch (slot)
            {
                case eInventorySlot.RightHandWeapon:
                    return (eObjectType)item.Object_Type is not eObjectType.Shield
                        && ((eInventorySlot)item.Item_Type is eInventorySlot.RightHandWeapon or eInventorySlot.LeftHandWeapon);

                case eInventorySlot.LeftHandWeapon:
                    return (eInventorySlot)item.Item_Type == eInventorySlot.LeftHandWeapon
                        && ((eObjectType)item.Object_Type == eObjectType.Shield || player.CharacterClass.CanUseLefthandedWeapon);

                case eInventorySlot.TwoHandWeapon:
                    return (eObjectType)item.Object_Type is not eObjectType.Shield
                        && ((eInventorySlot)item.Item_Type is eInventorySlot.RightHandWeapon or eInventorySlot.LeftHandWeapon or eInventorySlot.TwoHandWeapon
                            || (eObjectType)item.Object_Type == eObjectType.Instrument);

                case eInventorySlot.DistanceWeapon:
                    return (eInventorySlot)item.Item_Type == eInventorySlot.DistanceWeapon
                        || (eObjectType)item.Object_Type == eObjectType.Instrument;

                default:
                    return false;
            }
        }

        private void ShowWeaponSets(GamePlayer player)
        {
            var cachedSets = GetCachedWeaponSets(player);

            player.Out.SendMessage($"Weapon set slots: 2H {(IsSlotEnabled(player, TWO_HAND_ENABLED_PROPERTY) ? "enabled" : "ignored")}, ranged {(IsSlotEnabled(player, RANGED_ENABLED_PROPERTY) ? "enabled" : "ignored")}. Empty saved slots are left unchanged.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            if (cachedSets.Count == 0)
            {
                player.Out.SendMessage("You have no saved weapon sets.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Out.SendMessage("Your saved weapon sets:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            foreach (var kvp in cachedSets.OrderBy(x => x.Key))
            {
                var items = FindSavedItems(player, ApplySlotPreferences(player, kvp.Value));
                player.Out.SendMessage($"  Set {kvp.Key}: {GetWeaponSetDescription(items.rightHand, items.leftHand, items.twoHand, items.ranged)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private string GetWeaponSetDescription(DbInventoryItem rightHand, DbInventoryItem leftHand, DbInventoryItem twoHand, DbInventoryItem ranged)
        {
            var items = new List<string>();

            if (rightHand != null) items.Add($"[{rightHand.Name}]");
            if (leftHand != null) items.Add($"[{leftHand.Name}]");
            if (twoHand != null) items.Add($"[{twoHand.Name}]");
            if (ranged != null) items.Add($"[{ranged.Name}]");

            return items.Count > 0 ? string.Join(", ", items) : "Empty";
        }

        private void ClearWeaponSet(GamePlayer player, int setNumber)
        {
            var cachedSets = GetCachedWeaponSets(player);
            if (cachedSets.ContainsKey(setNumber))
            {
                // update the cache
                cachedSets.Remove(setNumber);
                player.TempProperties.SetProperty(WEAPON_SETS_PROPERTY, cachedSets);

                // Remove from database
                var dbSet = GameServer.Database.SelectObject<DbCharacterWeaponSet>(DB.Column("CharacterId").IsEqualTo(player.ObjectId).And(DB.Column("SetNumber").IsEqualTo(setNumber)));
                if (dbSet != null)
                    GameServer.Database.DeleteObject(dbSet);

                player.Out.SendMessage($"Weapon set {setNumber} cleared.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                player.Out.SendMessage($"No weapon set found for number {setNumber}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private bool ParseWeaponSet(string[] args, out int weaponSet, out bool clearSet)
        {
            clearSet = false;
            int setIndex = 1;
            if (args.Length == 3 && args[1].ToLower() == "clear")
            {
                clearSet = true;
                setIndex = 2;
            }

            return int.TryParse(args[setIndex], out weaponSet) && weaponSet >= 1 && weaponSet <= MAX_WEAPON_SETS;
        }

        private static bool IsSlotEnabled(GamePlayer player, string key)
        {
            // These relations are loaded with the character; swapping sets needs no extra DB read.
            foreach (var param in player.DBCharacter.CustomParams ?? [])
            {
                if (param.KeyName == key)
                    return param.Value != "false";
            }

            return true;
        }

        private static void ToggleSlot(GamePlayer player, string key, string slotName)
        {
            bool enabled = !IsSlotEnabled(player, key);
            string value = enabled ? "true" : "false";
            var customParams = player.DBCharacter.CustomParams ?? [];
            DbCoreCharacterXCustomParam setting = null;
            foreach (var param in customParams)
            {
                if (param.KeyName == key)
                {
                    setting = param;
                    break;
                }
            }

            if (setting == null)
            {
                setting = new DbCoreCharacterXCustomParam(player.ObjectId, key, value);
                GameServer.Database.AddObject(setting);
                Array.Resize(ref customParams, customParams.Length + 1);
                customParams[^1] = setting;
                player.DBCharacter.CustomParams = customParams;
            }
            else
            {
                setting.Value = value;
                GameServer.Database.SaveObject(setting);
            }

            player.Out.SendMessage($"Weapon sets now {(enabled ? "manage" : "ignore")} the {slotName} slot. This preference is saved for your character.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        internal static WeaponSetData ApplySlotPreferences(GamePlayer player, WeaponSetData setData)
        {
            bool twoHandEnabled = IsSlotEnabled(player, TWO_HAND_ENABLED_PROPERTY);
            bool rangedEnabled = IsSlotEnabled(player, RANGED_ENABLED_PROPERTY);
            if (twoHandEnabled && rangedEnabled)
                return setData;

            var activeSlot = setData.ActiveSlot;
            if ((!twoHandEnabled && activeSlot == eActiveWeaponSlot.TwoHanded)
                || (!rangedEnabled && activeSlot == eActiveWeaponSlot.Distance))
                activeSlot = player.ActiveWeaponSlot;

            return new WeaponSetData
            {
                RightHandItemId = setData.RightHandItemId,
                LeftHandItemId = setData.LeftHandItemId,
                TwoHandItemId = twoHandEnabled ? setData.TwoHandItemId : null,
                RangedItemId = rangedEnabled ? setData.RangedItemId : null,
                ActiveSlot = activeSlot
            };
        }

        internal class WeaponSetData
        {
            public string RightHandItemId { get; set; }
            public string LeftHandItemId { get; set; }
            public string TwoHandItemId { get; set; }
            public string RangedItemId { get; set; }
            public eActiveWeaponSlot ActiveSlot { get; set; }
        }
    }
}
