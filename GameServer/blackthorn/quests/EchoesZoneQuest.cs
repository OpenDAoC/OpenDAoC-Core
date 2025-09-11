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

namespace Blackthorn.GS.Quests
{
    [QuestStep(typeof(Step_TalkToBob), Order = 1)]
    public class EchoesZoneQuest : BlackthornQuest
    {
        string startInternalID = "";

        //Load from database (on initial server load, player doesnt exist)
        public EchoesZoneQuest(DBRewardQuest dataQuest)
            : base(dataQuest)
        { 
            if (StartObject != null && StartObject.ContainsKey("InternalID"))
            {
                startInternalID = StartObject["InternalID"].ToString();
            }
        }
        public EchoesZoneQuest(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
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
            Console.WriteLine($"Echos quest start {startInternalID}");
            return obj.InternalID == startInternalID;
        }
        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            return false;
            /*
            if (!this.GoalsCompleted()) return false;

            return npc.Name == "Bob" && npc is GameNPC;*/
        }
        /*
        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player)) return false;

            return giver is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }*/
    }
    public class Step_Start: BlackthornQuestStep
    {
        public Step_Start(BTPlayer player, EchoesZoneQuest quest) : base(player, quest)
        {
            Target = 1; // how many times we need to talk to bob
        }
        
        public override string Description
        {
            get
            {
                return $"blah blah blah";
            }
        }
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
        }
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return false;
        }
    } 
}
