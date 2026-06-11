using System;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PlayerClass;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public class RelicTempleHealer : GameNPC
    {
        private const byte TempleHealerLevel = 69;
        private const int TempleHealerAggroLevel = 100;
        private const int TempleHealerAggroRange = 500;
        private const int TempleHealerScanRange = 3500;
        private const int TempleHealerHealRange = 2000;
        private const int TempleHealerMaxChaseRangeFromSpawn = 5000;
        private const int TempleHealerHealScanInterval = 1000;
        private const int TempleHealerFollowSlack = 50;
        private const int TempleHealerRespawnInterval = 5 * 60 * 1000;

        public override int RespawnInterval
        {
            get => TempleHealerRespawnInterval;
            set => base.RespawnInterval = value;
        }
        
        private static readonly Spell AlbionHealSpell = new(CreateAlbionHealSpell(), 0);
        private static readonly Spell MidgardHealSpell = new(CreateMidgardHealSpell(), 0);
        private static readonly Spell HiberniaHealSpell = new(CreateHiberniaHealSpell(), 0);
        private GameLiving _pendingHealTarget;

        public override bool AddToWorld()
        {
            bool success = base.AddToWorld();

            if (success)
                ApplyTempleDefaults();

            return success;
        }

        public override void Die(GameObject killer)
        {
            RelicMgr.BroadcastTempleGuardDeath(this, RelicMgr.GetNearestTemplePad(this, RelicMgr.RelicTempleLordLinkRadius));
            base.Die(killer);
        }

        public override void OnCastSpellLosCheckFail(GameObject target)
        {
            if (target is GameLiving livingTarget && livingTarget == _pendingHealTarget)
            {
                FollowHealTarget(livingTarget, moveIntoLos: true);
                return;
            }

            base.OnCastSpellLosCheckFail(target);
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

            Level = TempleHealerLevel;
            Flags &= ~eFlags.PEACE;
            Name = Realm switch
            {
                eRealm.Midgard => "Healer",
                eRealm.Hibernia => "Druid",
                _ => "Cleric"
            };

            ApplyKeepHealerModel();
            ApplyRealmEquipment();
            ApplyKeepHealerCombatTemplate();
            ApplyTempleBrain();
            SetSpells();
            Health = MaxHealth;

            if (ObjectState == eObjectState.Active)
            {
                foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    player.Out.SendLivingDataUpdate(this, true);
            }
        }

        private void ApplyKeepHealerModel()
        {
            Gender = Util.Chance(50) ? eGender.Male : eGender.Female;

            ICharacterClass characterClass = Realm switch
            {
                eRealm.Midgard => new ClassHealer(),
                eRealm.Hibernia => new ClassDruid(),
                _ => new ClassCleric()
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
                eRealm.Midgard => ClothingMgr.Midgard_Healer,
                eRealm.Hibernia => ClothingMgr.Hibernia_Healer,
                _ => ClothingMgr.Albion_Healer
            };

            Inventory = template.CloneTemplate();
            EquipmentTemplateID = Realm switch
            {
                eRealm.Midgard => "midgard_healer",
                eRealm.Hibernia => "hibernia_healer",
                _ => "albion_healer"
            };
            InitializeActiveWeaponFromInventory();
        }

        private void ApplyKeepHealerCombatTemplate()
        {
            Strength = (short) Math.Max(1, Properties.GUARD_AUTOSET_STR_BASE + Level * Properties.GUARD_AUTOSET_STR_MULTIPLIER);
            Constitution = (short) Math.Max(1, Properties.GUARD_AUTOSET_CON_BASE + Level * Properties.GUARD_AUTOSET_CON_MULTIPLIER);
            Dexterity = (short) Math.Max(1, Properties.GUARD_AUTOSET_DEX_BASE + Level * Properties.GUARD_AUTOSET_DEX_MULTIPLIER);
            Quickness = (short) Math.Max(1, Properties.GUARD_AUTOSET_QUI_BASE + Level * Properties.GUARD_AUTOSET_QUI_MULTIPLIER);
            Intelligence = (short) Math.Max(1, Properties.GUARD_AUTOSET_INT_BASE + Level * Properties.GUARD_AUTOSET_INT_MULTIPLIER);

            for (eProperty property = eProperty.Resist_First; property <= eProperty.Resist_Last; property++)
                BaseBuffBonusCategory[property] = 26;

            BlockChance = 5;
            ParryChance = 0;
            EvadeChance = 0;
            MaxSpeedBase = 350;
        }

        private void ApplyTempleBrain()
        {
            if (Brain is RelicTempleHealerBrain templeBrain)
            {
                templeBrain.ApplyAggroDefaults();
                return;
            }

            RelicTempleHealerBrain newBrain = new();
            SetOwnBrain(newBrain);
            newBrain.ApplyAggroDefaults();
        }

        private void SetSpells()
        {
            HealSpells = [GetScaledSpell(GetHealSpell())];
        }

        private bool TryHealNearbyAlly()
        {
            Spell spell = GetScaledSpell(GetHealSpell());

            if (spell == null)
                return false;

            GameLiving target = FindHealTarget();

            if (target == null)
            {
                _pendingHealTarget = null;
                StopFollowing();
                StopMoving();
                return false;
            }

            _pendingHealTarget = target;
            CancelReturnToSpawnPoint();
            LeaveReturnStateIfNeeded();

            if (CurrentSpellHandler != null)
                return true;

            StopAttack();

            GameObject oldTarget = TargetObject;
            TargetObject = target;
            bool castStarted = CastSpell(spell, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), true);
            TargetObject = oldTarget;

            if (castStarted)
                return true;

            if (!CanHealTargetInRange(target, TempleHealerScanRange))
                return false;

            FollowHealTarget(target, spell);
            return true;
        }

        private bool HasPendingHealTarget()
        {
            return CanHealTargetInRange(_pendingHealTarget, TempleHealerScanRange);
        }

        private void FollowHealTarget(GameLiving target, Spell spell = null, bool moveIntoLos = false)
        {
            if (target == null || !CanHealTargetInRange(target, TempleHealerScanRange))
                return;

            spell ??= GetScaledSpell(GetHealSpell());

            if (spell == null)
                return;

            int followDistance = moveIntoLos ? 0 : Math.Max(0, spell.CalculateEffectiveRange(this) - TempleHealerFollowSlack);
            Follow(target, followDistance, StickMaximumRange);
        }

        private GameLiving FindHealTarget()
        {
            GameLiving lowestPlayer = null;
            int lowestPlayerHealthPercent = 101;
            GameLiving lowestLord = null;
            int lowestLordHealthPercent = 101;
            GameLiving lowestGuard = null;
            int lowestGuardHealthPercent = 101;

            TrySelectBetterPlayerHealTarget(_pendingHealTarget, TempleHealerScanRange, ref lowestPlayer, ref lowestPlayerHealthPercent);
            TrySelectBetterLordHealTarget(_pendingHealTarget, TempleHealerScanRange, ref lowestLord, ref lowestLordHealthPercent);
            TrySelectBetterGuardHealTarget(_pendingHealTarget, TempleHealerScanRange, ref lowestGuard, ref lowestGuardHealthPercent);

            foreach (GamePlayer player in GetPlayersInRadius(TempleHealerScanRange))
            {
                TrySelectBetterPlayerHealTarget(player, TempleHealerScanRange, ref lowestPlayer, ref lowestPlayerHealthPercent);
            }

            foreach (GameNPC npc in GetNPCsInRadius(TempleHealerScanRange))
            {
                if (npc == this || npc is GameSiegeWeapon)
                    continue;

                TrySelectBetterLordHealTarget(npc, TempleHealerScanRange, ref lowestLord, ref lowestLordHealthPercent);
                TrySelectBetterGuardHealTarget(npc, TempleHealerScanRange, ref lowestGuard, ref lowestGuardHealthPercent);
            }

            return lowestPlayer ?? lowestLord ?? lowestGuard;
        }

        private void TrySelectBetterPlayerHealTarget(GameLiving candidate, int scanRange, ref GameLiving currentBestTarget, ref int currentLowestHealthPercent)
        {
            if (candidate is not GamePlayer || !CanHealTargetInRange(candidate, scanRange))
                return;

            if (candidate.HealthPercent >= currentLowestHealthPercent)
                return;

            currentBestTarget = candidate;
            currentLowestHealthPercent = candidate.HealthPercent;
        }

        private void TrySelectBetterGuardHealTarget(GameLiving candidate, int scanRange, ref GameLiving currentBestTarget, ref int currentLowestHealthPercent)
        {
            if (candidate is not RelicTempleFighter and not RelicTempleCaster and not RelicTempleHealer)
                return;

            if (!CanHealTargetInRange(candidate, scanRange))
                return;

            if (candidate.HealthPercent >= currentLowestHealthPercent)
                return;

            currentBestTarget = candidate;
            currentLowestHealthPercent = candidate.HealthPercent;
        }

        private void TrySelectBetterLordHealTarget(GameLiving candidate, int scanRange, ref GameLiving currentBestTarget, ref int currentLowestHealthPercent)
        {
            if (candidate is not RelicTempleLord)
                return;

            if (!CanHealTargetInRange(candidate, scanRange))
                return;

            if (candidate.HealthPercent >= currentLowestHealthPercent)
                return;

            currentBestTarget = candidate;
            currentLowestHealthPercent = candidate.HealthPercent;
        }

        private bool CanHealTargetInRange(GameLiving target, int range)
        {
            return target != null &&
                   target.IsAlive &&
                   target.HealthPercent < Properties.KEEP_HEAL_THRESHOLD &&
                   target != this &&
                   IsWithinRadius(target, range) &&
                   target.IsWithinRadius(SpawnPoint, TempleHealerMaxChaseRangeFromSpawn) &&
                   GameServer.ServerRules.IsSameRealm(target, this, true);
        }

        private void LeaveReturnStateIfNeeded()
        {
            if (Brain is not RelicTempleHealerBrain healerBrain)
                return;

            if (healerBrain.FSM.GetCurrentState()?.StateType != eFSMStateType.RETURN_TO_SPAWN)
                return;

            healerBrain.FSM.SetCurrentState(healerBrain.HasAggro ? eFSMStateType.AGGRO : eFSMStateType.IDLE);
        }

        private Spell GetHealSpell()
        {
            return Realm switch
            {
                eRealm.Midgard => MidgardHealSpell,
                eRealm.Hibernia => HiberniaHealSpell,
                _ => AlbionHealSpell
            };
        }

        private static DbSpell CreateAlbionHealSpell()
        {
            return CreateHealSpell(1340, 91004);
        }

        private static DbSpell CreateMidgardHealSpell()
        {
            return CreateHealSpell(3011, 91005);
        }

        private static DbSpell CreateHiberniaHealSpell()
        {
            return CreateHealSpell(3030, 91006);
        }

        private static DbSpell CreateHealSpell(int clientEffect, int spellId)
        {
            return new DbSpell
            {
                AllowAdd = false,
                CastTime = 3,
                ClientEffect = clientEffect,
                Value = 100,
                Name = "Guard Heal",
                Range = TempleHealerHealRange,
                SpellID = spellId,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.Heal.ToString(),
                Uninterruptible = true
            };
        }

        private sealed class RelicTempleHealerBrain : StandardMobBrain
        {
            private long _nextHealScanTick;

            public override int ThinkInterval => 500;

            public RelicTempleHealerBrain()
            {
                FSM.Add(new GuardState_RETURN_TO_SPAWN(this));
            }

            public void ApplyAggroDefaults()
            {
                AggroLevel = TempleHealerAggroLevel;
                AggroRange = TempleHealerAggroRange;
            }

            public override void Think()
            {
                if (Body is not RelicTempleHealer healer)
                {
                    base.Think();
                    return;
                }

                if (GameLoop.GameLoopTime >= _nextHealScanTick)
                {
                    _nextHealScanTick = GameLoop.GameLoopTime + TempleHealerHealScanInterval;

                    if (healer.TryHealNearbyAlly())
                    {
                        healer.CancelReturnToSpawnPoint();
                        return;
                    }
                }
                else if (healer.HasPendingHealTarget() && healer.TryHealNearbyAlly())
                {
                    return;
                }

                if (HasAggro && FSM.GetCurrentState()?.StateType == eFSMStateType.RETURN_TO_SPAWN)
                {
                    healer.CancelReturnToSpawnPoint();
                    FSM.SetCurrentState(eFSMStateType.AGGRO);
                }
                else if (!HasAggro && !healer.IsNearSpawn &&
                         FSM.GetCurrentState()?.StateType != eFSMStateType.RETURN_TO_SPAWN)
                {
                    FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
                }

                base.Think();
            }
        }
    }
}
