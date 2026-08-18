using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Finance;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;
using System.Text;

namespace DOL.GS.Keeps
{
    public static class GuardSupplyService
    {
        // Temporarily disabled after the supplied-guard max-health calculation caused a production stack overflow.
        public static bool IsEnabled => false;

        public const int KeepSupplyDurationMilliseconds = 60 * 60 * 1000;
        public const int KeepGuardHealthBonusPercent = 5;
        public const int KeepCraftRequirement = 300;

        private static readonly Dictionary<ushort, KeepSupplyState> KeepSupplyStates = new();
        private static readonly Dictionary<GameKeepGuard, GuardVisualState> GuardStates = new();

        public static int GetHealthBonus(GameKeepGuard guard)
        {
            if (!IsEnabled)
                return 0;

            if (guard?.Component?.Keep == null)
                return 0;

            if (GuardStates.ContainsKey(guard))
                return (guard.GetModified(eProperty.MaxHealth) + (guard.Level * 2)) * KeepGuardHealthBonusPercent / 100;

            if (!KeepSupplyStates.TryGetValue(guard.Component.Keep.KeepID, out KeepSupplyState state))
                return 0;

            if (state.ExpiresAt <= DateTime.UtcNow)
            {
                ExpireKeepSupply(guard.Component.Keep.KeepID);
                return 0;
            }

            return (guard.GetModified(eProperty.MaxHealth) + (guard.Level * 2)) * KeepGuardHealthBonusPercent / 100;
        }

        public static void ApplySuppliedGuardState(GameKeepGuard guard)
        {
            if (!IsEnabled)
                return;

            ApplyGuardState(guard);
        }

        public static bool TrySupplyKeep(GamePlayer player, AbstractGameKeep keep, out string message)
        {
            if (!IsEnabled)
            {
                message = "Guard supplies are currently disabled.";
                return false;
            }

            if (player == null || keep == null)
            {
                message = "No keep could be found nearby.";
                return false;
            }

            if (keep.Realm != player.Realm)
            {
                message = "This keep does not belong to your realm.";
                return false;
            }

            List<GameKeepGuard> guards = new();
            foreach (GameKeepGuard guard in keep.Guards.Values)
            {
                if (guard != null && guard.ObjectState == GameObject.eObjectState.Active)
                {
                    guards.Add(guard);
                    if (guards.Count == 12)
                    {
                        break;
                    }
                }
            }

            if (guards.Count == 0)
            {
                message = "There are no active keep guards to supply here.";
                return false;
            }

            ExpireKeepSupply(keep.KeepID);

            KeepSupplyState state = new()
            {
                KeepId = keep.KeepID,
                SuppliedBy = player.Name,
                ExpiresAt = DateTime.UtcNow.AddMilliseconds(KeepSupplyDurationMilliseconds)
            };

            KeepSupplyStates[keep.KeepID] = state;

            foreach (GameKeepGuard guard in guards)
                ApplyGuardState(guard);

            _ = new ECSGameTimer(player, _ =>
            {
                if (KeepSupplyStates.TryGetValue(keep.KeepID, out KeepSupplyState activeState)
                    && activeState.ExpiresAt <= DateTime.UtcNow)
                {
                    ExpireKeepSupply(keep.KeepID);
                }
                return 0;
            }, KeepSupplyDurationMilliseconds + 1000);

            message = $"{keep.Name}'s guards are supplied for 60 minutes.";
            return true;
        }

        public static bool IsPlayerCraftedItem(DbInventoryItem item)
        {
            return item != null && (item.IsCrafted || !string.IsNullOrWhiteSpace(item.Creator));
        }

        public static bool CanEnhanceGuardSupplyItem(DbInventoryItem item)
        {
            if (item == null)
                return false;

            switch (item.Object_Type)
            {
                case (int)eObjectType.Cloth:
                case (int)eObjectType.Leather:
                case (int)eObjectType.Studded:
                case (int)eObjectType.Reinforced:
                case (int)eObjectType.Chain:
                case (int)eObjectType.Scale:
                case (int)eObjectType.Plate:
                case (int)eObjectType.Axe:
                case (int)eObjectType.Blades:
                case (int)eObjectType.Blunt:
                case (int)eObjectType.CelticSpear:
                case (int)eObjectType.CrushingWeapon:
                case (int)eObjectType.Flexible:
                case (int)eObjectType.Hammer:
                case (int)eObjectType.HandToHand:
                case (int)eObjectType.LargeWeapons:
                case (int)eObjectType.LeftAxe:
                case (int)eObjectType.Piercing:
                case (int)eObjectType.PolearmWeapon:
                case (int)eObjectType.Scythe:
                case (int)eObjectType.Shield:
                case (int)eObjectType.SlashingWeapon:
                case (int)eObjectType.Spear:
                case (int)eObjectType.Sword:
                case (int)eObjectType.ThrustWeapon:
                case (int)eObjectType.TwoHandedWeapon:
                    return true;
                default:
                    return false;
            }
        }

        public static DbCraftedItem GetCraftedRecipe(DbInventoryItem item)
        {
            if (item == null)
                return null;

            DbCraftedItem recipe = CraftingMgr.GetCraftedItemRecipeByIdNb(item.ITemplate_Id);
            if (recipe != null)
                return recipe;

            if (item.Id_nb.Contains("#"))
            {
                string normalIDnb = item.Id_nb.Split('#')[0];
                recipe = CraftingMgr.GetCraftedItemRecipeByIdNb(normalIDnb);
                if (recipe != null)
                    return recipe;
            }

            if (!string.Equals(item.ITemplate_Id, item.Id_nb, StringComparison.OrdinalIgnoreCase))
                return CraftingMgr.GetCraftedItemRecipeByIdNb(item.Id_nb);

            return null;
        }

        public static long GetTownReward(DbCraftedItem recipe)
        {
            int silver = Math.Max(10, Math.Min(75, 10 + recipe.CraftingLevel / 4));
            return Money.GetMoney(0, 0, 0, silver, 0);
        }

