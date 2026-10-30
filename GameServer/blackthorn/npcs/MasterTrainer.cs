using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.PacketHandler.Client.v168;
using DOL.Logging;

namespace Blackthorn.GS
{
    /// <summary>
    /// Offers players the choice to activate i50 character mode, then lets base-class
    /// characters pick their advanced class before jumping straight to level 50.
    /// </summary>
    public class MasterTrainer : GameTrainer
    {
        private static readonly Logger Log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        // RealmLevel is zero based within a rank: realm level 40 is realm rank 5, level 0.
        private const int I50CraftingSkill = 1300;
        private static readonly long I50Money = Money.GetMoney(0, 100, 0, 0, 0);

        private static readonly object CraftedEquipmentCacheLock = new();
        private static List<CraftedEquipmentTemplate> CachedCraftedEquipmentTemplates;

        private static readonly eInventorySlot[] FreeArmorSlots =
        {
            eInventorySlot.HeadArmor,
            eInventorySlot.HandsArmor,
            eInventorySlot.FeetArmor,
            eInventorySlot.TorsoArmor,
            eInventorySlot.LegsArmor,
            eInventorySlot.ArmsArmor
        };

        private sealed class CraftedEquipmentTemplate
        {
            public CraftedEquipmentTemplate(DbItemTemplate template, int craftingLevel)
            {
                Template = template;
                CraftingLevel = craftingLevel;
            }

            public DbItemTemplate Template { get; }
            public int CraftingLevel { get; }
        }

        private readonly record struct EquipmentSelectionKey(int ItemType, int ObjectType, int TypeDamage, int DpsAf);

        private class ClassChoice
        {
            public eCharacterClass ClassId;
            public string DisplayName;
            public string Description;
        }

        #region Class Choices - ALBION, HIBERNIA, MIDGARD
        private static readonly List<ClassChoice> AlbionClasses = new()
        {
            new() { ClassId = eCharacterClass.Armsman, DisplayName = "Armsman", Description = "Defensive heavy tank, uses shields, polearms, and two-handed weapons." },
            new() { ClassId = eCharacterClass.Cabalist, DisplayName = "Cabalist", Description = "Debuffing utility mage, main assist caster." },
            new() { ClassId = eCharacterClass.Cleric, DisplayName = "Cleric", Description = "Primary support healer offering powerful healing and buffs." },
            new() { ClassId = eCharacterClass.Friar, DisplayName = "Friar", Description = "Secondary support monk, combines melee combat with healing." },
            new() { ClassId = eCharacterClass.Infiltrator, DisplayName = "Infiltrator", Description = "Stealth assassin, dual-wields poisoned weapons." },
            new() { ClassId = eCharacterClass.Mercenary, DisplayName = "Mercenary", Description = "Offensive light tank, uses dual-wielding weapons." },
            new() { ClassId = eCharacterClass.Minstrel, DisplayName = "Minstrel", Description = "Stealth-capable disruptor that provides speed, crowd control, and melee utility." },
            new() { ClassId = eCharacterClass.Necromancer, DisplayName = "Necromancer", Description = "Pet-based disruptor mage that channels magic through an undead servant." },
            new() { ClassId = eCharacterClass.Paladin, DisplayName = "Paladin", Description = "Defensive hybrid tank, supports allies with chants and strong survivability." },
            new() { ClassId = eCharacterClass.Reaver, DisplayName = "Reaver", Description = "Offensive hybrid tank that combines flexible weapons with life-drain and utility magic." },
            new() { ClassId = eCharacterClass.Sorcerer, DisplayName = "Sorcerer", Description = "Crowd control utility mage, uses mind magic to control pets and foes." },
            new() { ClassId = eCharacterClass.Theurgist, DisplayName = "Theurgist", Description = "Utility petcaster, summons timed elemental pets." },
            new() { ClassId = eCharacterClass.Wizard, DisplayName = "Wizard", Description = "Pure offensive caster, deals massive elemental magic damage." },
            new() { ClassId = eCharacterClass.Scout, DisplayName = "Scout", Description = "Long-range archer specializing in powerful bow attacks, stealth, and shield defense." },
        };

