using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.SalvageCalc;
using DOL.Language;

namespace DOL.GS
{
    public class EnhancementCraftAction
    {
        protected static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private BTPlayer _owner;
        private GameInventoryItem _weapon;
        private AbstractCraftingSkill _skill;
        private List<eCraftingSkill> _secondarySkills;
        private int _materialsNeeded;
        private string _materialId;
        private int _craftTime;
        private long _startTick;
        private bool _finishedCraft;

        private long EndTime => _startTick + _craftTime;

        public EnhancementCraftAction(BTPlayer owner, GameInventoryItem weapon, AbstractCraftingSkill skill, List<eCraftingSkill> secondarySkills, int materialsNeeded, string materialId)
        {
            _owner = owner;
            _weapon = weapon;
            _skill = skill;
            _secondarySkills = secondarySkills;
            _materialsNeeded = materialsNeeded;
            _materialId = materialId;
            _startTick = GameLoop.GameLoopTime;
            _craftTime = 3000; // 3 seconds
            _finishedCraft = false;
        }

        public void Tick()
        {
            if (_finishedCraft)
                return;

            if (_owner.IsMezzed || _owner.IsStunned)
            {
                CleanupCraftAction();
                return;
            }

            if (_owner.CurrentSpellHandler?.Spell.Uninterruptible == false)
            {
                CleanupCraftAction();
                return;
            }

            if (_owner.IsMoving)
            {
                CleanupCraftAction();
                _owner.Out.SendMessage(LanguageMgr.GetTranslation(_owner.Client.Account.Language, "AbstractCraftingSkill.CraftItem.MoveAndInterrupt"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (GameServiceUtils.ShouldTick(EndTime))
                CompleteEnhancement();
        }

        public void CleanupCraftAction()
        {
            _finishedCraft = true;
            _owner.Out.SendCloseTimerWindow();
            _owner.craftComponent.EnhancementCraftAction = null;
            _owner.craftComponent.CraftState = false;
            ServiceObjectStore.Remove(_owner.craftComponent);
        }

        private void CompleteEnhancement()
        {
            _finishedCraft = true;
            _owner.Out.SendCloseTimerWindow();

            try
            {
                // Remove materials from inventory
                int removedSoFar = 0;
                var materialsInInventory = _owner.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                    .Where(item => item.Id_nb == _materialId)
                    .ToList();

                foreach (var material in materialsInInventory)
                {
                    int countToRemove = Math.Min(_materialsNeeded - removedSoFar, material.Count);
                    _owner.Inventory.RemoveCountFromStack(material, countToRemove);
                    removedSoFar += countToRemove;
                    if (removedSoFar >= _materialsNeeded) break;
                }

                // Remove the original weapon
                _owner.Inventory.RemoveItem(_weapon);

                // Create enhanced version
                DbItemUnique unique = new DbItemUnique(_weapon.Template);
                DbItemData itemData = _weapon.GetItemData();
                
                // Apply enhancement effects
                EnhancementPreview preview = new EnhancementPreview();
                EnhancementResult enhanceResult = _skill.EnhanceItem(_owner, preview, unique, _weapon);

                // Add enhancement description
                if (unique.Description == null)
                {
                    unique.Description = "";
                }
                string crafterName = EnhancementManager.GetCrafterName(_skill.eSkill);
                
                // Determine if this is primary or secondary enhancement
                bool isPrimarySkill = _skill.eSkill == eCraftingSkill.WeaponCrafting ||
                                     _skill.eSkill == eCraftingSkill.ArmorCrafting ||
                                     _skill.eSkill == eCraftingSkill.Fletching ||
                                     _skill.eSkill == eCraftingSkill.Tailoring;
                                     
                bool isSecondarySkill = _skill.eSkill == eCraftingSkill.SpellCrafting ||
                                       _skill.eSkill == eCraftingSkill.Alchemy;
                
                if (isPrimarySkill)
                {
                    unique.Description += "\nUpgraded by " + crafterName + " " + _owner.Name;
                }
                else if (isSecondarySkill)
                {
                    unique.Description += "\nSecondary Enhancement by " + crafterName + " " + _owner.Name;
                }

                // Cap the level at 50 if enhancement increases it
                if (unique.Level > 50)
                {
                    unique.Level = 50;
                }

                // Focus bonuses are now handled in the EnhanceItem method

                // Save to database and create new inventory item
                GameServer.Database.AddObject(unique);
                DbInventoryItem newInventoryItem = GameInventoryItem.Create(unique as DbItemTemplate);
                if (_weapon.IsCrafted)
                    newInventoryItem.IsCrafted = true;
                if (_weapon.Creator != "")
                    newInventoryItem.Creator = _weapon.Creator;
                newInventoryItem.Count = 1;

                // Initialize quality assessment tracking for all enhancements
                InitializeQualityAssessmentTracking(newInventoryItem, itemData);

                _owner.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newInventoryItem);
                _owner.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { newInventoryItem });

                // Give skill points - 1 to primary, 1 to each secondary
                _owner.GainCraftingSkill(_owner.CraftingPrimarySkill, 1);
                foreach (eCraftingSkill skill in _secondarySkills)
                {
                    _owner.GainCraftingSkill(skill, 1);
                }
                _owner.Out.SendUpdateCraftingSkills();

                // Notify events
                //_owner.Notify(GamePlayerEvent.EnhanceItem, _owner, new EnhanceEventArgs(_weapon));
                //_owner.OnDoAction(EPlayerAction.EnhanceItem, new EnhanceEventArgs(_weapon));

                _owner.SaveIntoDatabase();
                _owner.Out.SendMessage($"You have successfully enhanced {newInventoryItem.Name}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                
                // Send quality assessment notification for all enhancements
                _owner.Out.SendMessage("Quality assessment process initiated! Kill green+ mobs while wearing this item to earn crafting skill points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                _owner.Out.SendMessage("Use /quality [slot] to check your progress at any time.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            catch (Exception ex)
            {
                log.Error($"Error completing enhancement for player {_owner.Name}: {ex.Message}");
                _owner.Out.SendMessage("An error occurred while enhancing the item.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            finally
            {
                CleanupCraftAction();
            }
        }

        /// <summary>
        /// Initializes quality assessment tracking for an enhanced item
        /// </summary>
        private void InitializeQualityAssessmentTracking(DbInventoryItem item, DbItemData itemDataToCopy)
        {
            Console.WriteLine(" InitializeQualityAssessmentTracking");
            
            // Determine if this is primary or secondary enhancement
            bool isPrimarySkill = _skill.eSkill == eCraftingSkill.WeaponCrafting ||
                                 _skill.eSkill == eCraftingSkill.ArmorCrafting ||
                                 _skill.eSkill == eCraftingSkill.Fletching ||
                                 _skill.eSkill == eCraftingSkill.Tailoring;
                                 
            bool isSecondarySkill = _skill.eSkill == eCraftingSkill.SpellCrafting ||
                                   _skill.eSkill == eCraftingSkill.Alchemy;

            DbItemData itemData = new DbItemData
            {
                Id_nb = item.Id_nb,
                QualityAssessmentXP = 0,
                SecondaryQualityAssessmentXP = 0,
                CraftedBy = itemDataToCopy?.CraftedBy ?? string.Empty,
                CraftedInTown = itemDataToCopy?.CraftedInTown ?? string.Empty,
                IsCrafted = itemDataToCopy?.IsCrafted ?? item.IsCrafted,
                BoughtInTown = itemDataToCopy?.BoughtInTown ?? string.Empty,
                ItemLevelPreEnhancement = itemDataToCopy?.ItemLevelPreEnhancement ?? item.Level
            };

            // Set enhancement fields based on type
            if (isPrimarySkill)
            {
                itemData.EnhancedBy = _owner.Name;
                itemData.EnhancementType = (int)_skill.eSkill;
            }
            else if (isSecondarySkill)
            {
                itemData.SecondaryEnhancedBy = _owner.Name;
                itemData.SecondaryEnhancementType = (int)_skill.eSkill;
                // Copy primary enhancement data from original item if it exists
                if (itemDataToCopy != null)
                {
                    itemData.EnhancedBy = itemDataToCopy.EnhancedBy;
                    itemData.EnhancementType = itemDataToCopy.EnhancementType;
                    itemData.QualityAssessmentXP = itemDataToCopy.QualityAssessmentXP;
                    itemData.QualityAssessmentCompleted = itemDataToCopy.QualityAssessmentCompleted;
                }
            }
            else
            {
                // Fallback for other skills
                itemData.EnhancedBy = _owner.Name;
                itemData.EnhancementType = (int)_skill.eSkill;
            }

            GameServer.Database.AddObject(itemData);
        }
    }
} 