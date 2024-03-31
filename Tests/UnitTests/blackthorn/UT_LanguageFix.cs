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
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Tests.UnitTests;

namespace Blackthorn.Unit
{
    [TestFixture]
    class UT_LanguageFix
    {
        [OneTimeSetUp]
        public void SetUpFakeServer()
        {
            FakeServer.Load();
            Properties.SERV_LANGUAGE = "EN";
            LanguageMgr.Init();
            GameLiving.LoadCalculators();
            Properties.PVP_SPELL_DAMAGE = 1;
            SalvageCalculator.Init();
            CraftingMgr.Init();
        }

        [Test]
        public void TestPerformanceBoost()
        {
            Stopwatch watch = new Stopwatch();
            watch.Start();

            List<Action> tasks = new List<Action>();
            for (int taskN = 1; taskN <= 100; taskN++)
            {
                Action action = () =>
                {
                    string msg = LanguageMgr.GetTranslation("EN", "SpellHandler.CastSpell.Msg.LivingCastsSpell", "Empty");
                    for (int i = 1; i <= 1000000; i++)
                    {
                    }
                };
                System.Threading.Thread.Sleep(5);
                tasks.Add(action);
            }
            Parallel.Invoke(tasks.ToArray());

            watch.Stop();
            Console.WriteLine($"took {watch.ElapsedMilliseconds}ms");
         //   Console.WriteLine(da);

        }
    }
}