        public static long GetCraftedItemReward(DbInventoryItem item, DbCraftedItem recipe)
        {
            if (item?.Price > 0)
                return item.Price;

            if (item?.Template?.Price > 0)
                return item.Template.Price;

            return GetTownReward(recipe);
        }

        public static int GetCraftPointReward(DbCraftedItem recipe)
        {
            if (recipe == null)
                return 1;

            if (recipe.CraftingLevel < 100)
                return 5;

            if (recipe.CraftingLevel < 200)
                return 4;

            if (recipe.CraftingLevel < 300)
                return 3;

            if (recipe.CraftingLevel < 400)
                return 2;

            return 1;
        }

        public static List<eCraftingSkill> GetRewardCraftSkills(DbInventoryItem item, DbCraftedItem recipe)
        {
            List<eCraftingSkill> skills = new();
            if (recipe != null)
                skills.Add((eCraftingSkill)recipe.CraftingSkillType);

            eCraftingSkill secondarySkill = CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(item);
            if (secondarySkill != eCraftingSkill.NoCrafting && !skills.Contains(secondarySkill))
                skills.Add(secondarySkill);

            for (int i = skills.Count - 1; i >= 0; i--)
            {
                eCraftingSkill skill = skills[i];
                if (skill == eCraftingSkill.NoCrafting || skill == eCraftingSkill.BasicCrafting)
                {
                    skills.RemoveAt(i);
                }
            }

            for (int i = 0; i < skills.Count; i++)
            {
                for (int j = skills.Count - 1; j > i; j--)
                {
                    if (skills[j] == skills[i])
                    {
                        skills.RemoveAt(j);
                    }
                }
            }

            return skills;
        }

        public static long GetKeepReward(DbCraftedItem recipe)
        {
            int gold = Math.Max(1, Math.Min(5, recipe.CraftingLevel / 200));
            return Money.GetMoney(0, 0, gold, 0, 0);
        }

        public static bool TryGetCraftNeedForPlayer(GamePlayer player, int maxCraftLevel, out GuardCraftNeed need)
        {
            return TryGetCraftNeedForPlayer(player, maxCraftLevel, null, out need);
        }

        public static bool TryGetCraftNeedForPlayer(GamePlayer player, int maxCraftLevel, IReadOnlyCollection<eInventorySlot> suppliedSlots, out GuardCraftNeed need)
        {
            return TryGetCraftNeedForPlayer(player, maxCraftLevel, suppliedSlots, null, out need);
        }

        public static bool TryGetCraftNeedForPlayer(GamePlayer player, int maxCraftLevel, IReadOnlyCollection<eInventorySlot> suppliedSlots, IReadOnlyList<GuardSupplyEquipmentNeed> equipmentNeeds, out GuardCraftNeed need)
        {
            return TryGetCraftNeedForPlayer(player, maxCraftLevel, 0, suppliedSlots, equipmentNeeds, out need);
        }

        public static bool TryGetCraftNeedForPlayer(GamePlayer player, int maxCraftLevel, int minCraftLevel, IReadOnlyCollection<eInventorySlot> suppliedSlots, IReadOnlyList<GuardSupplyEquipmentNeed> equipmentNeeds, out GuardCraftNeed need)
        {
            need = null;
            if (!PlayerHasCraftSkillForNeed(player, maxCraftLevel, minCraftLevel))
                return false;

            List<GuardCraftSkillCandidate> candidates = GetCraftSkillCandidates(player);
            for (int i = candidates.Count - 1; i >= 0; i--)
            {
                if (candidates[i].SkillValue <= 0)
                {
                    candidates.RemoveAt(i);
                }
            }

            if (candidates.Count == 0)
                return false;

            GuardCraftSkillCandidate selectedCandidate = SelectCraftSkillCandidate(player, candidates);
            if (TryBuildCraftNeed(selectedCandidate, maxCraftLevel, minCraftLevel, suppliedSlots, equipmentNeeds, out need))
                return true;

            foreach (GuardCraftSkillCandidate candidate in candidates)
            {
                if (candidate.Skill == selectedCandidate.Skill)
                {
                    continue;
                }

                if (TryBuildCraftNeed(candidate, maxCraftLevel, minCraftLevel, suppliedSlots, equipmentNeeds, out need))
                    return true;
            }

            return false;
        }

        public static bool PlayerHasCraftSkillForNeed(GamePlayer player, int maxCraftLevel, int minCraftLevel = 0)
        {
            if (player == null)
                return false;

            int minimumSkill = Math.Max(1, minCraftLevel);
            foreach (eCraftingSkill skill in MainCraftSkills)
            {
                if (Math.Min(player.GetCraftingSkillValue(skill), maxCraftLevel) >= minimumSkill)
                    return true;
            }

            return false;
        }

        public static List<GuardCraftNeed> GetCraftNeedsForPlayer(GamePlayer player, int maxCraftLevel, IReadOnlyCollection<eInventorySlot> suppliedSlots, IReadOnlyList<GuardSupplyEquipmentNeed> equipmentNeeds, int count)
        {
            return GetCraftNeedsForPlayer(player, maxCraftLevel, 0, suppliedSlots, equipmentNeeds, count);
        }

        public static List<GuardCraftNeed> GetCraftNeedsForPlayer(GamePlayer player, int maxCraftLevel, int minCraftLevel, IReadOnlyCollection<eInventorySlot> suppliedSlots, IReadOnlyList<GuardSupplyEquipmentNeed> equipmentNeeds, int count)
        {
            List<GuardCraftNeed> needs = new();
            if (count <= 0)
                return needs;

            HashSet<eInventorySlot> excludedSlots = suppliedSlots != null
                ? new HashSet<eInventorySlot>(suppliedSlots)
                : new HashSet<eInventorySlot>();

            for (int i = 0; i < count; i++)
            {
                if (!TryGetCraftNeedForPlayer(player, maxCraftLevel, minCraftLevel, excludedSlots, equipmentNeeds, out GuardCraftNeed need))
                    break;

                string displayName = GetCraftNeedDisplayName(need);
                bool hasExistingNeed = false;
                foreach (GuardCraftNeed existingNeed in needs)
                {
                    if (string.Equals(GetCraftNeedDisplayName(existingNeed), displayName, StringComparison.OrdinalIgnoreCase))
                    {
                        hasExistingNeed = true;
                        break;
                    }
                }

                if (hasExistingNeed)
                {
                    excludedSlots.Add(need.Slot);
                    i--;
                    continue;
                }

                needs.Add(need);
                excludedSlots.Add(need.Slot);
            }

            return needs;
        }

