using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerClass;
using DOL.GS.PropertyCalc;
using DOL.GS.Styles;
using DOL.Language;
using Xunit.Abstractions;

namespace Blackthorn.UnitTests;

public sealed class DownlevelBerserkerDamagePercentageTests
{
    private const int SuccessfulRoundsToAverage = 500;
    private readonly ITestOutputHelper _output;

    public DownlevelBerserkerDamagePercentageTests(ITestOutputHelper output)
    {
        _output = output;
        LanguageMgr.LoadTestDouble(new PassthroughLanguageMgr());
    }

    [Fact]
    public void Level45BerserkerDownleveledTo10_MatchesLevel10DualWieldDamagePercentagePerRound()
    {
        GameLiving.LoadCalculators();
        DOL.GS.ServerProperties.Properties.PVE_MELEE_DAMAGE = 1.0;

        var level45Player = new BerserkerTestPlayer(realLevel: 45);
        AxeLoadout level45Axes = EquipBestAxes(level45Player, 45);
        AssertCappedCharacter(level45Player, level45Axes);
        DamagePercentage level45 = MeasureDamagePercentage(
            level45Player,
            level45Axes,
            CreateMonster(level: 45));

        var level10Player = new BerserkerTestPlayer(realLevel: 10);
        AxeLoadout level10Axes = EquipBestAxes(level10Player, 10);
        AssertCappedCharacter(level10Player, level10Axes);
        DamagePercentage level10 = MeasureDamagePercentage(
            level10Player,
            level10Axes,
            CreateMonster(level: 10));

        var downleveledPlayer = new BerserkerTestPlayer(realLevel: 45, downlevelTo: 10);
        AxeLoadout downleveledAxes = EquipBestAxes(downleveledPlayer, 45);
        AssertCappedCharacter(downleveledPlayer, downleveledAxes);
        DamagePercentage downleveled45 = MeasureDamagePercentage(
            downleveledPlayer,
            downleveledAxes,
            CreateMonster(level: 10));

        // Keep both natural-level comparisons visible in any regression failure. They are
        // useful balance diagnostics even though higher-level kill pace is not required to
        // be identical to low-level kill pace.
        string comparison =
            $"Level 45 -> level 45: {level45.PercentOfTargetHealth:F6}% " +
            $"(right {level45.RightHandDamage:F3} + left {level45.LeftHandDamage:F3} " +
            $"= {level45.DamagePerRound:F3}/{level45.TargetMaxHealth}); " +
            $"level 10 -> level 10: {level10.PercentOfTargetHealth:F6}% " +
            $"(right {level10.RightHandDamage:F3} + left {level10.LeftHandDamage:F3} " +
            $"= {level10.DamagePerRound:F3}/{level10.TargetMaxHealth}); " +
            $"level 45 downleveled to 10 -> level 10: {downleveled45.PercentOfTargetHealth:F6}% " +
            $"(right {downleveled45.RightHandDamage:F3} + left {downleveled45.LeftHandDamage:F3} " +
            $"= {downleveled45.DamagePerRound:F3}/{downleveled45.TargetMaxHealth}).";

        _output.WriteLine(comparison);

        Assert.True(level45.PercentOfTargetHealth > 0, comparison);
        Assert.True(level10.PercentOfTargetHealth > 0, comparison);
        double allowedVariance = level10.PercentOfTargetHealth * 0.10;
        Assert.InRange(
            downleveled45.PercentOfTargetHealth,
            level10.PercentOfTargetHealth - allowedVariance,
            level10.PercentOfTargetHealth + allowedVariance);
    }

    private static void AssertCappedCharacter(BerserkerTestPlayer player, AxeLoadout axes)
    {
        Assert.IsType<ClassBerserker>(player.CharacterClass);
        Assert.Same(axes.Right, player.ActiveWeapon);
        Assert.Same(axes.Left, player.ActiveLeftWeapon);
        Assert.Equal(player.LevelToUse, player.WeaponSpecLevel(axes.Right));
        Assert.Equal(player.LevelToUse, player.WeaponSpecLevel(axes.Left));
        Assert.Equal(player.LevelToUse, player.GetModifiedSpecLevel(Specs.Axe));
        Assert.Equal(player.LevelToUse, player.GetModifiedSpecLevel(Specs.Left_Axe));

        int expectedStatCap = StatCalculator.GetItemBonusCap(player);
        foreach (eProperty stat in BerserkerTestPlayer.AllStats)
        {
            Assert.Equal(expectedStatCap, player.GetModifiedFromItems(stat));
        }

        foreach (DbInventoryItem axe in new[] { axes.Right, axes.Left })
        {
            double bestDpsForItemLevel = 1.2 + 0.3 * axe.Level;
            Assert.Equal(bestDpsForItemLevel, axe.DPS_AF * 0.1, precision: 10);
            Assert.Equal(
                player.GetWeaponDpsCap(),
                player.WeaponDamageWithoutQualityAndCondition(axe),
                precision: 10);
            Assert.Equal(100, axe.Quality);
            Assert.Equal(100, axe.ConditionPercent);
        }
    }

