using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using DOL.Database;
using DOL.Logging;

namespace DOL.GS
{
    public class MarketSearch
    {
        private static readonly Logger log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public struct SearchData
        {
            public string name;
            public eRealm realm;
            public int slot;

            public int bonus1;
            public int bonus1Value;
            public int bonus2;
            public int bonus2Value;
            public int bonus3;
            public int bonus3Value;

            //public int skill;
            //public int resist;
            //public int bonus;
            //public int hp;
            //public int power;
            public int proc;
            public byte armorType;
            public byte damageType;
            public int levelMin;
            public int levelMax;
            public int minQual;
            //public int qtyMax;
            public uint priceMin;
            public uint priceMax;
            public byte playerCrafted;
            public int visual;
            public byte page;
            
            
            
            public string clientVersion;

            public int btObjectType;
            public int btItemType;
            public int btMinUtility;

            /*
            public int btBonus1Type;
            public int btBonus2Type;
            public int btBonus3Type;*/

            public int btBonus1Type
            {
                get;
                set;
            }
            public int btBonus1Value
            {
                get;
                set;
            }
            public int btBonus2Type
            {
                get;
                set;
            }
            public int btBonus2Value
            {
                get;
                set;
            }
            public int btBonus3Type
            {
                get;
                set;
            }
            public int btBonus3Value
            {
                get;
                set;
            }
            public bool btUsableOnly
            {
                get;
                set;
            }
            public bool btUseableInLeftHandOnly
            {
                get;
                set;
            }
            public int btHandFilter
            {
                get;
                set;
            }
            public int btDamageType
            {
                get;
                set;
            } 
            public int? btZoneId
            {
                get;
                set;
            }
            public bool isBtSearch
            {
                get;
                set;
            }
            public bool unlockedItems
            {
                get;set;

            }
            public string btProcType
            {
                get; set;

            }
            public string btChargeType
            {
                get; set;

            }
            public int characterClass { get; set; }
            #region Market Explorer Packets Debug
            /*

            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Slot
            // -------------------------------------------------------------------------
            // 0 - Any
            // 8 - Arms
            // 6 - Cloak
            // 3 - Feet
            // 2 - Hands
            // 1 - Head
            // 104 - Instrument
            // 4 - Jewel
            // 101 - Left Hand
            // 7 - Legs
            // 17 - Mythical
            // 9 - Neck
            // 100 - One Handed
            // 103 - Ranged
            // 15 - Ring
            // 105 - Shield
            // 5 - Torso
            // 102 - Two Handed
            // 12 - Waist
            // 106 - Wieldable
            // 13 - Wrist



            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Item Abilities
            // -------------------------------------------------------------------------
            // 0 - Any
            // 17 - Accuracy Boost
            // 2 - Add Spell Radius
            // 9 - Arcane Leadership
            // 5 - Arch Magery
            // 113 - Armor Factor Buff
            // 88 - Armor Factor Debuff
            // 6 - Armor Whiter
            // 80 - Arrogance
            // 7 - Arrogance (Invocation)
            // 18 - Attack Speed Decrease
            // 10 - Aura of Kings
            // 12 - Bedazzled
            // 19 - Bladeturn
            // 20 - Block/Parry Boost
            // 13 - Bolt
            // 3 - Boon of Kings
            // 15 - Buff Shear
            // 35 - Chained Direct Damage
            // 11 - Cheat Death
            // 30 - Comprehension Boost
            // 110 - Cooldown reset
            // 31 - Cost Reduction
            // 74 - Create Item
            // 109 - Cure Mesmerize
            // 44 - Damage Add
            // 38 - Damage Conversion
            // 45 - Damage Reduction
            // 47 - Damage Shield
            // 48 - Damage to Power
            // 64 - Decrease Casting Speed
            // 39 - Defensive Proc
            // 40 - Direct Damage
            // 42 - Disarmed
            // 43 - Disease
            // 82 - Disoriented
            // 86 - Dmg W/Resist Decrease
            // 49 - Damage Over Time
            // 81 - Effectiveness Debuff
            // 53 - Efficient Endurance
            // 54 - Efficient Healing
            // 55 - Enchanter Pet Boost
            // 56 - Endurance Drain
            // 61 - Endurance Heal
            // 58 - Endurance Regen
            // 21 - Evade Boost
            // 22 - Haste
            // 66 - Heal
            // 107 - Heal Over Time
            // 67 - Heal Bonus
            // 106 - Heal Hits Over Time
            // 59 - Health Regen
            // 23 - Ignore Bladeturn
            // 72 - Illusion
            // 94 - Improved Stat Decrease
            // 122 - Improved Stat Enhancements
            // 65 - Increase Attack Speed
            // 33 - Increase Fumble Chance
            // 35 - Increase Mellee Critical
            // 36 - Increase Spell Critical
            // 75 - Level effectiveness
            // 76 - Lifedrain
            // 79 - Lore Debuff
            // 70 - Magic Health Buffer
            // 1 - Mellee Absorption
            // 78 - Mellee Absorsion Debuff
            // 37 - Mellee Damage Boost
            // 24 - Mesmerization Feed
            // 25 - Mesmerize
            // 77 - Mesmerize Duration
            // 96 - Offensive Proc
            // 98 - Omni-Heal
            // 97 - Omni-Lifedrain
            // 26 - Parry
            // 100 - Pet Cast
            // 32 - Pet Scare
            // 71 - Physical Health Buffer
            // 60 - Power Regen
            // 102 - Power Transfer
            // 103 - Powershield
            // 4 - Raise Dead
            // 90 - Rampage
            // 104 - Realm Lore
            // 105 - Recovery
            // 108 - Remove Negative Effect
            // 101 - Replenish Power
            // 111 - Reset Quickcast
            // 27 - Resistence Bonus
            // 87 - Resistence Decrease
            // 112 - Resistance Enhance
            // 123 - Reward Bonus
            // 85 - Shatter illusion
            // 46 - Shield/Damage Return
            // 114 - Siege Lore
            // 116 - Speed Decrease
            // 117 - Speed Decrease W/Debuff
            // 28 - Speed Enhancement
            // 118 - Spell Pulse
            // 119 - Spreadheal
            // 89 - Stat Decrease
            // 92 - Stat Drain
            // 120 - Stat Enhancement
            // 73 - Stealth
            // 84 - Stealth Lore
            // 99 - Stun
            // 29 - Stun Feedback
            // 93 - Style Damage Shield
            // 50 - Summon
            // 51 - Summon Elemental
            // 52 - Summon Turret
            // 121 - Tempest
            // 91 - Vision of Malice
            // 14 - Water Breathing
            // 68 - Wave of Healing
            // 115 - Weaponskill Buff
            // 95 - Weaponskill Debuff
            // 62 - Weight of a Feather
            
             
             
             
            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Damage Type 
            // -------------------------------------------------------------------------
            // 0 - Any
            // 1 - Crush
            // 2 - Slash
            // 3 - Thrust

            
            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Armor Class  
            // -------------------------------------------------------------------------
            // 0 - Any
            // 1 - Cloth
            // 2 - Leather
            // 3 - Studded
            // 4 - Chain
            // 5 - Plate
            // 6 - Reinforced
            // 7 - Scale


            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Bonuses  
            // -------------------------------------------------------------------------
            // 0 - Any
            // 27 - Archery Damage
            // 20 - Archery Haste
            // 35 - Artifact
            // 50 - Bladeturn Reinforce
            // 52 - Block (PvE Only)
            // 22 - Bonus AF
            // 14 - Buff Bonus
            // 38 - Concentration
            // 26 - Craft Skill Gain
            // 25 - Craft Speed
            // 43 - Damage Cap Reduction
            // 44 - Death Experience Lost
            // 15 - Debuff Bonus
            // 49 - Defensive Bonus (PvE Only)
            // 17 - Endurance
            // 53 - Evade (PvE Only)
            // 31 - Fatigue Cap
            // 6 - Focus
            // 16 - Heal Bonus
            // 40 - Health Regeneration
            // 4 - Hits
            // 29 - Hits Cap
            // 8 - Mellee Damage
            // 19 - Mellee Haste
            // 62 - Mythical Block
            // 63 - Mythical Coin
            // 66 - Mythical Crowd Cont
            // 71 - Mythical DPS
            // 55 - Mythical Encumbrance
            // 78 - Mythical Endurance Regen
            // 67 - Mythical Essence Re
            // 61 - Mythical Evade
            // 76 - Mythical Health Regeneration
            // 60 - Mythical Parry
            // 80 - Mythical Physical Defense
            // 77 - Mythical Power Regen
            // 72 - Mythical Realm Points
            // 57 - Mythical Resist Cap
            // 68 - Mythical Resist and ??
            // 74 - Mythical Ressurection 
            // 70 - Mythical Run Speed
            // 79 - Mythical Safe Fall
            // 69 - Mythical Siege Damage
            // 58 - Mythical Siege Speed
            // 73 - Mythical Spell Increase
            // 64 - Mythical Stat Cap
            // 75 - Mythical Stat and Ca ??
            // 65 - Mythical Water Breathing
            // 56 - Mythical Water Movement
            // 46 - Negative Effect Duration
            // 51 - Parry (PvE Only)
            // 42 - Piece Ablative (PvE Only)
            // 3 - Power
            // 34 - Power %
            // 30 - Power Cap
            // 41 - Power Regeneration
            // 54 - Reactionary Style Damage
            // 5 - Resist
            // 2 - Skill
            // 9 - Spell Damage
            // 13 - Spell Duration
            // 21 - Spell Haste
            // 32 - Spell Piercing
            // 37 - Spell Power Cost Regeneration
            // 12 - Spell Range
            // 1 - Stat
            // 28 - Stats Cap
            // 47 - Style Cost Reduction
            // 10 - Style damage
            // 48 - To-Hit Bonus (PvE Only)
 
             
            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Bonuses Values - Artifact 
            // ------------------------------------------------------------------------- 
            // 0 - Any
            // 1 - Arcane Siphon
            // 7 - Bonus BP
            // 5 - Bonus Gold
            // 6 - Bonus RP
            // 4 - Bonus XP
            // 2 - Conversion
            // 3 - Radiant Aura
             

            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Bonuses Values - Craft Skill Gain 
            // ------------------------------------------------------------------------- 
            // 0 - Any
            // 4 - Alchemy
            // 2 - Armorcrafting
            // 12 - Fletching
            // 13 - Spellcraft
            // 11 - Tailoring
            // 1 - Weaponcrafting


            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Bonuses Values - Craft Speed 
            // ------------------------------------------------------------------------- 
            // 0 - Any
            // 4 - Alchemy
            // 2 - Armorcrafting
            // 12 - Fletching
            // 13 - Spellcraft
            // 11 - Tailoring
            // 1 - Weaponcrafting


            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Bonuses Values - Focus (Albion)
            // ------------------------------------------------------------------------- 
            // 0 - Any
            // 304 - All Spell Lines
            // 72 - Body Magic
            // 68 - Cold Magic
            // 122 - Death Servant
            // 120 - Deathsight
            // 69 - Earth Magic
            // 66 - Fire Magic
            // 71 - Matter Magic
            // 74 - Mind Magic
            // 121 - Painworking
            // 73 - Spirit Magic
            // 67 - Wind Magic

            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Bonuses Values - Mythical Resist Cap
            // ------------------------------------------------------------------------- 
            // 0 - Any
            // 16 - Body
            // 12 - Cold
            // 1 - Crush
            // 22 - Energy
            // 10 - Heat
            // 15 - Matter
            // 2 - Slash
            // 17 - Spirit
            // 3 - Thrust
            

            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Bonuses Values - Mythical Resist And ???
            // ------------------------------------------------------------------------- 
            // 0 - Any
            // 16 - Body
            // 12 - Cold
            // 1 - Crush
            // 22 - Energy
            // 10 - Heat
            // 15 - Matter
            // 2 - Slash
            // 17 - Spirit
            // 3 - Thrust
            


            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Bonuses Values - Mythical Stat Cap
            // ------------------------------------------------------------------------- 
            // 65535 - Any
            // 15 - All Stats
            // 10 - Acuity
            // 7 - Charisma
            // 2 - Constitution
            // 64 - Dexterity
            // 6 - Empathy
            // 4 - Intelligence
            // 5 - Piety
            // 3 - Quickness
            // 0 - Strength


            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Bonuses Values - Mythical Stat And Ca???
            // ------------------------------------------------------------------------- 
            // 65535 - Any
            // 15 - All Stats
            // 10 - Acuity
            // 7 - Charisma
            // 2 - Constitution
            // 64 - Dexterity
            // 6 - Empathy
            // 4 - Intelligence
            // 5 - Piety
            // 3 - Quickness
            // 0 - Strength


            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Bonuses Values - Resist
            // ------------------------------------------------------------------------- 
            // 0 - Any
            // 16 - Body
            // 12 - Cold
            // 1 - Crush
            // 22 - Energy
            // 10 - Heat
            // 15 - Matter
            // 2 - Slash
            // 17 - Spirit
            // 3 - Thrust


            // -------------------------------------------------------------------------
            // Market Explorer Packets Debug - Bonuses Values - Skill (Albion)
            // -------------------------------------------------------------------------
            // 0 - Any
            // 302 - All Archery
            // 303 - All Casting
            // 301 - All Dual wield
            // 300 - All Primary Melee
            // 146 - Aura manipulation
            // 72 - Body Magic
            // 68 - Cold Magic
            // 118 - Critical Strinke
            // 91 - Crossbow
            // 33 - Crush
            // 122 - Death Servant
            // 120 - Deathsight
            // 77 - Dual wield
            // 69 - Earth Magic
            // 83 - Enhancements
            // 117 - Envenom
            // 66 - Fire Magic
            // 147 - Fist Wraps
            // 46 - Flex Weapons
            // 98 - Instruments
            // 145 - Magnetism
            // 71 - Matter Magic
            // 148 - Mauler Staff
            // 74 - Mind Magic
            // 121 - Painworking
            // 8 - Parry
            // 64 - Polearm
            // 144 - Power Strikes
            // 88 - Rejuvenation
            // 43 - Shield
            // 1 - Slash
            // 89 - Smiting
            // 123 - Soulrending
            // 73 - Spirit Magic
            // 47 - Staff
            // 19 - Stealth
            // 2 - Thrust
            // 65 - Two Handed
            // 67 - Wind Magic

             
            */
            #endregion

            public override readonly string ToString()
            {
                return $"name:'{name}' | realm:{realm} | slot:{slot,2} | bonus1:{bonus1,2} | bonus1value:{bonus1Value,2} | bonus2:{bonus2,2} | bonus2value:{bonus2Value,2} | bonus3:{bonus3,2} | bonus3value:{bonus3Value,2} | proc:{proc} | armorType:{armorType,2} | damageType:{damageType} | levelMin:{levelMin,2} | levelMax:{levelMax,2} | minQual:{minQual,3} | priceMin:{priceMin,2} | priceMax:{priceMax,2} | playerCrafted:{playerCrafted} | visual:{visual} | clientVersion:{clientVersion}";
            }
        }

