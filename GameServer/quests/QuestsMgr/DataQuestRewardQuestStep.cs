
using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;

using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.Language;
using DOL.GS.Behaviour;
using DOL.GS.PacketHandler;

using log4net;
using System.Collections.Specialized;
using System.Text;
using DOL.GS.Finance;
using static DOL.GS.Quests.DQRQuestGoal;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using System.Runtime.ConstrainedExecution;

namespace DOL.GS.Quests
{

    public enum eGoalTypeCheck : int
    {
        //Qualification,
        Interact,
        InteractWhisper,
        InteractFinish,
        Kill,
        Step,
        RewardsChosen
        //PostFinish,
    }

    public interface IDQRewardQStep
    {
        bool Execute(DQRewardQ dqRewardQ, GamePlayer player, int step, eGoalTypeCheck goalCheckType);
    }


    /// <summary>
    /// A single quest goal.
    /// </summary>
    public class DQRQuestGoal
    {
        private DQRewardQ m_quest;
        private BTPlayer m_player;
        private DBRewardQuestStep m_QuestStep;
        private string m_description;
        private int m_current, m_target;
        DbItemTemplate goalItem = null;
        private object m_Requirements = null;
        private object m_PlayerRequirement = null;
        private EPlayerAction m_RequirementType = EPlayerAction.None;
        public enum GoalType : byte
        {
            Search = 2,				// Search in a specified location to advance the goal.
            Kill = 3,               // Kill the target to advance the goal.
            Interact = 4,           // Interact with the target to advance the goal.
            InteractFinish = 5,     // Interact with the target to finish the quest.
            InteractWhisper = 6,    // Whisper to the target to advance the goal. 
            InteractDeliver = 7,    // Deliver a dummy item to the target to advance the goal.
                                    // unsupported Collect = 10,			// Player must give the target an item to advance the step	
            Unknown = 255
        }
        /// <summary>
        /// Constructs a new QuestGoal.
        /// </summary>		
        public DQRQuestGoal(DBRewardQuestStep dbStep, DQRewardQ quest, string description, GoalType type, int index, int target, string questItem, string targetobject)
        {
            m_QuestStep = dbStep;
            m_quest = quest;
            m_description = description;
            Type = type;
            GoalIndex = index;
            m_current = 0;
            m_target = 0;
            Target = target;
            TargetObject = targetobject;
            if (!string.IsNullOrEmpty(questItem))
            {
                goalItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(questItem);
            }
        }
        public DQRQuestGoal(BTPlayer player, DBRewardQuestStep step, DQRewardQ quest)
        {
            m_QuestStep = step;
            m_player = player;
            m_quest = quest;
            m_description = step.Description;
            Type = (DQRQuestGoal.GoalType)step.StepType;
            GoalIndex = step.Index;
            m_current = 0;
            Target = step.RepeatNo;
            TargetObject = step.TargetName;
            Requirement = step.Requirement;
            RequirementType = BTUtils.PlayerActionFromString(step.RequirementType); ;
            m_PlayerRequirement = step.PlayerRequirement;
            if (!string.IsNullOrEmpty(step.CollectItemTemplate))
            {
                goalItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(step.CollectItemTemplate);
            }
        }
        public void Load()
        {
            if (Player == null)
            {
                Console.WriteLine($"No player yet, can't load quest step stuff");
                return;
            }
            if (DBStepID == 36940)
            {
                Console.WriteLine($"Step Load {Current}/{Target} - {DBStepID}");
                Console.WriteLine($"Step Load");
                Console.WriteLine($"Step Load");
            }
            if (Current < Target)
            {
                switch (RequirementType)
                {
                    case EPlayerAction.UseAbility:
                        Player.OnUseAbility += OnStepProgress;
                        break;
                    case EPlayerAction.UseCommand:
                        Player.OnUseCommand += OnStepProgress;
                        break;
                    case EPlayerAction.SalvageItem:
                        Player.OnItemSalvaged += OnStepProgress;
                        break;
                    case EPlayerAction.ChooseCraftSkill:
                        Player.OnChooseCraftSkill += OnStepProgress;
                        break;
                    case EPlayerAction.ItemAdded:
                        Player.OnItemAdded += OnStepProgress;
                        break;
                    case EPlayerAction.ChangeRegion:
                        Player.OnChangedRegion += OnStepProgress;
                        break;
                    case EPlayerAction.EnhanceItem:
                        Player.OnEnhanceItem += OnStepProgress;
                        break;
                    case EPlayerAction.InteractWithNPC:
                        Player.OnInteractWithNPC += OnStepProgress;
                        break;
                    case EPlayerAction.KillMob:
                        Player.OnEnemyKilled += OnStepProgress;
                        break;
                }
            }
        }
        public void OnStepProgress(object sender, EventArgs args)
        {
            Console.WriteLine($"wooo onStepprogress! " + RequirementType);
            BTPlayer player = sender as BTPlayer;
            bool proceed = this.AreRequirementsFulfilled(args);
            Console.WriteLine($"Proceed? {proceed}");

            bool playerProceed = ArePlayerRequirementsFulfilled(player);
            if (!playerProceed)
            {
                player.Out.SendMessage($"Sadly u dont meet da requirements", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            }
            if (proceed && playerProceed)
            {
                this.Advance();
                if (Current >= Target)
                {
                    switch (RequirementType)
                    {
                        case EPlayerAction.UseAbility:
                            Player.OnUseAbility -= OnStepProgress;
                            break;
                        case EPlayerAction.UseCommand:
                            Player.OnUseCommand -= OnStepProgress;
                            break;
                        case EPlayerAction.SalvageItem:
                            Player.OnItemSalvaged -= OnStepProgress;
                            break;
                        case EPlayerAction.ChooseCraftSkill:
                            Player.OnChooseCraftSkill -= OnStepProgress;
                            break;
                        case EPlayerAction.ItemAdded:
                            Player.OnItemAdded -= OnStepProgress;
                            break;
                        case EPlayerAction.ChangeRegion:
                            Player.OnChangedRegion -= OnStepProgress;
                            break;
                        case EPlayerAction.EnhanceItem:
                            Player.OnEnhanceItem -= OnStepProgress;
                            break;
                        case EPlayerAction.InteractWithNPC:
                            Player.OnInteractWithNPC -= OnStepProgress;
                            break;
                        case EPlayerAction.KillMob:
                            Player.OnEnemyKilled -= OnStepProgress;
                            break;
                    }
                    m_quest.ProceedQuest();
                }
                Player.OnProgressQuestStep(this.m_quest, this);
            }
        }
        public BTPlayer Player 
        { 
            get
            {
                return m_player;
            }
        }
        /// <summary>
        /// Ready-to-use description of the goal and its current status.
        /// </summary>
        public string Description
        {
            /*
             * if (m_dataQuest.Summary.Contains("{trashloot}"))
                {
                    if (this.QuestPlayer != null)
                    {
                        foreach (var item in this.QuestPlayer.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                        {
                            if (item.PackageID == "trashloot")
                            {
                                summary = summary.Replace("{trashloot}", item.Name);
                            }
                        }
                    }
                }
            */

            get {
                if (m_quest.QuestPlayer != null)
                {
                    string description = $"Quest Goal: {m_description}";
                    /*
                    if (m_description.Contains("{trashloot}"))
                    {
                        foreach (var item in this.m_quest.QuestPlayer.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                        {
                            if (item.PackageID == "trashloot")
                            {
                                description = description.Replace("{trashloot}", item.Name);
                            }
                        }
                    }*/
                    return $"Quest Goal: {m_description} {Current}/{Target}";
                }
                return m_quest.QuestPlayer != null ? String.Format("Quest Goal: {0} {1}/{2}", m_description, Current, Target) : m_description; 
            }
        }

        /// <summary>
        /// The type of the goal, i.e. whether to scout or to kill things.
        /// </summary>
        public GoalType Type { get; private set; }

        public int GoalIndex { get; }

       


        /// <summary>
        /// Target object for this goal.
        /// </summary>
        public string TargetObject { get; } = "";

        public string m_advanceText;
        /// <summary>
        /// Target object for this goal.
        /// </summary>
        public string AdvanceText
        {
            get { return m_advanceText; }
            set { m_advanceText = value; }
        }

        public int DBStepID
        {
            get
            {
                if (m_QuestStep == null) return 0;
                return m_QuestStep.ID;
            }
        }

        public DBRewardQuestStep DBGoal
        {
           get
            {
                return m_QuestStep;
            }
        }

        /// <summary>
        /// The quest item required for this goal.
        /// </summary>
        public DbItemTemplate QuestItem
        {
            get { return ((Current > 0) || Type == GoalType.InteractDeliver || Type == GoalType.InteractFinish) ? goalItem : null; }
            set { goalItem = value; }
        }

        /// <summary>
        /// Current status of this goal.
        /// </summary>
        public int Current
        {
            get
            {
                if (m_quest.QuestPlayer == null)
                    return m_current;
                String propertyValue = m_quest.GetDQCustomProperty(String.Format("step{0}Current", DBStepID));
                if (propertyValue == null)
                {
                    Current = 0;
                    return Current;
                }
                //Console.WriteLine("Current is " + propertyValue);
                return Int16.Parse(propertyValue);
            }
            set
            {
                if (m_quest.QuestPlayer == null)
                    m_current = value;
                else
                {
                    m_quest.SetDQCustomProperty(String.Format("step{0}Current", DBStepID), value.ToString());
                    m_quest.SaveIntoDatabase();
                }
            }
        }

        /// <summary>
        /// Target status of this goal.
        /// </summary>
        public int Target
        {
            get
            {
                if (m_quest.QuestPlayer == null)
                    return m_current;
                String propertyValue = m_quest.GetDQCustomProperty(String.Format("step{0}Target", DBStepID));
                if (propertyValue == null)
                {
                    Target = 0;
                    return Target;
                }
                return Int16.Parse(propertyValue);
            }
            set
            {
                if (m_quest.QuestPlayer == null)
                    m_target = value;
                else
                {
                    m_quest.SetDQCustomProperty(String.Format("step{0}Target", DBStepID), value.ToString());
                    m_quest.SaveIntoDatabase();
                }
            }
        }

        /// <summary>
        /// Whether or not the goal has been achieved yet.
        /// </summary>
        public bool IsAchieved
        {
            get { return (Current == Target); }
        }

        public void Advance()
        {
            if (Current < Target)
            {
                Current++;
                m_quest.QuestPlayer.Out.SendMessage(Description, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                m_quest.QuestPlayer.Out.SendQuestUpdate(m_quest);

                // Check for updates
                if (IsAchieved)
                {
                    // check if all quest is achieved
                    bool done = true;
                    foreach (DQRQuestGoal goal in m_quest.Goals)
                    {
                        done &= goal.IsAchieved;
                    }

                    //if (done && m_quest.QuestGiver.IsWithinRadius(m_quest.QuestPlayer, WorldMgr.VISIBILITY_DISTANCE)) // do this elsewhere
                    //	m_quest.QuestPlayer.Out.SendNPCsQuestEffect(m_quest.QuestGiver, m_quest.QuestGiver.GetQuestIndicator(m_quest.QuestPlayer));
                }
            }
        }
        // goal location info to put red dot on map
        public int ZoneID
        {
            get;
            set;
        }

        public int XOffset
        {
            get;
            set;
        }

        public int YOffset
        {
            get;
            set;
        }

        public string CollectionItemTemplate { get; set; }
        public string TargetText { get; set; }

        public object Requirement
        {
            get { return m_Requirements; }
            set { m_Requirements = value;  }
        }
        public object PlayerRequirement
        {
            get { return m_PlayerRequirement; }
            set { m_PlayerRequirement = value; }
        }
        public EPlayerAction RequirementType
        {
            get { return m_RequirementType; }
            set { m_RequirementType = value; }
        }

        public enum eRequirementCheckType: int 
        {
            Equals = 5,
            EqualsOrOver = 7,
            EqualsOrUnder = 10
        }
        public bool AreRequirementsFulfilled(EventArgs eventArgs)
        {
            if (Requirement == null) return true;
            string ser = Newtonsoft.Json.JsonConvert.SerializeObject(Requirement);
            if (ser == "\"null\"") return true;
            if (ser == "{}") return true;
            if (ser == "\"{}\"") return true;

            Console.WriteLine($"RequirementStr {Newtonsoft.Json.JsonConvert.SerializeObject(Requirement)}");
            Console.WriteLine("REquirement " + JsonConvert.DeserializeObject(Requirement.ToString()));
            if (eventArgs is ExecuteCommandEventArgs)
            {
                //Console.WriteLine("EventArgs " + JsonConvert.SerializeObject(eventArgs));
            }
            JObject questJson = JObject.Parse(Requirement.ToString());

            if (!questJson.ContainsKey("equalsOrOver") && !questJson.ContainsKey("equals") && !questJson.ContainsKey("equalsOrUnder"))
            {
                return false;
            }
            if (questJson.ContainsKey("equalsOrOver") && !CheckPropertiesPayload(eventArgs, questJson["equalsOrOver"], eRequirementCheckType.EqualsOrOver))
                return false;

            if (questJson.ContainsKey("equals") && !CheckPropertiesPayload(eventArgs, questJson["equals"], eRequirementCheckType.Equals))
                return false;

            if (questJson.ContainsKey("equalsOrUnder") && !CheckPropertiesPayload(eventArgs, questJson["equalsOrUnder"], eRequirementCheckType.EqualsOrUnder))
                return false;

            return true;
        }
        public bool ArePlayerRequirementsFulfilled(BTPlayer player)
        {
            if (PlayerRequirement == null) return true;
            Console.WriteLine($"PlayerRequirement {Newtonsoft.Json.JsonConvert.SerializeObject(PlayerRequirement)}");
            Console.WriteLine("PlayerRequirement " + JsonConvert.DeserializeObject(PlayerRequirement.ToString()));
            JObject questJson = JObject.Parse(PlayerRequirement.ToString());

            if (questJson.ContainsKey("equalsOrOver") && !CheckPropertiesPayload(player, questJson["equalsOrOver"], eRequirementCheckType.EqualsOrOver))
                return false;

            if (questJson.ContainsKey("equals") && !CheckPropertiesPayload(player, questJson["equals"], eRequirementCheckType.Equals))
                return false;

            if (questJson.ContainsKey("equalsOrUnder") && !CheckPropertiesPayload(player, questJson["equalsOrUnder"], eRequirementCheckType.EqualsOrUnder))
                return false;

            return true;
        }
        public static bool CheckPropertiesPayload(object payload, JToken questToken, eRequirementCheckType checkType)
        {
            if (questToken == null)
            {
                return true;
            }
            if (questToken.Type != JTokenType.Object)
            {
                return true; // Reached a leaf node, consider it as checked
            }

            foreach (JProperty property in questToken.Children<JProperty>())
            {
                var propName = property.Name;
                var questValue = property.Value;

                //var firstValue = firstJson[propName];
                //Console.WriteLine($"Checking {property.Path}");
                string pathToCheck = propName;// property.Path.Replace("equalsOrOver.", "");
                object firstValue = GetPropValue(payload, pathToCheck);


                if (firstValue == null)
                {
                    Console.WriteLine("Could not find " + pathToCheck + " hmmm: " + propName);
                    Console.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(payload));
                    return false;
                }
                //Console.WriteLine("Its something.. " + Newtonsoft.Json.JsonConvert.SerializeObject(firstValue) + " vs " + questValue);


                if (property.Value.Type == JTokenType.Object)
                {
                    if (!CheckPropertiesPayload(firstValue, questValue, checkType))
                    {
                        Console.WriteLine($"fail 1 on {firstValue} v {questValue}");
                        return false;
                    }
                }
                else
                {
                    //Console.WriteLine("hmm.. " + Newtonsoft.Json.JsonConvert.SerializeObject(firstValue) + " vs " + questValue);
                    switch (checkType)
                    {
                        case eRequirementCheckType.EqualsOrUnder:
                            if (!IsValueEqualOrUnderPayload(firstValue, questValue))
                            {
                                Console.WriteLine($"fail... '{firstValue}' and '{questValue}' do not match");
                                return false;
                            }
                            break;
                        case eRequirementCheckType.Equals:
                            if (!IsValueEqualPayload(firstValue, questValue))
                            {
                                Console.WriteLine($"fail... '{firstValue}' and '{questValue}' do not match");
                                return false;
                            }
                            break;
                        case eRequirementCheckType.EqualsOrOver:
                            if (!IsValueEqualOrAbovePayload(firstValue, questValue))
                            {
                                Console.WriteLine($"fail... '{firstValue}' and '{questValue}' do not match");
                                return false;
                            }
                            break;
                    }
                }
            }

            return true;
        }
        static object GetPropValue(object obj, string path)
        {
            foreach (string propName in path.Split('.'))
            {
                PropertyInfo property = obj.GetType().GetProperty(propName);
                if (property == null)
                {
                    return null;
                }
                obj = property.GetValue(obj);
            }
            return obj;
        }

        static bool IsValueEqualOrAbovePayload(object firstValue, JToken questValue)
        {
            if (questValue.Type == JTokenType.Integer || questValue.Type == JTokenType.Float)
            {
                // Console.WriteLine($"{double.Parse(firstValue.ToString())} v {double.Parse(questValue.ToString())}");
                return double.Parse(firstValue.ToString()) >= double.Parse(questValue.ToString());
            }
            //Console.WriteLine($"COMPARING {firstValue} v {questValue}");
            return firstValue.ToString().Equals(questValue.ToString()); // For other types like strings, booleans, etc.
        }

        static bool IsValueEqualOrUnderPayload(object firstValue, JToken questValue)
        {
            if (questValue.Type == JTokenType.Integer || questValue.Type == JTokenType.Float)
            {
                // Console.WriteLine($"{double.Parse(firstValue.ToString())} v {double.Parse(questValue.ToString())}");
                return double.Parse(firstValue.ToString()) <= double.Parse(questValue.ToString());
            }
            //Console.WriteLine($"COMPARING {firstValue} v {questValue}");
            return firstValue.ToString().Equals(questValue.ToString()); // For other types like strings, booleans, etc.
        }
        static bool IsValueEqualPayload(object firstValue, JToken questValue)
        {
            if (questValue.Type == JTokenType.Integer || questValue.Type == JTokenType.Float)
            {
                return double.Parse(firstValue.ToString()) == double.Parse(questValue.ToString());
            }
            return firstValue.ToString().Equals(questValue.ToString()); 
        }
    }
}