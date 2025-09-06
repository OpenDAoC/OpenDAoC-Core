using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Quests;
using DOL.GS.Trainer;
using log4net;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_BecomeAdvancedClass), Order = 2)]
    public class BecomeAdvancedClassQuest : BlackthornQuest
    {
        //Load from database (on initial server load, player doesnt exist)
        public BecomeAdvancedClassQuest(DBRewardQuest dataQuest)
            : base(dataQuest)
        {
            
        }
        public BecomeAdvancedClassQuest(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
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
            return false;
        }
        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            return npc is GameTrainer t && t.CanPromotePlayer(player);
        }
    }
    public class Step_BecomeAdvancedClass : BlackthornQuestStep
    {
        public Step_BecomeAdvancedClass(BTPlayer player, Quest_KillWolves quest) : base(player, quest)
        {
            Target = 1; // how many times we need to advance
        }
        
        public override string Description
        {
            get
            {
                return $"Seek out your advanced class trainer\nYou can see your options on the in-game map or /btmap";
            }
        }
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (args.Target is GameTrainer t && t.CanPromotePlayer(this.Quest.QuestPlayer))
            {
                this.Quest.AdvanceQuestStep();
            }
        }
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer t && t.CanPromotePlayer(player);
        }
         
        public override int XOffset
        {
            get
            {
                /*
                List<GameTrainer>  cachedTrainers = BTCache.Get<List<GameTrainer>>($"Step_BecomeAdvancedClass_{Quest.QuestPlayer.Name}");
                if (cachedTrainers == null)
                {
                    cachedTrainers = Quest.QuestPlayer.GetNPCsInRadius()
                }*/
                return 0;
            }
        }
    }
}
