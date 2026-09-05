using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.AI.Brain
{
	public class AttackOwnerBrain : StandardMobBrain
	{
		public GameLiving m_owner;
		private readonly ABrain m_original_brain;
		public GameLiving m_sttCaster;

		public ABrain OriginalBrain => m_original_brain;

        public AttackOwnerBrain(GameLiving owner, ABrain originalBrain, GameLiving sttCaster = null)
			: base()
		{
			m_owner = owner;
			m_original_brain = originalBrain;
			m_sttCaster = sttCaster;
		}
		override protected GameLiving CalculateNextAttackTarget()
		{
			return m_owner;
		}
		public override bool Stop()
		{
			m_original_brain.Stop();
			return base.Stop();
		}
	}

}