        protected GamePlayer m_searchPlayer;
        protected bool m_searchHasError = false;

        public MarketSearch(GamePlayer player)
        {
            m_searchPlayer = player;
        }

        public virtual List<DbInventoryItem> FindItems(BTPlayer player, SearchData search)
        {
            m_searchHasError = false;

            if (ServerProperties.Properties.MARKET_ENABLE_LOG && search.page == 0 && log.IsDebugEnabled)
                log.Debug($"Market Search: [{m_searchPlayer.Name}:{m_searchPlayer.Client.Account.Name}] SEARCHING MARKET: {search}");

            Stopwatch watch = Stopwatch.StartNew();

            IEnumerable<DbInventoryItem> candidates = GetInitialCandidates(search);
            candidates = ApplyFilters(player, candidates, search);
            List<DbInventoryItem> items = null;
            if (search.isBtSearch)
            {
                //pagination is done in a different place for bt api search
                items = candidates.ToList(); 
            }
            else
            {
                items = candidates.Take(ServerProperties.Properties.MARKET_SEARCH_LIMIT).ToList();
            }

            watch.Stop();

            if (log.IsInfoEnabled)
                log.Info($"{nameof(FindItems)} took {watch.ElapsedMilliseconds}ms on {MarketCache.ItemCount} items, got {items.Count} results! searchText: {search.name}");

            if (ServerProperties.Properties.MARKET_ENABLE_LOG && log.IsDebugEnabled)
                log.Debug($"Returning '{items.Count}' items from search.");

            return items;
        }