        public static List<GuardCraftNeed> GetCraftNeedsForPlayerCraftSkill(GamePlayer player, eCraftingSkill craftSkill, int maxCraftLevel, IReadOnlyCollection<eInventorySlot> suppliedSlots, IReadOnlyList<GuardSupplyEquipmentNeed> equipmentNeeds, int count)
        {
            return GetCraftNeedsForPlayerCraftSkill(player, craftSkill, maxCraftLevel, 0, suppliedSlots, equipmentNeeds, count);
        }

        public static List<GuardCraftNeed> GetCraftNeedsForPlayerCraftSkill(GamePlayer player, eCraftingSkill craftSkill, int maxCraftLevel, int minCraftLevel, IReadOnlyCollection<eInventorySlot> suppliedSlots, IReadOnlyList<GuardSupplyEquipmentNeed> equipmentNeeds, int count)
        {
            List<GuardCraftNeed> needs = new();
            if (player == null || count <= 0)
                return needs;

            GuardCraftSkillCandidate candidate = new()
            {
                Skill = craftSkill,
                SkillValue = player.GetCraftingSkillValue(craftSkill),
                IsPrimaryCraft = craftSkill == player.CraftingPrimarySkill,
                PlayerRealm = (int)player.Realm
            };

            HashSet<eInventorySlot> excludedSlots = suppliedSlots != null
                ? new HashSet<eInventorySlot>(suppliedSlots)
                : new HashSet<eInventorySlot>();

            for (int i = 0; i < count; i++)
            {
                if (!TryBuildCraftNeed(candidate, maxCraftLevel, minCraftLevel, excludedSlots, equipmentNeeds, out GuardCraftNeed need))
                    break;

                string displayName = GetCraftNeedDisplayName(need);
                bool hasExistingNeed = false;
                foreach (GuardCraftNeed existingNeed in needs)
                {
                    if (string.Equals(GetCraftNeedDisplayName(existingNeed), displayName, StringComparison.OrdinalIgnoreCase))
                    {
                        hasExistingNeed = true;
                        break;
                    }
                }

                if (hasExistingNeed)
                {
                    excludedSlots.Add(need.Slot);
                    i--;
                    continue;
                }

                needs.Add(need);
                excludedSlots.Add(need.Slot);
            }

            return needs;
        }

        public static string GetLowKeepCraftSkillMessage(GamePlayer player, IReadOnlyList<GuardSupplyEquipmentNeed> equipmentNeeds)
        {
            return GetLowKeepCraftSkillMessage(player, equipmentNeeds, out string message) ? message : null;
        }

        public static bool GetLowKeepCraftSkillMessage(GamePlayer player, IReadOnlyList<GuardSupplyEquipmentNeed> equipmentNeeds, out string message)
        {
            message = null;
            if (player == null || equipmentNeeds == null || equipmentNeeds.Count == 0)
                return false;

            foreach (eCraftingSkill skill in MainCraftSkills)
            {
                if (player.GetCraftingSkillValue(skill) >= KeepCraftRequirement)
                {
                    return false;
                }
            }

            List<string> lowCraftNames = new();
            HashSet<string> seenCraftNames = new(StringComparer.OrdinalIgnoreCase);
            foreach (eCraftingSkill skill in KeepCraftSkillsForLowSkillMessage)
            {
                if (player.GetCraftingSkillValue(skill) >= KeepCraftRequirement)
                {
                    continue;
                }

                string craftName = GetCraftSkillDisplayName(skill);
                if (seenCraftNames.Add(craftName))
                {
                    lowCraftNames.Add(craftName);
                }
            }

            if (lowCraftNames.Count == 0)
                return false;

            message = $"I need help with new items, but your {FormatList(lowCraftNames)} {(lowCraftNames.Count == 1 ? "is" : "are")} too low. Keep guards need at least {KeepCraftRequirement} craft.";
            return true;
        }

        public static bool TryGetTownNpcKeepGuardReferral(GamePlayer player, IReadOnlyList<GuardSupplyEquipmentNeed> equipmentNeeds, out string message)
        {
            message = null;
            if (player == null || equipmentNeeds == null || equipmentNeeds.Count == 0)
                return false;

            List<eCraftingSkill> matchingHighCrafts = new();
            foreach (eCraftingSkill candidateSkill in TownNpcKeepReferralCrafts)
            {
                if (player.GetCraftingSkillValue(candidateSkill) < KeepCraftRequirement ||
                    matchingHighCrafts.Contains(candidateSkill))
                {
                    continue;
                }

                foreach (GuardSupplyEquipmentNeed need in equipmentNeeds)
                {
                    if (EquipmentNeedMatchesCraftSkill(need, candidateSkill))
                    {
                        matchingHighCrafts.Add(candidateSkill);
                        break;
                    }
                }
            }

            if (matchingHighCrafts.Count == 0)
                return false;

            eCraftingSkill selectedSkill = matchingHighCrafts[Util.Random(matchingHighCrafts.Count - 1)];
            message = GetTownNpcKeepGuardReferralMessage(selectedSkill);
            return true;
        }

