using Blackthorn.GameLab;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PropertyCalc;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using Xunit.Abstractions;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class RvRLevelGapDamageTests
{
    private const ushort RvRRegionId = 163;
    private const ushort PvERegionId = 1;
    private static readonly int[] Seeds = [36_050, 36_051, 36_052, 36_053, 36_054];
    private readonly ITestOutputHelper _output;

    public RvRLevelGapDamageTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void Opposing_players_in_rvr_receive_physical_level_gap_adjustment_once()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer lower = SpawnPlayer(game, "Lower", eRealm.Midgard, 36, RvRRegionId);
        GameLabPlayer higher = SpawnPlayer(game, "Higher", eRealm.Hibernia, 50, RvRRegionId);

        Assert.Equal(238, DealDamage(lower.Value, higher.Value, AttackData.eAttackType.MeleeOneHand));
        Assert.Equal(52, DealDamage(higher.Value, lower.Value, AttackData.eAttackType.MeleeOneHand));
    }

    [Theory]
    [InlineData(eSpellType.DirectDamage)]
    [InlineData(eSpellType.DamageOverTime)]
    public void Direct_and_damage_over_time_spells_use_magic_level_gap_adjustment(eSpellType spellType)
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer lower = SpawnPlayer(game, "Lower caster", eRealm.Midgard, 36, RvRRegionId);
        GameLabPlayer higher = SpawnPlayer(game, "Higher target", eRealm.Hibernia, 50, RvRRegionId);
        ISpellHandler handler = CreateSpellHandler(lower.Value, spellType);
        double previousMagicMultiplier = Properties.RVR_LEVEL_GAP_MAGIC_OUTGOING_MAX;

        try
        {
            Properties.RVR_LEVEL_GAP_MAGIC_OUTGOING_MAX = 1.5;
            Assert.Equal(180, DealDamage(lower.Value, higher.Value, AttackData.eAttackType.Spell, handler));
        }
        finally
        {
            Properties.RVR_LEVEL_GAP_MAGIC_OUTGOING_MAX = previousMagicMultiplier;
        }
    }

    [Theory]
    [InlineData(AttackData.eAttackType.MeleeOneHand)]
    [InlineData(AttackData.eAttackType.Ranged)]
    public void Melee_styles_and_ranged_attacks_use_physical_adjustment(AttackData.eAttackType attackType)
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer lower = SpawnPlayer(game, "Lower physical", eRealm.Midgard, 36, RvRRegionId);
        GameLabPlayer higher = SpawnPlayer(game, "Higher physical", eRealm.Hibernia, 50, RvRRegionId);
        var attackData = new AttackData
        {
            Attacker = lower.Value,
            Target = higher.Value,
            AttackType = attackType,
            AttackResult = eAttackResult.HitStyle,
            DamageType = eDamageType.Slash,
            Damage = 100,
            CriticalDamage = 20,
            StyleDamage = 30
        };
        int healthBefore = higher.Value.Health;

        higher.Value.ModifyAttack(attackData);
        lower.Value.DealDamage(attackData);

        Assert.Equal(238, healthBefore - higher.Value.Health);
        Assert.Equal(198, attackData.Damage);
        Assert.Equal(40, attackData.CriticalDamage);
        Assert.Equal(59, attackData.StyleDamage);
    }

    [Fact]
    public void Archery_spells_use_physical_not_magic_adjustment()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer lower = SpawnPlayer(game, "Lower archer", eRealm.Midgard, 36, RvRRegionId);
        GameLabPlayer higher = SpawnPlayer(game, "Higher target", eRealm.Hibernia, 50, RvRRegionId);
        ISpellHandler archery = CreateSpellHandler(lower.Value, eSpellType.Archery);
        double previousMagicMultiplier = Properties.RVR_LEVEL_GAP_MAGIC_OUTGOING_MAX;

        try
        {
            Properties.RVR_LEVEL_GAP_MAGIC_OUTGOING_MAX = 1.5;
            Assert.Equal(238, DealDamage(lower.Value, higher.Value, AttackData.eAttackType.Spell, archery));
        }
        finally
        {
            Properties.RVR_LEVEL_GAP_MAGIC_OUTGOING_MAX = previousMagicMultiplier;
        }
    }

    [Theory]
    [InlineData(PvERegionId, eRealm.Midgard, eRealm.Hibernia, 36, 50, AttackData.eAttackType.MeleeOneHand)]
    [InlineData(RvRRegionId, eRealm.Midgard, eRealm.Midgard, 36, 50, AttackData.eAttackType.MeleeOneHand)]
    [InlineData(RvRRegionId, eRealm.Midgard, eRealm.Hibernia, 50, 50, AttackData.eAttackType.MeleeOneHand)]
    [InlineData(RvRRegionId, eRealm.Midgard, eRealm.Hibernia, 50, 50, AttackData.eAttackType.Spell)]
    public void Non_rvr_same_realm_and_level_50_parity_are_exactly_unchanged(
        ushort regionId,
        eRealm attackerRealm,
        eRealm targetRealm,
        byte attackerLevel,
        byte targetLevel,
        AttackData.eAttackType attackType)
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer attacker = SpawnPlayer(game, "Attacker", attackerRealm, attackerLevel, regionId);
        GameLabPlayer target = SpawnPlayer(game, "Target", targetRealm, targetLevel, regionId);

        Assert.Equal(120, DealDamage(attacker.Value, target.Value, attackType));
    }

    [Fact]
    public void Player_and_monster_damage_are_unchanged_inside_rvr()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = SpawnPlayer(game, "Player", eRealm.Midgard, 36, RvRRegionId);
        GameLabNpc monster = game.SpawnNpc(() => new GameNPC(), "Monster", near: player);
        monster.Value.Level = 50;
        monster.Value.Health = monster.Value.MaxHealth;

        Assert.Equal(120, DealDamage(player.Value, monster.Value, AttackData.eAttackType.MeleeOneHand));
        Assert.Equal(120, DealDamage(player.Value, monster.Value, AttackData.eAttackType.Spell));
        Assert.Equal(120, DealDamage(monster.Value, player.Value, AttackData.eAttackType.MeleeOneHand));
        Assert.Equal(120, DealDamage(monster.Value, player.Value, AttackData.eAttackType.Spell));
    }

    [Fact]
    public void Controlled_pet_damage_uses_its_player_owners_level()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer owner = SpawnPlayer(game, "Pet owner", eRealm.Midgard, 36, RvRRegionId);
        GameLabPlayer target = SpawnPlayer(game, "Target", eRealm.Hibernia, 50, RvRRegionId);
        GameLabNpc pet = game.SpawnNpc(() => new GameNPC(), "Pet", near: owner);
        pet.Value.Level = 50;
        pet.Value.SetOwnBrain(new ControlledMobBrain(owner.Value));

        Assert.Equal(238, DealDamage(pet.Value, target.Value, AttackData.eAttackType.MeleeOneHand));
    }

    [Fact]
    public void Controlled_pet_target_uses_its_player_owners_level()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer attacker = SpawnPlayer(game, "Attacker", eRealm.Midgard, 36, RvRRegionId);
        GameLabPlayer owner = SpawnPlayer(game, "Pet owner", eRealm.Hibernia, 50, RvRRegionId);
        GameLabNpc pet = game.SpawnNpc(() => new GameNPC(), "Target pet", near: owner);
        pet.Value.Level = 36;
        pet.Value.Health = pet.Value.MaxHealth;
        pet.Value.SetOwnBrain(new ControlledMobBrain(owner.Value));

        Assert.Equal(238, DealDamage(attacker.Value, pet.Value, AttackData.eAttackType.MeleeOneHand));
    }

    [Fact]
    public void Disabled_adjustment_is_exactly_unchanged()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer lower = SpawnPlayer(game, "Lower", eRealm.Midgard, 36, RvRRegionId);
        GameLabPlayer higher = SpawnPlayer(game, "Higher", eRealm.Hibernia, 50, RvRRegionId);
        bool previousEnabled = Properties.ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION;

        try
        {
            Properties.ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION = false;
            Assert.Equal(120, DealDamage(lower.Value, higher.Value, AttackData.eAttackType.MeleeOneHand));
        }
        finally
        {
            Properties.ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION = previousEnabled;
        }
    }

    [Theory]
    [InlineData(36, 50, 65)]
    [InlineData(40, 35, 50)]
    [InlineData(42, 30, 50)]
    [InlineData(45, 0, 35)]
    [InlineData(49, 20, 45)]
    [InlineData(50, 15, 35)]
    public void Melee_matchup_matrix_stays_in_tuned_band(byte lowerLevel, double minimumSignedHealth, double maximumSignedHealth)
    {
        double totalSignedHealth = 0;

        foreach (int seed in Seeds)
        {
            using GameLabWorld game = GameLabWorld.Start(seed);
            var position = new GameLabPosition(RvRRegionId, 10_000, 10_000, 0, 0);
            GameLabPlayer lower = game.SpawnMeleeFighter(new GameLabMeleeFighterSpec(
                $"Level {lowerLevel} Berserker",
                eRealm.Midgard,
                lowerLevel,
                eCharacterClass.Berserker,
                position));
            GameLabPlayer level50 = game.SpawnMeleeFighter(new GameLabMeleeFighterSpec(
                "Level 50 Blademaster",
                eRealm.Hibernia,
                50,
                eCharacterClass.Blademaster,
                position));

            GameLabMeleeFightResult result = game.SimulateMeleeFight(
                lower,
                level50,
                new GameLabMeleeFightOptions(UseStyles: false));

            Assert.True(result.Completed);
            double signedHealth = ReferenceEquals(result.Winner, level50)
                ? result.WinnerHealthPercent
                : -result.WinnerHealthPercent;
            int lowerWeaponHits = lower.Output.Messages.Count(message =>
                message.Text == "GamePlayer.Attack.InterceptHit");
            int level50WeaponHits = level50.Output.Messages.Count(message =>
                message.Text == "GamePlayer.Attack.InterceptHit");
            totalSignedHealth += signedHealth;
            _output.WriteLine(
                $"Level {lowerLevel}, seed {seed}: {signedHealth:0.0}% signed level-50 health; " +
                $"lower {result.FirstLandedHits}/{result.FirstAttackRounds} landed/rounds; " +
                $"level 50 {result.SecondLandedHits}/{result.SecondAttackRounds} landed/rounds; " +
                $"individual weapon hits {lowerWeaponHits}/{level50WeaponHits}; " +
                $"duration {result.Elapsed.TotalSeconds:0.00}s");
            Assert.Empty(game.Report.Errors);
        }

        double averageSignedHealth = totalSignedHealth / Seeds.Length;
        _output.WriteLine($"Level {lowerLevel}: average signed level-50 health {averageSignedHealth:0.0}%");
        Assert.InRange(averageSignedHealth, minimumSignedHealth, maximumSignedHealth);
    }

    [Fact]
    public void Full_spec_lifetap_matchup_reports_hits_to_kill()
    {
        foreach (int seed in Seeds)
        {
            using GameLabWorld game = GameLabWorld.Start(seed);
            var position = new GameLabPosition(RvRRegionId, 10_000, 10_000, 0, 0);
            GameLabPlayer sorcerer = game.SpawnPlayer(new GameLabPlayerSpec(
                "Level 36 Sorcerer",
                eRealm.Albion,
                36,
                position,
                CharacterClass: eCharacterClass.Sorcerer));
            GameLabPlayer spiritmaster = game.SpawnPlayer(new GameLabPlayerSpec(
                "Level 50 Spiritmaster",
                eRealm.Midgard,
                50,
                position,
                CharacterClass: eCharacterClass.Spiritmaster));
            ConfigureCaster(sorcerer.Value, Specs.Body_Magic, 36);
            ConfigureCaster(spiritmaster.Value, Specs.Darkness, 50);
            ConfigureItemBonusesAt100(sorcerer.Value);
            ConfigureItemBonusesAt100(spiritmaster.Value);

            (int sorcererHits, string sorcererDamage) = CountLifetapsToKill(
                sorcerer.Value,
                spiritmaster.Value,
                CreateLifetap(sorcerer.Value, 661, "Increased Essence Consumption", 35, 128, 50, eDamageType.Body, "Body Destruction", Specs.Body_Magic, true));

            spiritmaster.Value.Health = spiritmaster.Value.MaxHealth;
            sorcerer.Value.Health = sorcerer.Value.MaxHealth;
            (int spiritmasterHits, string spiritmasterDamage) = CountLifetapsToKill(
                spiritmaster.Value,
                sorcerer.Value,
                CreateLifetap(spiritmaster.Value, 2610, "Extinguish Lifeforce", 47, 183, 90, eDamageType.Spirit, "Spirit Dimming", Specs.Darkness, false));

            GameLabPlayer sorcererWithoutNormalization = game.SpawnPlayer(new GameLabPlayerSpec(
                "Level 36 Sorcerer without normalization",
                eRealm.Albion,
                36,
                position,
                CharacterClass: eCharacterClass.Sorcerer));
            GameLabPlayer spiritmasterWithoutNormalization = game.SpawnPlayer(new GameLabPlayerSpec(
                "Level 50 Spiritmaster without normalization",
                eRealm.Midgard,
                50,
                position,
                CharacterClass: eCharacterClass.Spiritmaster));
            ConfigureCaster(sorcererWithoutNormalization.Value, Specs.Body_Magic, 36);
            ConfigureCaster(spiritmasterWithoutNormalization.Value, Specs.Darkness, 50);
            ConfigureItemBonusesAt100(sorcererWithoutNormalization.Value);
            ConfigureItemBonusesAt100(spiritmasterWithoutNormalization.Value);
            bool previousEnabled = Properties.ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION;
            int sorcererHitsWithoutNormalization;
            int spiritmasterHitsWithoutNormalization;
            string sorcererDamageWithoutNormalization;
            string spiritmasterDamageWithoutNormalization;

            try
            {
                Properties.ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION = false;
                (sorcererHitsWithoutNormalization, sorcererDamageWithoutNormalization) = CountLifetapsToKill(
                    sorcererWithoutNormalization.Value,
                    spiritmasterWithoutNormalization.Value,
                    CreateLifetap(sorcererWithoutNormalization.Value, 661, "Increased Essence Consumption", 35, 128, 50, eDamageType.Body, "Body Destruction", Specs.Body_Magic, true));

                (spiritmasterHitsWithoutNormalization, spiritmasterDamageWithoutNormalization) = CountLifetapsToKill(
                    spiritmasterWithoutNormalization.Value,
                    sorcererWithoutNormalization.Value,
                    CreateLifetap(spiritmasterWithoutNormalization.Value, 2610, "Extinguish Lifeforce", 47, 183, 90, eDamageType.Spirit, "Spirit Dimming", Specs.Darkness, false));
            }
            finally
            {
                Properties.ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION = previousEnabled;
            }

            _output.WriteLine(
                $"Seed {seed}: L36 Sorcerer {sorcererHits} hits [{sorcererDamage}] vs {spiritmaster.Value.MaxHealth} HP; " +
                $"L50 Spiritmaster {spiritmasterHits} hits [{spiritmasterDamage}] vs {sorcerer.Value.MaxHealth} HP");
            _output.WriteLine(
                $"Seed {seed}, normalization disabled: L36 Sorcerer {sorcererHitsWithoutNormalization} hits [{sorcererDamageWithoutNormalization}]; " +
                $"L50 Spiritmaster {spiritmasterHitsWithoutNormalization} hits [{spiritmasterDamageWithoutNormalization}]");
            Assert.Equal(10, sorcererHits);
            Assert.Equal(5, spiritmasterHits);
            Assert.Equal(19, sorcererHitsWithoutNormalization);
            Assert.Equal(2, spiritmasterHitsWithoutNormalization);
            Assert.Empty(game.Report.Errors);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Level_50_spiritmaster_vs_level_50_sorcerer_reports_lifetaps(bool normalizationEnabled)
    {
        foreach (int seed in Seeds)
        {
            bool previousEnabled = Properties.ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION;
            try
            {
                using GameLabWorld game = GameLabWorld.Start(seed);
                Properties.ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION = normalizationEnabled;
                var position = new GameLabPosition(RvRRegionId, 10_000, 10_000, 0, 0);
                GameLabPlayer sorcerer = game.SpawnPlayer(new GameLabPlayerSpec(
                    "Level 50 Sorcerer", eRealm.Albion, 50, position, CharacterClass: eCharacterClass.Sorcerer));
                GameLabPlayer spiritmaster = game.SpawnPlayer(new GameLabPlayerSpec(
                    "Level 50 Spiritmaster", eRealm.Midgard, 50, position, CharacterClass: eCharacterClass.Spiritmaster));
                ConfigureCaster(sorcerer.Value, Specs.Body_Magic, 50);
                ConfigureCaster(spiritmaster.Value, Specs.Darkness, 50);
                ConfigureItemBonusesAt100(sorcerer.Value);
                ConfigureItemBonusesAt100(spiritmaster.Value);

                (int sorcererHits, string sorcererDamage) = CountLifetapsToKill(
                    sorcerer.Value,
                    spiritmaster.Value,
                    CreateLifetap(sorcerer.Value, 661, "Increased Essence Consumption", 35, 128, 50,
                        eDamageType.Body, "Body Destruction", Specs.Body_Magic, true));

                sorcerer.Value.Health = sorcerer.Value.MaxHealth;
                (int spiritmasterHits, string spiritmasterDamage) = CountLifetapsToKill(
                    spiritmaster.Value,
                    sorcerer.Value,
                    CreateLifetap(spiritmaster.Value, 2610, "Extinguish Lifeforce", 47, 183, 90,
                        eDamageType.Spirit, "Spirit Dimming", Specs.Darkness, false));

                _output.WriteLine(
                    $"Seed {seed}, normalization {normalizationEnabled}: L50 Sorcerer {sorcererHits} hits [{sorcererDamage}] vs {spiritmaster.Value.MaxHealth} HP; " +
                    $"L50 Spiritmaster {spiritmasterHits} hits [{spiritmasterDamage}] vs {sorcerer.Value.MaxHealth} HP");
                Assert.Equal(6, sorcererHits);
                Assert.Equal(4, spiritmasterHits);
                Assert.Empty(game.Report.Errors);
            }
            finally
            {
                Properties.ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION = previousEnabled;
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Level_36_sorcerer_lifetaps_while_level_50_blademaster_melees(bool normalizationEnabled)
    {
        foreach (int seed in Seeds)
        {
            bool previousEnabled = Properties.ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION;
            try
            {
            using GameLabWorld game = GameLabWorld.Start(seed);
            Properties.ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION = normalizationEnabled;
            var position = new GameLabPosition(RvRRegionId, 10_000, 10_000, 0, 0);
            GameLabPlayer sorcerer = game.SpawnPlayer(new GameLabPlayerSpec(
                "Level 36 Sorcerer",
                eRealm.Albion,
                36,
                position,
                CharacterClass: eCharacterClass.Sorcerer));
            ConfigureCaster(sorcerer.Value, Specs.Body_Magic, 36);
            ConfigureItemBonusesAt100(sorcerer.Value);
            GameLabPlayer blademaster = game.SpawnMeleeFighter(new GameLabMeleeFighterSpec(
                "Level 50 Blademaster",
                eRealm.Hibernia,
                50,
                eCharacterClass.Blademaster,
                position));
            ConfigureItemBonusesAt100(blademaster.Value);
            blademaster.Value.UseDetailedCombatLog = true;
            LifedrainSpellHandler lifetap = CreateLifetap(
                sorcerer.Value,
                661,
                "Increased Essence Consumption",
                35,
                128,
                50,
                eDamageType.Body,
                "Body Destruction",
                Specs.Body_Magic,
                true);

            blademaster.Value.X = sorcerer.Value.X + 50;
            sorcerer.Value.Heading = sorcerer.Value.GetHeading(blademaster.Value);
            blademaster.Value.Heading = blademaster.Value.GetHeading(sorcerer.Value);
            sorcerer.Value.TargetObject = blademaster.Value;
            blademaster.Value.TargetObject = sorcerer.Value;
            sorcerer.Value.StopHealthRegeneration();
            blademaster.Value.StopHealthRegeneration();
            blademaster.Value.attackComponent.RequestStartAttack(sorcerer.Value);

            int landedLifetaps = 0;
            int previousBlademasterHealth = blademaster.Value.Health;
            int previousSorcererHealth = sorcerer.Value.Health;
            var blademasterDamage = new List<int>();
            TimeSpan elapsed = TimeSpan.Zero;
            TimeSpan tick = TimeSpan.FromMilliseconds(50);

            while (sorcerer.Value.IsAlive && blademaster.Value.IsAlive && elapsed < TimeSpan.FromMinutes(2))
            {
                if (!sorcerer.Value.IsCasting)
                    sorcerer.Value.CastSpell(lifetap.Spell, lifetap.SpellLine, checkLos: false);

                game.AdvanceBy(tick);
                elapsed += tick;
                if (blademaster.Value.Health < previousBlademasterHealth)
                    landedLifetaps++;
                previousBlademasterHealth = blademaster.Value.Health;
                if (sorcerer.Value.Health < previousSorcererHealth)
                {
                    int healthLost = previousSorcererHealth - sorcerer.Value.Health;
                    AttackData? lastAttack = blademaster.Value.attackComponent.attackAction.LastAttackData;
                    int lastHitDamage = lastAttack is null ? 0 : lastAttack.Damage + lastAttack.CriticalDamage;
                    if (lastHitDamage > 0 && healthLost > lastHitDamage)
                        blademasterDamage.Add(healthLost - lastHitDamage);
                    blademasterDamage.Add(lastHitDamage > 0 ? lastHitDamage : healthLost);
                }
                previousSorcererHealth = sorcerer.Value.Health;
                sorcerer.Value.StopHealthRegeneration();
                blademaster.Value.StopHealthRegeneration();
            }

            blademaster.Value.attackComponent.StopAttack();
            int blademasterHits = blademaster.Output.Messages.Count(message =>
                message.Text == "GamePlayer.Attack.InterceptHit");
            int blademasterMisses = blademaster.Output.Messages.Count(message =>
                message.Text.StartsWith("GamePlayer.Attack.Miss", StringComparison.Ordinal));
            _output.WriteLine(
                $"Normalization {(normalizationEnabled ? "enabled" : "disabled")}, seed {seed}: " +
                $"winner {(blademaster.Value.IsAlive ? "L50 Blademaster" : "L36 Sorcerer")}; " +
                $"duration {elapsed.TotalSeconds:0.00}s; BM {blademasterHits} hits/{blademasterMisses} misses; " +
                $"Sorc {landedLifetaps} landed lifetaps; " +
                $"BM damage [{string.Join(", ", blademasterDamage)}]; " +
                $"winner health {(blademaster.Value.IsAlive ? blademaster.Value.Health * 100.0 / blademaster.Value.MaxHealth : sorcerer.Value.Health * 100.0 / sorcerer.Value.MaxHealth):0.0}%; " +
                $"BM strength {blademaster.Value.GetModified(eProperty.Strength)}, weapon DPS {blademaster.Value.ActiveWeapon?.DPS_AF / 10.0:0.0}, " +
                $"Sorc HP {sorcerer.Value.MaxHealth}");
            foreach (DummyPacketMessage message in blademaster.Output.Messages)
            {
                if (message.Text.StartsWith("miss rate", StringComparison.Ordinal)
                    || message.Text.StartsWith("BaseWS", StringComparison.Ordinal)
                    || message.Text.StartsWith("AF:", StringComparison.Ordinal)
                    || message.Text.StartsWith("DamageMod", StringComparison.Ordinal)
                    || message.Text.StartsWith("Attack Speed", StringComparison.Ordinal))
                {
                    _output.WriteLine($"Normalization {(normalizationEnabled ? "enabled" : "disabled")}, seed {seed}: {message.Text}");
                }
            }
            Assert.True(blademaster.Value.IsAlive);
            Assert.False(sorcerer.Value.IsAlive);
            Assert.Equal(0, landedLifetaps);
            Assert.InRange(blademasterHits, normalizationEnabled ? 9 : 4, normalizationEnabled ? 10 : 5);
            Assert.Empty(game.Report.Errors);
            }
            finally
            {
                Properties.ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION = previousEnabled;
            }
        }
    }

    private static GameLabPlayer SpawnPlayer(
        GameLabWorld game,
        string name,
        eRealm realm,
        byte level,
        ushort regionId) => game.SpawnPlayer(new GameLabPlayerSpec(
            name,
            realm,
            level,
            new GameLabPosition(regionId, 10_000, 10_000, 0, 0)));

    private static int DealDamage(
        GameLiving attacker,
        GameLiving target,
        AttackData.eAttackType attackType,
        ISpellHandler? spellHandler = null)
    {
        int healthBefore = target.Health;
        var attackData = new AttackData
        {
            Attacker = attacker,
            Target = target,
            AttackType = attackType,
            AttackResult = eAttackResult.HitUnstyled,
            DamageType = eDamageType.Body,
            Damage = 100,
            CriticalDamage = 20,
            SpellHandler = spellHandler
        };
        target.ModifyAttack(attackData);
        attacker.DealDamage(attackData);
        return healthBefore - target.Health;
    }

    private static void ConfigureCaster(GamePlayer player, string specializationKey, int specializationLevel)
    {
        foreach (eStat stat in new[]
                 {
                     eStat.STR,
                     eStat.CON,
                     eStat.DEX,
                     eStat.QUI,
                     eStat.INT,
                     eStat.PIE,
                     eStat.EMP,
                     eStat.CHR
                 })
        {
            player.ChangeBaseStat(stat, checked((short)(60 - player.GetBaseStat(stat))));
        }

        player.ChangeBaseStat(player.CharacterClass.PrimaryStat, checked((short)(player.Level - 5)));
        player.ChangeBaseStat(player.CharacterClass.SecondaryStat, checked((short)(((player.Level - 6) / 2) + 1)));
        player.ChangeBaseStat(player.CharacterClass.TertiaryStat, checked((short)(((player.Level - 6) / 3) + 1)));

        int statCap = StatCalculator.GetItemBonusCap(player);
        foreach (eProperty property in new[]
                 {
                     eProperty.Strength,
                     eProperty.Constitution,
                     eProperty.Dexterity,
                     eProperty.Quickness,
                     eProperty.Intelligence,
                     eProperty.Piety,
                     eProperty.Empathy,
                     eProperty.Charisma
                 })
        {
            player.ItemBonus[property] = statCap;
        }

        int resistCap = player.Level / 2 + 1;
        for (eProperty property = eProperty.Resist_First; property <= eProperty.Resist_Last; property++)
            player.ItemBonus[property] = resistCap;
        player.ItemBonus[eProperty.MaxHealth] = player.Level * 4;

        Specialization? specialization = player.GetSpecializationByName(specializationKey);
        if (specialization is null)
        {
            specialization = new Specialization(specializationKey, specializationKey, 0);
            player.AddSpecialization(specialization);
        }

        specialization.Level = specializationLevel;
        EquipBestClothArmor(player);
        player.Health = player.MaxHealth;
        player.Mana = player.MaxMana;
    }

    private static void EquipBestClothArmor(GamePlayer player)
    {
        foreach (eInventorySlot slot in new[]
                 {
                     eInventorySlot.HeadArmor,
                     eInventorySlot.HandsArmor,
                     eInventorySlot.FeetArmor,
                     eInventorySlot.TorsoArmor,
                     eInventorySlot.LegsArmor,
                     eInventorySlot.ArmsArmor
                 })
        {
            var armor = new DbInventoryItem
            {
                Id_nb = $"gamelab-{player.InternalID}-{slot}-cloth",
                Name = $"GameLab level {player.Level} cloth",
                Item_Type = (int)slot,
                Object_Type = (int)eObjectType.Cloth,
                Level = player.Level,
                DPS_AF = player.Level,
                SPD_ABS = 0,
                Quality = 100,
                MaxCondition = 50_000,
                Condition = 50_000,
                MaxDurability = 50_000,
                Realm = (int)player.Realm,
                IsNotLosingDur = true,
                IsIndestructible = true
            };
            if (!player.Inventory.AddItem(slot, armor))
                throw new InvalidOperationException($"Could not equip {player.Name}'s {slot} cloth armor.");
        }
    }

    private static void ConfigureItemBonusesAt100(GamePlayer player)
    {
        foreach (eProperty property in new[]
                 {
                     eProperty.Strength,
                     eProperty.Constitution,
                     eProperty.Dexterity,
                     eProperty.Quickness,
                     eProperty.Intelligence,
                     eProperty.Piety,
                     eProperty.Empathy,
                     eProperty.Charisma
                 })
        {
            player.ItemBonus[property] = 100;
            player.ItemBonus[eProperty.StatCapBonus_First - eProperty.Stat_First + property] = 100;
            player.ItemBonus[eProperty.MythicalStatCapBonus_First - eProperty.Stat_First + property] = 100;
        }

        player.Health = player.MaxHealth;
        player.Mana = player.MaxMana;
    }

    private static LifedrainSpellHandler CreateLifetap(
        GameLiving caster,
        int spellId,
        string name,
        int requiredLevel,
        double damage,
        int lifeDrainReturn,
        eDamageType damageType,
        string lineKey,
        string specialization,
        bool baseline)
    {
        var spell = new Spell(new DbSpell
        {
            SpellID = spellId,
            Name = name,
            Type = eSpellType.Lifedrain.ToString(),
            Target = eSpellTarget.ENEMY.ToString(),
            DamageType = (int)damageType,
            Damage = damage,
            LifeDrainReturn = lifeDrainReturn,
            CastTime = spellId == 661 ? 2.6 : 2.5,
            Power = spellId == 661 ? 22 : 37,
            Range = 1500
        }, requiredLevel);
        var line = new SpellLine(lineKey, lineKey, specialization, baseline);
        return new LifedrainSpellHandler(caster, spell, line);
    }

    private static (int Hits, string Damage) CountLifetapsToKill(
        GameLiving caster,
        GameLiving target,
        LifedrainSpellHandler handler)
    {
        int hits = 0;
        var damage = new List<int>();

        while (target.IsAlive && hits < 100)
        {
            AttackData attackData = handler.CalculateDamageToTarget(target);
            damage.Add(attackData.Damage + attackData.CriticalDamage);
            caster.DealDamage(attackData);
            hits++;
        }

        Assert.False(target.IsAlive);
        return (hits, string.Join(", ", damage));
    }

    private static ISpellHandler CreateSpellHandler(GameLiving caster, eSpellType spellType)
    {
        var spell = new Spell(new DbSpell
        {
            SpellID = 990_100 + (int)spellType,
            Name = $"GameLab {spellType}",
            Type = spellType.ToString(),
            Target = eSpellTarget.ENEMY.ToString(),
            DamageType = (int)eDamageType.Body,
            Damage = 100
        }, requiredLevel: caster.Level);
        var line = new SpellLine("GameLab damage", "GameLab damage", "GameLab", true);

        return spellType is eSpellType.DamageOverTime
            ? new DoTSpellHandler(caster, spell, line)
            : new DirectDamageSpellHandler(caster, spell, line);
    }
}