        private static IEnumerable<DbInventoryItem> GetInitialCandidates(SearchData search)
        {
            ItemQuery query = new()
            {
                Realm = search.realm is >= eRealm._FirstPlayerRealm and <= eRealm._LastPlayerRealm ? search.realm : null,
                Slot = search.slot > 0 ? search.slot : null,
                IsCrafted = search.playerCrafted > 0 ? true : null,
                HasVisual = search.visual > 0 ? true : null,
            };

            return MarketCache.SearchItems(query);
        }

        /// <summary>
        /// Apply all filters to candidates using efficient LINQ operations
        /// </summary>
        private IEnumerable<DbInventoryItem> ApplyFilters(BTPlayer player, IEnumerable<DbInventoryItem> candidates, SearchData search)
        {
            // Basic filters.
            candidates = candidates.Where(item =>
                item != null &&
                item.IsTradable &&
                item.SellPrice > 0 &&
                (item.OwnerLot > 0 || PlayerMarketService.IsListing(item))
            );

            // Name filter.
            if (!string.IsNullOrEmpty(search.name))
                candidates = candidates.Where(item => item.Name.Contains(search.name, StringComparison.OrdinalIgnoreCase));

            // Level filters.
            if (search.levelMin > 1)
                candidates = candidates.Where(item => item.Level >= search.levelMin);

            if (search.levelMax > -1 && search.levelMax < 52)
                candidates = candidates.Where(item => item.Level <= search.levelMax);

            // Quality filter.
            if (search.minQual > 84)
                candidates = candidates.Where(item => item.Quality >= search.minQual);

            // Price filters.
            if (search.priceMin > 1)
                candidates = candidates.Where(item => item.SellPrice >= search.priceMin);

            if (search.priceMax > 0)
                candidates = candidates.Where(item => item.SellPrice <= search.priceMax);

            // Armor type filter.
            if (search.armorType > 0)
                candidates = candidates.Where(item => CheckForArmorType(item, search.armorType));

            // Damage type filter.
            if (search.damageType > 0)
                candidates = candidates.Where(item => CheckForDamageType(item, search.damageType));

            // The native 1.127 market window sends the selected Item Ability in proc.
            // It applies to both usable effects and procs, including the secondary slots.
            if (search.proc > 0)
                candidates = candidates.Where(item => HasLegacyItemAbility(item, search.proc));

            // Bonus filters.
            if (search.bonus1 > 0)
                candidates = ApplyBonusFilter(candidates, search.bonus1, search.bonus1Value);

            if (search.bonus2 > 0)
                candidates = ApplyBonusFilter(candidates, search.bonus2, search.bonus2Value);

            if (search.bonus3 > 0)
                candidates = ApplyBonusFilter(candidates, search.bonus3, search.bonus3Value);

            //[BT]
            if (search.btObjectType > 0)
            {
                if (search.btObjectType == (int)eObjectType.GenericWeapon)
                    candidates = candidates.Where(item =>
                        (item.Object_Type >= (int)eObjectType.GenericWeapon && item.Object_Type <= (int)eObjectType._LastWeapon)
                        || item.Object_Type == (int)eObjectType.Shield
                        || item.Object_Type == (int)eObjectType.Instrument);
                else if (search.btObjectType == (int)eObjectType._FirstArmor)
                    candidates = candidates.Where(item =>
                        item.Object_Type >= (int)eObjectType._FirstArmor && item.Object_Type <= (int)eObjectType._LastArmor);
                else
                    candidates = candidates.Where(item => item.Object_Type == search.btObjectType);
            }
            if (search.btItemType > 0)
            {
                // character class is not the Player, but their search filter.
                // if a character like Merc or Infil search the two hand slot, it should return right or left hand weapons they can place there
                // but Shadowblades and Berserkers are ignored because they can equip two handed weapons.
                if (search.characterClass != 0 && search.btItemType == (int)eInventorySlot.TwoHandWeapon &&
                    BTUtils.IsDualWielderWithoutTwoHandSlot(characterClass: (eCharacterClass)search.characterClass))
                {
                    search.btItemType = (int)eInventorySlot.RightHandWeapon;
                }

                if (search.btItemType == (int)eInventorySlot.LeftHandWeapon)
                {
                    candidates = candidates.Where(item =>
                        item.Item_Type == search.btItemType ||
                        (GlobalConstants.IsWeapon(item.Object_Type) && item.Hand == 2 && item.Item_Type != (int)eInventorySlot.DistanceWeapon));
                }
                else if (search.btItemType == (int)eInventorySlot.RightHandWeapon)
                {
                    candidates = candidates.Where(item =>
                        item.Item_Type == search.btItemType ||
                        (GlobalConstants.IsWeapon(item.Object_Type) && (item.Hand == 0 || item.Hand == 2 && item.Object_Type != (int)eObjectType.Shield) && item.Item_Type != (int)eInventorySlot.DistanceWeapon));
                }
                else if (search.btItemType == (int)eInventorySlot.TwoHandWeapon)
                {
                    candidates = candidates.Where(item =>
                        item.Item_Type == search.btItemType ||
                        (GlobalConstants.IsWeapon(item.Object_Type) && item.Hand == 1 &&
                         item.Item_Type != (int)eInventorySlot.DistanceWeapon));
                }
                else
                {
                    candidates = candidates.Where(item => item.Item_Type == search.btItemType);
                }
            }
            if (search.btMinUtility > 0)
                candidates = candidates.Where(item => item.Utility >= search.btMinUtility);
            if (search.btBonus1Type > 0) {
                candidates = candidates.Where(item =>
                    (item.Bonus1Type == search.btBonus1Type && item.Bonus1 >= search.btBonus1Value)
                    || (item.Bonus2Type == search.btBonus1Type && item.Bonus2 >= search.btBonus1Value)
                    || (item.Bonus3Type == search.btBonus1Type && item.Bonus3 >= search.btBonus1Value)
                    || (item.Bonus4Type == search.btBonus1Type && item.Bonus4 >= search.btBonus1Value)
                    || (item.Bonus5Type == search.btBonus1Type && item.Bonus5 >= search.btBonus1Value)
                    || (item.Bonus6Type == search.btBonus1Type && item.Bonus6 >= search.btBonus1Value)
                    || (item.Bonus7Type == search.btBonus1Type && item.Bonus7 >= search.btBonus1Value)
                    || (item.Bonus8Type == search.btBonus1Type && item.Bonus8 >= search.btBonus1Value)
                    || (item.Bonus9Type == search.btBonus1Type && item.Bonus9 >= search.btBonus1Value)
                    || (item.Bonus10Type == search.btBonus1Type && item.Bonus10 >= search.btBonus1Value));
            }
            if (search.btBonus2Type > 0) {
                candidates = candidates.Where(item =>
                    (item.Bonus1Type == search.btBonus2Type && item.Bonus1 >= search.btBonus2Value)
                    || (item.Bonus2Type == search.btBonus2Type && item.Bonus2 >= search.btBonus2Value)
                    || (item.Bonus3Type == search.btBonus2Type && item.Bonus3 >= search.btBonus2Value)
                    || (item.Bonus4Type == search.btBonus2Type && item.Bonus4 >= search.btBonus2Value)
                    || (item.Bonus5Type == search.btBonus2Type && item.Bonus5 >= search.btBonus2Value)
                    || (item.Bonus6Type == search.btBonus2Type && item.Bonus6 >= search.btBonus2Value)
                    || (item.Bonus7Type == search.btBonus2Type && item.Bonus7 >= search.btBonus2Value)
                    || (item.Bonus8Type == search.btBonus2Type && item.Bonus8 >= search.btBonus2Value)
                    || (item.Bonus9Type == search.btBonus2Type && item.Bonus9 >= search.btBonus2Value)
                    || (item.Bonus10Type == search.btBonus2Type && item.Bonus10 >= search.btBonus2Value));
            }
            if (search.btBonus3Type > 0) {
                candidates = candidates.Where(item =>
                    (item.Bonus1Type == search.btBonus3Type && item.Bonus1 >= search.btBonus3Value) 
                    || (item.Bonus2Type == search.btBonus3Type && item.Bonus2 >= search.btBonus3Value)
                    || (item.Bonus3Type == search.btBonus3Type && item.Bonus3 >= search.btBonus3Value)
                    || (item.Bonus4Type == search.btBonus3Type && item.Bonus4 >= search.btBonus3Value)
                    || (item.Bonus5Type == search.btBonus3Type && item.Bonus5 >= search.btBonus3Value)
                    || (item.Bonus6Type == search.btBonus3Type && item.Bonus6 >= search.btBonus3Value)
                    || (item.Bonus7Type == search.btBonus3Type && item.Bonus7 >= search.btBonus3Value)
                    || (item.Bonus8Type == search.btBonus3Type && item.Bonus8 >= search.btBonus3Value)
                    || (item.Bonus9Type == search.btBonus3Type && item.Bonus9 >= search.btBonus3Value)
                    || (item.Bonus10Type == search.btBonus3Type && item.Bonus10 >= search.btBonus3Value));
            }
            if (search.btDamageType > 0)
            {
                candidates = candidates.Where(item => item.Type_Damage == search.btDamageType);
            }
            if (search.btUsableOnly)
            {
                candidates = candidates.Where(item => BTUtils.IsItemGoodForPlayer(player, item.Template));
            }
            else if (search.characterClass != 0)
            {
                candidates = candidates.Where(item => BTUtils.IsItemGoodForClass(search.characterClass, item.Template));
            }

            // HandFilter:
            // 0 = Any
            // 1 = Two-Handed
            // 2 = Left Hand
            // 3 = Main Hand Only

            // However, in the database:
            // 0 = Main
            // 1 = Two-Handed
            // 2 = Left Hand
            int handFilter = search.btHandFilter;
            if (handFilter == 0 && search.btUseableInLeftHandOnly)
                handFilter = 2;

            if (handFilter == 1)
            {
                candidates = candidates.Where(item =>
                    GlobalConstants.IsWeapon(item.Object_Type) && item.Hand == 1);
            }
            else if (handFilter == 2)
            {
                candidates = candidates.Where(item =>
                    GlobalConstants.IsWeapon(item.Object_Type) && item.Hand == 2);
            }
            else if (handFilter == 3)
            {
                candidates = candidates.Where(item =>
                    GlobalConstants.IsWeapon(item.Object_Type) && item.Hand == 0);
            }

            if (!string.IsNullOrEmpty(search.btProcType))
            {
                if (ItemSpellTypeCache.TryGetSpellIds(search.btProcType, out IReadOnlySet<int> procSpellIds))
                    candidates = candidates.Where(item =>
                        procSpellIds.Contains(item.ProcSpellID) || procSpellIds.Contains(item.ProcSpellID1));
                else
                    candidates = [];
            }
            if (!string.IsNullOrEmpty(search.btChargeType))
            {
                if (ItemSpellTypeCache.TryGetSpellIds(search.btChargeType, out IReadOnlySet<int> chargeSpellIds))
                    candidates = candidates.Where(item =>
                        chargeSpellIds.Contains(item.SpellID) || chargeSpellIds.Contains(item.SpellID1));
                else
                    candidates = [];
            }

            return candidates;
        }

