using Discord;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.SalvageCalc;
using DOL.GS.Spells;
using DOL.Language;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;

namespace DOL.GS
{
    /// <summary>
    /// This class represents an inventory item
    /// </summary>
    public class GameInventoryItem : DbInventoryItem, IGameInventoryItem, ITranslatableObject {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        public const int SalvageWearPercentPerMobKill = 2;
        public const int SalvageWearCapPercent = 100;

        public GameInventoryItem()
            : base()
        {
        }

        public GameInventoryItem(DbItemTemplate template)
            : base(template)
        {
        }

        public GameInventoryItem(DbItemUnique template)
            : base(template)
        {
        }

        public GameInventoryItem(DbInventoryItem item)
            : base(item)
        {
            OwnerID = item.OwnerID;
            ObjectId = item.ObjectId;
        }

        //blackthorn, force everything to realm 0
        public override int Realm { get
            {
                /*
                if (OwnerID != null && OwnerID.Contains("forsale"))
                {
                    //return (int)eRealm.None;
                    return base.Realm;
                }
                return (int)eRealm.None;*/
                return base.Realm;
            }
            set => base.Realm = value; }
        public virtual LanguageDataObject.eTranslationIdentifier TranslationIdentifier
        {
            get { return LanguageDataObject.eTranslationIdentifier.eItem; }
        }

        /// <summary>
        /// Holds the translation id.
        /// </summary>
        protected string m_translationId = string.Empty;

        /// <summary>
        /// Gets or sets the translation id.
        /// </summary>
        public string TranslationId
        {
            get { return m_translationId; }
            set { m_translationId = (value == null ? "" : value); }
        }

        /// <summary>
        /// Is this a valid item for this player?
        /// </summary>
        /// <param name="player"></param>
        /// <returns></returns>
        public virtual bool CheckValid(GamePlayer player)
        {
            return true;
        }

        /// <summary>
        /// Can this item be saved or loaded from the database?
        /// </summary>
        public virtual bool CanPersist
        {
            get {
                if (Id_nb == DbInventoryItem.BLANK_ITEM)
                    return false;

                return true;
            }
        }

        /// <summary>
        /// Can player equip this item?
        /// </summary>
        /// <param name="player"></param>
        /// <returns></returns>
        public virtual bool CanEquip(GamePlayer player)
        {
            return GameServer.ServerRules.CheckAbilityToUseItem(player, Template);
        }

        #region Create From Object Source

        /// <summary>
        /// This is used to create a PlayerInventoryItem
        /// ClassType will be checked and the approrpiate GameInventoryItem created
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="item"></param>
        /// <returns></returns>
        [Obsolete("Use Create() instead")]
        public static GameInventoryItem Create<T>(DbItemTemplate item)
        {
            return Create(item);
        }

        /// <summary>
        /// This is used to create a PlayerInventoryItem
        /// template.ClassType will be checked and the approrpiate GameInventoryItem created
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="item"></param>
        /// <returns></returns>
        [Obsolete("Use Create() instead")]
        public static GameInventoryItem Create<T>(DbInventoryItem item)
        {
            return Create(item);
        }

        /// <summary>
        /// This is used to create a PlayerInventoryItem
        /// ClassType will be checked and the approrpiate GameInventoryItem created
        /// </summary>
        /// <param name="item"></param>
        /// <returns></returns>
        public static GameInventoryItem Create(DbItemTemplate item)
        {
            string classType = item.ClassType;
            var itemUnique = item as DbItemUnique;

            if (!string.IsNullOrEmpty(classType))
            {
                GameInventoryItem gameItem;
                if (itemUnique != null)
                    gameItem = ScriptMgr.CreateObjectFromClassType<GameInventoryItem, DbItemUnique>(classType, itemUnique);
                else
                    gameItem = ScriptMgr.CreateObjectFromClassType<GameInventoryItem, DbItemTemplate>(classType, item);

                if (gameItem != null)
                    return gameItem;

                if (log.IsWarnEnabled)
                    log.WarnFormat("Failed to construct game inventory item of ClassType {0}!", classType);
            }

            if (itemUnique != null)
                return new GameInventoryItem(itemUnique);

            return new GameInventoryItem(item);
        }

        /// <summary>
        /// This is used to create a PlayerInventoryItem
        /// template.ClassType will be checked and the approrpiate GameInventoryItem created
        /// </summary>
        /// <param name="item"></param>
        /// <returns></returns>
        public static GameInventoryItem Create(DbInventoryItem item)
        {
            string classType = item.Template.ClassType;

            if (!string.IsNullOrEmpty(classType))
            {
                GameInventoryItem gameItem = ScriptMgr.CreateObjectFromClassType<GameInventoryItem, DbInventoryItem>(classType, item);
                if (gameItem != null)
                    return gameItem;

                if (log.IsWarnEnabled)
                    log.WarnFormat("Failed to construct game inventory item of ClassType {0}!", classType);
            }

            var newItem = new GameInventoryItem(item);
            //newItem.ItemData = ItemDataCache.GetItemData(newItem.Id_nb);
            return newItem;
        }

        #endregion

        /// <summary>
        /// Player receives this item (added to players inventory)
        /// </summary>
        /// <param name="player"></param>
        public virtual void OnReceive(GamePlayer player) { }


        /// <summary>
        /// Player loses this item (removed from inventory)
        /// </summary>
        /// <param name="player"></param>
        public virtual void OnLose(GamePlayer player) { }

        public static int GetSalvageWornPercent(DbInventoryItem item)
        {
            if (item == null)
                return 0;

            return Math.Clamp((int)item.SalvageWornPercent, 0, SalvageWearCapPercent);
        }

        public static int GetSalvageUseBonusPercent(DbInventoryItem item)
        {
            return item?.PackageID == "darknessfallsmerchants" ? 0 : GetSalvageWornPercent(item);
        }

        public static void WriteSalvageYieldInfo(ICollection<string> delve, DbInventoryItem item)
        {
            if (delve == null || item == null)
                return;

            int bonusPercent = GetSalvageUseBonusPercent(item);
            if (bonusPercent <= 0)
                return;

            delve.Add($"- Salvage Use Bonus: +{bonusPercent}%");
        }

        public static bool ApplyMobKillSalvageWear(DbInventoryItem item, int wearPercent = SalvageWearPercentPerMobKill)
        {
            if (item == null || item.Count > 1 || !IsSalvageWearEligible(item.Object_Type))
                return false;

            int clampedWearPercent = Math.Clamp(wearPercent, 0, SalvageWearCapPercent);
            if (clampedWearPercent <= 0 || item.SalvageWornPercent >= SalvageWearCapPercent)
                return false;

            int oldWornPercent = item.SalvageWornPercent;
            item.SalvageWornPercent = (byte)Math.Min(SalvageWearCapPercent, oldWornPercent + clampedWearPercent);

            return item.SalvageWornPercent != oldWornPercent;
        }

        public static int ApplyMobKillSalvageWear(GamePlayer player)
        {
            if (player?.Inventory == null)
                return 0;

            int changedCount = 0;

            foreach (DbInventoryItem item in player.Inventory.EquippedItems)
            {
                if (ApplyMobKillSalvageWear(item))
                    changedCount++;
            }

            return changedCount;
        }

        /// <summary>
        /// Drop this item on the ground
        /// </summary>
        /// <param name="player"></param>
        /// <returns></returns>
        public virtual WorldInventoryItem Drop(GamePlayer player)
        {
            PlayerDiscardedWorldInventoryItem worldItem = new(this);
            Point2D loc = player.GetPointFromHeading(player.Heading, 30);
            worldItem.X = loc.X;
            worldItem.Y = loc.Y;
            worldItem.Z = player.Z;
            worldItem.Heading = player.Heading;
            worldItem.CurrentRegionID = player.CurrentRegionID;
            worldItem.CurrentHouse = player.CurrentHouse;

            if (worldItem.CurrentHouse != null)
                worldItem.InHouse = true;

            worldItem.AddOwner(player);
            worldItem.AddToWorld();
            return worldItem;
        }

