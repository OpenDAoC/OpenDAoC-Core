using System.Collections;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.Language;
using Google.Protobuf.WellKnownTypes;

namespace DOL.GS.RealmAbilities
{
    public class DashingDefenseAbility : TimedRealmAbility
    {
        public DashingDefenseAbility(DbAbility dba, int level) : base(dba, level) { }

        public const string Dashing = "Dashing";

        //private RegionTimer m_expireTimer;
        int m_duration = 30000;
        int m_range = 1000;
        //private GamePlayer m_player;

        public override void Execute(GameLiving living)
        {
            GamePlayer player = living as GamePlayer;
            if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;
            
            if (player == null || player.Group == null)
            {
                player?.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "DashingDefenseAbility.Execute.MustInGroup"), eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                return;
            }
            
            foreach (GamePlayer target in player.Group.GetPlayersInTheGroup())
            {
                if (!target.IsAlive || !target.IsWithinRadius(player, WorldMgr.VISIBILITY_DISTANCE)) continue;
                foreach (GamePlayer visPlayer in target.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    visPlayer.Out.SendSpellEffectAnimation(player, target, 3601, 0, false, 1);
                ECSGameEffectFactory.Create(new(target, m_duration, 1), player, static (in i, source) => new DashingDefenseECSEffect(i, source));
            }
            player.Out.SendMessage($"You dash to the defense of your group members!", eChatType.CT_Items, eChatLoc.CL_SystemWindow);
            DisableSkill(living);
        }

        public override int GetReUseDelay(int level)
        {
            return 1800; //30 mins
        }

        public override int CostForUpgrade(int level)
        {
            return 14;
        }

        public override int MaxLevel => 1;
    }
}