        private static bool HasLegacyItemAbility(DbInventoryItem item, int itemAbilityId)
        {
            if (itemAbilityId is 25 or 64)
            {
                bool hasProc = item.ProcSpellID > 0 || item.ProcSpellID1 > 0;
                bool isDefensiveProcContainer = GlobalConstants.IsArmor(item.Object_Type)
                    || item.Object_Type == (int)eObjectType.Shield;

                return hasProc && (itemAbilityId == 64) == isDefensiveProcContainer;
            }

            return MatchesLegacyItemAbility(itemAbilityId, item.SpellID)
                || MatchesLegacyItemAbility(itemAbilityId, item.SpellID1)
                || MatchesLegacyItemAbility(itemAbilityId, item.ProcSpellID)
                || MatchesLegacyItemAbility(itemAbilityId, item.ProcSpellID1);
        }

        private static bool MatchesLegacyItemAbility(int itemAbilityId, int spellId)
        {
            return ItemSpellTypeCache.TryGetSpellType(spellId, out eSpellType spellType)
                && ItemSpellTypeCache.MatchesLegacyItemAbility(itemAbilityId, spellType);
        }

        /// <summary>
        /// Apply bonus filter based on bonus type
        /// </summary>
        private IEnumerable<DbInventoryItem> ApplyBonusFilter(IEnumerable<DbInventoryItem> items, int bonusType, int bonusValue)
        {
            switch (bonusType)
            {
                case 1: // Stats.
                    return items.Where(item => CheckForBonus(item, bonusValue));
                case 2: // Skills.
                    return items.Where(item => CheckForSkill(item, bonusValue));
                case 3: // Power.
                    return items.Where(item => CheckForPower(item, bonusValue));
                case 4: // HP.
                    return items.Where(item => CheckForHP(item, bonusValue));
                case 5: // Resists.
                    return items.Where(item => CheckForResist(item, bonusValue));
                default:
                    return [];
            }
        }

        protected virtual bool CheckForHP(DbInventoryItem item, int hp)
        {
            if (hp > 0)
            {
                if ((item.ExtraBonusType == (int)eProperty.MaxHealth && item.ExtraBonus >= hp) ||
                    (item.Bonus1Type == (int)eProperty.MaxHealth && item.Bonus1 >= hp) ||
                    (item.Bonus2Type == (int)eProperty.MaxHealth && item.Bonus2 >= hp) ||
                    (item.Bonus3Type == (int)eProperty.MaxHealth && item.Bonus3 >= hp) ||
                    (item.Bonus4Type == (int)eProperty.MaxHealth && item.Bonus4 >= hp) ||
                    (item.Bonus5Type == (int)eProperty.MaxHealth && item.Bonus5 >= hp) ||
                    (item.Bonus6Type == (int)eProperty.MaxHealth && item.Bonus6 >= hp) ||
                    (item.Bonus7Type == (int)eProperty.MaxHealth && item.Bonus7 >= hp) ||
                    (item.Bonus8Type == (int)eProperty.MaxHealth && item.Bonus8 >= hp) ||
                    (item.Bonus9Type == (int)eProperty.MaxHealth && item.Bonus9 >= hp) ||
                    (item.Bonus10Type == (int)eProperty.MaxHealth && item.Bonus10 >= hp))
                    return true;
            }

            return false;
        }

        protected virtual bool CheckForPower(DbInventoryItem item, int power)
        {
            if (power > 0)
            {
                if ((item.ExtraBonusType == (int)eProperty.MaxMana && item.ExtraBonus >= power) ||
                    (item.Bonus1Type == (int)eProperty.MaxMana && item.Bonus1 >= power) ||
                    (item.Bonus2Type == (int)eProperty.MaxMana && item.Bonus2 >= power) ||
                    (item.Bonus3Type == (int)eProperty.MaxMana && item.Bonus3 >= power) ||
                    (item.Bonus4Type == (int)eProperty.MaxMana && item.Bonus4 >= power) ||
                    (item.Bonus5Type == (int)eProperty.MaxMana && item.Bonus5 >= power) ||
                    (item.Bonus6Type == (int)eProperty.MaxMana && item.Bonus6 >= power) ||
                    (item.Bonus7Type == (int)eProperty.MaxMana && item.Bonus7 >= power) ||
                    (item.Bonus8Type == (int)eProperty.MaxMana && item.Bonus8 >= power) ||
                    (item.Bonus9Type == (int)eProperty.MaxMana && item.Bonus9 >= power) ||
                    (item.Bonus10Type == (int)eProperty.MaxMana && item.Bonus10 >= power))
                    return true;
            }

            return false;
        }

