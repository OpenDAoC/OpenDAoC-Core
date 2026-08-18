using System.Reflection;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerClass;
using DOL.GS.RealmAbilities;
using DOL.GS.Spells;
using DOL.GS.Styles;
using DOL.Language;

namespace Blackthorn.GameServer.IntegrationTests.Infrastructure;

public sealed class GameplayScenario
{
    private const int TestRegionId = 1;
    private const int CastTimeMilliseconds = 3000;

    private static readonly BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    private GameplayScenario()
    {
        GameLiving.LoadCalculators();
        DOL.GS.ServerProperties.Properties.PVP_MELEE_DAMAGE = 1;
        DOL.GS.ServerProperties.Properties.PVE_MELEE_DAMAGE = 1;
        LanguageMgr.LoadTestDouble(new PassthroughLanguageMgr());
    }

    public static GameplayScenario Start()
    {
        BlackthornTestServer.EnsureStarted();
        return new GameplayScenario();
    }

    public ScenarioPlayerBuilder CreatePlayer(string name)
    {
        return new ScenarioPlayerBuilder(this, name);
    }

    public void PlaceFacing(GamePlayer left, GamePlayer right)
    {
        left.ObjectState = GameObject.eObjectState.Active;
        left.CurrentRegionID = TestRegionId;
        left.X = 1000;
        left.Y = 1000;
        left.Z = 0;
        left.Heading = 0;
        left.TargetObject = right;

        right.ObjectState = GameObject.eObjectState.Active;
        right.CurrentRegionID = TestRegionId;
        right.X = 1010;
        right.Y = 1000;
        right.Z = 0;
        right.Heading = 2048;
        right.TargetObject = left;
    }

    public void UseRealmAbility(GamePlayer player, string abilityName)
    {
        if (IsMasteryOfConcentration(abilityName))
        {
            var ability = new MasteryofConcentrationAbility(new DbAbility
            {
                KeyName = "MasteryofConcentration",
                Name = "Mastery of Concentration",
                IconID = 3006
            }, level: 1);

            ability.Execute(player);
            return;
        }

        throw new NotSupportedException($"The gameplay scenario harness does not know how to use realm ability '{abilityName}' yet.");
    }

    public SpellHandler BeginCasting(GamePlayer caster, string spellName)
    {
        var spell = new Spell(new DbSpell
        {
            SpellID = 990001,
            Name = spellName,
            Description = "Scenario spell used to test interrupt behavior.",
            Target = eSpellTarget.ENEMY.ToString(),
            Type = eSpellType.DirectDamage.ToString(),
            CastTime = CastTimeMilliseconds / 1000.0,
            Range = 1500,
            Damage = 1,
            DamageType = (int)eDamageType.Heat,
            ClientEffect = 1,
            Icon = 1,
            TooltipId = 1
        }, requiredLevel: caster.Level);

        var spellLine = new SpellLine("Scenario Spells", "Scenario Spells", "Scenario", true);
        var handler = new SpellHandler(caster, spell, spellLine)
        {
            Target = caster.TargetObject as GameLiving
        };

        AttachCastingHandler(caster, handler);
        return handler;
    }

    public void MeleeAttack(GamePlayer attacker, GamePlayer target)
    {
        target.StartInterruptTimer(target.SpellInterruptDuration, AttackData.eAttackType.MeleeOneHand, attacker);
    }

    public void EquipOneHandSlashingWeapon(GamePlayer player)
    {
        var weapon = new DbInventoryItem
        {
            Id_nb = $"{player.Name}-scenario-sword",
            Name = "Scenario Sword",
            Item_Type = (int)eInventorySlot.RightHandWeapon,
            Object_Type = (int)eObjectType.Sword,
            Type_Damage = (int)eDamageType.Slash,
            Hand = 1,
            Level = player.Level,
            DPS_AF = 165,
            SPD_ABS = 30,
            Quality = 100,
            MaxCondition = 50000,
            Condition = 50000,
            MaxDurability = 50000,
            IsNotLosingDur = true,
            IsIndestructible = true
        };

        player.Inventory.AddItem(eInventorySlot.RightHandWeapon, weapon);
        player.SwitchWeapon(eActiveWeaponSlot.Standard);
    }

    public void EquipChainArmor(GamePlayer player)
    {
        EquipArmor(player, eInventorySlot.HeadArmor, "scenario-head");
        EquipArmor(player, eInventorySlot.HandsArmor, "scenario-hands");
        EquipArmor(player, eInventorySlot.FeetArmor, "scenario-feet");
        EquipArmor(player, eInventorySlot.TorsoArmor, "scenario-torso");
        EquipArmor(player, eInventorySlot.LegsArmor, "scenario-legs");
        EquipArmor(player, eInventorySlot.ArmsArmor, "scenario-arms");
    }

    private static void EquipArmor(GamePlayer player, eInventorySlot slot, string id)
    {
        player.Inventory.AddItem(slot, new DbInventoryItem
        {
            Id_nb = $"{player.Name}-{id}",
            Name = id,
            Item_Type = (int)slot,
            Object_Type = (int)eObjectType.Chain,
            Level = player.Level,
            DPS_AF = player.Level * 2,
            SPD_ABS = 27,
            Quality = 100,
            MaxCondition = 50000,
            Condition = 50000,
            MaxDurability = 50000,
            Realm = (int)player.Realm,
            IsNotLosingDur = true,
            IsIndestructible = true
        });
    }

