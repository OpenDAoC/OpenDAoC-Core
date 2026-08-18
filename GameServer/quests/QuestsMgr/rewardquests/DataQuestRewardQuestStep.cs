using Blackthorn.GS;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Behaviour;
using DOL.GS.Finance;
using DOL.GS.PacketHandler;
using DOL.Language;
using log4net;
using Microsoft.AspNetCore.Http.HttpResults;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.ConstrainedExecution;
using System.Text;
using static DOL.GS.Quests.DQRQuestGoal;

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

    public interface IRewardQuestStep
    {
        bool Execute(PlayerRewardQuestProgress questProgress, GamePlayer player, int step, eGoalTypeCheck goalCheckType);
    }


    /// <summary>
    /// A single quest goal.
    /// </summary>
    public class DQRQuestGoal
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private RewardQuestBase m_quest;
        private BTPlayer m_player;
        private string m_description;
        private int m_current;
        private int m_target = 1;
        private DbItemTemplate goalItem = null;
        private object m_Requirements = null;
        private object m_PlayerRequirement = null;
        private EPlayerAction m_RequirementType = EPlayerAction.None;
        
        // Properties extracted from DB objects
        private int m_id;
        private int m_goalIndex;
        private int m_goalGroup;
        private GoalType m_type;
        private string m_targetObject;
        private string m_advanceText;
        private string m_collectionItemTemplate;
        private string m_targetText;
        private ushort m_targetRegionId;
        private int m_zoneID;
        private int m_xOffset;
        private int m_yOffset;

        public List<GameNPC> CachedInteractObjects
        {
            get;
            set;
        }
        public string MessageOnAdvance
        {
            get;
            set;
        }
        public string TriggersJson
        {
            get;
            set;
        }
        public ushort TargetRegionID
        {
            get { return m_targetRegionId; }
            set { m_targetRegionId = value; }
        }
        public List<string> InteractInternalIDs
        {
            get;
            set;
        } = new List<string>();
        public bool IsActive
        {
            get;
            set;
        } = false;
        public enum GoalType : byte
        {
            Search = 2,				// Search in a specified location to advance the goal.
            Kill = 3,               // Kill the target to advance the goal.
            Interact = 4,           // Interact with the target to advance the goal.
            InteractFinish = 5,     // Interact with the target to finish the quest.
            InteractWhisper = 6,    // Whisper to the target to advance the goal. 
            InteractDeliver = 7,    // Deliver a dummy item to the target to advance the goal.
            KillNamed = 8,          // Kill a named mob to advance the goal, see NamedKillGoalRule for the extra qualifications.
            CaptureScoutCamp = 9,   // Capture a scout camp to advance the goal.
                                    // unsupported Collect = 10,			// Player must give the target an item to advance the step
            CaptureKeep = 11,       // Capture a keep to advance the goal.
            Unknown = 255
        }
        /// <summary>
        /// Constructs a new QuestGoal.
        /// </summary>		
        public DQRQuestGoal(DBRewardQuestStep dbStep, RewardQuestBase quest, string description, GoalType type, int index, int target, string questItem, string targetobject)
        {
            m_id = dbStep?.ID ?? 0;
            m_quest = quest;
            m_description = description;
            m_type = type;
            m_goalIndex = index;
            m_current = 0;
            m_target = 0;
            Target = target;
            m_targetObject = targetobject;
            
            // Extract properties from DB step
            if (dbStep != null)
            {
                m_goalGroup = dbStep.GoalGroup;
                m_advanceText = dbStep.AdvanceText;
                m_collectionItemTemplate = dbStep.CollectItemTemplate;
                m_targetText = dbStep.TargetText;
                m_xOffset = dbStep.XOffset;
                m_yOffset = dbStep.YOffset;
                m_zoneID = dbStep.ZoneID;
                MessageOnAdvance = dbStep.MessageOnAdvance;
                TriggersJson = dbStep.TriggersJson;
                InteractInternalIDs = dbStep.InteractInternalIDs.Split(',').ToList();
            }
            
            if (!string.IsNullOrEmpty(questItem))
            {
                goalItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(questItem);
            }
        }
        
        public DQRQuestGoal(BTPlayer player, DBRewardQuestStep step, RewardQuestBase quest)
        {
            m_player = player;
            m_quest = quest;
            
            // Extract all properties from the DB step
            if (step != null)
            {
                m_id = step.ID;
                m_description = step.Description;
                m_type = (DQRQuestGoal.GoalType)step.StepType;
                m_goalIndex = step.Index;
                m_goalGroup = step.GoalGroup;
                m_targetObject = step.TargetName; 
                m_advanceText = step.AdvanceText;
                m_collectionItemTemplate = step.CollectItemTemplate;
                m_targetText = step.TargetText;
                m_targetRegionId = step.TargetRegionID;
                m_xOffset = step.XOffset;
                m_yOffset = step.YOffset;
                m_zoneID = step.ZoneID;
                Target = step.RepeatNo;
                MessageOnAdvance = step.MessageOnAdvance;
                TriggersJson = step.TriggersJson;
                InteractInternalIDs = !string.IsNullOrEmpty(step.InteractInternalIDs) ? step.InteractInternalIDs.Split(';').ToList() : new List<string>();

            } else
            {
                m_id = quest.Goals.Count + 1;
            }
            
            m_current = 0;
            
            if (!string.IsNullOrEmpty(m_collectionItemTemplate))
            {
                goalItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(m_collectionItemTemplate);
            }
        }
        
        /// <summary>
        /// Copy constructor that duplicates properties from another DQRQuestGoal.
        /// </summary>
        public DQRQuestGoal(DQRQuestGoal sourceGoal, RewardQuestBase quest)
        {
            if (sourceGoal == null)
                throw new ArgumentNullException(nameof(sourceGoal));
            
            m_quest = quest;
            m_player = sourceGoal.m_player;
            m_description = sourceGoal.m_description;
            m_target = sourceGoal.m_target;
            m_targetRegionId = sourceGoal.TargetRegionID;
            goalItem = sourceGoal.goalItem;
            m_Requirements = sourceGoal.m_Requirements;
            m_PlayerRequirement = sourceGoal.m_PlayerRequirement;
            m_RequirementType = sourceGoal.m_RequirementType;
            m_id = sourceGoal.m_id;
            m_goalIndex = sourceGoal.m_goalIndex;
            m_goalGroup = sourceGoal.m_goalGroup;
            m_type = sourceGoal.m_type;
            m_targetObject = sourceGoal.m_targetObject;
            m_advanceText = sourceGoal.m_advanceText;
            m_collectionItemTemplate = sourceGoal.m_collectionItemTemplate;
            m_targetText = sourceGoal.m_targetText;
            m_zoneID = sourceGoal.m_zoneID;
            m_xOffset = sourceGoal.m_xOffset;
            m_yOffset = sourceGoal.m_yOffset;
            MessageOnAdvance = sourceGoal.MessageOnAdvance;
            TriggersJson = sourceGoal.TriggersJson;
            InteractInternalIDs = sourceGoal.InteractInternalIDs;
            IsActive = sourceGoal.IsActive;

            // Copy collections
            Triggers = new List<Trigger>(sourceGoal.Triggers);
            // Heatmap data belongs to the world-owned quest template. Player goals
            // retain only progress and resolve marker metadata through that template.
            m_mapMarkers = null;
        }
        
        public virtual string BTUIStepDescription
        {
            get;
            set;
        }
        public void Load()
        {
            if (Player == null)
            {
                return;
            }
            if (Current < Target)
            {
                /*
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
                }*/
            }
        }
        /// <summary>
        /// Check if a target object shows indicator icon to player.
        /// </summary>		
        public virtual bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            try
            {
                if (target == null)
                {
                    return false;
                } 
                if (IsAchieved) return false;
                if ((Type == DQRQuestGoal.GoalType.Interact || Type == DQRQuestGoal.GoalType.InteractDeliver || Type == DQRQuestGoal.GoalType.InteractWhisper) && TargetObject == target.Name)
                {
                    return true;
                }
                if (InteractInternalIDs.Contains(target.InternalID))
                {
                    return true;
                } 
                     
                return false;
            }
            catch (Exception ex)
            {
                log.Error("error trying to check pending goal", ex);
            }
            return false;
        }


        public void OnStepProgress(object sender, EventArgs args)
        {
            return;

            BTPlayer player = sender as BTPlayer;
            bool proceed = false;// this.AreRequirementsFulfilled(args);
            
            bool playerProceed = ArePlayerRequirementsFulfilled(player);
            if (!playerProceed)
            {
                player.Out.SendMessage($"Sadly u dont meet da requirements", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            }

            if (proceed && playerProceed)
            {

                //Disables double dipping (2 quests to kill Plated Fiends, only 1 quest will get cred)
                if (args is EnemyKilledEventArgs killArgs)
                {
                    string weirdKey = $"kill_{killArgs.Target.InternalID.ToString()}";

                    long lastTime = player.TempProperties.GetProperty<long>(weirdKey);
                    if (GameLoop.GameLoopTime - lastTime < 10000)
                    {
                        return;
                    }
                    player.TempProperties.SetProperty(weirdKey, GameLoop.GameLoopTime);
                }



                this.Advance();
                if (Current >= Target)
                {
                    /*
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
                    }*/
                    m_quest.ProceedQuest();
                }
                Player.OnProgressQuestStep((PlayerRewardQuestProgress)this.m_quest, this);
            }
        }
        
        public BTPlayer Player 
        { 
            get
            {
                return m_player;
            }
        }

        public string BaseDescription
        {
            get
            {
                return m_description;
            }
        }
        
        /// <summary>
        /// Ready-to-use description of the goal and its current status.
        /// </summary>
        public virtual string Description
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
                    if (!string.IsNullOrEmpty(MessageOnAdvance))
                    {
                        return MessageOnAdvance;//.Replace("{current}", Current).Replace("{target}", Target0);
                    }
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
                    return $"Goal: {m_description} {Current}/{Target}";
                }
                return m_quest.QuestPlayer != null ? String.Format("Quest Goal: {0} {1}/{2}", m_description, Current, Target) : m_description; 
            } 
            set
            {
                m_description = value;
            }
        }

        /// <summary>
        /// The type of the goal, i.e. whether to scout or to kill things.
        /// </summary>
        public GoalType Type { get { return m_type; } }

        public int GoalIndex { get { return m_goalIndex; } set { m_goalIndex = value; } }

        /// <summary>
        /// Alternative goal group. 0 = this goal is individually required.
        /// Goals sharing a non-zero group are satisfied as a set when any one of them reaches its target.
        /// </summary>
        public int GoalGroup { get { return m_goalGroup; } set { m_goalGroup = value; } }

        /// <summary>
        /// Target object for this goal.
        /// </summary>
        public string TargetObject { get { return m_targetObject; } }

        /// <summary>
        /// Target object for this goal.
        /// </summary>
        public string AdvanceText
        {
            get { return m_advanceText; }
            set { m_advanceText = value; }
        }

        public int ID
        {
            get { return m_id; }
            set { m_id = value; }
        }
         

        /// <summary>
        /// The quest item required for this goal.
        /// </summary>
        public DbItemTemplate QuestItem
        {
            get { return ((Current > 0) || Type == GoalType.InteractDeliver || Type == GoalType.InteractFinish) ? goalItem : null; }
            set { goalItem = value; }
        }
        public virtual bool HideFromJournal
        {
            get;
            set;
        }
        /// <summary>
        /// Current status of this goal.
        /// </summary>
        public virtual int Current
        {
            get
            {
                if (m_quest?.QuestPlayer == null)
                    return m_current;
                String propertyValue = m_quest.GetDQCustomProperty(String.Format("step{0}Current", ID));
                if (propertyValue == null)
                {
                    Current = 0;
                    return 0;
                }
                return Int16.Parse(propertyValue);
            }
            set
            {
                if (m_quest?.QuestPlayer == null)
                {
                    m_current = value;
                }
                else
                {
                    m_quest.SetDQCustomProperty(String.Format("step{0}Current", ID), value.ToString());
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
                return m_target; 
            }
            set
            {
                m_target = value;
            }
        }

        /// <summary>
        /// Whether or not the goal has been achieved yet.
        /// </summary>
        public bool IsAchieved
        {
            get { return (Current == Target); }
        }

        public RewardQuestBase Quest
        {
            get
            {
                return m_quest;
            } set
            {
                m_quest = value;
            }
        }

        public bool SuppressAdvanceMessage { get; set; } = false;


        public void Advance()
        {
            if (Current < Target)
            {
                Current++;
                if (!SuppressAdvanceMessage && !string.IsNullOrEmpty(Description))
                {
                    m_quest.QuestPlayer.Out.SendMessage(Description, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                }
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
        public virtual int ZoneID
        {
            get { return m_zoneID; }
            set { m_zoneID = value; }
        }

        public virtual int XOffset
        {
            get { return m_xOffset; }
            set { m_xOffset = value; }
        }

        public virtual int YOffset
        {
            get { return m_yOffset; }
            set { m_yOffset = value; }
        }

        public string CollectionItemTemplate 
        { 
            get { return m_collectionItemTemplate; }
            set { m_collectionItemTemplate = value; }
        }
        
        public string TargetText 
        { 
            get { return m_targetText; }
            set { m_targetText = value; }
        }
         
        public object PlayerRequirement
        {
            get { return m_PlayerRequirement; }
            set { m_PlayerRequirement = value; }
        }

        public List<Trigger> Triggers
        {
            get;
            set;
        } = new List<Trigger>();
        private BTUIQuestMapMarkerCollection m_mapMarkers;

        public IReadOnlyList<BTUIMapMarker> MapMarkers =>
            m_mapMarkers != null ? m_mapMarkers : Array.Empty<BTUIMapMarker>();

        internal void ResetMapMarkers()
        {
            m_mapMarkers = null;
        }

        internal void AddMapMarkerGroup(BTUIMapMarker template, BTUIQuestMapPoint[] points)
        {
            if (points == null || points.Length == 0)
                return;

            m_mapMarkers ??= new BTUIQuestMapMarkerCollection();
            m_mapMarkers.Add(template, points);
        }
        public virtual string ReceiveStepMessage { get; set; }
        public virtual void OnAdvanceToStep(BTPlayer player)
        {

        }

        public enum eRequirementCheckType: int 
        {
            Equals = 5,
            EqualsOrOver = 7,
            EqualsOrUnder = 10
        } 
        public bool ArePlayerRequirementsFulfilled(BTPlayer player)
        {
            if (PlayerRequirement == null) return true;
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
                string pathToCheck = propName;// property.Path.Replace("equalsOrOver.", "");
                object firstValue = GetPropValue(payload, pathToCheck);


                if (firstValue == null)
                {
                    return false;
                }


                if (property.Value.Type == JTokenType.Object)
                {
                    if (!CheckPropertiesPayload(firstValue, questValue, checkType))
                    {
                        return false;
                    }
                }
                else
                {
                    switch (checkType)
                    {
                        case eRequirementCheckType.EqualsOrUnder:
                            if (!IsValueEqualOrUnderPayload(firstValue, questValue))
                            {
                                return false;
                            }
                            break;
                        case eRequirementCheckType.Equals:
                            if (!IsValueEqualPayload(firstValue, questValue))
                            {
                                return false;
                            }
                            break;
                        case eRequirementCheckType.EqualsOrOver:
                            if (!IsValueEqualOrAbovePayload(firstValue, questValue))
                            {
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
                return double.Parse(firstValue.ToString()) >= double.Parse(questValue.ToString());
            }
            return firstValue.ToString().Equals(questValue.ToString()); // For other types like strings, booleans, etc.
        }

        static bool IsValueEqualOrUnderPayload(object firstValue, JToken questValue)
        {
            if (questValue.Type == JTokenType.Integer || questValue.Type == JTokenType.Float)
            {
                return double.Parse(firstValue.ToString()) <= double.Parse(questValue.ToString());
            }
            return firstValue.ToString().Equals(questValue.ToString()); // For other types like strings, booleans, etc.
        }
        static bool IsValueEqualPayload(object firstValue, JToken questValue)
        {
            if (questValue.Type == JTokenType.Integer || questValue.Type == JTokenType.Float)
            {
                return double.Parse(firstValue.ToString()) == double.Parse(questValue.ToString());
            }
            return firstValue.ToString().Equals(questValue.ToString(), StringComparison.OrdinalIgnoreCase); 
        }
    }
}