        /// <summary>
        /// This object is being removed from the world
        /// </summary>
        public virtual void OnRemoveFromWorld()
        {
        } 
        /// <summary>
        /// Player equips this item
        /// </summary>
        /// <param name="player"></param>
        public virtual void OnEquipped(GamePlayer player)
        {
            CheckValid(player);

            SpellCrafting.ApplySpellcraftEnhancementBuffs(this, player);
        }

        /// <summary>
        /// Player unequips this item
        /// </summary>
        /// <param name="player"></param>
        public virtual void OnUnEquipped(GamePlayer player)
        {
            CheckValid(player);

            SpellCrafting.RemoveSpellcraftEnhancementBuffs(this, player);
        }

        /// <summary>
		/// This inventory is used for a spell cast (staves lose condition when spells are cast)
		/// </summary>
		/// <param name="player"></param>
		/// <param name="target"></param>
        public virtual void OnSpellCast(GameLiving owner, GameObject target, Spell spell)
        {
            OnStrikeTarget(owner, target);
        }

        /// <summary>
        /// This inventory strikes an enemy
        /// </summary>
        /// <param name="owner"></param>
        /// <param name="target"></param>
        public virtual void OnStrikeTarget(GameLiving owner, GameObject target)
        {
            if (ConditionPercent > 70 && Util.Chance(ServerProperties.Properties.ITEM_CONDITION_LOSS_CHANCE) && Level >= 2 && owner is GamePlayer player)
            {
                int oldPercent = ConditionPercent;
                ConColor itemColor = ItemConLevelGrid.GetConColor(ItemConLevelGrid.GetConLevel(player.Level, Level));
                if (itemColor != ConColor.Unknown)
                {
                    int con = (int)itemColor;
                    int sub = con + 4;

                    if (oldPercent < 91)
                        sub *= 2;

                    // Subtract condition
                    Condition -= sub;
                    if (Condition < 0)
                        Condition = 0;

                    if (ConditionPercent != oldPercent)
                    {
                        if (ConditionPercent == 90)
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.Attack.CouldRepair", Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        else if (ConditionPercent == 80)
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.Attack.NeedRepair", Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        else if (ConditionPercent == 70)
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.Attack.NeedRepairDire", Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                        player.Out.SendUpdateWeaponAndArmorStats();
                        player.Out.SendInventorySlotsUpdate([(eInventorySlot)SlotPosition]);
                    }
                }
                else
                {
                    log.Error($"itemColor is unknown during conditionCheck for {player.Level} v {Level}");
                }
            }
        }

        /// <summary>
        /// This inventory is struck by an enemy
        /// </summary>
        /// <param name="player"></param>
        /// <param name="enemy"></param>
        public virtual void OnStruckByEnemy(GameLiving owner, GameLiving enemy)
        {
            if (owner is GamePlayer)
            {
                GamePlayer player = owner as GamePlayer;

                if (ConditionPercent > 70 && Util.Chance(ServerProperties.Properties.ITEM_CONDITION_LOSS_CHANCE) && Level >= 2)
                {
                    int oldPercent = ConditionPercent;
                    int con = GameObject.GetConLevel(player.Level, Level);
                    int sub = con + 4;

                    if (oldPercent < 91)
                        sub *= 2;

                    // Subtract condition
                    Condition -= sub;
                    if (Condition < 0)
                        Condition = 0;

                    if (ConditionPercent != oldPercent)
                    {
                        if (ConditionPercent == 90)
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.Attack.CouldRepair", Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        else if (ConditionPercent == 80)
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.Attack.NeedRepair", Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        else if (ConditionPercent == 70)
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.Attack.NeedRepairDire", Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                        player.Out.SendUpdateWeaponAndArmorStats();
                        player.Out.SendInventorySlotsUpdate([(eInventorySlot) SlotPosition]);
                    }
                }
            }
        }

        /// <summary>
        /// Try and use this item
        /// </summary>
        /// <param name="player"></param>
        /// <returns>true if item use is handled here</returns>
        public virtual bool Use(GamePlayer player)
        {
            return false;
        }


        /// <summary>
        /// Combine this item with the target item
        /// </summary>
        /// <param name="player"></param>
        /// <param name="targetItem"></param>
        /// <returns>true if combine is handled here</returns>
        public virtual bool Combine(GamePlayer player, DbInventoryItem targetItem)
        {
            return false;
        }

        public static bool CanPlayerUseMagicalProperties(GamePlayer player, DbInventoryItem item)
        {
            if (player == null || item == null)
                return false;

            if (IsPotion(item))
                return item.LevelRequirement <= 0 || player.LevelToUse >= item.LevelRequirement;

            ConColor itemConLevel = ItemConLevelGrid.GetConColor(ItemConLevelGrid.GetConLevel(player.Level, item.Level));
            return itemConLevel < ConColor.Purple || player.LevelToUse >= 36;
        }

        public static bool ExceedsBolsteredItemLevel(GamePlayer player, DbInventoryItem item)
        {
            return player != null && item != null && !IsPotion(item) && player.Bolstered && item.Level >= player.LevelToUse + 10;
        }

        public static string GetMagicalPropertiesRequirementMessage(GamePlayer player, DbInventoryItem item)
        {
            if (player == null || item == null || CanPlayerUseMagicalProperties(player, item))
                return null;

            if (IsPotion(item) && item.LevelRequirement > 0)
                return $"Magical effects require you to be level {item.LevelRequirement} to use this potion.";

            return "Magical effects require this item to be lower than purple con to you.";
        }

        /// <summary>Shows the minimum activation level even when the inspecting player meets it.</summary>
        public static string GetMagicalPropertiesActivationRule(DbInventoryItem item)
        {
            if (item == null || (item.ProcSpellID <= 0 && item.ProcSpellID1 <= 0 &&
                                 item.SpellID <= 0 && item.SpellID1 <= 0))
                return null;

            int requiredLevel = Math.Max(1, item.LevelRequirement);
            if (!IsPotion(item))
            {
                // Invert the existing equipment con check; level 36 bypasses item con.
                for (requiredLevel = 1; requiredLevel < 36; requiredLevel++)
                {
                    if (ItemConLevelGrid.GetConColor(ItemConLevelGrid.GetConLevel(requiredLevel, item.Level)) < ConColor.Purple)
                        break;
                }
            }

            return $"Magical effects require level {requiredLevel}.";
        }

        public static bool IsPotion(DbInventoryItem item)
        {
            return IsPotion(item.Template);
        }

        public static bool IsPotion(DbItemTemplate item)
        {
            return item.Object_Type == (int)eObjectType.Magical &&
                   (item.Item_Type == (int)eInventorySlot.FirstBackpack || item.Item_Type == 41);
        }
         
