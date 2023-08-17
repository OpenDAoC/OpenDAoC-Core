using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Language;
using log4net.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public class Blackthorn_BGBolsterECSEffect : ECSGameAbilityEffect
    {
        public Blackthorn_BGBolsterECSEffect(ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            EffectType = eEffect.BGBolster;
            EffectService.RequestStartEffect(this);
        }


        public override ushort Icon { get { return 480; } }
        public override string Name { get { return LanguageMgr.GetTranslation(OwnerPlayer.Client, "Thidranki Bolster"); } }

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

        List<eProperty> toaProperties = new List<eProperty>()
        {
            eProperty.SpellDamage,
            eProperty.RangedDamage,
          //  eProperty.MeleeDamage,
            eProperty.HealingEffectiveness,
            eProperty.BuffEffectiveness
        };


        Dictionary<eProperty, int> givenBonuses = new Dictionary<eProperty, int>();

        public void AddGivenBonus(eProperty property, int amount)
        {
            if (givenBonuses.ContainsKey(property))
            {
                givenBonuses[property] += amount;
            }
            else
            {
                givenBonuses.Add(property, amount);
            }
        }
        int toaMult = 12;


        public override void OnStartEffect()
        {
            givenBonuses.Clear();
            if (OwnerPlayer != null)
            {
                // "You go into a berserker frenzy!"
                OwnerPlayer.Out.SendMessage("dood we need a msg for this! bolstttttering", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                // "{0} goes into a berserker frenzy!"
                Message.SystemToArea(OwnerPlayer, "boioooolster", eChatType.CT_System, OwnerPlayer);

                OwnerPlayer.Emote(eEmote.Drink);




                int maxItemBonus = (int)(GamePlayer.BOLSTER_LEVEL * 1.5);
                int currentItemBonus = (int)(OwnerPlayer.Level * 1.5);
                int toGive = maxItemBonus - currentItemBonus;

                OwnerPlayer.Say("Woah " + toGive);
                foreach (eProperty property in statProperties)
                {
                    OwnerPlayer.AbilityBonus[(int)property] += toGive;
                    AddGivenBonus(property, toGive);
                }
                int toaToGive = (GamePlayer.BOLSTER_LEVEL - OwnerPlayer.Level) * toaMult;
                OwnerPlayer.Say("Woah +" + toaToGive + "% spell dmg");
                foreach (eProperty property in toaProperties)
                {
                    OwnerPlayer.AbilityBonus[(int)property] += toaToGive;
                    AddGivenBonus(property, toaToGive);
                }

                AddGivenBonus(eProperty.SpellDuration, (toaToGive / 2));

                int prim = 0;
                for (int i = OwnerPlayer.LevelToUse; i > Math.Max((int)OwnerPlayer.Level, (int)5); i--)
                {
                    if (OwnerPlayer.CharacterClass.PrimaryStat != eStat.UNDEFINED)
                    {
                        OwnerPlayer.AbilityBonus[(int)OwnerPlayer.CharacterClass.PrimaryStat] += 1;
                        AddGivenBonus((eProperty)OwnerPlayer.CharacterClass.PrimaryStat, 1);
                        prim += 1;
                    }
                    if (OwnerPlayer.CharacterClass.SecondaryStat != eStat.UNDEFINED && ((i - 6) % 2 == 0))
                    {
                        OwnerPlayer.AbilityBonus[(int)OwnerPlayer.CharacterClass.SecondaryStat] += 1;
                        AddGivenBonus((eProperty)OwnerPlayer.CharacterClass.SecondaryStat, 1);
                    }
                    if (OwnerPlayer.CharacterClass.TertiaryStat != eStat.UNDEFINED && ((i - 6) % 3 == 0))
                    {
                        OwnerPlayer.AbilityBonus[(int)OwnerPlayer.CharacterClass.TertiaryStat] += 1;
                        AddGivenBonus((eProperty)OwnerPlayer.CharacterClass.TertiaryStat, 1);
                    }
                }
                OwnerPlayer.Say($"Received +{prim} {OwnerPlayer.CharacterClass.PrimaryStat}");



                /*
                int afBuff = (OwnerPlayer.LevelToUse - OwnerPlayer.Level) * 6;

                OwnerPlayer.BuffBonusCategory4[(int)eProperty.ArmorFactor] += afBuff;
                AddGivenBonus(eProperty.ArmorFactor, afBuff);
                OwnerPlayer.Say($"aff buff +{afBuff}");*/

                int afBuff = GetLevelAFCap(OwnerPlayer, OwnerPlayer.LevelToUse) - GetLevelAFCap(OwnerPlayer, OwnerPlayer.Level);
                OwnerPlayer.BuffBonusCategory4[(int)eProperty.ArmorFactor] += afBuff;
                OwnerPlayer.Say($"Gained {afBuff} AF");
                AddGivenBonus(eProperty.ArmorFactor, afBuff);



                OwnerPlayer.Out.SendUpdatePlayer();


            }
        }

        public override void OnStopEffect()
        {
            foreach (var kvp in givenBonuses)
            {
                OwnerPlayer.AbilityBonus[(int)kvp.Key] -= kvp.Value;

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

            OwnerPlayer.Out.SendUpdatePlayer();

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

                    Console.WriteLine($"Slot {slot} {af}");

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

            player.Say($"AF: for {level} it was {eaf} before cap");

            //   eaf += BaseBuffBonusCategory[(int)eProperty.ArmorFactor]; // base buff before cap
            int eafcap = (int)(10 * level * (1 + abs * 0.01));
            if (eaf > eafcap)
                eaf = eafcap;

            player.Say($"AF: for level {level} its {eaf}");
            return eaf;
        }
    }
}