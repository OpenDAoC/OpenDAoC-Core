using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS;
using DOL.GS.Commands;

namespace Blackthorn.Commands
{
    [CmdAttribute(
        "&autotest",
        new[] { "&at" },
        ePrivLevel.GM,
        "Run in-game automated regression checks.",
        "/autotest patterns - Test every pattern template in-game and report any failures.")]
    public sealed class AutotestCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const int MinimumFreeBackpackSlots = 4;

        private static List<DbItemTemplate> _effectItemTemplatesCache;
        private static List<DbSkinVendorItem> _skinVendorItemsCache;

        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
            {
                return;
            }

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLowerInvariant())
            {
                case "patterns":
                    RunPatternAutotest(client.Player);
                    break;

                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private void RunPatternAutotest(GamePlayer player)
        {
            int freeSlots = player.Inventory.CountSlots(false, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (freeSlots < MinimumFreeBackpackSlots)
            {
                DisplayMessage(player, $"You need at least {MinimumFreeBackpackSlots} free backpack slots to run /autotest patterns.");
                return;
            }

            List<DbItemTemplate> patternTemplates = GameServer.Database
                .SelectObjects<DbItemTemplate>(DB.Column("PackageID").IsEqualTo("BTPatterns"))
                .OrderBy(template => template.Name)
                .ToList();

            if (patternTemplates.Count == 0)
            {
                DisplayMessage(player, "No pattern templates were found in package BTPatterns.");
                return;
            }

            DisplayMessage(player, $"Running pattern autotest for {patternTemplates.Count} templates...");

            List<PatternTestFailure> failures = new();

            foreach (DbItemTemplate patternTemplate in patternTemplates)
            {
                if (!TryRunPatternTest(player, patternTemplate, out string failureReason))
                {
                    failures.Add(new PatternTestFailure(patternTemplate.Id_nb, patternTemplate.Name, failureReason));
                }
            }

            if (failures.Count == 0)
            {
                DisplayMessage(player, $"Pattern autotest passed. {patternTemplates.Count}/{patternTemplates.Count} templates worked in-game.");
                return;
            }

            DisplayMessage(player, $"Pattern autotest found {failures.Count} failure(s) out of {patternTemplates.Count} templates:");
            foreach (PatternTestFailure failure in failures)
            {
                DisplayMessage(player, $"- {failure.PatternName} ({failure.PatternId}): {failure.Reason}");
            }
        }

        private bool TryRunPatternTest(GamePlayer player, DbItemTemplate patternTemplate, out string failureReason)
        {
            failureReason = string.Empty;

            HashSet<DbInventoryItem> baselineInventory = SnapshotBackpack(player);
            List<GameNPC> helpers = new();

            try
            {
                if (GameInventoryItem.Create(new DbItemTemplate(patternTemplate)) is not BlackthornPattern pattern)
                {
                    failureReason = $"Template ClassType '{patternTemplate.ClassType}' did not create a BlackthornPattern.";
                    return false;
                }

                if (!TryPreparePatternScenario(player, pattern, helpers, out GameInventoryItem targetItem, out Func<GamePlayer, HashSet<DbInventoryItem>, bool> finalizeAction, out failureReason))
                {
                    return false;
                }

                if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, pattern))
                {
                    failureReason = "Could not add the pattern item to inventory.";
                    return false;
                }

                if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, targetItem))
                {
                    failureReason = "Could not add the target item to inventory.";
                    return false;
                }

                if (!pattern.Combine(player, targetItem))
                {
                    failureReason = "Pattern.Combine returned false.";
                    return false;
                }

                if (finalizeAction != null && !finalizeAction(player, baselineInventory))
                {
                    failureReason = "The in-game follow-up step failed after Combine succeeded.";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                failureReason = $"{ex.GetType().Name}: {ex.Message}";
                return false;
            }
            finally
            {
                CleanupAutotestState(player, baselineInventory, helpers);
            }
        }

        private bool TryPreparePatternScenario(
            GamePlayer player,
            BlackthornPattern pattern,
            List<GameNPC> helpers,
            out GameInventoryItem targetItem,
            out Func<GamePlayer, HashSet<DbInventoryItem>, bool> finalizeAction,
            out string failureReason)
        {
            targetItem = null;
            finalizeAction = null;
            failureReason = string.Empty;

            if (pattern is BlackthornPattern_Skin skinPattern)
            {
                if (!TryFindSkinVendorMatch(skinPattern, out DbSkinVendorItem vendorItem))
                {
                    failureReason = "No skin vendor entry matches this pattern.";
                    return false;
                }

                targetItem = CreateTargetItemFromVendorItem(vendorItem, $"Autotest skin target for {pattern.Name}");
                finalizeAction = (playerRef, baseline) => FinalizeSkinPattern(playerRef, baseline, vendorItem.ModelID);
                return true;
            }

            if (pattern is BlackthornPattern_Glow glowPattern)
            {
                targetItem = CreateGlowTarget(glowPattern);
                finalizeAction = (playerRef, baseline) => FinalizeGlowPattern(playerRef, glowPattern, baseline);
                return true;
            }

            if (pattern is BlackthornPattern_Amplification amplificationPattern)
            {
                if (!TryCreateAmplificationTarget(amplificationPattern, out targetItem, out failureReason))
                {
                    return false;
                }

                return true;
            }

            if (pattern is BlackthornPattern_Speed speedPattern)
            {
                targetItem = CreateSpeedTarget(speedPattern);
                return true;
            }

            if (pattern is BlackthornRecharge)
            {
                targetItem = CreateRechargeTarget();
                return true;
            }

            if (pattern is BlackthornPattern_Masterpiece)
            {
                targetItem = CreateWeaponTarget("Autotest masterpiece target", (int)eObjectType.Sword, (int)eInventorySlot.RightHandWeapon, (int)eDamageType.Slash, 99, 50, 40);
                return true;
            }

            if (pattern is BlackthornPattern_Level51)
            {
                targetItem = CreateWeaponTarget("Autotest level 51 target", (int)eObjectType.Sword, (int)eInventorySlot.RightHandWeapon, (int)eDamageType.Slash, 98, 50, 40);
                return true;
            }

            if (pattern is BlackthornPattern_Level50)
            {
                targetItem = CreateWeaponTarget("Autotest level 50 target", (int)eObjectType.Sword, (int)eInventorySlot.RightHandWeapon, (int)eDamageType.Slash, 98, 49, 40);
                return true;
            }

            if (pattern.Id_nb.Contains("ethereal", StringComparison.OrdinalIgnoreCase))
            {
                targetItem = CreateEtherealTarget(pattern);
                helpers.Add(SpawnOrbConjurer(player));
                return true;
            }

            if (pattern.Id_nb.Contains("recharge_stone", StringComparison.OrdinalIgnoreCase))
            {
                targetItem = CreateRechargeTarget();
                return true;
            }

            targetItem = CreateWeaponTarget($"Autotest generic target for {pattern.Name}", (int)eObjectType.Sword, (int)eInventorySlot.RightHandWeapon, (int)eDamageType.Slash, 98, 50, 40);
            return true;
        }

        private bool TryCreateAmplificationTarget(BlackthornPattern_Amplification pattern, out GameInventoryItem targetItem, out string failureReason)
        {
            targetItem = null;
            failureReason = string.Empty;

            Spell patternSpell = SkillBase.GetSpellByID(pattern.SpellID);
            if (patternSpell == null)
            {
                failureReason = "Pattern SpellID does not resolve to a spell.";
                return false;
            }

            bool isRare = pattern.Name.Contains("rare", StringComparison.CurrentCultureIgnoreCase);

            foreach (DbItemTemplate template in GetEffectItemTemplates())
            {
                DbItemTemplate candidate = new(template);
                Spell procSpell = candidate.ProcSpellID != 0 ? SkillBase.GetSpellByID(candidate.ProcSpellID) : null;
                Spell chargeSpell = candidate.SpellID != 0 && candidate.MaxCharges > 0 ? SkillBase.GetSpellByID(candidate.SpellID) : null;

                bool procMatches = procSpell != null && procSpell.SpellType == patternSpell.SpellType;
                bool chargeMatches = chargeSpell != null && chargeSpell.SpellType == patternSpell.SpellType;

                if (!procMatches && !chargeMatches)
                {
                    continue;
                }

                if (!PrepareAmplificationCandidate(candidate, procSpell, chargeSpell, procMatches, chargeMatches, isRare))
                {
                    continue;
                }

                procSpell = candidate.ProcSpellID != 0 ? SkillBase.GetSpellByID(candidate.ProcSpellID) : null;
                chargeSpell = candidate.SpellID != 0 && candidate.MaxCharges > 0 ? SkillBase.GetSpellByID(candidate.SpellID) : null;

                if (!CanAmplificationItemStillUpgrade(procSpell, chargeSpell, procMatches, chargeMatches, isRare))
                {
                    continue;
                }

                GameInventoryItem candidateItem = GameInventoryItem.Create(candidate);
                if (candidateItem == null)
                {
                    continue;
                }

                if (!pattern.CanApplyToItem(candidateItem, out _))
                {
                    continue;
                }

                targetItem = candidateItem;
                return true;
            }

            failureReason = $"No equippable item with a matching {patternSpell.SpellType} proc or charge could be found.";
            return false;
        }

        private static bool PrepareAmplificationCandidate(
            DbItemTemplate itemTemplate,
            Spell procSpell,
            Spell chargeSpell,
            bool procMatches,
            bool chargeMatches,
            bool isRare)
        {
            if (!isRare)
            {
                return true;
            }

            bool preparedMatch = false;

            if (procMatches)
            {
                if (!TryGetCommonMaxedSpellId(procSpell, out int spellId))
                {
                    return false;
                }

                itemTemplate.ProcSpellID = spellId;
                preparedMatch = true;
            }

            if (chargeMatches)
            {
                if (!TryGetCommonMaxedSpellId(chargeSpell, out int spellId))
                {
                    return false;
                }

                itemTemplate.SpellID = spellId;
                preparedMatch = true;
            }

            return preparedMatch;
        }

        private static bool TryGetCommonMaxedSpellId(Spell spell, out int spellId)
        {
            spellId = 0;

            if (spell == null)
            {
                return false;
            }

            if (BlackthornPatternHelper.IsCommonAmplificationMaxed(spell))
            {
                spellId = spell.ID;
                return true;
            }

            double cap = BlackthornPatternHelper.GetCommonAmplificationCap(spell.SpellType, spell.Radius > 0);
            if (cap <= 0)
            {
                return false;
            }

            Spell upgradedSpell = BlackthornPatternHelper.GetSpellWithAmplifiedValue(spell, cap);
            if (upgradedSpell == null)
            {
                return false;
            }

            spellId = upgradedSpell.ID;
            return true;
        }

        private static bool CanAmplificationItemStillUpgrade(
            Spell procSpell,
            Spell chargeSpell,
            bool procMatches,
            bool chargeMatches,
            bool isRare)
        {
            if ((procMatches && BlackthornPatternHelper.CanUpgradeSpellWithAmplification(procSpell, isRare)) ||
                (chargeMatches && BlackthornPatternHelper.CanUpgradeSpellWithAmplification(chargeSpell, isRare)))
            {
                return true;
            }

            return isRare && ((procMatches && procSpell != null) || (chargeMatches && chargeSpell != null));
        }

        private static GameInventoryItem CreateSpeedTarget(BlackthornPattern_Speed pattern)
        {
            int objectType = pattern.Object_Type;
            if (pattern.Item_Type == (int)eInventorySlot.LeftHandWeapon && pattern.Object_Type == (int)eObjectType.Axe)
            {
                objectType = (int)eObjectType.LeftAxe;
            }

            return CreateWeaponTarget(
                $"Autotest speed target for {pattern.Name}",
                objectType,
                pattern.Item_Type,
                pattern.Type_Damage == 0 ? (int)eDamageType.Slash : pattern.Type_Damage,
                98,
                50,
                40);
        }

        private static GameInventoryItem CreateRechargeTarget()
        {
            DbItemTemplate template = CreateBaseTemplate("Autotest recharge target");
            template.Object_Type = (int)eObjectType.Magical;
            template.Item_Type = (int)eInventorySlot.Neck;
            template.Model = 540;
            template.MaxCharges = 10;
            template.Charges = 3;
            template.SpellID = 321;

            return GameInventoryItem.Create(template);
        }

        private static GameInventoryItem CreateGlowTarget(BlackthornPattern pattern)
        {
            return CreateWeaponTarget(
                $"Autotest glow target for {pattern.Name}",
                (int)eObjectType.Sword,
                (int)eInventorySlot.RightHandWeapon,
                (int)eDamageType.Slash,
                98,
                50,
                40);
        }

        private static GameInventoryItem CreateEtherealTarget(BlackthornPattern pattern)
        {
            string id = pattern.Id_nb.ToLowerInvariant();

            if (id.Contains("jewelry"))
            {
                DbItemTemplate jewelry = CreateBaseTemplate($"Autotest ethereal target for {pattern.Name}");
                jewelry.Object_Type = (int)eObjectType.Magical;
                jewelry.Item_Type = (int)eInventorySlot.Neck;
                jewelry.Model = 540;
                return GameInventoryItem.Create(jewelry);
            }

            if (id.Contains("armor"))
            {
                DbItemTemplate armor = CreateBaseTemplate($"Autotest ethereal target for {pattern.Name}");
                armor.Object_Type = (int)eObjectType.Cloth;
                armor.Item_Type = (int)eInventorySlot.TorsoArmor;
                armor.Model = 58;
                armor.DPS_AF = 27;
                return GameInventoryItem.Create(armor);
            }

            return CreateWeaponTarget(
                $"Autotest ethereal target for {pattern.Name}",
                (int)eObjectType.Sword,
                (int)eInventorySlot.RightHandWeapon,
                (int)eDamageType.Slash,
                98,
                50,
                40);
        }

        private static GameInventoryItem CreateTargetItemFromVendorItem(DbSkinVendorItem vendorItem, string name)
        {
            DbItemTemplate template = CreateBaseTemplate(name);
            template.Object_Type = vendorItem.ObjectType;
            template.Item_Type = vendorItem.ItemType;
            template.Type_Damage = vendorItem.DamageType;
            template.Model = 1;
            template.DPS_AF = IsArmor(vendorItem.ObjectType) ? 27 : 16;
            template.SPD_ABS = IsWeapon(vendorItem.ObjectType) ? 40 : 0;

            return GameInventoryItem.Create(template);
        }

        private static GameInventoryItem CreateWeaponTarget(string name, int objectType, int itemType, int damageType, int quality, int level, int speed)
        {
            DbItemTemplate template = CreateBaseTemplate(name);
            template.Object_Type = objectType;
            template.Item_Type = itemType;
            template.Type_Damage = damageType;
            template.Quality = quality;
            template.Level = level;
            template.SPD_ABS = speed;
            template.DPS_AF = 16;
            template.Model = 35;

            return GameInventoryItem.Create(template);
        }

        private static DbItemTemplate CreateBaseTemplate(string name)
        {
            return new DbItemTemplate
            {
                Id_nb = DbInventoryItem.BLANK_ITEM,
                Name = name,
                Level = 50,
                MaxCondition = 50000,
                Condition = 50000,
                MaxDurability = 50000,
                Durability = 50000,
                Quality = 98,
                IsDropable = true,
                IsPickable = true,
                IsTradable = true,
                CanDropAsLoot = false,
                MaxCount = 1,
                PackSize = 1,
                Weight = 10,
                Price = 1,
            };
        }

        private static GameNPC SpawnOrbConjurer(GamePlayer player)
        {
            var point = player.GetPointFromHeading(player.Heading, 100);
            EtherealOrbsHandInNPC npc = new()
            {
                Name = "Autotest Orb Conjurer",
                Model = 26,
                X = point.X,
                Y = point.Y,
                Z = player.Z,
                CurrentRegion = player.CurrentRegion,
                Heading = player.Heading,
                Realm = player.Realm,
                Level = 1,
                MaxSpeedBase = 0,
                Flags = GameNPC.eFlags.PEACE | GameNPC.eFlags.TORCH,
            };

            npc.AddToWorld();
            return npc;
        }

        private bool FinalizeGlowPattern(GamePlayer player, BlackthornPattern pattern, HashSet<DbInventoryItem> baselineInventory)
        {
            EffectNPC effectNpc = player.TargetObject as EffectNPC
                ?? player.GetNPCsInRadius(600).OfType<EffectNPC>().FirstOrDefault(npc => npc.UsePatternOverride);

            if (effectNpc == null)
            {
                return false;
            }

            if (!effectNpc.PatternDictionary.TryGetValue(pattern.Name.ToLowerInvariant(), out int[] glowIds) || glowIds.Length == 0)
            {
                return false;
            }

            int glowId = glowIds[0];
            effectNpc.SetEffect(player, glowId, 1);

            return HasNewItem(player, baselineInventory, item => item.Effect == glowId);
        }

        private bool FinalizeSkinPattern(GamePlayer player, HashSet<DbInventoryItem> baselineInventory, int modelId)
        {
            AchievementReskinVendor vendor = player.TargetObject as AchievementReskinVendor
                ?? player.GetNPCsInRadius(600).OfType<AchievementReskinVendor>().FirstOrDefault(npc => npc.UsePatternOverride);

            if (vendor == null)
            {
                return false;
            }

            if (!vendor.SetModel(player, modelId, 1))
            {
                return false;
            }

            return HasNewItem(player, baselineInventory, item => item.Model == modelId);
        }

        private static bool HasNewItem(GamePlayer player, HashSet<DbInventoryItem> baselineInventory, Func<DbInventoryItem, bool> predicate)
        {
            return player.Inventory
                .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                .Any(item => !baselineInventory.Contains(item) && predicate(item));
        }

        private void CleanupAutotestState(GamePlayer player, HashSet<DbInventoryItem> baselineInventory, List<GameNPC> helpers)
        {
            ClearPatternTempProperties(player);

            foreach (GameNPC helper in helpers)
            {
                try
                {
                    helper?.Delete();
                }
                catch
                {
                    // Best-effort cleanup only.
                }
            }

            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).ToList())
            {
                if (!baselineInventory.Contains(item))
                {
                    player.Inventory.RemoveItem(item);
                }
            }

            player.Inventory.SaveIntoDatabase(player.InternalID);
        }

        private static void ClearPatternTempProperties(GamePlayer player)
        {
            player.TempProperties.RemoveProperty("PatternToUseForGlows");
            player.TempProperties.RemoveProperty("PatternToUseForSkins");
            player.TempProperties.RemoveProperty("ItemEffect");
            player.TempProperties.RemoveProperty("EffectDisplay");
            player.TempProperties.RemoveProperty("TempEffectID");
            player.TempProperties.RemoveProperty("TempColorID");
            player.TempProperties.RemoveProperty("ItemModel");
            player.TempProperties.RemoveProperty("ItemDisplay");
            player.TempProperties.RemoveProperty("TempModelID");
            player.TempProperties.RemoveProperty("TempModelPrice");
        }

        private static HashSet<DbInventoryItem> SnapshotBackpack(GamePlayer player)
        {
            return player.Inventory
                .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                .ToHashSet();
        }

        private static bool TryFindSkinVendorMatch(BlackthornPattern pattern, out DbSkinVendorItem vendorItem)
        {
            vendorItem = GetSkinVendorItems()
                .Where(item => item.Price != 2500)
                .Where(item => item.ObjectType == pattern.Object_Type)
                .Where(item => item.ItemType == pattern.Item_Type)
                .Where(item => !RequiresDamageType(item.ItemType) || item.DamageType == pattern.Type_Damage)
                .Where(item => IsAllowedSkinRarity(pattern.Name, item.Price))
                .OrderBy(item => item.Price)
                .FirstOrDefault();

            return vendorItem != null;
        }

        private static bool IsAllowedSkinRarity(string patternName, int vendorPrice)
        {
            string loweredName = patternName.ToLowerInvariant();

            if (loweredName.Contains("common"))
            {
                return vendorPrice == 1;
            }

            if (loweredName.Contains("rare"))
            {
                return vendorPrice == 1 || vendorPrice == 2;
            }

            if (loweredName.Contains("exceptional"))
            {
                return vendorPrice is 1 or 2 or 4 or 6;
            }

            if (loweredName.Contains("legendary"))
            {
                return vendorPrice is 1 or 2 or 4 or 5 or 6;
            }

            return false;
        }

        private static bool RequiresDamageType(int itemType)
        {
            return itemType == (int)eInventorySlot.RightHandWeapon || itemType == (int)eInventorySlot.TwoHandWeapon;
        }

        private static bool IsArmor(int objectType)
        {
            return objectType >= (int)eObjectType._FirstArmor && objectType <= (int)eObjectType._LastArmor;
        }

        private static bool IsWeapon(int objectType)
        {
            return objectType >= (int)eObjectType._FirstWeapon && objectType <= (int)eObjectType._LastWeapon;
        }

        private static List<DbItemTemplate> GetEffectItemTemplates()
        {
            if (_effectItemTemplatesCache != null)
            {
                return _effectItemTemplatesCache;
            }

            List<DbItemTemplate> procTemplates = GameServer.Database
                .SelectObjects<DbItemTemplate>(DB.Column("ProcSpellID").IsGreaterOrEqualTo(1))
                .ToList();

            List<DbItemTemplate> chargeTemplates = GameServer.Database
                .SelectObjects<DbItemTemplate>(DB.Column("SpellID").IsGreaterOrEqualTo(1).And(DB.Column("MaxCharges").IsGreaterOrEqualTo(1)))
                .ToList();

            _effectItemTemplatesCache = procTemplates
                .Concat(chargeTemplates)
                .GroupBy(template => template.Id_nb)
                .Select(group => group.First())
                .Where(template => template.Item_Type >= (int)eInventorySlot.MinEquipable && template.Item_Type <= (int)eInventorySlot.MaxEquipable)
                .ToList();

            return _effectItemTemplatesCache;
        }

        private static List<DbSkinVendorItem> GetSkinVendorItems()
        {
            if (_skinVendorItemsCache != null)
            {
                return _skinVendorItemsCache;
            }

            _skinVendorItemsCache = new AchievementReskinVendor.VendorItemService().createVendorItems();
            return _skinVendorItemsCache;
        }

        private sealed record PatternTestFailure(string PatternId, string PatternName, string Reason);
    }
}
