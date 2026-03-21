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
        public bool IsPvEAutoGroupEffect { get; private set; }

        public DownLevelECSEffect(in ECSGameEffectInitParams initParams, bool isPvEAutoGroupEffect = false)
            : base(initParams)
        {
            EffectType = eEffect.DownLevel;
            IsPvEAutoGroupEffect = isPvEAutoGroupEffect;
        }

        
        public override List<string> DelveInfo()
        {
            if (OwnerPlayer == null)
            {
                return null;
            }
            var lis = new List<string>()
            {
                $"Cancel this effect at any time to return to your normal level\n\n",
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
        public override string Name { get { return LanguageMgr.GetTranslation(OwnerPlayer.Client, "Level Reduced"); } }

        public override bool HasPositiveEffect { get { return true; } }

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
            if (OwnerPlayer.CurrentRegionID == 238) return;
            if (OwnerPlayer.DownLevelTo <= 0)
            {
                OwnerPlayer.Out.SendMessage($"OnStartEffect: Something went wrong", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            givenAbilityBonuses.Clear();
            givenBuffBonus4Bonuses.Clear();
            if (OwnerPlayer != null)
            {

                System.Diagnostics.Debug.WriteLine($"Starting bolster");
                OwnerPlayer.Out.SendMessage($"Your stats and abilities have been downgraded to a level lower than your own. You can cancel the effect at any time.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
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

                ConcurrentDictionary<int, Spell> spellMapping = new ConcurrentDictionary<int, Spell>();

                foreach (var spellLine in OwnerPlayer.GetSpellLines()) 
                {
                    double mult = 0;
                    if (spellLine.IsBaseLine)
                    {
                        mult = 1;
                    } else
                    {
                        mult = (double)((double)spellLine.Level / (double)OwnerPlayer.Level);
                        //mult = (double)(spellLine.Level / OwnerPlayer.Level);
                    }

                    double maxSpellLevel = mult * OwnerPlayer.DownLevelTo;


                    List<Spell> allSpells = SkillBase.GetSpellList(spellLine.KeyName).ToList();
                    List<Spell> availableSpells = allSpells.Where(a => a.Level <= Math.Floor(maxSpellLevel)).ToList();
                    List<Spell> currentSpells = allSpells.Where(a => a.Level <= spellLine.Level).ToList();

                 
                    var currentSpellGrps = currentSpells.GroupBy(item => new { item.SpellType, item.Target, item.Group, item.IsAoE, item.IsInstantCast, item.HasSubSpell });
                    var availableSpellGrps = availableSpells.GroupBy(item => new { item.SpellType, item.Target, item.Group, item.IsAoE, item.IsInstantCast, item.HasSubSpell });
                    int index = 0;


                    //OwnerPlayer.Say($"{spellLine.KeyName} - Level {spellLine.Level} - {mult} - {OwnerPlayer.DownLevelTo} currentSpellGrps {currentSpellGrps.ToList().Count}, availableSpellGrps {availableSpellGrps.ToList().Count}  ");
                    foreach (var grp in availableSpellGrps)
                    {
                        var grpAvailableSpells = grp.ToList().OrderBy(a => a.Level).ToList();
                        var grpCurrentSpells = currentSpells.Where(a => a.SpellType == grp.Key.SpellType && a.Target == grp.Key.Target && a.Group == grp.Key.Group && a.IsAoE == grp.Key.IsAoE && a.IsInstantCast == grp.Key.IsInstantCast && a.HasSubSpell == grp.Key.HasSubSpell).ToList();

                        for (int i = 0; i < grpCurrentSpells.Count; i++)
                        {
                            var spell = grpCurrentSpells[i];
                            
                            //available = 5
                            //current = 3

                            //current 0 should become [2]
                            //current 1 should be [3]
                            //current 2 should become [4]
                            //Console.WriteLine("loop " + i + " " + grp.Key.SpellType + " grp: " + grp.Key.Group + "  -- grpAvailableSpells:" + grpAvailableSpells.ToList().Count + " available grpCurrentSpells:" + grpCurrentSpells.ToList().Count);
                            int sindex = (grpAvailableSpells.Count - grpCurrentSpells.Count) + i;
                            //Console.WriteLine($"Index {sindex} length {grpAvailableSpells.Count}");
                            if (sindex > grpAvailableSpells.Count)
                            {
                                //OwnerPlayer.Say($"{spell.Name} cant be downgraded {sindex}");
                                continue;
                            }
                            if (sindex < 0)
                            {

                                //OwnerPlayer.Say($"{spell.Name} stage 2 cant be downgraded {sindex}");
                                continue;
                            }
                            var upgradedSpell = grpAvailableSpells[(grpAvailableSpells.Count - grpCurrentSpells.Count) + i];
                            //OwnerPlayer.Say($"{spell.Name} downgraded to {upgradedSpell.Name}");
                            //var upgradedSpell = grpAvailableSpells[grpAvailableSpells.Count - (i + 1)];
                            spellMapping.TryAdd(spell.ID, upgradedSpell);
                        }
                        

                        index += 1;
                    }/*
                    for (int i = 0; i < currentSpellGrps.Count(); i++)
                    {
                        var currentGrp = currentSpellGrps[i];
                        var availableGrp = availableSpellGrps[i];

                    }*/
                }
                OwnerPlayer.BolsterSpellMap = spellMapping;



                //OwnerPlayer.Say($"Receiving {toGive} to stats");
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
                    //int currentItemBonus = (int)((double)OwnerPlayer.Level * 1.5);

                    
                    int currentItemBonus = (int)((double)OwnerPlayer.ItemBonus[property]);
                    if (currentItemBonus >= OwnerPlayer.Level * 1.5) currentItemBonus = (int)(OwnerPlayer.Level * 1.5);

                    double currentPercentage = (double)currentItemBonus / (double)(OwnerPlayer.Level * 1.5);
                    if (classStats.Contains(property) && currentPercentage < 0.3)
                    {
                        currentPercentage = 0.3;
                    } 

                    int targetItemBonus = (int)(currentPercentage * maxItemBonus);

                    int toGive = (targetItemBonus - currentItemBonus);
                    //OwnerPlayer.Say($"{SkillBase.GetPropertyName(property)}: currentItemBonus {currentItemBonus}, Currently got {currentPercentage}% , targetItemBonus: {targetItemBonus}");
                    //OwnerPlayer.Say($"Giving {toGive}");

                    //OwnerPlayer.Say($"Receiving {toGive} to {property} (bolstering to {OwnerPlayer.BolsterLevel})");
                    OwnerPlayer.BlackthornCategory[property] += toGive;
                    //OwnerPlayer.Out.SendMessage($"adding {toGive} {GlobalConstants.PropertyToName(property)}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    AddGivenAbilityBonus(property, toGive);
                }


                int prim = 0;
                for (int i = Math.Max((int)OwnerPlayer.LevelToUse, (int)5); i <  OwnerPlayer.Level; i++)
                {
                    if (OwnerPlayer.CharacterClass.PrimaryStat != eStat.UNDEFINED)
                    {
                        OwnerPlayer.BlackthornCategory[(eProperty) OwnerPlayer.CharacterClass.PrimaryStat] -= 1;
                        AddGivenAbilityBonus((eProperty)OwnerPlayer.CharacterClass.PrimaryStat, -1);
                        prim += 1;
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



                /*
                int afBuff = (OwnerPlayer.LevelToUse - OwnerPlayer.Level) * 6;

                OwnerPlayer.BuffBonusCategory4[(int)eProperty.ArmorFactor] += afBuff;
                AddGivenBonus(eProperty.ArmorFactor, afBuff);
                OwnerPlayer.Say($"aff buff +{afBuff}");*/

                /*
                int lvlToUse = OwnerPlayer.LevelToUse - 5;
                int afBuff = GetLevelAFCap(OwnerPlayer, lvlToUse) - GetLevelAFCap(OwnerPlayer, OwnerPlayer.Level);
                Console.WriteLine($"ahhh Giving {afBuff} AF");
                OwnerPlayer.BlackthornCategory[(int)eProperty.ArmorFactor] += afBuff;
                AddGivenBuffBonus4Bonus(eProperty.ArmorFactor, afBuff);*/

                if (!OwnerPlayer.InCombatInLast(1000 * 60 * 2))
                {
                    OwnerPlayer.Health = OwnerPlayer.MaxHealth;
                }
                OwnerPlayer.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Stats | EffectHelper.PlayerUpdate.Encumbrance | EffectHelper.PlayerUpdate.Resists);
                OwnerPlayer.Out.SendCharResistsUpdate();
                OwnerPlayer.Out.SendUpdatePlayer();
                OwnerPlayer.Out.SendUpdatePlayerSkills(true);



            }
        } 
        /*
        public override bool End(bool playerCanceled = false)
        {
            // Prevent players from canceling PvE autogroup downlevel effects
            if (playerCanceled && IsPvEAutoGroupEffect)
            {
                OwnerPlayer.Out.SendMessage("You cannot cancel this downlevel effect while in a PvE autogroup. Leave the group to restore your level.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            return base.End(playerCanceled);
        }
        */
        public override void OnStopEffect()
        {
            OwnerPlayer.DownLevelTo = 0;

            // Cancel buff barrels and item charge buffs when downlevel ends
            OwnerPlayer.CancelBolsterSensitiveBuffs();

            foreach (var kvp in givenAbilityBonuses)
            {
                //OwnerPlayer.Out.SendMessage($"REmoving {kvp.Value} {GlobalConstants.PropertyToName(kvp.Key)}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                OwnerPlayer.BlackthornCategory[kvp.Key] -= kvp.Value;
            }
            foreach (var kvp in givenBuffBonus4Bonuses)
            {
                //OwnerPlayer.Out.SendMessage($"REmoving buffbonus {kvp.Value} {GlobalConstants.PropertyToName(kvp.Key)}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                OwnerPlayer.BlackthornCategory[kvp.Key] -= kvp.Value;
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

            OwnerPlayer.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Stats | EffectHelper.PlayerUpdate.Encumbrance | EffectHelper.PlayerUpdate.Resists);
            OwnerPlayer.Out.SendCharResistsUpdate();
            OwnerPlayer.Out.SendUpdatePlayer();
            OwnerPlayer.Out.SendUpdatePlayerSkills(true);
            //     OwnerPlayer.DownLevelTo = 0; //need to set this to 0 so we don't refresh downlevel effects after a player ends them
            OwnerPlayer.PlayerObjectCache.Clear();
            OwnerPlayer.Out.SendMessage($"Your level has been restored to {OwnerPlayer.Level}. Your stats and abilities have returned to normal.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            // Restart regeneration timers (health/power/endurance)
            // When downlevel starts, setting Health = MaxHealth stops the regen timer
            // We need to restart it here, similar to the workaround used in OnLevelUp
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