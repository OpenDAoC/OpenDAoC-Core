using System;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
	public class Blight : GameEpicBoss
	{
		public Blight() : base() { IsNamed = true; }
		public BlightController Owner;

		[ScriptLoadedEvent]
		public static void ScriptLoaded(DOLEvent e, object sender, EventArgs args)
		{
			if (log.IsInfoEnabled)
				log.Info("Blight Initializing...");
		}
		public override int GetResist(eDamageType damageType)
		{
			switch (damageType)
			{
				case eDamageType.Slash: return 40;// dmg reduction for melee dmg
				case eDamageType.Crush: return 40;// dmg reduction for melee dmg
				case eDamageType.Thrust: return 40;// dmg reduction for melee dmg
				default: return 70;// dmg reduction for rest resists
			}
		}

		public override int MeleeAttackRange => 350;
		public override void StartAttack(GameObject target)
		{
			if (Brain is BlightBrain brain && brain.canGrowth)
				return;
			else
				base.StartAttack(target);
		}
		public override bool HasAbility(string keyName)
		{
			if (IsAlive && keyName == GS.Abilities.CCImmunity)
				return true;
			if (Brain is BlightBrain brain && brain.canGrowth && IsAlive && keyName == GS.Abilities.DamageImmunity)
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
			get { return 30000; }
		}
		#region Stats
		public override short Charisma { get => base.Charisma; set => base.Charisma = 200; }
		public override short Piety { get => base.Piety; set => base.Piety = 200; }
		public override short Intelligence { get => base.Intelligence; set => base.Intelligence = 200; }
		public override short Empathy { get => base.Empathy; set => base.Empathy = 400; }
		public override short Dexterity { get => base.Dexterity; set => base.Dexterity = 200; }
		public override short Quickness { get => base.Quickness; set => base.Quickness = 80; }
		public override short Strength { get => base.Strength; set => base.Strength = 200; }
		#endregion

		public void BroadcastMessage(String message)
		{
			foreach (GamePlayer player in GetPlayersInRadius(3500))
			{
				player.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);
			}
		}
		public override bool AddToWorld()
		{
			Name = "Blight";
			Model = 26;
			Level = 70;
			Size = 35;
			TetherRange = 2600;
			BroadcastMessage("Bloody bones fly from all directions into a swirling cloud of gore in the air before you. The bones begin to join together forming a single giant skeleton.");

			RespawnInterval = -1;
			BlightBrain sbrain = new BlightBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = true;
			bool success = base.AddToWorld();
			if (success)
			{
				new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(Show_Effect), 500);
			}
			return success;
		}

		protected int Show_Effect(ECSGameTimer timer)
		{
			if (IsAlive)
			{
				foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
					player.Out.SendSpellEffectAnimation(this, this, 5117, 0, false, 0x01);

				return 4000;
			}

			return 0;
		}

		public override void ProcessDeath(GameObject killer, PerformanceMeasurer measure = null)
        {
			int respawnTime = ServerProperties.Properties.SET_EPIC_GAME_ENCOUNTER_RESPAWNINTERVAL * 60000;
			new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(SpawnFireBlight), respawnTime);
            base.ProcessDeath(killer, measure);
        }
		private int SpawnFireBlight(ECSGameTimer timer)
        {
			BlightController controller = Owner;
			if (controller == null)
			{
				foreach (GameNPC npc in GetNPCsInRadius(8000))
				{
					if (npc is BlightController found)
					{
						controller = found;
						break;
					}
				}
			}
			if (controller != null && controller.Brain is BlightControllerBrain brain)
			{
				brain.ResetBlightCycle();
				controller.SpawnFireBlight();
			}
			return 0;
		}
		public override void OnAttackEnemy(AttackData ad) //on enemy actions
		{
			if (Util.Chance(25))
			{
				if (ad != null && (ad.AttackResult == eAttackResult.HitUnstyled || ad.AttackResult == eAttackResult.HitStyle))
					CastSpell(BlightDD, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
			}
			base.OnAttackEnemy(ad);
		}
		#region Spells
		private Spell m_BlightDD;
		public Spell BlightDD
		{
			get
			{
				if (m_BlightDD == null)
				{
					DbSpell spell = new DbSpell();
					spell.AllowAdd = false;
					spell.CastTime = 0;
					spell.Power = 0;
					spell.RecastDelay = 2;
					spell.ClientEffect = 360;
					spell.Icon = 360;
					spell.Damage = 400;
					spell.DamageType = (int)eDamageType.Heat;
					spell.Name = "Fire Strike";
					spell.Range = 500;
					spell.SpellID = 11899;
					spell.Target = eSpellTarget.ENEMY.ToString();
					spell.Type = eSpellType.DirectDamageNoVariance.ToString();
					m_BlightDD = new Spell(spell, 60);
				}
				return m_BlightDD;
			}
		}
		#endregion
	}
}
namespace DOL.AI.Brain
{
    public class BlightBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public BlightBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 800;
			ThinkInterval = 2000;
		}
		public void BroadcastMessage(String message)
		{
			foreach (GamePlayer player in Body.GetPlayersInRadius(3500))
			{
				player.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);
			}
		}
		public bool canGrowth = true;
		bool SpamMessage = false;
		public override void Think()
		{
			if(Body.IsAlive && canGrowth && Body.Size < 200)
            {
				Body.Size += 5;
            }

			if(Body.Size >= 200)
				canGrowth = false;

			if (!canGrowth && !SpamMessage)
			{
				BroadcastMessage("Blight has taken it's true form! It turns its deadful stare upon you!");
				SpamMessage = true;
			}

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
//////////////////////////////////////////////////////////////////////Fire Blight////////////////////////////////
#region Fire Blight
namespace DOL.GS
{
    public class FireBlight : GameNPC
	{
		public FireBlight() : base()
		{
			IsNamed = true;
		}
		public BlightController Owner;
		public override int GetResist(eDamageType damageType)
		{
			switch (damageType)
			{
				case eDamageType.Slash: return 15;// dmg reduction for melee dmg
				case eDamageType.Crush: return 15;// dmg reduction for melee dmg
				case eDamageType.Thrust: return 15;// dmg reduction for melee dmg
				default: return 15;// dmg reduction for rest resists
			}
		}

		public override int MaxHealth
		{
			get { return 2500; }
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
		public override short Quickness { get => base.Quickness; set => base.Quickness = 80; }
		public override short Strength { get => base.Strength; set => base.Strength = 150; }
		public override bool AddToWorld()
		{
			Model = 26;
			Name = "Fire Blight";
			Level = (byte)Util.Random(38, 44);
			Size = 50;
			RespawnInterval = -1;
			RoamingRange = 200;

			LoadedFromScript = true;
			FireBlightBrain sbrain = new FireBlightBrain();
			SetOwnBrain(sbrain);
			bool success = base.AddToWorld();
			if (success)
			{
				new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(Show_Effect), 500);
			}
			return success;
		}
		#region Show Effects
		private protected int Show_Effect(ECSGameTimer timer)
		{
			if (IsAlive)
			{
				foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
					player.Out.SendSpellEffectAnimation(this, this, 4216, 0, false, 0x01);

				return 3000;
			}

			return 0;
		}
		
		#endregion
		public override void ProcessDeath(GameObject killer, PerformanceMeasurer measure = null)
        {
			if (Owner?.Brain is BlightControllerBrain brain)
				++brain.FireBlightsKilled;
			base.ProcessDeath(killer, measure);
        }
    }
}
namespace DOL.AI.Brain
{
    public class FireBlightBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public FireBlightBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 800;
			ThinkInterval = 1500;
		}
		public override void Think()
		{
			if (HasAggro && Body.TargetObject != null)
			{
				foreach (GameNPC npc in Body.GetNPCsInRadius(5000))
				{
					if (npc != null && npc.IsAlive && npc != Body && npc.Brain is FireBlightBrain brain)
					{
						GameLiving target = Body.TargetObject as GameLiving;
						if (!brain.HasAggro && brain != Body.Brain && target != null && target.IsAlive)
							brain.AddToAggroList(target, 10);
					}
				}
			}
			base.Think();
		}
	}
}
#endregion