        private static bool EquipmentNeedMatchesCraftSkill(GuardSupplyEquipmentNeed need, eCraftingSkill skill)
        {
            if (need?.AllowedObjectTypes == null || need.AllowedObjectTypes.Count == 0)
                return false;

            return skill switch
            {
                eCraftingSkill.Tailoring => NeedAllowsAnyObjectType(need,
                    (int)eObjectType.Cloth,
                    (int)eObjectType.Leather,
                    (int)eObjectType.Studded,
                    (int)eObjectType.Reinforced),

                eCraftingSkill.ArmorCrafting => NeedAllowsAnyObjectType(need,
                    (int)eObjectType.Chain,
                    (int)eObjectType.Plate,
                    (int)eObjectType.Scale,
                    (int)eObjectType.Shield),

                eCraftingSkill.WeaponCrafting => HasAllowedObjectType(need, type =>
                    GlobalConstants.IsWeapon(type)
                    && !IsBowObjectType(type)
                    && type != (int)eObjectType.Instrument),

                eCraftingSkill.Fletching => HasAllowedObjectType(need, type =>
                    IsBowObjectType(type)
                    || type == (int)eObjectType.Instrument),

                eCraftingSkill.Alchemy => HasAllowedObjectType(need, GlobalConstants.IsWeapon),
                eCraftingSkill.SpellCrafting => HasAllowedObjectType(need, type => GlobalConstants.IsArmor(type) || GlobalConstants.IsWeapon(type) || type == (int)eObjectType.Shield),
                _ => false
            };
        }

