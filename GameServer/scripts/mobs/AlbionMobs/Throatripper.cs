using System.Threading;
using DOL.AI.Brain;
using DOL.GS;

namespace DOL.GS
{
	public class Throatripper : GameNPC
	{
		public Throatripper() : base() { }

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(12233);
			LoadTemplate(npcTemplate);
			//RespawnInterval = Util.Random(3600000, 7200000);

			ThroatripperAdd.ThroatripperAddCount = 0;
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
	public class ThroatripperBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        /// <summary>
        /// Keep track of Throatripper
        /// </summary>
        private static long m_throatRipperCount;
        
		public ThroatripperBrain() : base()
		{
			AggroLevel = 80;
			AggroRange = 400;
			ThinkInterval = 1000;
		}
		ushort oldModel;
		GameNPC.eFlags oldFlags;
		bool changed;
		public override void Think()
		{
			if (Interlocked.Increment(ref m_throatRipperCount) >= 10 && Body.CurrentRegion.IsNightTime)
			{
				if (changed)
				{
					Body.Flags = oldFlags;
					Body.Model = oldModel;
					changed = false;
				}
			}
			else
			{
				if (changed == false)
				{
					oldFlags = Body.Flags;
					Body.Flags ^= GameNPC.eFlags.CANTTARGET;
					Body.Flags ^= GameNPC.eFlags.DONTSHOWNAME;
					Body.Flags ^= GameNPC.eFlags.PEACE;

					if (oldModel == 0)
						oldModel = Body.Model;

					Body.Model = 1;
					changed = true;
				}
			}
			if (HasAggro && Body.TargetObject != null)
			{
				foreach (GameNPC npc in Body.GetNPCsInRadius(1000))
				{
					if (npc != null && npc.IsAlive && npc.Brain is ThroatripperAddBrain brain)
					{
						GameLiving target = Body.TargetObject as GameLiving;
						if (target != null && target.IsAlive && brain != null && !brain.HasAggro)
							brain.AddToAggroList(target, 10);
					}
				}
			}
			base.Think();
		}
	}
}

namespace DOL.GS
{
	public class ThroatripperAdd : GameNPC
	{
		public ThroatripperAdd() : base() { }

        private static long m_throatripperAddCount;
        public static long ThroatripperAddCount
        {
            set => Interlocked.Exchange(ref m_throatripperAddCount, value);
        }
        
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
        
		public override void Die(GameObject killer)
		{
			if (CurrentRegion.IsNightTime)
                Interlocked.Increment(ref m_throatripperAddCount);
			base.Die(killer);
		}
	}
}
namespace DOL.AI.Brain
{
	public class ThroatripperAddBrain : StandardMobBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		public ThroatripperAddBrain() : base()
		{
			AggroLevel = 0;
			AggroRange = 400;
			ThinkInterval = 1500;
		}
		public override void Think()
		{
			base.Think();
		}
	}
}
