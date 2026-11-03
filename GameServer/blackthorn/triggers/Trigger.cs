using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Blackthorn.GS;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Scripts.discord;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using Newtonsoft.Json.Linq;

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

        [StringValue("npc")]
        NPC = 3,
    }
    public class Trigger : ITickPooledList<Trigger>
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        // Script options for player predicates - reused for better performance
        private static readonly ScriptOptions PlayerPredicateScriptOptions = ScriptOptions.Default
            .WithReferences(typeof(BTPlayer).Assembly)
            .AddImports("System", "DOL.GS");
            
        // Script options for action predicates - reused for better performance
        private static readonly ScriptOptions ActionPredicateScriptOptions = ScriptOptions.Default
            .AddReferences(
                typeof(BTPlayer).Assembly,
                typeof(UseItemEventArgs).Assembly,
                typeof(EnemyKilledEventArgs).Assembly,
                typeof(EventArgs).Assembly
            )
            .AddImports("System", "DOL.Events", "DOL.GS", "Blackthorn.GS");

        // Static helper functions for common predicate patterns
        private static readonly Dictionary<string, Func<EventArgs, bool>> StaticPredicates = new Dictionary<string, Func<EventArgs, bool>>();

        // Types named by "args.Target is X" predicates, resolved once per name. Unresolvable names
        // are cached as null so the trigger falls back to dynamic compilation without retrying.
        private static readonly ConcurrentDictionary<string, Type> TargetTypeCache = new();

        /// <summary>
        /// Matches "args => args.Target is Some.Type" with an optional "&amp;&amp; args.Target is not Other.Type"
        /// exclusion. Anchored so anything more involved keeps the dynamic path.
        /// </summary>
        private static readonly System.Text.RegularExpressions.Regex TargetTypePattern = new(
            @"^\s*args\s*=>\s*args\.Target\s+is\s+([A-Za-z_][\w\.]*)\s*(?:&&\s*args\.Target\s+is\s+not\s+([A-Za-z_][\w\.]*)\s*)?$",
            System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>
        /// Creates a static predicate for Target.Name equality check
        /// </summary>
        private static Func<EventArgs, bool> CreateTargetNamePredicate(Trigger trigger, string expectedName)
        {
            return args =>
            {
                var target = GetTargetFromEventArgs(args);
                if (target == null)
                {
                    log.Error($"Failed to find target from eventargs for {expectedName} - {trigger.DBTrigger.ObjectId}");
                }
                return target?.Name == expectedName;
            };
        }

        /// <summary>
        /// Creates a static predicate for a Target type check, e.g. every keep guard rather than a
        /// list of guard names. <paramref name="excludedType"/> is optional and filters out a subtype,
        /// such as counting keep guards while leaving the lord to his own quest step.
        /// </summary>
        private static Func<EventArgs, bool> CreateTargetTypePredicate(Trigger trigger, Type includedType, Type excludedType)
        {
            return args =>
            {
                GameObject target = GetTargetFromEventArgs(args);
                if (target == null)
                {
                    log.Error($"Failed to find target from eventargs for type check {includedType.FullName} - {trigger.DBTrigger.ObjectId}");
                    return false;
                }

                if (!includedType.IsInstanceOfType(target))
                    return false;

                return excludedType == null || !excludedType.IsInstanceOfType(target);
            };
        }

        /// <summary>
        /// Resolves a type named in a predicate. Returns null when the name does not resolve, which
        /// leaves the trigger on the dynamic path instead of silently never matching.
        /// </summary>
        private static Type ResolveTargetType(string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName))
                return null;

            return TargetTypeCache.GetOrAdd(typeName, static name =>
                typeof(BTPlayer).Assembly.GetType(name, throwOnError: false) ?? Type.GetType(name, throwOnError: false));
        }

        /// <summary>
        /// Creates a static predicate for Target.BTBodyTypes.Contains("value") check
        /// </summary>
        private static Func<EventArgs, bool> CreateTargetBodyTypeContainsPredicate(Trigger trigger, string expectedValue)
        {
            return args =>
            {
                var target = GetTargetFromEventArgs(args);
                if (target == null)
                {
                    log.Error($"Failed to find target from eventargs for BTBodyTypes.Contains({expectedValue}) - {trigger.DBTrigger.ObjectId}");
                    return false;
                }

                if (target is not GameNPC npc)
                    return false;

                return npc.BTBodyTypes?.Contains(expectedValue) == true;
            };
        }

        /// <summary>
        /// Creates a static predicate for Target.BTBodyTypes.Contains("value") && Target.CurrentRegionID == regionId
        /// </summary>
        private static Func<EventArgs, bool> CreateTargetBodyTypeContainsInRegionPredicate(Trigger trigger, string expectedValue, ushort expectedRegionId)
        {
            return args =>
            {
                var target = GetTargetFromEventArgs(args);
                if (target == null)
                {
                    log.Error($"Failed to find target from eventargs for BTBodyTypes.Contains({expectedValue}) && CurrentRegionID == {expectedRegionId} - {trigger.DBTrigger.ObjectId}");
                    return false;
                }

                if (target is not GameNPC npc)
                    return false;

                return npc.CurrentRegionID == expectedRegionId && npc.BTBodyTypes?.Contains(expectedValue) == true;
            };
        }

        /// <summary>
        /// Creates a static predicate for Source.Name equality check
        /// </summary>
        private static Func<EventArgs, bool> CreateSourceNamePredicate(Trigger trigger, string expectedName)
        {
            return args =>
            {
                var source = GetSourceFromEventArgs(args); 
                if (source == null)
                {
                    log.Error($"Failed to find source from eventargs for {expectedName} - {trigger.DBTrigger.ObjectId}");
                }
                return source?.Name == expectedName;
            };
        }

        /// <summary>
        /// Creates a static predicate for Item.Id_nb equality check
        /// </summary>
        private static Func<EventArgs, bool> CreateItemIdPredicate(Trigger trigger, string expectedId)
        {
            return args =>
            {
                var item = GetItemFromEventArgs(args);
                if (item == null)
                {
                    log.Error($"Failed to find item from eventargs for {expectedId} - {trigger.DBTrigger.ObjectId}");
                }
                return item?.Id_nb == expectedId;
            };
        }

        /// <summary>
        /// Helper method to extract target from various EventArgs types
        /// </summary>
        private static GameObject GetTargetFromEventArgs(EventArgs args)
        {
            return args switch
            {
                WhisperEventArgs whisperArgs => whisperArgs.Target,
                ReceiveItemEventArgs receiveArgs => receiveArgs.Target,
                InteractWithEventArgs interactArgs => interactArgs.Target,
                DamageEnemyEventArgs damageArgs => damageArgs.Target,
                EnemyKilledEventArgs killArgs => killArgs.Target,
                ScoutCampCapturedEventArgs scoutCampArgs => scoutCampArgs.Target,
                _ => null
            };
        }

        /// <summary>
        /// Helper method to extract source from various EventArgs types
        /// </summary>
        private static GameObject GetSourceFromEventArgs(EventArgs args)
        {
            return args switch
            {
                WhisperEventArgs whisperArgs => whisperArgs.Source,
                ReceiveItemEventArgs receiveArgs => receiveArgs.Source,
                InteractWithEventArgs interactArgs => interactArgs.Source,
                _ => null
            };
        }

        /// <summary>
        /// Helper method to extract item from various EventArgs types
        /// </summary>
        private static DbInventoryItem GetItemFromEventArgs(EventArgs args)
        {
            return args switch
            {
                ReceiveItemEventArgs receiveArgs => receiveArgs.Item,
                UseItemEventArgs useArgs => useArgs.Item,
                _ => null
            };
        }

        /// <summary>
        /// Tries to create a static predicate for common simple patterns
        /// Returns null if the predicate is too complex for static optimization
        /// </summary>
        private Func<EventArgs, bool> TryCreateStaticPredicate(string predicate)
        {
            if (string.IsNullOrEmpty(predicate))
                return null;

            // Use regex patterns that handle whitespace properly without removing spaces from quoted strings

            // Check for Target.Name == "value" pattern (allowing whitespace around operators)
            var targetNameMatch = System.Text.RegularExpressions.Regex.Match(predicate, @"args\s*=>\s*args\.Target\.Name\s*==\s*""([^""]+)""");
            if (targetNameMatch.Success)
            {
                string expectedName = targetNameMatch.Groups[1].Value;
                //og.Debug($"Using static predicate for Target.Name == \"{expectedName}\"");
                return CreateTargetNamePredicate(this, expectedName);
            }

            // Check for Target.BTBodyTypes.Contains("value") && Target.CurrentRegionID == 123 (order-independent)
            var targetBodyTypeContainsRegionMatch = System.Text.RegularExpressions.Regex.Match(
                predicate,
                @"args\s*=>\s*args\.Target\.BTBodyTypes\.Contains\(\s*""([^""]*)""\s*\)\s*&&\s*args\.Target\.CurrentRegionID\s*==\s*(\d+)"
            );
            if (targetBodyTypeContainsRegionMatch.Success)
            {
                string expectedValue = targetBodyTypeContainsRegionMatch.Groups[1].Value;
                if (ushort.TryParse(targetBodyTypeContainsRegionMatch.Groups[2].Value, out ushort expectedRegionId))
                {
                    return CreateTargetBodyTypeContainsInRegionPredicate(this, expectedValue, expectedRegionId);
                }
            }

            var targetRegionBodyTypeContainsMatch = System.Text.RegularExpressions.Regex.Match(
                predicate,
                @"args\s*=>\s*args\.Target\.CurrentRegionID\s*==\s*(\d+)\s*&&\s*args\.Target\.BTBodyTypes\.Contains\(\s*""([^""]*)""\s*\)"
            );
            if (targetRegionBodyTypeContainsMatch.Success)
            {
                if (ushort.TryParse(targetRegionBodyTypeContainsMatch.Groups[1].Value, out ushort expectedRegionId))
                {
                    string expectedValue = targetRegionBodyTypeContainsMatch.Groups[2].Value;
                    return CreateTargetBodyTypeContainsInRegionPredicate(this, expectedValue, expectedRegionId);
                }
            }

            // Check for Target.BTBodyTypes.Contains("value") pattern (allowing whitespace around operators)
            var targetBodyTypeContainsMatch = System.Text.RegularExpressions.Regex.Match(predicate, @"args\s*=>\s*args\.Target\.BTBodyTypes\.Contains\(\s*""([^""]*)""\s*\)");
            if (targetBodyTypeContainsMatch.Success)
            {
                string expectedValue = targetBodyTypeContainsMatch.Groups[1].Value;
                return CreateTargetBodyTypeContainsPredicate(this, expectedValue);
            }

            // Check for Target is Some.Type [&& Target is not Other.Type], used to match a whole
            // family of mobs - keep guards for instance - without listing their names.
            var targetTypeMatch = TargetTypePattern.Match(predicate);
            if (targetTypeMatch.Success)
            {
                Type includedType = ResolveTargetType(targetTypeMatch.Groups[1].Value);
                Type excludedType = targetTypeMatch.Groups[2].Success ? ResolveTargetType(targetTypeMatch.Groups[2].Value) : null;

                if (includedType != null && (!targetTypeMatch.Groups[2].Success || excludedType != null))
                {
                    return CreateTargetTypePredicate(this, includedType, excludedType);
                }
            }

            // Check for Source.Name == "value" pattern (allowing whitespace around operators)
            var sourceNameMatch = System.Text.RegularExpressions.Regex.Match(predicate, @"args\s*=>\s*args\.Source\.Name\s*==\s*""([^""]+)""");
            if (sourceNameMatch.Success)
            {
                string expectedName = sourceNameMatch.Groups[1].Value;
                //log.Debug($"Using static predicate for Source.Name == \"{expectedName}\"");
                return CreateSourceNamePredicate(this, expectedName);
            }

            // Check for Item.Id_nb == "value" pattern (allowing whitespace around operators)
            var itemIdMatch = System.Text.RegularExpressions.Regex.Match(predicate, @"args\s*=>\s*args\.Item\.Id_nb\s*==\s*""([^""]+)""");
            if (itemIdMatch.Success)
            {
                string expectedId = itemIdMatch.Groups[1].Value;
                //log.Debug($"Using static predicate for Item.Id_nb == \"{expectedId}\"");
                return CreateItemIdPredicate(this, expectedId);
            }

            // Add more patterns as needed...

            return null; // Predicate is too complex for static optimization
        }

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
            get 
            { 
                // Check if disabled by message
                if (!string.IsNullOrEmpty(DisabledMessage))
                    return true;
                    
                // Check if disabled by cooldown
                if (CooldownExpiresAt > 0 && GameLoop.GameLoopTime < CooldownExpiresAt)
                    return true;
                    
                return false;
            }
        }

        public List<TriggerResult> TriggerResults { get; set; }

        /// <summary>
        /// Set from the owning quest step: only kills of a qualifying named mob may fire this trigger.
        /// </summary>
        public bool RequiresNamedTarget { get; private set; }

        /// <summary>
        /// Set from the owning quest step: this trigger belongs to a plain Kill goal that opted into
        /// the frontier requirement. Unlike a KillNamed goal the target need not be named, and
        /// neither the minimum level nor the step's TargetRegionID is enforced, so quests that never
        /// set isFrontier are unaffected.
        /// </summary>
        public bool AppliesKillGoalMetadata { get; private set; }

        /// <summary>
        /// Minimum level the named mob must have, read from the trigger metadata.
        /// </summary>
        public int NamedKillMinLevel { get; private set; }

        /// <summary>
        /// Whether the named mob must be killed in a frontier zone, read from the trigger metadata.
        /// </summary>
        public bool NamedKillRequiresFrontier { get; private set; }

        /// <summary>
        /// Region the named mob must be killed in - or, on a capture goal, the region the objective
        /// must sit in - taken from the owning quest step. 0 means any region.
        /// </summary>
        public ushort NamedKillRegionID { get; private set; }

        /// <summary>
        /// Set from the owning quest step: this trigger belongs to a capture goal, so captures are
        /// qualified by <see cref="CaptureGoalRule"/> before the trigger fires.
        /// </summary>
        public bool AppliesCaptureGoalConstraints { get; private set; }

        /// <summary>
        /// Minimum level the captured keep must have, read from the trigger metadata.
        /// </summary>
        public int CaptureMinKeepLevel { get; private set; }

        //Mostly used for conditionals
        public List<Trigger> Children { get; set; }

        private string PrerequisiteFailMessage { get; set; }

        /// <summary>
        /// The time when the cooldown expires (in GameLoop.GameLoopTime)
        /// </summary>
        private long CooldownExpiresAt { get; set; } = 0;

        public Trigger(DBTrigger dbtrigger, List<DBTriggerResult> dbresults)
        {
            this.DBTrigger = dbtrigger;
            this.DBTriggerResults = dbresults;
        }

        public Func<BTPlayer, bool> PlayerPredicate = null;
        public Func<EventArgs, bool> ActionPredicate = null;

        public EPlayerAction PlayerAction { get; set; }
         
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
            this.PlayerAction = BTUtils.PlayerActionFromString(DBTrigger.Type);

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
                    // Use the optimized script options but don't cache the compiled predicate
                    PlayerPredicate = CSharpScript
                        .EvaluateAsync<Func<BTPlayer, bool>>(
                            DBTrigger.PlayerPredicate,
                            PlayerPredicateScriptOptions
                        )
                        .Result;
                }
            }
            catch (Exception)
            {
                // WebhookMessage.LogError($"Failed to load PlayerPredicate for dbtrigger {DBTrigger.ObjectId}");
            }

            int ownerIDInt = 0;
            if (int.TryParse(DBTrigger.OwnerID, out ownerIDInt))
            { 
            }
            OwnerIDInt = ownerIDInt;

            PrerequisiteFailMessage = TryGetMetadataValue("prerequisiteFailMessage");
            NamedKillMinLevel = TryGetMetadataInt(NamedKillGoalRule.MinLevelMetadataKey);
            NamedKillRequiresFrontier = TryGetMetadataBool(NamedKillGoalRule.FrontierMetadataKey);
            CaptureMinKeepLevel = TryGetMetadataInt(CaptureGoalRule.MinKeepLevelMetadataKey);
        }

        /// <summary>
        /// Applies the constraints owned by the quest step this trigger belongs to.
        /// </summary>
        public void ApplyQuestStepConstraints(DQRQuestGoal goal)
        {
            if (goal == null)
                return;

            RequiresNamedTarget = goal.Type == DQRQuestGoal.GoalType.KillNamed;
            NamedKillRegionID = goal.TargetRegionID;

            // A plain Kill goal opts in by setting isFrontier on the trigger metadata.
            // Without that key it keeps its original unfiltered behaviour.
            AppliesKillGoalMetadata = goal.Type == DQRQuestGoal.GoalType.Kill && NamedKillRequiresFrontier;

            AppliesCaptureGoalConstraints = goal.Type is DQRQuestGoal.GoalType.CaptureScoutCamp or DQRQuestGoal.GoalType.CaptureKeep;
        }

        private bool CaptureQualifies(EventArgs eventArgs)
        {
            if (!AppliesCaptureGoalConstraints)
                return true;

            if (PlayerAction is not EPlayerAction.CaptureScoutCamp and not EPlayerAction.CaptureKeep)
                return true;

            return CaptureGoalRule.Qualifies(
                eventArgs as ICapturedObjectiveEventArgs,
                requiredRegionId: NamedKillRegionID,
                requireFrontier: NamedKillRequiresFrontier,
                minLevel: CaptureMinKeepLevel);
        }

        private bool NamedTargetQualifies(EventArgs eventArgs)
        {
            if (!RequiresNamedTarget && !AppliesKillGoalMetadata)
                return true;

            if (PlayerAction is not EPlayerAction.KillMob and not EPlayerAction.GroupLeaderKillMob)
                return true;

            // Minimum level and the step region are KillNamed constraints. A plain kill goal only
            // honours isFrontier: it commonly sets TargetRegionID purely to place the map marker,
            // so enforcing either here would retroactively narrow existing quests.
            return NamedKillGoalRule.Qualifies(
                GetTargetFromEventArgs(eventArgs),
                RequiresNamedTarget ? NamedKillMinLevel : 0,
                NamedKillRequiresFrontier,
                RequiresNamedTarget ? NamedKillRegionID : (ushort)0,
                requireNamed: RequiresNamedTarget);
        }

        private int TryGetMetadataInt(string key)
        {
            return int.TryParse(TryGetMetadataValue(key), out int value) ? value : 0;
        }

        private bool TryGetMetadataBool(string key)
        {
            return bool.TryParse(TryGetMetadataValue(key), out bool value) && value;
        }

        private string TryGetMetadataValue(string key)
        {
            if (string.IsNullOrWhiteSpace(DBTrigger?.Metadata) || string.IsNullOrWhiteSpace(key))
            {
                return null;
            }

            try
            {
                JObject metadata = JObject.Parse(DBTrigger.Metadata);
                return metadata[key]?.Value<string>();
            }
            catch
            {
                return null;
            }
        }

        public bool LoadedPredicate = false;
        public bool UsesStaticActionPredicate { get; private set; }
        public bool UsesDynamicActionPredicate { get; private set; }

        public void LoadPredicate()
        {
            //log.Info($"LoadPredicate - {DBTrigger.CustomActionPredicate} - {DBTrigger.ObjectId}");
            try
            {
                UsesStaticActionPredicate = false;
                UsesDynamicActionPredicate = false;

                if (!string.IsNullOrEmpty(DBTrigger.CustomActionPredicate))
                {
                    // First, try to use a static predicate for better performance
                    ActionPredicate = TryCreateStaticPredicate(DBTrigger.CustomActionPredicate);
                    
                    if (ActionPredicate != null)
                    {
                        //($"Using optimized static predicate for trigger {DBTrigger.ObjectId}");
                        UsesStaticActionPredicate = true;
                        LoadedPredicate = true;
                        return;
                    }

                    // Fallback to dynamic compilation for complex predicates
                    //log.Info($"Using dynamic compilation for complex predicate in trigger {DBTrigger.ObjectId} predicate: '{DBTrigger.CustomActionPredicate}'. We should really implement a static predicate for this usecase as it's much faster!");

                    Type eventArgsType = typeof(EventArgs);
                    if (TriggerManager.ACTIONxTYPE.ContainsKey(BTUtils.PlayerActionFromString(DBTrigger.Type)))
                    {
                        eventArgsType = TriggerManager.ACTIONxTYPE[BTUtils.PlayerActionFromString(DBTrigger.Type)];
                    }
                    
                    // Build the script string - using optimized script options but not caching the result
                        string script =
                            $@"
                            new Func<EventArgs, bool>(args => 
                            {{
                                ";

                    bool addedActionScript = false;
                        foreach (var kvp in TriggerManager.ACTIONxTYPE)
                        {
                            if (kvp.Key == BTUtils.PlayerActionFromString(this.DBTrigger.Type))
                            {
                                if (string.IsNullOrEmpty(DBTrigger.CustomActionPredicate))
                                    continue;

                                addedActionScript = true;

                                script +=
                                        $@"
                                    if (args is {kvp.Value.Name} {kvp.Key}Args)
                                    {{
                                        var x = {kvp.Key}Args as {kvp.Value.Name};
                                        Func<{kvp.Value.Name}, bool> predicate = {DBTrigger.CustomActionPredicate};
                                        return predicate(x);
                                    }}";
                            }
                        }
                        if (!addedActionScript)
                    {
                        DisabledMessage = $"Missing action script, is type in ACtionXType?";
                        log.Error($"Failed to load trigger {DBTrigger.ObjectId} - {DisabledMessage}");
                        return;
                    }
                        script +=
                            $@"
                            return false;
                            }})";

                        // Compile the script using optimized script options
                        ActionPredicate =
                            (
                                CSharpScript
                                    .EvaluateAsync<Func<EventArgs, bool>>(script, ActionPredicateScriptOptions)
                                    .Result
                            ) as Func<EventArgs, bool>;

                        UsesDynamicActionPredicate = ActionPredicate != null;

                    //var adsfa = (CSharpScript.EvaluateAsync(DBTrigger.ActionPredicate, ScriptOptions.Default.WithReferences(typeof(BTPlayer).Assembly)).Result);
                    // var dda = CSharpScript.EvaluateAsync<Func<UseItemEventArgs, bool>>(DBTrigger.ActionPredicate, ScriptOptions.Default.WithReferences(typeof(BTPlayer).Assembly)).Result;


                    /*

                    var delegateType = typeof(Func<,>).MakeGenericType(eventArgsType, typeof(bool));
                    var result = CSharpScript.EvaluateAsync(DBTrigger.ActionPredicate, ScriptOptions.Default.WithReferences(typeof(BTPlayer).Assembly)).Result;

                    ActionPredicate = result as Delegate != null ? (Func<EventArgs, bool>)result : null;*/
                }
                LoadedPredicate = true;
            }
            catch (Exception ex)
            {
                log.Error($"Failed loading predicate: {DBTrigger.ObjectId} - " + ex.Message);
                DisabledMessage = $"Something went wrong - {ex.Message}";
                //    WebhookMessage.LogError($"Failed to load ActionPredicate for dbtrigger {DBTrigger.ObjectId}");
            }
        }

        private bool _loggedUnusable;

        public bool TryTrigger(BTPlayer player, EventArgs eventArgs)
        {
           //DisabledMessage = "";
           // LoadedPredicate = false;
            if (IsDisabled)
            {
                // Logged once per trigger: disabled triggers stay in the dispatch lists, and some
                // actions (DamageEnemy) fire on every hit.
                if (!_loggedUnusable)
                {
                    _loggedUnusable = true;
                    log.Info(
                        $"Trigger {DBTrigger.ObjectId} is disabled - {DisabledMessage}"
                    );
                }
                return false;
            }
            if (TriggerResults == null)
            {
                if (!_loggedUnusable)
                {
                    _loggedUnusable = true;
                    log.Info(
                        $"Trigger {DBTrigger.ObjectId} has no triggerResults"
                    );
                }
                return false;
            }
            if (!NamedTargetQualifies(eventArgs))
            {
                return false;
            }
            if (!CaptureQualifies(eventArgs))
            {
                return false;
            }
//log.Info($"TryTrigger - {DBTrigger.ObjectId}");

            if (!LoadedPredicate)
            {
                Stopwatch watch = Stopwatch.StartNew();
                LoadPredicate();
                watch.Stop();
                if (watch.ElapsedMilliseconds > 20)
                {
                    log.Info($"[Performance] TryTrigger, LoadPredicate took a long time ({watch.ElapsedMilliseconds}ms) for {DBTrigger.ObjectId}");
                }
            }
            bool playerPredicateValid =
                PlayerPredicate == null || PlayerPredicate(player);
            bool actionPredicateValid =
                ActionPredicate == null || ActionPredicate(eventArgs);

            if (!playerPredicateValid && actionPredicateValid && player != null && !string.IsNullOrWhiteSpace(PrerequisiteFailMessage))
            {
                player.Out.SendMessage(PrerequisiteFailMessage, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (ActionPredicate != null)
            {
            }
            else
            {
            }
            // Only log in debug mode or when needed for troubleshooting
            if (log.IsDebugEnabled)
            {
              //  log.Debug($"eventArgs {Newtonsoft.Json.JsonConvert.SerializeObject(eventArgs)}");
                //log.Debug($"TryTrigger for {DBTrigger.ObjectId} - {DBTrigger.CustomActionPredicate} - actionPredicateValid: {actionPredicateValid}, playerPredicateValid: {playerPredicateValid}");
                
            }
            if (playerPredicateValid && actionPredicateValid)
            {
                // Check chance if it's specified
                if (DBTrigger.Chance > 0)
                {
                    if (!Util.Chance(DBTrigger.Chance))
                    {
                        if (log.IsDebugEnabled)
                        {
                           // log.Debug($"Trigger {DBTrigger.ObjectId} failed chance check ({DBTrigger.Chance}%)");
                        }
                        return false;
                    }
                }

                /*
                if (PlayerAction == EPlayerAction.GiveItemToNPCAutoDestroy)
                {
                    if (eventArgs is ReceiveItemEventArgs receiveArgs)
                    {
                        if (receiveArgs.Item.)
                        player.Inventory.RemoveCountFromStack(receiveArgs.Item);
                    }

                }*/

                string requiresPlayerMessage = $"This trigger result requires a player! triggerId:{DBTrigger.ObjectId}";
                foreach (TriggerResult triggerResult in TriggerResults)
                {
                    switch (triggerResult.ResultType)
                    {
                        case ETriggerResult.GiveQuest:
                            if (player == null)
                            {
                                log.Info($"Trigger - {requiresPlayerMessage}");
                                return false;
                            }
                            try
                            {
                                List<int> currentQuestIds = player.QuestList.Keys.Where(a => a is PlayerRewardQuestProgress q && q.CurrentGoal != null).Select(a => (a as PlayerRewardQuestProgress).ID).ToList();
                                int questId = int.Parse(triggerResult.DBTriggerResult.Data);
                                if (!currentQuestIds.Contains(questId) && !player.HasCompletedDQuest(questId))
                                {
                                    player.GiveQuest(questId);
                                }
                            }
                            catch (Exception)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong giving quest {triggerResult.DBTriggerResult.Data}"
                                );
                            }
                            break;
                        case ETriggerResult.GiveItem:
                            if (player == null)
                            {
                                log.Info($"Trigger - {requiresPlayerMessage}");
                                return false;
                            }
                            try
                            {
                                string idNb = triggerResult.DBTriggerResult.Data;
                                DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(idNb);
                                if (itemTemplate != null)
                                {
                                    GameInventoryItem item = GameInventoryItem.Create(itemTemplate);
                                    item.AllowAdd = true;
                                    if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
                                    {
                                        player.CreateItemOnTheGround(item);
                                        player.Out.SendMessage($"Your inventory is full, {itemTemplate.Name} has been placed on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                    } else
                                    {
                                        player.Out.SendMessage($"You get {itemTemplate.Name} and put it in your backpack.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    }
                                }
                                else
                                {
                                    WebhookMessage.LogError(
                                        $"Could not find item template with ID {idNb}"
                                    );
                                }
                            }
                            catch (Exception)
                            {
                                WebhookMessage.LogChatMessage(
                                    $"Something went wrong giving item {triggerResult.DBTriggerResult.Data}"
                                );
                            }
                            break;
                        case ETriggerResult.GiveRealmPoints:
                            if (player == null)
                            {
                                log.Info($"Trigger - {requiresPlayerMessage}");
                                return false;
                            }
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
                            catch (Exception)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong giving rp {triggerResult.DBTriggerResult.Data}"
                                );
                            }
                            break;
                        case ETriggerResult.DestroyItem:
                            if (player == null)
                            {
                                log.Info($"Trigger - {requiresPlayerMessage}");
                                return false;
                            }
                            try
                            {
                                if (string.IsNullOrEmpty(triggerResult.DBTriggerResult.Data))
                                {
                                    log.Error(
                                        $"{DBTrigger.ObjectId} trigger has no item to move in trigger DestroyItem"
                                    );
                                    continue;
                                }
                                int countToDestroy = 1;
                                if (int.TryParse(triggerResult.DBTriggerResult.Data2, out countToDestroy))
                                {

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
                                    if (item.Count > 1)
                                    {
                                        player.Inventory.RemoveCountFromStack(item, countToDestroy);
                                        
                                        // Mark item as deleted in database if entire stack was removed
                                        if (item.Count == 0)
                                        {
                                            QualityAssessmentService.MarkItemAsDeleted(item);
                                        }
                                    } else
                                    {
                                        player.Inventory.RemoveItem(item);

                                        // Mark item as deleted in database
                                        QualityAssessmentService.MarkItemAsDeleted(item);
                                    }
                                }
                            }
                            catch (Exception)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong giving rp {triggerResult.DBTriggerResult.Data}"
                                );
                            }
                            break;
                        case ETriggerResult.AdvanceQuestStep:
                            if (player == null)
                            {
                                log.Info($"Trigger - {requiresPlayerMessage}");
                                return false;
                            }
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
                                List<PlayerRewardQuestProgress> quests = player.QuestList.Keys
                                    .Where(A => A is PlayerRewardQuestProgress)
                                    .Select(a => a as PlayerRewardQuestProgress)
                                    .ToList();
                                foreach (PlayerRewardQuestProgress quest in quests)
                                {
                                    bool advanced = false;
                                    if (quest.CurrentGoal?.ID == questStepID)
                                    {
                                        advanced = quest.AdvanceQuestStep(null);
                                        /*log.Info(
                                            $"Trigger {DBTrigger.ObjectId} advanced quest step for {player.Name}"
                                        );*/
                                    }
                                    else if (
                                        quest.Category == "infield_roaming"
                                        || quest.IsActiveAlternativeGoal(questStepID)
                                    )
                                    {
                                        advanced = quest.AdvanceQuestStepById(questStepID, null);
                                    }

                                    if (advanced && quest.Category == "infield_roaming")
                                    {
                                        AutoShareInFieldQuestStepToGroup(player, quest, questStepID);
                                    }
                                }
                            }
                            catch (Exception)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong adnvancing quest step  {triggerResult.DBTriggerResult.Data}"
                                );
                            }
                            break;

                        case ETriggerResult.SayToPlayer:
                            if (player == null)
                            {
                                log.Info($"Trigger - {requiresPlayerMessage}");
                                return false;
                            }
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
                                GameNPC npc = NPCFromEventArgs(eventArgs);

                                if (npc == null)
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} trigger can not find npc from sourceArgs - {eventArgs.GetType().FullName}");
                                    continue;
                                }
                                npc.SayTo(player, triggerResult.DBTriggerResult.Data);
                            }
                            catch (Exception)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong with SAyToPlayer {triggerResult.DBTriggerResult.Data}"
                                );
                            }
                            break;
                        case ETriggerResult.GiveInfluence:
                            if (player == null)
                            {
                                log.Info($"Trigger - {requiresPlayerMessage}");
                                return false;
                            }
                            try
                            {
                                if (string.IsNullOrEmpty(triggerResult.DBTriggerResult.Data))
                                {
                                    log.Error(
                                        $"[Trigger] {DBTrigger.ObjectId} trigger has no entity influence name"
                                    );
                                    continue;
                                }

                                string entityName = triggerResult.DBTriggerResult.Data;
                                int value = 0;

                                //player.Out.SendMessage($"Giving influence {this.DBTrigger.CustomActionPredicate}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                                if (!string.IsNullOrEmpty(triggerResult.DBTriggerResult.Data2) && 
                                    int.TryParse(triggerResult.DBTriggerResult.Data2, out value))
                                {
                                    player.IncreaseEntityInfluence(entityName, value);
                                    log.Info($"Trigger {DBTrigger.ObjectId} increased entity influence {entityName} by {value} for {player.Name}");
                                }
                                else
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} has invalid influence value in Data2");
                                }
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong with GiveInfluence {triggerResult.DBTriggerResult.Data}, {triggerResult.DBTriggerResult.Data2}: {e.Message}"
                                );
                            }
                            break;
                        case ETriggerResult.NPCSay:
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
                                GameNPC npc = NPCFromEventArgs(eventArgs);

                                if (npc == null)
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} trigger can not find npc from sourceArgs");
                                    continue;
                                }
                                npc.Say(triggerResult.DBTriggerResult.Data);
                            }
                            catch (Exception)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong with SAyToPlayer {triggerResult.DBTriggerResult.Data}"
                                );
                            }
                            break;
                        case ETriggerResult.RemoveQuest:
                            if (player == null)
                            {
                                log.Info($"Trigger - {requiresPlayerMessage}");
                                return false;
                            }
                            try
                            {
                                if (string.IsNullOrEmpty(triggerResult.DBTriggerResult.Data))
                                {
                                    log.Error(
                                        $"[Trigger] {DBTrigger.ObjectId} trigger has no quest ID to remove"
                                    );
                                    continue;
                                }

                                int questId = 0;
                                if (
                                    !int.TryParse(
                                        triggerResult.DBTriggerResult.Data,
                                        out questId
                                    )
                                )
                                {
                                    log.Error(
                                        $"[Trigger] {DBTrigger.ObjectId} has invalid quest ID"
                                    );
                                    player.Out.SendMessage(
                                        $"A problem occurred parsing the trigger, triggerId: {DBTrigger.ObjectId}",
                                        eChatType.CT_Advise,
                                        eChatLoc.CL_ChatWindow
                                    );
                                    continue;
                                }

                                List<PlayerRewardQuestProgress> quests = player.QuestList.Keys
                                    .Where(A => A is PlayerRewardQuestProgress)
                                    .Select(a => a as PlayerRewardQuestProgress)
                                    .ToList();
                                
                                foreach (PlayerRewardQuestProgress quest in quests)
                                {
                                    if (quest.DBDataQuest.ID == questId)
                                    {
                                        quest.AbortQuest();
                                        log.Info(
                                            $"Trigger {DBTrigger.ObjectId} removed quest {questId} for {player.Name}"
                                        );
                                        break;
                                    }
                                }
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong removing quest {triggerResult.DBTriggerResult.Data}: {e.Message}"
                                );
                            }
                            break;
                        case ETriggerResult.CustomClass:
                            try
                            {
                                if (string.IsNullOrEmpty(triggerResult.DBTriggerResult.Data))
                                {
                                    log.Error(
                                        $"[Trigger] {DBTrigger.ObjectId} trigger has no class type in Data"
                                    );
                                    continue;
                                }

                                string classType = triggerResult.DBTriggerResult.Data;
                                
                                // Get handler from cache or create new instance
                                TriggerResultHandler handler = TriggerResultHandler.GetHandler(classType);

                                if (handler == null)
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} failed to create instance of TriggerResultHandler {classType}");
                                    continue;
                                }

                                // Call the Handle method on the handler
                                handler.Handle(player, this, eventArgs, triggerResult.DBTriggerResult.Data2);
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong with CustomClass trigger {triggerResult.DBTriggerResult.Data}: {e.Message}"
                                );
                            }
                            break;
                        case ETriggerResult.CooldownTrigger:
                            try
                            {
                                if (string.IsNullOrEmpty(triggerResult.DBTriggerResult.Data))
                                {
                                    log.Error(
                                        $"[Trigger] {DBTrigger.ObjectId} trigger has no cooldown duration in Data"
                                    );
                                    continue;
                                }

                                int cooldownSeconds = 0;
                                if (!int.TryParse(triggerResult.DBTriggerResult.Data, out cooldownSeconds))
                                {
                                    log.Error(
                                        $"[Trigger] {DBTrigger.ObjectId} has invalid cooldown duration: {triggerResult.DBTriggerResult.Data}"
                                    );
                                    continue;
                                }

                                // Set the cooldown expiration time
                                CooldownExpiresAt = GameLoop.GameLoopTime + (cooldownSeconds * 1000);
                                
                                if (log.IsDebugEnabled)
                                {
                                    //log.Debug($"[Trigger] {DBTrigger.ObjectId} set cooldown for {cooldownSeconds} seconds (expires at {CooldownExpiresAt})");
                                }
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong with CooldownTrigger {triggerResult.DBTriggerResult.Data}: {e.Message}"
                                );
                            }
                            break;
                        case ETriggerResult.SendMessage:
                            try
                            {
                                eChatType chatType = eChatType.CT_System;

                                if (!string.IsNullOrEmpty(triggerResult.DBTriggerResult.Data))
                                {
                                    foreach (eChatType t in Enum.GetValues(typeof(eChatType)))
                                    {
                                        if (t.ToString() == triggerResult.DBTriggerResult.Data)
                                        {
                                            chatType = t;
                                        }
                                    }
                                }
                                string msg = triggerResult.DBTriggerResult.Data2;
                                if (string.IsNullOrEmpty(msg))
                                {
                                    msg = $"Missing message";
                                }

                                player.Out.SendMessage(msg, chatType, eChatLoc.CL_SystemWindow);
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError(
                                    $"Something went wrong with CooldownTrigger {triggerResult.DBTriggerResult.Data}: {e.Message}"
                                );
                            }
                            break;
                        case ETriggerResult.RemoveMoney:
                            if (player == null)
                            {
                                log.Info($"Trigger - {requiresPlayerMessage}");
                                return false;
                            }
                            try
                            {
                                if (string.IsNullOrEmpty(triggerResult.DBTriggerResult.Data))
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} trigger has no money amount in Data");
                                    continue;
                                }

                                long amount = 0;
                                if (long.TryParse(triggerResult.DBTriggerResult.Data, out amount))
                                {
                                    if (player.GetCurrentMoney() >= amount)
                                    {
                                        player.RemoveMoney(amount);
                                        player.Out.SendMessage($"You give {Money.GetString(amount)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    }
                                    else
                                    {
                                        log.Error($"[Trigger] {DBTrigger.ObjectId} player {player.Name} does not have enough money to remove {amount}");
                                    }
                                }
                                else
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} has invalid money amount in Data: {triggerResult.DBTriggerResult.Data}");
                                }
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError($"Something went wrong with RemoveMoney trigger {triggerResult.DBTriggerResult.Data}: {e.Message}");
                            }
                            break;
                        case ETriggerResult.NPCEmote:
                            try
                            {
                                if (string.IsNullOrWhiteSpace(triggerResult.DBTriggerResult.Data))
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} trigger has no emote name in Data");
                                    continue;
                                }

                                GameLiving actor = NPCFromEventArgs(eventArgs);
                                if (actor == null)
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} trigger could not find NPC actor for emote");
                                    continue;
                                }

                                if (!Enum.TryParse(triggerResult.DBTriggerResult.Data.Trim(), true, out eEmote emote))
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} has invalid NPC emote '{triggerResult.DBTriggerResult.Data}'");
                                    continue;
                                }

                                foreach (GamePlayer nearPlayer in actor.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                                {
                                    nearPlayer.Out.SendEmoteAnimation(actor, emote);
                                }
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError($"Something went wrong with NPCEmote trigger {triggerResult.DBTriggerResult.Data}: {e.Message}");
                            }
                            break;
                        case ETriggerResult.PlayerEmote:
                            if (player == null)
                            {
                                log.Info($"Trigger - {requiresPlayerMessage}");
                                return false;
                            }
                            try
                            {
                                if (string.IsNullOrWhiteSpace(triggerResult.DBTriggerResult.Data))
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} trigger has no emote name in Data");
                                    continue;
                                }

                                if (!Enum.TryParse(triggerResult.DBTriggerResult.Data.Trim(), true, out eEmote emote))
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} has invalid player emote '{triggerResult.DBTriggerResult.Data}'");
                                    continue;
                                }

                                player.Emote(emote);
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError($"Something went wrong with PlayerEmote trigger {triggerResult.DBTriggerResult.Data}: {e.Message}");
                            }
                            break;
                        case ETriggerResult.NPCAttackPlayer:
                            if (player == null)
                            {
                                log.Info($"Trigger - {requiresPlayerMessage}");
                                return false;
                            }
                            try
                            {
                                GameNPC npc = NPCFromEventArgs(eventArgs);
                                if (npc == null)
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} trigger could not find NPC actor to attack player");
                                    continue;
                                }

                                int aggroAmount = 100;
                                if (!string.IsNullOrWhiteSpace(triggerResult.DBTriggerResult.Data)
                                    && int.TryParse(triggerResult.DBTriggerResult.Data, out int parsedAggroAmount))
                                {
                                    aggroAmount = parsedAggroAmount;
                                }

                                if (npc.Brain is IOldAggressiveBrain brain)
                                {
                                    brain.AddToAggroList(player, aggroAmount);
                                }

                                if (GameServer.ServerRules.IsAllowedToAttack(npc, player, true))
                                {
                                    npc.StartAttack(player);
                                }
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError($"Something went wrong with NPCAttackPlayer trigger {triggerResult.DBTriggerResult.Data}: {e.Message}");
                            }
                            break;
                        case ETriggerResult.NPCWalkToPlayer:
                            if (player == null)
                            {
                                log.Info($"Trigger - {requiresPlayerMessage}");
                                return false;
                            }
                            try
                            {
                                GameNPC npc = NPCFromEventArgs(eventArgs);
                                if (npc == null)
                                {
                                    log.Error($"[Trigger] {DBTrigger.ObjectId} trigger could not find NPC actor to move");
                                    continue;
                                }

                                int distance = 500;
                                if (!string.IsNullOrWhiteSpace(triggerResult.DBTriggerResult.Data)
                                    && int.TryParse(triggerResult.DBTriggerResult.Data, out int parsedDistance))
                                {
                                    distance = parsedDistance;
                                }

                                short walkDistance = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, distance));
                                npc.WalkTo(player, walkDistance);
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError($"Something went wrong with NPCWalkToPlayer trigger {triggerResult.DBTriggerResult.Data}: {e.Message}");
                            }
                            break;
                        default:
                            log.Error($"Unsupported resulttype {triggerResult.ResultType} {triggerResult.DBTriggerResult.ObjectId}");
                            player.Debug($"Unsupported triggerType {triggerResult.ResultType}");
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

        private static void AutoShareInFieldQuestStepToGroup(BTPlayer sourcePlayer, PlayerRewardQuestProgress sourceQuest, int completedStepId)
        {
            if (sourcePlayer?.Group == null || sourceQuest == null || completedStepId <= 0)
            {
                return;
            }

            List<BTPlayer> groupMembers = sourcePlayer.Group.GetPlayersInTheGroup()
                .OfType<BTPlayer>()
                .Where(member => member != null && member != sourcePlayer)
                .ToList();

            foreach (BTPlayer member in groupMembers)
            {
                try
                {
                    PlayerRewardQuestProgress memberQuest = member.QuestList.Keys
                        .OfType<PlayerRewardQuestProgress>()
                        .FirstOrDefault(q => q.ID == sourceQuest.ID);

                    if (memberQuest == null)
                    {
                        if (member.HasCompletedDQuest(sourceQuest.ID) || !sourceQuest.CheckQuestQualification(null, member))
                        {
                            continue;
                        }

                        // Silent auto-share when a grouped in-field quest step advances.
                        member.GiveQuest(sourceQuest.ID, isSilent: true, isRepeatable: false);
                        memberQuest = member.QuestList.Keys
                            .OfType<PlayerRewardQuestProgress>()
                            .FirstOrDefault(q => q.ID == sourceQuest.ID);
                    }

                    memberQuest?.AdvanceQuestStepById(completedStepId, null);
                }
                catch (Exception ex)
                {
                    log.Error($"Failed auto-sharing infield quest {sourceQuest.ID} step {completedStepId} from {sourcePlayer.Name} to {member?.Name}", ex);
                }
            }
        }

        public static GameNPC NPCFromEventArgs(EventArgs eventArgs)
        {
            if (eventArgs is WhisperEventArgs whisperArgs)
            {
                 return  whisperArgs.Target as GameNPC;
            }
            else if (eventArgs is ReceiveItemEventArgs receiveItem)
            {
                return receiveItem.Target as GameNPC;
            }
            else if (eventArgs is InteractWithEventArgs interactArgs)
            {
                return interactArgs.Target as GameNPC;
            } else if (eventArgs is DamageEnemyEventArgs damageArgs)
            {
                if (damageArgs.Target is GameNPC tN) return tN;
            } else if (eventArgs is EnemyKilledEventArgs killArgs)
            {
                return killArgs.Target as GameNPC;
            }
            return null;
        }
        //some of this stuff could blow up
        public static BTPlayer PlayerFromEventArgs(EventArgs eventArgs)
        {
            if (eventArgs is WhisperEventArgs whisperArgs)
            {
                return whisperArgs.Source as BTPlayer;
            }
            else if (eventArgs is ReceiveItemEventArgs receiveItem)
            {
                return receiveItem.Source as BTPlayer;
            }
            else if (eventArgs is InteractWithEventArgs interactArgs)
            {
                return interactArgs.Source as BTPlayer;
            }
            return null;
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

        [StringValue("GiveInfluence")]
        GiveInfluence = 10,

        [StringValue("NPCSay")]
        NPCSay = 11,

        [StringValue("RemoveQuest")]
        RemoveQuest = 12,

        [StringValue("CustomClass")]
        CustomClass = 13,

        [StringValue("CooldownTrigger")]
        CooldownTrigger = 14,

        [StringValue("FinishQuestAtNPC")]
        FinishQuestAtNPC = 15,

        [StringValue("SendMessage")]
        SendMessage = 16,

        [StringValue("RemoveMoney")]
        RemoveMoney = 17,

        [StringValue("NPCEmote")]
        NPCEmote = 18,

        [StringValue("PlayerEmote")]
        PlayerEmote = 19,

        [StringValue("NPCAttackPlayer")]
        NPCAttackPlayer = 20,

        [StringValue("NPCWalkToPlayer")]
        NPCWalkToPlayer = 21,
    }
}
