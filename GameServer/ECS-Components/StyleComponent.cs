using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using DOL.Database;
using DOL.GS.Styles;

namespace DOL.GS
{
    public class StyleComponent
    {
        public GameLiving Owner { get; }
        public Style NextCombatStyle { get; set; }
        public Style NextCombatBackupStyle { get; set; }
        public long NextCombatStyleTime { get; set; }

        public virtual bool CancelStyle
        {
            get => false;
            set { }
        }

        public virtual bool AwaitingBackupInput
        {
            get => false;
            set { }
        }

        // This map is used to store automatic backup styles for different weapon types and slots.
        // The bool is to determine if the style is dual-wielded or not.
        protected readonly Dictionary<(eObjectType, eActiveWeaponSlot, bool), Style> _automaticBackupStylesMap = new();
        public virtual Dictionary<(eObjectType, eActiveWeaponSlot, bool), Style> AutomaticBackupStyleMap
        {
            get => null;
            set { }
        }

        public bool CreateAutomaticBackupStyleKey(Style style, out (eObjectType, eActiveWeaponSlot, bool) newStyleKey, out string outputReason)
        {
            outputReason = "";
            newStyleKey = (eObjectType._FirstWeapon, eActiveWeaponSlot.Distance, false);
            if (Owner == null || style == null)
            {
                outputReason = "Owner or style is null.";
                return false;
            }

            if (Owner.ActiveWeapon == null)
            {
                outputReason = "You don't have a primary weapon active.";
                return false;
            }

            if (Owner.ActiveWeaponSlot == eActiveWeaponSlot.Distance)
            {
                outputReason = "Ranged weapons don't have styles.";
                return false;
            }

            int styleWeaponReq = style.WeaponTypeRequirement;
            bool isShieldStyle = styleWeaponReq == (int)eObjectType.Shield;

            if (isShieldStyle && Owner.ActiveLeftWeapon == null)
            {
                outputReason = $"The style {style.Name} requires a shield, but you don't have a shield active.";
                return false;
            }

            if (isShieldStyle && Owner.ActiveLeftWeapon.Object_Type != styleWeaponReq)
            {
                outputReason = $"The style {style.Name} requires a shield, but the active left weapon is not a shield.";
                return false;
            }

            bool isDualWieldStyle = styleWeaponReq == 1000; // 1000 is the dual-wield weapon type requirement in the DB.
            bool isCriticalStrikeStyle = styleWeaponReq == 1001; // 1001 is the critical strike weapon type requirement in the DB.
            bool leftAxeForAxes = (eObjectType)Owner.ActiveWeapon.Object_Type == eObjectType.LeftAxe && styleWeaponReq == (int)eObjectType.Axe;

            // If it's a regular style whose requirement will actually match an ObjectType, we need to check the main weapon.
            if (!isDualWieldStyle && !isCriticalStrikeStyle && !isShieldStyle && !leftAxeForAxes && styleWeaponReq != Owner.ActiveWeapon.Object_Type)
            {
                outputReason = $"The style {style.Name} requires a weapon of type {(eObjectType)styleWeaponReq}, but your main weapon is type {(eObjectType)Owner.ActiveWeapon.Object_Type}.";
                return false;
            }

            bool isDualWielding = Owner.ActiveWeapon.Object_Type == (int)eObjectType.HandToHand || IsDualWieldAttack(Owner.ActiveWeapon, Owner.ActiveLeftWeapon, Owner);
            if (isDualWieldStyle && !isDualWielding)
            {
                outputReason = $"The style {style.Name} is a dual-wield style, but you are not currently dual-wielding.";
                return false;
            }

            // If you are using a 1h/shield, or dual-wielding, we need to convert a TwoHanded weapon slot into Standard.
            // Otherwise, you have a different backup style for Sword1/Shield and Sword2 (2h slot) / shield - which is supportable but could be very confusing to players.
            bool offhandActive = isDualWielding || isShieldStyle || Owner.ActiveLeftWeapon != null;
            eActiveWeaponSlot weaponSlot = offhandActive ? eActiveWeaponSlot.Standard : Owner.ActiveWeaponSlot;

            newStyleKey = ((eObjectType)Owner.ActiveWeapon.Object_Type, weaponSlot, isDualWielding);

            string dualWielding = newStyleKey.Item3 ? " and dual-wielding." : ".";
            string handName = newStyleKey.Item2 == eActiveWeaponSlot.Standard ? "OneHanded weapon" : "TwoHanded weapon";
            outputReason = $"You will now use {style.Name} for {newStyleKey.Item1} using your {handName}{dualWielding}";

            return true;
        }

        // Figures out what the appropriate key would be, give the user's active weapons
        public bool GetAutomaticBackupKey(out (eObjectType, eActiveWeaponSlot, bool) styleKey, out string outputReason)
        {
            outputReason = "";
            styleKey = (eObjectType._FirstWeapon, eActiveWeaponSlot.Distance, false);

            if (Owner.ActiveWeapon == null)
            {
                outputReason = "You don't have a primary active weapon active.";
                return false;
            }

            bool isDualWielding = Owner.ActiveWeapon.Object_Type == (int)eObjectType.HandToHand || IsDualWieldAttack(Owner.ActiveWeapon, Owner.ActiveLeftWeapon, Owner);
            eActiveWeaponSlot weaponSlot = isDualWielding || Owner.ActiveLeftWeapon != null ? eActiveWeaponSlot.Standard : Owner.ActiveWeaponSlot;
            styleKey = ((eObjectType)Owner.ActiveWeapon.Object_Type, weaponSlot, isDualWielding);
            return true;
        }

