using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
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
        "/wepset clear <1-10> - Clear the specified weapon set.")]
    public class WeaponSetCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const int MAX_WEAPON_SETS = 10;
        private const int WEAPON_SWITCH_DELAY = 100; // .1 second delay
        private const string WEAPON_SETS_PROPERTY = "CachedWeaponSets";

        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "wepset"))
                return;

            GamePlayer player = client.Player;

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                ShowWeaponSets(player);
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

            if (player.IsCasting)
            {
                player.Out.SendMessage("You cannot switch weapon sets while casting!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Check weapon switch timer
            long switchTick = player.TempProperties.GetProperty<long>("WeaponSwitchTick");
            if (switchTick > 0 && switchTick > GameLoop.GameLoopTime)
            {
                player.Out.SendMessage($"You must wait {(switchTick - GameLoop.GameLoopTime) / 1000 + 1} more second(s) before switching weapons again.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
            var twoHand = player.Inventory.GetItem(eInventorySlot.TwoHandWeapon);
            var ranged = player.Inventory.GetItem(eInventorySlot.DistanceWeapon);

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
            // Find saved items in inventory
            var savedItems = FindSavedItems(player, setData);
            
            // Check for missing items
            var missingItems = GetMissingItems(setData, savedItems);
            if (missingItems.Count > 0)
            {
                player.Out.SendMessage($"Cannot load weapon set {setNumber}: Missing {string.Join(", ", missingItems)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Perform weapon swaps
            if (!SwapWeapons(player, savedItems))
            {
                player.Out.SendMessage("Failed to swap weapons. Make sure you have enough inventory space!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Switch to saved active weapon slot
            player.SwitchWeapon(setData.ActiveSlot);

            // Set weapon switch timer
            player.TempProperties.SetProperty("WeaponSwitchTick", GameLoop.GameLoopTime + WEAPON_SWITCH_DELAY);

            player.Out.SendMessage($"Weapon set {setNumber} loaded: {GetWeaponSetDescription(savedItems.rightHand, savedItems.leftHand, savedItems.twoHand, savedItems.ranged)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private (DbInventoryItem rightHand, DbInventoryItem leftHand, DbInventoryItem twoHand, DbInventoryItem ranged) FindSavedItems(GamePlayer player, WeaponSetData setData)
        {
            DbInventoryItem rightHand = null, leftHand = null, twoHand = null, ranged = null;

            foreach (var item in player.Inventory.AllItems)
            {
                if (item == null) continue;
                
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

        private bool SwapWeapons(GamePlayer player, (DbInventoryItem rightHand, DbInventoryItem leftHand, DbInventoryItem twoHand, DbInventoryItem ranged) targetItems)
        {
            // Get current equipped items
            var currentRight = player.Inventory.GetItem(eInventorySlot.RightHandWeapon);
            var currentLeft = player.Inventory.GetItem(eInventorySlot.LeftHandWeapon);
            var currentTwo = player.Inventory.GetItem(eInventorySlot.TwoHandWeapon);
            var currentRanged = player.Inventory.GetItem(eInventorySlot.DistanceWeapon);

            // Check if switching from non-shield to shield (Task 7.2)
            if (IsSwappingToShield(currentLeft, targetItems.leftHand))
            {
                if (player.Endurance < Properties.SHIELD_SWAP_ENDURANCE_COST)
                {
                    player.Out.SendMessage($"You need {Properties.SHIELD_SWAP_ENDURANCE_COST} endurance to equip a shield!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }
                player.Endurance -= Properties.SHIELD_SWAP_ENDURANCE_COST;
                player.Out.SendMessage($"Equipping a shield costs {Properties.SHIELD_SWAP_ENDURANCE_COST} endurance.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            // Task 8.3: Remove poison when weapons are swapped in combat
            if (player.InCombat)
            {
                RemovePoisonFromWeapon(player, currentRight);
                RemovePoisonFromWeapon(player, currentLeft);
                RemovePoisonFromWeapon(player, currentTwo);
                RemovePoisonFromWeapon(player, currentRanged);
            }

            // Count slots needed
            var slotsNeeded = 0;
            if (currentRight != null && targetItems.rightHand != currentRight) slotsNeeded++;
            if (currentLeft != null && targetItems.leftHand != currentLeft) slotsNeeded++;
            if (currentTwo != null && targetItems.twoHand != currentTwo) slotsNeeded++;
            if (currentRanged != null && targetItems.ranged != currentRanged) slotsNeeded++;

            // Find empty slots
            var emptySlots = new List<eInventorySlot>();
            for (var slot = eInventorySlot.FirstBackpack; slot <= eInventorySlot.LastBackpack && emptySlots.Count < slotsNeeded; slot++)
            {
                if (player.Inventory.GetItem(slot) == null)
                    emptySlots.Add(slot);
            }

            if (emptySlots.Count < slotsNeeded)
                return false;

            var emptySlotIndex = 0;

            // Move current items to inventory
            if (currentRight != null && targetItems.rightHand != currentRight)
                player.Inventory.MoveItem(eInventorySlot.RightHandWeapon, emptySlots[emptySlotIndex++], 1);
            
            if (currentLeft != null && targetItems.leftHand != currentLeft)
                player.Inventory.MoveItem(eInventorySlot.LeftHandWeapon, emptySlots[emptySlotIndex++], 1);
            
            if (currentTwo != null && targetItems.twoHand != currentTwo)
                player.Inventory.MoveItem(eInventorySlot.TwoHandWeapon, emptySlots[emptySlotIndex++], 1);
            
            if (currentRanged != null && targetItems.ranged != currentRanged)
                player.Inventory.MoveItem(eInventorySlot.DistanceWeapon, emptySlots[emptySlotIndex++], 1);

            // Move target items to equipment slots
            if (targetItems.rightHand != null && targetItems.rightHand.SlotPosition != (int)eInventorySlot.RightHandWeapon)
                player.Inventory.MoveItem((eInventorySlot)targetItems.rightHand.SlotPosition, eInventorySlot.RightHandWeapon, 1);
            
            if (targetItems.leftHand != null && targetItems.leftHand.SlotPosition != (int)eInventorySlot.LeftHandWeapon)
                player.Inventory.MoveItem((eInventorySlot)targetItems.leftHand.SlotPosition, eInventorySlot.LeftHandWeapon, 1);
            
            if (targetItems.twoHand != null && targetItems.twoHand.SlotPosition != (int)eInventorySlot.TwoHandWeapon)
                player.Inventory.MoveItem((eInventorySlot)targetItems.twoHand.SlotPosition, eInventorySlot.TwoHandWeapon, 1);
            
            if (targetItems.ranged != null && targetItems.ranged.SlotPosition != (int)eInventorySlot.DistanceWeapon)
                player.Inventory.MoveItem((eInventorySlot)targetItems.ranged.SlotPosition, eInventorySlot.DistanceWeapon, 1);

            return true;
        }

        private void ShowWeaponSets(GamePlayer player)
        {
            var cachedSets = GetCachedWeaponSets(player);
            
            if (cachedSets.Count == 0)
            {
                player.Out.SendMessage("You have no saved weapon sets.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Out.SendMessage("Your saved weapon sets:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            foreach (var kvp in cachedSets.OrderBy(x => x.Key))
            {
                var items = FindSavedItems(player, kvp.Value);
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

        private bool IsSwappingToShield(DbInventoryItem currentLeftHand, DbInventoryItem targetLeftHand)
        {
            // Check if we're swapping TO a shield from a non-shield
            if (targetLeftHand == null)
                return false;

            // Check if the target is a shield
            if (targetLeftHand.Object_Type != (int)eObjectType.Shield)
                return false;

            // Check if current left hand is NOT a shield (or empty)
            if (currentLeftHand == null)
                return true; // Empty to shield = cost endurance

            return currentLeftHand.Object_Type != (int)eObjectType.Shield;
        }

        private void RemovePoisonFromWeapon(GamePlayer player, DbInventoryItem weapon)
        {
            if (weapon == null || weapon.PoisonSpellID == 0)
                return;

            weapon.PoisonSpellID = 0;
            weapon.PoisonCharges = 0;
            weapon.PoisonMaxCharges = 0;
            
            player.Out.SendMessage($"The poison on your {weapon.Name} has been removed due to weapon swapping in combat.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

        private class WeaponSetData
        {
            public string RightHandItemId { get; set; }
            public string LeftHandItemId { get; set; }
            public string TwoHandItemId { get; set; }
            public string RangedItemId { get; set; }
            public eActiveWeaponSlot ActiveSlot { get; set; }
        }
    }
}