using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Language;
using log4net.Core;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public class DownLevelECSEffect : ECSGameAbilityEffect
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public DownLevelECSEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            EffectType = eEffect.DownLevel;
        }

        
        public override List<string> DelveInfo()
        {
            if (OwnerPlayer == null)
            {
                return null;
            }
            var lis = new List<string>()
            {
                $"Use /downlevel stop to end this effect and return to your normal level\n\n",
                $"Your level has been temporarily scaled down to Level {OwnerPlayer?.BolsterLevel} from Level {OwnerPlayer.Level}\n",
                $"Stats Lost:"
            };
            foreach (var kvp in givenAbilityBonuses)
            {
                if (kvp.Value == 0) continue;
                lis.Add($"{Math.Abs(kvp.Value)} {SkillBase.GetPropertyName(kvp.Key)}");
            }
            return lis;
        }
        
        public override ushort Icon { get { return 2045; } }
        public override string Name { get { return $"Level adjusted to {OwnerPlayer?.DownLevelTo}"; } }

        public override bool HasPositiveEffect { get { return true; } }

        public override bool CanBePlayerCanceled => false;

        List<eProperty> statProperties = new List<eProperty>()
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


        Dictionary<eProperty, int> givenAbilityBonuses = new Dictionary<eProperty, int>();
        Dictionary<eProperty, int> givenBuffBonus4Bonuses = new Dictionary<eProperty, int>();

        // Per-line "grace period" so a spell line's downgrade cap never regresses purely from leveling
        // up without retraining -- see DownLevelSpellMappingPolicy.ApplyHighWaterMark. Reset whenever
        // the effect freshly (re)activates so a new downlevel session reflects current reality.
        private readonly Dictionary<string, int> _maxSpellLevelHighWaterMarks = new();

        public void AddGivenAbilityBonus(eProperty property, int amount)
        {
            if (givenAbilityBonuses.ContainsKey(property))
            {
                givenAbilityBonuses[property] += amount;
            }
            else
            {
                givenAbilityBonuses.Add(property, amount);
            }
        }
        public void AddGivenBuffBonus4Bonus(eProperty property, int amount)
        {
            if (givenBuffBonus4Bonuses.ContainsKey(property))
            {
                givenBuffBonus4Bonuses[property] += amount;
            }
            else
            {
                givenBuffBonus4Bonuses.Add(property, amount);
            }
        }
        public override void OnStartEffect()
        {
            if (OwnerPlayer.CurrentRegionID == OldThidranki.RegionId)
            {
                OwnerPlayer.DownLevelTo = 0;
                return;
            }
            if (OwnerPlayer.DownLevelTo <= 0)
            {
                OwnerPlayer.Out.SendMessage($"OnStartEffect: Something went wrong", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            if (OwnerPlayer != null)
            {
                OwnerPlayer.Out.SendMessage($"Your stats and abilities have been downgraded to a level lower than your own. Use /downlevel stop when out of combat to end the effect.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                if (OwnerPlayer is BTPlayer btp)
                {
                    btp.CleanupPreBolsterEffects();
                }

                // Cancel buff barrels and item charge buffs that count against the 2-of cap
                OwnerPlayer.CancelBolsterSensitiveBuffs();

                // Release any active pets when downlevel starts to prevent exploits
                if (OwnerPlayer?.ControlledBrain != null)
                {
                    OwnerPlayer.Out.SendMessage("Your summoned creature fades away as your power diminishes.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    OwnerPlayer.CommandNpcRelease(true);
                }

                givenAbilityBonuses.Clear();
                givenBuffBonus4Bonuses.Clear();
                _maxSpellLevelHighWaterMarks.Clear();
                ApplyDownLevelBonuses();
                RecalculatePoolScaledRealmAbilities();

                OwnerPlayer.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Stats | EffectHelper.PlayerUpdate.Encumbrance | EffectHelper.PlayerUpdate.Resists);
                OwnerPlayer.Out.SendCharResistsUpdate();
                OwnerPlayer.Out.SendUpdatePlayer();
                OwnerPlayer.Out.SendUpdatePlayerSkills(true);
                RefreshPlayerDisplayLevels();
            }
        }

        /// <summary>
        /// Recalculates spell downgrades and stat penalties in place, without stopping/restarting the effect.
        /// Called when the player levels up while downlevel is active (mirrors how bolster refreshes),
        /// since stopping and restarting the effect races with the deferred OnStopEffect/OnStartEffect
        /// callbacks and can leave DownLevelTo zeroed out until the player relogs.
        /// </summary>
        public void RecalculateBonuses(bool resetSpellHighWaterMarks = false)
        {
            if (OwnerPlayer == null || OwnerPlayer.DownLevelTo <= 0)
                return;

            if (resetSpellHighWaterMarks)
                _maxSpellLevelHighWaterMarks.Clear();

            RemoveAllGivenBonuses();
            ApplyDownLevelBonuses();
            RecalculatePoolScaledRealmAbilities();

            OwnerPlayer.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Icons | EffectHelper.PlayerUpdate.Stats | EffectHelper.PlayerUpdate.Encumbrance | EffectHelper.PlayerUpdate.Resists);
            OwnerPlayer.Out.SendCharResistsUpdate();
            OwnerPlayer.Out.SendUpdatePlayer();
            OwnerPlayer.Out.SendUpdatePlayerSkills(true);
            OwnerPlayer.PlayerObjectCache.Clear();
            RefreshPlayerDisplayLevels();
        }

        private void RefreshPlayerDisplayLevels()
        {
            // Movement/health updates do not carry NPC levels. Resend the translated
            // level for visible mobs whenever downlevel starts, changes, or stops.
            foreach (GameNPC npc in OwnerPlayer.GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (npc.ObjectState == GameObject.eObjectState.Active && npc.IsVisibleTo(OwnerPlayer))
                    OwnerPlayer.Out.SendLivingDataUpdate(npc, false);
            }

            if (OwnerPlayer is not BTPlayer player)
                return;

            player.RefreshNearbyPlayerDisplayLevels();
            player.RefreshPlayerDisplayLevelForNearbyPlayers();
        }

        private void RecalculatePoolScaledRealmAbilities()
        {
            OwnerPlayer.GetAbility<RealmAbilities.AtlasOF_SerenityAbility>()?.RecalculateBonus(force: true);
            OwnerPlayer.GetAbility<RealmAbilities.AtlasOF_Regeneration>()?.RecalculateBonus(force: true);
        }

        private void RemoveAllGivenBonuses()
        {
            foreach (var kvp in givenAbilityBonuses)
            {
                OwnerPlayer.BlackthornCategory[kvp.Key] -= kvp.Value;
            }
            givenAbilityBonuses.Clear();

            foreach (var kvp in givenBuffBonus4Bonuses)
            {
                OwnerPlayer.BlackthornCategory[kvp.Key] -= kvp.Value;
            }
            givenBuffBonus4Bonuses.Clear();
        }

        private void ApplyDownLevelBonuses()
        {
            ConcurrentDictionary<int, Spell> spellMapping = new ConcurrentDictionary<int, Spell>();

            foreach (var spellLine in OwnerPlayer.GetSpellLines())
            {
                double mult = DownLevelSpellMappingPolicy.GetSpecLineMultiplier(spellLine.IsBaseLine, spellLine.Level, OwnerPlayer.Level);
                int naturalMaxSpellLevel = DownLevelSpellMappingPolicy.GetMaxSpellLevel(mult, OwnerPlayer.DownLevelTo);

                int? previousHighWaterMark = _maxSpellLevelHighWaterMarks.TryGetValue(spellLine.KeyName, out int mark) ? mark : null;
                int maxSpellLevel = DownLevelSpellMappingPolicy.ApplyHighWaterMark(naturalMaxSpellLevel, previousHighWaterMark);
                _maxSpellLevelHighWaterMarks[spellLine.KeyName] = maxSpellLevel;

                List<Spell> allSpells = SkillBase.GetSpellList(spellLine.KeyName);
                foreach (var kvp in DownLevelSpellMappingPolicy.BuildSpellMapping(allSpells, spellLine.Level, maxSpellLevel))
                {
                    spellMapping.TryAdd(kvp.Key, kvp.Value);
                }

                // Per-line diagnostics: lets us tell, after the fact, whether a spell that ends up
                // unmapped (and therefore blocked from casting) genuinely has no tier at or below
                // maxSpellLevel, versus its line being excluded/miscalculated for some other reason.
                if (log.IsInfoEnabled && allSpells.Count > 0)
                {
                    List<int> tierLevels = allSpells.Select(s => s.Level).Distinct().OrderBy(l => l).ToList();
                    log.Info($"[DownLevel] {OwnerPlayer.Name}: line '{spellLine.KeyName}' (baseline={spellLine.IsBaseLine}, specLevel={spellLine.Level}, " +
                             $"playerLevel={OwnerPlayer.Level}, downLevelTo={OwnerPlayer.DownLevelTo}) mult={mult:F3} naturalMaxSpellLevel={naturalMaxSpellLevel} " +
                             $"maxSpellLevel={maxSpellLevel} (grace={maxSpellLevel != naturalMaxSpellLevel}) tiers=[{string.Join(",", tierLevels)}]");
                }
            }
            OwnerPlayer.BolsterSpellMap = spellMapping;

            List<eProperty> classStats = new List<eProperty>()
            {
                (eProperty)OwnerPlayer.CharacterClass.PrimaryStat,
                (eProperty)OwnerPlayer.CharacterClass.SecondaryStat,
                (eProperty)OwnerPlayer.CharacterClass.TertiaryStat,
                eProperty.Constitution
            };

            double bolsterLevel = (double)OwnerPlayer.BolsterLevel;
            foreach (eProperty property in statProperties)
            {
                int maxItemBonus = (int)((double)bolsterLevel * 1.5);

                int currentItemBonus = (int)((double)OwnerPlayer.ItemBonus[property]);
                if (currentItemBonus >= OwnerPlayer.Level * 1.5) currentItemBonus = (int)(OwnerPlayer.Level * 1.5);

                double currentPercentage = (double)currentItemBonus / (double)(OwnerPlayer.Level * 1.5);
                if (classStats.Contains(property) && currentPercentage < 0.3)
                {
                    currentPercentage = 0.3;
                }

                int targetItemBonus = (int)(currentPercentage * maxItemBonus);

                int toGive = (targetItemBonus - currentItemBonus);
                OwnerPlayer.BlackthornCategory[property] += toGive;
                AddGivenAbilityBonus(property, toGive);
            }

            for (int i = Math.Max((int)OwnerPlayer.LevelToUse, (int)5); i <  OwnerPlayer.Level; i++)
            {
                if (OwnerPlayer.CharacterClass.PrimaryStat != eStat.UNDEFINED)
                {
                    OwnerPlayer.BlackthornCategory[(eProperty) OwnerPlayer.CharacterClass.PrimaryStat] -= 1;
                    AddGivenAbilityBonus((eProperty)OwnerPlayer.CharacterClass.PrimaryStat, -1);
                }
                if (OwnerPlayer.CharacterClass.SecondaryStat != eStat.UNDEFINED && ((i - 6) % 2 == 0))
                {
                    OwnerPlayer.BlackthornCategory[(eProperty) OwnerPlayer.CharacterClass.SecondaryStat] -= 1;
                    AddGivenAbilityBonus((eProperty)OwnerPlayer.CharacterClass.SecondaryStat, -1);
                }
                if (OwnerPlayer.CharacterClass.TertiaryStat != eStat.UNDEFINED && ((i - 6) % 3 == 0))
                {
                    OwnerPlayer.BlackthornCategory[(eProperty) OwnerPlayer.CharacterClass.TertiaryStat] -= 1;
                    AddGivenAbilityBonus((eProperty)OwnerPlayer.CharacterClass.TertiaryStat, -1);
                }
            }
        }

        public override void OnStopEffect()
        {
            OwnerPlayer.DownLevelTo = 0;

            // Cancel buff barrels and item charge buffs when downlevel ends
            OwnerPlayer.CancelBolsterSensitiveBuffs();

            RemoveAllGivenBonuses();
            RecalculatePoolScaledRealmAbilities();

            OwnerPlayer.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Stats | EffectHelper.PlayerUpdate.Encumbrance | EffectHelper.PlayerUpdate.Resists);
            OwnerPlayer.Out.SendCharResistsUpdate();
            OwnerPlayer.Out.SendUpdatePlayer();
            OwnerPlayer.Out.SendUpdatePlayerSkills(true);
            OwnerPlayer.PlayerObjectCache.Clear();
            RefreshPlayerDisplayLevels();
            OwnerPlayer.Out.SendMessage($"Your level has been restored to {OwnerPlayer.Level}. Your stats and abilities have returned to normal.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            // Restart regeneration timers (health/power/endurance).
            if (OwnerPlayer.IsAlive)
            {
                OwnerPlayer.StartHealthRegeneration();
                OwnerPlayer.StartPowerRegeneration();
                OwnerPlayer.StartEnduranceRegeneration();
            }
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
                eaf = eafcap;

            return eaf;
        }
    }
}