        // [BT] This was removed from OD and used to be in WeaponAction.
        private static bool IsDualWieldAttack(DbInventoryItem mainWeapon, DbInventoryItem leftWeapon, GameLiving attacker)
        {
            if (mainWeapon == null || mainWeapon.Item_Type is Slot.TWOHAND || mainWeapon.SlotPosition is Slot.RANGED)
                return false;

            if (leftWeapon == null || (eObjectType) leftWeapon.Object_Type is eObjectType.Shield)
                return false;

            if (attacker is GamePlayer)
            {
                // The two handed checks shouldn't be necessary.
                return (eObjectType) mainWeapon.Object_Type is not eObjectType.HandToHand &&
                    (eObjectType) leftWeapon.Object_Type is not eObjectType.HandToHand &&
                    (eObjectType) mainWeapon.Object_Type is not eObjectType.TwoHandedWeapon &&
                    (eObjectType) leftWeapon.Object_Type is not eObjectType.TwoHandedWeapon;
            }
            else if (attacker is GameNPC npcAttacker)
                return npcAttacker.LeftHandSwingChance > 0;

            return false;
        }

        public Style GetAutomaticBackupStyle((eObjectType, eActiveWeaponSlot, bool) styleKey)
        {
            AutomaticBackupStyleMap.TryGetValue(styleKey, out Style style);
            // [BT] A backup style a bolster grants waits, unused, while that bolster is not live.
            if (style != null && Owner is GamePlayer player && !BolsterSkills.CanUse(player, style))
                return null;
            return style;
        }

        private class StyleMapEntry
        {
            public eObjectType Type { get; set; }
            public eActiveWeaponSlot Slot { get; set; }
            public bool DW { get; set; }
            public int ID { get; set; }
        }

        protected string GenerateAutomaticBackupStylesJSON()
        {
            return GenerateAutomaticBackupStylesJSON(_automaticBackupStylesMap);
        }

        protected static string GenerateAutomaticBackupStylesJSON(Dictionary<(eObjectType, eActiveWeaponSlot, bool), Style> map)
        {
            if (map != null)
            {
                List<StyleMapEntry> entries = new List<StyleMapEntry>();
                foreach (var kvp in map)
                {
                    if (kvp.Value != null)
                    {
                        entries.Add(new StyleMapEntry
                        {
                            Type = kvp.Key.Item1,
                            Slot = kvp.Key.Item2,
                            DW = kvp.Key.Item3,
                            ID = kvp.Value.ID
                        });
                    }
                }

                if (entries.Any())
                    return JsonSerializer.Serialize(entries);
            }

            return string.Empty;
        }

        protected void PopulateAutomaticBackupStylesMap(string json)
        {
            PopulateAutomaticBackupStylesMap(json, _automaticBackupStylesMap);
        }

        protected void PopulateAutomaticBackupStylesMap(string json, Dictionary<(eObjectType, eActiveWeaponSlot, bool), Style> map)
        {
            if (Owner is GamePlayer playerOwner)
            {
                var loadedEntries = JsonSerializer.Deserialize<List<StyleMapEntry>>(json);
                foreach (var entry in loadedEntries)
                {
                    map[(entry.Type, entry.Slot, entry.DW)] = SkillBase.GetStyleByID(entry.ID, playerOwner.CharacterClass.ID);
                }
            }
        }

        protected StyleComponent(GameLiving owner)
        {
            Owner = owner;
        }

        public static StyleComponent Create(GameLiving owner)
        {
            if (owner is GameNPC npcOwner)
                return new NpcStyleComponent(npcOwner);
            else if (owner is GamePlayer playerOwner)
                return new PlayerStyleComponent(playerOwner);
            else
                return new StyleComponent(owner);
        }

        protected readonly Dictionary<int, Style> _styles = new();
        protected readonly Lock _stylesLock = new();

        // _styles sorted by spec level then ID, rebuilt only after the styles change. Bots read it several times a second.
        // Set to null under _stylesLock whenever _styles changes.
        protected Style[] _sortedStyles;

        public List<Style> GetStyleList()
        {
            return [.. GetSortedStyles()];
        }

        /// <summary>
        /// The styles sorted by spec level then ID. Shared until the styles next change, so never modify it.
        /// </summary>
        public IReadOnlyList<Style> GetSortedStyles()
        {
            lock (_stylesLock)
            {
                return _sortedStyles ??= _styles.Values.OrderBy(x => x.SpecLevelRequirement).ThenBy(y => y.ID).ToArray();
            }
        }

        public bool HasStyles()
        {
            lock (_stylesLock)
                return _styles.Any();
        }

        public void ExecuteWeaponStyle(Style style)
        {
            StyleProcessor.TryToUseStyle(Owner, style);
        }

        public virtual Style GetStyleToUse()
        {
            return null;
        }

        public virtual void DelveWeaponStyle(List<string> delveInfo, Style style)
        {
            return;
        }

        public void RemoveAllStyles()
        {
            lock (_stylesLock)
            {
                _styles.Clear();
                _sortedStyles = null;
            }
        }

        public virtual void AddStyle(Style style, bool notify)
        {
            throw new NotImplementedException();
        }
    }
}