        protected virtual bool CheckForArmorType(DbInventoryItem item, int type)
        {
            switch (type)
            {
                case 1:
                    return item.Object_Type == (int)eObjectType.Cloth;
                case 2:
                    return item.Object_Type == (int)eObjectType.Leather;
                case 3:
                    return item.Object_Type == (int)eObjectType.Studded;
                case 4:
                    return item.Object_Type == (int)eObjectType.Chain;
                case 5:
                    return item.Object_Type == (int)eObjectType.Plate;
                case 6:
                    return item.Object_Type == (int)eObjectType.Reinforced;
                case 7:
                    return item.Object_Type == (int)eObjectType.Scale;
                default:
                    log.Error("There has been an unexpected type passed to CheckForArmorType: " + type);
                    ChatUtil.SendErrorMessage(m_searchPlayer, "Unhandled armor type (" + type + ") specified in search!");
                    //m_searchHasError = true;
                    return false;
            }
        }

        protected virtual bool CheckForResist(DbInventoryItem item, int resist)
        {
            switch (resist)
            {
                case 0: return CheckForProperty(item, (int)eProperty.Resist_Body);
                case 1: return CheckForProperty(item, (int)eProperty.Resist_Cold);
                case 2: return CheckForProperty(item, (int)eProperty.Resist_Heat);
                case 3: return CheckForProperty(item, (int)eProperty.Resist_Energy);
                case 4: return CheckForProperty(item, (int)eProperty.Resist_Matter);
                case 5: return CheckForProperty(item, (int)eProperty.Resist_Spirit);
                case 6: return CheckForProperty(item, (int)eProperty.Resist_Thrust);
                case 7: return CheckForProperty(item, (int)eProperty.Resist_Crush);
                case 8: return CheckForProperty(item, (int)eProperty.Resist_Slash);

                default:

                    log.Error("There has been an unexpected resist passed to CheckForResist: " + resist);
                    ChatUtil.SendErrorMessage(m_searchPlayer, "Unhandled resist (" + resist + ") specified in search!");
                    //m_searchHasError = true;
                    break;
            }

            return false;
        }


