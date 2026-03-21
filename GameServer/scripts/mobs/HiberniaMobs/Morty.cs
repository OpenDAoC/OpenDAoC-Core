using DOL.AI.Brain;
using DOL.GS;

namespace DOL.GS
{
	public class Morty : GameNPC
	{
		public Morty() : base() { }

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(50013);
			LoadTemplate(npcTemplate);
			//RespawnInterval = Util.Random(3600000, 7200000);

			MortyBrain sbrain = new MortyBrain();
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
	public class MortyBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public MortyBrain() : base()
		{
			AggroLevel = 0;
			AggroRange = 0;
			ThinkInterval = 1000;
		}
		bool changed;
		bool initialized;
		ushort originalModel;
		GameNPC.eFlags originalFlags;
		public override void Think()
		{
			if (!initialized)
			{
				originalFlags = Body.Flags;
				originalModel = Body.Model;
				initialized = true;
			}
			uint hour = WorldMgr.GetCurrentGameTime() / 1000 / 60 / 60;
			//uint minute = WorldMgr.GetCurrentGameTime() / 1000 / 60 % 60;
			//log.Warn("Current time: " + hour + ":" + minute);
			if (hour >= 8 && hour < 12) // 8am to 12am
			{
				if (changed)
				{
					Body.Flags = originalFlags;
					Body.Model = originalModel;
					changed = false;
				}
			}
			else
			{
				if (changed == false)
				{
					Body.Flags ^= GameNPC.eFlags.CANTTARGET;
					Body.Flags ^= GameNPC.eFlags.DONTSHOWNAME;
					Body.Flags ^= GameNPC.eFlags.PEACE;
					Body.Model = 1;
					changed = true;
				}
			}
			base.Think();
		}
	}
}

