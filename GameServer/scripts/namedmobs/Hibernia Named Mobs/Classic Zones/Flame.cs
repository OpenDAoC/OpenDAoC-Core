using System;
using System.Numerics;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using OpenDAoC.Pathing;
using static DOL.GS.Pathfinder;

#region Epic Flame Mob
namespace DOL.GS
{
	public class Flame : GameGroupBoss
	{
		public Flame() : base()
		{
			DamageFactor = 1.5;
		}

		public override short MaxSpeedBase => (short) (191 + Level * 2);
		public override int RespawnInterval { get => ServerProperties.Properties.SET_EPIC_QUEST_ENCOUNTER_RESPAWNINTERVAL * 60000; set { } }

		[ScriptLoadedEvent]
		public static void ScriptLoaded(DOLEvent e, object sender, EventArgs args)
		{
			if (log.IsInfoEnabled)
				log.Info("Flame Initializing...");
		}
		public override int GetResist(eDamageType damageType)
		{
			switch (damageType)
			{
				case eDamageType.Slash: return 30;// dmg reduction for melee dmg
				case eDamageType.Crush: return 30;// dmg reduction for melee dmg
				case eDamageType.Thrust: return 30;// dmg reduction for melee dmg
				default: return 30;// dmg reduction for rest resists
			}
		}

		public override int MeleeAttackRange => 350;
		public override bool HasAbility(string keyName)
		{
			if (IsAlive && keyName == GS.Abilities.CCImmunity)
				return true;

			return base.HasAbility(keyName);
		}
		public override double GetArmorAF(eArmorSlot slot)
		{
			return 350;
		}
		public override double GetArmorAbsorb(eArmorSlot slot)
		{
			// 85% ABS is cap.
			return 0.20;
		}
		public override int MaxHealth
		{
			get { return 7000; }
		}
		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60160901);
			LoadTemplate(npcTemplate);

			RespawnInterval = ServerProperties.Properties.SET_EPIC_QUEST_ENCOUNTER_RESPAWNINTERVAL * 60000;//1min is 60000 miliseconds
			FlameBrain sbrain = new FlameBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			base.AddToWorld();
			return true;
		}
		public override void OnAttackEnemy(AttackData ad) //on enemy actions
		{
			CastSpell(FlameDD, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
			base.OnAttackEnemy(ad);
		}
		private Spell m_FlameDD;
		public Spell FlameDD
		{
			get
			{
				if (m_FlameDD == null)
				{
					DbSpell spell = new DbSpell();
					spell.AllowAdd = false;
					spell.CastTime = 0;
					spell.Power = 0;
					spell.RecastDelay = 2;
					spell.ClientEffect = 360;
					spell.Icon = 360;
					spell.Damage = 300;
					spell.DamageType = (int)eDamageType.Heat;
					spell.Name = "Flame Strike";
					spell.Range = 500;
					spell.SpellID = 11900;
					spell.Target = eSpellTarget.ENEMY.ToString();
					spell.Type = eSpellType.DirectDamageNoVariance.ToString();
					m_FlameDD = new Spell(spell, 60);
				}
				return m_FlameDD;
			}
		}
	}
}
namespace DOL.AI.Brain
{
	public class FlameBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public FlameBrain() : base()
		{
			AggroLevel = 0;//flame should be neutral
			AggroRange = 800;
			ThinkInterval = 1500;
		}

		public override void Think()
		{
			if (!CheckProximityAggro())
			{
				//set state to RETURN TO SPAWN
				FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
				Body.Health = Body.MaxHealth;
			}
			base.Think();
		}
	}
}
#endregion

#region Luriquay
namespace DOL.GS
{
	public class Luriquay : GameGroupBoss
	{
		public Luriquay() : base()
		{
			DamageFactor = 1.5;
		}

		public override short MaxSpeedBase => (short) (191 + Level * 2);
		public override int RespawnInterval { get => base.RespawnInterval; set => base.RespawnInterval = value; }

		[ScriptLoadedEvent]
		public static void ScriptLoaded(DOLEvent e, object sender, EventArgs args)
		{
			if (log.IsInfoEnabled)
				log.Info("Luriquay Initializing...");
		}
		public override int GetResist(eDamageType damageType)
		{
			switch (damageType)
			{
				case eDamageType.Slash: return 20;// dmg reduction for melee dmg
				case eDamageType.Crush: return 20;// dmg reduction for melee dmg
				case eDamageType.Thrust: return 20;// dmg reduction for melee dmg
				default: return 20;// dmg reduction for rest resists
			}
		}

