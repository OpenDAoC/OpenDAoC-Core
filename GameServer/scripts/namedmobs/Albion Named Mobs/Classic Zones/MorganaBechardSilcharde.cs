using System;
using System.Numerics;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using OpenDAoC.Pathing;
using static DOL.GS.Pathfinder;

#region Morgana
namespace DOL.GS
{
	public class Morgana : GameNPC
	{
		public Morgana() : base() { }

		[ScriptLoadedEvent]
		public static void ScriptLoaded(DOLEvent e, object sender, EventArgs args)
		{
			if (log.IsInfoEnabled)
				log.Info("Morgana Initializing...");
		}
		public const int BechardMinionCount = 10;
		public const int SilchardeMinionCount = 10;
		public override bool AddToWorld()
		{
			foreach (GameNPC npc in GetNPCsInRadius(5000))
			{
				if (npc.Brain is MorganaBrain)
					return false;
			}
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(700000001);
			LoadTemplate(npcTemplate);

			MorganaBrain sbrain = new MorganaBrain();
			SetOwnBrain(sbrain);
			base.AddToWorld();
			return true;
		}
	}
}
namespace DOL.AI.Brain
{
	public class MorganaBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public MorganaBrain() : base()
		{
			AggroLevel = 0;
			AggroRange = 500;
			ThinkInterval = 1500;
		}
		public void BroadcastMessage(String message)
		{
			foreach (GamePlayer player in Body.GetPlayersInRadius(5000))
			{
				player.Out.SendMessage(message, eChatType.CT_Say, eChatLoc.CL_ChatWindow);
			}
		}
		public void BroadcastMessage2(String message)
		{
			foreach (GamePlayer player in Body.GetPlayersInRadius(5000))
			{
				player.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);
			}
		}
		ushort oldModel;
		GameNPC.eFlags oldFlags;
		bool changed;

		private bool Message = false;
		private bool SpawnDemons = false;
		private bool PlayerAreaCheck = false;
		public bool CanRemoveMorgana = false;
		private bool Morganacast = false;
		public int BechardDemonicMinionsKilled = 0;
		public int SilchardeDemonicMinionsKilled = 0;
		public bool BechardKilled = false;
		public bool SilchardeKilled = false;
		public override void Think()
		{
			if (!PlayerAreaCheck)
			{
				foreach (GamePlayer player in Body.GetPlayersInRadius(1000))
				{
					if (player != null && player.IsAlive && player.Client.Account.PrivLevel == 1)
					{
						if (Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.TryGetRuntime(player, "albion-academy-epic-50-symbol-of-the-broken-iv", out Blackthorn.GS.QuestDirector.QuestDirectorRuntimeState quest)
							&& quest.CurrentStepId == "02-twins")
						{
							SpawnDemons = true;
							player.Out.SendMessage("Ha, is this all the forces of Albion have to offer? I expected a whole army leaded by my brother Arthur, but what do they send a little group of adventurers lead by a poor " + player.CharacterClass.Name + "?",eChatType.CT_Say,eChatLoc.CL_ChatWindow);
							PlayerAreaCheck = true;
						}
					}
				}
			}
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(700000001);
			if(Morgana.BechardMinionCount > 0 && BechardDemonicMinionsKilled > 0 && Morgana.SilchardeMinionCount > 0 && SilchardeDemonicMinionsKilled > 0)
            {
				if(BechardDemonicMinionsKilled >= 10 && SilchardeDemonicMinionsKilled >= 10)
                {
					if(!Morganacast)
                    {
						BroadcastMessage2("You sense the tower is clear of necromantic ties!");
						if (!Message)
						{
							BroadcastMessage("Morgana shouts, \"I cannot believe my creations have been undone so easily! Heed my words mortal! You may have won this battle but I shall return! On that day all who walk this realm will know what fear truly is!" +
								" The walls of Camelot shall fall and a new order, MY order, shall reign eternal!\"");
							Message = true;
						}
						foreach (GamePlayer player in Body.GetPlayersInRadius(4000))
						{
							if (player != null)
								player.Out.SendSpellCastAnimation(Body, 9103, 3);
						}
						new ECSGameTimer(Body, new ECSGameTimer.ECSTimerCallback(MorganaCast), 2000);
						Morganacast = true;
                    }
                }
            }
			if (!SpawnDemons || (CanRemoveMorgana && SpawnDemons && BechardKilled && SilchardeKilled))
			{
				if (changed == false)
				{
					oldFlags = Body.Flags;
					Body.Flags ^= GameNPC.eFlags.CANTTARGET;
					Body.Flags ^= GameNPC.eFlags.DONTSHOWNAME;
					//Body.Flags ^= GameNPC.eFlags.PEACE;

					if (oldModel == 0)
						oldModel = Body.Model;

					Body.Model = 1;
					changed = true;
				}
			}
			else
			{
				if (changed)
				{
					Body.Flags = (GameNPC.eFlags)npcTemplate.Flags;
					Body.Model = Convert.ToUInt16(npcTemplate.Model);
					SpawnBechard();
					SpawnSilcharde();
					changed = false;
				}
			}
			base.Think();
		}
		private int MorganaCast(ECSGameTimer timer)
        {
			foreach (GamePlayer player in Body.GetPlayersInRadius(5000))
			{
				if (player != null)
					player.Out.SendSpellEffectAnimation(Body, Body, 9103, 0, false, 1);
			}
			CanRemoveMorgana = true;
			int resetTimer = Properties.SET_EPIC_QUEST_ENCOUNTER_RESPAWNINTERVAL * 60000;//1h to reset encounter
			new ECSGameTimer(Body, new ECSGameTimer.ECSTimerCallback(RestartMorgana), resetTimer);//reset whole encounter here
			return 0;
        }
		private int RestartMorgana(ECSGameTimer timer)//here we reset whole encounter
		{
			Message = false;
			PlayerAreaCheck = false;
			Morganacast = false;
			SpawnDemons = false;
			CanRemoveMorgana = false;
			BechardKilled = false;
			SilchardeKilled = false;
			BechardDemonicMinionsKilled = 0;
			SilchardeDemonicMinionsKilled = 0;
			return 0;
		}
		private void SpawnBechard()
		{
			foreach (GameNPC mob in Body.GetNPCsInRadius(5000))
			{
				if (mob.Brain is BechardBrain)
					return;
			}
			Bechard npc = new Bechard();
			npc.X = 306044;
			npc.Y = 670253;
			npc.Z = 3028;
			npc.Heading = 3232;
			npc.CurrentRegion = Body.CurrentRegion;
			npc.OwnerBrain = this;
			npc.AddToWorld();
		}
		private void SpawnSilcharde()
		{
			foreach (GameNPC mob in Body.GetNPCsInRadius(5000))
			{
				if (mob.Brain is SilchardeBrain)
					return;
			}
			Silcharde npc = new Silcharde();
			npc.X = 306132;
			npc.Y = 669983;
			npc.Z = 3040;
			npc.Heading = 3148;
			npc.CurrentRegion = Body.CurrentRegion;
			npc.OwnerBrain = this;
			npc.AddToWorld();
		}
	}
}
#endregion

