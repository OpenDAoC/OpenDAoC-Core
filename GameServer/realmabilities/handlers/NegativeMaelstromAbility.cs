using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.RealmAbilities
{
    public class NegativeMaelstromAbility : TimedRealmAbility
	{
        public NegativeMaelstromAbility(DbAbility dba, int level) : base(dba, level) { }
		private int dmgValue;
		private int duration;
		private GamePlayer player;
        private const string IS_CASTING = "isCasting";
        private const string NM_CAST_SUCCESS = "NMCasting";

        public override void Execute(GameLiving living)
        {
            if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;
            
            GamePlayer caster = living as GamePlayer;
            if (caster == null)
                return;

			if (caster.IsMoving)
			{
				caster.Out.SendMessage("You must be standing still to use this ability!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

            if (!caster.GroundTarget.IsValid)
            {
                caster.Out.SendMessage("You must set a ground target to use this ability!", eChatType.CT_System, eChatLoc.CL_SystemWindow );
                return;
            }

            if (!caster.IsWithinRadius(caster.GroundTarget, 1500))
            {
                caster.Out.SendMessage("Your ground target is too far away to use this ability!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (caster.attackComponent.AttackState) 
            {
                caster.attackComponent.StopAttack();
            }
            caster.StopCurrentSpellcast();

			foreach (GamePlayer i_player in caster.GetPlayersInRadius(WorldMgr.INFO_DISTANCE))
			{
				if (i_player == caster)
				{
					i_player.MessageToSelf("You unleash a Negative Maelstrom!", eChatType.CT_Spell);
				}
				else
				{
					i_player.MessageFromArea(caster, caster.Name + " unleashes a Negative Maelstrom!", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
				}
			}

            Statics.NegativeMaelstromBase nm = new Statics.NegativeMaelstromBase(400);
            nm.CreateStatic(caster, caster.GroundTarget, 30, 5, 500);
            DisableSkill(caster); 
		}
        
        
        public override int GetReUseDelay(int level)
        {
            return 900;
        }
	}
}