        /// <summary>
        /// Delve this item
        /// </summary>
        /// <param name="delve"></param>
        /// <param name="player"></param>
        public virtual void Delve(List<String> delve, GamePlayer player)
        {
            if (player == null)
                return;

            //Show Item Realm Information
            /*
            if (Realm != 0)
            {
                switch (Realm)
                {
                   case 1:
                       delve.Add("Realm: Albion");
                       break;
                   case 2:
                       delve.Add("Realm: Midgard");
                       break;
                   case 3:
                       delve.Add("Realm: Hibernia");
                       break;
                   default:
                       break;
                }
                
                delve.Add(" ");
            }*/
            //**********************************
            //show crafter name
            //**********************************


            if (Description != null && Description != string.Empty)
            {
                delve.Add(Description);
                delve.Add(" ");
            }
            DarknessFallsMerchantDropService.AppendRecoveredDelveInfo(delve, this);
            if (ItemData != null)
            {
                string enhancerDisplay = QualityAssessmentService.GetEnhancerDisplayText(ItemData);
                if (IsCrafted && !string.IsNullOrEmpty(ItemData.CraftedInTown) && !string.IsNullOrEmpty(ItemData.CraftedBy))
                {
                    string msg = $"Crafted by {ItemData.CraftedBy ?? ""} in {ItemData.CraftedInTown}";
                    if (!string.IsNullOrEmpty(enhancerDisplay))
                    {
                        msg += $", Enhanced by {enhancerDisplay}";
                    }
                    delve.Add(msg);
                }
                else if (!string.IsNullOrEmpty(enhancerDisplay))
                {
                    // Dropped items have no crafter line to carry it, so say who enhanced them on its own.
                    delve.Add($"Enhanced by {enhancerDisplay}");
                }

                // Enhance delve top:
                if (!string.IsNullOrEmpty(ItemData.EnhancedBy)
                    || !string.IsNullOrEmpty(ItemData.AlchemyEnhancedBy)
                    || !string.IsNullOrEmpty(ItemData.SpellcraftEnhancedBy))
                {
                    double percent = ((double)QualityAssessmentService.GetSharedQualityAssessmentXP(ItemData) / 100) / QualityAssessmentService.GetPointsNeededForCompletion(ItemData.ItemLevelPreEnhancement);
                    int stage = QualityAssessmentService.GetAwakeningStep(ItemData);
                    delve.Add(stage >= QualityAssessmentService.AwakeningSteps
                        ? "Enhancement stages: all complete"
                        : $"Enhancement stage {stage}/{QualityAssessmentService.AwakeningSteps} ({Math.Min(100, Math.Floor(percent * 100))}%)");
                }

                // Priming runs on its own track from the enhancement above, so an item under both
                // shows both lines.
                if (ItemExtractionService.IsPrimed(this))
                {
                    int primingPointsNeeded = ItemExtractionService.GetPrimingPointsNeeded(this);
                    double primingPercent = primingPointsNeeded > 0
                        ? ItemExtractionService.GetPrimingProgress(this) / primingPointsNeeded
                        : 0;
                    delve.Add($"Extraction Priming: {Math.Floor(primingPercent * 100)}%");
                }
            }
            if ((ItemData == null || !QualityAssessmentService.HasAnyEnhancement(ItemData))
                && (GlobalConstants.IsArmor(Object_Type) || GlobalConstants.IsWeapon(Object_Type) || GlobalConstants.IsInstrument(Object_Type))
                && Level > 0
                && Level < ServerProperties.Properties.ENHANCE_ITEM_LEVEL_MAX
                && (Description == null || !Description.Contains("Cannot Be Upgraded")))
            {
                string baseCraft = CraftingMgr.GetSkillFriendlyName(CraftingMgr.GetCraftingSkill(this));
                delve.Add($"Can be enhanced: {baseCraft}, Spellcrafting and Alchemy, one of each, by crafters who specialize in them.");
            }

            if ((Object_Type >= (int)eObjectType.GenericWeapon) && (Object_Type <= (int)eObjectType._LastWeapon) ||
                Object_Type == (int)eObjectType.Instrument)
            {
                WriteUsableClasses(delve, player.Client);
                WriteMagicalBonuses(delve, player.Client, false);
                DelveWeaponStats(delve, player);
            }

            if (Object_Type >= (int)eObjectType.Cloth && Object_Type <= (int)eObjectType.Scale)
            {
                WriteUsableClasses(delve, player.Client);
                WriteMagicalBonuses(delve, player.Client, false);
                DelveArmorStats(delve, player);
            }

            if (Object_Type == (int)eObjectType.Shield)
            {
                WriteUsableClasses(delve, player.Client);
                WriteMagicalBonuses(delve, player.Client, false);
                DelveShieldStats(delve, player);
            }

            if (!UsesClassicEquipmentDelveStats())
            {
                WriteSalvageYieldInfo(delve, this);
            }

            // Display applied patterns
            WriteAppliedPatterns(delve, player.Client);

            // Enhance delve bottom
            if (ItemData != null && 
                ((!string.IsNullOrEmpty(ItemData.EnhancedBy)
                    || !string.IsNullOrEmpty(ItemData.AlchemyEnhancedBy)
                    || !string.IsNullOrEmpty(ItemData.SpellcraftEnhancedBy)) && ItemData.QualityAssessmentCompleted == false))
            {
                delve.Add(" ");
                var thresholds = QualityAssessmentService.GetItemThresholds(ItemData.ItemLevelPreEnhancement);
                delve.Add("Wear this item and defeat green or harder foes, or players, to complete its stages!");
                delve.Add($"Each of its {thresholds.totalTicks} stages unlocks a share of every enhancement bonus.");

                // Build list of unique players who will receive rewards
                var rewardPlayers = new List<string>();
                var experiencePlayers = new List<string>();

                // Check if current player is involved
                bool isPlayerCrafter = !string.IsNullOrEmpty(ItemData.CraftedBy) && ItemData.CraftedBy == player.Name;
                bool isPlayerEnhancer = QualityAssessmentService.GetEnhancerNames(ItemData).Contains(player.Name);

                if (isPlayerCrafter || isPlayerEnhancer)
                {
                    rewardPlayers.Add("You");
                }
                experiencePlayers.Add("you");

                foreach (string enhancerName in QualityAssessmentService.GetEnhancerNames(ItemData))
                {
                    if (enhancerName == player.Name)
                        continue;

                    rewardPlayers.Add(enhancerName);
                    experiencePlayers.Add(enhancerName);
                }

                // Add CraftedBy if different from player and different from EnhancedBy
                if (!string.IsNullOrEmpty(ItemData.CraftedBy) &&
                    ItemData.CraftedBy != player.Name &&
                    !QualityAssessmentService.GetEnhancerNames(ItemData).Contains(ItemData.CraftedBy))
                {
                    rewardPlayers.Add(ItemData.CraftedBy);
                    experiencePlayers.Add(ItemData.CraftedBy);
                }

                // Show skill point rewards
                if (rewardPlayers.Count > 0)
                {
                    string playersText = string.Join(", ", rewardPlayers);
                    if (rewardPlayers.Count > 1)
                    {
                        int lastComma = playersText.LastIndexOf(", ");
                        playersText = playersText.Substring(0, lastComma) + " and " + playersText.Substring(lastComma + 2);
                    }
                    delve.Add($"{playersText} will also earn skill points in the enhancing crafts at each stage.");
                }

                // Show experience rewards
                if (experiencePlayers.Count > 0)
                {
                    string expPlayersText = string.Join(", ", experiencePlayers);
                    if (experiencePlayers.Count > 1)
                    {
                        int lastComma = expPlayersText.LastIndexOf(", ");
                        expPlayersText = expPlayersText.Substring(0, lastComma) + " and " + expPlayersText.Substring(lastComma + 2);
                    }
                    delve.Add($"When all stages are complete, {expPlayersText} will gain experience.");
                }
            }

            if (ItemExtractionService.IsPrimed(this))
            {
                delve.Add(" ");
                delve.Add(ItemExtractionService.IsPrimingComplete(this)
                    ? "This item is fully primed. Extract its appearance or its glow at a keep."
                    : "Kill monsters or players to prime this item for extraction!");
            }

            if (Object_Type == (int)eObjectType.Magical || Object_Type == (int)eObjectType.AlchemyTincture || Object_Type == (int)eObjectType.SpellcraftGem)
            {
                WriteUsableClasses(delve, player.Client);
                WriteMagicalBonuses(delve, player.Client, false);
            }

            //***********************************
            //shows info for Poison Potions
            //***********************************
            if (Object_Type == (int)eObjectType.Poison)
            {
                WritePoisonInfo(delve, player.Client);
            }

            if (Object_Type == (int)eObjectType.Magical && Item_Type == (int)eInventorySlot.FirstBackpack) // potion
            {
                switch (SpellID)
                {
                    case 31051:
                        // buff barrel
                        WritePotionInfo(delve, AllStatsBarrel.BuffList, player.Client);
                        break;
                    case 310510:
                        //weak buff barrel
                        WritePotionInfo(delve, AllStatsBarrelWeak.BuffList, player.Client);
                        break;
                    case 31052:
                        // regen barrel
                        WritePotionInfo(delve, AllRegenBuff.RegenList, player.Client);
                        break;
                    case 31053:
                        // summon merchant
                        delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WritePotionInfo.ChargedMagic"));
                        delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WritePotionInfo.Charges", Charges));
                        delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WritePotionInfo.MaxCharges", MaxCharges));
                        break;
                    case 31054:
                        // bead regen gem
                        WritePotionInfo(delve, BeadRegen.BeadRegenList, player.Client);
                        break;
                    case 34000:
                        // summon vaultkeeper
                        delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WritePotionInfo.ChargedMagic"));
                        delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WritePotionInfo.Charges", Charges));
                        delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WritePotionInfo.MaxCharges", MaxCharges));
                        break;
                    default:
                        WritePotionInfo(delve, player.Client);
                        break;
                }
            }
            else if (CanUseEvery > 0)
            {
                // Items with a reuse timer (aka cooldown).
                delve.Add(" ");

                int minutes = CanUseEvery / 60;
                int seconds = CanUseEvery % 60;

                if (minutes == 0)
                {
                    delve.Add(String.Format("Can use item every: {0} sec", seconds));
                }
                else
                {
                    delve.Add(String.Format("Can use item every: {0}:{1:00} min", minutes, seconds));
                }

                // delve.Add(String.Format("Can use item every: {0:00}:{1:00}", minutes, seconds));

                int cooldown = CanUseAgainIn;

                if (cooldown > 0)
                {
                    minutes = cooldown / 60;
                    seconds = cooldown % 60;

                    if (minutes == 0)
                    {
                        delve.Add(String.Format("Can use again in: {0} sec", seconds));
                    }
                    else
                    {
                        delve.Add(String.Format("Can use again in: {0}:{1:00} min", minutes, seconds));
                    }
                }
            }

            if (!IsDropable || !IsPickable || IsIndestructible)
                delve.Add(" ");

            if (!IsPickable)
                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.HandlePacket.CannotTraded"));

            if (!IsDropable)
                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.HandlePacket.CannotSold"));

            if (IsIndestructible)
                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.HandlePacket.CannotDestroyed"));

            string magicalRequirementMessage = GetMagicalPropertiesActivationRule(this);
            if (!string.IsNullOrEmpty(magicalRequirementMessage))
            {
                delve.Add(" ");
                delve.Add(magicalRequirementMessage);
            }

            //Add admin info
            if (player.Client.Account.PrivLevel > 1)
            {
                WriteTechnicalInfo(delve, player.Client);
            }
        }

