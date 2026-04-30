using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerClass;
using DOL.GS.Styles;
using DOL.Language;
using System.Linq;
using Xunit.Abstractions;

namespace Blackthorn.GameServer.IntegrationTests;

[Collection("game-server")]
public sealed class BolsterMeleeDamageTests
{
    private const byte HeroTargetLevel = 35;
    private const int TestRegionId = 1;
    private const int TargetX = 1010;
    private const int TargetY = 1000;
    private const int TargetZ = 0;

    private static readonly string[] ArmsmanSpecs =
    {
        Specs.Slash,
        Specs.Crush,
        Specs.Thrust,
        Specs.Polearms,
        Specs.Shields,
        Specs.Parry,
        Specs.Crossbow
    };

    private readonly ITestOutputHelper _output;

    public BolsterMeleeDamageTests(ITestOutputHelper output)
    {
        _output = output;
        LanguageMgr.LoadTestDouble(new PassthroughLanguageMgr());
    }

    private static GameClient CreateTestClient()
    {
        return new GameClient(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount
            {
                Language = "EN",
                Name = "test",
                Password = "test",
                Characters = []
            }
        };
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Thidranki_bolster_normalizes_melee_weapon_damage_for_subcap_players()
    {
        GameLiving.LoadCalculators();
        DOL.GS.ServerProperties.Properties.PVP_MELEE_DAMAGE = 1;
        DOL.GS.ServerProperties.Properties.PVE_MELEE_DAMAGE = 1;
        var players = new[]
        {
            CreateArmsman(10),
            CreateArmsman(20),
            CreateArmsman(30)
        };

        foreach (var player in players)
        {
            Assert.False(player.Bolstered);
            Assert.IsType<ClassArmsman>(player.CharacterClass);

            EquipWeapon(player, CreateTestWeapon());
        }

        var weapon = players[0].ActiveWeapon;
        Assert.NotNull(weapon);
        WriteLine($"Weapon: itemType={weapon.Item_Type}, objectType={weapon.Object_Type}, level={weapon.Level}, dpsAf={weapon.DPS_AF}, speed={weapon.SPD_ABS}, quality={weapon.Quality}, condition={weapon.ConditionPercent}");

        var baselines = players
            .Select(player => new DamageSnapshot(player, MeasureAttack(player)))
            .ToArray();

        foreach (var baseline in baselines)
        {
            WritePlayerSnapshot($"Level {baseline.Player.Level} baseline", baseline);
        }

        foreach (var player in players)
        {
            player.SetBolstered(true);
        }

        var bolstered = players
            .Select(player => new DamageSnapshot(player, MeasureAttack(player)))
            .ToArray();

        foreach (var snapshot in bolstered)
        {
            WritePlayerSnapshot($"Level {snapshot.Player.Level} bolstered", snapshot);
        }

        var referenceBolstered = bolstered[0];
        foreach (var snapshot in bolstered.Skip(1))
        {
            WriteLine($"Bolstered damage cap delta (lvl{referenceBolstered.Player.Level}-lvl{snapshot.Player.Level}): {(referenceBolstered.BaseDamageCap - snapshot.BaseDamageCap):F3}");
            WriteLine($"Bolstered damage delta (lvl{referenceBolstered.Player.Level}-lvl{snapshot.Player.Level}): {referenceBolstered.Damage - snapshot.Damage}");
        }

        foreach (var snapshot in bolstered)
        {
            Assert.True(snapshot.Player.Bolstered);
            Assert.Equal((byte)35, snapshot.Player.LevelToUse);
            Assert.True(snapshot.Attack.IsHit, $"Expected a resolved melee attack, got {snapshot.Attack.AttackResult}.");
            Assert.True(snapshot.Attack.AttackResult is eAttackResult.HitUnstyled or eAttackResult.HitStyle, $"Expected a successful hit, got {snapshot.Attack.AttackResult}.");

            var baseline = baselines.Single(entry => entry.Player == snapshot.Player);
            Assert.True(snapshot.BaseDamageCap > baseline.BaseDamageCap);
        }

        foreach (var snapshot in bolstered.Skip(1))
        {
            Assert.Equal(referenceBolstered.Damage, snapshot.Damage);
            Assert.Equal(referenceBolstered.BaseDamageCap, snapshot.BaseDamageCap, 3);
        }
    }

    private ForcedBolsterPlayer CreateArmsman(byte level)
    {
        var player = new ForcedBolsterPlayer();
        player.ConfigureAsArmsman(level);
        return player;
    }

    private AttackData MeasureAttack(ForcedBolsterPlayer player)
    {
        var target = CreateHeroTarget();
        PrepareCombatants(player, target);

        var weapon = player.ActiveWeapon;
        Assert.NotNull(weapon);

        var interval = player.attackComponent.AttackSpeed(weapon, player.ActiveLeftWeapon);
        var action = new WeaponAction(player, target, weapon, player.ActiveLeftWeapon, player.Effectiveness, interval, combatStyle: null);
        return player.attackComponent.MakeAttack(action, target, weapon, style: null, player.Effectiveness, interval, dualWield: false);
    }

    private HeroTargetPlayer CreateHeroTarget()
    {
        var target = new HeroTargetPlayer();
        target.ConfigureAsHeroTarget(HeroTargetLevel);

        EquipArmor(target, eInventorySlot.HeadArmor, "hero-head");
        EquipArmor(target, eInventorySlot.HandsArmor, "hero-hands");
        EquipArmor(target, eInventorySlot.FeetArmor, "hero-feet");
        EquipArmor(target, eInventorySlot.TorsoArmor, "hero-torso");
        EquipArmor(target, eInventorySlot.LegsArmor, "hero-legs");
        EquipArmor(target, eInventorySlot.ArmsArmor, "hero-arms");

        return target;
    }

    private void PrepareCombatants(ForcedBolsterPlayer player, HeroTargetPlayer target)
    {
        player.ObjectState = GameObject.eObjectState.Active;
        player.CurrentRegionID = TestRegionId;
        player.X = 1000;
        player.Y = 1000;
        player.Z = 0;
        player.Heading = 0;
        player.TargetObject = target;

        target.ObjectState = GameObject.eObjectState.Active;
        target.CurrentRegionID = TestRegionId;
        target.X = TargetX;
        target.Y = TargetY;
        target.Z = TargetZ;
        target.Heading = 2048;
    }

    private static DbInventoryItem CreateTestWeapon()
    {
        return new DbInventoryItem
        {
            Id_nb = "bolster-test-weapon",
            Name = "Bolster Test Weapon",
            Item_Type = (int)eInventorySlot.RightHandWeapon,
            Object_Type = (int)eObjectType.SlashingWeapon,
            Type_Damage = (int)eDamageType.Slash,
            Hand = 1,
            Level = 20,
            DPS_AF = 200,
            SPD_ABS = 30,
            Quality = 100,
            MaxCondition = 50000,
            Condition = 50000,
            MaxDurability = 50000,
            IsNotLosingDur = true,
            IsIndestructible = true
        };
    }

    private static void EquipWeapon(ForcedBolsterPlayer player, DbInventoryItem weapon)
    {
        Assert.True(player.Inventory.AddItem(eInventorySlot.RightHandWeapon, weapon));
        player.SwitchWeapon(eActiveWeaponSlot.Standard);
    }

    private static void EquipArmor(HeroTargetPlayer player, eInventorySlot slot, string id)
    {
        Assert.True(player.Inventory.AddItem(slot, new DbInventoryItem
        {
            Id_nb = id,
            Name = id,
            Item_Type = (int)slot,
            Object_Type = (int)eObjectType.Scale,
            Level = HeroTargetLevel,
            DPS_AF = HeroTargetLevel * 2,
            SPD_ABS = 27,
            Quality = 100,
            MaxCondition = 50000,
            Condition = 50000,
            MaxDurability = 50000,
            Realm = (int)eRealm.Hibernia,
            IsNotLosingDur = true,
            IsIndestructible = true
        }));
    }

    private void WritePlayerSnapshot(string label, DamageSnapshot snapshot)
    {
        var targetPlayer = snapshot.Attack.Target as GamePlayer;
        WriteLine(
            $"{label}: class={snapshot.Player.CharacterClass.Name}, realm={snapshot.Player.Realm}, level={snapshot.Player.Level}, specs={snapshot.Player.GetSpecSummary()}, effectiveness={snapshot.Player.Effectiveness:F3}, bolstered={snapshot.Player.Bolstered}, bolsterType={snapshot.Player.BolsterType}, bolsterLevel={snapshot.Player.BolsterLevel}, levelToUse={snapshot.Player.LevelToUse}, result={snapshot.Attack.AttackResult}, damage={snapshot.Damage}, baseDamage={snapshot.Attack.BaseDamage:F3}, damageCap={snapshot.BaseDamageCap:F3}, armorHit={snapshot.Attack.ArmorHitLocation}, targetClass={targetPlayer?.CharacterClass?.Name}, targetRealm={snapshot.Attack.Target?.Realm}, targetLevel={snapshot.Attack.Target?.LevelToUse}");
    }

    private void WriteLine(string message)
    {
        _output.WriteLine(message);
        Console.WriteLine(message);
    }

    private sealed class ForcedBolsterPlayer : GamePlayer
    {
        private bool _bolstered;

        public ForcedBolsterPlayer()
            : base(CreateTestClient(), new DbCoreCharacter())
        {
        }

        public void SetBolstered(bool bolstered)
        {
            _bolstered = bolstered;
        }

        public void ConfigureAsArmsman(byte level)
        {
            Name = $"Armsman {level}";
            Level = level;
            SetCharacterClass((int)eCharacterClass.Armsman);
            Realm = eRealm.Midgard;
            LoadClassSpecializations(false);
            UseDetailedCombatLog = true;
           // SpecLock = 1.25;

            foreach (var specName in ArmsmanSpecs)
            {
                var specialization = ResolveSpecialization(specName);
                if (specialization == null)
                {
                    continue;
                }

                specialization.Level = level;

                if (HasSpecialization(specialization.KeyName))
                {
                    GetSpecializationByName(specialization.KeyName).Level = level;
                }
                else
                {
                    AddSpecialization(specialization, false);
                }
            }
        }

        private static Specialization ResolveSpecialization(string specName)
        {
            try
            {
                var specialization = SkillBase.GetSpecialization(specName, true);
                if (specialization is not UntrainableSpecialization)
                {
                    return specialization;
                }
            }
            catch
            {
            }

            return new Specialization(specName, specName, 0);
        }

        public string GetSpecSummary()
        {
            return string.Join(", ", GetSpecList()
                .Where(spec => spec.Trainable)
                .OrderBy(spec => spec.Name)
                .Select(spec => $"{spec.Name}={spec.Level}"));
        }

        public override bool Bolstered => _bolstered;

        public override EBolsterType BolsterType => _bolstered ? EBolsterType.Thidranki : EBolsterType.None;

        public override byte BolsterLevel => _bolstered ? (byte)35 : Level;

        public override byte LevelToUse => _bolstered ? (byte)35 : Level;

        public override bool IsAlive => true;

        public override bool IsInvulnerableToAttack => false;

        public override double GetWeaponSkill(DbInventoryItem weapon)
        {
            return LevelToUse * 18 + WeaponSpecLevel(weapon) * 8;
        }

        public override double GetPseudoDouble(RandomDeckEvent deckEvent)
        {
            return 0.99;
        }

        public override double GetPseudoDoubleIncl(RandomDeckEvent deckEvent)
        {
            return 0.99;
        }

        public override void OnItemEquipped(DbInventoryItem item, eInventorySlot slot)
        {
        }
    }

    private sealed class HeroTargetPlayer : GamePlayer
    {
        public HeroTargetPlayer()
            : base(CreateTestClient(), new DbCoreCharacter())
        {
        }

        public void ConfigureAsHeroTarget(byte level)
        {
            Name = $"Hero {level}";
            Level = level;
            Realm = eRealm.Hibernia;
            SetCharacterClass((int)eCharacterClass.Hero);
            LoadClassSpecializations(false);
            UseDetailedCombatLog = true;
        }

        public override bool IsAlive => true;

        public override bool IsInvulnerableToAttack => false;

        public override double GetPseudoDouble(RandomDeckEvent deckEvent)
        {
            return 0.99;
        }

        public override double GetPseudoDoubleIncl(RandomDeckEvent deckEvent)
        {
            return 0.99;
        }

        public override void OnItemEquipped(DbInventoryItem item, eInventorySlot slot)
        {
        }
    }

    private sealed record DamageSnapshot(ForcedBolsterPlayer Player, AttackData Attack)
    {
        public int Damage => Attack.Damage;
        public double BaseDamageCap => Attack.BaseDamageCap;
    }

    private sealed class PassthroughLanguageMgr : LanguageMgr
    {
        protected override bool TryGetRawTranslation(out DbLanguageSystem translationObject, string language, string translationId)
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