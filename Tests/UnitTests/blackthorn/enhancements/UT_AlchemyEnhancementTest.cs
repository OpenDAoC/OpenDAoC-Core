using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PlayerClass;
using DOL.GS.SalvageCalc;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using DOL.Language;
using DOL.Tests.Unit.Gameserver;
using log4net.Core;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using Tests.UnitTests;

namespace Blackthorn.Unit
{
    [TestFixture]
    class UT_AlchemyEnhancementTest
    {
        [OneTimeSetUp]
        public void SetUpFakeServer()
        {
            FakeServer.Load();
            LanguageMgr.LoadTestDouble(new FakeLanguageMgr());
            GameLiving.LoadCalculators();
            Properties.PVP_SPELL_DAMAGE = 1;
            SalvageCalculator.Init();
            CraftingMgr.Init();

            ClassicAssert.IsTrue(System.IO.File.Exists("D:\\Projects\\C#\\blackthorn-core\\Debug\\existingEnhancementSpells.json"));
            Alchemy.EnhancementSpells = Newtonsoft.Json.JsonConvert.DeserializeObject<List<DbSpell>>(System.IO.File.ReadAllText("D:\\Projects\\C#\\blackthorn-core\\Debug\\existingEnhancementSpells.json"));
            Console.WriteLine($"Loaded {Alchemy.EnhancementSpells} enhancement spells");

        }
        /*
        [Test]
        public void BasicSuccess()
        {
            var player = CreatePlayerWithLevel(50);
            player.Realm = eRealm.Hibernia;
            player.ChangeCraftingSkill(eCraftingSkill.HerbalCrafting, 1);
            player.ChangeCraftingSkill(eCraftingSkill.Alchemy, 1000);
            player.CraftingPrimarySkill = eCraftingSkill.Alchemy;


            DbInventoryItem weapon = new DbInventoryItem()
            {
                Level = 50,
                Object_Type = (int)eObjectType.Scythe,
                Item_Type = (int)eInventorySlot.TwoHandWeapon,
            };
            player.TradeWindow = new SelfCraftWindow(player, weapon);
            player.TradeWindow.AddItemToTrade(new DbInventoryItem()
            {
                Id_nb = "arcanite_metal_bars",
                Count = 30
            });


            Alchemy alchemy = new Alchemy();
            AlchemyEnhancementResult result = alchemy.HandleEnhancement(player);
            Assert.IsNotNull(result);
            if (result != null)
            {
                Console.WriteLine($"Error: {result.Error}");
                if (result.Proc.Value > 0) {
                    Console.WriteLine($"Proc {result.Proc.Type} value: {result.Proc.Value}");
                }
                if (result.Proc.Damage > 0)
                {
                    Console.WriteLine($"Proc {result.Proc.Type} damage: {result.Proc.Damage}");
                }
                Assert.AreEqual(0, result.TierDifference);
            }
        }
        [Test]
        public void LowLevelSuccess()
        {
            var player = CreatePlayerWithLevel(2);
            player.Realm = eRealm.Hibernia;
            player.ChangeCraftingSkill(eCraftingSkill.HerbalCrafting, 1);
            player.ChangeCraftingSkill(eCraftingSkill.Alchemy, 1);
            player.CraftingPrimarySkill = eCraftingSkill.Alchemy;


            DbInventoryItem weapon = new DbInventoryItem()
            {
                Level = 3,
                Object_Type = (int)eObjectType.Scythe,
                Item_Type = (int)eInventorySlot.TwoHandWeapon,
            };
            player.TradeWindow = new SelfCraftWindow(player, weapon);
            player.TradeWindow.AddItemToTrade(new DbInventoryItem()
            {
                Id_nb = "copper_metal_bars",
                Count = 30
            });


            Alchemy alchemy = new Alchemy();
            AlchemyEnhancementResult result = alchemy.HandleEnhancement(player);
            Assert.IsNotNull(result);
            if (result != null)
            {
                Console.WriteLine($"Error: {result.Error}");
                if (result.Proc.Value > 0)
                {
                    Console.WriteLine($"Proc {result.Proc.Type} value: {result.Proc.Value}");
                }
                if (result.Proc.Damage > 0)
                {
                    Console.WriteLine($"Proc {result.Proc.Type} damage: {result.Proc.Damage}");
                }
                Assert.AreEqual(0, result.TierDifference);
            }
        }*/
        FakePlayer CreatePlayerWithLevel(byte level)
        {
            var caster = new FakePlayer();
            caster.modifiedSpecLevel = level;
            caster.Realm = eRealm.Albion;
            caster.Level = level;
            caster.bolstered = true;
            caster.CurrentRegionID = 238;
            caster.fakeCharacterClass = new ClassWizard();


            foreach (eProperty property in Enum.GetValues(typeof(eProperty)))
            {
                if (property >= eProperty.Stat_First && property <= eProperty.Stat_Last)
                {
                    caster.ItemBonus[property] = 200;
                }
                if (property >= eProperty.Resist_First && property <= eProperty.Resist_Last)
                {
                    caster.ItemBonus[property] = 30;
                }

            }
            foreach (eStat stat in Enum.GetValues(typeof(eStat)))
            {
                if (caster.baseStats.ContainsKey(stat)) continue;
                caster.baseStats.Add(stat, 75);

            }
            if (level > 5)
            {
                bool statsChanged = false;
                for (int i = level; i > Math.Max(1, 5); i--)
                {
                    if (caster.CharacterClass.PrimaryStat != eStat.UNDEFINED)
                    {
                        caster.ChangeBaseStat(caster.CharacterClass.PrimaryStat, 1);
                        statsChanged = true;
                    }
                    if (caster.CharacterClass.SecondaryStat != eStat.UNDEFINED && ((i - 6) % 2 == 0))
                    { // base level to start adding stats is 6
                        caster.ChangeBaseStat(caster.CharacterClass.SecondaryStat, 1);
                        statsChanged = true;
                    }
                    if (caster.CharacterClass.TertiaryStat != eStat.UNDEFINED && ((i - 6) % 3 == 0))
                    { // base level to start adding stats is 6
                        caster.ChangeBaseStat(caster.CharacterClass.TertiaryStat, 1);
                        statsChanged = true;
                    }
                }
            }
            return caster;
        }
    }
}
