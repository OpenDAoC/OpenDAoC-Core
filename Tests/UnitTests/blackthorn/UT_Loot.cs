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
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using Tests.UnitTests;

namespace Blackthorn.Unit
{
    [TestFixture]
    class UT_Loot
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
        public void TestLoot()
        {
            Dictionary<string, double> drops = new Dictionary<string, double>()
            {
                { "sword", 10 },
                { "axe", 8 },
                { "hammer", 6 },
                { "shield", 5 },
                { "cookie", 3 },
            };
            double mult = 0.75;

            double baseChance = drops.FirstOrDefault().Value;
            int added = 0;
            foreach (var drop in drops.Skip(1))
            {
                double add = drop.Value;
                for (int i = 0; i < added + 1; i++)
                {
                    Console.WriteLine($"Multiplied baseChance {drop.Value}");
                    add *= mult;
                }
                added += 1;
                baseChance += add;
            }
            Console.WriteLine($"Final baseChance is {baseChance}");


        }
    }
}
