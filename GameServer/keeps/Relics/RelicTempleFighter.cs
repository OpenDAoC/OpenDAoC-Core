using System;
using DOL.AI.Brain;
using DOL.GS.Keeps;
using DOL.GS.PlayerClass;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public class RelicTempleFighter : GameNPC
    {
        private const byte TempleFighterLevel = 69;
        private const int TempleFighterAggroLevel = 99;
        private const int TempleFighterAggroRange = 1000;
        private const int TempleFighterRespawnInterval = 10 * 60 * 1000;

        public override int RespawnInterval
        {
            get => TempleFighterRespawnInterval;
            set => base.RespawnInterval = value;
        }

        public override double MaxHealthScalingFactor => base.MaxHealthScalingFactor * 2;

        public override bool AddToWorld()
        {
            bool success = base.AddToWorld();

            if (success)
                ApplyTempleDefaults();

            return success;
        }

        public override void OnAttackEnemy(AttackData ad)
        {
            long previousLastAttackTickPvE = LastAttackTickPvE;
            long previousLastAttackTickPvP = LastAttackTickPvP;

            if (ad != null && ad.Attacker == this && ad.IsMeleeAttack)
            {
                ad.Damage *= 2;
                ad.CriticalDamage *= 2;
                ad.StyleDamage *= 2;
                ad.BaseDamage *= 2;
                ad.BaseDamageCap *= 2;
            }

            base.OnAttackEnemy(ad);

            if (ad?.AttackResult is eAttackResult.OutOfRange or eAttackResult.TargetNotVisible)
            {
                LastAttackTickPvE = previousLastAttackTickPvE;
                LastAttackTickPvP = previousLastAttackTickPvP;
            }
        }

        public override void Die(GameObject killer)
        {
            RelicMgr.BroadcastTempleGuardDeath(this, RelicMgr.GetNearestTemplePad(this, RelicMgr.RelicTempleLordLinkRadius));
            base.Die(killer);
        }

        private void ApplyTempleDefaults()
        {
            GameRelicPad templePad = RelicMgr.GetNearestTemplePad(this, RelicMgr.RelicTempleLordLinkRadius);

            if (templePad != null)
                Realm = templePad.StaticRealm;
            else if (Realm == eRealm.None)
                Realm = eRealm.Albion;

            Level = TempleFighterLevel;
            Flags &= ~eFlags.PEACE;
            Name = Realm switch
            {
                eRealm.Midgard => "Huscarl",
                eRealm.Hibernia => "Guardian",
                _ => "Armsman"
            };

            ApplyKeepFighterModel();
            ApplyRealmEquipment();
            ApplyKeepFighterCombatTemplate();
            ApplyTempleBrain();
            Health = MaxHealth;

            if (ObjectState == eObjectState.Active)
            {
                foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    player.Out.SendLivingDataUpdate(this, true);
            }
        }

        private void ApplyKeepFighterModel()
        {
            Gender = Util.Chance(50) ? eGender.Male : eGender.Female;

            ICharacterClass characterClass = Realm switch
            {
                eRealm.Midgard => new ClassWarrior(),
                eRealm.Hibernia => new ClassHero(),
                _ => new ClassArmsman()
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
                eRealm.Midgard => ClothingMgr.Midgard_Fighter,
                eRealm.Hibernia => ClothingMgr.Hibernia_Fighter,
                _ => ClothingMgr.Albion_Fighter
            };

            Inventory = template.CloneTemplate();
            EquipmentTemplateID = Realm switch
            {
                eRealm.Midgard => "midgard_fighter",
                eRealm.Hibernia => "hibernia_fighter",
                _ => "albion_fighter"
            };
            InitializeActiveWeaponFromInventory();

            if (Util.Chance(50))
                SwitchWeapon(eActiveWeaponSlot.TwoHanded);
            else
                SwitchWeapon(eActiveWeaponSlot.Standard);
        }

        private void ApplyKeepFighterCombatTemplate()
        {
            Strength = (short) Math.Max(1, Properties.GUARD_AUTOSET_STR_BASE + Level * Properties.GUARD_AUTOSET_STR_MULTIPLIER);
            Constitution = (short) Math.Max(1, Properties.GUARD_AUTOSET_CON_BASE + Level * Properties.GUARD_AUTOSET_CON_MULTIPLIER);
            Dexterity = (short) Math.Max(1, Properties.GUARD_AUTOSET_DEX_BASE + Level * Properties.GUARD_AUTOSET_DEX_MULTIPLIER);
            Quickness = (short) Math.Max(1, Properties.GUARD_AUTOSET_QUI_BASE + Level * Properties.GUARD_AUTOSET_QUI_MULTIPLIER);
            Intelligence = (short) Math.Max(1, Properties.GUARD_AUTOSET_INT_BASE + Level * Properties.GUARD_AUTOSET_INT_MULTIPLIER);

            for (eProperty property = eProperty.Resist_First; property <= eProperty.Resist_Last; property++)
                BaseBuffBonusCategory[property] = 26;

            BlockChance = 10;
            EvadeChance = 0;
            ParryChance = 10;

            if (Realm != eRealm.Albion)
            {
                EvadeChance = 5;
                ParryChance = 5;
            }

            MaxSpeedBase = 350;
        }

        private void ApplyTempleBrain()
        {
            if (Brain is RelicTempleFighterBrain templeBrain)
            {
                templeBrain.ApplyAggroDefaults();
                return;
            }

            RelicTempleFighterBrain newBrain = new();
            SetOwnBrain(newBrain);
            newBrain.ApplyAggroDefaults();
        }

        private sealed class RelicTempleFighterBrain : StandardMobBrain
        {
            public override int ThinkInterval => 500;

            public RelicTempleFighterBrain()
            {
                FSM.Add(new GuardState_RETURN_TO_SPAWN(this));
            }

            public void ApplyAggroDefaults()
            {
                AggroLevel = TempleFighterAggroLevel;
                AggroRange = TempleFighterAggroRange;
            }
        }
    }
}
