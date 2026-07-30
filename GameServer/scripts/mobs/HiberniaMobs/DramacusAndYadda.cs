using DOL.AI.Brain;
using DOL.GS;

namespace DOL.GS
{
	public class Dramacus : GameNPC
	{
		public Dramacus() : base() { }

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60160118);
			LoadTemplate(npcTemplate);

			DramacusBrain sbrain = new DramacusBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			return base.AddToWorld();
		}
	}
}
namespace DOL.AI.Brain
{
	public class DramacusBrain : StandardMobBrain
	{
		public DramacusBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 400;
		}
		public override void Think()
		{
			PullFriends(npc => npc.Brain is YaddaBrain, 4000);
			base.Think();
		}
	}
}

namespace DOL.GS
{
	public class Yadda : GameNPC
	{
		public Yadda() : base() { }

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60168085);
			LoadTemplate(npcTemplate);

			YaddaBrain sbrain = new YaddaBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			return base.AddToWorld();
		}
	}
}
namespace DOL.AI.Brain
{
	public class YaddaBrain : StandardMobBrain
	{
		public YaddaBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 400;
		}
		public override void Think()
		{
			PullFriends(npc => npc.Brain is DramacusBrain, 4000);
			base.Think();
		}
	}
}
