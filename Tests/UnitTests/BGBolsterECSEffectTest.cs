/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.Database;
using DOL.Language;

namespace DOL.Tests.UnitTests
{
    /// <summary>
    /// Unit tests for the Blackthorn_BGBolsterECSEffect class
    /// </summary>
    [TestFixture]
    public class BGBolsterECSEffectTest
    {
        private GamePlayer _player;
        private ECSGameEffectInitParams _initParams;
        private Blackthorn_BGBolsterECSEffect _effect;
        private MockClient _client;

        /// <summary>
        /// Setup method that runs before each test
        /// </summary>
        [SetUp]
        public void Setup()
        {
            // Create a mock client for the player
            _client = new MockClient();
            
            // Create a player with a lower level than the bolster level
            _player = new GamePlayer(_client)
            {
                Level = 20,
                BolsterLevel = 35,
                CharacterClass = new CharacterClassMock()
            };
            
            // Setup ability bonuses and other player properties
            _player.AbilityBonus = new int[(int)eProperty.MaxProperty];
            _player.ItemBonus = new int[(int)eProperty.MaxProperty];
            _player.OtherBonus = new int[(int)eProperty.MaxProperty];
            _player.BuffBonusCategory4 = new int[(int)eProperty.MaxProperty];
            
            // Initialize the effect parameters
            _initParams = new ECSGameEffectInitParams(_player, 60000, 1);
            
            // Create the effect
            _effect = new Blackthorn_BGBolsterECSEffect(_initParams);
        }

        /// <summary>
        /// Cleanup method that runs after each test
        /// </summary>
        [TearDown]
        public void Teardown()
        {
            _effect = null;
            _player = null;
            _client = null;
        }

        /// <summary>
        /// Test that the effect has the correct properties
        /// </summary>
        [Test]
        public void Test_EffectProperties()
        {
            // Verify effect type
            ClassicAssert.AreEqual(eEffect.BGBolster, _effect.EffectType, "Effect should be of type BGBolster");
            
            // Verify icon
            ClassicAssert.AreEqual(2044, _effect.Icon, "Effect should have the correct icon");
            
            // Verify positive effect
            ClassicAssert.IsTrue(_effect.HasPositiveEffect, "Effect should be positive");
        }

        /// <summary>
        /// Test that the effect correctly applies ability bonuses
        /// </summary>
        [Test]
        public void Test_OnStartEffect_AppliesAbilityBonuses()
        {
            // Store initial ability bonus values
            var initialBonuses = new Dictionary<eProperty, int>();
            foreach (eProperty property in Enum.GetValues(typeof(eProperty)))
            {
                if (property >= eProperty.MaxProperty) continue;
                initialBonuses[property] = _player.AbilityBonus[(int)property];
            }
            
            // Start the effect
            _effect.OnStartEffect();
            
            // Verify that ability bonuses were applied
            bool anyBonusApplied = false;
            foreach (eProperty property in Enum.GetValues(typeof(eProperty)))
            {
                if (property >= eProperty.MaxProperty) continue;
                if (_player.AbilityBonus[(int)property] > initialBonuses[property])
                {
                    anyBonusApplied = true;
                    break;
                }
            }
            
            ClassicAssert.IsTrue(anyBonusApplied, "At least one ability bonus should be applied");
        }

        /// <summary>
        /// Test that the effect correctly handles spell upgrades
        /// </summary>
        [Test]
        public void Test_OnStartEffect_CreatesSpellMap()
        {
            // Setup some spell lines for the player
            var spellLines = new List<SpellLine>
            {
                new SpellLine("TestBaseLine", "Test Base Line", "TestBaseLineKeyName", true, true, false)
                {
                    Level = 20
                }
            };
            
            // Mock the GetSpellLines method
            _player.GetSpellLinesReturnValue = spellLines;
            
            // Start the effect
            _effect.OnStartEffect();
            
            // Verify that a spell map was created
            ClassicAssert.IsNotNull(_player.BolsterSpellMap, "Bolster spell map should be created");
        }