    private static DamagePercentage MeasureDamagePercentage(
        BerserkerTestPlayer attacker,
        AxeLoadout axes,
        GameNPC target)
    {
        Style style = CreateRepresentativeLeftAxeStyle();
        int interval = attacker.attackComponent.AttackSpeed(axes.Right, axes.Left);
        attacker.attackComponent.GetWeaponAttackSpeeds(axes.Right, axes.Left, out int mainHandSpeed, out int leftHandSpeed);
        long rightHandDamageTotal = 0;
        long leftHandDamageTotal = 0;
        int successfulRounds = 0;

        for (int attempt = 0; attempt < SuccessfulRoundsToAverage * 10 && successfulRounds < SuccessfulRoundsToAverage; attempt++)
        {
            var action = new WeaponAction(
                attacker,
                target,
                axes.Right,
                axes.Left,
                mainHandSpeed,
                leftHandSpeed,
                effectiveness: 1.0,
                interval,
                style,
                styleChainStage: 0);
            action.DetermineDualWieldMechanic();

            AttackData right = ResolveStrike(attacker, target, axes.Right, action, style, interval);
            AttackData left = ResolveStrike(attacker, target, axes.Left, action, style: null, interval);

            if (right.AttackResult is not (eAttackResult.HitStyle or eAttackResult.HitUnstyled) ||
                left.AttackResult is not (eAttackResult.HitStyle or eAttackResult.HitUnstyled))
            {
                continue;
            }

            rightHandDamageTotal += right.Damage + right.CriticalDamage;
            leftHandDamageTotal += left.Damage + left.CriticalDamage;
            successfulRounds++;
        }

        Assert.Equal(SuccessfulRoundsToAverage, successfulRounds);

        double rightHandDamage = rightHandDamageTotal / (double)successfulRounds;
        double leftHandDamage = leftHandDamageTotal / (double)successfulRounds;

        int targetMaxHealth = target.MaxHealth;
        double damagePerRound = rightHandDamage + leftHandDamage;
        double percentOfTargetHealth = damagePerRound / targetMaxHealth * 100.0;

        return new DamagePercentage(
            rightHandDamage,
            leftHandDamage,
            targetMaxHealth,
            percentOfTargetHealth);
    }

    private static AttackData ResolveStrike(
        BerserkerTestPlayer attacker,
        GameNPC target,
        DbInventoryItem weapon,
        WeaponAction action,
        Style? style,
        int interval)
    {
        var attack = new AttackData
        {
            Attacker = attacker,
            Target = target,
            Weapon = weapon,
            Style = style,
            DamageType = attacker.attackComponent.AttackDamageType(weapon, action),
            AttackType = AttackData.GetAttackType(weapon, action, attacker),
            Interval = interval
        };

        attacker.attackComponent.LivingMakeAttack(
            action,
            attack,
            target,
            weapon,
            style,
            effectiveness: 1.0,
            ignoreLos: true);

        attacker.attackComponent.attackAction.LastAttackData = attack;
        return attack;
    }

    private static Style CreateRepresentativeLeftAxeStyle()
    {
        return new Style(new DbStyle
        {
            ID = 202,
            StyleID = 202,
            Name = "Doublefrost test style",
            ClassId = (int)eCharacterClass.Berserker,
            SpecKeyName = Specs.Left_Axe,
            SpecLevelRequirement = 1,
            EnduranceCost = 0,
            OpeningRequirementType = (int)Style.eOpening.Offensive,
            OpeningRequirementValue = 0,
            AttackResultRequirement = (int)Style.eAttackResultRequirement.Any,
            WeaponTypeRequirement = Style.SpecialWeaponType.DualWield,
            GrowthRate = 0.65,
            BonusToHit = 0,
            BonusToDefense = 0
        }, callback: null!);
    }

