using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace Blackthorn.GS
{ 
    public class AlphaTrainer : GameTrainer
    {
        #region Weapon IDs - LvL 5 Reward - ALBION
        public const string WEAPON_ID_ARMSMAN = "slash_sword_item";
        public const string WEAPON_ID_CABALIST = "cabalist_item";
        public const string WEAPON_ID_CLERIC = "crush_sword_item";
        public const string WEAPON_ID_FRIAR = "friar_item";
        //public const string WEAPON_ID_HERETIC = "heretic_item";
        public const string WEAPON_ID_INFILTRATOR = "slash_sword_item";
        public const string WEAPON_ID_MERCENARY = "slash_sword_item";
        public const string WEAPON_ID_MINSTREL = "dbe_828953";
        public const string WEAPON_ID_NECROMANCER = "necromancer_item";
        public const string WEAPON_ID_PALADIN = "twohand_sword_item";
        public const string WEAPON_ID_REAVER = "reaver_item";
        public const string WEAPON_ID_SORCERER = "sorcerer_item";
        public const string WEAPON_ID_THEURGIST = "theurgist_item";
        public const string WEAPON_ID_WIZARD = "wizard_item";
        public const string WEAPON_ID_SCOUT = "scout_item";
        #endregion

        #region Weapon IDs - LvL 5 Reward - HIBERNIA
        public const string WEAPON_ID_ANIMIST = "animist_item";
        public const string WEAPON_ID_BARD = "bard_item";
        public const string WEAPON_ID_DRUID = "druid_item";
        public const string WEAPON_ID_WARDEN = "warden_item";
        //public const string WEAPON_ID_BAINSHEE = "bainshee_item";
        //public const string WEAPON_ID_VAMPIIR = "vampiir_item";
        public const string WEAPON_ID_ENCHANTER = "enchanter_item";
        public const string WEAPON_ID_ELDRITCH = "eldritch_item";
        public const string WEAPON_ID_MENTALIST = "mentalist_item";
        public const string WEAPON_ID_VALEWALKER = "valewalker_item";
        public const string WEAPON_ID_HERO = "hero_item";
        public const string WEAPON_ID_BLADEMASTER = "blademaster_item";
        public const string WEAPON_ID_CHAMPION = "champion_item";
        public const string WEAPON_ID_NIGHTSHADE = "nightshade_item";
        public const string WEAPON_ID_RANGER = "ranger_item";
        #endregion

        #region Weapon IDs - LvL 5 Reward - MIDGARD
        public const string WEAPON_ID_BERSERKER = "dbe_156112";
        public const string WEAPON_ID_BONEDANCER = "dbe_848218";
        public const string WEAPON_ID_HEALER = "dbe_368738";
        public const string WEAPON_ID_HUNTER = "hunter_item";
        public const string WEAPON_ID_RUNEMASTER = "dbe_135621";
        public const string WEAPON_ID_SAVAGE = "dbe_873030";
        public const string WEAPON_ID_SHAMAN = "dbe_264192";
        public const string WEAPON_ID_SKALD = "dbe_57503";
        public const string WEAPON_ID_SPIRITMASTER = "dbe_960847";
        public const string WEAPON_ID_THANE = "dbe_437923";
        public const string WEAPON_ID_WARRIOR = "dbe_518329";
        //public const string WEAPON_ID_VALKYRIE = "valkyrie_item";
        public const string WEAPON_ID_SHADOWBLADE = "dbe_563582";
        //public const string WEAPON_ID_WARLOCK = "warlock_item";
        #endregion

        private class ClassChoice
        {
            public eCharacterClass ClassId;
            public string DisplayName;
            public string WeaponId;
        }
        /// <summary>
        /// Constructs a new GameTrainer
        /// </summary>
        public AlphaTrainer()
        {
            
        }
        /// <summary>
        /// Constructs a new GameTrainer that will also train Champion levels
        /// </summary>
        public AlphaTrainer(eChampionTrainerType championTrainerType)
        {
            m_championTrainerType = championTrainerType;
        }

        #region Class Choices ALBION, HIBERNIA, MIDGARD
        private static readonly List<ClassChoice> AlbionClasses = new()
        {
            new() { ClassId = eCharacterClass.Armsman, DisplayName = "Armsman", WeaponId = WEAPON_ID_ARMSMAN },
            new() { ClassId = eCharacterClass.Cabalist, DisplayName = "Cabalist", WeaponId = WEAPON_ID_CABALIST },
            new() { ClassId = eCharacterClass.Cleric, DisplayName = "Cleric", WeaponId = WEAPON_ID_CLERIC },
            new() { ClassId = eCharacterClass.Friar, DisplayName = "Friar", WeaponId = WEAPON_ID_FRIAR },
            //new() { ClassId = eCharacterClass.Heretic, DisplayName = "Heretic", WeaponId = WEAPON_ID_HERETIC },
            new() { ClassId = eCharacterClass.Infiltrator, DisplayName = "Infiltrator", WeaponId = WEAPON_ID_INFILTRATOR },
            new() { ClassId = eCharacterClass.Mercenary, DisplayName = "Mercenary", WeaponId = WEAPON_ID_MERCENARY },
            new() { ClassId = eCharacterClass.Minstrel, DisplayName = "Minstrel", WeaponId = WEAPON_ID_MINSTREL },
            new() { ClassId = eCharacterClass.Necromancer, DisplayName = "Necromancer", WeaponId = WEAPON_ID_NECROMANCER },
            new() { ClassId = eCharacterClass.Paladin, DisplayName = "Paladin", WeaponId = WEAPON_ID_PALADIN },
            new() { ClassId = eCharacterClass.Reaver, DisplayName = "Reaver", WeaponId = WEAPON_ID_REAVER },
            new() { ClassId = eCharacterClass.Sorcerer, DisplayName = "Sorcerer", WeaponId = WEAPON_ID_SORCERER },
            new() { ClassId = eCharacterClass.Theurgist, DisplayName = "Theurgist", WeaponId = WEAPON_ID_THEURGIST },
            new() { ClassId = eCharacterClass.Wizard, DisplayName = "Wizard", WeaponId = WEAPON_ID_WIZARD },
            new() { ClassId = eCharacterClass.Scout, DisplayName = "Scout", WeaponId = WEAPON_ID_SCOUT },
        };

        private static readonly List<ClassChoice> HiberniaClasses = new()
        {
            new() { ClassId = eCharacterClass.Animist, DisplayName = "Animist", WeaponId = WEAPON_ID_ANIMIST },
            new() { ClassId = eCharacterClass.Bard, DisplayName = "Bard", WeaponId = WEAPON_ID_BARD },
            new() { ClassId = eCharacterClass.Druid, DisplayName = "Druid", WeaponId = WEAPON_ID_DRUID },
            new() { ClassId = eCharacterClass.Warden, DisplayName = "Warden", WeaponId = WEAPON_ID_WARDEN },
            //new() { ClassId = eCharacterClass.Bainshee, DisplayName = "Bainshee", WeaponId = WEAPON_ID_BAINSHEE },
            //new() { ClassId = eCharacterClass.Vampiir, DisplayName = "Vampiir", WeaponId = WEAPON_ID_VAMPIIR },
            new() { ClassId = eCharacterClass.Enchanter, DisplayName = "Enchanter", WeaponId = WEAPON_ID_ENCHANTER },
            new() { ClassId = eCharacterClass.Eldritch, DisplayName = "Eldritch", WeaponId = WEAPON_ID_ELDRITCH },
            new() { ClassId = eCharacterClass.Mentalist, DisplayName = "Mentalist", WeaponId = WEAPON_ID_MENTALIST },
            new() { ClassId = eCharacterClass.Valewalker, DisplayName = "Valewalker", WeaponId = WEAPON_ID_VALEWALKER },
            new() { ClassId = eCharacterClass.Hero, DisplayName = "Hero", WeaponId = WEAPON_ID_HERO },
            new() { ClassId = eCharacterClass.Blademaster, DisplayName = "Blademaster", WeaponId = WEAPON_ID_BLADEMASTER },
            new() { ClassId = eCharacterClass.Champion, DisplayName = "Champion", WeaponId = WEAPON_ID_CHAMPION },
            new() { ClassId = eCharacterClass.Nightshade, DisplayName = "Nightshade", WeaponId = WEAPON_ID_NIGHTSHADE },
            new() { ClassId = eCharacterClass.Ranger, DisplayName = "Ranger", WeaponId = WEAPON_ID_RANGER },
        };

        private static readonly List<ClassChoice> MidgardClasses = new()
        {
            new() { ClassId = eCharacterClass.Berserker, DisplayName = "Berserker", WeaponId = WEAPON_ID_BERSERKER },
            new() { ClassId = eCharacterClass.Bonedancer, DisplayName = "Bonedancer", WeaponId = WEAPON_ID_BONEDANCER },
            new() { ClassId = eCharacterClass.Healer, DisplayName = "Healer", WeaponId = WEAPON_ID_HEALER },
            new() { ClassId = eCharacterClass.Hunter, DisplayName = "Hunter", WeaponId = WEAPON_ID_HUNTER },
            new() { ClassId = eCharacterClass.Runemaster, DisplayName = "Runemaster", WeaponId = WEAPON_ID_RUNEMASTER },
            new() { ClassId = eCharacterClass.Savage, DisplayName = "Savage", WeaponId = WEAPON_ID_SAVAGE },
            new() { ClassId = eCharacterClass.Shaman, DisplayName = "Shaman", WeaponId = WEAPON_ID_SHAMAN },
            new() { ClassId = eCharacterClass.Skald, DisplayName = "Skald", WeaponId = WEAPON_ID_SKALD },
            new() { ClassId = eCharacterClass.Spiritmaster, DisplayName = "Spiritmaster", WeaponId = WEAPON_ID_SPIRITMASTER },
            new() { ClassId = eCharacterClass.Thane, DisplayName = "Thane", WeaponId = WEAPON_ID_THANE },
            new() { ClassId = eCharacterClass.Warrior, DisplayName = "Warrior", WeaponId = WEAPON_ID_WARRIOR },
            //new() { ClassId = eCharacterClass.Valkyrie, DisplayName = "Valkyrie", WeaponId = WEAPON_ID_VALKYRIE },
            new() { ClassId = eCharacterClass.Shadowblade, DisplayName = "Shadowblade", WeaponId = WEAPON_ID_SHADOWBLADE },
            //new() { ClassId = eCharacterClass.Warlock, DisplayName = "Warlock", WeaponId = WEAPON_ID_WARLOCK },
        };
        #endregion

        internal static bool CanPromoteToClass(GamePlayer player, eCharacterClass targetClass)
        {
            var baseClass = ScriptMgr.FindCharacterBaseClass((int)targetClass);
            var pickedClass = ScriptMgr.FindCharacterClass((int)targetClass);

            if (baseClass == null || (eCharacterClass)baseClass.ID == targetClass)
                return false;

            if (player.Level < 5 || player.CharacterClass.ID != baseClass.ID)
                return false;

            if (!pickedClass.EligibleRaces.Exists(s => s.ID == (eRace)player.Race))
                return false;

            if (GlobalConstants.CLASS_GENDER_CONSTRAINTS_DICT.TryGetValue(targetClass, out eGender gender) && gender != player.Gender)
                return false;

            return true;
        }

        private List<ClassChoice> GetAvailablePromotions(GamePlayer player)
        {
            List<ClassChoice> classList = player.Realm switch
            {
                eRealm.Albion => AlbionClasses,
                eRealm.Hibernia => HiberniaClasses,
                eRealm.Midgard => MidgardClasses,
                _ => null
            };

            if (classList == null)
                return new List<ClassChoice>();

            return classList.Where(c => CanPromoteToClass(player, c.ClassId)).ToList();
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player) || !BlackthornUtils.IsTest)
                return false;

            if (player.Level < 5)
            {
                player.Out.SendMessage(
                    "Welcome, adventurer!\nIf you seek greater power, I can help you reach [level 5]. Whisper 'level 5' or click the link whenever you are ready.",
                    eChatType.CT_System, eChatLoc.CL_PopupWindow);
                return true;
            }

            var availablePromotions = GetAvailablePromotions(player);

            if (availablePromotions.Count > 0)
            {
                string msg = "Choose your class by clicking a link or whispering the name:\n";
                for (int i = 0; i < availablePromotions.Count; i++)
                {
                    // Format: [1. Armsman]
                    msg += $"[{i + 1}. {availablePromotions[i].DisplayName}]\n";
                }
                player.Out.SendMessage(msg, eChatType.CT_System, eChatLoc.CL_PopupWindow);
                return true;
            }

            if (player.Level != 50 && player.Level >= 5 && !CanPromoteToClass(player, (eCharacterClass)player.CharacterClass.ID))
            {
                SayTo(player, "I am also offering players the ability to instantly level to [level 50]. Whisper 'level 50' or click the link whenever you are ready.");
            }
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text))
                return false;

            if (source is not BTPlayer player || player.Level == 50)
                return false;

            if (!BlackthornUtils.IsTest) return false;

            var availablePromotions = GetAvailablePromotions(player);

            // check if player clicks on a class-link (for example "[1. Armsman]")
            foreach (var (choice, idx) in availablePromotions.Select((c, i) => (c, i)))
            {
                string linkText = $"{idx + 1}. {choice.DisplayName}";
                if (text.Equals(linkText, StringComparison.OrdinalIgnoreCase) ||
                    text.Equals($"[{linkText}]", StringComparison.OrdinalIgnoreCase))
                {
                    OnInstantLevel5Response(player, (byte)(idx + 1), availablePromotions);
                    return true;
                }
            }

            // Check for class name (name only, without number)
            var classChoice = availablePromotions.FirstOrDefault(c =>
                c.DisplayName.Equals(text, StringComparison.OrdinalIgnoreCase));
            if (classChoice != null)
            {
                int idx = availablePromotions.IndexOf(classChoice) + 1;
                OnInstantLevel5Response(player, (byte)idx, availablePromotions);
                return true;
            }

            if (text.Equals("level 5", StringComparison.OrdinalIgnoreCase))
            {
                player.Out.SendCustomDialog("Are you sure to proceed to level 5?\nYou will lose your current equipment!", (p, response) =>
                {
                    if (response == 0x01)
                    {
                        OnInstantLevel5Response(p, 1, GetAvailablePromotions(p));
                        if (availablePromotions.Count > 0)
                        {
                            string msg = "Choose your class by clicking a link or whispering the name:\n";
                            for (int i = 0; i < availablePromotions.Count; i++)
                            {
                                // Format: [1. Armsman]
                                msg += $"[{i + 1}. {availablePromotions[i].DisplayName}]\n";
                            }
                            player.Out.SendMessage(msg, eChatType.CT_System, eChatLoc.CL_PopupWindow);
                        }
                    }
                });
                return true;
            }

            // Level 50 Shortcut
            if (text.Equals("level 50", StringComparison.OrdinalIgnoreCase) && !CanPromoteToClass(player, (eCharacterClass)player.CharacterClass.ID))
            {
                player.Out.SendCustomDialog("WARNING: You won't be able to undo i50!", OnInstantLevel50Response);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Check if the player chose to level to 5
        /// </summary>
        /// <param name="player">The player object</param>
        /// <param name="response">The reponse chosen from the player</param>
        private void OnInstantLevel5Response(GamePlayer player, byte response, List<ClassChoice> availablePromotions)
        {
            if (response == 0x00)
            {
                return;
            }

            /*
            // dont delete weapons, shields or instruments
            foreach (var item in player.Inventory.EquippedItems)
            {
                if (
                    (item.Object_Type < (int)eObjectType._FirstWeapon || item.Object_Type > (int)eObjectType._LastWeapon)
                    && item.Object_Type != (int)eObjectType.Shield
                    && item.Object_Type != (int)eObjectType.Instrument
                )
                {
                    player.Inventory.RemoveItem(item);
                }
            }

            foreach (var item in player.Inventory.AllItems)
            {
                if (item.Name.Contains("Personal") || item.Name.Contains("Training", StringComparison.CurrentCultureIgnoreCase)) continue;
                player.Inventory.RemoveItem(item);
            }*/

            if (availablePromotions != null && availablePromotions.Count > 0 && response > 0 && response <= availablePromotions.Count)
            {
                var chosen = availablePromotions[response - 1];

                PromotePlayer(
                    player,
                    (int)chosen.ClassId,
                    $"You have chosen the path of the {chosen.DisplayName}.",
                    null
                );

                if (!string.IsNullOrEmpty(chosen.WeaponId))
                {
                    var itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(chosen.WeaponId);
                    if (itemTemplate != null)
                    {
                        player.ReceiveItem(this, chosen.WeaponId);
                    }
                    else
                    {
                        LootGeneratorUniqueItem.GenerateWeaponsForClass((eCharacterClass)chosen.ClassId, player);
                    }
                }
                else
                {
                    LootGeneratorUniqueItem.GenerateWeaponsForClass((eCharacterClass)chosen.ClassId, player);
                }

                if (player.Level < 10 && player.CharacterClass.HasAdvancedFromBaseClass())
                {
                    player.Out.SendMessage("For this beta period we are also offering players the ability to instantly level to Level 10, do you wish to [proceed]?\n\nI am also offering players the ability to instantly level to [level 50].", eChatType.CT_Say, eChatLoc.CL_PopupWindow);
                }
            }

            player.Level = 5;

            List<eInventorySlot> bodySlots = new List<eInventorySlot>();
            bodySlots.Add(eInventorySlot.ArmsArmor);
            bodySlots.Add(eInventorySlot.FeetArmor);
            bodySlots.Add(eInventorySlot.HandsArmor);
            bodySlots.Add(eInventorySlot.HeadArmor);
            bodySlots.Add(eInventorySlot.LegsArmor);
            bodySlots.Add(eInventorySlot.TorsoArmor);

            eRealm realm = player.Realm;
            eCharacterClass charclass = (eCharacterClass)player.CharacterClass.ID;
            eObjectType armorType = LootGeneratorUniqueItem.GetArmorType(realm, charclass, (byte)(player.Level));
            List<DbInventoryItem> newItems = new List<DbInventoryItem>();
            foreach (eInventorySlot islot in bodySlots)
            {
                GeneratedUniqueItem item = null;
                item = new GeneratedUniqueItem(realm, charclass, player.Level, armorType, islot);
                item.AllowAdd = true;
                item.IsTradable = false;
                item.Price = 1;
                item.Quality = 100;
                GameServer.Database.AddObject(item);
                DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(item);
                newItems.Add(invitem);
                if (player.Inventory.GetItem(islot) == null)
                {
                    player.Inventory.AddItem(islot, invitem);
                }
                else
                {
                    player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
                }
            }

            List<eInventorySlot> jewelSlots = new List<eInventorySlot>();
            jewelSlots.Add(eInventorySlot.Neck);
            jewelSlots.Add(eInventorySlot.Cloak);

            foreach (eInventorySlot islot in jewelSlots)
            {
                GeneratedUniqueItem item = null;
                item = new GeneratedUniqueItem(realm, charclass, player.Level, eObjectType.Magical, islot);
                item.AllowAdd = true;
                item.IsTradable = false;
                item.Price = 1;
                item.Quality = 100;
                //item.CapUtility(81);
                GameServer.Database.AddObject(item);
                DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(item);
                newItems.Add(invitem);
                if (player.Inventory.GetItem(islot) == null)
                {
                    player.Inventory.AddItem(islot, invitem);
                }
                else
                {
                    player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
                }
            }

            player.Health = player.MaxHealth;
            player.Endurance = player.Endurance;
            player.Mana = player.MaxMana;

            player.Out.SendUpdatePlayer();
            player.Out.SendUpdatePoints();
            player.Out.SendCharStatsUpdate();
            player.Out.SendUpdateCraftingSkills();
            player.Out.SendInventoryItemsUpdate(newItems);
            player.BroadcastLivingEquipmentUpdate();
            player.UpdatePlayerStatus();
            player.SaveIntoDatabase();

            if (player.CharacterClass.HasAdvancedFromBaseClass())
            {
                player.Out.SendMessage($"You have been equipped with a starter suit of armor and weapons appropriate for your level {player.Level} {player.CharacterClass.Name}.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            }
            else
            {
                player.Out.SendMessage($"You have to decide which class your want to be! Speak with the Alpha Trainer to choose your class.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Check if the player chose to level to 50
        /// </summary>
        /// <param name="player">The player object</param>
        /// <param name="response">The reponse chosen from the player</param>
        private void OnInstantLevel50Response(GamePlayer player, byte response)
        {
            if (response == 0x00)
            {
                return;
            }

            //clear all items in inventory/equipped to remove starter items.. uhh
            foreach (var item in player.Inventory.EquippedItems)
            {
                player.Inventory.RemoveItem(item);
            }
            foreach (var item in player.Inventory.AllItems)
            {
                if (item.Name.Contains("Personal")) continue;
                player.Inventory.RemoveItem(item);
            }

            player.Level = 50;
            player.SetPrimaryCraftingSkill(eCraftingSkill.WeaponCrafting);
            player.GainRealmPoints(514000 - player.RealmPoints, false);
            player.GainBountyPoints(10000, false);
            player.AddMoney(EMoneySource.AlphaTrainerGrant, Money.GetMoney(0, 10, 0, 0, 0));
            foreach (var ee in Enum.GetValues(typeof(eCraftingSkill)).Cast<eCraftingSkill>())
            {
                if (player.GetCraftingSkillValue(ee) < 1500)
                {
                    player.GainCraftingSkill(ee, 1500 - player.GetCraftingSkillValue(ee));
                }
            }

            List<eInventorySlot> bodySlots = new List<eInventorySlot>();
            bodySlots.Add(eInventorySlot.ArmsArmor);
            bodySlots.Add(eInventorySlot.FeetArmor);
            bodySlots.Add(eInventorySlot.HandsArmor);
            bodySlots.Add(eInventorySlot.HeadArmor);
            bodySlots.Add(eInventorySlot.LegsArmor);
            bodySlots.Add(eInventorySlot.TorsoArmor);

            eRealm realm = player.Realm;
            eCharacterClass charclass = (eCharacterClass)player.CharacterClass.ID;
            eObjectType armorType = LootGeneratorUniqueItem.GetArmorType(realm, charclass, (byte)(player.Level));
            List<DbInventoryItem> newItems = new List<DbInventoryItem>();
            foreach (eInventorySlot islot in bodySlots)
            {
                GeneratedUniqueItem item = null;
                item = new GeneratedUniqueItem(realm, charclass, player.Level, armorType, islot);
                item.AllowAdd = true;
                item.IsTradable = false;
                item.Price = 1;
                item.Quality = 100;
                item.ProcSpellID = 31100;
                //item.CapUtility(81);
                GameServer.Database.AddObject(item);
                DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(item);
                newItems.Add(invitem);
                if (player.Inventory.GetItem(islot) == null)
                {
                    player.Inventory.AddItem(islot, invitem);
                }
                else
                {   
                    player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
                }
            }

            List<eInventorySlot> jewelSlots = new List<eInventorySlot>();
            jewelSlots.Add(eInventorySlot.Neck);
            jewelSlots.Add(eInventorySlot.Cloak);

            foreach (eInventorySlot islot in jewelSlots)
            {
                GeneratedUniqueItem item = null;
                item = new GeneratedUniqueItem(realm, charclass, player.Level, eObjectType.Magical, islot);
                item.AllowAdd = true;
                item.IsTradable = false;
                item.Price = 1;
                item.Quality = 100;
                //item.CapUtility(81);
                GameServer.Database.AddObject(item);
                DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(item);
                newItems.Add(invitem);
                if (player.Inventory.GetItem(islot) == null)
                {
                    player.Inventory.AddItem(islot, invitem);
                }
                else
                {
                    player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
                }
            }

            List<eObjectType> weapons = LootGeneratorUniqueItem.GenerateWeaponsForClass(charclass, player);

            player.Health = player.MaxHealth;
            player.Endurance = player.Endurance;
            player.Mana = player.MaxMana;

            player.Out.SendUpdatePlayer();
            player.Out.SendUpdatePoints();
            player.Out.SendCharStatsUpdate();
            player.Out.SendUpdateCraftingSkills();
            player.Out.SendInventoryItemsUpdate(newItems);
            player.BroadcastLivingEquipmentUpdate();
            player.UpdatePlayerStatus();
            player.SaveIntoDatabase();

            player.Out.SendMessage($"You have been equipped with a starter suit of armor and weapons appropriate for your level {player.Level} {player.CharacterClass.Name}.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
        }

        #region GetExamineMessages
        /// <summary>
        /// Adds messages to ArrayList which are sent when object is targeted
        /// </summary>
        /// <param name="player">GamePlayer that is examining this object</param>
        /// <returns>list with string messages</returns>
        public override IList GetExamineMessages(GamePlayer player)
        {
            string TrainerClassName = string.Empty;
            switch (player.Client.Account.Language)
            {
                case "DE":
                    {
                        var translation = (DbLanguageGameNpc)LanguageMgr.GetTranslation(player.Client.Account.Language, this);

                        if (translation != null)
                        {
                            int index = -1;
                            if (translation.GuildName.Length > 0)
                                index = translation.GuildName.IndexOf("-Ausbilder");
                            if (index >= 0)
                                TrainerClassName = translation.GuildName.Substring(0, index);
                        }
                        else
                        {
                            TrainerClassName = GuildName;
                        }
                    }
                    break;
                default:
                    {
                        int index = -1;
                        if (GuildName.Length > 0)
                            index = GuildName.IndexOf(" Trainer");
                        if (index >= 0)
                            TrainerClassName = GuildName.Substring(0, index);
                    }
                    break;
            }

            IList list = new ArrayList();
            list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.GetExamineMessages.YouTarget",
                                                GetName(0, false, player.Client.Account.Language, this)));
            list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.GetExamineMessages.YouExamine",
                                                GetName(0, false, player.Client.Account.Language, this), GetPronoun(0, true, player.Client.Account.Language),
                                                GetAggroLevelString(player, false), TrainerClassName));
            list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.GetExamineMessages.RightClick"));
            return list;
        }
        #endregion

        /// <summary>
        /// For Recieving Respec Stones.
        /// </summary>
        /// <param name="source"></param>
        /// <param name="item"></param>
        /// <returns></returns>
        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            if (source == null || item == null) return false;

            if (!BlackthornUtils.IsTest) return false;
            GamePlayer player = source as GamePlayer;
            if (player != null)
            {
                if (RespecStoneService.TryHandleTrainerStone(this, player, item))
                    return true;

                switch (item.Id_nb)
                {
                    case "respec_single":
                        {
                            player.Inventory.RemoveCountFromStack(item, 1);
                            InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template);
                            player.RespecAmountSingleSkill++;
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.ReceiveItem.RespecSingle"), eChatType.CT_System, eChatLoc.CL_PopupWindow);
                            return true;
                        }
                    case "respec_full":
                        {
                            player.Inventory.RemoveCountFromStack(item, 1);
                            InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template);
                            player.RespecAmountAllSkill++;
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.ReceiveItem.RespecFull", item.Name), eChatType.CT_System, eChatLoc.CL_PopupWindow);
                            return true;
                        }
                    case "respec_realm":
                        {
                            player.Inventory.RemoveCountFromStack(item, 1);
                            InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template);
                            player.RespecAmountRealmSkill++;
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.ReceiveItem.RespecRealm"), eChatType.CT_System, eChatLoc.CL_PopupWindow);
                            return true;
                        }
                }
            }
            return base.ReceiveItem(source, item);
        }

        /// <summary>
        /// Offer training to the player.
        /// </summary>
        /// <param name="player"></param>
        protected override void OfferTraining(GamePlayer player)
        {
            // Left this here if messaging is ever requested

            //SayTo(player, eChatLoc.CL_ChatWindow, LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.Train.WouldYouLikeTo"));
        }

        /// <summary>
        /// No trainer for disabled classes
        /// </summary>
        /// <returns></returns>
        public override bool AddToWorld()
        {
            // This may need to be checked for accuracy before pushing to the live server
            // Wasn't 100% about this due to differences in DB

            GameNpcInventoryTemplate template = new GameNpcInventoryTemplate();
            switch (Realm)
            {
                case eRealm.Albion:
                    Name = "Albion Trainer";
                    Model = 39;
                    template.AddNPCEquipment(eInventorySlot.HeadArmor, 1290);
                    template.AddNPCEquipment(eInventorySlot.TorsoArmor, 713);
                    template.AddNPCEquipment(eInventorySlot.ArmsArmor, 715);
                    template.AddNPCEquipment(eInventorySlot.LegsArmor, 714);
                    template.AddNPCEquipment(eInventorySlot.HandsArmor, 716);
                    template.AddNPCEquipment(eInventorySlot.FeetArmor, 717);
                    template.AddNPCEquipment(eInventorySlot.Cloak, 4105);
                    break;

                case eRealm.Midgard:
                    Name = "Midgard Trainer";
                    Model = 153;
                    template.AddNPCEquipment(eInventorySlot.HeadArmor, 1291);
                    template.AddNPCEquipment(eInventorySlot.TorsoArmor, 698);
                    template.AddNPCEquipment(eInventorySlot.ArmsArmor, 700);
                    template.AddNPCEquipment(eInventorySlot.LegsArmor, 699);
                    template.AddNPCEquipment(eInventorySlot.HandsArmor, 701);
                    template.AddNPCEquipment(eInventorySlot.FeetArmor, 702);
                    template.AddNPCEquipment(eInventorySlot.Cloak, 4107);
                    break;

                case eRealm.Hibernia:
                    Name = "Hibernia Trainer";
                    Model = 302;
                    template.AddNPCEquipment(eInventorySlot.HeadArmor, 1292);
                    template.AddNPCEquipment(eInventorySlot.TorsoArmor, 739);
                    template.AddNPCEquipment(eInventorySlot.ArmsArmor, 741);
                    template.AddNPCEquipment(eInventorySlot.LegsArmor, 740);
                    template.AddNPCEquipment(eInventorySlot.HandsArmor, 742);
                    template.AddNPCEquipment(eInventorySlot.FeetArmor, 743);
                    template.AddNPCEquipment(eInventorySlot.Cloak, 4109);
                    break;
            }

            Inventory = template.CloseTemplate();
            Flags |= eFlags.PEACE;
            GuildName = "Blackthorn Alpha";
            Level = 75;

            return base.AddToWorld();
        }

        public override eQuestIndicator GetQuestIndicator(GamePlayer player)
	    {
		    return eQuestIndicator.Available;
	    }
    }

}
