using Blackthorn.GS;
using DOL.Database;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;
using DOL.GS.Behaviour;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Scripts.discord;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public enum ETriggerOwnerType : int
    {
        [StringValue("None")]
        None = 0,

        [StringValue("all_players")]
        AllPlayers = 1,

        [StringValue("quest_step")]
        QuestStep = 2,
    }
    public class Trigger
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public DBTrigger DBTrigger { get; set; }

        public int OwnerIDInt
        {
            get;
            set;
        }
        public List<DBTriggerResult> DBTriggerResults { get; set; }
        public string DisabledMessage { get; set; }
        public bool IsDisabled
        {
            get { return !string.IsNullOrEmpty(DisabledMessage); }
        }

        public List<TriggerResult> TriggerResults { get; set; }

        //Mostly used for conditionals
        public List<Trigger> Children { get; set; }

        public Trigger(DBTrigger dbtrigger, List<DBTriggerResult> dbresults)
        {
            this.DBTrigger = dbtrigger;
            this.DBTriggerResults = dbresults;
        }

        public Func<BTPlayer, bool> PlayerPredicate = null;
        public Func<EventArgs, bool> ActionPredicate = null;

        static Dictionary<EPlayerAction, Type> ACTIONxTYPE = new Dictionary<EPlayerAction, Type>
        {
            { EPlayerAction.UseAbility, typeof(UseAbilityEventArgs) },
            { EPlayerAction.LevelUp, typeof(LevelUpEventArgs) },
            { EPlayerAction.InteractWithNPC, typeof(InteractWithEventArgs) },
            { EPlayerAction.WhisperToLiving, typeof(WhisperEventArgs) },
            { EPlayerAction.ChangeRegion, typeof(MoveToEventArgs) },
            { EPlayerAction.ChooseCraftSkill, typeof(ChooseCraftingSkillEventArgs) },
            { EPlayerAction.CraftItem, typeof(ChooseCraftingSkillEventArgs) }, // Correct this if needed
            { EPlayerAction.EnhanceItem, typeof(EnhanceEventArgs) },
            { EPlayerAction.ItemAdded, typeof(ItemAddedArgs) },
            { EPlayerAction.SalvageItem, typeof(SalvageEventArgs) },
            { EPlayerAction.UseCommand, typeof(ExecuteCommandEventArgs) },
            { EPlayerAction.UseItem, typeof(UseItemEventArgs) }
        };

        public void Load()
        {
            if (DBTrigger == null)
                return;
            //if (DBTrigger.ObjectId != "455ba920-efa7-40e9-94ab-db7fc8eb9577") return;
            /*
            if (string.IsNullOrEmpty(DBTrigger.PlayerPredicate))
            {
                WebhookMessage.LogDebug($"Dbtrigger PlayerPredicate is empty {DBTrigger.ObjectId}");
                return;
            }*/

            this.TriggerResults = new List<TriggerResult>();

            foreach (var dbtrigger in DBTriggerResults)
            {
                TriggerResult trigger = new TriggerResult()
                {
                    ResultType = BTUtils.TriggerResultFromString(dbtrigger.Type),
                    DBTriggerResult = dbtrigger
                };
                this.TriggerResults.Add(trigger);
            }

            try
            {
                if (!string.IsNullOrEmpty(DBTrigger.PlayerPredicate))
                {
                    PlayerPredicate = CSharpScript
                        .EvaluateAsync<Func<BTPlayer, bool>>(
                            DBTrigger.PlayerPredicate,
                            ScriptOptions.Default.WithReferences(typeof(BTPlayer).Assembly)
                        )
                        .Result;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("playerpred - " + ex.Message);
                // WebhookMessage.LogError($"Failed to load PlayerPredicate for dbtrigger {DBTrigger.ObjectId}");
            }

            int ownerIDInt = 0;
            if (int.TryParse(DBTrigger.OwnerID, out ownerIDInt))
            { 
            }
            OwnerIDInt = ownerIDInt;

        }

        public bool LoadedPredicate = false;
        public void LoadPredicate()
        {

            try
            {
                if (!string.IsNullOrEmpty(DBTrigger.CustomActionPredicate))
                {
                    Type eventArgsType = typeof(EventArgs);
                    if (ACTIONxTYPE.ContainsKey(BTUtils.PlayerActionFromString(DBTrigger.Type)))
                    {
                        eventArgsType = ACTIONxTYPE[BTUtils.PlayerActionFromString(DBTrigger.Type)];
                    }
                    else if (string.IsNullOrEmpty(DBTrigger.Target))
                    {
                        DisabledMessage = $"Disabled due to missing eventArgsType";
                        return;
                    }
                    //  ActionPredicate = CSharpScript.EvaluateAsync<Func<EventArgs, bool>>(DBTrigger.ActionPredicate, ScriptOptions.Default.WithReferences(typeof(BTPlayer).Assembly)).Result;
                    // ActionPredicate = CSharpScript.EvaluateAsync(DBTrigger.ActionPredicate, ScriptOptions.Default.WithReferences(typeof(BTPlayer).Assembly)).Result as Func<EventArgs, bool>;
                    //   Console.WriteLine($"{DBTrigger.ObjectId} load 2");

                    /*
                    string script = $@"
                            new Func<EventArgs, bool>(args =>
                            {{
                                if (args is UseItemEventArgs useItemArgs)
                                {{
                                    var x = useItemArgs;
                                    Func<UseItemEventArgs, bool> predicate = {DBTrigger.ActionPredicate};
                                    return predicate(x);
                                }}
                                return false;
                            }})";*/
                    string script =
                        $@"
                        new Func<EventArgs, bool>(args => 
                        {{
                            ";

                    foreach (var kvp in TriggerManager.ACTIONxTYPE)
                    {
                        if (kvp.Key == BTUtils.PlayerActionFromString(this.DBTrigger.Type)) //what?
                        {
                            if (string.IsNullOrEmpty(DBTrigger.CustomActionPredicate))
                                continue;

                            script +=
                                $@"
                            if (args is {kvp.Value.Name} {kvp.Key}Args)
                            {{
                                var x = {kvp.Key}Args;
                                Func<{kvp.Value.Name}, bool> predicate = {DBTrigger.CustomActionPredicate};
                                return predicate(x);
                            }}";
                        }
                    }
                    script +=
                        $@"
                        return false;
                        }})";

                    //  Console.WriteLine(script);




                    var scriptOptions = ScriptOptions.Default
                        .AddReferences(
                            typeof(BTPlayer).Assembly,
                            typeof(UseItemEventArgs).Assembly,
                            typeof(EventArgs).Assembly
                        )
                        .AddImports("System", "DOL.Events");
                    // ActionPredicate = (CSharpScript.EvaluateAsync<Func<UseItemEventArgs, bool>>(DBTrigger.ActionPredicate, ScriptOptions.Default.WithReferences(typeof(BTPlayer).Assembly)).Result) as Func<EventArgs, bool>;
                    ActionPredicate =
                        (
                            CSharpScript
                                .EvaluateAsync<Func<UseItemEventArgs, bool>>(script, scriptOptions)
                                .Result
                        ) as Func<EventArgs, bool>;

                    //var adsfa = (CSharpScript.EvaluateAsync(DBTrigger.ActionPredicate, ScriptOptions.Default.WithReferences(typeof(BTPlayer).Assembly)).Result);
                    // var dda = CSharpScript.EvaluateAsync<Func<UseItemEventArgs, bool>>(DBTrigger.ActionPredicate, ScriptOptions.Default.WithReferences(typeof(BTPlayer).Assembly)).Result;

                    //  Console.WriteLine($"{DBTrigger.ObjectId} load 3");

                    // Console.WriteLine($"{DBTrigger.ObjectId} loaded? {ActionPredicate != null} vvv {dda != null} and adsfa: {adsfa != null}");
                    /*
                    Console.WriteLine($"Trigger {DBTrigger.ObjectId}");

                    Console.WriteLine($"{eventArgsType.FullName}");
                    var delegateType = typeof(Func<,>).MakeGenericType(eventArgsType, typeof(bool));
                    Console.WriteLine($"Trigger 2{DBTrigger.ObjectId}");
                    var result = CSharpScript.EvaluateAsync(DBTrigger.ActionPredicate, ScriptOptions.Default.WithReferences(typeof(BTPlayer).Assembly)).Result;
                    Console.WriteLine($"Trigger 3 {DBTrigger.ObjectId}");
                    Console.WriteLine(result.GetType().FullName + " <<< mmm");

                    ActionPredicate = result as Delegate != null ? (Func<EventArgs, bool>)result : null;*/
                }
                LoadedPredicate = true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"actionpred: {DBTrigger.ObjectId} - " + ex.Message);
                DisabledMessage = $"Something went wrong - {ex.Message}";
                //    WebhookMessage.LogError($"Failed to load ActionPredicate for dbtrigger {DBTrigger.ObjectId}");
            }
        }

        public bool TryTrigger(BTPlayer player, EventArgs eventArgs)
        {
            if (IsDisabled)
            {
                log.Info(
                    $"Trigger {DBTrigger.ObjectId} is disabled - {DisabledMessage}"
                );
                return false;
            }
            if (TriggerResults == null)
                return false;

            if (!LoadedPredicate)
            {
                LoadPredicate();
            }
            bool playerPredicateValid =
                PlayerPredicate == null || PlayerPredicate(player);
            bool actionPredicateValid =
                ActionPredicate == null || ActionPredicate(eventArgs);

            if (ActionPredicate != null)
            {
                //Console.WriteLine(trigger.DBTrigger.ObjectId + ": got actionpred " + trigger.ActionPredicate.ToString());
                //Console.WriteLine($"Its {trigger.DBTrigger.CustomActionPredicate}");
            }
            else
            {
                Console.WriteLine($"No action pred for " + DBTrigger.ObjectId);
            }
            //Console.WriteLine($"Do action valid: {actionPredicateValid}");
            if (playerPredicateValid && actionPredicateValid)
            {
                //Console.WriteLine($"Do action {action} 3 valid, firing results");
                foreach (TriggerResult triggerResult in TriggerResults)
                {
                    switch (triggerResult.ResultType)
                    {
                        case ETriggerResult.GiveQuest:
                            try
                            {
                                player.GiveQuest(int.Parse(triggerResult.DBTriggerResult.Data));
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong giving quest {triggerResult.DBTriggerResult.Data}"
                                );
                            }
                            break;
                        case ETriggerResult.GiveRealmPoints:
                            try
                            {
                                player.GainRealmPoints(
                                    int.Parse(triggerResult.DBTriggerResult.Data),
                                    false
                                );
                                player.Out.SendMessage(
                                    $"sdaf",
                                    eChatType.CT_Advise,
                                    eChatLoc.CL_SystemWindow
                                );
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong giving rp {triggerResult.DBTriggerResult.Data}"
                                );
                            }
                            break;
                        case ETriggerResult.DestroyItem:
                            try
                            {
                                if (string.IsNullOrEmpty(triggerResult.DBTriggerResult.Data))
                                {
                                    log.Error(
                                        $"{DBTrigger.ObjectId} trigger has no item to move in trigger DestroyItem"
                                    );
                                    continue;
                                }
                                var item = player.Inventory.GetFirstItemByID(
                                    triggerResult.DBTriggerResult.Data,
                                    eInventorySlot.FirstBackpack,
                                    eInventorySlot.LastBackpack
                                );
                                if (item == null)
                                {
                                    log.Error(
                                        $"Missing item in inventory to destroy for trigger {DBTrigger.ObjectId}.."
                                    );
                                }
                                else
                                {
                                    player.Inventory.RemoveItem(item);
                                }
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong giving rp {triggerResult.DBTriggerResult.Data}"
                                );
                            }
                            break;
                        case ETriggerResult.AdvanceQuestStep:
                            try
                            {
                                if (string.IsNullOrEmpty(triggerResult.DBTriggerResult.Data))
                                {
                                    log.Error(
                                        $"{DBTrigger.ObjectId} trigger has no queststep data"
                                    );
                                    continue;
                                }

                                int questStepID = 0;
                                if (
                                    !int.TryParse(
                                        triggerResult.DBTriggerResult.Data,
                                        out questStepID
                                    )
                                )
                                {
                                    log.Error(
                                        $"{DBTrigger.ObjectId} has invalid questStepId"
                                    );
                                    player.Out.SendMessage(
                                        $"A problem occured parsing the trigger, triggerId: {DBTrigger.ObjectId}",
                                        eChatType.CT_Advise,
                                        eChatLoc.CL_ChatWindow
                                    );
                                    continue;
                                }
                                List<DQRewardQ> quests = player.QuestList.Keys
                                    .Where(A => A is DQRewardQ)
                                    .Select(a => a as DQRewardQ)
                                    .ToList();
                                foreach (DQRewardQ quest in quests)
                                {
                                    if (quest.CurrentGoal?.DBStepID == questStepID)
                                    {
                                        quest.AdvanceQuestStep(null);
                                        log.Info(
                                            $"Trigger {DBTrigger.ObjectId} advanced quest step for {player.Name}"
                                        );
                                    }
                                }
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong adnvancing quest step  {triggerResult.DBTriggerResult.Data}"
                                );
                            }
                            break;

                        case ETriggerResult.SayToPlayer:
                            try
                            {
                                if (string.IsNullOrEmpty(triggerResult.DBTriggerResult.Data))
                                {
                                    log.Error(
                                        $"[Trigger] {DBTrigger.ObjectId} trigger has no queststep data"
                                    );
                                    continue;
                                }

                                //get thenpc
                                GameNPC npc = null;
                                if (eventArgs is WhisperEventArgs whisperArgs)
                                {
                                    npc = whisperArgs.Target as GameNPC;
                                } else if (eventArgs is InteractWithEventArgs interactArgs)
                                {
                                    npc = interactArgs.Target as GameNPC; 
                                }

                                if (npc == null)
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} trigger can not find npc from sourceArgs");
                                    continue;
                                }
                                npc.SayTo(player, triggerResult.DBTriggerResult.Data);
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong with SAyToPlayer {triggerResult.DBTriggerResult.Data}"
                                );
                            }
                            break;
                        default:
                            log.Error($"Unsupported resulttype {triggerResult.ResultType}");
                            break;
                    }
                }

                //Used for conditionals, try see if any of the conditionals hit
                if (Children != null)
                {
                    foreach (var child in Children)
                    {
                        child.TryTrigger(player, eventArgs);
                    }
                }
                return true;
            }
            return false;
        }
    }

    public class TriggerResult
    {
        public DBTriggerResult DBTriggerResult { get; set; }
        public ETriggerResult ResultType { get; set; }
    }

    public enum ETriggerResult : int
    {
        [StringValue("None")]
        None = 0,

        [StringValue("GiveItem")]
        GiveItem = 1,

        [StringValue("GiveQuest")]
        GiveQuest = 2,

        [StringValue("GiveRealmPoints")]
        GiveRealmPoints = 3,

        [StringValue("GiveBountyPoints")]
        GiveBountyPoints = 4,

        [StringValue("GiveExperience")]
        GiveExperience = 5,

        [StringValue("DestroyItem")]
        DestroyItem = 6,

        [StringValue("MoveItem")]
        MoveItem = 7,

        [StringValue("AdvanceQuestStep")]
        AdvanceQuestStep = 8,

        [StringValue("SayToPlayer")]
        SayToPlayer = 9,
    }
}