        /// <summary>
        /// Test that the effect correctly removes bonuses when stopped
        /// </summary>
        [Test]
        public void Test_OnStopEffect_RemovesBonuses()
        {
            // Apply some ability bonuses
            eProperty testProperty = eProperty.Strength;
            int bonusAmount = 10;
            
            _player.AbilityBonus[(int)testProperty] += bonusAmount;
            _effect.AddGivenAbilityBonus(testProperty, bonusAmount);
            
            // Store the ability bonus value
            int bonusBeforeStop = _player.AbilityBonus[(int)testProperty];
            
            // Stop the effect
            _effect.OnStopEffect();
            
            // Verify that the bonus was removed
            ClassicAssert.AreEqual(bonusBeforeStop - bonusAmount, _player.AbilityBonus[(int)testProperty], 
                "Ability bonus should be removed when effect stops");
        }

        /// <summary>
        /// Test that the DelveInfo method returns correct information
        /// </summary>
        [Test]
        public void Test_DelveInfo_ReturnsCorrectInfo()
        {
            // Apply a bonus so it shows up in DelveInfo
            _effect.AddGivenAbilityBonus(eProperty.Strength, 10);
            
            // Get the DelveInfo
            var delveInfo = _effect.DelveInfo();
            
            // Verify DelveInfo content
            ClassicAssert.IsNotNull(delveInfo, "DelveInfo should not be null");
            ClassicAssert.IsTrue(delveInfo.Count > 0, "DelveInfo should have entries");
            ClassicAssert.IsTrue(delveInfo[0].Contains("Level"), "DelveInfo should mention level scaling");
        }

        /// <summary>
        /// Test that the effect doesn't apply when player level is already at or above bolster level
        /// </summary>
        [Test]
        public void Test_OnStartEffect_NoEffectWhenLevelHighEnough()
        {
            // Set player level equal to bolster level
            _player.Level = _player.BolsterLevel;
            
            // Store initial ability bonus values
            var initialBonuses = new Dictionary<eProperty, int>();
            foreach (eProperty property in Enum.GetValues(typeof(eProperty)))
            {
                if (property >= eProperty.MaxProperty) continue;
                initialBonuses[property] = _player.AbilityBonus[(int)property];
            }
            
            // Start the effect
            _effect.OnStartEffect();
            
            // Verify that no ability bonuses were applied
            bool anyBonusApplied = false;
            foreach (eProperty property in Enum.GetValues(typeof(eProperty)))
            {
                if (property >= eProperty.MaxProperty) continue;
                if (_player.AbilityBonus[(int)property] > initialBonuses[property])
                {
                    anyBonusApplied = true;
                    break;
                }
            }
            
            ClassicAssert.IsFalse(anyBonusApplied, "No ability bonuses should be applied when player level is already at bolster level");
        }
    }

    /// <summary>
    /// Mock implementation of GameClient for testing
    /// </summary>
    public class MockClient : GameClient
    {
        public MockClient() : base(null) 
        {
            this.Out = new MockPacketSender();
        }
    }

    /// <summary>
    /// Mock implementation of PacketSender for testing
    /// </summary>
    public class MockPacketSender : IPacketSender
    {
        public void SendPacket(GSTCPPacketOut packet) { }
        public void SendTCP(GSTCPPacketOut packet) { }
        public void SendTCP(byte[] buf) { }
        public void SendTCPRaw(byte[] buf) { }
        public void SendUDP(GSUDPPacketOut packet) { }
        public void SendUDP(byte[] buf) { }
        public void SendUDPRaw(byte[] buf) { }

        public void SendMessage(string msg, eChatType type, eChatLoc loc) { }
        public void SendUpdatePlayer() { }
    }

    /// <summary>
    /// Mock implementation of CharacterClass for testing
    /// </summary>
    public class CharacterClassMock : CharacterClass
    {
        public CharacterClassMock()
        {
            PrimaryStat = eStat.STR;
            SecondaryStat = eStat.DEX;
            TertiaryStat = eStat.CON;
        }
    }
}
