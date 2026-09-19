using System;
using DOL.AI.Brain;
using DOL.Events;

namespace DOL.GS
{
	public class MysticalSteed : GameGroupBoss
	{
		public MysticalSteed() : base() { }

		[ScriptLoadedEvent]
		public static void ScriptLoaded(DOLEvent e, object sender, EventArgs args)
		{
			if (log.IsInfoEnabled)
				log.Info("Mystical Steed Initializing...");
		}

		public override bool AddToWorld()
		{
			EpicBossBrain sbrain = new EpicBossBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			base.AddToWorld();
			return true;
		}
	}
}