#region Late Blight
namespace DOL.GS
{
    public class LateBlight : GameNPC
	{
		public LateBlight() : base()
		{
			IsNamed = true;
		}
		public BlightController Owner;
		public override int GetResist(eDamageType damageType)
		{
			switch (damageType)
			{
				case eDamageType.Slash: return 15;// dmg reduction for melee dmg
				case eDamageType.Crush: return 15;// dmg reduction for melee dmg
				case eDamageType.Thrust: return 15;// dmg reduction for melee dmg
				default: return 15;// dmg reduction for rest resists
			}
		}

		public override int MaxHealth
		{
			get { return 5000; }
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
		public override short Quickness { get => base.Quickness; set => base.Quickness = 80; }
		public override short Strength { get => base.Strength; set => base.Strength = 200; }
		public override bool AddToWorld()
		{
			Model = 26;
			Name = "Late Blight";
			Level = (byte)Util.Random(50, 55);
			Size = 70;
			RespawnInterval = -1;
			RoamingRange = 200;

			LoadedFromScript = true;
			LateBlightBrain sbrain = new LateBlightBrain();
			SetOwnBrain(sbrain);
			bool success = base.AddToWorld();
			if (success)
			{
				new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(Show_Effect), 500);
			}
			return success;
		}
		#region Show Effects
		private protected int Show_Effect(ECSGameTimer timer)
		{
			if (IsAlive)
			{
				foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
					player.Out.SendSpellEffectAnimation(this, this, 4216, 0, false, 0x01);

				return 3000;
			}
			return 0;
		}
		
