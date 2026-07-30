using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
	public class Throatripper : HideableNpc
	{
		public Throatripper() : base() { }

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(12233);
			LoadTemplate(npcTemplate);

			SetHidden(true);
			ThroatripperBrain sbrain = new ThroatripperBrain();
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
	public class ThroatripperBrain : StandardMobBrain, IEncounterGateOwner
	{
		public ThroatripperBrain() : base()
		{
			AggroLevel = 80;
			AggroRange = 400;
			ThinkInterval = 1000;
		}

		public EncounterKillCounter GateCounter { get; } = new("ThroatripperGate", 10);

		public override void Think()
		{
			bool isNight = Body.CurrentRegion.IsNightTime;

			if (!isNight)
				GateCounter.Reset();

			((HideableNpc) Body).SetHidden(!(GateCounter.IsOpen && isNight) && !Body.InCombat);

			if (PullFriends(npc => npc.Brain is ThroatripperAddBrain, 1000) > 0)
				Message.MessageToArea(Body, "Throatripper's chilling howl echoes through the night!", eChatType.CT_Say, eChatLoc.CL_ChatWindow, WorldMgr.VISIBILITY_DISTANCE);
			base.Think();
		}
	}
}

namespace DOL.GS
{
	public class ThroatripperAdd : EncounterGateAdd
	{
		public ThroatripperAdd() : base() { }

		public override string GateId => "ThroatripperGate";
		protected override bool CountsTowardGate => CurrentRegion.IsNightTime;

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(12137);
			LoadTemplate(npcTemplate);

			ThroatripperAddBrain sbrain = new ThroatripperAddBrain();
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
	public class ThroatripperAddBrain : StandardMobBrain
	{
		public ThroatripperAddBrain() : base()
		{
			AggroLevel = 0;
			AggroRange = 400;
			ThinkInterval = 1500;
		}
	}
}
