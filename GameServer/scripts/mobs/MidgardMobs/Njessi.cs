using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Effects;
using DOL.GS.Services;
using DOL.GS.SkillHandler;
using DOL.GS.Spells;
using System.Collections.Generic;
using Blackthorn.GS;
using DOL.GS.Movement;

namespace DOL.GS
{
	public class Njessi : GameNPC
	{
        public const int VenomSpellId = 11934;
        public const int EncounterBolsterRadius = 1200;
        public const bool EncounterBolsterEnabled = false;

		public Njessi() : base() { }

        private NjessiEncounterBolsterArea _encounterBolsterArea;

        public override bool IsVisibleToPlayers => true; //mob brain will work if there are 0 players around

        private const short PATROL_SPEED = 120;

        private static readonly (int X, int Y, int Z)[] _patrolPoints =
        [
            (783055, 882613, 4613),
            (781504, 886149, 4613),
            (788057, 899051, 4613),
            (797231, 909562, 4613),
            (791084, 894015, 4613),
            (788652, 887943, 4613)
        ];

        public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60164504);
			LoadTemplate(npcTemplate);
            CurrentPathPoint = MovementMgr.CreatePath(EPathType.Loop, PATROL_SPEED, _patrolPoints);

            NjessiBrain sbrain = new NjessiBrain();
			SetOwnBrain(sbrain);
			bool added = base.AddToWorld();

            if (added && EncounterBolsterEnabled)
                EnsureEncounterBolsterArea();