		#endregion
		public override void ProcessDeath(GameObject killer, PerformanceMeasurer measure = null)
		{
			if (Owner?.Brain is BlightControllerBrain brain)
				++brain.LateBlightsKilled;
			base.ProcessDeath(killer, measure);
		}
	}
}
namespace DOL.AI.Brain
{
    public class LateBlightBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public LateBlightBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 800;
			ThinkInterval = 1500;
		}
		public override void Think()
		{
			if (HasAggro && Body.TargetObject != null)
			{
				foreach (GameNPC npc in Body.GetNPCsInRadius(5000))
				{
					if (npc != null && npc.IsAlive && npc != Body && npc.Brain is LateBlightBrain brain)
					{
						GameLiving target = Body.TargetObject as GameLiving;
						if (!brain.HasAggro && brain != Body.Brain && target != null && target.IsAlive)
							brain.AddToAggroList(target, 10);
					}
				}
			}
			base.Think();
		}
	}
}
#endregion

#region Flesh Blight
namespace DOL.GS
{
    public class FleshBlight : GameNPC
	{
		public FleshBlight() : base()
		{
			IsNamed = true;
		}
		public BlightController Owner;
		public override int GetResist(eDamageType damageType)
		{
			switch (damageType)
			{
				case eDamageType.Slash: return 15;// dmg reduction for melee dmg
				case eDamageType.Crush: return 15;// dmg reduction for melee dmg
				case eDamageType.Thrust: return 15;// dmg reduction for melee dmg
				default: return 15;// dmg reduction for rest resists
			}
		}

		public override int MaxHealth
		{
			get { return 10000; }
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
		public override short Quickness { get => base.Quickness; set => base.Quickness = 80; }
		public override short Strength { get => base.Strength; set => base.Strength = 200; }
		public override bool AddToWorld()
		{
			Model = 26;
			Name = "Flesh Blight";
			Level = (byte)Util.Random(60, 63);
			Size = 100;
			RespawnInterval = -1;
			RoamingRange = 200;

			LoadedFromScript = true;
			FleshBlightBrain sbrain = new FleshBlightBrain();
			SetOwnBrain(sbrain);
			bool success = base.AddToWorld();
			if (success)
			{
				new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(Show_Effect), 500);
			}
			return success;
		}
		#region Show Effects
		private protected int Show_Effect(ECSGameTimer timer)
		{
			if (IsAlive)
			{
				foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
					player?.Out.SendSpellEffectAnimation(this, this, 4216, 0, false, 0x01);

				return 3000;
			}

			return 0;
		}
		#endregion
		public override void ProcessDeath(GameObject killer, PerformanceMeasurer measure = null)
		{
			if (Owner?.Brain is BlightControllerBrain brain)
				++brain.FleshBlightsKilled;
			base.ProcessDeath(killer, measure);
		}
	}
}
namespace DOL.AI.Brain
{
    public class FleshBlightBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public FleshBlightBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 800;
			ThinkInterval = 1500;
		}
		public override void Think()
		{
			if (HasAggro && Body.TargetObject != null)
			{
				foreach (GameNPC npc in Body.GetNPCsInRadius(5000))
				{
					if (npc != null && npc.IsAlive && npc != Body && npc.Brain is FleshBlightBrain brain)
					{
						GameLiving target = Body.TargetObject as GameLiving;
						if (!brain.HasAggro && brain != Body.Brain && target != null && target.IsAlive)
							brain.AddToAggroList(target, 10);
					}
				}
			}
			base.Think();
		}
	}
}
#endregion