#region Bechard
namespace DOL.GS
{
	public class Bechard : GameEpicNPC
	{
		public Bechard() : base() { IsNamed = true; }
		public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
		{
			if (source is GamePlayer || source is GameSummonedPet)
			{
				if (IsOutOfTetherRange)
				{
					if (damageType == eDamageType.Body || damageType == eDamageType.Cold ||
						damageType == eDamageType.Energy || damageType == eDamageType.Heat
						|| damageType == eDamageType.Matter || damageType == eDamageType.Spirit ||
						damageType == eDamageType.Crush || damageType == eDamageType.Thrust
						|| damageType == eDamageType.Slash)
					{
						GamePlayer truc;
						if (source is GamePlayer)
							truc = (source as GamePlayer);
						else
							truc = ((source as GameSummonedPet).Owner as GamePlayer);
						if (truc != null)
							truc.Out.SendMessage(Name + " can't be attacked from this distance!", eChatType.CT_System, eChatLoc.CL_ChatWindow);
						base.TakeDamage(source, damageType, 0, 0);
						return;
					}
				}
				else //take dmg
				{
					base.TakeDamage(source, damageType, damageAmount, criticalAmount);
				}
			}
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
			get { return 7000; }
		}
		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(700000009);
			LoadTemplate(npcTemplate);

			BechardBrain sbrain = new BechardBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = true;
			RespawnInterval = -1;
			base.AddToWorld();

			MorganaBrain owner = ResolveOwnerBrain();

			if (owner != null)
				owner.BechardKilled = false;