			return added;
		}

        public override bool RemoveFromWorld()
        {
            RemoveEncounterBolsterArea();
            return base.RemoveFromWorld();
        }

        private void EnsureEncounterBolsterArea()
        {
            if (_encounterBolsterArea != null)
                return;

            _encounterBolsterArea = new NjessiEncounterBolsterArea(this)
            {
                Name = $"{Name} encounter bolster",
                Level = Level,
                MaxSpeedBase = MaxSpeedBase,
                Flags = eFlags.PEACE,
                LoadedFromScript = true
            };

            _encounterBolsterArea.Create(CurrentRegionID, X, Y, Z, Heading);
        }

        private void RemoveEncounterBolsterArea()
        {
            if (_encounterBolsterArea == null)
                return;

            _encounterBolsterArea.RemoveFromWorld();
            _encounterBolsterArea = null;
        }
        public override void ReturnToSpawnPoint(short speed)
        {
            return;
        }
        public override void OnAttackEnemy(AttackData ad) //on enemy actions
        {
            if (ad?.Target != null && Util.Chance(10) && !NjessiVenomSpellHandler.HasNjessiVenom(ad.Target))
            {
                if (ad.AttackResult == eAttackResult.HitUnstyled || ad.AttackResult == eAttackResult.HitStyle)
                    CastSpell(NjessiPoison, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
            }
            if (Util.Chance(30))
            {
                if (ad != null && (ad.AttackResult == eAttackResult.HitUnstyled || ad.AttackResult == eAttackResult.HitStyle))
                    CastSpell(NjessiDD, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
            }
            base.OnAttackEnemy(ad);
        }
        #region Spells
        private Spell m_NjessiDD;
        public Spell NjessiDD
        {
            get
            {
                if (m_NjessiDD == null)
                {
                    DbSpell spell = new DbSpell();
                    spell.AllowAdd = false;
                    spell.CastTime = 0;
                    spell.Power = 0;
                    spell.RecastDelay = 10;
                    spell.ClientEffect = 5700;
                    spell.Icon = 5700;
                    spell.Damage = 100;
                    spell.DamageType = (int)eDamageType.Heat;
                    spell.Name = "Flame Breath";
                    spell.Range = 500;
                    spell.Radius = 300;
                    spell.SpellID = 11933;
                    spell.Target = eSpellTarget.ENEMY.ToString();
                    spell.Type = eSpellType.DirectDamageNoVariance.ToString();
                    m_NjessiDD = new Spell(spell, 20);
                }
                return m_NjessiDD;
            }
        }
        private Spell m_NjessiPoison;
        public Spell NjessiPoison
        {
            get
            {
                if (m_NjessiPoison == null)
                {
                    DbSpell spell = new DbSpell();
                    spell.AllowAdd = false;
                    spell.CastTime = 0;
                    spell.RecastDelay = 10;
                    spell.ClientEffect = 4099;
                    spell.Icon = 4099;
                    spell.TooltipId = 4099;
                    spell.Name = "Njessi Venom";
                    spell.Description = "Inflicts 25 damage to the target every second for 20 seconds";
                    spell.Message1 = "You are afflicted with a vicious poison!";
                    spell.Message2 = "{0} has been poisoned!";
                    spell.Message3 = "The poison has run its course.";
                    spell.Message4 = "{0} looks healthy again.";
                    spell.Damage = 25;
                    spell.Duration = 20;
                    spell.Frequency = 10;
                    spell.Range = 500;
                    spell.Radius = 300;
                    spell.SpellID = VenomSpellId;
                    spell.Target = eSpellTarget.ENEMY.ToString();
                    spell.Type = eSpellType.NjessiVenom.ToString();
                    spell.DamageType = (int)eDamageType.Body;
                    spell.Uninterruptible = true;
                    m_NjessiPoison = new Spell(spell, 20);
                }
                return m_NjessiPoison;
            }
        }
        #endregion
	}

    public class NjessiEncounterBolsterArea : NPCArea_StaticLevel
    {
        private readonly Njessi _njessi;

        public NjessiEncounterBolsterArea(Njessi njessi)
        {
            _njessi = njessi;
        }

        public override bool IsVisibleToPlayers => true;

        public override byte LevelToUse => _njessi != null ? (byte)System.Math.Max(1, _njessi.LevelToUse - 3) : (byte)50;

        public override bool AddToWorld()
        {
            SetOwnBrain(new NjessiEncounterBolsterAreaBrain(_njessi));
            return base.AddToWorld();
        }

        public override bool RemoveFromWorld()
        {
            Brain?.Stop();
            return base.RemoveFromWorld();
        }

        public override bool CanEnterArea(BTPlayer player)
        {
            return Njessi.EncounterBolsterEnabled && player != null && player.IsAlive && base.CanEnterArea(player);
        }

        public override void SaveIntoDatabase()
        {
        }
        public override void OnEnterArea(BTPlayer player)
        {
            if (player == null)
                return;

            player.ApplyStaticEncounterLevel(this, LevelToUse);
            ApplyOrRefreshBolsterBuff(player);
            player.PlayerObjectCache.Clear();
            base.OnEnterArea(player);
        }

        public override void OnLeaveArea(BTPlayer player)
        {
            if (player == null)
                return;

            player.RemoveStaticEncounterLevel(this);
            RemoveOrRefreshBolsterBuff(player);
            player.PlayerObjectCache.Clear();
            base.OnLeaveArea(player);
        }

        private static void ApplyOrRefreshBolsterBuff(BTPlayer player)
        {
            ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(player, eEffect.BGBolster);
            if (bolsterEffect is Blackthorn_BGBolsterECSEffect btBolster)
            {
                btBolster.RecalculateBonuses();
                return;
            }

            IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
            handler?.Execute(null, player);
        }

        private static void RemoveOrRefreshBolsterBuff(BTPlayer player)
        {
            ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(player, eEffect.BGBolster);
            if (bolsterEffect == null)
                return;

            if (player.BolsterType == EBolsterType.Thidranki || player.BolsterType == EBolsterType.OldFrontiers)
            {
                if (bolsterEffect is Blackthorn_BGBolsterECSEffect btBolster)
                    btBolster.RecalculateBonuses();
                else
                    player.RefreshBolsterEffect(false);

                return;
            }

            bolsterEffect.End();
        }
    }
}
namespace DOL.AI.Brain
{
	public class NjessiBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        internal readonly List<Point3D> RoamingPathPoints = new List<Point3D>();
        internal int LastRoamIndex;

		public NjessiBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 600;
			ThinkInterval = 1500;

            FSM.ClearStates();
            FSM.Add(new StandardMobState_WAKING_UP(this));
            FSM.Add(new NjessiState_IDLE(this));
            FSM.Add(new NjessiState_AGGRO(this));
            FSM.Add(new NjessiState_RETURN_TO_SPAWN(this));

