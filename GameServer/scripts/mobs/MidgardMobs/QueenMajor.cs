using DOL.AI.Brain;
using DOL.GS;

namespace DOL.GS
{
	public class QueenMajor : HideableNpc
	{
		public QueenMajor() : base() { }

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60157467);
			LoadTemplate(npcTemplate);

			SetHidden(true);
			QueenMajorBrain sbrain = new QueenMajorBrain();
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
	public class QueenMajorBrain : StandardMobBrain, IEncounterGateOwner
	{
		public QueenMajorBrain() : base()
		{
			AggroLevel = 80;
			AggroRange = 400;
			ThinkInterval = 1000;
		}

		public EncounterKillCounter GateCounter { get; } = new("QueenMajorGate", 20);

		public override void Think()
		{
			((HideableNpc)Body).SetHidden(!GateCounter.IsOpen);
			PullFriends(npc => npc.Brain is QueenMajorAddBrain, 1000);
			PullFriends("QueenMajorBaf", 1000);
			base.Think();
		}
	}
}

namespace DOL.GS
{
	public class QueenMajorAdd : EncounterGateAdd
	{
		public QueenMajorAdd() : base() { }

		public override string GateId => "QueenMajorGate";

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60158058);
			LoadTemplate(npcTemplate);

			QueenMajorAddBrain sbrain = new QueenMajorAddBrain();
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
	public class QueenMajorAddBrain : StandardMobBrain
	{
		public QueenMajorAddBrain() : base()
		{
			AggroLevel = 0;
			AggroRange = 400;
			ThinkInterval = 1500;
		}
	}
}
