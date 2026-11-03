using System.Collections.Generic;
using System.Reflection;
using Blackthorn.GS;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace Blackthorn.UnitTests;

public sealed class MasterTrainerTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(49, false)]
    [InlineData(50, true)]
    public void CanTrain_OnlyAllowsLevel50Characters(byte level, bool expected)
    {
        Assert.Equal(expected, CharacterModeRules.CanUseI50MasterTrainer(level));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData((eStat)1, (eStat)1, (eStat)2, (eStat)3, 50, 45)]
    [InlineData((eStat)2, (eStat)1, (eStat)2, (eStat)3, 50, 23)]
    [InlineData((eStat)3, (eStat)1, (eStat)2, (eStat)3, 50, 15)]
    public void LevelGrowth_MatchesLevelSixThroughFiftyStatRules(
        eStat stat,
        eStat primaryStat,
        eStat secondaryStat,
        eStat tertiaryStat,
        int level,
        int expected)
    {
        Assert.Equal(
            expected,
            CharacterStatValidator.GetLevelGrowth(stat, primaryStat, secondaryStat, tertiaryStat, level));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void DuplicatedLevelGrowth_IsInvalidUntilOnePassIsRemoved()
    {
        Dictionary<eStat, int> raceStats = new()
        {
            [eStat.STR] = 60,
            [eStat.DEX] = 60,
            [eStat.CON] = 60,
            [eStat.QUI] = 60,
            [eStat.INT] = 60,
            [eStat.PIE] = 60,
            [eStat.EMP] = 60,
            [eStat.CHR] = 60
        };
        Dictionary<eStat, int> validStats = new(raceStats);
        validStats[eStat.STR] += 45 + 10;
        validStats[eStat.DEX] += 23 + 10;
        validStats[eStat.CON] += 15 + 10;

        Dictionary<eStat, int> duplicatedStats = new(validStats);
        duplicatedStats[eStat.STR] += 45;
        duplicatedStats[eStat.DEX] += 23;
        duplicatedStats[eStat.CON] += 15;

        Assert.True(CharacterStatValidator.Validate(
            validStats, raceStats, eStat.STR, eStat.DEX, eStat.CON, 50, out int validPoints));
        Assert.Equal(CharacterStatValidator.PointDistributionBudget, validPoints);

        Assert.False(CharacterStatValidator.Validate(
            duplicatedStats, raceStats, eStat.STR, eStat.DEX, eStat.CON, 50, out int duplicatedPoints));
        Assert.True(duplicatedPoints > CharacterStatValidator.PointDistributionBudget);

        duplicatedStats[eStat.STR] -= 45;
        duplicatedStats[eStat.DEX] -= 23;
        duplicatedStats[eStat.CON] -= 15;

        Assert.True(CharacterStatValidator.Validate(
            duplicatedStats, raceStats, eStat.STR, eStat.DEX, eStat.CON, 50, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void I50StatRepair_UpdatesLiveAndPersistedStats_AndIsIdempotent()
    {
        DbCoreCharacter character = new()
        {
            Race = (int)eRace.Norseman,
            Level = 50,
            CharacterModes = (int)CharacterMode.I50
        };
        GamePlayer player = new(CreateTestClient(), character);
        Assert.True(player.SetCharacterClass((int)eCharacterClass.Berserker));

        Dictionary<eStat, int> raceStats = GlobalConstants.STARTING_STATS_DICT[eRace.Norseman];
        character.StoreBaseStats(
            raceStats[eStat.STR] + 10,
            raceStats[eStat.DEX] + 10,
            raceStats[eStat.CON] + 10,
            raceStats[eStat.QUI],
            raceStats[eStat.INT],
            raceStats[eStat.PIE],
            raceStats[eStat.EMP],
            raceStats[eStat.CHR]);

        foreach (KeyValuePair<eStat, int> entry in raceStats)
        {
            int growth = CharacterStatValidator.GetLevelGrowth(
                entry.Key,
                player.CharacterClass.PrimaryStat,
                player.CharacterClass.SecondaryStat,
                player.CharacterClass.TertiaryStat,
                player.Level);
            int allocation = entry.Key is eStat.STR or eStat.DEX or eStat.CON ? 10 : 0;
            int duplicatedStat = entry.Value + allocation + growth + growth;
            player.ChangeBaseStat(entry.Key, (short)duplicatedStat);
        }

        Assert.False(CharacterStatValidator.ValidateCurrentStats(player, out _));
        Assert.True(I50StatRepair.TryRepair(player, out int adjustedStatPoints));
        Assert.Equal(45 + 23 + 15, adjustedStatPoints);
        Assert.True(CharacterStatValidator.ValidateCurrentStats(player, out _));
        Assert.Equal(45 + 10, character.Strength - raceStats[eStat.STR]);
        Assert.Equal(23 + 10, character.Dexterity - raceStats[eStat.DEX]);
        Assert.Equal(15 + 10, character.Constitution - raceStats[eStat.CON]);
        Assert.False(I50StatRepair.TryRepair(player, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void I50StatRepair_RebuildsFromStoredBaseStats()
    {
        DbCoreCharacter character = new()
        {
            Race = (int)eRace.Valkyn,
            Level = 50,
            CharacterModes = (int)CharacterMode.I50
        };
        character.StoreBaseStats(55, 80, 45, 75, 60, 70, 60, 60);

        GamePlayer player = new(CreateTestClient(), character);
        Assert.True(player.SetCharacterClass((int)eCharacterClass.Hunter));

        player.ChangeBaseStat(eStat.STR, 170);
        player.ChangeBaseStat(eStat.DEX, 225);
        player.ChangeBaseStat(eStat.CON, 45);
        player.ChangeBaseStat(eStat.QUI, 98);
        player.ChangeBaseStat(eStat.INT, 60);
        player.ChangeBaseStat(eStat.PIE, 70);
        player.ChangeBaseStat(eStat.EMP, 60);
        player.ChangeBaseStat(eStat.CHR, 60);

        Assert.False(CharacterStatValidator.ValidateCurrentStats(player, out _));
        Assert.True(I50StatRepair.TryRepair(player, out int adjustedStatPoints));
        Assert.Equal(200, adjustedStatPoints);
        Assert.True(CharacterStatValidator.ValidateCurrentStats(player, out _));
        Assert.Equal(70, character.Strength);
        Assert.Equal(125, character.Dexterity);
        Assert.Equal(45, character.Constitution);
        Assert.Equal(98, character.Quickness);
        Assert.False(I50StatRepair.TryRepair(player, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void I50StatRepair_RepairsLegacyStoredStatsThatAlreadyContainLevelGrowth()
    {
        DbCoreCharacter character = new()
        {
            Race = (int)eRace.Saracen,
            Level = 50,
            CharacterModes = (int)CharacterMode.I50
        };
        character.StoreBaseStats(65, 140, 50, 93, 60, 60, 60, 60);

        GamePlayer player = new(CreateTestClient(), character);
        Assert.True(player.SetCharacterClass((int)eCharacterClass.Scout));

        player.ChangeBaseStat(eStat.STR, 80);
        player.ChangeBaseStat(eStat.DEX, 185);
        player.ChangeBaseStat(eStat.CON, 50);
        player.ChangeBaseStat(eStat.QUI, 116);
        player.ChangeBaseStat(eStat.INT, 60);
        player.ChangeBaseStat(eStat.PIE, 60);
        player.ChangeBaseStat(eStat.EMP, 60);
        player.ChangeBaseStat(eStat.CHR, 60);

        Assert.False(CharacterStatValidator.ValidateCurrentStats(player, out _));
        Assert.True(I50StatRepair.TryRepair(player, out int adjustedStatPoints));
        Assert.Equal(45 + 23 + 15, adjustedStatPoints);
        Assert.True(CharacterStatValidator.ValidateCurrentStats(player, out _));
        Assert.Equal(65, character.Strength);
        Assert.Equal(140, character.Dexterity);
        Assert.Equal(50, character.Constitution);
        Assert.Equal(93, character.Quickness);
        Assert.Equal(50, character.BaseStrength);
        Assert.Equal(95, character.BaseDexterity);
        Assert.Equal(50, character.BaseConstitution);
        Assert.Equal(70, character.BaseQuickness);
        Assert.False(I50StatRepair.TryRepair(player, out _));
    }

    [Fact]
    public void I50ResourceGrantUsesTheExplicitAuditedProvisioningSource()
    {
        var player = new ProvisioningPlayer();
        typeof(MasterTrainer).GetMethod("GrantI50Resources", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [player]);
        Assert.Equal(EMoneySource.I50StarterGrant, player.GrantedSource);
        Assert.Equal(Money.GetMoney(0, 100, 0, 0, 0), player.GrantedMoney);
    }

    [Fact]
    public void AlreadyActivatedI50DoesNotGrantMoneyAgain()
    {
        var player = new ProvisioningPlayer();
        player.SetCharacterMode(CharacterMode.I50, true);
        typeof(MasterTrainer).GetMethod("OnI50Response", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [player, (byte)1]);
        Assert.Equal(0, player.GrantedMoney);
    }

    private sealed class ProvisioningPlayer : GamePlayer
    {
        public ProvisioningPlayer() : base(CreateTestClient(), new DbCoreCharacter { Race = (int)eRace.Norseman, Level = 1 }) { }
        public EMoneySource GrantedSource { get; private set; }
        public long GrantedMoney { get; private set; }
        public override void AddMoney(EMoneySource source, long money) { GrantedSource = source; GrantedMoney += money; }
        public override int GetCraftingSkillValue(eCraftingSkill skill) => 1300;
    }

    private static GameClient CreateTestClient()
    {
        return new GameClient(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount
            {
                Name = "i50-stat-repair-test",
                Language = "EN",
                Characters = []
            }
        };
    }
}
