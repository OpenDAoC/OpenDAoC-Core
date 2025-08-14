using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Quests;
using DOL.GS.Trainer;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_TalkToBob), Order = 1)]
    [QuestStep(typeof(Step_KillWolves), Order = 2)]
    public class Quest_KillWolves : BlackthornQuest
    {
        //Load from database (on initial server load, player doesnt exist)
        public Quest_KillWolves(DBRewardQuest dataQuest)
            : base(dataQuest)
        {
            
        }
        public Quest_KillWolves(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {

        }
        public override string Story 
        {
            get
            {
                return $"My story!";

            }
        }
        public override string QuestLogDescription
        {
            get
            {
                return "Quest log";
            }
        }
        public override bool CanObjectStartQuest(GameObject obj)
        {
            return obj.Name == "Bob" && obj is GameNPC;
        }
        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc.Name == "Bob" && npc is GameNPC;
        }
        /*
        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player)) return false;

            return giver is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }*/
    }
    public class Step_TalkToBob: BlackthornQuestStep
    {
        public Step_TalkToBob(BTPlayer player, Quest_KillWolves quest) : base(player, quest)
        {
            Target = 1; // how many times we need to talk to bob
        }
        
        public override string Description
        {
            get
            {
                return $"Seek out Bob in Galpen and ask him about the wolf issue";
            }
        }
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (args.Target.Name == "Bob")
            {
                this.Quest.AdvanceQuestStep();
            }
        }
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Bob";
        }
    }

    public class Step_KillWolves : BlackthornQuestStep
    {
        public Step_KillWolves(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 10; //how many times we need to kill a wolf
        }

        public override string Description
        {
            get
            {
                if (Current >= Target)
                {
                    return $"Return to Bob";
                }
                return $"Kill {Current}/{Target} wolves";
            }
        }
       
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (args.Target.Name == "Bob" && args.Target is GameNPC npc)
            { 
                npc.SayTo(args.Source as BTPlayer, $"Kill some wolves");
            }
        }
        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (args.Target.Name == "wolf")
            {
                this.Quest.AdvanceQuestStep();
            }
        }
    }
}
