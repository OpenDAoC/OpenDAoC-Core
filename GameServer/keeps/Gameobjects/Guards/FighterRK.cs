using DOL.GS.PacketHandler;
using DOL.AI.Brain;
using DOL.Language;

namespace DOL.GS.Keeps
{
    /// <summary>
    /// Class for the Relic Guard
    /// </summary>
    public class GuardFighterRK : GameKeepGuard
    {
        public override double MaxHealthScalingFactor => 3.0;

        protected override void GuardSpam()
        {
            if (Component?.Keep == null)
                return;

            int inArea = GetEnemyCountInArea();
            string message = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "GameKeepGuard.GuardSpam.Killed", Name, Component.Keep.Name, inArea);
            PlayerMgr.BroadcastMessage(message, Realm);
        }

		public override long MoneyValue
		{
			get
			{
				if (this.Component != null && this.Component.Keep != null)
				{
					return this.Component.Keep.MoneyValue();
				}

				return base.MoneyValue;
			}
		}

		/// <summary>
        /// From a great distance, damage does not harm Relic Guard
		/// </summary>
		/// <param name="source">The source of the damage</param>
		/// <param name="damageType">The type of the damage</param>
		/// <param name="damageAmount">The amount of the damage</param>
		/// <param name="criticalAmount">The critical hit amount of damage</param>
		public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
		{
			int distance = 800;

			// check to make sure pets and pet casters are in range
			GamePlayer attacker = null;
			if (source is GamePlayer)
			{
				attacker = source as GamePlayer;
			}
			else if (source is GameNPC && (source as GameNPC).Brain != null && (source as GameNPC).Brain is IControlledBrain && (((source as GameNPC).Brain as IControlledBrain).Owner) is GamePlayer)
			{
				attacker = ((source as GameNPC).Brain as IControlledBrain).Owner as GamePlayer;
			}

			if ((attacker != null && IsWithinRadius(attacker, distance) == false) || IsWithinRadius(source, distance) == false)
			{
				if (attacker != null)
					attacker.Out.SendMessage(this.Name + " can't be attacked from this distance.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
				return;
			}
			base.TakeDamage(source, damageType, damageAmount, criticalAmount);
		}
    }
}
