using System;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Language;

namespace DOL.GS
{
    public static class AtlasROGManager
    {
        private static DbItemTemplate beadTemplate = null;
        
        private static string _currencyID = ServerProperties.Properties.ALT_CURRENCY_ID;

        public static void GenerateROG(GameLiving living)
        {
            GenerateROG(living, false, (byte)(living.Level + 3));
        }   

        public static void GenerateROG(GameLiving living, byte itemLevel)
        {
            GenerateROG(living, false, itemLevel);
        }

        public static void GenerateROG(GameLiving living, bool useEventColor)
        {
            GenerateROG(living, useEventColor, (byte)(living.Level + 3));
        }
        public static void GenerateROG(GameLiving living, bool UseEventColors, byte itemLevel)
        {
            if (living != null && living is GamePlayer)
            {
                GamePlayer player = living as GamePlayer;
                eRealm realm = player.Realm;
                eCharacterClass charclass = (eCharacterClass)player.CharacterClass.ID;

                GeneratedUniqueItem item = null;
                item = new GeneratedUniqueItem(realm, charclass, itemLevel);
                item.AllowAdd = true;
                item.IsTradable = true;

                if (UseEventColors)
                {
                    eColor color = eColor.White;

                    switch (realm)
                    {
                        case eRealm.Hibernia:
                            color = eColor.Green_4;
                            break;
                        case eRealm.Albion:
                            color = eColor.Red_4;
                            break;
                        case eRealm.Midgard:
                            color = eColor.Blue_4;
                            break;
                    }

                    item.Color = (int)color;
                }
                
                DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(item);
                invitem.IsROG = true;
                player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.PickupObject.YouGet", invitem.Name), eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

        }
        public static GeneratedUniqueItem GetROG(bool UseEventColors, byte itemLevel, eRealm realm, eCharacterClass charclass)
        {

            GeneratedUniqueItem item = null;
            item = new GeneratedUniqueItem(realm, charclass, itemLevel);
            item.AllowAdd = true;
            item.IsTradable = true;
            item.PackSize = 1;


            if (UseEventColors)
            {
                eColor color = eColor.White;

                switch (realm)
                {
                    case eRealm.Hibernia:
                        color = eColor.Green_4;
                        break;
                    case eRealm.Albion:
                        color = eColor.Red_4;
                        break;
                    case eRealm.Midgard:
                        color = eColor.Blue_4;
                        break;
                }

                item.Color = (int)color;
            }
            return item;
        }

        public static void GenerateMinimumUtilityROG(GameLiving living, byte minimumUtility)
        {
            if (living != null && living is GamePlayer)
            {
                GamePlayer player = living as GamePlayer;
                eRealm realm = player.Realm;
                eCharacterClass charclass = (eCharacterClass)player.CharacterClass.ID;

                GeneratedUniqueItem item = null;
                item = new GeneratedUniqueItem(realm, charclass, (byte)(living.Level+1), minimumUtility);
                item.AllowAdd = true;
                item.IsTradable = true;

                DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(item);
                invitem.IsROG = true;
                player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.PickupObject.YouGet", invitem.Name), eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }


        public static void GenerateJewel(GameLiving living, byte itemLevel, int minimumUtility = 0)
        {
            if (living != null && living is GamePlayer)
            {
                GamePlayer player = living as GamePlayer;
                eRealm realm = player.Realm;
                eCharacterClass charclass = (eCharacterClass) player.CharacterClass.ID;

                GeneratedUniqueItem item = null;
                
                if(minimumUtility > 0)
                    item = new GeneratedUniqueItem(realm, charclass, itemLevel, eObjectType.Magical, minimumUtility);
                else
                    item = new GeneratedUniqueItem(realm, charclass, itemLevel, eObjectType.Magical);
                
                item.AllowAdd = true;
                item.IsTradable = true;

                DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(item);
                invitem.IsROG = true;
                player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
                player.Out.SendMessage(
                    LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.PickupObject.YouGet",
                        invitem.Name), eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }

        public static void GenerateReward(GameLiving living, int amount)
        {
        }

        public static GeneratedUniqueItem GenerateMonsterLootROG(eRealm realm, eCharacterClass charClass, byte level, bool isFrontierKill)
        {
            GeneratedUniqueItem item = null;
            
            if(isFrontierKill)
                item = new GeneratedUniqueItem(realm, charClass, level, level - Util.Random(-5,10));
            else
                item = new GeneratedUniqueItem(realm, charClass, level, level - Util.Random(15,20));
            
            item.AllowAdd = true;
            item.IsTradable = true;
            //item.CapUtility(level);
            return item;
            
        }

        /// <summary>
        /// Generates ROG loot for players killing NPCs in enemy frontier zones
        /// Only generates Armor or Weapons (no jewelry), with quality 95-98%, max level 49
        /// </summary>
        public static GeneratedUniqueItem GenerateEnemyFrontierROG(eRealm playerRealm, eCharacterClass charClass, byte npcLevel, GamePlayer killerPlayer)
        {
            // Ensure max level is 49
            byte itemLevel = Math.Min(npcLevel, (byte)49);
            
            // 50/50 chance between armor and weapon (class-appropriate)
            eObjectType objectType;
            if (Util.Random(100) < 50)
            {
                // Generate class-appropriate armor
                objectType = GetClassAppropriateArmor(playerRealm, charClass, itemLevel);
            }
            else
            {
                // Generate class-appropriate weapon
                objectType = GetClassAppropriateWeapon(playerRealm, charClass, killerPlayer);
            }
            
            GeneratedUniqueItem item = new GeneratedUniqueItem(playerRealm, charClass, itemLevel, objectType);
            
            // Set quality range to 95-98%
            item.Quality = Util.Random(95, 98);
            
            // Cap utility at 50 for enemy frontier ROG items
            if (item.GetTotalUtility() > 50)
            {
                // Reduce bonuses proportionally to achieve max 50 utility
                double scaleFactor = 50.0 / item.GetTotalUtility();
                ScaleItemBonuses(item, scaleFactor);
            }
            
            // Prevent crafting enhancements by marking as already enhanced
            item.Description = item.Description + " | Cannot Be Upgraded";
            item.IsTradable = true;
            item.AllowAdd = true;
            
            return item;
        }

        /// <summary>
        /// 50/50 class-appropriate armor or weapon, used by the endgame ROG roll
        /// </summary>
        internal static eObjectType GetEndgameObjectType(eRealm realm, eCharacterClass charClass, byte level, GamePlayer player)
        {
            return Util.Chance(50)
                ? GetClassAppropriateArmor(realm, charClass, level)
                : GetClassAppropriateWeapon(realm, charClass, player);
        }

        /// <summary>
        /// Gets class-appropriate armor type for the given realm and class
        /// </summary>
        private static eObjectType GetClassAppropriateArmor(eRealm realm, eCharacterClass charClass, byte level)
        {
            switch (realm)
            {
                case eRealm.Albion:
                    return GeneratedUniqueItem.GetAlbionArmorType(charClass, level);
                case eRealm.Midgard:
                    return GeneratedUniqueItem.GetMidgardArmorType(charClass, level);
                case eRealm.Hibernia:
                    return GeneratedUniqueItem.GetHiberniaArmorType(charClass, level);
                default:
                    return eObjectType.GenericArmor;
            }
        }

        /// <summary>
        /// Gets class-appropriate weapon type for the given realm and class
        /// </summary>
        private static eObjectType GetClassAppropriateWeapon(eRealm realm, eCharacterClass charClass, GamePlayer player)
        {
            if (Properties.ROG_USE_PLAYER_SPEC)
            {
                switch (realm)
                {
                    case eRealm.Albion:
                        return GeneratedUniqueItem.GetAlbionWeaponUseSpec(player);
                    case eRealm.Midgard:
                        return GeneratedUniqueItem.GetMidgardWeaponUseSpec(player);
                    case eRealm.Hibernia:
                        return GeneratedUniqueItem.GetHiberniaWeaponUseSpec(player);
                    default:
                        return eObjectType.GenericWeapon;
                }
            }
            else
            {
                switch (realm)
                {
                    case eRealm.Albion:
                        return GeneratedUniqueItem.GetAlbionWeapon(charClass);
                    case eRealm.Midgard:
                        return GeneratedUniqueItem.GetMidgardWeapon(charClass);
                    case eRealm.Hibernia:
                        return GeneratedUniqueItem.GetHiberniaWeapon(charClass);
                    default:
                        return eObjectType.GenericWeapon;
                }
            }
        }

        /// <summary>
        /// Scales all bonuses on an item by a given factor to reduce utility
        /// </summary>
        private static void ScaleItemBonuses(GeneratedUniqueItem item, double scaleFactor)
        {
            // Scale all bonus values proportionally
            if (item.Bonus1 > 0) item.Bonus1 = Math.Max(1, (int)(item.Bonus1 * scaleFactor));
            if (item.Bonus2 > 0) item.Bonus2 = Math.Max(1, (int)(item.Bonus2 * scaleFactor));
            if (item.Bonus3 > 0) item.Bonus3 = Math.Max(1, (int)(item.Bonus3 * scaleFactor));
            if (item.Bonus4 > 0) item.Bonus4 = Math.Max(1, (int)(item.Bonus4 * scaleFactor));
            if (item.Bonus5 > 0) item.Bonus5 = Math.Max(1, (int)(item.Bonus5 * scaleFactor));
            if (item.Bonus6 > 0) item.Bonus6 = Math.Max(1, (int)(item.Bonus6 * scaleFactor));
            if (item.Bonus7 > 0) item.Bonus7 = Math.Max(1, (int)(item.Bonus7 * scaleFactor));
            if (item.Bonus8 > 0) item.Bonus8 = Math.Max(1, (int)(item.Bonus8 * scaleFactor));
            if (item.Bonus9 > 0) item.Bonus9 = Math.Max(1, (int)(item.Bonus9 * scaleFactor));
            if (item.Bonus10 > 0) item.Bonus10 = Math.Max(1, (int)(item.Bonus10 * scaleFactor));
            
            // Scale extra bonuses if they exist
            if (item.ExtraBonus > 0) item.ExtraBonus = Math.Max(1, (int)(item.ExtraBonus * scaleFactor));
            
            // Scale any cap bonuses
            if (item.BonusLevel > 0) item.BonusLevel = Math.Max(1, (int)(item.BonusLevel * scaleFactor));
        }

        public static DbItemUnique GenerateBeadOfRegeneration()
        {
            if(beadTemplate == null)
                beadTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("Bead_Of_Regeneration");
            
            DbItemUnique item = new DbItemUnique(beadTemplate);
            
            return item;
        }
    }
}