        private static readonly List<ClassChoice> HiberniaClasses = new()
        {
            new() { ClassId = eCharacterClass.Animist, DisplayName = "Animist", Description = "Unique pet-oriented caster that summons stationary mushroom turrets." },
            new() { ClassId = eCharacterClass.Bard, DisplayName = "Bard", Description = "Secondary support class, provides speed, crowd control, healing and songs." },
            new() { ClassId = eCharacterClass.Druid, DisplayName = "Druid", Description = "Primary support that uses a nature pet, responsible for healing and buffs." },
            new() { ClassId = eCharacterClass.Warden, DisplayName = "Warden", Description = "Defensive secondary support, uses heals and powerful group spells." },
            new() { ClassId = eCharacterClass.Enchanter, DisplayName = "Enchanter", Description = "Pet caster specializing in enchanted companions, main assist caster." },
            new() { ClassId = eCharacterClass.Eldritch, DisplayName = "Eldritch", Description = "Offensive utility mage, uses light, mana, and void magic to cripple enemies." },
            new() { ClassId = eCharacterClass.Mentalist, DisplayName = "Mentalist", Description = "Flexible mage that controls the mind of pets and foes, can support or damage." },
            new() { ClassId = eCharacterClass.Valewalker, DisplayName = "Valewalker", Description = "Scythe-wielding hybrid that can melee and cast nature-based magic." },
            new() { ClassId = eCharacterClass.Hero, DisplayName = "Hero", Description = "Defensive heavy tank with strong survivability, uses large weaponry." },
            new() { ClassId = eCharacterClass.Blademaster, DisplayName = "Blademaster", Description = "Offensive light tank, dual wields weapons and can summon a 3rd blade." },
            new() { ClassId = eCharacterClass.Champion, DisplayName = "Champion", Description = "Offensive hybrid tank that weakens enemies with debuffs." },
            new() { ClassId = eCharacterClass.Nightshade, DisplayName = "Nightshade", Description = "Stealth assassin, dual wields poisoned weapons." },
            new() { ClassId = eCharacterClass.Ranger, DisplayName = "Ranger", Description = "Stealth archer capable of both ranged attacks and dual-wielding." },
        };

        private static readonly List<ClassChoice> MidgardClasses = new()
        {
            new() { ClassId = eCharacterClass.Berserker, DisplayName = "Berserker", Description = "Offensive light tank, uses dual wielding left axe and frenzies into a berserk state." },
            new() { ClassId = eCharacterClass.Bonedancer, DisplayName = "Bonedancer", Description = "Offensive caster, commands many undead minions." },
            new() { ClassId = eCharacterClass.Healer, DisplayName = "Healer", Description = "Primary support class with strong crowd control and healing." },
            new() { ClassId = eCharacterClass.Hunter, DisplayName = "Hunter", Description = "Ranged stealth archer that fights alongside a beast companion and wields spears." },
            new() { ClassId = eCharacterClass.Runemaster, DisplayName = "Runemaster", Description = "Offensive mage, main assist caster of Midgard." },
            new() { ClassId = eCharacterClass.Savage, DisplayName = "Savage", Description = "Offensive light tank that dual wields claws, sacrifices its own HP for combat boosts." },
            new() { ClassId = eCharacterClass.Shaman, DisplayName = "Shaman", Description = "Support caster focused on buffs, endurance regeneration, and disease." },
            new() { ClassId = eCharacterClass.Skald, DisplayName = "Skald", Description = "Melee support hybrid that provides speed, combat songs, and utility magic." },
            new() { ClassId = eCharacterClass.Spiritmaster, DisplayName = "Spiritmaster", Description = "Pet caster using spirit companions and debuff utility." },
            new() { ClassId = eCharacterClass.Thane, DisplayName = "Thane", Description = "Offensive hybrid tank, uses powerful lightning magic." },
            new() { ClassId = eCharacterClass.Warrior, DisplayName = "Warrior", Description = "Defensive heavy tank, uses two handed weapons." },
            new() { ClassId = eCharacterClass.Shadowblade, DisplayName = "Shadowblade", Description = "Stealth assassin specializing in dual-wielding poisoned weapons." },
        };
        #endregion

