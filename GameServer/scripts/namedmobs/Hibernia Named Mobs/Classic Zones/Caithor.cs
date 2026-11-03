using System;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;

namespace DOL.GS
{
	public class Caithor : GameGroupBoss
	{
		public Caithor() : base()
		{
			IsNamed = true;
			DamageFactor = 1.5;
		}

		public override short MaxSpeedBase => (short) (191 + Level * 2);
		public override int RespawnInterval { get => -1; set { } }

		[ScriptLoadedEvent]
		public static void ScriptLoaded(DOLEvent e, object sender, EventArgs args)
		{
			if (log.IsInfoEnabled)
				log.Info("Caithor Initializing...");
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
			return 350;
		}
		public override double GetArmorAbsorb(eArmorSlot slot)
		{
			// 85% ABS is cap.
			return 0.20;
		}
		public override int MaxHealth
		{
			get { return 10000; }
		}
		public GhostOfCaithor GhostOwner;
		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(50023);
			LoadTemplate(npcTemplate);

			if (GhostOwner?.Brain is GhostOfCaithorBrain brain)
				brain.DorochaKilled = 0;
			CaithorBrain sbrain = new CaithorBrain();
			SetOwnBrain(sbrain);
			(GhostOwner?.Brain as StandardMobBrain)?.RaidEncounter?.TransferOwnership(sbrain);
			LoadedFromScript = true;
			RespawnInterval = -1;
			base.AddToWorld();
			SpawnDorochas();
			return true;
		}
		private void SpawnDorochas()
		{
			for (int i = 0; i < 4; i++)
			{
				GameNPC npc = new GameNPC();
				INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60160718);
				npc.LoadTemplate(npcTemplate);
				npc.X = X + Util.Random(-100, 100);
				npc.Y = Y + Util.Random(-100, 100);
				npc.Z = Z;
				npc.Heading = Heading;
				npc.CurrentRegion = CurrentRegion;
				npc.PackageID = "RealCaithorDorocha";
				npc.RespawnInterval = -1;
				npc.AddToWorld();

				if ((Brain as StandardMobBrain)?.RaidEncounter is RaidEncounter encounter)
				{
					encounter.RegisterAdd(npc);

					if (npc.Brain is StandardMobBrain addBrain)
						addBrain.RaidEncounter = encounter;
				}
			}
		}
		public override void ProcessDeath(GameObject killer, PerformanceMeasurer measure = null)
        {
			foreach(GameNPC npc in GetNPCsInRadius(8000))
            {
				if (npc.IsAlive && npc != null && npc.PackageID == "RealCaithorDorocha")
					npc.Die(this);
            }
			base.ProcessDeath(killer, measure);
        }
    }
}
namespace DOL.AI.Brain
{
	public class CaithorBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public CaithorBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 1200;
			ThinkInterval = 1500;
		}

		private bool _encounterStarted;
		private long _lastEncounterActivity;

		public override void Think()
		{
			if (RaidEncounter is RaidEncounter encounter && encounter.Owner == this)
			{
				if (encounter.Active)
				{
					if (!_encounterStarted || HasAggro || encounter.GetActiveAttackerCount() > 0)
					{
						_encounterStarted = true;
						_lastEncounterActivity = GameLoop.GameLoopTime;
					}
					else if (GameLoop.GameLoopTime - _lastEncounterActivity > GhostOfCaithorBrain.ENCOUNTER_RESET_DELAY)
					{
						ResetEncounter(encounter);
						return;
					}
				}
				else if (_encounterStarted)
				{
					ResetEncounter(encounter);
					return;
				}
			}

			if (!CheckProximityAggro())
			{
				//set state to RETURN TO SPAWN
				FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
				Body.Health = Body.MaxHealth;
			}
			if(Body.TargetObject != null && HasAggro)
            {
				foreach (GameNPC npc in Body.GetNPCsInRadius(2000))
				{
					GameLiving target = Body.TargetObject as GameLiving;
					if (npc != null && npc.IsAlive)
					{
						if (npc.Brain is CaithorDorochaBrain brain)
						{
							if (brain != null && target != null && !brain.HasAggro && target.IsAlive)
								brain.AddToAggroList(target, 10);
						}
						if(npc.PackageID == "RealCaithorDorocha" && npc.Brain is StandardMobBrain brain2)
                        {
							if (brain2 != null && target != null && !brain2.HasAggro && target.IsAlive)
								brain2.AddToAggroList(target, 10);
						}

					}
				}
            }
			base.Think();
		}

		private void ResetEncounter(RaidEncounter encounter)
		{
			_encounterStarted = false;
			Disengage();
			encounter.Clear();
			Body.Health = Body.MaxHealth;
		}
	}
}
#region Ghost of Caithor
namespace DOL.GS
{
	public class GhostOfCaithor : GameEpicNPC
	{
		public GhostOfCaithor() : base() { }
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
		#region Stats
		public override short Dexterity { get => base.Dexterity; set => base.Dexterity = 200; }
		public override short Quickness { get => base.Quickness; set => base.Quickness = 80; }
		public override short Strength { get => base.Strength; set => base.Strength = 400; }
		#endregion
		private Caithor _realCaithor;
		public bool IsRealCaithorUp()
		{
			if (_realCaithor != null && _realCaithor.IsAlive && _realCaithor.ObjectState is eObjectState.Active)
				return true;

			foreach (GameNPC npc in WorldMgr.GetNPCsFromRegion(CurrentRegionID))
			{
				if (npc is Caithor caithor && caithor.IsAlive && caithor.ObjectState is eObjectState.Active)
					return true;
			}

			return false;
		}
		public override int RespawnTimerCallback(ECSGameTimer respawnTimer)
		{
			// The real Caithor is the active encounter. Keep this Giant's respawn
			// timer alive until that encounter is gone, otherwise the same dorocha
			// wave could create a second real Caithor.
			if (IsRealCaithorUp())
				return 60000;

			return base.RespawnTimerCallback(respawnTimer);
		}
		public override bool AddToWorld()
		{
			foreach (GameNPC npc in GetNPCsInRadius(8000))
			{
				if (npc.Brain is GhostOfCaithorBrain)
					return false;
			}
			Name = "Giant Caithor";
			Level = (byte)Util.Random(62, 65);
			Model = 339;
			Size = 160;
			TetherRange = 4000;
			Flags = 0;
			LoadEquipmentTemplateFromDatabase("65b95161-a813-41cb-be0c-a57d132f8173");

			GhostOfCaithorBrain sbrain = new GhostOfCaithorBrain();
			sbrain.RaidEncounter = new(sbrain);
			SetOwnBrain(sbrain);
			LoadedFromScript = false;
			RespawnInterval = ServerProperties.Properties.SET_EPIC_QUEST_ENCOUNTER_RESPAWNINTERVAL * 60000;//1min is 60000 miliseconds
			SaveIntoDatabase();
			base.AddToWorld();

			foreach (GameNPC npc in WorldMgr.GetNPCsFromRegion(CurrentRegionID))
			{
				if (npc.Brain is CaithorDorochaBrain dorochaBrain)
					dorochaBrain.RaidEncounter = sbrain.RaidEncounter;
			}

			return true;
		}
        public override void ProcessDeath(GameObject killer, PerformanceMeasurer measure = null)
        {
			var despawnGiantCaithorTimer2 = TempProperties.GetProperty<ECSGameTimer>("giantcaithor_despawn2");
			if (despawnGiantCaithorTimer2 != null)
			{
				despawnGiantCaithorTimer2.Stop();
				TempProperties.RemoveProperty("giantcaithor_despawn2");
			}
			var despawnGiantCaithorTimer = TempProperties.GetProperty<ECSGameTimer>("giantcaithor_despawn");
			if (despawnGiantCaithorTimer != null)
			{
				despawnGiantCaithorTimer.Stop();
				TempProperties.RemoveProperty("giantcaithor_despawn");
			}
			SpawnCaithor();
            base.ProcessDeath(killer, measure);
        }
		private void SpawnCaithor()
		{
			if (IsRealCaithorUp())
				return;

			Caithor npc = new Caithor();
			npc.X = 470547;
			npc.Y = 531497;
			npc.Z = 4984;
			npc.Heading = 3319;
			npc.CurrentRegion = CurrentRegion;
			npc.GhostOwner = this;
			_realCaithor = npc;
			npc.AddToWorld();
		}
	}
}
namespace DOL.AI.Brain
{
	public class GhostOfCaithorBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public GhostOfCaithorBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 1200;
			ThinkInterval = 1500;
		}
		ushort oldModel;
		bool changed;
		private const GameNPC.eFlags HIDDEN_FLAGS = GameNPC.eFlags.CANTTARGET | GameNPC.eFlags.DONTSHOWNAME | GameNPC.eFlags.PEACE;
		public bool despawnGiantCaithor = false;
		public int DorochaKilled = 0;
		public const int ENCOUNTER_RESET_DELAY = 300000;
		private bool _encounterStarted;
		private long _lastEncounterActivity;
		public override void Think()
		{
			if (RaidEncounter is RaidEncounter encounter && encounter.Owner == this)
			{
				if (encounter.Active)
				{
					if (!_encounterStarted || Body.InCombat || encounter.GetActiveAttackerCount() > 0)
					{
						_encounterStarted = true;
						_lastEncounterActivity = GameLoop.GameLoopTime;
					}
					else if (GameLoop.GameLoopTime - _lastEncounterActivity > ENCOUNTER_RESET_DELAY)
						ResetEncounter(encounter);
				}
				else if (_encounterStarted)
					ResetEncounter(encounter);
			}

			bool realCaithorUp = Body is GhostOfCaithor ghost && ghost.IsRealCaithorUp();
			if (DorochaKilled >= 5 && !realCaithorUp)
			{
				if (changed || (Body.Flags & HIDDEN_FLAGS) != 0 || Body.Model == 1)
					RevealGiantCaithor();
			}
			else
			{
				HideGiantCaithor();
			}
			if (!Body.InCombatInLast(30000) && !despawnGiantCaithor && Body.Model == 339)//5min
            {
				ECSGameTimer _despawnTimer2 = new ECSGameTimer(Body, new ECSGameTimer.ECSTimerCallback(DespawnGiantCaithor), 300000);//5min to despawn
				Body.TempProperties.SetProperty("giantcaithor_despawn2", _despawnTimer2);
				despawnGiantCaithor = true;
            }
			base.Think();
		}

		private void ResetEncounter(RaidEncounter encounter)
		{
			_encounterStarted = false;
			encounter.Clear();
			DorochaKilled = 0;
			Body.Health = Body.MaxHealth;
		}

		private int DespawnGiantCaithor(ECSGameTimer timer)
		{
			if (!HasAggro)
			{
				var despawnGiantCaithorTimer = Body.TempProperties.GetProperty<ECSGameTimer>("giantcaithor_despawn");
				if (despawnGiantCaithorTimer != null)
				{
					despawnGiantCaithorTimer.Stop();
					Body.TempProperties.RemoveProperty("giantcaithor_despawn");
				}				
				DorochaKilled = 0;
				HideGiantCaithor();
			}
			despawnGiantCaithor = false;
			return 0;
		}

		private void HideGiantCaithor()
		{
			if (!changed && Body.Model != 1)
				oldModel = Body.Model;

			if (oldModel == 0)
				oldModel = 339;

			if ((Body.Flags & HIDDEN_FLAGS) != HIDDEN_FLAGS)
				Body.Flags |= HIDDEN_FLAGS;

			if (Body.Model != 1)
				Body.Model = 1;

			changed = true;
		}

		private void RevealGiantCaithor()
		{
			Body.Flags &= ~HIDDEN_FLAGS;
			ushort visibleModel = oldModel == 0 ? (ushort)339 : oldModel;
			if (Body.Model != visibleModel)
				Body.Model = visibleModel;

			changed = false;
		}
	}
}
#endregion