		public override int MeleeAttackRange => 350;
		public override bool HasAbility(string keyName)
		{
			if (IsAlive && keyName == GS.Abilities.CCImmunity)
				return true;

			return base.HasAbility(keyName);
		}
		public override double GetArmorAF(eArmorSlot slot)
		{
			return 200;
		}
		public override double GetArmorAbsorb(eArmorSlot slot)
		{
			// 85% ABS is cap.
			return 0.10;
		}
		public override int MaxHealth
		{
			get { return 10000; }
		}
		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60163498);
			LoadTemplate(npcTemplate);

			LuriquayBrain sbrain = new LuriquayBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			base.AddToWorld();
			return true;
		}
        public override void ProcessDeath(GameObject killer, PerformanceMeasurer measure = null)
        {
			SpawnFlame();
            base.ProcessDeath(killer, measure);
        }
		private void SpawnFlame()
        {
			foreach (GameNPC npc in GetNPCsInRadius(8000))
			{
				if (npc.Brain is FlameNormalBrain)
					return;
			}

			Vector3 position = new(X, Y, Z);
			Zone zone = CurrentZone;
			bool usePathfinding = zone != null && zone.IsPathfindingEnabled;
			EDtPolyFlags[] filters = usePathfinding ? PathfindingProvider.Instance.DefaultFilters : null;

			// Pick a position on the navmesh whenever possible, so that Flame can't spawn inside walls.
			Vector3 spawnPoint = usePathfinding ?
				PathfindingProvider.Instance.GetRandomPoint(zone, position, 500, filters) ?? position :
				new(X + Util.Random(-500, 500), Y + Util.Random(-500, 500), Z);

			FlameNormal boss = new FlameNormal();
			boss.X = (int) spawnPoint.X;
			boss.Y = (int) spawnPoint.Y;
			boss.Z = (int) spawnPoint.Z;
			boss.Heading = Heading;
			boss.CurrentRegion = CurrentRegion;
			boss.AddToWorld();
		}
    }
}
namespace DOL.AI.Brain
{
	public class LuriquayBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public LuriquayBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 800;
			ThinkInterval = 1500;
		}

		public override void Think()
		{
			if (!CheckProximityAggro())
			{
				//set state to RETURN TO SPAWN
				FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
			}
			base.Think();
		}
	}
}
#endregion

#region Flame Normal mob for quest
namespace DOL.GS
{
	public class FlameNormal : GameEpicNPC
	{
		public FlameNormal() : base() { }

		public override int GetResist(eDamageType damageType)
		{
			switch (damageType)
			{
				case eDamageType.Slash: return 30;// dmg reduction for melee dmg
				case eDamageType.Crush: return 30;// dmg reduction for melee dmg
				case eDamageType.Thrust: return 30;// dmg reduction for melee dmg
				default: return 30;// dmg reduction for rest resists
			}
		}

		public override int MeleeAttackRange => 350;
		public override bool HasAbility(string keyName)
		{
			if (IsAlive && keyName == GS.Abilities.CCImmunity)
				return true;

			return base.HasAbility(keyName);
		}
		public override double GetArmorAF(eArmorSlot slot)
		{
			return 200;
		}
		public override double GetArmorAbsorb(eArmorSlot slot)
		{
			// 85% ABS is cap.
			return 0.10;
		}
		public override int MaxHealth
		{
			get { return 15000; }
		}
		#region Stats
		public override short Charisma { get => base.Charisma; set => base.Charisma = 200; }
		public override short Piety { get => base.Piety; set => base.Piety = 200; }
		public override short Intelligence { get => base.Intelligence; set => base.Intelligence = 200; }
		public override short Empathy { get => base.Empathy; set => base.Empathy = 400; }
		public override short Dexterity { get => base.Dexterity; set => base.Dexterity = 200; }
		public override short Quickness { get => base.Quickness; set => base.Quickness = 80; }
		public override short Strength { get => base.Strength; set => base.Strength = 300; }
		#endregion
		public override bool AddToWorld()
		{
			Name = "Flame";
			Model = 456;
			Size = 200;
			Level = 64;
			MeleeDamageType = eDamageType.Thrust;
			Flags = eFlags.GHOST;
			RespawnInterval = -1;

			FlameNormalBrain sbrain = new FlameNormalBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = true;
			bool success = base.AddToWorld();
			if (success)
			{
				new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(Despawn), 120000);//2min before it will despawn
			}
			return success;
		}
		protected int Despawn(ECSGameTimer timer)
		{
			if (IsAlive && !InCombat)
				RemoveFromWorld();
			return 0;
		}
        public override bool CanDropLoot => false;
    }
}
namespace DOL.AI.Brain
{
	public class FlameNormalBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public FlameNormalBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 800;
			ThinkInterval = 1500;
		}

		public override void Think()
		{
			if (!CheckProximityAggro())
			{
				//set state to RETURN TO SPAWN
				FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
			}
			if (Body.InCombatInLast(60 * 1000) == false && this.Body.InCombatInLast(65 * 1000))
				Body.RemoveFromWorld();
			base.Think();
		}
	}
}
#endregion