    private static GameNPC CreateMonster(byte level)
    {
        return new GameNPC
        {
            Level = level,
            Name = $"Level {level} damage target"
        };
    }

    private static AxeLoadout EquipBestAxes(BerserkerTestPlayer player, byte itemLevel)
    {
        DbInventoryItem right = CreateBestAxeForLevel(itemLevel, eInventorySlot.RightHandWeapon);
        DbInventoryItem left = CreateBestAxeForLevel(itemLevel, eInventorySlot.LeftHandWeapon);

        Assert.True(player.Inventory.AddItem(eInventorySlot.RightHandWeapon, right));
        Assert.True(player.Inventory.AddItem(eInventorySlot.LeftHandWeapon, left));
        player.SwitchWeapon(eActiveWeaponSlot.Standard);

        return new AxeLoadout(right, left);
    }

    private static DbInventoryItem CreateBestAxeForLevel(byte level, eInventorySlot slot)
    {
        double cappedDps = 1.2 + 0.3 * level;
        return new DbInventoryItem
        {
            Name = slot == eInventorySlot.RightHandWeapon ? "Capped right axe" : "Capped left axe",
            Level = level,
            Object_Type = (int)eObjectType.Axe,
            Item_Type = (int)slot,
            DPS_AF = (int)(cappedDps * 10),
            SPD_ABS = 40,
            Quality = 100,
            MaxCondition = 50000,
            Condition = 50000
        };
    }

    private sealed class BerserkerTestPlayer : GamePlayer
    {
        public static readonly eProperty[] AllStats =
        [
            eProperty.Strength,
            eProperty.Constitution,
            eProperty.Dexterity,
            eProperty.Quickness,
            eProperty.Intelligence,
            eProperty.Piety,
            eProperty.Empathy,
            eProperty.Charisma
        ];

        private readonly byte? _downlevelTo;

        public BerserkerTestPlayer(byte realLevel, byte? downlevelTo = null)
            : base(CreateTestClient(), new DbCoreCharacter())
        {
            _downlevelTo = downlevelTo;
            Name = $"Level {realLevel} Berserker";
            Level = realLevel;
            SetCharacterClass((int)eCharacterClass.Berserker);

            int itemStatCap = StatCalculator.GetItemBonusCap(this);
            foreach (eProperty stat in AllStats)
            {
                ItemBonus[stat] = itemStatCap;
            }

            if (downlevelTo.HasValue)
            {
                DownLevelTo = downlevelTo.Value;
                var effect = new DownLevelECSEffect(
                    new ECSGameEffectInitParams(this, 0, 1.0));
                effect.OnStartEffect();
            }
        }

        public override bool Bolstered => _downlevelTo.HasValue;

        public override EBolsterType BolsterType =>
            _downlevelTo.HasValue ? EBolsterType.DownLevel : EBolsterType.None;

        public override byte BolsterLevel => _downlevelTo ?? Level;

        public override byte LevelToUse => _downlevelTo ?? Level;

        public override int WeaponSpecLevel(eObjectType objectType, int slotPosition) => LevelToUse;

        public override int WeaponSpecLevel(DbInventoryItem weapon) => LevelToUse;

        public override int GetModifiedSpecLevel(string keyName) =>
            keyName is Specs.Axe or Specs.Left_Axe ? LevelToUse : base.GetModifiedSpecLevel(keyName);

        public override void OnItemEquipped(DbInventoryItem item, eInventorySlot slot)
        {
        }

        private static GameClient CreateTestClient()
        {
            return new GameClient(null)
            {
                Out = new DummyPacketLib(),
                Account = new DbAccount
                {
                    Name = "downlevel-damage-test",
                    Language = "EN",
                    Password = "test",
                    Characters = []
                }
            };
        }
    }

    private sealed record AxeLoadout(DbInventoryItem Right, DbInventoryItem Left);

    private sealed record DamagePercentage(
        double RightHandDamage,
        double LeftHandDamage,
        int TargetMaxHealth,
        double PercentOfTargetHealth)
    {
        public double DamagePerRound => RightHandDamage + LeftHandDamage;
    }

    private sealed class PassthroughLanguageMgr : LanguageMgr
    {
        protected override bool TryGetRawTranslation(
            out DbLanguageSystem translationObject,
            string language,
            string translationId)
        {
            translationObject = new DbLanguageSystem
            {
                TranslationId = translationId,
                Text = translationId
            };
            translationObject.PrepareForFormatting();
            return true;
        }
    }
}
