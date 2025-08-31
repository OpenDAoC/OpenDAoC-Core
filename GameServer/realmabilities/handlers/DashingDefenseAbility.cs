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
        int m_duration = 60000;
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
                ECSGameEffectFactory.Create(new(target, m_duration, 1), player, static (in ECSGameEffectInitParams i, GamePlayer source) => new DashingDefenseECSEffect(i, source));
            }
            player.Out.SendMessage($"You dash to the defense of your group members!", eChatType.CT_Skill, eChatLoc.CL_SystemWindow);
            DisableSkill(living);
        }

        public override int GetReUseDelay(int level)
        {
            return 1200; //20 mins
        }

        public override int CostForUpgrade(int level)
        {
            return 14;
        }

        public override int MaxLevel => 1;

        public override void AddEffectsInfo(IList<string> list)
        {
            //TODO Translate
            if(ServerProperties.Properties.USE_NEW_ACTIVES_RAS_SCALING)
            {
                list.Add(LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "DashingDefenseAbility.AddEffectsInfo.Info1"));
                list.Add("");
                list.Add(LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "DashingDefenseAbility.AddEffectsInfo.Info2"));
                list.Add(LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "DashingDefenseAbility.AddEffectsInfo.Info3"));
            }
            else
            {
                list.Add(LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "DashingDefenseAbility.AddEffectsInfo.Info1"));
                list.Add("");
                list.Add(LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "DashingDefenseAbility.AddEffectsInfo.Info2"));
                list.Add(LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "DashingDefenseAbility.AddEffectsInfo.Info3"));
            }
        }
    }
}