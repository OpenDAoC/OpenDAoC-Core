using DOL.AI.Brain;
using DOL.GS;

namespace DOL.GS
{
	public class FallenOne : HideableNpc
	{
		public FallenOne() : base() { }
		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60160689);
			LoadTemplate(npcTemplate);

			SetHidden(!CurrentRegion.IsNightTime);
			FallenOneBrain sbrain = new FallenOneBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			return base.AddToWorld();
		}
	}
}
namespace DOL.AI.Brain
{
	public class FallenOneBrain : StandardMobBrain
	{
		public FallenOneBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 300;
		}
		public override void Think()
		{
			((HideableNpc)Body).SetHidden(!Body.CurrentRegion.IsNightTime && !Body.InCombat);
			base.Think();
		}
	}
}
