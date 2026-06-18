using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using NLog.Filters;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Blackthorn.GS.Tasks
{
    /// <summary>
    /// Standalone handler for mob type tasks - no quest system dependency
    /// </summary>
    public readonly record struct WorldMobTaskDefinition(
        string Type,
        EBlackthornDailyTaskCategory Category,
        string MessagePrefix);

    public class MobTypeTaskHandler 
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
         
 

        /// <summary>
        /// Handle mob kill event
        /// </summary>
        public static void OnMobKilled(GamePlayer killer, GameNPC victim)
        {
            if (killer == null || victim == null) return;
            if (victim.BTBodyTypes.Count == 0) return;

            // Player must be within 3800 units of the dying mob
            if (!killer.IsWithinRadius(victim, 3800)) return;

            // Tasks are now global - no zone restrictions

            // If player is in a Group, verify someone from their GROUP attacked the mob
            if (killer.Group != null)
            {
                bool groupMemberAttacked = false;
                if (victim.XPGainers != null)
                {
                    foreach (GamePlayer groupMember in killer.Group.GetPlayersInTheGroup())
                    {
                        if (victim.XPGainers.ContainsKey(groupMember))
                        {
                            groupMemberAttacked = true;
                            break;
                        }
                    }
                }

                if (!groupMemberAttacked) return;
            }
            else
            {
                // Player is solo (not in a group)
                BattleGroup battlegroup = killer.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                if (battlegroup != null)
                {
                    if (victim.XPGainers != null && !victim.XPGainers.ContainsKey(killer))
                    {
                        return; // Solo battlegroup player didn't attack - no credit
                    }
                }
            }

            // Get the highest level player attacker to prevent grey con exploit
            int highestAttackerLevel = killer.LevelToUse;
            if (victim.XPGainers != null)
            {
                foreach (GameLiving attacker in victim.XPGainers.Keys)
                {
                    if (attacker is GamePlayer player && player.LevelToUse > highestAttackerLevel)
                    {
                        highestAttackerLevel = player.LevelToUse;
                    }
                }
            }

            int taskParticipantCount = GetTaskParticipantCount(killer, victim);
            ConColor requiredColor = GetRequiredConColor(taskParticipantCount);

            // Check con color based on highest attacker level
            ConColor color = (ConColor)GameObject.GetCharacterConLevel(highestAttackerLevel, victim.LevelToUse);
            if (color < requiredColor) return;

            // Check for AoE/DoT abuse
            if (victim.AoEDoTDamageReceivedPercent >= 0.6 && Util.Chance(80))
            {
                killer.Out.SendMessage($"{victim.Name} is too feeble to gain task credit from.", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                return;
            }

            ProcessTutorialTask(killer);

            string mobType = SelectMobTypeTaskToProgress(killer.MobTypeTaskProgressItems, victim.BTBodyTypes);
            if (!string.IsNullOrWhiteSpace(mobType))
                ProcessTaskProgress(killer, mobType);

            // Process additional task types
            ProcessWorldTask(killer, victim);
            ProcessNamedTask(killer, victim);
            ProcessGuardTask(killer, victim);
            ProcessGroupTask(killer, victim);
        }

        public static void GrantTutorialContract(GamePlayer player)
        {
            if (player == null) return;

            const string tutorialTaskType = "training creatures";
            var item = TaskProgressManager.GetTaskCurrentTypeProgressItem(player, tutorialTaskType);
            if (item == null)
            {
                item = new TaskCurrentTypeProgressItem
                {
                    Type = tutorialTaskType,
                    Current = 0,
                    Max = 3,
                    Tier = 1,
                    Category = EBlackthornDailyTaskCategory.tutorial
                };
                player.MobTypeTaskProgressItems.Add(item);
            }
            else
            {
                item.Current = 0;
                item.Max = 3;
                item.Tier = Math.Max(1, item.Tier);
                item.Category = EBlackthornDailyTaskCategory.tutorial;
            }

            player.MarkMobTypeTaskProgressDirty();
        }

        private static void ProcessTutorialTask(GamePlayer player)
        {
            if (player?.MobTypeTaskProgressItems == null) return;

            const string tutorialTaskType = "training creatures";
            var item = TaskProgressManager.GetTaskCurrentTypeProgressItem(player, tutorialTaskType);
            if (item == null || item.Category != EBlackthornDailyTaskCategory.tutorial) return;

            item.Current++;
            player.Client?.Out?.SendMessage($"Training Task: {item.Current}/{item.Max} eligible creatures", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (item.Current >= item.Max)
            {
                CompleteTier(player, item);
            }

            player.MarkMobTypeTaskProgressDirty();
        }

        private static int GetTaskParticipantCount(GamePlayer killer, GameNPC victim)
        {
            if (killer.Group == null)
            {
                return 1;
            }

            if (victim.XPGainers == null)
            {
                return killer.IsWithinRadius(victim, 3800) ? 1 : 0;
            }

            int participantCount = 0;
            foreach (GamePlayer groupMember in killer.Group.GetPlayersInTheGroup())
            {
                if (groupMember == null) continue;
                if (!groupMember.IsWithinRadius(victim, 3800)) continue;
                if (!victim.XPGainers.ContainsKey(groupMember)) continue;

                participantCount++;
            }

            return Math.Max(1, participantCount);
        }

        private static ConColor GetRequiredConColor(int participantCount)
        {
            if (participantCount >= 5)
            {
                return ConColor.ORANGE;
            }

            if (participantCount >= 2)
            {
                return ConColor.YELLOW;
            }

            return ConColor.BLUE;
        }

        public static string SelectMobTypeTaskToProgress(IList<TaskCurrentTypeProgressItem> progressItems, IEnumerable<string> mobTypes)
        {
            if (mobTypes == null) return null;

            string selectedType = null;
            TaskCurrentTypeProgressItem selectedProgress = null;

            foreach (string mobType in mobTypes)
            {
                if (string.IsNullOrWhiteSpace(mobType)) continue;

                TaskCurrentTypeProgressItem progress = progressItems?
                    .FirstOrDefault(item => string.Equals(item.Type, mobType, StringComparison.OrdinalIgnoreCase));
                int tier = progress?.Tier ?? 1;
                int current = progress?.Current ?? 0;
                int selectedTier = selectedProgress?.Tier ?? 1;
                int selectedCurrent = selectedProgress?.Current ?? 0;

                if (selectedType == null ||
                    tier < selectedTier ||
                    (tier == selectedTier && current > 0 && selectedCurrent == 0))
                {
                    selectedType = mobType;
                    selectedProgress = progress;
                }
            }

            return selectedType;
        }

        public static string GetTargetProgressLabel(GamePlayer player, GameNPC mob)
        {
            if (player?.MobTypeTaskProgressItems == null || mob == null) return null;
            if (!CanPlayerProgressMobTaskFromTarget(player, mob)) return null;

            string mobType = SelectMobTypeTaskToProgress(player.MobTypeTaskProgressItems, mob.BTBodyTypes);
            if (string.IsNullOrWhiteSpace(mobType)) return null;

            TaskCurrentTypeProgressItem progress = TaskProgressManager.GetTaskCurrentTypeProgressItem(player, mobType);
            int current = progress?.Current ?? 0;
            int max = progress?.Max ?? CalculateTargetForTier(progress?.Tier ?? 1);

            return $"{FormatTaskTypeForTarget(mobType)} {current}/{max}";
        }

        private static bool CanPlayerProgressMobTaskFromTarget(GamePlayer player, GameNPC mob)
        {
            ConColor color = (ConColor)GameObject.GetCharacterConLevel(player.LevelToUse, mob.LevelToUse);
            return color >= GetRequiredConColor(1);
        }

        private static string FormatTaskTypeForTarget(string taskType)
        {
            return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(taskType.Trim().ToLowerInvariant());
        }

        public static TaskCurrentTypeProgressItem CreateWorldMobTaskProgressItem(
            string type,
            EBlackthornDailyTaskCategory category,
            int tier = 1)
        {
            return new TaskCurrentTypeProgressItem
            {
                Type = type,
                Current = 0,
                Max = CalculateTargetForTier(tier),
                Tier = tier,
                Category = category
            };
        }

        public static IReadOnlyList<WorldMobTaskDefinition> GetWorldMobTasks(
            bool isDungeon,
            bool isRvR)
        {
            var tasks = new List<WorldMobTaskDefinition>();

            if (isDungeon)
            {
                tasks.Add(new WorldMobTaskDefinition(
                    "dungeon monsters",
                    EBlackthornDailyTaskCategory.dungeon,
                    "Dungeon Task"));
            }

            if (isRvR)
            {
                tasks.Add(new WorldMobTaskDefinition(
                    "monsters in an RvR zone",
                    EBlackthornDailyTaskCategory.rvrzone,
                    "RvR Zone Task"));
            }

            return tasks;
        }

        /// <summary>
        /// Track world-location kills such as dungeon and RvR-zone mobs.
        /// </summary>
        public static void ProcessWorldTask(GamePlayer player, GameNPC victim)
        {
            if (victim?.CurrentZone == null || victim?.CurrentRegion == null) return;

            bool isDungeon = victim.CurrentZone.IsDungeon || victim.CurrentRegion.IsDungeon;
            bool isRvR = victim.CurrentZone.IsRvR || victim.CurrentRegion.IsRvR;
            IReadOnlyList<WorldMobTaskDefinition> tasks = GetWorldMobTasks(isDungeon, isRvR);

            foreach (WorldMobTaskDefinition task in tasks)
            {
                var item = TaskProgressManager.GetTaskCurrentTypeProgressItem(player, task.Type);

                if (item == null)
                {
                    item = CreateWorldMobTaskProgressItem(task.Type, task.Category);
                    player.MobTypeTaskProgressItems.Add(item);
                }

                item.Current++;
                player.Out.SendMessage($"{task.MessagePrefix}: {item.Current}/{item.Max} kills (Tier {item.Tier})", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (item.Current >= item.Max)
                {
                    CompleteTier(player, item);
                }
            }

            player.MarkMobTypeTaskProgressDirty();
        }


        public static void ProcessGroupTask(GamePlayer player, GameNPC victim)
        {
            if (victim?.CurrentZone == null || victim?.CurrentRegion == null) return;
            if (player.Group == null) return;

            var item = TaskProgressManager.GetTaskCurrentTypeProgressItem(player, "monsters whilst in a group");

            if (item == null)
            {
                item = new TaskCurrentTypeProgressItem
                {
                    Type = "monsters whilst in a group",
                    Current = 0,
                    Max = CalculateTargetForTier(1),
                    Tier = 1,
                    Category = EBlackthornDailyTaskCategory.group
                };
                player.MobTypeTaskProgressItems.Add(item);
            }

            item.Current++;
            player.Out.SendMessage($"Slay monsters whilst in a group Task: {item.Current}/{item.Max} kills (Tier {item.Tier})", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (item.Current >= item.Max)
            {
                CompleteTier(player, item);
            }

            player.MarkMobTypeTaskProgressDirty();
        }

        /// <summary>
        /// Track named monster kills
        /// </summary>
        public static void ProcessNamedTask(GamePlayer player, GameNPC victim)
        {
            if (!victim.IsNamed) return;
            
            var item = TaskProgressManager.GetTaskCurrentTypeProgressItem(player, "Named monsters");
            
            if (item == null)
            {
                item = new TaskCurrentTypeProgressItem
                {
                    Type = "Named monsters",
                    Current = 0,
                    Max = CalculateTargetForTier(1),
                    Tier = 1,
                    Category = EBlackthornDailyTaskCategory.nameds
                };
                player.MobTypeTaskProgressItems.Add(item);
            }
            
            item.Current++;
            player.Out.SendMessage($"Named Monster Task: {item.Current}/{item.Max} kills (Tier {item.Tier})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            if (item.Current >= item.Max)
            {
                CompleteTier(player, item);
            }

            player.MarkMobTypeTaskProgressDirty();
        }

        /// <summary>
        /// Track RvR player kills
        /// </summary>
        public static void ProcessRvRTask(GamePlayer killer, GamePlayer victim)
        {
            if (killer == null || victim == null) return;
            if (killer.Realm == victim.Realm) return; // No credit for same realm
            
            var item = TaskProgressManager.GetTaskCurrentTypeProgressItem(killer, "enemy players");
            
            if (item == null)
            {
                item = new TaskCurrentTypeProgressItem
                {
                    Type = "enemy players",
                    Current = 0,
                    Max = CalculateTargetForTier(1),
                    Tier = 1,
                    Category = EBlackthornDailyTaskCategory.playerkills
                };
                killer.MobTypeTaskProgressItems.Add(item);
            }
            
            item.Current++;
            killer.Out.SendMessage($"RvR Task: {item.Current}/{item.Max} kills (Tier {item.Tier})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            if (item.Current >= item.Max)
            {
                CompleteTier(killer, item);
            }

            killer.MarkMobTypeTaskProgressDirty();
        }

        /// <summary>
        /// Track guard kills
        /// </summary>
        public static void ProcessGuardTask(GamePlayer player, GameNPC victim)
        {
            if (!(victim is GameGuard) && !(victim is GameKeepGuard)) return;
            
            var item = TaskProgressManager.GetTaskCurrentTypeProgressItem(player, "guard kills");
            
            if (item == null)
            {
                item = new TaskCurrentTypeProgressItem
                {
                    Type = "guard kills",
                    Current = 0,
                    Max = CalculateTargetForTier(1),
                    Tier = 1,
                    Category = EBlackthornDailyTaskCategory.guards
                };
                player.MobTypeTaskProgressItems.Add(item);
            }
            
            item.Current++;
            player.Out.SendMessage($"Guard Task: {item.Current}/{item.Max} kills (Tier {item.Tier})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            if (item.Current >= item.Max)
            {
                CompleteTier(player, item);
            }

            player.MarkMobTypeTaskProgressDirty();
        }

        /// <summary>
        /// Process task progress for a specific mob type
        /// </summary>
        private static void ProcessTaskProgress(GamePlayer player, string mobType)
        {
            var item = TaskProgressManager.GetTaskCurrentTypeProgressItem(player, mobType);

            if (item == null)
            {
                // Initialize new task
                item = new TaskCurrentTypeProgressItem
                {
                    Type = mobType,
                    Current = 0,
                    Max = CalculateTargetForTier(1),
                    Tier = 1,
                    Category =  EBlackthornDailyTaskCategory.mobtype
                };
                player.MobTypeTaskProgressItems.Add(item);
            }

            // Increment progress
            item.Current++;
            player.Out.SendMessage($"Task: Slay {item.Current}/{item.Max} {mobType}s (Tier {item.Tier})", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            // Check if tier is complete
            if (item.Current >= item.Max)
            {
                CompleteTier(player, item);
            }

            player.MarkMobTypeTaskProgressDirty();
        }

        /// <summary>
        /// Complete a tier and advance to the next
        /// </summary>
        private static void CompleteTier(GamePlayer player, TaskCurrentTypeProgressItem item)
        {
            int completedTier = item.Tier;

            // Award XP (reduced to 50% of original)
            long xpReward = (long)(GameServer.ServerRules.GetExperienceForLiving(player.Level) * 7.5);
            player.GainExperience(eXPSource.BtTask, xpReward);

            // Increment tier
            item.Tier++;
            item.Current = 0;
            item.Max = CalculateTargetForTier(item.Tier);

            if (player is BTPlayer btPlayer)
            {
                btPlayer.OnDoAction(EPlayerAction.BtTaskCompleted, new BtTaskEventArgs(item.Type, item.Category, completedTier, 1));
            }

            // Notify player
            player.Out.SendMessage($"Tier {item.Tier - 1} completed! Now on Tier {item.Tier} - Kill {item.Max} {item.Type} mobs.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

        }

        /// <summary>
        /// Calculate the target based on the tier
        /// Tier 1: 10, Tier 2: 20, Tier 3: 40, etc. (each tier doubles)
        /// </summary>
        public static int CalculateTargetForTier(int tier)
        {
            if (tier <= 1) return 10;

            double target = 10.0;
            for (int i = 1; i < tier; i++)
            {
                if (target > 500) continue;
                target *= 2;
            }

            return (int)Math.Ceiling(target);
        }

    }
}