        public MasterTrainer() : base()
        {
            Level = 50;
            Flags |= eFlags.PEACE;
            MaxSpeedBase = 0;
        }

        [GameServerStartedEvent]
        public static void OnServerStart(DOLEvent e, object sender, EventArgs args)
        {
            LoadCraftedEquipmentTemplates();
        }

        public override bool AddToWorld()
        {
            GuildName = "Master Trainer";
            return base.AddToWorld();
        }

        public override bool CanTrain(GamePlayer player) =>
            player != null && CharacterModeRules.CanUseI50MasterTrainer(player.Level);

        private static List<ClassChoice> GetAvailablePromotions(GamePlayer player)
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

            return classList.Where(c => AlphaTrainer.CanPromoteToClass(player, c.ClassId)).ToList();
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (player.HasCharacterMode(CharacterMode.I50))
            {
                List<ClassChoice> availablePromotions = GetAvailablePromotions(player);
                if (availablePromotions.Count > 0)
                {
                    // Recover characters incorrectly finalized at level 50 in their base
                    // class by returning them to the level 5 promotion stage.
                    player.Level = 5;
                    player.Out.SendUpdatePlayer();
                    player.SaveIntoDatabase();

                    ClearChat(player);
                    ShowClassChoices(player);
                    return true;
                }

                player.Out.SendMessage(
                    "Your i50 respecs are free. Keep me targeted and use /respec ALL, /respec REALM, or /respec <specialization name>. Use /respec by itself to see this help again.",
                    eChatType.CT_Advise,
                    eChatLoc.CL_PopupWindow);
                return true;
            }

            if (!CanOfferI50(player, out string reason))
            {
                SayTo(player, reason);
                return true;
            }

            string confirmation = "Activate i50 mode? You will become level 50, be raised to at least realm rank 5, and gain access to all i50 services.\n\n";
            if (CharacterModeRules.ShouldShowI50RewardWarning(player.Level, player.CreationDate))
            {
                confirmation += "By choosing i50, this character will receive:\n"
                    + "- No name reservation\n"
                    + "- No RR6 unlock\n"
                    + "- No Trailblazer unlock\n\n";
            }