        protected virtual void WriteUsableClasses(List<string> output, GameClient client)
        {
            if (string.IsNullOrEmpty(AllowedClasses))
                return;

            output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteUsableClasses.UsableBy"));

            foreach (string allowed in Util.SplitCSV(AllowedClasses, true))
            {
                int classID = -1;
                if (int.TryParse(allowed, out classID))
                {
                    output.Add("- " + ((eCharacterClass)classID).ToString());
                }
                else
                {
                    log.Error(Id_nb + " has an invalid entry for allowed classes '" + allowed + "'");
                }
            }
        }


        /// <summary>Native hover stats use the same property, focus and enhancement semantics
        /// as delve, without executing the full delve/proc/charged-spell paths.</summary>
        internal void WriteNativeTooltipStats(List<string> output, GameClient client)
        {
            Add(Bonus1Type, Bonus1);
            Add(Bonus2Type, Bonus2);
            Add(Bonus3Type, Bonus3);
            Add(Bonus4Type, Bonus4);
            Add(Bonus5Type, Bonus5);
            Add(Bonus6Type, Bonus6);
            Add(Bonus7Type, Bonus7);
            Add(Bonus8Type, Bonus8);
            Add(Bonus9Type, Bonus9);
            Add(Bonus10Type, Bonus10);
            Add(ExtraBonusType, ExtraBonus);
            SpellCrafting.AppendSpellcraftEnhancementDelveInfo(output, client.Player, this);

            void Add(int type, int value)
            {
                if (type == 0 || value == 0)
                    return;
                int start = output.Count;
                WriteBonusLine(output, client, type, value);
                WriteFocusLine(output, type, value);
                // The delve writer prefixes ordinary stats with their utility contribution.
                // Keep its authoritative name/value/unit while omitting that extra column.
                for (int i = start; i < output.Count; i++)
                {
                    int separator = output[i].IndexOf(" | ", StringComparison.Ordinal);
                    if (separator >= 0)
                        output[i] = output[i].Substring(separator + 3);
                }
            }
        }

