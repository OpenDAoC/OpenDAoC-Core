using System;
using DOL.AI.Brain;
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
        private const int TempleHealerHealRange = 2000;
        private const int TempleHealerPursuitRange = RelicMgr.RelicTempleLordLinkRadius;
        private const int TempleHealerHealScanInterval = 1000;
        private const int TempleHealerMeleeModeDuration = 10 * 1000;

        private GameLiving _pendingHealTarget;

        public override bool AddToWorld()
        {
            bool success = base.AddToWorld();

            if (success)
                ApplyTempleDefaults();

            return success;
        }

        public override void OnCastSpellLosCheckFail(GameObject target)
        {
            if (target != null && target == _pendingHealTarget)
            {
                Follow(target, StickMinimumRange, StickMaximumRange);
                return;
            }

            base.OnCastSpellLosCheckFail(target);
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

        private bool TryHealNearbyAlly()
        {
            if (CurrentSpellHandler != null)
                return true;

            GameLiving target = FindHealTarget();

            if (target == null)
            {
                _pendingHealTarget = null;
                StopFollowing();
                return false;
            }

            Spell spell = GetHealSpell();

            if (spell == null)
                return false;

            _pendingHealTarget = target;
            StopAttack();

            if (!IsWithinRadius(target, spell.CalculateEffectiveRange(this)))
            {
                Follow(target, StickMinimumRange, StickMaximumRange);
                return true;
            }

            GameObject oldTarget = TargetObject;
            TargetObject = target;
            StopFollowing();
            StopMoving();
            bool cast = CastSpell(spell, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), true);
            TargetObject = oldTarget;

            if (cast)
                return true;

            Follow(target, StickMinimumRange, StickMaximumRange);
            return true;
        }

        private GameLiving FindHealTarget()
        {
            GameLiving target = null;
            int lowestHealthPercent = 101;

            TrySelectBetterHealTarget(_pendingHealTarget, TempleHealerPursuitRange, ref target, ref lowestHealthPercent);

            foreach (GamePlayer player in GetPlayersInRadius(TempleHealerHealRange))
            {
                TrySelectBetterHealTarget(player, TempleHealerHealRange, ref target, ref lowestHealthPercent);
            }

            foreach (GameNPC npc in GetNPCsInRadius(TempleHealerHealRange))
            {
                if (npc == this || npc is GameSiegeWeapon)
                    continue;

                TrySelectBetterHealTarget(npc, TempleHealerHealRange, ref target, ref lowestHealthPercent);
            }

            return target;
        }

        private void TrySelectBetterHealTarget(GameLiving candidate, int range, ref GameLiving currentBestTarget, ref int currentLowestHealthPercent)
        {
            if (!CanHealTargetInRange(candidate, range))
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
                   IsWithinRadius(target, range) &&
                   GameServer.ServerRules.IsSameRealm(target, this, true);
        }

        private Spell GetHealSpell()
        {
            return Realm switch
            {
                eRealm.Midgard => GuardSpellDB.MidGuardHealSmallSpell,
                eRealm.Hibernia => GuardSpellDB.HibGuardHealSmallSpell,
                _ => GuardSpellDB.AlbGuardHealSmallSpell
            };
        }

        private sealed class RelicTempleHealerBrain : StandardMobBrain
        {
            private long _healSuppressedUntil;
            private long _nextHealScanTick;

            public override int ThinkInterval => 500;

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

                if (healer.IsBeingInterruptedByOther || GameLoop.GameLoopTime - healer.LastAttackedByEnemyTick < TempleHealerMeleeModeDuration)
                {
                    _healSuppressedUntil = GameLoop.GameLoopTime + TempleHealerMeleeModeDuration;
                    healer._pendingHealTarget = null;
                    healer.StopFollowing();
                }

                if (GameLoop.GameLoopTime >= _healSuppressedUntil && GameLoop.GameLoopTime >= _nextHealScanTick)
                {
                    _nextHealScanTick = GameLoop.GameLoopTime + TempleHealerHealScanInterval;

                    if (healer.TryHealNearbyAlly())
                        return;
                }

                base.Think();
            }
        }
    }
}
