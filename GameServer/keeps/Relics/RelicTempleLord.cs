using System;
using System.Reflection;
using DOL.AI.Brain;
using DOL.GS.Keeps;
using DOL.GS.PlayerClass;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
    public class RelicTempleLord : GameNPC
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private const byte TempleLordLevel = 79;
        private const int TempleLordTetherRange = 1000;
        private const int TempleLordReturnRadius = 25;
        private const int TempleLordAggroLevel = 100;
        private const int TempleLordAggroRange = 500;
        private const int TempleLordRespawnInterval = 10 * 60 * 1000;
        private bool _isReturningFromTether;
        private bool _notifyGateOnNextAddToWorld;

        public GameRelicPad TemplePad { get; internal set; }

        internal bool IsWalkingBackImmunityActive =>
            IsImmuneWalkingBack && (!_isReturningFromTether || !IsWithinTempleReturnRadius);

        public override double MaxHealthScalingFactor => base.MaxHealthScalingFactor * 5;

        public override int RealmPointsValue => 0;

        public override int BountyPointsValue => 0;

        public override long ExperienceValue => 0;

        public override long MoneyValue => 0;

        public override int RespawnInterval
        {
            get => TempleLordRespawnInterval;
            set => base.RespawnInterval = value;
        }

        public override bool AddToWorld()
        {
            bool success = base.AddToWorld();

            if (success)
            {
                RelicMgr.RegisterTempleLord(this);

                if (TemplePad == null)
                    ApplyTempleDefaults();

                // Keep the tether invariant across respawns and template reloads.
                TetherRange = TempleLordTetherRange;

                if (_notifyGateOnNextAddToWorld)
                {
                    _notifyGateOnNextAddToWorld = false;
                    RelicGateMgr.OnTempleLordRespawned(this);
                }
            }

            return success;
        }

        public override void Die(GameObject killer)
        {
            EndTetherReturn();
            _notifyGateOnNextAddToWorld = true;

            if (TemplePad != null && log.IsInfoEnabled)
                log.Info($"Relic temple lord {Name} has fallen. {TemplePad.Name} is vulnerable until the lord respawns.");

            RelicMgr.BroadcastTempleGuardDeath(this, TemplePad);
            RelicGateMgr.OnTempleLordDied(this);

            base.Die(killer);
        }

        public override void DeleteFromDatabase()
        {
            RelicMgr.UnregisterTempleLord(this);
            base.DeleteFromDatabase();
        }

        internal void ApplyTemplePadBinding(GameRelicPad templePad)
        {
            if (templePad == null)
                return;

            Realm = templePad.StaticRealm;
            Name = Realm switch
            {
                eRealm.Albion => $"Lord {templePad.Name}",
                eRealm.Midgard => $"Jarl {templePad.Name}",
                eRealm.Hibernia => $"Chieftain {templePad.Name}",
                _ => Name
            };

            ApplyTempleDefaults();

            if (ObjectState == eObjectState.Active)
            {
                foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    player.Out.SendLivingDataUpdate(this, true);
            }
        }

        private void ApplyRealmEquipment()
        {
            GameNpcInventoryTemplate template = Realm switch
            {
                eRealm.Albion => ClothingMgr.Albion_Lord,
                eRealm.Midgard => ClothingMgr.Midgard_Lord,
                eRealm.Hibernia => ClothingMgr.Hibernia_Lord,
                _ => null
            };

            if (template == null)
                return;

            Inventory = template.CloneTemplate();
            EquipmentTemplateID = Realm switch
            {
                eRealm.Albion => "albion_lord",
                eRealm.Midgard => "midgard_lord",
                eRealm.Hibernia => "hibernia_lord",
                _ => EquipmentTemplateID
            };
            InitializeActiveWeaponFromInventory();
        }

        private void ApplyTempleDefaults()
        {
            Level = TempleLordLevel;
            TetherRange = TempleLordTetherRange;
            Flags &= ~eFlags.PEACE;
            ApplyKeepLordModel();
            ApplyRealmEquipment();
            ApplyKeepLordCombatTemplate();
            ApplyTempleBrain();
            Health = MaxHealth;
        }

        private bool IsWithinTempleReturnRadius => IsWithinRadius(SpawnPoint, TempleLordReturnRadius);

        private void ApplyKeepLordModel()
        {
            Gender = Util.Chance(50) ? eGender.Male : eGender.Female;

            ICharacterClass characterClass = Realm switch
            {
                eRealm.Albion => new ClassArmsman(),
                eRealm.Midgard => new ClassWarrior(),
                eRealm.Hibernia => new ClassHero(),
                _ => new DefaultCharacterClass()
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

        private void ApplyKeepLordCombatTemplate()
        {
            Strength = (short) Math.Max(1, Properties.LORD_AUTOSET_STR_BASE + Level * Properties.LORD_AUTOSET_STR_MULTIPLIER);
            Constitution = (short) Math.Max(1, Properties.LORD_AUTOSET_CON_BASE + Level * Properties.LORD_AUTOSET_CON_MULTIPLIER);
            Dexterity = (short) Math.Max(1, Properties.LORD_AUTOSET_DEX_BASE + Level * Properties.LORD_AUTOSET_DEX_MULTIPLIER);
            Quickness = (short) Math.Max(1, Properties.LORD_AUTOSET_QUI_BASE + Level * Properties.LORD_AUTOSET_QUI_MULTIPLIER);
            Intelligence = (short) Math.Max(1, Properties.LORD_AUTOSET_INT_BASE + Level * Properties.LORD_AUTOSET_INT_MULTIPLIER);

            for (eProperty property = eProperty.Resist_First; property <= eProperty.Resist_Last; property++)
                BaseBuffBonusCategory[property] = 40;

            BlockChance = 15;
            ParryChance = 15;
            EvadeChance = 0;

            if (Realm != eRealm.Albion)
            {
                EvadeChance = 10;
                ParryChance = 5;
            }

            MaxSpeedBase = 350;
            AddLordHealSpell();
            AddAbility(SkillBase.GetAbility(GS.Abilities.ConfusionImmunity));
        }

        private void ApplyTempleBrain()
        {
            if (Brain is RelicTempleLordBrain templeBrain)
            {
                templeBrain.ApplyAggroDefaults();
                return;
            }

            RelicTempleLordBrain newBrain = new();
            SetOwnBrain(newBrain);
            newBrain.ApplyAggroDefaults();
        }

        private bool TryReturnFromTether(StandardMobBrain brain)
        {
            if (!IsAlive)
                return false;

            if (_isReturningFromTether)
            {
                if (IsWithinTempleReturnRadius)
                {
                    EndTetherReturn();
                    brain.ClearAggroList();
                    brain.FSM?.SetCurrentState(eFSMStateType.IDLE);
                    TurnTo(SpawnHeading);
                    return true;
                }

                if (brain.FSM?.GetCurrentState()?.StateType != eFSMStateType.RETURN_TO_SPAWN)
                {
                    brain.ClearAggroList();
                    brain.FSM?.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
                }

                IsImmuneWalkingBack = true;
                return false;
            }

            if (!IsOutOfTetherRange)
                return false;

            _isReturningFromTether = true;
            IsImmuneWalkingBack = true;
            StopAttack();
            TargetObject = null;
            Health = MaxHealth;

            foreach (ECSGameEffect effect in effectListComponent.GetEffects())
            {
                if (effect.SpellHandler?.Spell?.IsHarmful == true)
                    effect.End();
            }

            brain.ClearAggroList();
            brain.FSM?.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
            ReturnToSpawnPoint(NpcMovementComponent.DEFAULT_WALK_SPEED);
            return true;
        }

        private void EndTetherReturn()
        {
            _isReturningFromTether = false;
            IsImmuneWalkingBack = false;
        }

        private void AddLordHealSpell()
        {
            Spells.Clear();

            Spell spell = Realm switch
            {
                eRealm.Albion => GuardSpellDB.AlbLordHealSpell,
                eRealm.Midgard => GuardSpellDB.MidLordHealSpell,
                eRealm.Hibernia => GuardSpellDB.HibLordHealSpell,
                _ => GuardSpellDB.AlbLordHealSpell
            };

            if (spell != null)
                Spells.Add(spell);
        }

        private sealed class RelicTempleLordBrain : StandardMobBrain
        {
            public override int ThinkInterval => 500;

            public override void AddToAggroList(GameLiving living, long aggroAmount = 0, bool ignoreConfusion = false)
            {
                if (Body is RelicTempleLord lord && lord._isReturningFromTether)
                    return;

                base.AddToAggroList(living, aggroAmount, ignoreConfusion);
            }

            public void ApplyAggroDefaults()
            {
                AggroLevel = TempleLordAggroLevel;
                AggroRange = TempleLordAggroRange;
            }

            public override void Think()
            {
                if (Body is RelicTempleLord lord && lord.TryReturnFromTether(this))
                    return;

                base.Think();
            }
        }
    }
}