        protected virtual bool CheckForSkill(DbInventoryItem item, int skill)
        {
            if (skill > 0)
            {
                switch (skill)
                {
                    case 1: return CheckForProperty(item, (int)eProperty.Skill_Slashing);
                    case 2: return CheckForProperty(item, (int)eProperty.Skill_Thrusting);
                    case 8: return CheckForProperty(item, (int)eProperty.Skill_Parry);
                    case 14: return CheckForProperty(item, (int)eProperty.Skill_Sword);
                    case 16: return CheckForProperty(item, (int)eProperty.Skill_Hammer);
                    case 17: return CheckForProperty(item, (int)eProperty.Skill_Axe);
                    case 18: return CheckForProperty(item, (int)eProperty.Skill_Left_Axe);
                    case 19: return CheckForProperty(item, (int)eProperty.Skill_Stealth);
                    case 26: return CheckForProperty(item, (int)eProperty.Skill_Spear);
                    case 29: return CheckForProperty(item, (int)eProperty.Skill_Mending);
                    case 30: return CheckForProperty(item, (int)eProperty.Skill_Augmentation);
                    case 33: return CheckForProperty(item, (int)eProperty.Skill_Crushing);
                    case 34: return CheckForProperty(item, (int)eProperty.Skill_Pacification);
                    case 37: return CheckForProperty(item, (int)eProperty.Skill_Subterranean); // this is cave magic
                    case 38: return CheckForProperty(item, (int)eProperty.Skill_Darkness);
                    case 39: return CheckForProperty(item, (int)eProperty.Skill_Suppression);
                    case 42: return CheckForProperty(item, (int)eProperty.Skill_Runecarving);
                    case 43: return CheckForProperty(item, (int)eProperty.Skill_Shields);
                    case 46: return CheckForProperty(item, (int)eProperty.Skill_Flexible_Weapon);
                    case 47: return CheckForProperty(item, (int)eProperty.Skill_Staff);
                    case 48: return CheckForProperty(item, (int)eProperty.Skill_Summoning);
                    case 50: return CheckForProperty(item, (int)eProperty.Skill_Stormcalling);
                    case 62: return CheckForProperty(item, (int)eProperty.Skill_BeastCraft);
                    case 64: return CheckForProperty(item, (int)eProperty.Skill_Polearms);
                    case 65: return CheckForProperty(item, (int)eProperty.Skill_Two_Handed);
                    case 66: return CheckForProperty(item, (int)eProperty.Skill_Fire);
                    case 67: return CheckForProperty(item, (int)eProperty.Skill_Wind);
                    case 68: return CheckForProperty(item, (int)eProperty.Skill_Cold);
                    case 69: return CheckForProperty(item, (int)eProperty.Skill_Earth);
                    case 70: return CheckForProperty(item, (int)eProperty.Skill_Light);
                    case 71: return CheckForProperty(item, (int)eProperty.Skill_Matter);
                    case 72: return CheckForProperty(item, (int)eProperty.Skill_Body);
                    case 73: return CheckForProperty(item, (int)eProperty.Skill_Spirit);
                    case 74: return CheckForProperty(item, (int)eProperty.Skill_Mind);
                    case 75: return CheckForProperty(item, (int)eProperty.Skill_Void);
                    case 76: return CheckForProperty(item, (int)eProperty.Skill_Mana);
                    case 77: return CheckForProperty(item, (int)eProperty.Skill_Dual_Wield);
                    case 78: return CheckForProperty(item, (int)eProperty.Skill_Archery); // was composite bow
                    case 82: return CheckForProperty(item, (int)eProperty.Skill_Battlesongs);
                    case 83: return CheckForProperty(item, (int)eProperty.Skill_Enhancement);
                    case 84: return CheckForProperty(item, (int)eProperty.Skill_Enchantments);
                    case 88: return CheckForProperty(item, (int)eProperty.Skill_Rejuvenation);
                    case 89: return CheckForProperty(item, (int)eProperty.Skill_Smiting);

                    case 90: return CheckForProperty(item, (int)eProperty.Skill_Long_bows) || 
                                    CheckForProperty(item, (int)eProperty.Skill_Composite) || 
                                    CheckForProperty(item, (int)eProperty.Skill_RecurveBow); //  archery?  

                    case 91: return CheckForProperty(item, (int)eProperty.Skill_Cross_Bows);
                    case 97: return CheckForProperty(item, (int)eProperty.Skill_Chants); // chants?
                    case 98: return CheckForProperty(item, (int)eProperty.Skill_Instruments);
                    case 101: return CheckForProperty(item, (int)eProperty.Skill_Blades);
                    case 102: return CheckForProperty(item, (int)eProperty.Skill_Blunt);
                    case 103: return CheckForProperty(item, (int)eProperty.Skill_Piercing);
                    case 104: return CheckForProperty(item, (int)eProperty.Skill_Large_Weapon);
                    case 105: return CheckForProperty(item, (int)eProperty.Skill_Mentalism);
                    case 106: return CheckForProperty(item, (int)eProperty.Skill_Regrowth);
                    case 107: return CheckForProperty(item, (int)eProperty.Skill_Nurture);
                    case 108: return CheckForProperty(item, (int)eProperty.Skill_Nature);
                    case 109: return CheckForProperty(item, (int)eProperty.Skill_Music);
                    case 110: return CheckForProperty(item, (int)eProperty.Skill_Celtic_Dual);
                    case 112: return CheckForProperty(item, (int)eProperty.Skill_Celtic_Spear);
                    case 113: return CheckForProperty(item, (int)eProperty.Skill_Archery); // was recurve bow
                    case 114: return CheckForProperty(item, (int)eProperty.Skill_Valor);
                    case 116: return CheckForProperty(item, (int)eProperty.Skill_Pathfinding);
                    case 117: return CheckForProperty(item, (int)eProperty.Skill_Envenom);
                    case 118: return CheckForProperty(item, (int)eProperty.Skill_Critical_Strike);
                    case 120: return CheckForProperty(item, (int)eProperty.Skill_DeathSight);
                    case 121: return CheckForProperty(item, (int)eProperty.Skill_Pain_working);
                    case 122: return CheckForProperty(item, (int)eProperty.Skill_Death_Servant);
                    case 123: return CheckForProperty(item, (int)eProperty.Skill_SoulRending);
                    case 124: return CheckForProperty(item, (int)eProperty.Skill_HandToHand);
                    case 125: return CheckForProperty(item, (int)eProperty.Skill_Scythe);
                    case 126: return CheckForProperty(item, (int)eProperty.Skill_BoneArmy);
                    case 127: return CheckForProperty(item, (int)eProperty.Skill_Arboreal);
                    case 129: return CheckForProperty(item, (int)eProperty.Skill_Creeping);
                    case 130: return CheckForProperty(item, (int)eProperty.Skill_Verdant);
                    case 133: return CheckForProperty(item, (int)eProperty.Skill_OdinsWill);
                    case 134: return CheckForProperty(item, (int)eProperty.Skill_SpectralGuard) || CheckForProperty(item, (int)eProperty.Skill_SpectralForce);
                    case 135: return CheckForProperty(item, (int)eProperty.Skill_PhantasmalWail);
                    case 136: return CheckForProperty(item, (int)eProperty.Skill_EtherealShriek);
                    case 137: return CheckForProperty(item, (int)eProperty.Skill_ShadowMastery);
                    case 138: return CheckForProperty(item, (int)eProperty.Skill_VampiiricEmbrace);
                    case 139: return CheckForProperty(item, (int)eProperty.Skill_Dementia);
                    case 140: return CheckForProperty(item, (int)eProperty.Skill_Witchcraft);
                    case 141: return CheckForProperty(item, (int)eProperty.Skill_Cursing);
                    case 142: return CheckForProperty(item, (int)eProperty.Skill_Hexing);
                    case 147: return CheckForProperty(item, (int)eProperty.Skill_FistWraps);
                    case 148: return CheckForProperty(item, (int)eProperty.Skill_MaulerStaff);

                    case 300: return CheckForProperty(item, (int)eProperty.Skill_Slashing) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Thrusting) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Crushing) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Shields) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Flexible_Weapon) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Staff) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Polearms) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Two_Handed) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Dual_Wield) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Long_bows) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Composite) ||
                                        CheckForProperty(item, (int)eProperty.Skill_RecurveBow) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Cross_Bows) ||
                                        CheckForProperty(item, (int)eProperty.Skill_FistWraps) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Sword) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Hammer) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Axe) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Left_Axe) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Spear) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Archery) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Blades) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Blunt) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Piercing) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Large_Weapon) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Celtic_Dual) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Celtic_Spear) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Critical_Strike) ||
                                        CheckForProperty(item, (int)eProperty.Skill_HandToHand) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Archery) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Scythe) ||
                                        CheckForProperty(item, (int)eProperty.AllMeleeWeaponSkills) ||
                                        CheckForProperty(item, (int)eProperty.AllDualWieldingSkills) ||
                                        CheckForProperty(item, (int)eProperty.AllArcherySkills) ||
                                        CheckForProperty(item, (int)eProperty.Skill_MaulerStaff);

                    case 303: return CheckForProperty(item, (int)eProperty.Skill_Fire) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Wind) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Cold) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Earth) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Matter) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Body) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Spirit) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Mind) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Enhancement) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Rejuvenation) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Smiting) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Chants) ||
                                        CheckForProperty(item, (int)eProperty.Skill_DeathSight) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Pain_working) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Death_Servant) ||
                                        CheckForProperty(item, (int)eProperty.Skill_SoulRending) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Mending) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Augmentation) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Pacification) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Subterranean) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Darkness) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Suppression) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Runecarving) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Summoning) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Stormcalling) ||
                                        CheckForProperty(item, (int)eProperty.Skill_BeastCraft) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Light) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Void) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Mana) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Mentalism) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Regrowth) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Nurture) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Nature) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Music) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Valor) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Pathfinding) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Envenom) ||
                                        CheckForProperty(item, (int)eProperty.Skill_BoneArmy) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Arboreal) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Creeping) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Verdant) ||
                                        CheckForProperty(item, (int)eProperty.Skill_OdinsWill) ||
                                        CheckForProperty(item, (int)eProperty.Skill_SpectralGuard) ||
                                        CheckForProperty(item, (int)eProperty.Skill_SpectralForce) ||
                                        CheckForProperty(item, (int)eProperty.Skill_PhantasmalWail) ||
                                        CheckForProperty(item, (int)eProperty.Skill_EtherealShriek) ||
                                        CheckForProperty(item, (int)eProperty.Skill_ShadowMastery) ||
                                        CheckForProperty(item, (int)eProperty.Skill_VampiiricEmbrace) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Dementia) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Witchcraft) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Cursing) ||
                                        CheckForProperty(item, (int)eProperty.Skill_Hexing) ||
                                        CheckForProperty(item, (int)eProperty.AllMagicSkills);

                    default:

                        log.Error("There has been an unexpected skill passed to CheckForSkill: " + skill);
                        ChatUtil.SendErrorMessage(m_searchPlayer, "Unhandled skill (" + skill + ") specified in search!");
                        //m_searchHasError = true;
                        break;
                }

            }

            return false;
        }


        protected virtual bool CheckForBonus(DbInventoryItem item, int bonus)
        {
            if (bonus > 0)
            {
                switch (bonus)
                {
                    case 0: return CheckForProperty(item, (int)eProperty.Strength);
                    case 1: return CheckForProperty(item, (int)eProperty.Constitution);
                    case 2: return CheckForProperty(item, (int)eProperty.Dexterity);
                    case 3: return CheckForProperty(item, (int)eProperty.Quickness);
                    case 4: return CheckForProperty(item, (int)eProperty.Piety);
                    case 5: return CheckForProperty(item, (int)eProperty.Empathy);
                    case 6: return CheckForProperty(item, (int)eProperty.Intelligence);
                    case 7: return CheckForProperty(item, (int)eProperty.Charisma);

                    case 8: return CheckForProperty(item, (int)eProperty.Dexterity) ||
                                    CheckForProperty(item, (int)eProperty.Intelligence) ||
                                    CheckForProperty(item, (int)eProperty.Charisma) ||
                                    CheckForProperty(item, (int)eProperty.Acuity) ||
                                    CheckForProperty(item, (int)eProperty.Empathy) ||
                                    CheckForProperty(item, (int)eProperty.Piety);

                    case 9:
                        {
                            for (int i = (int)eProperty.ToABonus_First; i <= (int)eProperty.ToABonus_Last; i++)
                            {
                                if (CheckForProperty(item, i))
                                    return true;
                            }

                            return false;
                        }

                    case 10: return CheckForProperty(item, (int)eProperty.PowerPool);
                    case 11: return CheckForProperty(item, (int)eProperty.HealingEffectiveness);
                    case 12: return CheckForProperty(item, (int)eProperty.SpellDuration);
                    case 13: return CheckForProperty(item, (int)eProperty.ArmorFactor);
                    case 14: return CheckForProperty(item, (int)eProperty.CastingSpeed);
                    case 15: return CheckForProperty(item, (int)eProperty.MeleeSpeed);
                    case 16: return CheckForProperty(item, (int)eProperty.ArcherySpeed);

                    case 17: return CheckForProperty(item, (int)eProperty.StrCapBonus) ||
                                    CheckForProperty(item, (int)eProperty.DexCapBonus) ||
                                    CheckForProperty(item, (int)eProperty.ConCapBonus) ||
                                    CheckForProperty(item, (int)eProperty.QuiCapBonus) ||
                                    CheckForProperty(item, (int)eProperty.IntCapBonus) ||
                                    CheckForProperty(item, (int)eProperty.PieCapBonus) ||
                                    CheckForProperty(item, (int)eProperty.EmpCapBonus) ||
                                    CheckForProperty(item, (int)eProperty.ChaCapBonus) ||
                                    CheckForProperty(item, (int)eProperty.AcuCapBonus) ||
                                    CheckForProperty(item, (int)eProperty.MaxHealthCapBonus) ||
                                    CheckForProperty(item, (int)eProperty.PowerPoolCapBonus);

                    case 18: return CheckForProperty(item, (int)eProperty.MaxHealthCapBonus);
                    case 19: return CheckForProperty(item, (int)eProperty.BuffEffectiveness);

                    case 20:
                        {
                            // Catacombs - for DOL this is customized to special skills not included 
                            // in other searches -Tolakram

                            for (int i = (int)eProperty.MaxSpeed; i <= (int)eProperty.Acuity; i++)
                            {
                                if (CheckForProperty(item, i))
                                    return true;
                            }

                            for (int i = (int)eProperty.EvadeChance; i <= (int)eProperty.ToHitBonus; i++)
                            {
                                if (CheckForProperty(item, i))
                                    return true;
                            }

                            for (int i = (int)eProperty.DPS; i <= (int)eProperty.MaxProperty; i++)
                            {
                                if (CheckForProperty(item, i))
                                    return true;
                            }

                            return false;
                        }

                    default:

                        log.Error("There has been an unexpected bonus passed to CheckForBonus: " + bonus);
                        ChatUtil.SendErrorMessage(m_searchPlayer, "Unhandled bonus type (" + bonus + ") specified in search!");
                        //m_searchHasError = true;
                        break;
                }
            }

            return false;
        }

        protected virtual bool CheckForDamageType(DbInventoryItem item, int damageType)
        {
            if (GlobalConstants.IsWeapon(item.Object_Type))
            {
                if (damageType >= 1 && damageType <= 3)
                {
                    return damageType == item.Type_Damage;
                }
                else
                {
                    log.Error("There has been an unexpected bonus passed to CheckForDamageType: " + damageType);
                    ChatUtil.SendErrorMessage(m_searchPlayer, "Unhandled damage type (" + damageType + ") specified in search!");
                    //m_searchHasError = true;
                    return false;
                }
            }

            return false;
        }


        protected virtual bool CheckForProperty(DbInventoryItem item, int property)
        {
            if (property > 0)
            {
                if ((item.ExtraBonusType == property && item.ExtraBonus >= 0) ||
                    (item.Bonus1Type == property && item.Bonus1 >= 0) ||
                    (item.Bonus2Type == property && item.Bonus2 >= 0) ||
                    (item.Bonus3Type == property && item.Bonus3 >= 0) ||
                    (item.Bonus4Type == property && item.Bonus4 >= 0) ||
                    (item.Bonus5Type == property && item.Bonus5 >= 0) ||
                    (item.Bonus6Type == property && item.Bonus6 >= 0) ||
                    (item.Bonus7Type == property && item.Bonus7 >= 0) ||
                    (item.Bonus8Type == property && item.Bonus8 >= 0) ||
                    (item.Bonus9Type == property && item.Bonus9 >= 0) ||
                    (item.Bonus10Type == property && item.Bonus10 >= 0))
                    return true;
            }

            return false;
        }



        #region ALL Packet Enumerations

        /*

        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Slot
        // -------------------------------------------------------------------------
        // 0 - Any
        // 8 - Arms
        // 6 - Cloak
        // 3 - Feet
        // 2 - Hands
        // 1 - Head
        // 104 - Instrument
        // 4 - Jewel
        // 101 - Left Hand
        // 7 - Legs
        // 17 - Mythical
        // 9 - Neck
        // 100 - One Handed
        // 103 - Ranged
        // 15 - Ring
        // 105 - Shield
        // 5 - Torso
        // 102 - Two Handed
        // 12 - Waist
        // 106 - Wieldable
        // 13 - Wrist



        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Item Abilities
        // -------------------------------------------------------------------------
        // 0 - Any
        // 17 - Accuracy Boost
        // 2 - Add Spell Radius
        // 9 - Arcane Leadership
        // 5 - Arch Magery
        // 113 - Armor Factor Buff
        // 88 - Armor Factor Debuff
        // 6 - Armor Whiter
        // 80 - Arrogance
        // 7 - Arrogance (Invocation)
        // 18 - Attack Speed Decrease
        // 10 - Aura of Kings
        // 12 - Bedazzled
        // 19 - Bladeturn
        // 20 - Block/Parry Boost
        // 13 - Bolt
        // 3 - Boon of Kings
        // 15 - Buff Shear
        // 35 - Chained Direct Damage
        // 11 - Cheat Death
        // 30 - Comprehension Boost
        // 110 - Cooldown reset
        // 31 - Cost Reduction
        // 74 - Create Item
        // 109 - Cure Mesmerize
        // 44 - Damage Add
        // 38 - Damage Conversion
        // 45 - Damage Reduction
        // 47 - Damage Shield
        // 48 - Damage to Power
        // 64 - Decrease Casting Speed
        // 39 - Defensive Proc
        // 40 - Direct Damage
        // 42 - Disarmed
        // 43 - Disease
        // 82 - Disoriented
        // 86 - Dmg W/Resist Decrease
        // 49 - Damage Over Time
        // 81 - Effectiveness Debuff
        // 53 - Efficient Endurance
        // 54 - Efficient Healing
        // 55 - Enchanter Pet Boost
        // 56 - Endurance Drain
        // 61 - Endurance Heal
        // 58 - Endurance Regen
        // 21 - Evade Boost
        // 22 - Haste
        // 66 - Heal
        // 107 - Heal Over Time
        // 67 - Heal Bonus
        // 106 - Heal Hits Over Time
        // 59 - Health Regen
        // 23 - Ignore Bladeturn
        // 72 - Illusion
        // 94 - Improved Stat Decrease
        // 122 - Improved Stat Enhancements
        // 65 - Increase Attack Speed
        // 33 - Increase Fumble Chance
        // 35 - Increase Mellee Critical
        // 36 - Increase Spell Critical
        // 75 - Level effectiveness
        // 76 - Lifedrain
        // 79 - Lore Debuff
        // 70 - Magic Health Buffer
        // 1 - Mellee Absorption
        // 78 - Mellee Absorsion Debuff
        // 37 - Mellee Damage Boost
        // 24 - Mesmerization Feed
        // 25 - Mesmerize
        // 77 - Mesmerize Duration
        // 96 - Offensive Proc
        // 98 - Omni-Heal
        // 97 - Omni-Lifedrain
        // 26 - Parry
        // 100 - Pet Cast
        // 32 - Pet Scare
        // 71 - Physical Health Buffer
        // 60 - Power Regen
        // 102 - Power Transfer
        // 103 - Powershield
        // 4 - Raise Dead
        // 90 - Rampage
        // 104 - Realm Lore
        // 105 - Recovery
        // 108 - Remove Negative Effect
        // 101 - Replenish Power
        // 111 - Reset Quickcast
        // 27 - Resistence Bonus
        // 87 - Resistence Decrease
        // 112 - Resistance Enhance
        // 123 - Reward Bonus
        // 85 - Shatter illusion
        // 46 - Shield/Damage Return
        // 114 - Siege Lore
        // 116 - Speed Decrease
        // 117 - Speed Decrease W/Debuff
        // 28 - Speed Enhancement
        // 118 - Spell Pulse
        // 119 - Spreadheal
        // 89 - Stat Decrease
        // 92 - Stat Drain
        // 120 - Stat Enhancement
        // 73 - Stealth
        // 84 - Stealth Lore
        // 99 - Stun
        // 29 - Stun Feedback
        // 93 - Style Damage Shield
        // 50 - Summon
        // 51 - Summon Elemental
        // 52 - Summon Turret
        // 121 - Tempest
        // 91 - Vision of Malice
        // 14 - Water Breathing
        // 68 - Wave of Healing
        // 115 - Weaponskill Buff
        // 95 - Weaponskill Debuff
        // 62 - Weight of a Feather




        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Damage Type 
        // -------------------------------------------------------------------------
        // 0 - Any
        // 1 - Crush
        // 2 - Slash
        // 3 - Thrust


        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Armor Class  
        // -------------------------------------------------------------------------
        // 0 - Any
        // 1 - Cloth
        // 2 - Leather
        // 3 - Studded
        // 4 - Chain
        // 5 - Plate
        // 6 - Reinforced
        // 7 - Scale


        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Bonuses  
        // -------------------------------------------------------------------------
        // 0 - Any
        // 27 - Archery Damage
        // 20 - Archery Haste
        // 35 - Artifact
        // 50 - Bladeturn Reinforce
        // 52 - Block (PvE Only)
        // 22 - Bonus AF
        // 14 - Buff Bonus
        // 38 - Concentration
        // 26 - Craft Skill Gain
        // 25 - Craft Speed
        // 43 - Damage Cap Reduction
        // 44 - Death Experience Lost
        // 15 - Debuff Bonus
        // 49 - Defensive Bonus (PvE Only)
        // 17 - Endurance
        // 53 - Evade (PvE Only)
        // 31 - Fatigue Cap
        // 6 - Focus
        // 16 - Heal Bonus
        // 40 - Health Regeneration
        // 4 - Hits
        // 29 - Hits Cap
        // 8 - Mellee Damage
        // 19 - Mellee Haste
        // 62 - Mythical Block
        // 63 - Mythical Coin
        // 66 - Mythical Crowd Cont
        // 71 - Mythical DPS
        // 55 - Mythical Encumbrance
        // 78 - Mythical Endurance Regen
        // 67 - Mythical Essence Re
        // 61 - Mythical Evade
        // 76 - Mythical Health Regeneration
        // 60 - Mythical Parry
        // 80 - Mythical Physical Defense
        // 77 - Mythical Power Regen
        // 72 - Mythical Realm Points
        // 57 - Mythical Resist Cap
        // 68 - Mythical Resist and ??
        // 74 - Mythical Ressurection 
        // 70 - Mythical Run Speed
        // 79 - Mythical Safe Fall
        // 69 - Mythical Siege Damage
        // 58 - Mythical Siege Speed
        // 73 - Mythical Spell Increase
        // 64 - Mythical Stat Cap
        // 75 - Mythical Stat and Ca ??
        // 65 - Mythical Water Breathing
        // 56 - Mythical Water Movement
        // 46 - Negative Effect Duration
        // 51 - Parry (PvE Only)
        // 42 - Piece Ablative (PvE Only)
        // 3 - Power
        // 34 - Power %
        // 30 - Power Cap
        // 41 - Power Regeneration
        // 54 - Reactionary Style Damage
        // 5 - Resist
        // 2 - Skill
        // 9 - Spell Damage
        // 13 - Spell Duration
        // 21 - Spell Haste
        // 32 - Spell Piercing
        // 37 - Spell Power Cost Regeneration
        // 12 - Spell Range
        // 1 - Stat
        // 28 - Stats Cap
        // 47 - Style Cost Reduction
        // 10 - Style damage
        // 48 - To-Hit Bonus (PvE Only)


        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Bonuses Values - Artifact 
        // ------------------------------------------------------------------------- 
        // 0 - Any
        // 1 - Arcane Siphon
        // 7 - Bonus BP
        // 5 - Bonus Gold
        // 6 - Bonus RP
        // 4 - Bonus XP
        // 2 - Conversion
        // 3 - Radiant Aura


        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Bonuses Values - Craft Skill Gain 
        // ------------------------------------------------------------------------- 
        // 0 - Any
        // 4 - Alchemy
        // 2 - Armorcrafting
        // 12 - Fletching
        // 13 - Spellcraft
        // 11 - Tailoring
        // 1 - Weaponcrafting


        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Bonuses Values - Craft Speed 
        // ------------------------------------------------------------------------- 
        // 0 - Any
        // 4 - Alchemy
        // 2 - Armorcrafting
        // 12 - Fletching
        // 13 - Spellcraft
        // 11 - Tailoring
        // 1 - Weaponcrafting


        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Bonuses Values - Focus (Albion)
        // ------------------------------------------------------------------------- 
        // 0 - Any
        // 304 - All Spell Lines
        // 72 - Body Magic
        // 68 - Cold Magic
        // 122 - Death Servant
        // 120 - Deathsight
        // 69 - Earth Magic
        // 66 - Fire Magic
        // 71 - Matter Magic
        // 74 - Mind Magic
        // 121 - Painworking
        // 73 - Spirit Magic
        // 67 - Wind Magic

        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Bonuses Values - Mythical Resist Cap
        // ------------------------------------------------------------------------- 
        // 0 - Any
        // 16 - Body
        // 12 - Cold
        // 1 - Crush
        // 22 - Energy
        // 10 - Heat
        // 15 - Matter
        // 2 - Slash
        // 17 - Spirit
        // 3 - Thrust


        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Bonuses Values - Mythical Resist And ???
        // ------------------------------------------------------------------------- 
        // 0 - Any
        // 16 - Body
        // 12 - Cold
        // 1 - Crush
        // 22 - Energy
        // 10 - Heat
        // 15 - Matter
        // 2 - Slash
        // 17 - Spirit
        // 3 - Thrust



        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Bonuses Values - Mythical Stat Cap
        // ------------------------------------------------------------------------- 
        // 65535 - Any
        // 15 - All Stats
        // 10 - Acuity
        // 7 - Charisma
        // 2 - Constitution
        // 64 - Dexterity
        // 6 - Empathy
        // 4 - Intelligence
        // 5 - Piety
        // 3 - Quickness
        // 0 - Strength


        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Bonuses Values - Mythical Stat And Ca???
        // ------------------------------------------------------------------------- 
        // 65535 - Any
        // 15 - All Stats
        // 10 - Acuity
        // 7 - Charisma
        // 2 - Constitution
        // 64 - Dexterity
        // 6 - Empathy
        // 4 - Intelligence
        // 5 - Piety
        // 3 - Quickness
        // 0 - Strength


        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Bonuses Values - Resist
        // ------------------------------------------------------------------------- 
        // 0 - Any
        // 16 - Body
        // 12 - Cold
        // 1 - Crush
        // 22 - Energy
        // 10 - Heat
        // 15 - Matter
        // 2 - Slash
        // 17 - Spirit
        // 3 - Thrust


        // -------------------------------------------------------------------------
        // Market Explorer Packets Debug - Bonuses Values - Skill (Albion)
        // -------------------------------------------------------------------------
        // 0 - Any
        // 302 - All Archery
        // 303 - All Casting
        // 301 - All Dual wield
        // 300 - All Primary Melee
        // 146 - Aura manipulation
        // 72 - Body Magic
        // 68 - Cold Magic
        // 118 - Critical Strinke
        // 91 - Crossbow
        // 33 - Crush
        // 122 - Death Servant
        // 120 - Deathsight
        // 77 - Dual wield
        // 69 - Earth Magic
        // 83 - Enhancements
        // 117 - Envenom
        // 66 - Fire Magic
        // 147 - Fist Wraps
        // 46 - Flex Weapons
        // 98 - Instruments
        // 145 - Magnetism
        // 71 - Matter Magic
        // 148 - Mauler Staff
        // 74 - Mind Magic
        // 121 - Painworking
        // 8 - Parry
        // 64 - Polearm
        // 144 - Power Strikes
        // 88 - Rejuvenation
        // 43 - Shield
        // 1 - Slash
        // 89 - Smiting
        // 123 - Soulrending
        // 73 - Spirit Magic
        // 47 - Staff
        // 19 - Stealth
        // 2 - Thrust
        // 65 - Two Handed
        // 67 - Wind Magic


        */
        #endregion


    }

}
