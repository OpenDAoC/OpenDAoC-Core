using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Quests;
using Google.Api;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class BlackthornQuest : DQRewardQ
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        static BlackthornQuest()
        {
        }

        //Load from database (on initial server load, player doesnt exist)
        public BlackthornQuest(DBRewardQuest dataQuest)
            : base(dataQuest, new List<DBRewardQuestStep>())
        {

        }


        //Player is getting the quest from an npc (or something)
        public BlackthornQuest(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {
            m_goals = new List<DQRQuestGoal>();
            DiscoverAndAddQuestSteps(questingPlayer as BTPlayer);
            var firstUncompleteStep = Goals.OrderBy(A => A.GoalIndex).Where(A => A.Current < A.Target).FirstOrDefault();
            if (firstUncompleteStep != null)
            {
                CurrentGoal = firstUncompleteStep;
                CurrentGoal.Load();
            }
            else if (Goals.Count > 0 && Goals.All(b => b.Current >= b.Target))
            {
                CurrentGoal = Goals.OrderByDescending(A => A.GoalIndex).ToList()[0];
                CurrentGoal.Load();

            }
        }

        /// <summary>
        /// Discovers quest steps marked with QuestStepAttribute and adds them to the quest
        /// </summary>
        /// <param name="player">The player for the quest steps</param>
        protected virtual void DiscoverAndAddQuestSteps(BTPlayer player)
        {
            if (player == null) return;

            //stupid workaround as this code is kinda slow
            if (this is MobTypeQuest)
            {
                AddStep(new Step_MobTypeQuest(player, this as MobTypeQuest));
                return;
            }
            var questType = this.GetType();
            var stepAttributes = questType.GetCustomAttributes<QuestStepAttribute>();

            // Sort by order to ensure proper step sequence
            var sortedSteps = stepAttributes
                .OrderBy(attr => attr.Order)
                .ThenBy(attr => attr.StepType.Name); // Secondary sort by name for consistency

            foreach (var stepAttribute in sortedSteps)
            {
                //log.Info($"DiscoverAndAddQuestSteps {stepAttribute.StepType.Name}");
                try
                {
                    // Create instance of the quest step
                    var stepInstance = Activator.CreateInstance(stepAttribute.StepType, player, this) as BlackthornQuestStep;
                    if (stepInstance != null)
                    {
                        AddStep(stepInstance);
                        //og.Info($"DiscoverAndAddQuestSteps {stepAttribute.StepType.Name} added, now got {this.Goals.Count} steps");
                    } else
                    {

                        log.Info($"DiscoverAndAddQuestSteps {stepAttribute.StepType.Name} nah");
                    }
                }
                catch (Exception ex)
                {
                    // Log error but don't break quest loading
                    log.Info($"Failed to create quest step {stepAttribute.StepType.Name}: {ex.Message}");
                }
            }
        }

        public void AddStep(BlackthornQuestStep step)
        {
            step.ID = this.Goals.Count + 1;
            step.GoalIndex = this.Goals.Count;
            this.Goals.Add(step);
            if (this.Goals.Count == 1)
            {
                CurrentGoal = this.Goals[0];
            }
            //this.PrintCustomProperties();
        }


        public virtual bool CanObjectStartQuest(GameObject obj)
        {
            return false;
        }

    }

    public class BlackthornQuestStep : DQRQuestGoal
    {
        public BlackthornQuestStep(BTPlayer player, BlackthornQuest quest) : base(player, null, quest)
        {
        }

        public virtual bool IsActive
        {
            get
            {
                return false; //maybe use quest currentgoal for this? doesnt effect anything right now though
            }
        }
        public virtual void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {

        }
        public virtual void OnKillMob(EnemyKilledEventArgs args)
        {

        }
        public virtual void OnGroupLeaderKillMob(EnemyKilledEventArgs args)
        {

        }
        public virtual void OnKillPlayer(EnemyKilledEventArgs args)
        {

        }
        public virtual void OnInteractWithNPC(InteractWithEventArgs args)
        {

        }
        public virtual void OnGiveItemToNPC(ReceiveItemEventArgs args)
        {

        }
        public virtual void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {

        }
        public virtual void OnWhisperWithNPC(WhisperEventArgs args)
        {

        }
        public virtual void OnSay(SayEventArgs args)
        {

        }
        public virtual void OnLootItem(LootItemEventArgs args)
        {

        }
        public virtual void OnStayInsideArea(NPCArea args)
        {

        }       
        public virtual void OnItemEquipped(ItemEquippedArgs args)
        {

        }
    }
}
