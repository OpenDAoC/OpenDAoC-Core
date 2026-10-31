using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PlayerClass;

namespace DOL.GS
{
    public class RelicTempleCaster : GameNPC
    {
        private const byte TempleCasterLevel = 69;
        private const int TempleCasterAggroLevel = 100;
        private const int TempleCasterAggroRange = 2000;
        private const int TempleCasterSpellRadius = 1000;
        private const int TempleCasterRespawnInterval = 15 * 60 * 1000;

        public override double MaxHealthScalingFactor => base.MaxHealthScalingFactor * 1.5;

        public override int RespawnInterval
        {
            get => TempleCasterRespawnInterval;
            set => base.RespawnInterval = value;
        }

        private static readonly Spell AlbionSpell = new(CreateAlbionSpell(), 0);
        private static readonly Spell MidgardSpell = new(CreateMidgardSpell(), 0);
        private static readonly Spell HiberniaSpell = new(CreateHiberniaSpell(), 0);

        public override bool AddToWorld()
        {
            bool success = base.AddToWorld();

            if (success)
                ApplyTempleDefaults();

            return success;
        }

        public override double GetArmorAbsorb(eArmorSlot slot)
        {
            return base.GetArmorAbsorb(slot) - 0.05;
        }

        public override void Die(GameObject killer)
        {
            RelicMgr.BroadcastTempleGuardDeath(this, RelicMgr.GetNearestTemplePad(this, RelicMgr.RelicTempleLordLinkRadius));
            base.Die(killer);
        }

        public override void OnAttackEnemy(AttackData ad)
        {
            long previousLastAttackTickPvE = LastAttackTickPvE;
            long previousLastAttackTickPvP = LastAttackTickPvP;

            base.OnAttackEnemy(ad);

            if (ad?.AttackResult is eAttackResult.OutOfRange or eAttackResult.TargetNotVisible)
            {
                LastAttackTickPvE = previousLastAttackTickPvE;
                LastAttackTickPvP = previousLastAttackTickPvP;
            }
        }

        private void ApplyTempleDefaults()
        {
            GameRelicPad templePad = RelicMgr.GetNearestTemplePad(this, RelicMgr.RelicTempleLordLinkRadius);

            if (templePad != null)
                Realm = templePad.StaticRealm;
            else if (Realm == eRealm.None)
                Realm = eRealm.Albion;

            Level = TempleCasterLevel;
            Flags &= ~eFlags.PEACE;
            Name = Realm switch
            {
                eRealm.Midgard => "Relic Runemaster",
                eRealm.Hibernia => "Relic Eldritch",
                _ => "Relic Wizard"
            };

            ApplyKeepCasterModel();
            ApplyRealmEquipment();
            ApplyKeepCasterCombatTemplate();
            ApplyImmunities();
            ApplyTempleBrain();
            SetSpell();
            Health = MaxHealth;

            if (ObjectState == eObjectState.Active)
            {
                foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    player.Out.SendLivingDataUpdate(this, true);
            }
        }

        private void ApplyKeepCasterModel()
        {
            Gender = Util.Chance(50) ? eGender.Male : eGender.Female;

            ICharacterClass characterClass = Realm switch
            {
                eRealm.Midgard => new ClassRunemaster(),
                eRealm.Hibernia => new ClassEldritch(),
                _ => new ClassWizard()
            };

            int eligibleCount = 0;

            for (int i = 0; i < characterClass.EligibleRaces.Count; i++)
            {
                if (characterClass.EligibleRaces[i].GetModel(Gender) != eLivingModel.None)
                    eligibleCount++;
            }

            if (eligibleCount <= 0)
                return;

            int targetIndex = Util.Random(0, eligibleCount - 1);

            for (int i = 0; i < characterClass.EligibleRaces.Count; i++)
            {
                eLivingModel model = characterClass.EligibleRaces[i].GetModel(Gender);

                if (model == eLivingModel.None)
                    continue;

                if (targetIndex-- == 0)
                {
                    Model = (ushort) model;
                    return;
                }
            }
        }

