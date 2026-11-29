using DOL.GS.PacketHandler;
using DOL.Language;
using DOL.GS.PropertyCalc;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace DOL.GS
{
    public class Blackthorn_BGBolsterECSEffect : ECSGameAbilityEffect, IZoneRestricted
    {
        private bool _suppressClientUpdatesOnStop;

        public Blackthorn_BGBolsterECSEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            EffectType = eEffect.BGBolster;
        }

        public void HandleZoneChange(Zone oldZone, Zone newZone)
        {
            BTPlayer player = Owner as BTPlayer;
            if (player == null)
                return;

            ushort newRegionId = newZone?.ZoneRegion?.ID ?? 0;
            bool isThidranki = newRegionId == OldThidranki.RegionId;
            bool isEligibleOldFrontiers = newZone?.IsOF == true &&
                                          (newRegionId == 239 || newRegionId == 240 || newRegionId == 241);
            bool shouldBeActiveInNewZone = isThidranki || isEligibleOldFrontiers;

            if (!shouldBeActiveInNewZone && IsActive)
            {
                // Removing a player from the world (logout/linkdeath) must not send an
                // unbolstered skill list just before the client persists its quickbars.
                _suppressClientUpdatesOnStop = newZone == null;
                End();
                player.PlayerObjectCache.Clear();
                if (newZone != null)
                    player.Out.SendMessage("You have left the bolster region. Your bolster has been removed.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        public override ushort Icon { get { return 3092; } }
        public override string Name { get { return $"Level {OwnerPlayer?.BolsterLevel} Bolster"; } }
        public override bool HasPositiveEffect { get { return true; } }

        readonly List<eProperty> statProperties = new List<eProperty>()
        {
            eProperty.Strength,
            eProperty.Dexterity,
            eProperty.Constitution,
            eProperty.Quickness,
            eProperty.Piety,
            eProperty.Charisma,
            eProperty.Empathy,
            eProperty.Intelligence
        };

        public override List<string> DelveInfo()
        {
            if (OwnerPlayer == null)
            {
                return null;
            }

            List<string> projectedSpecLevels = GetProjectedSpecLevelLines();

            var lis = new List<string>()
            {
                $"Your level has been temporarily scaled up to Level {OwnerPlayer?.BolsterLevel} from Level {OwnerPlayer.Level}\n",
                $"Stats Gained:"
            };
            foreach (var kvp in givenAbilityBonuses)
            {
                if (kvp.Value == 0) continue;
                lis.Add($"{kvp.Value} {SkillBase.GetPropertyName(kvp.Key)}");
            }

            if (projectedSpecLevels.Count > 0)
            {
                lis.Add("\nProjected Spec:");
                lis.AddRange(projectedSpecLevels);
            }

            List<string> grantedStyles = BolsterSkills.GetGrantedStyleLines(OwnerPlayer);
            if (grantedStyles.Count > 0)
            {
                lis.Add("\nStyles Gained:");
                lis.AddRange(grantedStyles);
            }

            List<string> grantedSpells = BolsterSkills.GetGrantedSpellLines(OwnerPlayer);
            if (grantedSpells.Count > 0)
            {
                lis.Add("\nSpells Gained:");
                lis.AddRange(grantedSpells);
            }

            return lis;
        }

        private List<string> GetProjectedSpecLevelLines()
        {
            if (OwnerPlayer == null || OwnerPlayer.Level <= 0 || OwnerPlayer.Level >= OwnerPlayer.BolsterLevel)
            {
                return new List<string>();
            }

            return OwnerPlayer.GetSpecList()
                .Where(spec => spec.Trainable && spec.Level > 0)
                .Select(spec =>
                {
                    int projectedLevel = Math.Max(1, (int)(OwnerPlayer.BolsterLevel * ((double)spec.Level / OwnerPlayer.Level)));
                    int held = BolsterSkills.GetHeldSpecLevel(OwnerPlayer, spec.KeyName, spec.Level, OwnerPlayer.BolsterLevel);
                    return held > projectedLevel
                        ? $"{spec.Name}: {spec.Level} -> {held} (held until you train or level)"
                        : $"{spec.Name}: {spec.Level} -> {projectedLevel}";
                })
                .ToList();
        }

        readonly Dictionary<eProperty, int> givenAbilityBonuses = new Dictionary<eProperty, int>();
        readonly Dictionary<eProperty, int> givenBuffBonus4Bonuses = new Dictionary<eProperty, int>();

        public void AddGivenAbilityBonus(eProperty property, int amount)
        {
            if (!givenAbilityBonuses.TryAdd(property, amount))
            {
                givenAbilityBonuses[property] += amount;
            }
        }
        public void AddGivenBuffBonus4Bonus(eProperty property, int amount)
        {
            if (!givenBuffBonus4Bonuses.TryAdd(property, amount))
            {
                givenBuffBonus4Bonuses[property] += amount;
            }
        }

        /// <summary>
        /// Calculate and apply gear-fill stat bonuses based on current equipment.
        /// </summary>
        private void ApplyGearFillStatBonuses(List<eProperty> classStats)
        {
            var calculator = new StatCalculator();
            foreach (eProperty property in statProperties)
            {
                double levelCap = OwnerPlayer.Level * 1.5;
                double bolsterCap = OwnerPlayer.BolsterLevel * 1.5;
                int maxItemBonus = (int)Math.Floor(bolsterCap);

                // Include acuity on the class's casting stat, just as the stat calculator does.
                int currentItemBonus = calculator.CalcValueFromItems(OwnerPlayer, property);
                int clampedItemBonus = currentItemBonus >= levelCap
                    ? (int)Math.Floor(levelCap)
                    : currentItemBonus;

                double currentPercentage = clampedItemBonus / levelCap;
                if (classStats.Contains(property) && currentPercentage < 0.3)
                    currentPercentage = 0.3;

                // Use ceiling to avoid rounding down and losing stats
                int targetItemBonus = (int)Math.Ceiling(currentPercentage * maxItemBonus);
                int toGive = targetItemBonus - clampedItemBonus;

                OwnerPlayer.AbilityBonus[property] += toGive;
                AddGivenAbilityBonus(property, toGive);
            }
        }

        /// <summary>
        /// Calculate and apply fixed level-up stat bonuses (not gear-dependent).
        /// </summary>
        private void ApplyLevelUpStatBonuses()
        {
            for (int i = OwnerPlayer.LevelToUse; i > Math.Max((int)OwnerPlayer.Level, 5); i--)
            {
                if (OwnerPlayer.CharacterClass.PrimaryStat != eStat.UNDEFINED)
                {
                    OwnerPlayer.AbilityBonus[(eProperty)OwnerPlayer.CharacterClass.PrimaryStat] += 1;
                    AddGivenAbilityBonus((eProperty)OwnerPlayer.CharacterClass.PrimaryStat, 1);
                }
                if (OwnerPlayer.CharacterClass.SecondaryStat != eStat.UNDEFINED && ((i - 6) % 2 == 0))
                {
                    OwnerPlayer.AbilityBonus[(eProperty)OwnerPlayer.CharacterClass.SecondaryStat] += 1;
                    AddGivenAbilityBonus((eProperty)OwnerPlayer.CharacterClass.SecondaryStat, 1);
                }
                if (OwnerPlayer.CharacterClass.TertiaryStat != eStat.UNDEFINED && ((i - 6) % 3 == 0))
                {
                    OwnerPlayer.AbilityBonus[(eProperty)OwnerPlayer.CharacterClass.TertiaryStat] += 1;
                    AddGivenAbilityBonus((eProperty)OwnerPlayer.CharacterClass.TertiaryStat, 1);
                }
            }
        }

        /// <summary>
        /// Calculate and apply resist bonuses based on current equipment.
        /// Uses BaseBuffBonusCategory (primary resist bucket) to avoid diminishing returns.
        /// Note: Subject to BuffBonusCap (24%) but provides full value as primary resists.
        /// </summary>
        private void ApplyResistBonuses()
        {
            var calculator = new ResistCalculator();
            // Bolster level's resist cap (what we want to scale up to)
            int bolsterResistCap = OwnerPlayer.LevelToUse / 2 + 1;

            for (eProperty resist = eProperty.Resist_First; resist <= eProperty.Resist_Last; resist++)
            {
                // Items already use the effective-level cap. Subtract their actual contribution
                // so equipment above the real-level cap cannot stack with excess free resists.
                int clampedItemBonus = calculator.CalcValueFromItems(OwnerPlayer, resist);

                // Calculate how much to give to reach bolster cap
                int toGive = bolsterResistCap - clampedItemBonus;

                if (toGive > 0)
                {
                    // Use BaseBuffBonusCategory so it's treated as primary resists
                    OwnerPlayer.BaseBuffBonusCategory[resist] += toGive;
                    AddGivenBuffBonus4Bonus(resist, toGive);
                }
            }
        }

        /// <summary>
        /// Remove all currently applied ability and buff bonuses.
        /// </summary>
        private void RemoveAllBonuses()
        {
            foreach (var kvp in givenAbilityBonuses)
            {
                OwnerPlayer.AbilityBonus[kvp.Key] -= kvp.Value;
            }
            givenAbilityBonuses.Clear();

            foreach (var kvp in givenBuffBonus4Bonuses)
            {
                OwnerPlayer.BaseBuffBonusCategory[kvp.Key] -= kvp.Value;
            }
            givenBuffBonus4Bonuses.Clear();
        }

        /// <summary>
        /// Recalculates all bolster bonuses and spell map based on current player state.
        /// Call this when the player levels up, trains, or changes equipment.
        /// </summary>
        public void RecalculateBonuses()
        {
            if (OwnerPlayer == null)
                return;

            // Always remove previously applied bonuses first, regardless of whether we'll reapply them.
            // This matters when the player reaches the bolster level cap (e.g. level 34→35 in Thidranki):
            // the old bonuses must be stripped even though no new ones will be added.
            RemoveAllBonuses();

            if (OwnerPlayer.Level == OwnerPlayer.BolsterLevel)
            {
                OwnerPlayer.BolsterSpellMap = new ConcurrentDictionary<int, Spell>();
                // Level-cap players do not need stat or spell scaling, but they still
                // receive the bolster's free resist fill.
                ApplyResistBonuses();
                OwnerPlayer.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Stats | EffectHelper.PlayerUpdate.Encumbrance | EffectHelper.PlayerUpdate.Resists);
                OwnerPlayer.Out.SendCharResistsUpdate();
                BolsterSkills.Refresh(OwnerPlayer);
                OwnerPlayer.Out.SendUpdatePlayerSkills(true);
                ReconcileQuickbars();
                return;
            }

            List<eProperty> classStats = new List<eProperty>()
            {
                (eProperty)OwnerPlayer.CharacterClass.PrimaryStat,
                (eProperty)OwnerPlayer.CharacterClass.SecondaryStat,
                (eProperty)OwnerPlayer.CharacterClass.TertiaryStat,
                eProperty.Constitution
            };

            // Rebuild spell map — spec ratios change on level-up/train
            RebuildSpellMap();

            // Recalculate and apply fresh
            ApplyGearFillStatBonuses(classStats);
            ApplyLevelUpStatBonuses();
            ApplyResistBonuses();

            OwnerPlayer.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Stats | EffectHelper.PlayerUpdate.Encumbrance | EffectHelper.PlayerUpdate.Resists);
            OwnerPlayer.Out.SendCharResistsUpdate();
            // Levelling or training changes the projected spec, and with it the granted styles.
            BolsterSkills.Refresh(OwnerPlayer);
            OwnerPlayer.Out.SendUpdatePlayerSkills(true);
            ReconcileQuickbars();
        }

        /// <summary>Loads the bolster or normal launcher quickbars to match the granted styles.</summary>
        private void ReconcileQuickbars()
        {
            if (OwnerPlayer is BTPlayer player)
                BolsterQuickbarService.Reconcile(player);
        }

        // What the last spell map was built from. Equipping or unequipping recalculates the bonuses, but the
        // map depends only on the spell lines and levels: bots switching weapons rebuilt the same map (every
        // spell of every line, through LINQ) twice per switch.
        private readonly List<(string KeyName, int Level, bool IsBaseLine)> _spellMapLines = new();
        private int _spellMapLevel = -1, _spellMapBolsterLevel = -1;
        private ConcurrentDictionary<int, Spell> _spellMap;

        private bool SpellMapIsCurrent(List<SpellLine> lines)
        {
            if (_spellMap == null || !ReferenceEquals(OwnerPlayer.BolsterSpellMap, _spellMap)
                || _spellMapLevel != OwnerPlayer.Level || _spellMapBolsterLevel != OwnerPlayer.BolsterLevel
                || _spellMapLines.Count != lines.Count)
                return false;
            for (int i = 0; i < lines.Count; i++)
            {
                (string keyName, int level, bool isBaseLine) = _spellMapLines[i];
                if (keyName != lines[i].KeyName || level != lines[i].Level || isBaseLine != lines[i].IsBaseLine)
                    return false;
            }
            return true;
        }

        private void RebuildSpellMap()
        {
            // In Thidranki and the Old Frontiers the projected spells are listed in the spellbook
            // (BolsterSkills), so nothing is swapped behind the original names; not even while the
            // list waits for the launcher to load the bolster bars.
            if (BolsterSkills.GetLiveGrantLevel(OwnerPlayer) > 0 && OwnerPlayer is not DOL.GS.Commands.FakePlayer)
            {
                OwnerPlayer.BolsterSpellMap = new ConcurrentDictionary<int, Spell>();
                _spellMap = null;
                return;
            }

            List<SpellLine> lines = OwnerPlayer.GetSpellLines();
            if (SpellMapIsCurrent(lines))
                return;

            ConcurrentDictionary<int, Spell> spellMapping = new ConcurrentDictionary<int, Spell>();

            foreach (var spellLine in lines)
            {
                double mult = spellLine.IsBaseLine
                    ? 1
                    : (double)spellLine.Level / (double)OwnerPlayer.Level;

                double maxSpellLevel = mult * OwnerPlayer.BolsterLevel;

                List<Spell> allSpells = SkillBase.GetSpellList(spellLine.KeyName).Where(a => IsSpeccedSpellFreeForBolster(a) == false).ToList();
                List<Spell> availableSpells = allSpells.Where(a => a.Level <= Math.Floor(maxSpellLevel)).ToList();
                List<Spell> currentSpells = allSpells.Where(a => a.Level <= spellLine.Level).ToList();

                // Preserve cast geometry: a PBAoE must never be substituted with a targeted AoE.
                var availableSpellGrps = availableSpells.GroupBy(item => new { item.SpellType, item.Target, item.Group, item.DamageType, item.IsAoE, item.IsPBAoE, item.IsInstantCast, item.HasSubSpell });

                foreach (var grp in availableSpellGrps)
                {
                    var grpAvailableSpells = grp.ToList().OrderBy(a => a.Level).ToList();
                    var grpCurrentSpells = currentSpells.Where(a =>
                        a.SpellType == grp.Key.SpellType &&
                        a.Target == grp.Key.Target &&
                        a.Group == grp.Key.Group &&
                        a.DamageType == grp.Key.DamageType &&
                        a.IsAoE == grp.Key.IsAoE &&
                        a.IsPBAoE == grp.Key.IsPBAoE &&
                        a.IsInstantCast == grp.Key.IsInstantCast &&
                        a.HasSubSpell == grp.Key.HasSubSpell).ToList();

                    grpCurrentSpells.Sort(static (left, right) => left.Level.CompareTo(right.Level));

                    for (int i = 0; i < grpCurrentSpells.Count; i++)
                    {
                        int spellIndex = (grpAvailableSpells.Count - grpCurrentSpells.Count) + i;
                        if (spellIndex < 0 || spellIndex >= grpAvailableSpells.Count)
                            continue;

                        Spell adjustedSpell = grpAvailableSpells[spellIndex];
                        spellMapping.TryAdd(grpCurrentSpells[i].ID, adjustedSpell);
                    }
                }
            }

            OwnerPlayer.BolsterSpellMap = spellMapping;
            _spellMap = spellMapping;
            _spellMapLevel = OwnerPlayer.Level;
            _spellMapBolsterLevel = OwnerPlayer.BolsterLevel;
            _spellMapLines.Clear();
            foreach (SpellLine line in lines)
                _spellMapLines.Add((line.KeyName, line.Level, line.IsBaseLine));
        }

        public static bool IsSpeccedSpellFreeForBolster(Spell spell)
        {
            switch (spell.SpellType)
            {
                case eSpellType.SummonAnimistFnF:
                case eSpellType.SummonAnimistPet:
                    return false;
            }
            return spell.SpellType.ToString().Contains("Summon");
        }
        public override void OnStartEffect()
        {
            givenAbilityBonuses.Clear();
            givenBuffBonus4Bonuses.Clear();

            if (OwnerPlayer != null)
            {
                BolsterSkills.SetLive(OwnerPlayer, true);

                // Cancel buff barrels and item charge buffs that count against the 2-of cap
                OwnerPlayer.CancelBolsterSensitiveBuffs();
                if (OwnerPlayer.Level == OwnerPlayer.BolsterLevel)
                {
                    OwnerPlayer.BolsterSpellMap = new ConcurrentDictionary<int, Spell>();
                    // A level-35 Thidranki player still needs the free resist fill.
                    ApplyResistBonuses();
                    OwnerPlayer.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Resists);
                    OwnerPlayer.Out.SendCharResistsUpdate();
                    if (OwnerPlayer is BTPlayer bolsterOwnerAtCap)
                        bolsterOwnerAtCap.RefreshPlayerDisplayLevelForNearbyPlayers();
                    ReconcileQuickbars();
                    return;
                }
                OwnerPlayer.Out.SendMessage($"Your stats and abilities have been enhanced to that of a power greater than your own!", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);

                RebuildSpellMap();

                List<eProperty> classStats = new List<eProperty>()
                {
                    (eProperty)OwnerPlayer.CharacterClass.PrimaryStat,
                    (eProperty)OwnerPlayer.CharacterClass.SecondaryStat,
                    (eProperty)OwnerPlayer.CharacterClass.TertiaryStat,
                    eProperty.Constitution
                };

                // Apply all stat/resist bonuses through shared helper methods
                ApplyGearFillStatBonuses(classStats);
                ApplyLevelUpStatBonuses();
                ApplyResistBonuses();

                OwnerPlayer.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Stats | EffectHelper.PlayerUpdate.Encumbrance | EffectHelper.PlayerUpdate.Resists);
                OwnerPlayer.Out.SendCharResistsUpdate();

                // Granted styles are appended to the skill list, so the bars on screen stay valid
                // until the launcher swaps in the bolster quickbars.
                BolsterSkills.Refresh(OwnerPlayer);

                //SendUpdatePlayerSkills MUST BE CALLED before SendUpdatePlayer, otherwise quickbars will be broken
                OwnerPlayer.Out.SendUpdatePlayerSkills(true);
                OwnerPlayer.Out.SendUpdatePlayer();

                if (OwnerPlayer is BTPlayer bolsterOwner)
                    bolsterOwner.RefreshPlayerDisplayLevelForNearbyPlayers();

                ReconcileQuickbars();
            }
        }

        public override void OnStopEffect()
        {
            // Cancel buff barrels and item charge buffs when bolster ends
            OwnerPlayer.CancelBolsterSensitiveBuffs();
            OwnerPlayer.BolsterSpellMap = new ConcurrentDictionary<int, Spell>();
            BolsterSkills.SetLive(OwnerPlayer, false);
            // Styles the bolster quickbars point at stay listed (unusable) until the launcher swaps back.
            BolsterSkills.Refresh(OwnerPlayer);

            // Release any active pets when bolster ends to prevent exploits
            if (OwnerPlayer?.ControlledBrain != null)
            {
                OwnerPlayer.Out.SendMessage("Your summoned creature fades away as your enhanced power wanes.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                OwnerPlayer.CommandNpcRelease(true);
            }

            foreach (var kvp in givenAbilityBonuses)
            {
                OwnerPlayer.AbilityBonus[kvp.Key] -= kvp.Value;
            }
            foreach (var kvp in givenBuffBonus4Bonuses)
            {
                OwnerPlayer.BaseBuffBonusCategory[kvp.Key] -= kvp.Value;
            }
            /*
            int maxItemBonus = (int)(GamePlayer.BOLSTER_LEVEL * 1.5);
            int currentItemBonus = (int)(OwnerPlayer.Level * 1.5);
            int toGive = maxItemBonus - currentItemBonus;
            OwnerPlayer.Say("Woah " + toGive);
            foreach (eProperty property in statProperties)
            {
                OwnerPlayer.AbilityBonus[(int)property] -= toGive;
            }
            int toaToGive = (GamePlayer.BOLSTER_LEVEL - OwnerPlayer.Level) * toaMult;
            foreach (eProperty property in toaProperties)
            {
                OwnerPlayer.AbilityBonus[(int)property] -= toaToGive;
            }*/

        //    OwnerPlayer.Out.SendUpdatePlayer();
            OwnerPlayer.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Stats | EffectHelper.PlayerUpdate.Encumbrance | EffectHelper.PlayerUpdate.Resists);
            OwnerPlayer.Out.SendCharResistsUpdate();
            if (!_suppressClientUpdatesOnStop)
            {
                // SendUpdatePlayerSkills MUST BE CALLED before SendUpdatePlayer,
                // otherwise the client can persist broken quickbar indices.
                OwnerPlayer.Out.SendUpdatePlayerSkills(true);
                OwnerPlayer.Out.SendUpdatePlayer();

                if (OwnerPlayer is BTPlayer bolsterOwner)
                    bolsterOwner.RefreshPlayerDisplayLevelForNearbyPlayers();

                ReconcileQuickbars();
            }
            else
            {
                // Out of the world: a logout, or a teleport to another region. Nothing goes to the client,
                // but the skill list must lose the granted styles before the next region's world init
                // sends it. BTPlayer swaps the quickbars back when the new region is entered.
                OwnerPlayer.GetAllUsableSkills(true);
                OwnerPlayer.GetAllUsableListSpells(true);
            }
            OwnerPlayer.PlayerObjectCache.Clear();

        }

        public int GetLevelAFCap(GamePlayer player, int level)
        {
            int bestLevel = -1;
            bestLevel = Math.Max(bestLevel, player.GetAbilityLevel(Abilities.AlbArmor));
            bestLevel = Math.Max(bestLevel, player.GetAbilityLevel(Abilities.HibArmor));
            bestLevel = Math.Max(bestLevel, player.GetAbilityLevel(Abilities.MidArmor));

            int eaf = 0;
            int abs = 0;
            List<int> slots = new List<int>()
            {
                Slot.TORSO,
                Slot.LEGS,
                Slot.ARMS,
                Slot.HELM,
                Slot.HANDS,
                Slot.FEET
            };
            foreach (int slot in slots)
            {
                double factor = 0;
                switch (slot)
                {
                    case Slot.TORSO:
                        factor = 2.2;
                        break;
                    case Slot.LEGS:
                        factor = 1.3;
                        break;
                    case Slot.ARMS:
                        factor = 0.75;
                        break;
                    case Slot.HELM:
                        factor = 0.5;
                        break;
                    case Slot.HANDS:
                        factor = 0.25;
                        break;
                    case Slot.FEET:
                        factor = 0.25;
                        break;
                }

                int itemAFCap = level << 1;
                //if (RealmLevel > 39)
                //    itemAFCap += 2;
                switch (bestLevel)
                {
                    case ArmorLevel.Cloth:
                        abs = 0;
                        itemAFCap >>= 1;
                        break;
                    case ArmorLevel.Leather:
                        abs = 10;
                        break;
                    case ArmorLevel.Studded:
                        abs = 19;
                        break;
                    case ArmorLevel.Chain:
                        abs = 27;
                        break;
                    case ArmorLevel.Plate:
                        abs = 34;
                        break;
                }

                if (factor > 0)
                {
                    int af = bestLevel == ArmorLevel.Cloth ? level : level * 2;
                    if (af > itemAFCap)
                        af = itemAFCap;


                    double quality = 98;
                    double condition = 100;
                    double piece_eaf = af * quality / 100.0 * condition / 100.0 * (1 + abs / 100.0);
                    //double piece_eaf = 1;
                    eaf += (int)(piece_eaf * factor);
                }
            }

            // Overall AF CAP = 10 * level * (1 + abs%/100)
            switch (bestLevel)
            {
                default: abs = 0; break; // cloth etc
                case ArmorLevel.Leather: abs = 10; break;
                case ArmorLevel.Studded: abs = 19; break;
                case ArmorLevel.Chain: abs = 27; break;
                case ArmorLevel.Plate: abs = 34; break;
            }


            //   eaf += BaseBuffBonusCategory[(int)eProperty.ArmorFactor]; // base buff before cap
            int eafcap = (int)(10 * level * (1 + abs * 0.01));
            if (eaf > eafcap)
            {
                eaf = eafcap;
                OwnerPlayer.Say($"Calling af to {eafcap}");
            }

            OwnerPlayer.Say($"AF cap for {level} is {eaf}");

            if (true)
            {
                if (bestLevel == ArmorLevel.Cloth)
                {
                    return level * 6;
                }
                return level * 6 * 2;
                /*
                switch (bestLevel)
                {
                    case ArmorLevel.Cloth:
                        return level;
                    case ArmorLevel.Leather:
                        abs = 10;
                        break;
                    case ArmorLevel.Studded:
                        abs = 19;
                        break;
                    case ArmorLevel.Chain:
                        abs = 27;
                        break;
                    case ArmorLevel.Plate:
                        abs = 34;
                        break;
                }*/
            }

            return eaf;
        }
    }
}
