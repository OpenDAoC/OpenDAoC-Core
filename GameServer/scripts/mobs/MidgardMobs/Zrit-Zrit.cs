using DOL.AI.Brain;
using DOL.GS;

namespace DOL.GS
{
	public class ZritZrit : HideableNpc
	{
		public ZritZrit() : base() { }

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60157491);
			LoadTemplate(npcTemplate);

			SetHidden(true);
			ZritZritBrain sbrain = new ZritZritBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			base.AddToWorld();
			return true;
		}
	}
}
namespace DOL.AI.Brain
{
	public class ZritZritBrain : StandardMobBrain, IEncounterGateOwner
	{
		public ZritZritBrain() : base()
		{
			AggroLevel = 50;
			AggroRange = 300;
			ThinkInterval = 1000;
		}

		public EncounterKillCounter GateCounter { get; } = new("ZritZritGate", 20);

		public override void Think()
		{
			((HideableNpc)Body).SetHidden(!GateCounter.IsOpen);
			base.Think();
		}
	}
}

namespace DOL.GS
{
	public class ZritZritAdd : EncounterGateAdd
	{
		public ZritZritAdd() : base() { }

		public override string GateId => "ZritZritGate";

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60167079);
			LoadTemplate(npcTemplate);

			ZritZritAddBrain sbrain = new ZritZritAddBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			base.AddToWorld();
			return true;
		}
	}
}
namespace DOL.AI.Brain
{
	public class ZritZritAddBrain : StandardMobBrain
	{
		public ZritZritAddBrain() : base()
		{
			ThinkInterval = 1500;
		}
	}
}
