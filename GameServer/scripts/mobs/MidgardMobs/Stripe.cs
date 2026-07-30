using DOL.AI.Brain;
using DOL.GS;

namespace DOL.GS
{
	public class Stripe : HideableNpc
	{
		public Stripe() : base() { }

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60157492);
			LoadTemplate(npcTemplate);

			SetHidden(true);
			StripeBrain sbrain = new StripeBrain();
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
	public class StripeBrain : StandardMobBrain, IEncounterGateOwner
	{
		public StripeBrain() : base()
		{
			AggroLevel = 50;
			AggroRange = 300;
			ThinkInterval = 1000;
		}

		public EncounterKillCounter GateCounter { get; } = new("StripeGate", 20);

		public override void Think()
		{
			((HideableNpc)Body).SetHidden(!GateCounter.IsOpen);
			base.Think();
		}
	}
}

namespace DOL.GS
{
	public class StripeAdd : EncounterGateAdd
	{
		public StripeAdd() : base() { }

		public override string GateId => "StripeGate";

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60168027);
			LoadTemplate(npcTemplate);

			StripeAddBrain sbrain = new StripeAddBrain();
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
	public class StripeAddBrain : StandardMobBrain
	{
		public StripeAddBrain() : base()
		{
			ThinkInterval = 1500;
		}
		public override void Think()
		{
			base.Think();
		}
	}
}