        private static bool NeedAllowsAnyObjectType(GuardSupplyEquipmentNeed need, params int[] objectTypes)
        {
            foreach (int objectType in objectTypes)
            {
                if (NeedAllowsObjectType(need, objectType))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsBowObjectType(int objectType)
        {
            return objectType == (int)eObjectType.Longbow
                || objectType == (int)eObjectType.CompositeBow
                || objectType == (int)eObjectType.RecurveBow
                || objectType == (int)eObjectType.Crossbow;
        }

        private static string GetTownNpcKeepGuardReferralMessage(eCraftingSkill skill)
        {
            return skill switch
            {
                eCraftingSkill.Tailoring => "Your needle has grown too sure for my humble seams. The keep guards need cloth and leather fit for cold walls and hard watches; take your tailoring to them, and let your work stand where the realm is tested.",
                eCraftingSkill.ArmorCrafting => "Those hands are meant for heavier burdens than village mail. The keep guards need armor that can turn a warblade; carry your armorcraft to the frontier and let the walls remember your work.",
                eCraftingSkill.WeaponCrafting => "I can see a weaponcrafter's measure in your hands. The keep guards need steel with a true bite and hafts that will not fail in the press; go arm them, and your craft may hold the line.",
                eCraftingSkill.Fletching => "Your craft belongs where every arrow matters. The keep guards need bows, staves, and shafts made for long watches and longer shots; take your fletching to them before the next horn sounds.",
                eCraftingSkill.Alchemy => "There is stronger work waiting than anything I dare ask. The keep guards need oils, poisons, and battlefield craft that can change a fight; take your alchemy to the walls and lend them your fire.",
                eCraftingSkill.SpellCrafting => "The weave around your tools is too strong for town errands. The keep guards need spellwork bound into gear that will face enemy steel; go to them, and let your craft ward the realm.",
                _ => "Your craft has grown beyond my small need. The keep guards need hands like yours at the walls; go help them, and let the realm see your work."
            };
        }

        private static bool NeedAllowsObjectType(GuardSupplyEquipmentNeed need, int objectType)
        {
            if (need?.AllowedObjectTypes == null)
            {
                return false;
            }

            foreach (int allowedType in need.AllowedObjectTypes)
            {
                if (IsCompatibleObjectType(objectType, allowedType))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasAllowedObjectType(GuardSupplyEquipmentNeed need, Func<int, bool> predicate)
        {
            if (need?.AllowedObjectTypes == null || predicate == null)
            {
                return false;
            }

            foreach (int allowedType in need.AllowedObjectTypes)
            {
                if (predicate(allowedType))
                {
                    return true;
                }
            }

            return false;
        }

        private static string FormatList(IReadOnlyList<string> values)
        {
            if (values == null || values.Count == 0)
                return string.Empty;

            if (values.Count == 1)
                return values[0];

            if (values.Count == 2)
                return $"{values[0]} and {values[1]}";

            StringBuilder builder = new();
            for (int i = 0; i < values.Count - 1; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }

                builder.Append(values[i]);
            }

            builder.Append(", and ");
            builder.Append(values[^1]);
            return builder.ToString();
        }

        public static string GetCraftSkillDisplayName(eCraftingSkill skill)
        {
            return skill switch
            {
                eCraftingSkill.WeaponCrafting => "Weaponcrafting",
                eCraftingSkill.ArmorCrafting => "Armorcrafting",
                eCraftingSkill.SpellCrafting => "Spellcrafting",
                eCraftingSkill.Fletching => "Fletching",
                eCraftingSkill.Alchemy => "Alchemy",
                eCraftingSkill.Tailoring => "Tailoring",
                _ => skill.ToString()
            };
        }

        private static GuardCraftSkillCandidate SelectCraftSkillCandidate(GamePlayer player, List<GuardCraftSkillCandidate> candidates)
        {
            GuardCraftSkillCandidate primaryCandidate = null;
            foreach (GuardCraftSkillCandidate candidate in candidates)
            {
                if (candidate.IsPrimaryCraft)
                {
                    primaryCandidate = candidate;
                    break;
                }
            }

            if (primaryCandidate != null && Util.Chance(75))
                return primaryCandidate;

            return candidates[Util.Random(candidates.Count - 1)];
        }

        private static List<GuardCraftSkillCandidate> GetCraftSkillCandidates(GamePlayer player)
        {
            eCraftingSkill primarySkill = player.CraftingPrimarySkill;

            List<GuardCraftSkillCandidate> candidates = new(MainCraftSkills.Length);
            foreach (eCraftingSkill skill in MainCraftSkills)
            {
                candidates.Add(new GuardCraftSkillCandidate
                {
                    Skill = skill,
                    SkillValue = player.GetCraftingSkillValue(skill),
                    IsPrimaryCraft = skill == primarySkill,
                    PlayerRealm = (int)player.Realm
                });
            }

            candidates.Sort((left, right) =>
            {
                int primaryComparison = right.IsPrimaryCraft.CompareTo(left.IsPrimaryCraft);
                if (primaryComparison != 0)
                {
                    return primaryComparison;
                }

                return right.SkillValue.CompareTo(left.SkillValue);
            });

            return candidates;
        }

        private static bool TryBuildCraftNeed(GuardCraftSkillCandidate candidate, int maxCraftLevel, int minCraftLevel, IReadOnlyCollection<eInventorySlot> suppliedSlots, IReadOnlyList<GuardSupplyEquipmentNeed> equipmentNeeds, out GuardCraftNeed need)
        {
            need = null;
            int cappedSkill = Math.Min(candidate.SkillValue, maxCraftLevel);
            if (cappedSkill < minCraftLevel)
                return false;

            int minLevel = Math.Max(Math.Max(1, minCraftLevel), cappedSkill - 50);
            DbCraftedItem recipe = null;
            DbItemTemplate item = null;
            GuardSupplyCategory category = GuardSupplyCategory.Other;
            GuardSupplyEquipmentNeed equipmentNeed = GetNextDesiredEquipmentNeed(suppliedSlots, equipmentNeeds);
            eInventorySlot slot = equipmentNeed?.Slot ?? GetNextDesiredSlot(suppliedSlots);

            foreach (DbCraftedItem candidateRecipe in CraftingMgr.FindCraftedItemsForSkillLevel(candidate.Skill, cappedSkill, minLevel))
            {
                DbItemTemplate candidateItem = StartDbCache.GetItemTemplate(candidateRecipe.Id_nb);
                if (candidateItem == null)
                    continue;

                if (candidateItem.Realm != 0 && candidateItem.Realm != candidate.PlayerRealm)
                    continue;

                if (slot != eInventorySlot.Invalid && candidateItem.Item_Type != (int)slot)
                    continue;

                if (equipmentNeed != null && equipmentNeed.AllowedObjectTypes.Count > 0 && !NeedAllowsObjectType(equipmentNeed, candidateItem.Object_Type))
                    continue;

                GuardSupplyCategory candidateCategory = GetGuardSupplyCategory(candidateItem);
                if (ContainsSlot(suppliedSlots, (eInventorySlot)candidateItem.Item_Type))
                    continue;

                recipe = candidateRecipe;
                item = candidateItem;
                category = candidateCategory;
                slot = (eInventorySlot)candidateItem.Item_Type;
                break;
            }

            if (recipe == null || item == null)
                return false;

            need = new GuardCraftNeed
            {
                Skill = candidate.Skill,
                SkillValue = candidate.SkillValue,
                Recipe = recipe,
                Item = item,
                Category = category,
                Slot = slot,
                MinimumItemLevel = Math.Max(1, Math.Min(50, cappedSkill / 20))
            };
            return true;
        }

        private static GuardSupplyEquipmentNeed GetNextDesiredEquipmentNeed(IReadOnlyCollection<eInventorySlot> suppliedSlots, IReadOnlyList<GuardSupplyEquipmentNeed> equipmentNeeds)
        {
            if (equipmentNeeds == null || equipmentNeeds.Count == 0)
                return null;

            GuardSupplyEquipmentNeed selectedNeed = null;
            int availableCount = 0;
            foreach (GuardSupplyEquipmentNeed need in equipmentNeeds)
            {
                if (need == null || ContainsSlot(suppliedSlots, need.Slot))
                {
                    continue;
                }

                availableCount++;
                if (Util.Random(availableCount - 1) == 0)
                {
                    selectedNeed = need;
                }
            }

            return selectedNeed;
        }

        public static List<GuardSupplyEquipmentNeed> GetEquipmentNeedsForNpc(GameNPC npc)
        {
            List<GuardSupplyEquipmentNeed> needs = new();
            if (npc == null)
                return needs;

            if (npc.Inventory != null)
            {
                foreach (DbInventoryItem equippedItem in npc.Inventory.AllItems)
                {
                    if (equippedItem == null)
                        continue;

                    eInventorySlot slot = (eInventorySlot)equippedItem.SlotPosition;
                    if (!IsTownNpcSupplySlot(slot))
                        continue;

                    List<int> objectTypes = GetAllowedObjectTypesForEquippedItem(equippedItem);
                    if (objectTypes.Count == 0)
                        continue;

                    needs.Add(new GuardSupplyEquipmentNeed
                    {
                        Slot = slot,
                        AllowedObjectTypes = objectTypes
                    });
                }
            }

            if (needs.Count == 0 && CanUseDefaultTownNpcEquipmentNeeds(npc))
                needs.AddRange(GetDefaultTownNpcEquipmentNeeds());

            needs.Sort((left, right) => Array.IndexOf(TownNpcSupplySlots, left.Slot).CompareTo(Array.IndexOf(TownNpcSupplySlots, right.Slot)));
            return needs;
        }

        private static bool CanUseDefaultTownNpcEquipmentNeeds(GameNPC npc)
        {
            if (npc is GameKeepGuard)
                return false;

            return (NpcTemplateMgr.eBodyType)npc.BodyType is NpcTemplateMgr.eBodyType.Humanoid or NpcTemplateMgr.eBodyType.Undead;
        }

        private static List<GuardSupplyEquipmentNeed> GetDefaultTownNpcEquipmentNeeds()
        {
            return new List<GuardSupplyEquipmentNeed>
            {
                new()
                {
                    Slot = eInventorySlot.RightHandWeapon,
                    AllowedObjectTypes = new List<int>
                    {
                        (int)eObjectType.CrushingWeapon,
                        (int)eObjectType.SlashingWeapon,
                        (int)eObjectType.ThrustWeapon,
                        (int)eObjectType.Staff,
                        (int)eObjectType.Sword,
                        (int)eObjectType.Hammer,
                        (int)eObjectType.Axe,
                        (int)eObjectType.Blades,
                        (int)eObjectType.Blunt,
                        (int)eObjectType.Piercing
                    }
                },
                new()
                {
                    Slot = eInventorySlot.TorsoArmor,
                    AllowedObjectTypes = new List<int> { (int)eObjectType.Cloth }
                },
                new()
                {
                    Slot = eInventorySlot.Cloak,
                    AllowedObjectTypes = new List<int> { (int)eObjectType.Magical }
                }
            };
        }

        public static bool MatchesEquipmentNeed(DbInventoryItem item, IReadOnlyList<GuardSupplyEquipmentNeed> needs)
        {
            if (item == null || needs == null)
                return false;

            eInventorySlot slot = (eInventorySlot)item.Item_Type;
            GuardSupplyEquipmentNeed need = null;
            foreach (GuardSupplyEquipmentNeed candidate in needs)
            {
                if (candidate?.Slot == slot)
                {
                    need = candidate;
                    break;
                }
            }

            return need != null && (need.AllowedObjectTypes.Count == 0 || NeedAllowsObjectType(need, item.Object_Type));
        }

        private static bool IsCompatibleObjectType(int itemObjectType, int allowedObjectType)
        {
            if (itemObjectType == allowedObjectType)
                return true;

            eObjectType itemType = (eObjectType)itemObjectType;
            eObjectType allowedType = (eObjectType)allowedObjectType;

            return GetObjectTypeDisplayName(itemType) == GetObjectTypeDisplayName(allowedType);
        }

        private static List<int> GetAllowedObjectTypesForEquippedItem(DbInventoryItem equippedItem)
        {
            if (equippedItem.Object_Type > 0)
                return [equippedItem.Object_Type];

            List<int> objectTypes = StartDbCache.GetObjectTypesByModelAndItemType(equippedItem.Model, equippedItem.SlotPosition);

            if (objectTypes.Count > 0)
                return FilterAmbiguousArmorObjectTypes(equippedItem, objectTypes);

            eInventorySlot slot = (eInventorySlot)equippedItem.SlotPosition;
            if (slot is eInventorySlot.Neck or eInventorySlot.Jewelry or eInventorySlot.Waist or eInventorySlot.LeftBracer or eInventorySlot.RightBracer or eInventorySlot.LeftRing or eInventorySlot.RightRing or eInventorySlot.Mythical or eInventorySlot.Cloak)
                return [(int)eObjectType.Magical];

            return [];
        }

        public static string GetCraftNeedDisplayName(GuardCraftNeed need)
        {
            if (need == null)
                return "crafted item";

            eObjectType objectType = (eObjectType)need.Item.Object_Type;
            if (GlobalConstants.IsArmor(need.Item.Object_Type))
                return $"{GetObjectTypeDisplayName(objectType)} {GetArmorSlotDisplayName(need.Slot)}";

            if (need.Item.Object_Type == (int)eObjectType.Shield)
                return "shield";

            if (GlobalConstants.IsWeapon(need.Item.Object_Type) || need.Item.Object_Type == (int)eObjectType.Instrument)
                return GetObjectTypeDisplayName(objectType);

            return GetSlotDisplayName(need.Slot);
        }

        public static string GetEquipmentNeedDisplayName(GuardSupplyEquipmentNeed need)
        {
            if (need == null)
                return "crafted item";

            int objectType = need.AllowedObjectTypes.Count > 0 ? need.AllowedObjectTypes[0] : 0;
            if (objectType > 0 && GlobalConstants.IsArmor(objectType))
                return $"{GetObjectTypeDisplayName((eObjectType)objectType)} {GetArmorSlotDisplayName(need.Slot)}";

            if (objectType == (int)eObjectType.Shield)
                return "shield";

            if (objectType > 0 && (GlobalConstants.IsWeapon(objectType) || objectType == (int)eObjectType.Instrument))
                return GetObjectTypeDisplayName((eObjectType)objectType);

            return GetSlotDisplayName(need.Slot);
        }

        public static string GetEquipmentNeedsDisplayText(IReadOnlyList<GuardSupplyEquipmentNeed> needs, int count = 2)
        {
            if (needs == null || needs.Count == 0 || count <= 0)
                return null;

            List<string> names = new();
            HashSet<string> seenNames = new(StringComparer.OrdinalIgnoreCase);
            foreach (GuardSupplyEquipmentNeed need in needs)
            {
                if (need == null)
                {
                    continue;
                }

                string name = GetEquipmentNeedDisplayName(need);
                if (!string.IsNullOrWhiteSpace(name) && seenNames.Add(name))
                {
                    names.Add(name);
                }
            }

            Shuffle(names);
            if (names.Count > count)
            {
                names.RemoveRange(count, names.Count - count);
            }

            return names.Count == 0 ? null : string.Join(" or ", names);
        }

        private static List<int> FilterAmbiguousArmorObjectTypes(DbInventoryItem equippedItem, List<int> objectTypes)
        {
            List<int> armorTypes = new();
            List<int> distinctObjectTypes = new();
            foreach (int objectType in objectTypes)
            {
                if (!distinctObjectTypes.Contains(objectType))
                {
                    distinctObjectTypes.Add(objectType);
                }

                if (GlobalConstants.IsArmor(objectType) && !armorTypes.Contains(objectType))
                {
                    armorTypes.Add(objectType);
                }
            }

            if (armorTypes.Count <= 1 || armorTypes.Count != distinctObjectTypes.Count)
                return distinctObjectTypes;

            eObjectType? hintedType = GetArmorObjectTypeHint(equippedItem);
            if (hintedType.HasValue && armorTypes.Contains((int)hintedType.Value))
                return [(int)hintedType.Value];

            if (armorTypes.Contains((int)eObjectType.Leather))
                return [(int)eObjectType.Leather];

            return [armorTypes[Util.Random(armorTypes.Count - 1)]];
        }

        private static void Shuffle<T>(List<T> values)
        {
            for (int i = values.Count - 1; i > 0; i--)
            {
                int swapIndex = Util.Random(i);
                (values[i], values[swapIndex]) = (values[swapIndex], values[i]);
            }
        }

        private static eObjectType? GetArmorObjectTypeHint(DbInventoryItem equippedItem)
        {
            string text = $"{equippedItem.Name} {equippedItem.Id_nb} {equippedItem.Template?.Name} {equippedItem.Template?.Id_nb}".ToLowerInvariant();

            if (text.Contains("leather"))
                return eObjectType.Leather;
            if (text.Contains("studded"))
                return eObjectType.Studded;
            if (text.Contains("reinforced"))
                return eObjectType.Reinforced;
            if (text.Contains("chain"))
                return eObjectType.Chain;
            if (text.Contains("scale"))
                return eObjectType.Scale;
            if (text.Contains("plate"))
                return eObjectType.Plate;
            if (text.Contains("cloth"))
                return eObjectType.Cloth;

            return null;
        }

        private static string GetObjectTypeDisplayName(eObjectType objectType)
        {
            return objectType switch
            {
                eObjectType.Cloth => "cloth",
                eObjectType.Leather => "leather",
                eObjectType.Studded => "studded",
                eObjectType.Chain => "chain",
                eObjectType.Plate => "plate",
                eObjectType.Reinforced => "reinforced",
                eObjectType.Scale => "scale",
                eObjectType.CrushingWeapon or eObjectType.Blunt => "hammer",
                eObjectType.SlashingWeapon or eObjectType.Sword or eObjectType.Blades => "sword",
                eObjectType.ThrustWeapon or eObjectType.Piercing => "piercing weapon",
                eObjectType.TwoHandedWeapon or eObjectType.LargeWeapons => "two-handed weapon",
                eObjectType.PolearmWeapon => "polearm",
                eObjectType.Staff or eObjectType.MaulerStaff => "staff",
                eObjectType.Longbow or eObjectType.CompositeBow or eObjectType.RecurveBow => "bow",
                eObjectType.Crossbow => "crossbow",
                eObjectType.Axe or eObjectType.LeftAxe => "axe",
                eObjectType.Spear or eObjectType.CelticSpear => "spear",
                eObjectType.HandToHand or eObjectType.FistWraps => "fist wrap",
                eObjectType.Flexible => "flexible weapon",
                eObjectType.Scythe => "scythe",
                eObjectType.Instrument => "instrument",
                _ => "crafted item"
            };
        }

        private static string GetArmorSlotDisplayName(eInventorySlot slot)
        {
            return slot switch
            {
                eInventorySlot.HeadArmor => "helm",
                eInventorySlot.TorsoArmor => "vest",
                eInventorySlot.ArmsArmor => "sleeves",
                eInventorySlot.HandsArmor => "gloves",
                eInventorySlot.LegsArmor => "leggings",
                eInventorySlot.FeetArmor => "boots",
                _ => "armor"
            };
        }

        private static string GetSlotDisplayName(eInventorySlot slot)
        {
            return slot switch
            {
                eInventorySlot.Cloak => "cloak",
                eInventorySlot.Neck => "necklace",
                eInventorySlot.Waist => "belt",
                eInventorySlot.LeftBracer or eInventorySlot.RightBracer => "bracer",
                eInventorySlot.LeftRing or eInventorySlot.RightRing => "ring",
                eInventorySlot.Jewelry => "jewel",
                _ => "crafted item"
            };
        }

        private static bool IsTownNpcSupplySlot(eInventorySlot slot)
        {
            return ContainsSlot(TownNpcSupplySlots, slot);
        }

        private static eInventorySlot GetNextDesiredSlot(IReadOnlyCollection<eInventorySlot> suppliedSlots)
        {
            foreach (eInventorySlot slot in GuardSupplySlots)
            {
                if (!ContainsSlot(suppliedSlots, slot))
                    return slot;
            }

            return eInventorySlot.Invalid;
        }

        private static bool ContainsSlot(IReadOnlyCollection<eInventorySlot> slots, eInventorySlot slot)
        {
            if (slots == null)
            {
                return false;
            }

            foreach (eInventorySlot candidate in slots)
            {
                if (candidate == slot)
                {
                    return true;
                }
            }

            return false;
        }

        public static GuardSupplyCategory GetGuardSupplyCategory(DbInventoryItem item)
        {
            if (item == null)
                return GuardSupplyCategory.Other;

            return GetGuardSupplyCategory(item.Object_Type);
        }

        public static GuardSupplyCategory GetGuardSupplyCategory(DbItemTemplate item)
        {
            if (item == null)
                return GuardSupplyCategory.Other;

            return GetGuardSupplyCategory(item.Object_Type);
        }

        private static GuardSupplyCategory GetGuardSupplyCategory(int objectType)
        {
            switch (objectType)
            {
                case (int)eObjectType.Cloth:
                case (int)eObjectType.Leather:
                case (int)eObjectType.Studded:
                case (int)eObjectType.Reinforced:
                case (int)eObjectType.Chain:
                case (int)eObjectType.Scale:
                case (int)eObjectType.Plate:
                    return GuardSupplyCategory.Armor;
                case (int)eObjectType.Shield:
                    return GuardSupplyCategory.Shield;
                case (int)eObjectType.Axe:
                case (int)eObjectType.Blades:
                case (int)eObjectType.Blunt:
                case (int)eObjectType.CelticSpear:
                case (int)eObjectType.CrushingWeapon:
                case (int)eObjectType.Flexible:
                case (int)eObjectType.Hammer:
                case (int)eObjectType.HandToHand:
                case (int)eObjectType.LargeWeapons:
                case (int)eObjectType.LeftAxe:
                case (int)eObjectType.Piercing:
                case (int)eObjectType.PolearmWeapon:
                case (int)eObjectType.Scythe:
                case (int)eObjectType.SlashingWeapon:
                case (int)eObjectType.Spear:
                case (int)eObjectType.Sword:
                case (int)eObjectType.ThrustWeapon:
                case (int)eObjectType.TwoHandedWeapon:
                case (int)eObjectType.CompositeBow:
                case (int)eObjectType.Crossbow:
                case (int)eObjectType.Fired:
                case (int)eObjectType.Longbow:
                case (int)eObjectType.RecurveBow:
                case (int)eObjectType.Staff:
                    return GuardSupplyCategory.Weapon;
                default:
                    return GuardSupplyCategory.Other;
            }
        }

        public static eCraftingSkill GetBestMainCraftSkill(GamePlayer player, out int value)
        {
            eCraftingSkill bestSkill = eCraftingSkill.NoCrafting;
            value = 0;

            foreach (eCraftingSkill skill in MainCraftSkills)
            {
                int skillValue = player.GetCraftingSkillValue(skill);
                if (skillValue > value)
                {
                    value = skillValue;
                    bestSkill = skill;
                }
            }

            return bestSkill;
        }

        public static void ExpireKeepSupply(ushort keepId)
        {
            KeepSupplyStates.Remove(keepId);

            List<GameKeepGuard> guardsToRestore = new();
            List<GameKeepGuard> orphanedGuards = new();
            foreach (GameKeepGuard guard in GuardStates.Keys)
            {
                if (guard?.Component?.Keep == null)
                    orphanedGuards.Add(guard);
                else if (guard.Component.Keep.KeepID == keepId)
                    guardsToRestore.Add(guard);
            }

            foreach (GameKeepGuard guard in guardsToRestore)
                RestoreGuardState(guard);

            foreach (GameKeepGuard guard in orphanedGuards)
                GuardStates.Remove(guard);
        }

        private static void ApplyGuardState(GameKeepGuard guard)
        {
            if (guard == null)
                return;

            if (!GuardStates.ContainsKey(guard))
            {
                GuardStates[guard] = new GuardVisualState
                {
                    Name = guard.Name,
                    Model = guard.Model
                };
            }

            if (!guard.Name.Contains("[Supplied]"))
                guard.Name = $"{guard.Name} [Supplied]";

            guard.Health = guard.MaxHealth;
            SendGuardUpdate(guard);
        }

        private static void RestoreGuardState(GameKeepGuard guard)
        {
            if (guard == null || !GuardStates.TryGetValue(guard, out GuardVisualState state))
                return;

            guard.Name = state.Name;
            guard.Model = state.Model;
            if (guard.Health > guard.MaxHealth)
                guard.Health = guard.MaxHealth;

            GuardStates.Remove(guard);
            SendGuardUpdate(guard);
        }

        private static void SendGuardUpdate(GameKeepGuard guard)
        {
            foreach (GamePlayer nearbyPlayer in guard.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                nearbyPlayer.Out.SendObjectUpdate(guard);
                nearbyPlayer.Out.SendLivingEquipmentUpdate(guard);
            }
        }

        private static readonly eCraftingSkill[] MainCraftSkills =
        {
            eCraftingSkill.WeaponCrafting,
            eCraftingSkill.ArmorCrafting,
            eCraftingSkill.Fletching,
            eCraftingSkill.Alchemy,
            eCraftingSkill.Tailoring
        };

        private static readonly eCraftingSkill[] KeepCraftSkillsForLowSkillMessage =
        {
            eCraftingSkill.WeaponCrafting,
            eCraftingSkill.ArmorCrafting,
            eCraftingSkill.SpellCrafting,
            eCraftingSkill.Fletching,
            eCraftingSkill.Alchemy,
            eCraftingSkill.Tailoring
        };

        private static readonly eCraftingSkill[] TownNpcKeepReferralCrafts =
        {
            eCraftingSkill.WeaponCrafting,
            eCraftingSkill.ArmorCrafting,
            eCraftingSkill.Fletching,
            eCraftingSkill.Alchemy,
            eCraftingSkill.SpellCrafting,
            eCraftingSkill.Tailoring
        };

        public sealed class GuardCraftNeed
        {
            public eCraftingSkill Skill { get; set; }
            public int SkillValue { get; set; }
            public DbCraftedItem Recipe { get; set; }
            public DbItemTemplate Item { get; set; }
            public GuardSupplyCategory Category { get; set; }
            public eInventorySlot Slot { get; set; }
            public int MinimumItemLevel { get; set; }
        }

        public sealed class GuardSupplyEquipmentNeed
        {
            public eInventorySlot Slot { get; set; }
            public List<int> AllowedObjectTypes { get; set; } = new();
        }

        public enum GuardSupplyCategory
        {
            Weapon,
            Armor,
            Shield,
            Other
        }

        public static IReadOnlyList<eInventorySlot> GuardSupplyKitSlots => GuardSupplySlots;

        private sealed class GuardCraftSkillCandidate
        {
            public eCraftingSkill Skill { get; set; }
            public int SkillValue { get; set; }
            public bool IsPrimaryCraft { get; set; }
            public int PlayerRealm { get; set; }
        }

        private static readonly eInventorySlot[] GuardSupplySlots =
        {
            eInventorySlot.RightHandWeapon,
            eInventorySlot.LeftHandWeapon,
            eInventorySlot.HeadArmor,
            eInventorySlot.TorsoArmor,
            eInventorySlot.ArmsArmor,
            eInventorySlot.HandsArmor,
            eInventorySlot.LegsArmor,
            eInventorySlot.FeetArmor,
            eInventorySlot.TwoHandWeapon,
            eInventorySlot.DistanceWeapon,
            eInventorySlot.Cloak
        };

        private static readonly eInventorySlot[] TownNpcSupplySlots =
        {
            eInventorySlot.RightHandWeapon,
            eInventorySlot.LeftHandWeapon,
            eInventorySlot.TwoHandWeapon,
            eInventorySlot.DistanceWeapon,
            eInventorySlot.HeadArmor,
            eInventorySlot.TorsoArmor,
            eInventorySlot.ArmsArmor,
            eInventorySlot.HandsArmor,
            eInventorySlot.LegsArmor,
            eInventorySlot.FeetArmor,
            eInventorySlot.Cloak,
            eInventorySlot.Jewelry,
            eInventorySlot.Neck,
            eInventorySlot.Waist,
            eInventorySlot.LeftBracer,
            eInventorySlot.RightBracer,
            eInventorySlot.LeftRing,
            eInventorySlot.RightRing,
            eInventorySlot.Mythical
        };

        private sealed class KeepSupplyState
        {
            public ushort KeepId { get; set; }
            public string SuppliedBy { get; set; }
            public DateTime ExpiresAt { get; set; }
        }

        private sealed class GuardVisualState
        {
            public string Name { get; set; }
            public ushort Model { get; set; }
        }
    }
}