            player.Out.SendCustomDialog(confirmation + "This cannot be undone.", OnI50Response);
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text))
                return false;

            if (source is not GamePlayer player)
                return false;

            if (!player.HasCharacterMode(CharacterMode.I50) || !IsAwaitingAdvancedClass(player))
                return false;

            var availablePromotions = GetAvailablePromotions(player);
            if (availablePromotions.Count == 0)
                return false;

            string trimmed = text.Trim().TrimStart('[').TrimEnd(']');
            var chosen = availablePromotions.FirstOrDefault(c => c.DisplayName.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            if (chosen == null)
                return false;

            OnClassSelected(player, chosen);
            return true;
        }

        private static void OnI50Response(GamePlayer player, byte response)
        {
            if (response != 0x01)
            {
                player.Out.SendMessage("Speak with me again if you change your mind.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            if (player.HasCharacterMode(CharacterMode.I50))
                return;

            if (!CanOfferI50(player, out string reason))
            {
                player.Out.SendMessage(reason, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            player.SetCharacterMode(CharacterMode.I50, true);
            // Grant these once at activation so completing or recovering class selection
            // cannot duplicate the money award.
            RunWithoutPlayerNews(player, () =>
            {
                GrantI50Resources(player);
                if (player.Level < 5)
                    player.Level = 5;
            });

            if (IsAwaitingAdvancedClass(player))
            {
                SendI50UpdatesAndSave(player);

                player.Out.SendMessage("i50 mode is now active. Choose the calling you wish to embrace:", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                ShowClassChoices(player);
                return;
            }

            CompleteI50Onboarding(player);
        }

        private void OnClassSelected(GamePlayer player, ClassChoice chosen)
        {
            if (!PromotePlayer(player, (int)chosen.ClassId, $"You have chosen the path of the {chosen.DisplayName}.", null))
            {
                player.Out.SendMessage("Something went wrong while choosing your class. Please try again.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            CompleteI50Onboarding(player);
        }

        private static void ShowClassChoices(GamePlayer player)
        {
            if (player.Level != 5)
                return;

            var availablePromotions = GetAvailablePromotions(player);
            if (availablePromotions.Count == 0)
                return;

            string msg = "Choose your class by clicking a link or whispering the name:\n\n";
            foreach (var choice in availablePromotions)
            {
                msg += $"[{choice.DisplayName}]\n{choice.Description}\n\n";
            }
            player.Out.SendMessage(msg.TrimEnd(), eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }

        private static bool CanOfferI50(GamePlayer player, out string reason)
        {
            if (CharacterModeRules.IsRaceTo50(player))
            {
                reason = "Race to 50 characters cannot activate i50 mode.";
                return false;
            }

            reason = null;
            return true;
        }

        private static bool IsAwaitingAdvancedClass(GamePlayer player)
        {
            return player.Level == 5 && GetAvailablePromotions(player).Count > 0;
        }

        private static void PrepareI50Player(GamePlayer player)
        {
            RunWithoutPlayerNews(player, () => player.Level = 50);
            GrantI50RealmPoints(player);
            player.RefreshSpecDependantSkills(false);
            player.Health = player.MaxHealth;
            player.Mana = player.MaxMana;
        }

        private static void RunWithoutPlayerNews(GamePlayer player, Action action)
        {
            bool wasSuppressed = player.TempProperties.GetProperty<bool>(GamePlayer.SUPPRESS_NEWS_PROPERTY);
            player.TempProperties.SetProperty(GamePlayer.SUPPRESS_NEWS_PROPERTY, true);

            try
            {
                action();
            }
            finally
            {
                if (wasSuppressed)
                    player.TempProperties.SetProperty(GamePlayer.SUPPRESS_NEWS_PROPERTY, true);
                else
                    player.TempProperties.RemoveProperty(GamePlayer.SUPPRESS_NEWS_PROPERTY);
            }
        }

        private static void CompleteI50Onboarding(GamePlayer player)
        {
            PrepareI50Player(player);
            GrantCraftedEquipment(player);

            if (I50StatRepair.TryRepair(player, out int adjustedStatPoints))
            {
                Log.Warn($"Repaired {adjustedStatPoints} i50 stat points during onboarding for {player.Name} ({player.ObjectId}).");
            }

            SendI50UpdatesAndSave(player);

            player.Out.SendMessage($"You have embraced i50 as a level 50 {player.CharacterClass.Name} with at least realm rank 5, 100 platinum, and 1300 skill in every craft.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void SendI50UpdatesAndSave(GamePlayer player)
        {
            player.Out.SendUpdatePlayer();
            player.Out.SendUpdatePoints();
            player.Out.SendUpdatePlayerSkills(true);
            player.Out.SendCharStatsUpdate();
            player.Out.SendUpdateCraftingSkills();
            player.BroadcastLivingEquipmentUpdate();
            player.UpdatePlayerStatus();
            player.SaveIntoDatabase();
        }

        private static void GrantI50Resources(GamePlayer player)
        {
            player.AddMoney(EMoneySource.I50StarterGrant, I50Money);

            foreach (eCraftingSkill skill in Enum.GetValues(typeof(eCraftingSkill)).Cast<eCraftingSkill>().Distinct())
            {
                if (skill == eCraftingSkill.NoCrafting)
                    continue;

                int currentSkill = player.GetCraftingSkillValue(skill);
                if (currentSkill < 0)
                    player.AddCraftingSkill(skill, I50CraftingSkill);
                else if (currentSkill < I50CraftingSkill)
                    player.GainCraftingSkill(skill, I50CraftingSkill - currentSkill);
            }
        }

        private static void GrantI50RealmPoints(GamePlayer player)
        {
            string mockMode = player.TempProperties.GetProperty<string>(CharacterModeRules.I50RewardMockPropertyKey, null);
            bool isRaceWinner;
            bool isTrailblazer;
            if (mockMode != null)
            {
                isRaceWinner = mockMode.Equals("racewinner", StringComparison.OrdinalIgnoreCase);
                isTrailblazer = mockMode.Equals("trailblazer", StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                DbAccountXCustomParam[] customParams = player.Client?.Account?.CustomParams ?? [];
                isRaceWinner = CharacterModeRules.HasAccountCustomParam(customParams, CharacterModeRules.I50RaceWinnerParamKey);
                isTrailblazer = CharacterModeRules.HasAccountCustomParam(customParams, CharacterModeRules.I50TrailblazerParamKey);
            }

            long rewardRealmPoints = CharacterModeRules.GetI50RealmPointReward(isRaceWinner, isTrailblazer);
            player.GainRealmPoints(rewardRealmPoints, false);
        }

        private static void GrantCraftedEquipment(GamePlayer player)
        {
            if (player is not BTPlayer btPlayer)
                return;

            List<CraftedEquipmentTemplate> craftedTemplates = LoadCraftedEquipmentTemplates();
            if (craftedTemplates.Count == 0)
                return;

            List<DbItemTemplate> selectedTemplates = SelectBestCraftedEquipment(btPlayer, craftedTemplates);
            if (selectedTemplates.Count == 0)
                return;

            HashSet<string> existingItems = player.Inventory
                .GetItemRange(eInventorySlot.MinEquipable, eInventorySlot.LastBackpack)
                .Select(GetGrantedTemplateId)
                .Where(id => !string.IsNullOrEmpty(id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            List<DbItemTemplate> templatesToAutoEquip = BuildAutoEquipTemplates(selectedTemplates);

            player.Inventory.BeginChanges();
            try
            {
                foreach (DbItemTemplate template in selectedTemplates)
                {
                    if (!existingItems.Add(template.Id_nb))
                        continue;

                    eInventorySlot backpackSlot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (backpackSlot == eInventorySlot.Invalid)
                    {
                        player.Out.SendMessage("Your backpack is full, so I could not hand you the rest of your free equipment.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    GameInventoryItem inventoryItem = GameInventoryItem.Create(BTUtils.CreateItemUnique(template));
                    if (!player.Inventory.AddItem(backpackSlot, inventoryItem))
                        continue;
                }

                foreach (DbItemTemplate templateToEquip in templatesToAutoEquip)
                {
                    DbInventoryItem backpackItem = player.Inventory
                        .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                        .FirstOrDefault(item => string.Equals(GetGrantedTemplateId(item), templateToEquip.Id_nb, StringComparison.OrdinalIgnoreCase));

                    if (backpackItem == null)
                        continue;

                    PlayerMoveItemRequestHandler.EquipItem(
                        player,
                        (eInventorySlot)backpackItem.SlotPosition,
                        (eInventorySlot)templateToEquip.Item_Type,
                        backpackItem.Count);
                }
            }
            finally
            {
                player.Inventory.CommitChanges();
            }
        }

        private static List<CraftedEquipmentTemplate> LoadCraftedEquipmentTemplates()
        {
            if (CachedCraftedEquipmentTemplates != null)
                return CachedCraftedEquipmentTemplates;

            lock (CraftedEquipmentCacheLock)
            {
                if (CachedCraftedEquipmentTemplates != null)
                    return CachedCraftedEquipmentTemplates;

                CachedCraftedEquipmentTemplates = LoadCraftedEquipmentTemplatesFromDatabase();
                return CachedCraftedEquipmentTemplates;
            }
        }

        private static List<CraftedEquipmentTemplate> LoadCraftedEquipmentTemplatesFromDatabase()
        {
            try
            {
                Dictionary<string, int> highestCraftingLevelById = GameServer.Database.SelectAllObjects<DbCraftedItem>()
                    .Where(craftedItem => craftedItem != null && !string.IsNullOrWhiteSpace(craftedItem.Id_nb))
                    .GroupBy(craftedItem => craftedItem.Id_nb, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        group => group.Key,
                        group => group.Max(craftedItem => craftedItem.CraftingLevel),
                        StringComparer.OrdinalIgnoreCase);

                if (highestCraftingLevelById.Count == 0)
                    return new List<CraftedEquipmentTemplate>();

                return GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("Id_nb").IsIn(highestCraftingLevelById.Keys))
                    .Where(template => template != null && template.Level >= 40 && IsSupportedCraftedTemplate(template))
                    .Select(template => new CraftedEquipmentTemplate(template, highestCraftingLevelById[template.Id_nb]))
                    .OrderByDescending(entry => entry.Template.Level)
                    .ThenByDescending(entry => entry.CraftingLevel)
                    .ThenBy(entry => entry.Template.Item_Type)
                    .ThenBy(entry => entry.Template.Object_Type)
                    .ThenBy(entry => entry.Template.Id_nb)
                    .ToList();
            }
            catch (Exception ex)
            {
                if (Log.IsErrorEnabled)
                    Log.Error("Failed to load crafted MasterTrainer equipment.", ex);

                return new List<CraftedEquipmentTemplate>();
            }
        }

        private static List<DbItemTemplate> SelectBestCraftedEquipment(BTPlayer player, List<CraftedEquipmentTemplate> craftedTemplates)
        {
            Dictionary<EquipmentSelectionKey, CraftedEquipmentTemplate> bestTemplatesByKey = new();

            foreach (CraftedEquipmentTemplate craftedTemplate in craftedTemplates)
            {
                DbItemTemplate template = craftedTemplate.Template;
                if (!ShouldGrantCraftedTemplate(player, template))
                    continue;

                EquipmentSelectionKey key = GetEquipmentSelectionKey(template);
                if (!bestTemplatesByKey.TryGetValue(key, out CraftedEquipmentTemplate existingTemplate)
                    || IsBetterCraftedTemplate(craftedTemplate, existingTemplate))
                {
                    bestTemplatesByKey[key] = craftedTemplate;
                }
            }

            return bestTemplatesByKey.Values
                .Select(entry => entry.Template)
                .OrderBy(template => template.Item_Type)
                .ThenBy(template => template.Object_Type)
                .ThenBy(template => template.Type_Damage)
                .ThenBy(template => template.DPS_AF)
                .ThenBy(template => template.Id_nb)
                .ToList();
        }

        private static List<DbItemTemplate> BuildAutoEquipTemplates(List<DbItemTemplate> selectedTemplates)
        {
            List<DbItemTemplate> templatesToAutoEquip = selectedTemplates
                .Where(IsFreeArmorTemplate)
                .OrderBy(template => Array.IndexOf(FreeArmorSlots, (eInventorySlot)template.Item_Type))
                .ToList();

            DbItemTemplate bestRightHand = GetBestTemplateForSlot(selectedTemplates, eInventorySlot.RightHandWeapon);
            DbItemTemplate bestLeftHand = GetBestTemplateForSlot(selectedTemplates, eInventorySlot.LeftHandWeapon);
            DbItemTemplate bestTwoHand = GetBestTemplateForSlot(selectedTemplates, eInventorySlot.TwoHandWeapon);
            DbItemTemplate bestDistance = GetBestTemplateForSlot(selectedTemplates, eInventorySlot.DistanceWeapon);

            if (bestRightHand != null)
            {
                templatesToAutoEquip.Add(bestRightHand);
                if (bestLeftHand != null)
                    templatesToAutoEquip.Add(bestLeftHand);
            }
            else if (bestTwoHand != null)
            {
                templatesToAutoEquip.Add(bestTwoHand);
            }

            if (bestDistance != null)
                templatesToAutoEquip.Add(bestDistance);

            return templatesToAutoEquip;
        }

        private static DbItemTemplate GetBestTemplateForSlot(IEnumerable<DbItemTemplate> selectedTemplates, eInventorySlot slot)
        {
            return selectedTemplates
                .Where(template => (eInventorySlot)template.Item_Type == slot && !GlobalConstants.IsInstrument(template.Object_Type))
                .OrderByDescending(template => template.Level)
                .ThenByDescending(template => template.Bonus)
                .ThenBy(template => template.Id_nb)
                .FirstOrDefault();
        }

        private static bool ShouldGrantCraftedTemplate(BTPlayer player, DbItemTemplate template)
        {
            if (template == null || !player.HasAbilityToUseItem(template))
                return false;

            // HasAbilityToUseItem returns true for every item on a GM account, and IsItemGoodForPlayer
            // treats all shields as one weapon type, so instruments and shield sizes are checked directly.
            if (GlobalConstants.IsInstrument(template.Object_Type))
                return player.HasAbility(DOL.GS.Abilities.Weapon_Instruments);

            if ((eObjectType)template.Object_Type is eObjectType.Shield)
            {
                int requiredShieldLevel = Math.Max(template.Type_Damage, ShieldLevel.Small);
                return player.GetAbilityLevel(DOL.GS.Abilities.Shield) >= requiredShieldLevel;
            }

            if (IsFreeArmorTemplate(template) || GlobalConstants.IsWeapon(template.Object_Type))
                return BTUtils.IsItemGoodForPlayer(player, template);

            return false;
        }

        private static EquipmentSelectionKey GetEquipmentSelectionKey(DbItemTemplate template)
        {
            if (IsFreeArmorTemplate(template))
                return new EquipmentSelectionKey(template.Item_Type, 0, 0, 0);

            int instrumentType = GlobalConstants.IsInstrument(template.Object_Type) ? template.DPS_AF : 0;
            return new EquipmentSelectionKey(template.Item_Type, template.Object_Type, template.Type_Damage, instrumentType);
        }

        private static bool IsBetterCraftedTemplate(CraftedEquipmentTemplate candidate, CraftedEquipmentTemplate current)
        {
            int comparison = candidate.Template.Level.CompareTo(current.Template.Level);
            if (comparison != 0)
                return comparison > 0;

            comparison = candidate.CraftingLevel.CompareTo(current.CraftingLevel);
            if (comparison != 0)
                return comparison > 0;

            comparison = candidate.Template.Bonus.CompareTo(current.Template.Bonus);
            if (comparison != 0)
                return comparison > 0;

            comparison = string.Compare(candidate.Template.Name, current.Template.Name, StringComparison.OrdinalIgnoreCase);
            if (comparison != 0)
                return comparison < 0;

            return string.Compare(candidate.Template.Id_nb, current.Template.Id_nb, StringComparison.OrdinalIgnoreCase) < 0;
        }

        private static bool IsSupportedCraftedTemplate(DbItemTemplate template)
        {
            if (template == null)
                return false;

            if (IsFreeArmorTemplate(template))
                return true;

            if ((eInventorySlot)template.Item_Type is < eInventorySlot.RightHandWeapon or > eInventorySlot.DistanceWeapon)
                return false;

            return GlobalConstants.IsWeapon(template.Object_Type) || GlobalConstants.IsInstrument(template.Object_Type);
        }

        private static bool IsFreeArmorTemplate(DbItemTemplate template)
        {
            return template != null && FreeArmorSlots.Contains((eInventorySlot)template.Item_Type);
        }

        private static string GetGrantedTemplateId(DbInventoryItem item)
        {
            if (item == null)
                return null;

            if (!string.IsNullOrWhiteSpace(item.ITemplate_Id))
                return item.ITemplate_Id;

            string itemId = item.Id_nb;
            if (string.IsNullOrWhiteSpace(itemId))
                return null;

            int separatorIndex = itemId.IndexOf(DbItemUnique.UNIQUE_SEPARATOR, StringComparison.Ordinal);
            return separatorIndex > 0 ? itemId[..separatorIndex] : itemId;
        }
    }
}
