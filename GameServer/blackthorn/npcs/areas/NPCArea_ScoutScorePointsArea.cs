using System;
using System.Collections;
using Blackthorn.GS;
using DOL.AI.Brain;
using DOL.GS;

namespace Blackthorn.GS
{
    public class NPCArea_ScoutScorePointsArea : NPCArea
    {
        public override bool AddToWorld()
        {
            bool added = base.AddToWorld();
            if (added)
            {
                Flags = GameNPC.eFlags.INVISIBLETOPLAYERS | GameNPC.eFlags.PEACE;  //overwrite all flags and set them to this
                if (Brain is NPCAreaBrain aggroBrain)
                {
                    if (aggroBrain.AggroRange < 100)
                    {
                        aggroBrain.AggroRange = 100;
                    }
                }

                if (Brain is not NPCAreaBrain NPCAreaBrain_ScoutScorePoints)
                {
                    NPCAreaBrain_ScoutScorePoints brain = new NPCAreaBrain_ScoutScorePoints();
                    SetOwnBrain(brain);
                }
            }
            return added;
        }
        public override void OnEnterArea(BTPlayer player)
        {
            if (player.IsRiding || player.IsOnHorse) return;
            base.OnEnterArea(player);
        }

        public override IList GetExamineMessages(GamePlayer player)
        {
            var defau = base.GetExamineMessages(player);
            StandardMobBrain brain = this.Brain as StandardMobBrain;
            return defau;
        }



    }
    public class NPCAreaBrain_ScoutScorePoints : NPCAreaBrain
    {
        public override int ThinkInterval => 10000;

        public override int AggroRange
        {
            get => base.AggroRange;
            set => base.AggroRange = value;
        }

    }
}