			return true;
		}
		public MorganaBrain OwnerBrain;
		private MorganaBrain ResolveOwnerBrain()
		{
			if (OwnerBrain == null || OwnerBrain.Body == null || OwnerBrain.Body.Brain != OwnerBrain || OwnerBrain.Body.ObjectState is not eObjectState.Active)
			{
				OwnerBrain = null;
				foreach (GameNPC mob in GetNPCsInRadius(5000))
				{
					if (mob.Brain is MorganaBrain brain)
					{
						OwnerBrain = brain;
						break;
					}
				}
			}
			return OwnerBrain;
		}
		public override void ProcessDeath(GameObject killer, PerformanceMeasurer measure = null)
		{
			MorganaBrain owner = ResolveOwnerBrain();

			if (owner != null)
				owner.BechardKilled = true;

			SpawnDemonic(owner);
			base.ProcessDeath(killer, measure);
		}
		private void SpawnDemonic(MorganaBrain owner)
		{
			Point3D spawn = new Point3D(306041, 670103, 3310);
			Vector3 position = new(spawn.X, spawn.Y, spawn.Z);
			Zone zone = CurrentZone;
			bool usePathfinding = zone != null && zone.IsPathfindingEnabled;
			EDtPolyFlags[] filters = usePathfinding ? PathfindingProvider.Instance.DefaultFilters : null;

			for (int i = 0; i < Morgana.BechardMinionCount + Util.Random(4, 6); i++)
			{
				// Pick positions on the navmesh whenever possible, so that minions can't spawn inside walls.
				Vector3 spawnPoint = usePathfinding ?
					PathfindingProvider.Instance.GetRandomPoint(zone, position, 150, filters) ?? position :
					new(spawn.X + Util.Random(-150, 150), spawn.Y + Util.Random(-150, 150), spawn.Z);

				DemonicMinion npc = new DemonicMinion();
				npc.X = (int) spawnPoint.X;
				npc.Y = (int) spawnPoint.Y;
				npc.Z = (int) spawnPoint.Z;
				npc.Heading = 3148;
				npc.CurrentRegion = CurrentRegion;
				npc.PackageID = "BechardMinion";
				npc.OwnerBrain = owner;
				npc.AddToWorld();
			}
		}
		public override void DealDamage(AttackData ad)
		{
			if (ad != null && ad.AttackType == AttackData.eAttackType.Spell && ad.Damage > 0 && ad.DamageType == eDamageType.Body)
			{
				Health += ad.Damage;
			}
			base.DealDamage(ad);
		}
	}
}
namespace DOL.AI.Brain
{
	public class BechardBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public BechardBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 500;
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
			if (HasAggro && Body.TargetObject != null)
            {
				GameLiving target = Body.TargetObject as GameLiving;
				foreach(GameNPC npc in Body.GetNPCsInRadius(2000))
                {
					if(npc != null && npc.IsAlive && npc.Brain is SilchardeBrain brain)
                    {
						if (brain != null && !brain.HasAggro && target != null && target.IsAlive)
							brain.AddToAggroList(target, 100);
                    }
                }					
            }
			base.Think();
		}
    }
}
#endregion

#region Silcharde
namespace DOL.GS
{
	public class Silcharde : GameEpicNPC
	{
		public Silcharde() : base() { IsNamed = true; }
		public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
		{
			if (source is GamePlayer || source is GameSummonedPet)
			{
				if (IsOutOfTetherRange)
				{
					if (damageType == eDamageType.Body || damageType == eDamageType.Cold ||
						damageType == eDamageType.Energy || damageType == eDamageType.Heat
						|| damageType == eDamageType.Matter || damageType == eDamageType.Spirit ||
						damageType == eDamageType.Crush || damageType == eDamageType.Thrust
						|| damageType == eDamageType.Slash)
					{
						GamePlayer truc;
						if (source is GamePlayer)
							truc = (source as GamePlayer);
						else
							truc = ((source as GameSummonedPet).Owner as GamePlayer);
						if (truc != null)
							truc.Out.SendMessage(Name + " can't be attacked from this distance!", eChatType.CT_System, eChatLoc.CL_ChatWindow);
						base.TakeDamage(source, damageType, 0, 0);
						return;
					}
				}
				else //take dmg
				{
					base.TakeDamage(source, damageType, damageAmount, criticalAmount);
				}
			}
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
			get { return 7000; }
		}
		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(700000008);
			LoadTemplate(npcTemplate);

			SilchardeBrain sbrain = new SilchardeBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = true;
			RespawnInterval = -1;
			base.AddToWorld();

			MorganaBrain owner = ResolveOwnerBrain();

			if (owner != null)
				owner.SilchardeKilled = false;

			return true;
		}

