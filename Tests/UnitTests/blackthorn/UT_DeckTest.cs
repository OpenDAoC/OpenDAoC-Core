using DOL.Database;
using DOL.GS;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using DOL.GS.Utils;
using DOL.Language;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using System;
using System.Linq;
using Tests.UnitTests;

namespace Blackthorn.Unit
{
    [TestFixture]
    class UT_DeckTest
    {
        [OneTimeSetUp]
        public void SetUpFakeServer()
        {
            LanguageMgr.LoadTestDouble(new FakeLanguageMgr());
        }

        [Test]
        public void TestDeck()
        {
            PlayerDeck deck = new PlayerDeck();
            int sequenceCount = 0;
            int missChance = 20;

            int twoInARow = 0;
            int threeInARow = 0;

            for (int i = 0; i < deck._cards.Count; i++)
            {
                //int deckNumber = deck._cards.ElementAt(i);

                int deckNumber = (int)Math.Floor(Util.CryptoNextDouble() * 100);
                if (missChance > deckNumber)
                {
                    sequenceCount++;
                    if (sequenceCount == 2)
                    {
                        twoInARow += 1;
                    }
                    if (sequenceCount == 3)
                    {
                        threeInARow += 1;
                    }
                } else
                {
                    sequenceCount = 0;
                }
                Console.WriteLine($"Card {i} = {deckNumber}");

            }
            Console.WriteLine($"twoInARow {twoInARow}");
            Console.WriteLine($"threeInARow {threeInARow}");
        }
    }
}
