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
using System.Numerics;
using System.Threading;
using Tests.UnitTests;

namespace Blackthorn.Unit
{
    [TestFixture]
    class UT_SalvageTest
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
        }

        [Test]
        public void TestSalvageReturn()
        {
            var salvager = CreatePlayerWithLevel(5);
            salvager.Realm = eRealm.Hibernia;

            for (int i = 1; i <= 10; i++)
            {
                DbInventoryItem item = new DbInventoryItem()
                {
                    Level = i * 5,
                    Object_Type = (int)eObjectType.Chain
                };
                int craftSkill = item.Level * 20;
                salvager.ChangeCraftingSkill(eCraftingSkill.MetalWorking, craftSkill);

                SalvageCalculator calculator = new SalvageCalculator();
                var salvageReturn = calculator.GetSalvage(salvager, item);


                int tier = Math.Min(9, item.Level / 5);
                ClassicAssert.AreEqual(tier, salvageReturn.Tier);
            }

        }
        [Test]
        public void SalvageReturnDefaultsToCraftSkill()
        {
            var salvager = CreatePlayerWithLevel(5);
            salvager.Realm = eRealm.Hibernia;


            DbInventoryItem item = new DbInventoryItem()
            {
                Level = 7,
                Object_Type = (int)eObjectType.Chain
            };
            int craftSkillValue = 1;

            salvager.ChangeCraftingSkill(eCraftingSkill.MetalWorking, craftSkillValue);

            SalvageCalculator calculator = new SalvageCalculator();
            var salvageReturn = calculator.GetSalvage(salvager, item);


            //Should be set to 1, as the player has 1 Metalworking (tier 0)
            ClassicAssert.AreEqual(0, salvageReturn.Tier);




            item = new DbInventoryItem()
            {
                Level = 45,
                Object_Type = (int)eObjectType.Chain
            };

            salvager.ChangeCraftingSkill(eCraftingSkill.MetalWorking, craftSkillValue);

            calculator = new SalvageCalculator();
            salvageReturn = calculator.GetSalvage(salvager, item);


            //Should be set to 1, as the player has 1 Metalworking (tier 0)
            ClassicAssert.AreEqual(0, salvageReturn.Tier);

        }
        [Test]
        public void TrashlootTest()
        {
            var salvager = CreatePlayerWithLevel(5);
            salvager.Realm = eRealm.Hibernia;


            DbInventoryItem item = new DbInventoryItem()
            {
                Id_nb = "dbe_727928",
                Level = 40,
            };
            int craftSkillValue = 1;

            salvager.ChangeCraftingSkill(eCraftingSkill.ClothWorking, craftSkillValue);

            TrashLootSalvageCalculator calculator = new TrashLootSalvageCalculator();
            var salvageReturn = calculator.GetSalvage(salvager, item);
            //Should be set to 0, as the player has 1 Metalworking (tier 0)
            ClassicAssert.AreEqual(0, salvageReturn.Tier);
            ClassicAssert.AreEqual("woolen cloth squares", salvageReturn.Material);

            Console.WriteLine(" ");
            Console.WriteLine(" ");
            //test2
            item = new DbInventoryItem()
            {
                Id_nb = "dbe_727928",
                Level = 40,
            };
            craftSkillValue = 500; //0 = 0, 100 = 1, 200 = 2, 300 = 3, 400 = 4, 500 = 5

            bool addedCraft = salvager.ChangeCraftingSkill(eCraftingSkill.ClothWorking, craftSkillValue);
            calculator = new TrashLootSalvageCalculator();
            salvageReturn = calculator.GetSalvage(salvager, item);
            //Should be set to 5, as the player has 500 Metalworking (tier 5)
            ClassicAssert.AreEqual(5, salvageReturn.Tier);
            ClassicAssert.AreEqual("sylvan cloth squares", salvageReturn.Material);

            Console.WriteLine(" ");
            Console.WriteLine(" ");
            /*
            //test3
            item = new DbInventoryItem()
            {
                Id_nb = "dbe_727928",
                Level = 40,
            };
            craftSkillValue = 1000; //0 = 0, 100 = 1, 200 = 2, 300 = 3, 400 = 4, 500 = 5

            salvager.ChangeCraftingSkill(eCraftingSkill.ClothWorking, craftSkillValue);

            calculator = new TrashLootSalvageCalculator();
            salvageReturn = calculator.GetSalvage(salvager, item);
            //Should be set to 9, as the player has max Metalworking (tier 9)
            Assert.AreEqual(9, salvageReturn.Tier);
            Assert.AreEqual("silksteel cloth squares", salvageReturn.Material);



            Console.WriteLine(" ");
            Console.WriteLine(" ");
            //test3
            item = new DbInventoryItem()
            {
                Id_nb = "dbe_727928",
                Level = 40,
            };
            craftSkillValue = 1000; //0 = 0, 100 = 1, 200 = 2, 300 = 3, 400 = 4, 500 = 5

            salvager.ChangeCraftingSkill(eCraftingSkill.ClothWorking, craftSkillValue);

            calculator = new TrashLootSalvageCalculator();
            salvageReturn = calculator.GetSalvage(salvager, item);
            //Should be set to 9, as the player has max Metalworking (tier 9)
            Assert.AreEqual(9, salvageReturn.Tier);
            Assert.AreEqual("silksteel cloth squares", salvageReturn.Material);
            */

        }
        FakeNPC CreateNPCWithLevel(byte level)
        {
            var caster = new FakeNPC();
            caster.Level = level;
            caster.CurrentRegionID = 238;
            caster.AutoSetStats();
            return caster;
        }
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