        private void ApplyRealmEquipment()
        {
            GameNpcInventoryTemplate template = Realm switch
            {
                eRealm.Midgard => ClothingMgr.Midgard_Caster,
                eRealm.Hibernia => ClothingMgr.Hibernia_Caster,
                _ => ClothingMgr.Albion_Caster
            };

            Inventory = template.CloneTemplate();
            EquipmentTemplateID = Realm switch
            {
                eRealm.Midgard => "midgard_caster",
                eRealm.Hibernia => "hibernia_caster",
                _ => "albion_caster"
            };
            InitializeActiveWeaponFromInventory();
            SwitchWeapon(eActiveWeaponSlot.TwoHanded);
        }

        private void ApplyKeepCasterCombatTemplate()
        {
            Strength = (short) (20 + Level * 4);
            Dexterity = Level;
            Constitution = 25;
            Quickness = 40;
            Intelligence = Level;

            for (eProperty property = eProperty.Resist_First; property <= eProperty.Resist_Last; property++)
                BaseBuffBonusCategory[property] = 8;
        }

        private void ApplyImmunities()
        {
            AddAbility(SkillBase.GetAbility(GS.Abilities.ConfusionImmunity));
            AddAbility(SkillBase.GetAbility(GS.Abilities.CCImmunity));
            AddAbility(SkillBase.GetAbility(GS.Abilities.RootImmunity));
            AddAbility(SkillBase.GetAbility(GS.Abilities.MezzImmunity));
            AddAbility(SkillBase.GetAbility(GS.Abilities.StunImmunity));
        }

        private void ApplyTempleBrain()
        {
            if (Brain is RelicTempleCasterBrain templeBrain)
            {
                templeBrain.ApplyAggroDefaults();
                return;
            }

            RelicTempleCasterBrain newBrain = new();
            SetOwnBrain(newBrain);
            newBrain.ApplyAggroDefaults();
        }

        private void SetSpell()
        {
            Spell spell = Realm switch
            {
                eRealm.Midgard => MidgardSpell,
                eRealm.Hibernia => HiberniaSpell,
                _ => AlbionSpell
            };

            Spells = [GetScaledSpell(spell)];
        }

        private static DbSpell CreateAlbionSpell()
        {
            return new DbSpell
            {
                AllowAdd = false,
                CastTime = 3,
                ClientEffect = 368,
                Damage = 1000,
                Name = string.Empty,
                Description = string.Empty,
                Range = 1500,
                Radius = TempleCasterSpellRadius,
                Target = eSpellTarget.ENEMY.ToString(),
                Type = eSpellType.DirectDamageNoVariance.ToString(),
                DamageType = (int) eDamageType.Heat,
                Uninterruptible = true
            };
        }

        private static DbSpell CreateMidgardSpell()
        {
            return new DbSpell
            {
                AllowAdd = false,
                CastTime = 3,
                ClientEffect = 2958,
                Damage = 1000,
                Name = string.Empty,
                Description = string.Empty,
                Range = 1500,
                Radius = TempleCasterSpellRadius,
                Target = eSpellTarget.ENEMY.ToString(),
                Type = eSpellType.DirectDamageNoVariance.ToString(),
                DamageType = (int) eDamageType.Cold,
                Uninterruptible = true
            };
        }

        private static DbSpell CreateHiberniaSpell()
        {
            return new DbSpell
            {
                AllowAdd = false,
                CastTime = 3,
                ClientEffect = 4568,
                Damage = 1000,
                Name = string.Empty,
                Description = string.Empty,
                Range = 1500,
                Radius = TempleCasterSpellRadius,
                Target = eSpellTarget.ENEMY.ToString(),
                Type = eSpellType.DirectDamageNoVariance.ToString(),
                DamageType = (int) eDamageType.Energy,
                Uninterruptible = true
            };
        }

        private sealed class RelicTempleCasterBrain : StandardMobBrain
        {
            public override int ThinkInterval => 500;

            public RelicTempleCasterBrain()
            {
                FSM.Add(new GuardState_RETURN_TO_SPAWN(this));
            }

            public void ApplyAggroDefaults()
            {
                AggroLevel = TempleCasterAggroLevel;
                AggroRange = TempleCasterAggroRange;
            }
        }
    }
}