#region Caithor far dorochas
namespace DOL.GS
{
	public class CaithorDorocha : GameNPC
	{
		public CaithorDorocha() : base() { }

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60160718);
			LoadTemplate(npcTemplate);
			EquipmentTemplateID = "65b95161-a813-41cb-be0c-a57d132f8173";

			CaithorDorochaBrain sbrain = new CaithorDorochaBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = false;
			SaveIntoDatabase();
			base.AddToWorld();
			sbrain.RaidEncounter = GetGhostBrain()?.RaidEncounter;
			return true;
		}
		private GhostOfCaithorBrain _ghostBrain;
		private GhostOfCaithorBrain GetGhostBrain()
		{
			if (_ghostBrain == null || _ghostBrain.Body == null || _ghostBrain.Body.Brain != _ghostBrain || _ghostBrain.Body.ObjectState is not eObjectState.Active)
			{
				_ghostBrain = null;
				foreach (GameNPC npc in WorldMgr.GetNPCsFromRegion(CurrentRegionID))
				{
					if (npc.Brain is GhostOfCaithorBrain brain)
					{
						_ghostBrain = brain;
						break;
					}
				}
			}
			return _ghostBrain;
		}
        public override void ProcessDeath(GameObject killer, PerformanceMeasurer measure = null)
        {
			GhostOfCaithorBrain ghostBrain = GetGhostBrain();
			if (ghostBrain != null && ghostBrain.Body is GhostOfCaithor ghost && !ghost.IsRealCaithorUp())
				++ghostBrain.DorochaKilled;
            base.ProcessDeath(killer, measure);
        }
    }
}
namespace DOL.AI.Brain
{
	public class CaithorDorochaBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public CaithorDorochaBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 500;
			ThinkInterval = 1500;
		}
		public override void Think()
		{
			if (HasAggro && RaidEncounter is { Active: false } encounter && encounter.Owner is GhostOfCaithorBrain)
				encounter.Snapshot(Body, this);

			base.Think();
		}
	}
}
#endregion