/// <summary>
/// //////////////////////////////////////////////////////////////Blight Controller/////////////////////////////
/// </summary>
#region Blight Controller - control when and what kind of blights will spawn
namespace DOL.GS
{
    public class BlightController : GameNPC
	{
		public BlightController() : base()
		{
		}
		public override bool IsVisibleToPlayers => true;
		public override bool AddToWorld()
		{
			Name = "Blight Controller";
			GuildName = "DO NOT REMOVE";
			Level = 50;
			Model = 665;
			RespawnInterval = 5000;
			Flags = (GameNPC.eFlags)28;
			SpawnFireBlight();

			BlightControllerBrain sbrain = new BlightControllerBrain();
			SetOwnBrain(sbrain);
			base.AddToWorld();
			return true;
		}
		public void SpawnFireBlight()
		{
			foreach (GameNPC npc in GetNPCsInRadius(8000))
			{
				if (npc.Brain is FireBlightBrain)
					return;
			}
			for (int i = 0; i < 8; i++)
			{
				FireBlight boss = new FireBlight();
				boss.X = X + Util.Random(-500, 500);
				boss.Y = Y + Util.Random(-500, 500);
				boss.Z = Z;
				boss.Heading = Heading;
				boss.CurrentRegion = CurrentRegion;
				boss.Owner = this;
				boss.AddToWorld();
			}
		}
	}
}

namespace DOL.AI.Brain
{
    public class BlightControllerBrain : APlayerVicinityBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

		public BlightControllerBrain()
			: base()
		{
			ThinkInterval = 1000;
		}
		private bool CreateLateBlight = false;
		private bool CreateFleshBlight = false;
		private bool CreateBlight = false;
		public int FireBlightsKilled = 0;
		public int LateBlightsKilled = 0;
		public int FleshBlightsKilled = 0;

		public void ResetBlightCycle()
		{
			foreach (GameNPC npc in Body.GetNPCsInRadius(8000))
			{
				if (npc.IsAlive && (npc.Brain is FireBlightBrain || npc.Brain is LateBlightBrain || npc.Brain is FleshBlightBrain))
					npc.RemoveFromWorld();
			}
			CreateLateBlight = false;
			CreateFleshBlight = false;
			CreateBlight = false;
			FireBlightsKilled = 0;
			LateBlightsKilled = 0;
			FleshBlightsKilled = 0;
		}

		public override void Think()
		{
			if(FireBlightsKilled == 8)
				SpawnLateBlight();
			if (LateBlightsKilled == 4)
				SpawnFleshBlight();
			if (FleshBlightsKilled == 2)
				SpawnBlight();
		}

		public void SpawnLateBlight()
		{
			foreach (GameNPC npc in Body.GetNPCsInRadius(8000))
			{
				if (npc.Brain is LateBlightBrain)
					return;
			}
			if (FireBlightsKilled == 8 && !CreateLateBlight)
			{
				for (int i = 0; i < 4; i++)
				{
					LateBlight boss = new LateBlight();
					boss.X = Body.X + Util.Random(-500, 500);
					boss.Y = Body.Y + Util.Random(-500, 500);
					boss.Z = Body.Z;
					boss.Heading = Body.Heading;
					boss.CurrentRegion = Body.CurrentRegion;
					boss.Owner = Body as BlightController;
					boss.AddToWorld();
				}
				CreateLateBlight = true;
			}
		}
		public void SpawnFleshBlight()
		{
			foreach (GameNPC npc in Body.GetNPCsInRadius(8000))
			{
				if (npc.Brain is FleshBlightBrain)
					return;
			}
			if (LateBlightsKilled == 4 && FireBlightsKilled == 8 && !CreateFleshBlight)
			{
				for (int i = 0; i < 2; i++)
				{
					FleshBlight boss = new FleshBlight();
					boss.X = Body.X + Util.Random(-500, 500);
					boss.Y = Body.Y + Util.Random(-500, 500);
					boss.Z = Body.Z;
					boss.Heading = Body.Heading;
					boss.CurrentRegion = Body.CurrentRegion;
					boss.Owner = Body as BlightController;
					boss.AddToWorld();
				}
				CreateFleshBlight = true;
			}
		}
		public void SpawnBlight()
		{
			foreach (GameNPC npc in Body.GetNPCsInRadius(8000))
			{
				if (npc.Brain is BlightBrain)
					return;
			}
			if (FleshBlightsKilled == 2 && LateBlightsKilled == 4 && FireBlightsKilled == 8 && !CreateBlight)
			{
				Blight boss = new Blight();
				boss.X = Body.X + Util.Random(-500, 500);
				boss.Y = Body.Y + Util.Random(-500, 500);
				boss.Z = Body.Z;
				boss.Heading = Body.Heading;
				boss.CurrentRegion = Body.CurrentRegion;
				boss.Owner = Body as BlightController;
				boss.AddToWorld();
				CreateBlight = true;
			}
		}
	}
}
#endregion
