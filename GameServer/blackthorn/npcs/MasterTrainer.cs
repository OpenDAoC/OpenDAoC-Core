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
    /// Offers level 1 players the choice to activate i50 character mode, then lets them
    /// pick their advanced class and jump straight to level 50.
    /// </summary>
    public class MasterTrainer : GameTrainer
    {
        private static readonly Logger Log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly object FreeEquipmentCacheLock = new();
        private static List<DbItemTemplate> CachedFreeEquipmentTemplates;

        private static readonly eInventorySlot[] FreeArmorSlots =
        {
            eInventorySlot.HeadArmor,
            eInventorySlot.HandsArmor,
            eInventorySlot.FeetArmor,
            eInventorySlot.TorsoArmor,
            eInventorySlot.LegsArmor,
            eInventorySlot.ArmsArmor
        };

        private class ClassChoice
        {
            public eCharacterClass ClassId;
            public string DisplayName;
            public string Description;
        }

        #region Class Choices - ALBION, HIBERNIA, MIDGARD
        private static readonly List<ClassChoice> AlbionClasses = new()
        {
            new() { ClassId = eCharacterClass.Armsman, DisplayName = "Armsman", Description = "Heavy melee fighter, master of weapons and armor." },
            new() { ClassId = eCharacterClass.Cabalist, DisplayName = "Cabalist", Description = "Pet caster, summons undead constructs to fight." },
            new() { ClassId = eCharacterClass.Cleric, DisplayName = "Cleric", Description = "Primary healer with smite and buff support." },
            new() { ClassId = eCharacterClass.Friar, DisplayName = "Friar", Description = "Melee healer, hybrid fighter with staff combat." },
            new() { ClassId = eCharacterClass.Infiltrator, DisplayName = "Infiltrator", Description = "Stealther, excels at burst melee damage." },
            new() { ClassId = eCharacterClass.Mercenary, DisplayName = "Mercenary", Description = "Dual-wielding melee fighter." },
            new() { ClassId = eCharacterClass.Minstrel, DisplayName = "Minstrel", Description = "Support caster with charm and crowd control instruments." },
            new() { ClassId = eCharacterClass.Necromancer, DisplayName = "Necromancer", Description = "Pet caster, controls an undead servant from the shadows." },
            new() { ClassId = eCharacterClass.Paladin, DisplayName = "Paladin", Description = "Melee tank with defensive chants and healing support." },
            new() { ClassId = eCharacterClass.Reaver, DisplayName = "Reaver", Description = "Hybrid melee fighter with self-buffing chants." },
            new() { ClassId = eCharacterClass.Sorcerer, DisplayName = "Sorcerer", Description = "Crowd control and debuff caster." },
            new() { ClassId = eCharacterClass.Theurgist, DisplayName = "Theurgist", Description = "Elemental pet caster, summons animated spirits." },
            new() { ClassId = eCharacterClass.Wizard, DisplayName = "Wizard", Description = "Pure damage caster, master of elemental bolts." },
            new() { ClassId = eCharacterClass.Scout, DisplayName = "Scout", Description = "Ranged fighter, master of the bow." },
        };

        private static readonly List<ClassChoice> HiberniaClasses = new()
        {
            new() { ClassId = eCharacterClass.Animist, DisplayName = "Animist", Description = "Pet caster, summons turrets and plants to fight." },
            new() { ClassId = eCharacterClass.Bard, DisplayName = "Bard", Description = "Support caster with charm, speed, and crowd control music." },
            new() { ClassId = eCharacterClass.Druid, DisplayName = "Druid", Description = "Primary healer with nature-based support and pets." },
            new() { ClassId = eCharacterClass.Warden, DisplayName = "Warden", Description = "Melee tank with group healing chants." },
            new() { ClassId = eCharacterClass.Enchanter, DisplayName = "Enchanter", Description = "Pet caster and crowd control specialist." },
            new() { ClassId = eCharacterClass.Eldritch, DisplayName = "Eldritch", Description = "Crowd control and debuff caster." },
            new() { ClassId = eCharacterClass.Mentalist, DisplayName = "Mentalist", Description = "Pure damage caster with mental bolts." },
            new() { ClassId = eCharacterClass.Valewalker, DisplayName = "Valewalker", Description = "Hybrid melee fighter that channels nature's fury." },
            new() { ClassId = eCharacterClass.Hero, DisplayName = "Hero", Description = "Heavy melee tank and shield fighter." },
            new() { ClassId = eCharacterClass.Blademaster, DisplayName = "Blademaster", Description = "Dual-wielding melee fighter." },
            new() { ClassId = eCharacterClass.Champion, DisplayName = "Champion", Description = "Hybrid melee fighter with self-buffing spells." },
            new() { ClassId = eCharacterClass.Nightshade, DisplayName = "Nightshade", Description = "Stealther, excels at burst melee damage." },
            new() { ClassId = eCharacterClass.Ranger, DisplayName = "Ranger", Description = "Stealthers with a bow." },
        };

        private static readonly List<ClassChoice> MidgardClasses = new()
        {
            new() { ClassId = eCharacterClass.Berserker, DisplayName = "Berserker", Description = "Dual-wielding melee fighter." },
            new() { ClassId = eCharacterClass.Bonedancer, DisplayName = "Bonedancer", Description = "Pet caster, commands an undead skeleton army." },
            new() { ClassId = eCharacterClass.Healer, DisplayName = "Healer", Description = "Primary healer with buffs and support." },
            new() { ClassId = eCharacterClass.Hunter, DisplayName = "Hunter", Description = "Stealthers with a bow." },
            new() { ClassId = eCharacterClass.Runemaster, DisplayName = "Runemaster", Description = "Crowd control and debuff caster." },
            new() { ClassId = eCharacterClass.Savage, DisplayName = "Savage", Description = "Self-buffing melee fighter with elemental weapon damage." },
            new() { ClassId = eCharacterClass.Shaman, DisplayName = "Shaman", Description = "Support caster with buffs and pets." },
            new() { ClassId = eCharacterClass.Skald, DisplayName = "Skald", Description = "Melee fighter with support songs." },
            new() { ClassId = eCharacterClass.Spiritmaster, DisplayName = "Spiritmaster", Description = "Pet caster, summons spectral allies." },
            new() { ClassId = eCharacterClass.Thane, DisplayName = "Thane", Description = "Melee tank with elemental damage spells." },
            new() { ClassId = eCharacterClass.Warrior, DisplayName = "Warrior", Description = "Heavy melee tank and shield fighter." },
            new() { ClassId = eCharacterClass.Shadowblade, DisplayName = "Shadowblade", Description = "Stealthers, excel at burst melee damage." },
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
            LoadFreeEquipmentTemplates();
        }

        public override bool AddToWorld()
        {
            GuildName = "Master Trainer";
            return base.AddToWorld();
        }

        // This trainer doesn't offer normal spec training; it only handles i50 onboarding.
        public override bool CanTrain(GamePlayer player) => false;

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
                if (player.Level == 5 && GetAvailablePromotions(player).Count > 0)
                {
                    ClearChat(player);
                    ShowClassChoices(player);
                    return true;
                }

                SayTo(player, "You have already embraced i50. There is nothing more for me to offer you.");
                return true;
            }

            if (!CanOfferI50(player, out string reason))
            {
                SayTo(player, reason);
                return true;
            }

            player.Out.SendCustomDialog("Do you really want to activate i50 mode? This cannot be undone.", OnI50Response);
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text))
                return false;

            if (source is not GamePlayer player)
                return false;

            if (!player.HasCharacterMode(CharacterMode.I50))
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
            player.Level = 5;
            player.Out.SendUpdatePlayer();
            player.SaveIntoDatabase();

            player.Out.SendMessage("i50 mode is now active. Choose the calling you wish to embrace:", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            ShowClassChoices(player);
        }

        private void OnClassSelected(GamePlayer player, ClassChoice chosen)
        {
            if (!PromotePlayer(player, (int)chosen.ClassId, $"You have chosen the path of the {chosen.DisplayName}.", null))
            {
                player.Out.SendMessage("Something went wrong while choosing your class. Please try again.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Level = 50;
            player.Health = player.MaxHealth;
            player.Mana = player.MaxMana;

            GrantFreeEquipment(player);

            player.Out.SendUpdatePlayer();
            player.Out.SendUpdatePoints();
            player.Out.SendCharStatsUpdate();
            player.Out.SendUpdateCraftingSkills();
            player.BroadcastLivingEquipmentUpdate();
            player.UpdatePlayerStatus();
            player.SaveIntoDatabase();

            player.Out.SendMessage($"You have embraced i50 as a level 50 {player.CharacterClass.Name}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void ShowClassChoices(GamePlayer player)
        {
            var availablePromotions = GetAvailablePromotions(player);
            if (availablePromotions.Count == 0)
            {
                player.Level = 50;
                player.Out.SendMessage("You have no advanced calling available to embrace, so I have carried you straight to level 50.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.SaveIntoDatabase();
                return;
            }

            string msg = "Choose your class by clicking a link or whispering the name:\n\n";
            foreach (var choice in availablePromotions)
            {
                msg += $"[{choice.DisplayName}]\n{choice.Description}\n\n";
            }
            player.Out.SendMessage(msg.TrimEnd(), eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }

        private static bool CanOfferI50(GamePlayer player, out string reason)
        {
            if (player.Level != 1)
            {
                reason = "Character modes must be activated at level 1.";
                return false;
            }

            if (player.RealmPoints > 0)
            {
                reason = "Character modes must be activated before earning realm points.";
                return false;
            }

            reason = null;
            return true;
        }

        private static void GrantFreeEquipment(GamePlayer player)
        {
            if (player is not BTPlayer btPlayer)
                return;

            List<DbItemTemplate> freeTemplates = LoadFreeEquipmentTemplates();
            if (freeTemplates.Count == 0)
                return;

            HashSet<string> existingItems = player.Inventory
                .GetItemRange(eInventorySlot.MinEquipable, eInventorySlot.LastBackpack)
                .Select(item => item.Id_nb)
                .Where(id => !string.IsNullOrEmpty(id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            List<DbItemTemplate> armorToEquip = new();

            player.Inventory.BeginChanges();
            try
            {
                foreach (DbItemTemplate template in freeTemplates)
                {
                    if (!ShouldGrantFreeTemplate(btPlayer, template))
                        continue;

                    if (!existingItems.Add(template.Id_nb))
                        continue;

                    eInventorySlot backpackSlot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (backpackSlot == eInventorySlot.Invalid)
                    {
                        player.Out.SendMessage("Your backpack is full, so I could not hand you the rest of your free equipment.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    GameInventoryItem inventoryItem = GameInventoryItem.Create(template);
                    if (!player.Inventory.AddItem(backpackSlot, inventoryItem))
                        continue;

                    if (IsFreeArmorTemplate(template))
                    {
                        armorToEquip.Add(template);
                    }
                }

                foreach (DbItemTemplate armorTemplate in armorToEquip)
                {
                    DbInventoryItem backpackItem = player.Inventory
                        .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                        .FirstOrDefault(item => string.Equals(item.Id_nb, armorTemplate.Id_nb, StringComparison.OrdinalIgnoreCase));

                    if (backpackItem == null)
                        continue;

                    PlayerMoveItemRequestHandler.EquipItem(
                        player,
                        (eInventorySlot)backpackItem.SlotPosition,
                        (eInventorySlot)armorTemplate.Item_Type,
                        backpackItem.Count);
                }
            }
            finally
            {
                player.Inventory.CommitChanges();
            }
        }

        private static List<DbItemTemplate> LoadFreeEquipmentTemplates()
        {
            if (CachedFreeEquipmentTemplates != null)
                return CachedFreeEquipmentTemplates;

            lock (FreeEquipmentCacheLock)
            {
                if (CachedFreeEquipmentTemplates != null)
                    return CachedFreeEquipmentTemplates;

                CachedFreeEquipmentTemplates = LoadFreeEquipmentTemplatesFromDatabase();
                return CachedFreeEquipmentTemplates;
            }
        }

        private static List<DbItemTemplate> LoadFreeEquipmentTemplatesFromDatabase()
        {
            try
            {
                return DOLDB<DbItemTemplate>.SelectObjects(DB.Column("Id_nb").IsLike("free_%"))
                    .Where(template => template != null && IsSupportedFreeTemplate(template))
                    .OrderBy(template => template.Item_Type)
                    .ThenBy(template => template.Object_Type)
                    .ThenBy(template => template.Id_nb)
                    .ToList();
            }
            catch (Exception ex)
            {
                if (Log.IsErrorEnabled)
                    Log.Error("Failed to load free MasterTrainer equipment.", ex);

                return new List<DbItemTemplate>();
            }
        }

        private static bool ShouldGrantFreeTemplate(BTPlayer player, DbItemTemplate template)
        {
            if (IsFreeArmorTemplate(template) || GlobalConstants.IsWeapon(template.Object_Type))
                return BTUtils.IsItemGoodForPlayer(player, template);

            if ((eObjectType)template.Object_Type == eObjectType.Shield)
                return player.HasAbilityToUseItem(template);

            if (GlobalConstants.IsInstrument(template.Object_Type))
                return player.HasAbilityToUseItem(template);

            return false;
        }

        private static bool IsSupportedFreeTemplate(DbItemTemplate template)
        {
            if (template == null)
                return false;

            if (IsFreeArmorTemplate(template))
                return true;

            if ((eInventorySlot)template.Item_Type is < eInventorySlot.RightHandWeapon or > eInventorySlot.DistanceWeapon)
                return false;

            return GlobalConstants.IsWeapon(template.Object_Type)
                || (eObjectType)template.Object_Type == eObjectType.Shield
                || GlobalConstants.IsInstrument(template.Object_Type);
        }

        private static bool IsFreeArmorTemplate(DbItemTemplate template)
        {
            return template != null && FreeArmorSlots.Contains((eInventorySlot)template.Item_Type);
        }
    }
}