        protected virtual void WriteMagicalBonuses(List<string> output, GameClient client, bool shortInfo)
        {
            int oldCount = output.Count;

            WriteBonusLine(output, client, Bonus1Type, Bonus1);
            WriteBonusLine(output, client, Bonus2Type, Bonus2);
            WriteBonusLine(output, client, Bonus3Type, Bonus3);
            WriteBonusLine(output, client, Bonus4Type, Bonus4);
            WriteBonusLine(output, client, Bonus5Type, Bonus5);
            WriteBonusLine(output, client, Bonus6Type, Bonus6);
            WriteBonusLine(output, client, Bonus7Type, Bonus7);
            WriteBonusLine(output, client, Bonus8Type, Bonus8);
            WriteBonusLine(output, client, Bonus9Type, Bonus9);
            WriteBonusLine(output, client, Bonus10Type, Bonus10);
            WriteBonusLine(output, client, ExtraBonusType, ExtraBonus);

            if (output.Count > oldCount)
            {
                output.Add(" ");
                output.Insert(oldCount, LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.MagicBonus"));
                output.Insert(oldCount, " ");
                output.Insert(oldCount, "Total utility: " + String.Format("{0:0.00}", GetTotalUtility()));
                output.Insert(oldCount, " ");
            }

            oldCount = output.Count;

            WriteFocusLine(output, Bonus1Type, Bonus1);
            WriteFocusLine(output, Bonus2Type, Bonus2);
            WriteFocusLine(output, Bonus3Type, Bonus3);
            WriteFocusLine(output, Bonus4Type, Bonus4);
            WriteFocusLine(output, Bonus5Type, Bonus5);
            WriteFocusLine(output, Bonus6Type, Bonus6);
            WriteFocusLine(output, Bonus7Type, Bonus7);
            WriteFocusLine(output, Bonus8Type, Bonus8);
            WriteFocusLine(output, Bonus9Type, Bonus9);
            WriteFocusLine(output, Bonus10Type, Bonus10);
            WriteFocusLine(output, ExtraBonusType, ExtraBonus);

            if (output.Count > oldCount)
            {
                output.Add(" ");
                output.Insert(oldCount, LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.FocusBonus"));
                output.Insert(oldCount, " ");
            }

            if (!shortInfo)
            {
                if (Object_Type == (int)eObjectType.Magical && Item_Type == (int)eInventorySlot.FirstBackpack) // potion
                {
                    // let WritePotion handle the rest of the display
                    return;
                }

                SpellCrafting.AppendSpellcraftEnhancementDelveInfo(output, client.Player, this);

                // [BT] The proc and charge numbers below are already the bolstered ones.
                if (ProcSpellID != 0 || ProcSpellID1 != 0 || SpellID != 0 || SpellID1 != 0)
                {
                    string bolsterLine = BolsterItemSpells.GetDelveLine(client.Player, this);
                    if (bolsterLine != null)
                    {
                        output.Add(bolsterLine);
                        output.Add(" ");
                    }
                }


                #region Proc1
                if (ProcSpellID != 0)
                {
                    string spellNote = string.Empty;
                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.MagicAbility"));
                    if (GlobalConstants.IsWeapon(Object_Type))
                    {
                        spellNote = LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.StrikeEnemy");
                    }
                    else if (GlobalConstants.IsArmor(Object_Type))
                    {
                        spellNote = LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.StrikeArmor");
                    }

                    SpellLine line = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
                    if (line != null)
                    {
                        Spell procSpell = BolsterItemSpells.GetScaledSpell(client.Player, this, SkillBase.FindSpell(ProcSpellID, line));

                        if (procSpell != null)
                        {
                            ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(client.Player, procSpell, line);
                            if (spellHandler != null)
                            {
                                output.AddRange(spellHandler.DelveInfo);
                                output.Add(" ");
                            }
                            else
                            {
                                output.Add("-" + procSpell.Name + " (Spell Handler Not Implemented)");
                            }

                            output.Add(spellNote);
                        }
                        else
                        {
                            output.Add("- Spell Not Found: " + ProcSpellID);
                        }
                    }
                    else
                    {
                        output.Add("- Item_Effects Spell Line Missing");
                    }
                    
                    output = WriteProcChances(output, client);
                    output.Add(" ");
                }
                #endregion
                #region Proc2
                if (ProcSpellID1 != 0)
                {
                    string spellNote = string.Empty;
                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.MagicAbility"));
                    if (GlobalConstants.IsWeapon(Object_Type))
                    {
                        spellNote = LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.StrikeEnemy");
                    }
                    else if (GlobalConstants.IsArmor(Object_Type))
                    {
                        spellNote = LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.StrikeArmor");
                    }

                    SpellLine line = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
                    if (line != null)
                    {
                        Spell procSpell = BolsterItemSpells.GetScaledSpell(client.Player, this, SkillBase.FindSpell(ProcSpellID1, line));

                        if (procSpell != null)
                        {
                            ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(client.Player, procSpell, line);
                            if (spellHandler != null)
                            {
                                output.AddRange(spellHandler.DelveInfo);
                                output.Add(" ");
                            }
                            else
                            {
                                output.Add("-" + procSpell.Name + " (Spell Handler Not Implemented)");
                            }

                            output.Add(spellNote);
                        }
                        else
                        {
                            output.Add("- Spell Not Found: " + ProcSpellID1);
                        }
                    }
                    else
                    {
                        output.Add("- Item_Effects Spell Line Missing");
                    }
                    
                    output = WriteProcChances(output, client);
                    output.Add(" ");
                }
                #endregion
                #region Charge1
                if (SpellID != 0)
                {
                    SpellLine chargeEffectsLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
                    if (chargeEffectsLine != null)
                    {
                        Spell spell = BolsterItemSpells.GetScaledSpell(client.Player, this, SkillBase.FindSpell(SpellID, chargeEffectsLine), isCharge: true);
                        if (spell != null)
                        {
                            ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(client.Player, spell, chargeEffectsLine);

                            if (spellHandler != null)
                            {
                                if (MaxCharges > 0)
                                {
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.ChargedMagic"));
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.Charges", Charges));
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.MaxCharges", MaxCharges));
                                    output.Add(" ");
                                }

                                output.AddRange(spellHandler.DelveInfo);
                                output.Add(" ");
                                output.Add("- This spell is cast when the item is used.");
                            }
                            else
                            {
                                output.Add("- Item_Effects Spell Line Missing");
                            }
                        }
                        else
                        {
                            output.Add("- Spell Not Found: " + SpellID);
                        }
                    }

                    output.Add(" ");
                }
                #endregion
                #region Charge2
                if (SpellID1 != 0)
                {
                    SpellLine chargeEffectsLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
                    if (chargeEffectsLine != null)
                    {
                        Spell spell = BolsterItemSpells.GetScaledSpell(client.Player, this, SkillBase.FindSpell(SpellID1, chargeEffectsLine), isCharge: true);
                        if (spell != null)
                        {
                            ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(client.Player, spell, chargeEffectsLine);

                            if (spellHandler != null)
                            {
                                if (MaxCharges1 > 0)
                                {
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.ChargedMagic"));
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.Charges", Charges1));
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.MaxCharges", MaxCharges1));
                                    output.Add(" ");
                                }

                                output.AddRange(spellHandler.DelveInfo);
                                output.Add(" ");
                                output.Add("- This spell is cast when the item is used.");
                            }
                            else
                            {
                                output.Add("- Item_Effects Spell Line Missing");
                            }
                        }
                        else
                        {
                            output.Add("- Spell Not Found: " + SpellID1);
                        }
                    }

                    output.Add(" ");
                }
                #endregion
                #region Poison
                if (PoisonSpellID != 0)
                {
                    if (GlobalConstants.IsWeapon(Object_Type))// Poisoned Weapon
                    {
                        SpellLine poisonLine = SkillBase.GetSpellLine(GlobalSpellsLines.Mundane_Poisons);
                        if (poisonLine != null)
                        {
                            List<Spell> spells = SkillBase.GetSpellList(poisonLine.KeyName);
                            foreach (Spell spl in spells)
                            {
                                if (spl.ID == PoisonSpellID)
                                {
                                    output.Add(" ");
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.LevelRequired"));
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.Level", spl.Level));
                                    output.Add(" ");
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.ChargedMagic"));
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.Charges", PoisonCharges));
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.MaxCharges", PoisonMaxCharges));
                                    output.Add(" ");

                                    ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(client.Player, spl, poisonLine);
                                    if (spellHandler != null)
                                    {
                                        output.AddRange(spellHandler.DelveInfo);
                                        output.Add(" ");
                                    }
                                    else
                                    {
                                        output.Add("-" + spl.Name + "(Not implemented yet)");
                                    }
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.StrikeEnemy"));
                                    return;
                                }
                            }
                        }
                    }

                    SpellLine chargeEffectsLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
                    if (chargeEffectsLine != null)
                    {
                        List<Spell> spells = SkillBase.GetSpellList(chargeEffectsLine.KeyName);
                        foreach (Spell spl in spells)
                        {
                            if (spl.ID == SpellID)
                            {
                                output.Add(" ");
                                output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.LevelRequired"));
                                output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.Level", spl.Level));
                                output.Add(" ");
                                if (MaxCharges > 0)
                                {
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.ChargedMagic"));
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.Charges", Charges));
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.MaxCharges", MaxCharges));
                                }
                                else
                                {
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.MagicAbility"));
                                }
                                output.Add(" ");

                                ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(client.Player, spl, chargeEffectsLine);
                                if (spellHandler != null)
                                {
                                    output.AddRange(spellHandler.DelveInfo);
                                    output.Add(" ");
                                }
                                else
                                {
                                    output.Add("-" + spl.Name + "(Not implemented yet)");
                                }
                                output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.UsedItem"));
                                output.Add(" ");
                                if (spl.RecastDelay > 0)
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.UseItem1", Util.FormatTime(spl.RecastDelay / 1000)));
                                else
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.UseItem2"));
                                long lastChargedItemUseTick = client.Player.TempProperties.GetProperty<long>(GamePlayer.LAST_CHARGED_ITEM_USE_TICK);
                                long changeTime = client.Player.CurrentRegion.Time - lastChargedItemUseTick;
                                long recastDelay = (spl.RecastDelay > 0) ? spl.RecastDelay : 60000 * 3;
                                if (changeTime < recastDelay) //3 minutes reuse timer
                                    output.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.UseItem3", Util.FormatTime((recastDelay - changeTime) / 1000)));
                                return;
                            }
                        }
                    }
                }
                #endregion
            }
        }
        
        private List<string> WriteProcChances(List<string> output, GameClient client)
        {
            output.Add(" ");
            double baseProcChance = client.Player.GetBaseProcChancePercent(this);
            output.Add("Base Proc Chance: " + baseProcChance.ToString("0.##") + "%");
            if(Object_Type <= (int)eObjectType._LastWeapon)
                output.Add("Actual Proc Chance: " + (client.Player.CalculateRealProcChanceForWeapon(this) * 100).ToString("0.00") + "% (calculated from weapon speed)");

            return output;
        }

        public double GetTotalUtility()
        {
            return ItemUtilityCalculator.GetTotalUtility(this);
        }

        public static double GetSingleUtility(int bonusType, int bonus)
        {
            return ItemUtilityCalculator.GetSingleUtility(bonusType, bonus);
        }

        protected virtual void WriteBonusLine(List<string> list, GameClient client, int bonusCat, int bonusValue)
        {
            if (bonusCat != 0 && bonusValue != 0 && !SkillBase.CheckPropertyType((eProperty)bonusCat, ePropertyType.Focus))
            {
                if (IsPvEBonus((eProperty)bonusCat))
                {
                    // Evade: {0}% (PvE Only)
                    list.Add(string.Format(SkillBase.GetPropertyName((eProperty)bonusCat), bonusValue));
                }
                else
                {
                    string singleUti = String.Format("{0:0.00}", GetSingleUtility(bonusCat, bonusValue));
                    //- Axe: 5 pts
                    //- Strength: 15 pts
                    //- Constitution: 15 pts
                    //- Hits: 40 pts
                    //- Fatigue: 8 pts
                    //- Heat: 7%
                    //Bonus to casting speed: 2%
                    //Bonus to armor factor (AF): 18
                    //Power: 6 % of power pool.
                    list.Add(singleUti + string.Format(
                        " | {0}: {1}{2}",
                        SkillBase.GetPropertyName((eProperty)bonusCat),
                        bonusValue.ToString("0 ;-0 ;0 "), //Eden
                        ((bonusCat == (int)eProperty.PowerPool)
                         || (bonusCat >= (int)eProperty.Resist_First && bonusCat <= (int)eProperty.Resist_Last)
                         || (bonusCat >= (int)eProperty.ResCapBonus_First && bonusCat <= (int)eProperty.ResCapBonus_Last)
                         || bonusCat == (int)eProperty.Conversion
                         || bonusCat == (int)eProperty.ExtraHP
                         || bonusCat == (int)eProperty.RealmPoints
                         || bonusCat == (int)eProperty.StyleAbsorb
                         || bonusCat == (int)eProperty.ArcaneSyphon
                         || bonusCat == (int)eProperty.BountyPoints
                         || bonusCat == (int)eProperty.XpPoints)
                        ? ((bonusCat == (int)eProperty.PowerPool) ? LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteBonusLine.PowerPool") : "%")
                        : LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteBonusLine.Points")
                    ));
                }
            }
        }

        protected virtual void WriteFocusLine(List<string> list, int focusCat, int focusLevel)
        {
            if (SkillBase.CheckPropertyType((eProperty)focusCat, ePropertyType.Focus))
            {
                //- Body Magic: 4 lvls
                list.Add(string.Format("- {0}: {1} lvls", SkillBase.GetPropertyName((eProperty)focusCat), focusLevel));
            }
        }

        /// <summary>
        /// Writes information about applied speed patterns to the delve
        /// </summary>
        protected virtual void WriteAppliedPatterns(List<string> output, GameClient client)
        {
            // Check for speed patterns
            bool hasMinusTwoSpeed = (Flags & (int)eItemFlags.MinusTwoSpeedApplication) == (int)eItemFlags.MinusTwoSpeedApplication;
            bool hasMinusOneSpeed = (Flags & (int)eItemFlags.MinusOneSpeedApplication) == (int)eItemFlags.MinusOneSpeedApplication;
            bool hasPlusOneSpeed = (Flags & (int)eItemFlags.PlusOneSpeedApplication) == (int)eItemFlags.PlusOneSpeedApplication;
            bool hasPlusTwoSpeed = (Flags & (int)eItemFlags.PlusTwoSpeedApplication) == (int)eItemFlags.PlusTwoSpeedApplication;

            if (hasMinusTwoSpeed || hasMinusOneSpeed || hasPlusOneSpeed || hasPlusTwoSpeed)
            {
                output.Add(" ");
                output.Add("Applied Patterns:");

                if (hasMinusTwoSpeed)
                    output.Add("- Acceleration Pattern: -0.2 seconds");
                else if (hasMinusOneSpeed)
                    output.Add("- Acceleration Pattern: -0.1 seconds");
                else if (hasPlusOneSpeed)
                    output.Add("- Deceleration Pattern: +0.1 seconds");
                else if (hasPlusTwoSpeed)
                    output.Add("- Deceleration Pattern: +0.2 seconds");

                output.Add(" ");
            }
        }


        protected virtual bool IsPvEBonus(eProperty property)
        {
            switch (property)
            {
                case eProperty.DefensiveBonus:
                case eProperty.BladeturnReinforcement:
                case eProperty.NegativeReduction:
                case eProperty.PieceAblative:
                case eProperty.ReactionaryStyleDamage:
                case eProperty.SpellPowerCost:
                case eProperty.StyleCostReduction:
                case eProperty.ToHitBonus:
                    return true;

                default:
                    return false;
            }
        }


        protected virtual void WritePoisonInfo(List<string> list, GameClient client)
        {
            if (PoisonSpellID != 0)
            {
                SpellLine poisonLine = SkillBase.GetSpellLine(GlobalSpellsLines.Mundane_Poisons);
                if (poisonLine != null)
                {
                    List<Spell> spells = SkillBase.GetSpellList(poisonLine.KeyName);

                    foreach (Spell spl in spells)
                    {
                        if (spl.ID == PoisonSpellID)
                        {
                            list.Add(" ");
                            list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePoisonInfo.LevelRequired"));
                            list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePoisonInfo.Level", spl.Level));
                            list.Add(" ");
                            list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePoisonInfo.ProcAbility"));
                            list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePoisonInfo.Charges", PoisonCharges));
                            list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePoisonInfo.MaxCharges", PoisonMaxCharges));
                            list.Add(" ");

                            ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(client.Player, spl, poisonLine);
                            if (spellHandler != null)
                            {
                                list.AddRange(spellHandler.DelveInfo);
                            }
                            else
                            {
                                list.Add("-" + spl.Name + " (Not implemented yet)");
                            }
                            break;
                        }
                    }
                }
            }
        }


        protected virtual void WritePotionInfo(List<string> list, GameClient client)
        {
            if (SpellID != 0)
            {
                SpellLine potionLine = SkillBase.GetSpellLine(GlobalSpellsLines.Potions_Effects);
                if (potionLine != null)
                {
                    List<Spell> spells = SkillBase.GetSpellList(potionLine.KeyName);

                    foreach (Spell spl in spells)
                    {
                        if (spl.ID == SpellID)
                        {
                            list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.ChargedMagic"));
                            list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.Charges", Charges));
                            list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.MaxCharges", MaxCharges));
                            list.Add(" ");
                            WritePotionSpellsInfos(list, client, spl, potionLine);
                            list.Add(" ");
                            long nextPotionAvailTime = client.Player.TempProperties.GetProperty<long>("LastPotionItemUsedTick_Type" + spl.SharedTimerGroup);
                            // Satyr Update: Individual Reuse-Timers for Pots need a Time looking forward
                            // into Future, set with value of "itemtemplate.CanUseEvery" and no longer back into past
                            if (nextPotionAvailTime > client.Player.CurrentRegion.Time)
                            {
                                list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.UseItem3", Util.FormatTime((nextPotionAvailTime - client.Player.CurrentRegion.Time) / 1000)));
                            }
                            else
                            {
                                int minutes = CanUseEvery / 60;
                                int seconds = CanUseEvery % 60;

                                if (minutes == 0)
                                {
                                    list.Add(String.Format("Can use item every: {0} sec", seconds));
                                }
                                else
                                {
                                    list.Add(String.Format("Can use item every: {0}:{1:00} min", minutes, seconds));
                                }
                            }

                            if (spl.CastTime > 0)
                            {
                                list.Add(" ");
                                list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.NoUseInCombat"));
                            }
                            break;
                        }
                    }
                }
            }
        }

        protected virtual void WritePotionInfo(List<string> list, List<int> idList, GameClient client)
        {
            Spell mSpell = SkillBase.GetSpellByID(SpellID);
            list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.ChargedMagic"));
            list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.Charges", Charges));
            list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.MaxCharges", MaxCharges));
            list.Add(" ");

            long nextPotionAvailTime = client.Player.TempProperties.GetProperty<long>("LastPotionItemUsedTick_Type" + mSpell.SharedTimerGroup);
            // Satyr Update: Individual Reuse-Timers for Pots need a Time looking forward
            // into Future, set with value of "itemtemplate.CanUseEvery" and no longer back into past
            if (nextPotionAvailTime > client.Player.CurrentRegion.Time)
            {
                list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.UseItem3", Util.FormatTime((nextPotionAvailTime - client.Player.CurrentRegion.Time) / 1000)));
            }
            else
            {
                int minutes = CanUseEvery / 60;
                int seconds = CanUseEvery % 60;

                if (minutes == 0)
                {
                    list.Add(String.Format("Can use item every: {0} sec", seconds));
                }
                else
                {
                    list.Add(String.Format("Can use item every: {0}:{1:00} min", minutes, seconds));
                }
            }
            list.Add(" ");
            foreach (int id in idList)
            {
                if (id != 0)
                {
                    SpellLine potionLine = SkillBase.GetSpellLine(GlobalSpellsLines.Potions_Effects);
                    if (potionLine != null)
                    {
                        List<Spell> spells = SkillBase.GetSpellList(potionLine.KeyName);

                        list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.ChargedMagic"));

                        list.Add(" ");

                        foreach (Spell spl in spells)
                        {
                            if (spl.ID == id)
                            {
                                
                                WritePotionSpellsInfos(list, client, spl, potionLine);
                                list.Add(" ");

                                break;
                            }
                        }

                    }
                }
            }

            if (mSpell.CastTime > 0)
            {
                list.Add(" ");
                list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.NoUseInCombat"));
            }
        }


        protected static void WritePotionSpellsInfos(List<string> list, GameClient client, Spell spl, NamedSkill line)
        {
            if (spl != null)
            {
                list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.MagicAbility"));
                list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.Type", (spl.SpellType).ToString()));
                list.Add(" ");
                list.Add(spl.Description);
                list.Add(" ");
                if (spl.Value != 0)
                {
                    list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.Value", spl.Value));
                }
                list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.Target", spl.Target));
                if (spl.Range > 0)
                {
                    list.Add(LanguageMgr.GetTranslation(client.Account.Language, "DetailDisplayHandler.WritePotionInfo.Range", spl.Range));
                }

                if (spl.SubSpellID > 0)
                {
                    List<Spell> spells = SkillBase.GetSpellList(line.KeyName);
                    foreach (Spell subSpell in spells)
                    {
                        if (subSpell.ID == spl.SubSpellID)
                        {
                            WritePotionSpellsInfos(list, client, subSpell, line);
                            break;
                        }
                    }
                }
            }
        }


        protected virtual void DelveShieldStats(List<string> output, GamePlayer player)
        {
            double itemDPS = DPS_AF / 10.0;
            double clampedDPS = Math.Min(itemDPS, 1.2 + 0.3 * player.Level);
            if (player.RealmLevel > 39)
                clampedDPS += 0.3;
            double itemSPD = SPD_ABS / 10.0;
            double effectiveDPS = clampedDPS * Quality * 0.01 * ConditionPercent * 0.01; // Not shown for some reason.

            output.Add(" ");
            output.Add(" ");
            output.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicShieldInfos.DamageMod"));
            if (itemDPS != 0)
            {
                output.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicShieldInfos.BaseDPS", itemDPS.ToString("0.0")));
                output.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicShieldInfos.ClampDPS", clampedDPS.ToString("0.0")));
            }
            if (SPD_ABS >= 0)
            {
                output.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicShieldInfos.SPD", itemSPD.ToString("0.0")));
            }

            WriteSalvageYieldInfo(output, this);

            output.Add(" ");

            switch (Type_Damage)
            {
                case 1: output.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicShieldInfos.Small")); break;
                case 2: output.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicShieldInfos.Medium")); break;
                case 3: output.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicShieldInfos.Large")); break;
            }
        }


        protected virtual void DelveWeaponStats(List<String> delve, GamePlayer player)
        {
            double itemDPS = DPS_AF / 10.0;
            double clampedDPS = Math.Min(itemDPS, 1.2 + 0.3 * player.Level);
            if (player.RealmLevel > 39)
                clampedDPS += 0.3;
            double itemSPD = SPD_ABS / 10.0;
            double effectiveDPS = clampedDPS * Quality * 0.01 * ConditionPercent * 0.01;

            delve.Add(" ");
            delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicWeaponInfos.DamageMod"));

            if (itemDPS != 0)
            {
                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicWeaponInfos.BaseDPS", itemDPS.ToString("0.0")));
                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicWeaponInfos.ClampDPS", clampedDPS.ToString("0.0")));
            }

            if (SPD_ABS >= 0)
            {
                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicWeaponInfos.SPD", itemSPD.ToString("0.0")));
            }

            if (Quality != 0)
            {
                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicWeaponInfos.Quality", Quality));
            }

            if (Condition != 0)
            {
                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicWeaponInfos.Condition", ConditionPercent));
            }

            WriteSalvageYieldInfo(delve, this);

            delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language,
                                                 "DetailDisplayHandler.WriteClassicWeaponInfos.DamageType",
                                                 (Type_Damage == 0 ? "None" : GlobalConstants.WeaponDamageTypeToName(Type_Damage))));

            delve.Add(" ");

            delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicWeaponInfos.EffDamage"));

            if (itemDPS != 0)
            {
                delve.Add("- " + effectiveDPS.ToString("0.0") + " DPS");
            }
        }

        protected virtual void DelveArmorStats(List<String> delve, GamePlayer player)
        {
            delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicArmorInfos.ArmorMod"));

            double af = 0;
            int afCap = player.Level + (player.RealmLevel > 39 ? 1 : 0);
            double effectiveAF = 0;

            if (DPS_AF != 0)
            {
                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicArmorInfos.BaseFactor", DPS_AF));

                if (Object_Type != (int)eObjectType.Cloth)
                {
                    afCap *= 2;
                }

                af = Math.Min(afCap, DPS_AF);

                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicArmorInfos.ClampFact", (int)af));
            }

            if (SPD_ABS >= 0)
            {
                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicArmorInfos.Absorption", SPD_ABS));
            }

            if (Quality != 0)
            {
                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicArmorInfos.Quality", Quality));
            }

            if (Condition != 0)
            {
                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicArmorInfos.Condition", ConditionPercent));
            }

            WriteSalvageYieldInfo(delve, this);

            delve.Add(" ");
            delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicArmorInfos.EffArmor"));

            if (DPS_AF != 0)
            {
                effectiveAF = af * Quality * 0.01 * ConditionPercent * 0.01 * (1 + SPD_ABS * 0.01);
                delve.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteClassicArmorInfos.Factor", (int)effectiveAF));
            }
        }

        /// <summary>
        /// Write item technical info
        /// </summary>
        /// <param name="output"></param>
        /// <param name="item"></param>
        public virtual void WriteTechnicalInfo(List<String> delve, GameClient client)
        {
            delve.Add("");
            delve.Add("--- Technical Information ---");
            delve.Add("");

            if (Template is DbItemUnique)
            {
                delve.Add("  Item Unique: " + Id_nb);
            }
            else
            {
                delve.Add("Item Template: " + Id_nb);
                delve.Add("Allow Updates: " + (Template as DbItemTemplate).AllowUpdate);
            }

            delve.Add("");

            delve.Add("         Name: " + Name);
            delve.Add("    ClassType: " + this.GetType().FullName);
            delve.Add("");
            delve.Add(" SlotPosition: " + SlotPosition);
            if (OwnerLot != 0 || SellPrice != 0)
            {
                delve.Add("    Owner Lot: " + OwnerLot);
                delve.Add("   Sell Price: " + SellPrice);
            }
            delve.Add("");
            delve.Add($"        Level: {Level} ({ItemConLevelGrid.GetConColor(ItemConLevelGrid.GetConLevel(client.Player.Level, Level))})");
            delve.Add("       Object: " + GlobalConstants.ObjectTypeToName(Object_Type) + " (" + Object_Type + ")");
            delve.Add("         Type: " + GlobalConstants.SlotToName(Item_Type) + " (" + Item_Type + ")");
            delve.Add("");
            delve.Add("        Model: " + Model);
            delve.Add("    Extension: " + Extension);
            delve.Add("        Color: " + Color);
            delve.Add("       Emblem: " + Emblem);
            delve.Add("       Effect: " + Effect);
            delve.Add("");
            delve.Add("       DPS_AF: " + DPS_AF);
            delve.Add("      SPD_ABS: " + SPD_ABS);
            delve.Add("         Hand: " + Hand);
            delve.Add("  Type_Damage: " + Type_Damage);
            delve.Add("        Bonus: " + Bonus);

            if (GlobalConstants.IsWeapon(Object_Type))
            {
                delve.Add("");
                delve.Add("         Hand: " + GlobalConstants.ItemHandToName(Hand) + " (" + Hand + ")");
                delve.Add("Damage/Second: " + (DPS_AF / 10.0f));
                delve.Add("        Speed: " + (SPD_ABS / 10.0f));
                delve.Add("  Damage type: " + GlobalConstants.WeaponDamageTypeToName(Type_Damage) + " (" + Type_Damage + ")");
                delve.Add("        Bonus: " + Bonus);
            }
            else if (GlobalConstants.IsArmor(Object_Type))
            {
                delve.Add("");
                delve.Add("  Armorfactor: " + DPS_AF);
                delve.Add("   Absorption: " + SPD_ABS);
                delve.Add("        Bonus: " + Bonus);
            }
            else if (Object_Type == (int)eObjectType.Shield)
            {
                delve.Add("");
                delve.Add("Damage/Second: " + (DPS_AF / 10.0f));
                delve.Add("        Speed: " + (SPD_ABS / 10.0f));
                delve.Add("  Shield type: " + GlobalConstants.ShieldTypeToName(Type_Damage) + " (" + Type_Damage + ")");
                delve.Add("        Bonus: " + Bonus);
            }
            else if (Object_Type == (int)eObjectType.Arrow || Object_Type == (int)eObjectType.Bolt)
            {
                delve.Add("");
                delve.Add(" Ammunition #: " + DPS_AF);
                delve.Add("       Damage: " + GlobalConstants.AmmunitionTypeToDamageName(SPD_ABS));
                delve.Add("        Range: " + GlobalConstants.AmmunitionTypeToRangeName(SPD_ABS));
                delve.Add("     Accuracy: " + GlobalConstants.AmmunitionTypeToAccuracyName(SPD_ABS));
                delve.Add("        Bonus: " + Bonus);
            }
            else if (Object_Type == (int)eObjectType.Instrument)
            {
                delve.Add("");
                delve.Add("   Instrument: " + GlobalConstants.InstrumentTypeToName(DPS_AF));
            }

            if (OwnerLot != 0)
            {
                delve.Add("");
                delve.Add("   Owner Lot#: " + OwnerLot);
                delve.Add("   Sell Price: " + SellPrice);
            }

            delve.Add("");
            delve.Add("   Value/Price: " + Money.GetShortString(Price) + " / " + Money.GetShortString((long)(Price * (long)ServerProperties.Properties.ITEM_SELL_RATIO * .01)));
            delve.Add("Count/MaxCount: " + Count + " / " + MaxCount);
            delve.Add("        Weight: " + (Weight / 10.0f) + "lbs");
            delve.Add("       Quality: " + Quality + "%");
            delve.Add("    Durability: " + Durability + "/" + MaxDurability);
            delve.Add("     Condition: " + Condition + "/" + MaxCondition);
            delve.Add("         Realm: " + Realm);
            delve.Add("");
            delve.Add("   Is dropable: " + (IsDropable ? "yes" : "no"));
            delve.Add("   Is pickable: " + (IsPickable ? "yes" : "no"));
            delve.Add("   Is tradable: " + (IsTradable ? "yes" : "no"));
            delve.Add("  Is alwaysDUR: " + (IsNotLosingDur ? "yes" : "no"));
            delve.Add(" Is Indestruct: " + (IsIndestructible ? "yes" : "no"));
            delve.Add("  Is stackable: " + (IsStackable ? "yes (" + MaxCount + ")" : "no"));
            delve.Add("");
            delve.Add("   ProcSpellID: " + ProcSpellID);
            delve.Add("  ProcSpellID1: " + ProcSpellID1);
            delve.Add("    ProcChance: " + ProcChance);
            delve.Add("       SpellID: " + SpellID + " (" + Charges + "/" + MaxCharges + ")");
            delve.Add("      SpellID1: " + SpellID1 + " (" + Charges1 + "/" + MaxCharges1 + ")");
            delve.Add(" PoisonSpellID: " + PoisonSpellID + " (" + PoisonCharges + "/" + PoisonMaxCharges + ") ");
            delve.Add("");
            delve.Add("AllowedClasses: " + AllowedClasses);
            delve.Add(" LevelRequired: " + LevelRequirement);
            delve.Add("    BonusLevel: " + BonusLevel);
            delve.Add(" ");
            delve.Add("              Flags: " + Flags);
            delve.Add("     SalvageYieldID: " + SalvageYieldID);
            delve.Add("          PackageID: " + PackageID);
            delve.Add("Requested ClassType: " + ClassType);
        }

        private bool UsesClassicEquipmentDelveStats()
        {
            return IsSalvageWearEligible(Object_Type);
        }

        private static bool IsSalvageWearEligible(int objectType)
        {
            return (objectType >= (int)eObjectType.GenericWeapon && objectType <= (int)eObjectType._LastWeapon) ||
                   objectType == (int)eObjectType.Instrument ||
                   (objectType >= (int)eObjectType.Cloth && objectType <= (int)eObjectType.Scale) ||
                   objectType == (int)eObjectType.Shield;
        }
    }
}