    public MeleeDamageSnapshot MeasureMeleeDamage(GamePlayer attacker, GamePlayer target)
    {
        PlaceFacing(attacker, target);

        var weapon = attacker.ActiveWeapon;
        if (weapon == null)
            throw new InvalidOperationException($"{attacker.Name} has no active weapon.");

        var interval = attacker.attackComponent.AttackSpeed(weapon, attacker.ActiveLeftWeapon);
        /*var action = new WeaponAction(attacker, target, weapon, attacker.ActiveLeftWeapon, attacker.Effectiveness, interval, combatStyle: null);
        var attack = attacker.attackComponent.MakeAttack(action, target, weapon, style: null, attacker.Effectiveness, interval);

        return new MeleeDamageSnapshot(
            Damage: attack.Damage,
            BaseDamage: attack.BaseDamage,
            BaseDamageCap: attack.BaseDamageCap,
            AttackResult: attack.AttackResult,
            Strength: attacker.GetModified(eProperty.Strength),
            WeaponSkill: attacker.GetWeaponSkill(weapon));*/
        return null;
    }

    public void ApplyStrengthBuff(GamePlayer player, int amount)
    {
        player.BaseBuffBonusCategory[eProperty.Strength] += amount;
    }

    public static bool IsMasteryOfConcentration(string value)
    {
        return value.Contains("mastery of concentration", StringComparison.OrdinalIgnoreCase)
            || value.Contains("moc", StringComparison.OrdinalIgnoreCase);
    }

    private static void AttachCastingHandler(GamePlayer caster, SpellHandler handler)
    {
        SetPrivateProperty(handler, "CastState", eCastState.Casting);
        SetPrivateField(handler, "_castStartTick", GameLoop.GameLoopTime);
        SetPrivateField(handler, "_castEndTick", GameLoop.GameLoopTime + CastTimeMilliseconds);
        SetPrivateField(handler, "_calculatedCastTime", (long)CastTimeMilliseconds);

        var spellHandlerProperty = caster.castingComponent.GetType().BaseType?.GetProperty("SpellHandler")
            ?? caster.castingComponent.GetType().GetProperty("SpellHandler");

        spellHandlerProperty ??= typeof(CastingComponent).GetProperty("SpellHandler");
        spellHandlerProperty!.SetValue(caster.castingComponent, handler);
    }

    private static void SetPrivateField<T>(object target, string name, T value)
    {
        target.GetType().GetField(name, PrivateInstance)!.SetValue(target, value);
    }

    private static void SetPrivateProperty<T>(object target, string name, T value)
    {
        target.GetType().GetProperty(name)!.SetValue(target, value);
    }

    public sealed class ScenarioPlayerBuilder
    {
        private readonly GameplayScenario _scenario;
        private readonly ScenarioPlayer _player;

        internal ScenarioPlayerBuilder(GameplayScenario scenario, string name)
        {
            _scenario = scenario;
            _player = new ScenarioPlayer(name);
        }

        public ScenarioPlayerBuilder AsWizard(byte level = 50)
        {
            _player.Configure(level, eRealm.Albion, (int)eCharacterClass.Wizard);
            return this;
        }

        public ScenarioPlayerBuilder AsArmsman(byte level = 50)
        {
            _player.Configure(level, eRealm.Midgard, (int)eCharacterClass.Armsman);
            return this;
        }

        public ScenarioPlayerBuilder AsWarrior(byte level = 50)
        {
            _player.Configure(level, eRealm.Midgard, (int)eCharacterClass.Warrior);
            return this;
        }

        public ScenarioPlayerBuilder AsHero(byte level = 50)
        {
            _player.Configure(level, eRealm.Hibernia, (int)eCharacterClass.Hero);
            return this;
        }

        public ScenarioPlayerBuilder WithRealmAbility(string abilityName)
        {
            if (IsMasteryOfConcentration(abilityName))
                _player.AddAbility(new MasteryofConcentrationAbility(new DbAbility
                {
                    KeyName = "MasteryofConcentration",
                    Name = "Mastery of Concentration",
                    IconID = 3006
                }, level: 1), sendUpdates: false);

            return this;
        }

        public GamePlayer Build()
        {
            _ = _scenario;
            return _player;
        }
    }

    private sealed class ScenarioPlayer : GamePlayer
    {
        public ScenarioPlayer(string name)
            : base(CreateTestClient(name), new DbCoreCharacter())
        {
            Name = name;
            UseDetailedCombatLog = true;
        }

        public void Configure(byte level, eRealm realm, int characterClassId)
        {
            Level = level;
            Realm = realm;
            SetCharacterClass(characterClassId);
            LoadClassSpecializations(false);

            foreach (var specialization in GetSpecList().Where(static spec => spec.Trainable))
            {
                specialization.Level = level;
            }
        }

        public override bool IsAlive => true;

        public override bool IsInvulnerableToAttack => false;

        /*public override double GetPseudoDouble(RandomDeckEvent deckEvent)
        {
            return 0.99;
        }

        public override double GetPseudoDoubleIncl(RandomDeckEvent deckEvent)
        {
            return 0.99;
        }*/

        public override void OnItemEquipped(DbInventoryItem item, eInventorySlot slot)
        {
        }
    }

    private static GameClient CreateTestClient(string name)
    {
        return new GameClient(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount
            {
                Language = "EN",
                Name = name,
                Password = "test",
                Characters = []
            }
        };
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

public sealed record MeleeDamageSnapshot(
    int Damage,
    double BaseDamage,
    double BaseDamageCap,
    eAttackResult AttackResult,
    int Strength,
    double WeaponSkill);