            RoamingPathPoints.Add(new Point3D(783055, 882613, 4613));
            RoamingPathPoints.Add(new Point3D(781504, 886149, 4613));
            RoamingPathPoints.Add(new Point3D(788057, 899051, 4613));
            RoamingPathPoints.Add(new Point3D(797231, 909562, 4613));
            RoamingPathPoints.Add(new Point3D(791084, 894015, 4613));
            RoamingPathPoints.Add(new Point3D(788652, 887943, 4613));
		}

        public override void Think()
		{
            if (Body.IsAlive)
            {
                foreach (GamePlayer player in Body.GetPlayersInRadius((ushort)AggroRange))
                {
                    if (player != null && player.IsAlive && player.Client.Account.PrivLevel == 1)
                        AddToAggroList(player);
                }
                foreach (GameNPC npc in Body.GetNPCsInRadius((ushort)AggroRange))
                {
                    if (npc != null && npc.IsAlive && npc.Realm != Body.Realm)
                        AddToAggroList(npc);
                }
            }

            FSM.Think();
		}
	}

    public class NjessiEncounterBolsterAreaBrain : NPCAreaBrain
    {
        private readonly Njessi _njessi;
        public NjessiEncounterBolsterAreaBrain(Njessi njessi)
        {
            _njessi = njessi;
            AggroLevel = 0;
            AggroRange = Njessi.EncounterBolsterRadius;
        }

        public override void Think()
        {
            base.Think();

            if (Body.CurrentRegionID == _njessi.CurrentRegionID)
                Body.MoveInRegion(_njessi.CurrentRegionID, _njessi.X, _njessi.Y, _njessi.Z, _njessi.Heading, true);

        }

        public override bool Stop()
        {
            return base.Stop();
        }
    }

    public abstract class NjessiState : StandardMobState
    {
        protected new NjessiBrain _brain;

        public NjessiState(NjessiBrain brain) : base(brain)
        {
            _brain = brain;
        }
    }

    public class NjessiState_IDLE : NjessiState
    {
        public override eFSMStateType StateType => eFSMStateType.IDLE;

        public NjessiState_IDLE(NjessiBrain brain) : base(brain) { }

        public override void Think()
        {
            if (_brain.CheckProximityAggro())
            {
                _brain.AttackMostWanted();
                _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                return;
            }

            if (_brain.RoamingPathPoints.Count > 0 && !_brain.Body.InCombat && !_brain.Body.IsMoving)
            {
                if (_brain.Body.IsWithinRadius(_brain.RoamingPathPoints[_brain.LastRoamIndex], 100))
                    _brain.LastRoamIndex = (_brain.LastRoamIndex + 1) % _brain.RoamingPathPoints.Count;

                _brain.Body.WalkTo(_brain.RoamingPathPoints[_brain.LastRoamIndex], 120);
            }

            base.Think();
        }
    }

    public class NjessiState_AGGRO : NjessiState
    {
        public override eFSMStateType StateType => eFSMStateType.AGGRO;

        public NjessiState_AGGRO(NjessiBrain brain) : base(brain) { }

        public override void Enter()
        {
            _brain.Body.Flags &= ~GameNPC.eFlags.STEALTH;
            base.Enter();
        }

        public override void Think()
        {
            if (!_brain.CheckProximityAggro())
            {
                _brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                return;
            }

            _brain.AttackMostWanted();

            if (_brain.Body.TargetObject is GameLiving target && !_brain.Body.IsCasting && !NjessiVenomSpellHandler.HasNjessiVenom(target))
                _brain.Body.CastSpell(((Njessi)_brain.Body).NjessiPoison, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), false);

            base.Think();
        }
    }

    public class NjessiState_RETURN_TO_SPAWN : StandardMobState_RETURN_TO_SPAWN
    {
        public NjessiState_RETURN_TO_SPAWN(NjessiBrain brain) : base(brain)
        {
        }
    }
}

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.NjessiVenom)]
    public class NjessiVenomSpellHandler : DoTSpellHandler
    {
        public NjessiVenomSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        public static bool HasNjessiVenom(GameLiving target)
        {
            return SpellHandler.FindEffectOnTarget(target, eSpellType.NjessiVenom.ToString(), "Njessi Venom") != null;
        }

        public override bool HasConflictingEffectWith(ISpellHandler compare)
        {
            return compare?.Spell?.SpellType == eSpellType.NjessiVenom || base.HasConflictingEffectWith(compare);
        }

        public override List<GameLiving> SelectTargets(GameObject castTarget)
        {
            List<GameLiving> targets = base.SelectTargets(castTarget);

            if (targets == null)
                return null;

            for (int i = targets.Count - 1; i >= 0; i--)
            {
                if (targets[i] is not GamePlayer || HasNjessiVenom(targets[i]))
                    targets.RemoveAt(i);
            }

            return targets;
        }

        public override void OnEffectPulse(GameSpellEffect effect)
        {
            base.OnEffectPulse(effect);

            if (Caster is not Njessi || effect.Owner is not GamePlayer || !effect.Owner.IsAlive)
                return;

            ISpellHandler handler = ScriptMgr.CreateSpellHandler(Caster, Spell, SpellLine);
            handler?.StartSpell(effect.Owner);
        }
    }
}