		public MorganaBrain OwnerBrain;
		private MorganaBrain ResolveOwnerBrain()
		{
			if (OwnerBrain == null || OwnerBrain.Body == null || OwnerBrain.Body.Brain != OwnerBrain || OwnerBrain.Body.ObjectState is not eObjectState.Active)
			{
				OwnerBrain = null;
				foreach (GameNPC mob in GetNPCsInRadius(5000))
				{
					if (mob.Brain is MorganaBrain brain)
					{
						OwnerBrain = brain;
						break;
					}
				}
			}
			return OwnerBrain;
		}
		public override void ProcessDeath(GameObject killer, PerformanceMeasurer measure = null)
		{
			MorganaBrain owner = ResolveOwnerBrain();

			if (owner != null)
				owner.SilchardeKilled = true;

			SpawnDemonic(owner);
			base.ProcessDeath(killer, measure);
		}
		private void SpawnDemonic(MorganaBrain owner)
		{
			Point3D spawn = new Point3D(306041, 670103, 3310);
			Vector3 position = new(spawn.X, spawn.Y, spawn.Z);
			Zone zone = CurrentZone;
			bool usePathfinding = zone != null && zone.IsPathfindingEnabled;
			EDtPolyFlags[] filters = usePathfinding ? PathfindingProvider.Instance.DefaultFilters : null;

			for (int i = 0; i < Morgana.SilchardeMinionCount + Util.Random(4, 6); i++)
			{
				// Pick positions on the navmesh whenever possible, so that minions can't spawn inside walls.
				Vector3 spawnPoint = usePathfinding ?
					PathfindingProvider.Instance.GetRandomPoint(zone, position, 150, filters) ?? position :
					new(spawn.X + Util.Random(-150, 150), spawn.Y + Util.Random(-150, 150), spawn.Z);

				DemonicMinion npc = new DemonicMinion();
				npc.X = (int) spawnPoint.X;
				npc.Y = (int) spawnPoint.Y;
				npc.Z = (int) spawnPoint.Z;
				npc.Heading = 3148;
				npc.CurrentRegion = CurrentRegion;
				npc.PackageID = "SilchardeMinion";
				npc.OwnerBrain = owner;
				npc.AddToWorld();
			}
		}
	}
}
namespace DOL.AI.Brain
{
	public class SilchardeBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public SilchardeBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 500;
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
			if (HasAggro && Body.TargetObject != null)
			{
				GameLiving target = Body.TargetObject as GameLiving;
				foreach (GameNPC npc in Body.GetNPCsInRadius(2000))
				{
					if (npc != null && npc.IsAlive && npc.Brain is BechardBrain brain)
					{
						if (brain != null && !brain.HasAggro && target != null && target.IsAlive)
							brain.AddToAggroList(target, 100);
					}
				}
			}
			base.Think();
		}
	}
}
#endregion

#region demonic minion
namespace DOL.GS
{
	public class DemonicMinion : GameNPC
	{
		public DemonicMinion() : base() { }

		public override bool AddToWorld()
		{
			Name = "demonic minion";
			Level = (byte)Util.Random(30, 33);
			Model = 606;
			RoamingRange = 200;
			MaxSpeedBase = 245;
			Flags = eFlags.FLYING;

			DemonicMinionBrain sbrain = new DemonicMinionBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = true;
			RespawnInterval = -1;
			base.AddToWorld();
			return true;
		}
		public MorganaBrain OwnerBrain;
		public override void ProcessDeath(GameObject killer, PerformanceMeasurer measure = null)
		{
			if (OwnerBrain == null || OwnerBrain.Body == null || OwnerBrain.Body.Brain != OwnerBrain || OwnerBrain.Body.ObjectState is not eObjectState.Active)
			{
				OwnerBrain = null;
				foreach (GameNPC npc in WorldMgr.GetNPCsFromRegion(CurrentRegionID))
				{
					if (npc.Brain is MorganaBrain brain)
					{
						OwnerBrain = brain;
						break;
					}
				}
			}
			if (OwnerBrain != null)
			{
				if (PackageID == "BechardMinion")
					++OwnerBrain.BechardDemonicMinionsKilled;
				if (PackageID == "SilchardeMinion")
					++OwnerBrain.SilchardeDemonicMinionsKilled;
			}
			base.ProcessDeath(killer, measure);
		}
	}
}
namespace DOL.AI.Brain
{
	public class DemonicMinionBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public DemonicMinionBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 500;
			ThinkInterval = 1500;
		}
		public override void Think()
		{
			base.Think();
		}
	}
}
#endregion
