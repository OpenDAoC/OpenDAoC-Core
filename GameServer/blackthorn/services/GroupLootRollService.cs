using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.Events;
using DOL.GS.Services;
using DOL.GS.PacketHandler;
using Newtonsoft.Json;
using static DOL.GS.GameObject;

namespace DOL.GS
{
    public static class GroupLootRollService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public const int MinimumUtility = 60;
        public const int DecisionSeconds = 60;
        public const int PityBonusPerPoint = 10;

        // Raid roll quota: how many rolls a character may make per window. The window length is not a
        // constant - it tracks the group/battlegroup's loot roll timer, so changing /lootroll timer
        // changes the quota period with it.
        public const int RollsPerCooldownWindow = 2;
        public const int MinRollsPerCooldownWindow = 1;
        public const int MaxRollsPerCooldownWindow = 20;

        public static int ClampMaxRolls(int maxRolls) => Math.Clamp(maxRolls, MinRollsPerCooldownWindow, MaxRollsPerCooldownWindow);

        // Minimum item utility a Raid drop must have before it is rolled for. MinimumUtility is the default;
        // a leader can raise or lower it per group/battlegroup within these bounds. NeedGreed ignores utility.
        public const int MinLootRollUtility = 0;
        public const int MaxLootRollUtility = 1000;
        public static int ClampLootRollUtility(int utility) => Math.Clamp(utility, MinLootRollUtility, MaxLootRollUtility);

        // Default minimum mob level for a drop to be rolled for, per mode. A group/battlegroup leader can
        // override this with /lootroll level; clearing the override restores the mode's default.
        public const int RaidDefaultMinimumLevel = 70;
        public const int NeedGreedDefaultMinimumLevel = 0;
        public const int MaxMinimumLevel = 100;

        // The roll timer can be set per group/battlegroup but never below DecisionSeconds (the default/minimum)
        // and never above how long the item would have survived on the ground (WORLD_ITEM_DECAY_TIME), so a
        // held item is never withheld from the group for longer than a normal drop would have lasted.
        public static int MaxDecisionSeconds => Math.Max(DecisionSeconds, (int) (ServerProperties.Properties.WORLD_ITEM_DECAY_TIME / 1000));

        public static int ClampDecisionSeconds(int seconds) => Math.Clamp(seconds, DecisionSeconds, MaxDecisionSeconds);

        private static readonly object Sync = new();
        private static readonly object RollQuotaSync = new();
        // Guards the per-scope held-drop lists (Group/BattleGroup.PausedLootRolls) while loot rolls are paused.
        private static readonly object PausedSync = new();
        private static readonly Dictionary<string, LootRollSession> Sessions = new();
        private static readonly Dictionary<string, string> WorldItemSessionIds = new();

        public static bool TryStartTestRoll(GamePlayer source, WorldInventoryItem worldItem, IEnumerable<GamePlayer> eligiblePlayers, string sourceName)
        {
            return TryStartGroupRoll(worldItem, eligiblePlayers, sourceName, GetEffectiveMode(source), GetEffectiveTimerSeconds(source), GetEffectiveMaxRolls(source), GetEffectiveMinUtility(source));
        }

        /// <summary>
        /// Production entry point for the mob loot-drop path. A group/battlegroup set to NeedGreed rolls for
        /// every non-trash drop it earns; one set to Treasurer never rolls at all. Otherwise a Raid roll is
        /// started among everyone who earned the drop when the mob meets the owner's minimum level OR the item
        /// meets the owner's minimum utility. NeedGreed instead requires only the mob's minimum level.
        /// <paramref name="contributors"/> is the set of players who earned kill credit and were in range of
        /// the mob, so members who were absent or idle never end up in a roll.
        /// Returns false when no roll was started, leaving the item to normal auto-pickup.
        /// </summary>
        public static bool TryStartDropRoll(WorldInventoryItem worldItem, SortedSet<IGameStaticItemOwner.ItemOwnerTotalDamagePair> itemOwners, string sourceName, int mobLevel, ICollection<GamePlayer> contributors)
        {
            if (worldItem?.Item == null || itemOwners == null || contributors == null || contributors.Count == 0)
                return false;

            bool hasOwner = TryResolveRollOwner(itemOwners, out RollOwnerSettings owner);
            LootRollMode mode = hasOwner ? owner.Mode : LootRollMode.Raid;

            // Treasurer turns loot rolling off entirely, including on qualifying raid mobs. The drop falls
            // through to the battlegroup treasurer if one is set, otherwise to normal autosplit.
            if (mode == LootRollMode.Treasurer)
                return false;

            bool meetsLevel = mobLevel >= (hasOwner ? owner.MinimumLevel : GetDefaultMinimumLevel(mode));

            // NeedGreed groups roll on every non-trash drop they earn (gated only by mob level), but only the
            // members who actually earned it - a member out of range or contributing nothing is not part of the roll.
            if (hasOwner && mode == LootRollMode.NeedGreed)
            {
                if (!meetsLevel)
                    return false;

                return TryStartGroupRoll(worldItem, FilterToContributors(owner.Players, contributors), sourceName, LootRollMode.NeedGreed, owner.TimerSeconds, owner.MaxRolls, owner.MinUtility);
            }

            // Raid rolls when the drop comes from a high enough mob OR carries enough utility. When the mob
            // clears the level bar we waive the utility requirement (pass 0); otherwise TryStartGroupRoll's
            // utility gate must carry it.
            int minUtility = hasOwner ? owner.MinUtility : MinimumUtility;

            return TryStartGroupRoll(
                worldItem,
                contributors,
                sourceName,
                LootRollMode.Raid,
                hasOwner ? owner.TimerSeconds : DecisionSeconds,
                hasOwner ? owner.MaxRolls : RollsPerCooldownWindow,
                meetsLevel ? minUtility : 999, // Change to meetsLevel ? MinLootRollUtility : minUtility if we want an OR instead of an AND
                pausableScope: hasOwner ? owner.Scope : null);
        }

        // Minimum mob level a drop must come from before it is rolled for. Raid is meant for high-level
        // raid targets; NeedGreed applies to everything unless a leader narrows it.
        public static int GetDefaultMinimumLevel(LootRollMode mode)
        {
            return mode == LootRollMode.Raid ? RaidDefaultMinimumLevel : NeedGreedDefaultMinimumLevel;
        }

        public static int GetEffectiveMinimumLevel(GamePlayer player)
        {
            LootRollMode mode = GetEffectiveMode(player);

            if (player != null)
            {
                BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                if (battleGroup != null)
                    return battleGroup.LootRollMobMinimumLevel ?? GetDefaultMinimumLevel(mode);

                if (player.Group != null)
                    return player.Group.LootRollMobMinimumLevel ?? GetDefaultMinimumLevel(mode);
            }

            return GetDefaultMinimumLevel(mode);
        }

        // The raw minimum-level override for the player's scope (battlegroup over group), or null when the
        // level follows the mode default. Unlike GetEffectiveMinimumLevel this does not resolve the default.
        public static int? GetMinimumLevelOverride(GamePlayer player)
        {
            if (player == null)
                return null;

            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (battleGroup != null)
                return battleGroup.LootRollMobMinimumLevel;

            if (player.Group != null)
                return player.Group.LootRollMobMinimumLevel;

            return null;
        }

        /// <summary>
        /// One-line description of the loot mode in effect for a player, honouring battlegroup-over-group precedence.
        /// </summary>
        public static string FormatLootModeLine(GamePlayer player)
        {
            BattleGroup battleGroup = player?.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (battleGroup != null)
                return FormatLootModeLine(battleGroup);

            if (player?.Group != null)
                return FormatLootModeLine(player.Group);

            return FormatLootModeLine(LootRollMode.Raid, GetDefaultMinimumLevel(LootRollMode.Raid), null);
        }

        public static string FormatLootModeLine(BattleGroup battleGroup)
        {
            LootRollMode mode = battleGroup.LootRollMode;
            return FormatLootModeLine(mode, battleGroup.LootRollMobMinimumLevel ?? GetDefaultMinimumLevel(mode), battleGroup.GetBGTreasurer(), battleGroup.GetBGLootLevelThreshold());
        }

        public static string FormatLootModeLine(Group group)
        {
            // Groups have no treasurer of their own, so Treasurer mode reports None and falls back to autosplit.
            LootRollMode mode = group.LootRollMode;
            return FormatLootModeLine(mode, group.LootRollMobMinimumLevel ?? GetDefaultMinimumLevel(mode), null);
        }

        private static string FormatLootModeLine(LootRollMode mode, int mobMinimumLevel, GamePlayer treasurer, int lootMinimumLevel = 0)
        {
            return mode switch
            {
                LootRollMode.Treasurer => $"Loot Mode: Treasurer: {(treasurer != null ? treasurer.Name : "None")} - Loot Min Level: {lootMinimumLevel}",
                LootRollMode.NeedGreed => $"Loot Mode: Need Greed, Mob Level: {mobMinimumLevel}",
                _ => $"Loot Mode: Raid, Mob Level: {mobMinimumLevel}"
            };
        }

        // The highest-priority owner of the drop decides the mode, timer and minimum level, mirroring how the
        // item would otherwise be distributed. Battlegroups always outrank their member groups, so this
        // naturally enforces "battlegroup settings win over group settings".
        private static bool TryResolveRollOwner(SortedSet<IGameStaticItemOwner.ItemOwnerTotalDamagePair> itemOwners, out RollOwnerSettings owner)
        {
            owner = default;

            foreach (IGameStaticItemOwner.ItemOwnerTotalDamagePair pair in itemOwners)
            {
                switch (pair.Owner)
                {
                    case BattleGroup battleGroup:
                        owner = new RollOwnerSettings(
                            battleGroup.LootRollMode,
                            GetEligibleBattleGroupPlayers(battleGroup),
                            ClampDecisionSeconds(battleGroup.LootRollTimerSeconds),
                            battleGroup.LootRollMobMinimumLevel ?? GetDefaultMinimumLevel(battleGroup.LootRollMode),
                            ClampMaxRolls(battleGroup.LootRollMaxRolls),
                            ClampLootRollUtility(battleGroup.LootRollMinUtility),
                            battleGroup);
                        return true;
                    case Group group:
                        owner = new RollOwnerSettings(
                            group.LootRollMode,
                            group.GetPlayersInTheGroup(),
                            ClampDecisionSeconds(group.LootRollTimerSeconds),
                            group.LootRollMobMinimumLevel ?? GetDefaultMinimumLevel(group.LootRollMode),
                            ClampMaxRolls(group.LootRollMaxRolls),
                            ClampLootRollUtility(group.LootRollMinUtility),
                            group);
                        return true;
                    default:
                        // A solo player outdamaged every group.
                        return false;
                }
            }

            return false;
        }

        private readonly struct RollOwnerSettings
        {
            public RollOwnerSettings(LootRollMode mode, IEnumerable<GamePlayer> players, int timerSeconds, int minimumLevel, int maxRolls, int minUtility, object scope)
            {
                Mode = mode;
                Players = players;
                TimerSeconds = timerSeconds;
                MinimumLevel = minimumLevel;
                MaxRolls = maxRolls;
                MinUtility = minUtility;
                Scope = scope;
            }

            public LootRollMode Mode { get; }
            public IEnumerable<GamePlayer> Players { get; }
            public int TimerSeconds { get; }
            public int MinimumLevel { get; }
            public int MaxRolls { get; }
            public int MinUtility { get; }

            // The owning group/battlegroup, so the drop path can hold a drop on that scope when its loot rolls are paused.
            public object Scope { get; }
        }

        // Keeps only the owning group/battlegroup members who earned kill credit within range of the mob.
        // 'contributors' is a dictionary key collection, so Contains is O(1).
        private static List<GamePlayer> FilterToContributors(IEnumerable<GamePlayer> players, ICollection<GamePlayer> contributors)
        {
            List<GamePlayer> eligiblePlayers = new();
            if (players == null)
                return eligiblePlayers;

            foreach (GamePlayer player in players)
            {
                if (contributors.Contains(player))
                    eligiblePlayers.Add(player);
            }

            return eligiblePlayers;
        }

        private static List<GamePlayer> GetEligibleBattleGroupPlayers(BattleGroup battleGroup)
        {
            List<GamePlayer> players = new();
            foreach (GamePlayer member in battleGroup.Members.Keys)
            {
                if (member is { ObjectState: eObjectState.Active })
                    players.Add(member);
            }

            return players;
        }

        private static bool TryStartGroupRoll(WorldInventoryItem worldItem, IEnumerable<GamePlayer> eligiblePlayers, string sourceName, LootRollMode mode, int timerSeconds, int maxRolls, int minUtility, object pausableScope = null)
        {
            if (worldItem?.Item == null || worldItem.IsPlayerDiscarded)
                return false;

            // Treasurer never rolls; the drop follows the normal treasurer/autosplit rules.
            if (mode == LootRollMode.Treasurer)
                return false;

            // Salvage/material "trashloot" is never rolled for; it falls through to normal autosplit/ground.
            if (TrashlootLootGen.IsTrashloot(worldItem.Item))
                return false;

            // Raid rolls keep the minimum-utility gate; the drop path passes 0 here when the mob already cleared
            // the level bar, so a high-level drop still rolls even below this utility. NeedGreed ignores utility.
            if (mode == LootRollMode.Raid && GetUtility(worldItem.Item) < minUtility)
                return false;

            List<BTPlayer> players = new();
            HashSet<string> seenCharacterIds = new(StringComparer.OrdinalIgnoreCase);
            if (eligiblePlayers != null)
            {
                foreach (GamePlayer eligiblePlayer in eligiblePlayers)
                {
                    if (eligiblePlayer is not BTPlayer player ||
                        player.ObjectState is not eObjectState.Active ||
                        player.Client?.Account == null)
                    {
                        continue;
                    }

                    string characterId = GetCharacterId(player);
                    if (seenCharacterIds.Add(characterId))
                    {
                        players.Add(player);
                    }
                }
            }

            if (players.Count <= 1)
                return false;

            string worldItemId = GetWorldItemId(worldItem);
            lock (Sync)
            {
                if (WorldItemSessionIds.ContainsKey(worldItemId))
                    return true;
            }

            int decisionSeconds = ClampDecisionSeconds(timerSeconds);

            // Raid rolls can be paused by the owning group/battlegroup leader. When paused, a drop that would
            // otherwise start a roll is taken off the ground and held on the scope until the leader resumes.
            if (mode == LootRollMode.Raid && pausableScope != null && IsScopePaused(pausableScope))
            {
                HoldPausedDrop(pausableScope, worldItem, players, sourceName, decisionSeconds, maxRolls, minUtility);
                return true;
            }

            LootRollSession session = new(Guid.NewGuid().ToString("N"), worldItemId, worldItem, sourceName, players, mode, decisionSeconds, ClampMaxRolls(maxRolls));
            lock (Sync)
            {
                session.Number = NextFreeRollNumber();
                Sessions[session.RollId] = session;
                WorldItemSessionIds[worldItemId] = session.RollId;
            }

            // The contested item is held out of the world for the whole roll. Left on the ground anyone could
            // pick the bag up manually while the roll was still open and the roll would then hand a second copy
            // to the winner. Owners are still recorded (AddOwner de-duplicates) so the item can be grounded for
            // them if the roll ends without delivering it.
            foreach (BTPlayer participant in players)
                worldItem.AddOwner(participant);

            if (worldItem.ObjectState is eObjectState.Active)
                worldItem.RemoveFromWorld();

            BroadcastOpen(session);
            foreach (BTPlayer participant in players)
                DOL.GS.Tips.TipTriggers.OnLootRollStarted(participant);

            string howToRoll = mode == LootRollMode.NeedGreed
                ? $"Use /lootroll need {session.Number}, /lootroll greed {session.Number}, or /lootroll pass {session.Number} if the BTUI window is unavailable."
                : $"Use /lootroll roll {session.Number} or /lootroll pass {session.Number} if the BTUI window is unavailable.";
            SendGroupMessage(players, $"Loot roll started for {worldItem.Item.GetName(1, true)}. You have {decisionSeconds} seconds to decide. {howToRoll}");
            _ = ResolveAfterDelay(session.RollId, decisionSeconds);
            return true;
        }

        public static LootRollMode GetEffectiveMode(GamePlayer player)
        {
            if (player == null)
                return LootRollMode.Raid;

            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (battleGroup != null)
                return battleGroup.LootRollMode;

            if (player.Group != null)
                return player.Group.LootRollMode;

            return LootRollMode.Raid;
        }

        /// <summary>
        /// True while any unresolved roll involves a member of the player's group/battlegroup. Used to stop
        /// settings that define a roll's timing from being changed out from under a roll already in flight.
        /// </summary>
        public static bool HasPendingRoll(GamePlayer player)
        {
            if (player == null)
                return false;

            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            Group group = player.Group;
            if (battleGroup == null && group == null)
                return false;

            lock (Sync)
            {
                foreach (LootRollSession session in Sessions.Values)
                {
                    if (session.Resolved)
                        continue;

                    foreach (LootRollParticipant participant in session.Players.Values)
                    {
                        BTPlayer participantPlayer = participant.Player;
                        if (participantPlayer == null)
                            continue;

                        if (battleGroup != null)
                        {
                            if (battleGroup.IsInTheBattleGroup(participantPlayer))
                                return true;
                        }
                        else if (group.IsInTheGroup(participantPlayer))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        public static int GetEffectiveTimerSeconds(GamePlayer player)
        {
            if (player == null)
                return DecisionSeconds;

            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (battleGroup != null)
                return ClampDecisionSeconds(battleGroup.LootRollTimerSeconds);

            if (player.Group != null)
                return ClampDecisionSeconds(player.Group.LootRollTimerSeconds);

            return DecisionSeconds;
        }

        public static int GetEffectiveMaxRolls(GamePlayer player)
        {
            if (player == null)
                return RollsPerCooldownWindow;

            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (battleGroup != null)
                return ClampMaxRolls(battleGroup.LootRollMaxRolls);

            if (player.Group != null)
                return ClampMaxRolls(player.Group.LootRollMaxRolls);

            return RollsPerCooldownWindow;
        }

        public static int GetEffectiveMinUtility(GamePlayer player)
        {
            if (player == null)
                return MinimumUtility;

            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (battleGroup != null)
                return ClampLootRollUtility(battleGroup.LootRollMinUtility);

            if (player.Group != null)
                return ClampLootRollUtility(player.Group.LootRollMinUtility);

            return MinimumUtility;
        }

        public static bool TryParseMode(string value, out LootRollMode mode)
        {
            switch (value?.ToLowerInvariant())
            {
                case "raid":
                    mode = LootRollMode.Raid;
                    return true;
                case "needgreed":
                case "need-greed":
                case "ng":
                    mode = LootRollMode.NeedGreed;
                    return true;
                case "treasurer":
                case "tres":
                    mode = LootRollMode.Treasurer;
                    return true;
                default:
                    mode = LootRollMode.Raid;
                    return false;
            }
        }

        public static bool IsInBattleGroup(BTPlayer player)
        {
            return player?.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY) != null;
        }

        // True when the player leads whichever scope owns their loot roll settings (battlegroup over group).
        public static bool IsSettingsLeader(BTPlayer player)
        {
            if (player == null)
                return false;

            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (battleGroup != null)
                return battleGroup.IsBGLeader(player);

            return player.Group != null && player.Group.Leader == player;
        }

        // Each roll keeps the mode it started with (LootRollSession.Mode), so the mode can change while rolls
        // are in flight: they finish under their old rules and only new drops use the new mode. Blocking the
        // change on pending rolls made Need/Greed impossible to leave while farming, since almost every drop
        // starts a Need/Greed roll.
        public static bool TrySetMode(BTPlayer player, LootRollMode mode, out string error)
        {
            if (!TryResolveSettingsLeader(player, "loot roll mode", out BattleGroup battleGroup, out Group group, out error))
                return false;

            // Nothing to change, so skip the member broadcast.
            if (mode == (battleGroup != null ? battleGroup.LootRollMode : group.LootRollMode))
                return true;

            // Held drops are Raid rolls; resume them before switching modes so the held loot isn't left behind.
            if (IsScopePaused((object) battleGroup ?? group))
            {
                error = "You cannot change the loot roll mode while loot rolls are paused. Resume loot rolls first.";
                return false;
            }

            string openRollsNote = HasPendingRoll(player) ? " Loot rolls already open finish under the old mode." : string.Empty;

            if (battleGroup != null)
            {
                battleGroup.LootRollMode = mode;
                battleGroup.SendMessageToBattleGroupMembers($"{player.Name} set the loot roll mode to {(mode == LootRollMode.Treasurer ? "Treasurer/Autosplit" : mode)}.{openRollsNote}", eChatType.CT_BattleGroup, eChatLoc.CL_ChatWindow);
            }
            else
            {
                group.LootRollMode = mode;
                group.SendMessageToGroupMembers($"{player.Name} set the loot roll mode to {(mode == LootRollMode.Treasurer ? "Autosplit" : mode)}.{openRollsNote}", eChatType.CT_Group, eChatLoc.CL_ChatWindow);
            }

            return true;
        }

        // The timer also defines the quota window, so leave it alone until rolls in flight finish.
        public static bool TrySetTimerSeconds(BTPlayer player, int seconds, out string error)
        {
            if (seconds < DecisionSeconds || seconds > MaxDecisionSeconds)
            {
                error = $"Choose a loot roll timer between {DecisionSeconds} and {MaxDecisionSeconds} seconds.";
                return false;
            }

            if (!TryResolveSettingsLeader(player, "loot roll timer", out BattleGroup battleGroup, out Group group, out error))
                return false;

            if (seconds == (battleGroup != null ? battleGroup.LootRollTimerSeconds : group.LootRollTimerSeconds))
                return true;

            if (HasPendingRoll(player))
            {
                error = "You cannot change the loot roll timer while a loot roll is pending. Wait for it to finish.";
                return false;
            }

            if (battleGroup != null)
            {
                battleGroup.LootRollTimerSeconds = seconds;
                battleGroup.SendMessageToBattleGroupMembers($"{player.Name} set the loot roll timer to {seconds} seconds.", eChatType.CT_BattleGroup, eChatLoc.CL_ChatWindow);
            }
            else
            {
                group.LootRollTimerSeconds = seconds;
                group.SendMessageToGroupMembers($"{player.Name} set the loot roll timer to {seconds} seconds.", eChatType.CT_Group, eChatLoc.CL_ChatWindow);
            }

            return true;
        }

        // A null level clears the override so the level follows whichever mode is active.
        public static bool TrySetMinimumLevel(BTPlayer player, int? level, out string error)
        {
            if (level.HasValue && (level.Value < 0 || level.Value > MaxMinimumLevel))
            {
                error = $"Choose a minimum mob level between 0 and {MaxMinimumLevel}, or 'default'.";
                return false;
            }

            if (!TryResolveSettingsLeader(player, "mob loot roll level", out BattleGroup battleGroup, out Group group, out error))
                return false;

            // Nullable comparison, so clearing an already-cleared override is also a no-op.
            if (level == (battleGroup != null ? battleGroup.LootRollMobMinimumLevel : group.LootRollMobMinimumLevel))
                return true;

            bool clearOverride = !level.HasValue;
            if (battleGroup != null)
            {
                battleGroup.LootRollMobMinimumLevel = level;
                battleGroup.SendMessageToBattleGroupMembers(BuildLevelChangedMessage(player, battleGroup.LootRollMode, clearOverride, level ?? 0), eChatType.CT_BattleGroup, eChatLoc.CL_ChatWindow);
            }
            else
            {
                group.LootRollMobMinimumLevel = level;
                group.SendMessageToGroupMembers(BuildLevelChangedMessage(player, group.LootRollMode, clearOverride, level ?? 0), eChatType.CT_Group, eChatLoc.CL_ChatWindow);
            }

            return true;
        }

        // Part of the quota alongside the timer, so leave it alone until rolls in flight finish.
        public static bool TrySetMaxRolls(BTPlayer player, int maxRolls, out string error)
        {
            if (maxRolls < MinRollsPerCooldownWindow || maxRolls > MaxRollsPerCooldownWindow)
            {
                error = $"Choose a max roll count between {MinRollsPerCooldownWindow} and {MaxRollsPerCooldownWindow}.";
                return false;
            }

            if (!TryResolveSettingsLeader(player, "max rolls", out BattleGroup battleGroup, out Group group, out error))
                return false;

            if (maxRolls == (battleGroup != null ? battleGroup.LootRollMaxRolls : group.LootRollMaxRolls))
                return true;

            if (HasPendingRoll(player))
            {
                error = "You cannot change the max rolls while a loot roll is pending. Wait for it to finish.";
                return false;
            }

            if (battleGroup != null)
            {
                battleGroup.LootRollMaxRolls = maxRolls;
                battleGroup.SendMessageToBattleGroupMembers($"{player.Name} set the max loot rolls per quota window to {maxRolls}.", eChatType.CT_BattleGroup, eChatLoc.CL_ChatWindow);
            }
            else
            {
                group.LootRollMaxRolls = maxRolls;
                group.SendMessageToGroupMembers($"{player.Name} set the max loot rolls per quota window to {maxRolls}.", eChatType.CT_Group, eChatLoc.CL_ChatWindow);
            }

            return true;
        }

        // Only gates which Raid drops start a roll, so like the level it does not disturb rolls in flight.
        public static bool TrySetMinUtility(BTPlayer player, int utility, out string error)
        {
            if (utility < MinLootRollUtility || utility > MaxLootRollUtility)
            {
                error = $"Choose a minimum roll utility between {MinLootRollUtility} and {MaxLootRollUtility}.";
                return false;
            }

            if (!TryResolveSettingsLeader(player, "minimum roll utility", out BattleGroup battleGroup, out Group group, out error))
                return false;

            if (utility == (battleGroup != null ? battleGroup.LootRollMinUtility : group.LootRollMinUtility))
                return true;

            if (battleGroup != null)
            {
                battleGroup.LootRollMinUtility = utility;
                battleGroup.SendMessageToBattleGroupMembers($"{player.Name} set the minimum item utility for Raid loot rolls to {utility}.", eChatType.CT_BattleGroup, eChatLoc.CL_ChatWindow);
            }
            else
            {
                group.LootRollMinUtility = utility;
                group.SendMessageToGroupMembers($"{player.Name} set the minimum item utility for Raid loot rolls to {utility}.", eChatType.CT_Group, eChatLoc.CL_ChatWindow);
            }

            return true;
        }

        // Resolves the scope that owns the player's loot roll settings (battlegroup over group) and confirms
        // the player leads it, mirroring the checks in the /lootroll command handlers.
        private static bool TryResolveSettingsLeader(BTPlayer player, string settingName, out BattleGroup battleGroup, out Group group, out string error)
        {
            battleGroup = player?.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            group = null;
            error = null;

            if (battleGroup != null)
            {
                if (!battleGroup.IsBGLeader(player))
                {
                    error = $"Only the battlegroup leader can change the {settingName}.";
                    return false;
                }

                return true;
            }

            group = player?.Group;
            if (group != null)
            {
                if (group.Leader != player)
                {
                    error = $"Only the group leader can change the {settingName}.";
                    return false;
                }

                return true;
            }

            error = $"You must be in a group or battlegroup to set the {settingName}.";
            return false;
        }

        // Pauses Raid loot rolls for the leader's scope. While paused, qualifying Raid drops are held on the
        // scope instead of dropping/rolling, and are released when the leader resumes. Rejected mid-roll.
        public static bool TryPauseLootRolls(BTPlayer player, out string error)
        {
            if (!TryResolveSettingsLeader(player, "loot roll pause", out BattleGroup battleGroup, out Group group, out error))
                return false;

            LootRollMode mode = battleGroup != null ? battleGroup.LootRollMode : group.LootRollMode;
            if (mode != LootRollMode.Raid)
            {
                error = "Loot rolls can only be paused in Raid mode.";
                return false;
            }

            object scope = (object) battleGroup ?? group;
            if (IsScopePaused(scope))
                return true;

            // "Actively being rolled on" - refuse to pause while any roll for these members is still open.
            if (HasPendingRoll(player))
            {
                error = "You cannot pause loot rolls while a loot roll is in progress. Wait for it to finish.";
                return false;
            }

            SetScopePaused(scope, true);
            if (battleGroup != null)
                battleGroup.SendMessageToBattleGroupMembers($"{player.Name} paused loot rolls. Raid drops will be held until loot rolls are resumed.", eChatType.CT_BattleGroup, eChatLoc.CL_ChatWindow);
            else
                group.SendMessageToGroupMembers($"{player.Name} paused loot rolls. Raid drops will be held until loot rolls are resumed.", eChatType.CT_Group, eChatLoc.CL_ChatWindow);

            BroadcastScopeState(scope);
            return true;
        }

        // Resumes loot rolls for the leader's scope and releases every held drop into its own roll.
        public static bool TryResumeLootRolls(BTPlayer player, out string error)
        {
            if (!TryResolveSettingsLeader(player, "loot roll pause", out BattleGroup battleGroup, out Group group, out error))
                return false;

            object scope = (object) battleGroup ?? group;
            bool wasPaused = IsScopePaused(scope);
            SetScopePaused(scope, false);
            int released = ReleasePausedDrops(scope);

            // Released drops broadcast their own roll windows, but members with no roll of their own still need
            // the cleared isPaused/pausedCount.
            BroadcastScopeState(scope);

            if (!wasPaused && released == 0)
                return true;

            string message = released > 0
                ? $"{player.Name} resumed loot rolls. {released} held item(s) released for rolling."
                : $"{player.Name} resumed loot rolls.";

            if (battleGroup != null)
                battleGroup.SendMessageToBattleGroupMembers(message, eChatType.CT_BattleGroup, eChatLoc.CL_ChatWindow);
            else
                group.SendMessageToGroupMembers(message, eChatType.CT_Group, eChatLoc.CL_ChatWindow);

            return true;
        }

        private static bool IsScopePaused(object scope)
        {
            return scope switch
            {
                BattleGroup battleGroup => battleGroup.LootRollPaused,
                Group group => group.LootRollPaused,
                _ => false
            };
        }

        private static void SetScopePaused(object scope, bool paused)
        {
            switch (scope)
            {
                case BattleGroup battleGroup:
                    battleGroup.LootRollPaused = paused;
                    break;
                case Group group:
                    group.LootRollPaused = paused;
                    break;
            }
        }

        private static List<PausedLootRoll> GetPausedList(object scope)
        {
            return scope switch
            {
                BattleGroup battleGroup => battleGroup.PausedLootRolls,
                Group group => group.PausedLootRolls,
                _ => null
            };
        }

        // Takes a would-be Raid roll off the ground and stores it on the owning scope until the leader resumes.
        private static void HoldPausedDrop(object scope, WorldInventoryItem worldItem, List<BTPlayer> players, string sourceName, int decisionSeconds, int maxRolls, int minUtility)
        {
            List<PausedLootRoll> list = GetPausedList(scope);
            if (list == null)
                return;

            List<GamePlayer> eligiblePlayers = new(players.Count);
            foreach (BTPlayer player in players)
                eligiblePlayers.Add(player);

            PausedLootRoll held = new()
            {
                WorldItem = worldItem,
                EligiblePlayers = eligiblePlayers,
                SourceName = sourceName,
                TimerSeconds = decisionSeconds,
                MaxRolls = maxRolls,
                MinUtility = minUtility,
            };

            lock (PausedSync)
                list.Add(held);

            // Keep it out of the world (and off the ground) while it is held.
            if (worldItem.ObjectState is eObjectState.Active)
                worldItem.RemoveFromWorld();

            SendGroupMessage(players, $"{worldItem.Item.GetName(1, true)} was held because loot rolls are paused.");

            // Push fresh window state so the UI's pausedCount reflects the newly held drop.
            BroadcastScopeState(scope);
        }

        // Pushes current window state (settings, isPaused, pausedCount) to every member of the scope, so a
        // change with no active roll session of its own - pausing, resuming, or holding a drop - still reaches
        // the UI.
        private static void BroadcastScopeState(object scope)
        {
            IEnumerable<GamePlayer> members = scope switch
            {
                BattleGroup battleGroup => GetEligibleBattleGroupPlayers(battleGroup),
                Group group => group.GetPlayersInTheGroup(),
                _ => null
            };

            if (members == null)
                return;

            foreach (GamePlayer member in members)
            {
                if (member is BTPlayer player)
                    SendUpdate(player, BuildWindowStateForPlayer(player));
            }
        }

        // Releases every held drop for the scope into its own roll. A drop that can no longer start a roll
        // (e.g. too few eligible members remain) is put back on the ground so the loot is not lost.
        private static int ReleasePausedDrops(object scope)
        {
            List<PausedLootRoll> list = GetPausedList(scope);
            if (list == null)
                return 0;

            List<PausedLootRoll> drops;
            lock (PausedSync)
            {
                if (list.Count == 0)
                    return 0;

                drops = new List<PausedLootRoll>(list);
                list.Clear();
            }

            foreach (PausedLootRoll drop in drops)
            {
                WorldInventoryItem worldItem = drop.WorldItem;
                if (worldItem?.Item == null)
                    continue;

                bool started = TryStartGroupRoll(worldItem, drop.EligiblePlayers, drop.SourceName, LootRollMode.Raid, drop.TimerSeconds, drop.MaxRolls, drop.MinUtility);
                if (!started)
                    ReturnHeldDropToGround(drop);
            }

            return drops.Count;
        }

        // Grounds any drops still held on a scope (used when the group/battlegroup disbands) so the loot is not
        // lost. The held items are dropped at the current leader's feet rather than the original mob location,
        // so whichever of the last two members disbands, the loot lands on the leader.
        public static void ReleaseHeldDropsToGround(object scope)
        {
            List<PausedLootRoll> list = GetPausedList(scope);
            if (list == null)
                return;

            List<PausedLootRoll> drops;
            lock (PausedSync)
            {
                if (list.Count == 0)
                {
                    SetScopePaused(scope, false);
                    return;
                }

                drops = new List<PausedLootRoll>(list);
                list.Clear();
            }

            SetScopePaused(scope, false);

            GameLiving leader = scope switch
            {
                BattleGroup battleGroup => battleGroup.Leader,
                Group group => group.Leader,
                _ => null
            };

            foreach (PausedLootRoll drop in drops)
                ReturnHeldDropToGround(drop, leader);
        }

        private static void ReturnHeldDropToGround(PausedLootRoll drop, GameLiving dropAt = null)
        {
            WorldInventoryItem worldItem = drop?.WorldItem;
            if (worldItem?.Item == null || worldItem.ObjectState is eObjectState.Active)
                return;

            // On disband, move the held item to the current leader's location so it isn't stranded at the
            // original mob spot the raid has long since left.
            if (dropAt?.CurrentRegion != null)
            {
                worldItem.X = dropAt.X;
                worldItem.Y = dropAt.Y;
                worldItem.Z = dropAt.Z;
                worldItem.Heading = dropAt.Heading;
                worldItem.CurrentRegion = dropAt.CurrentRegion;
            }

            if (drop.EligiblePlayers != null)
            {
                foreach (GamePlayer player in drop.EligiblePlayers)
                    worldItem.AddOwner(player);
            }

            worldItem.AddToWorld();
        }

        /// <summary>
        /// Removes a player from loot state before it is deleted or leaves a group. A normal roll is
        /// short-lived, but its participant object still strongly references the player until the roll
        /// resolves. Paused drops can live longer, so remove the player from those lists as well.
        /// </summary>
        internal static void RemovePlayer(GamePlayer player)
        {
            if (player == null)
                return;

            List<LootRollSession> changedSessions = null;
            List<LootRollSession> emptySessions = null;

            lock (Sync)
            {
                foreach (LootRollSession session in Sessions.Values)
                {
                    bool removed = false;
                    lock (session.Sync)
                    {
                        List<string> removedIds = null;
                        foreach (KeyValuePair<string, LootRollParticipant> entry in session.Players)
                        {
                            if (ReferenceEquals(entry.Value.Player, player))
                                (removedIds ??= new List<string>()).Add(entry.Key);
                        }

                        if (removedIds == null)
                            continue;

                        for (int index = 0; index < removedIds.Count; index++)
                            removed |= session.Players.Remove(removedIds[index]);

                        if (!removed || session.Resolved)
                            continue;

                        if (session.Players.Count == 0)
                        {
                            session.Resolved = true;
                            (emptySessions ??= new List<LootRollSession>()).Add(session);
                        }
                        else
                            (changedSessions ??= new List<LootRollSession>()).Add(session);
                    }
                }
            }

            if (changedSessions != null)
            {
                for (int index = 0; index < changedSessions.Count; index++)
                    BroadcastUpdate(changedSessions[index]);
            }

            if (emptySessions != null)
            {
                for (int index = 0; index < emptySessions.Count; index++)
                    ResolveWithNoEligibleRollers(emptySessions[index]);
            }

            RemovePlayerFromPausedDrops(player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY), player);
            RemovePlayerFromPausedDrops(player.Group, player);
        }

        private static void RemovePlayerFromPausedDrops(object scope, GamePlayer player)
        {
            List<PausedLootRoll> list = GetPausedList(scope);
            if (list == null)
                return;

            List<PausedLootRoll> orphaned = null;
            bool changed = false;

            lock (PausedSync)
            {
                for (int index = list.Count - 1; index >= 0; index--)
                {
                    PausedLootRoll drop = list[index];
                    if (drop.EligiblePlayers == null)
                        continue;

                    int removed = drop.EligiblePlayers.RemoveAll(candidate => ReferenceEquals(candidate, player));
                    if (removed == 0)
                        continue;

                    changed = true;
                    if (drop.EligiblePlayers.Count == 0)
                    {
                        list.RemoveAt(index);
                        (orphaned ??= new List<PausedLootRoll>()).Add(drop);
                    }
                }
            }

            if (orphaned != null)
            {
                for (int index = 0; index < orphaned.Count; index++)
                    ReturnHeldDropToGround(orphaned[index]);
            }

            if (changed)
                BroadcastScopeState(scope);
        }

        public static bool GetEffectiveIsPaused(GamePlayer player)
        {
            if (player == null)
                return false;

            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (battleGroup != null)
                return battleGroup.LootRollPaused;

            if (player.Group != null)
                return player.Group.LootRollPaused;

            return false;
        }

        public static int GetEffectivePausedCount(GamePlayer player)
        {
            if (player == null)
                return 0;

            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            List<PausedLootRoll> list = battleGroup != null ? battleGroup.PausedLootRolls : player.Group?.PausedLootRolls;
            if (list == null)
                return 0;

            lock (PausedSync)
                return list.Count;
        }

        private static string BuildLevelChangedMessage(BTPlayer player, LootRollMode mode, bool clearOverride, int level)
        {
            return clearOverride
                ? $"{player.Name} reset the minimum mob level for loot rolls to the {mode} default of {GetDefaultMinimumLevel(mode)}."
                : $"{player.Name} set the minimum mob level for loot rolls to {level}.";
        }

        // Current loot roll settings for the player's scope, delivered on the loot roll window state so the
        // BTUI settings window can seed its initial values.
        public static LootRollSettings BuildSettings(BTPlayer player)
        {
            return new LootRollSettings
            {
                mode = GetEffectiveMode(player).ToString(),
                timer = GetEffectiveTimerSeconds(player),
                maxRolls = GetEffectiveMaxRolls(player),
                levelOverride = GetMinimumLevelOverride(player),
                raidDefaultLevel = RaidDefaultMinimumLevel,
                needGreedDefaultLevel = NeedGreedDefaultMinimumLevel,
                minUtility = GetEffectiveMinUtility(player),
                minUtilityDefault = MinimumUtility,
                isPaused = GetEffectiveIsPaused(player),
                pausedCount = GetEffectivePausedCount(player),
            };
        }

        // Raid roll quota parameters for a given roll: the window length tracks that roll's decision timer,
        // and the cap is the owning group/battlegroup's /lootroll maxrolls setting.
        private readonly struct RollQuotaSettings
        {
            public RollQuotaSettings(int windowSeconds, int maxRolls)
            {
                WindowSeconds = windowSeconds;
                MaxRolls = maxRolls;
            }

            public int WindowSeconds { get; }
            public int MaxRolls { get; }
        }

        public static bool TrySubmitChoice(BTPlayer player, string rollId, string choice, out string error, out LootRollPlayerState state)
        {
            error = null;
            state = null;

            if (player == null || string.IsNullOrWhiteSpace(rollId))
            {
                error = "Invalid loot roll request";
                return false;
            }

            LootRollSession session;
            lock (Sync)
            {
                if (!Sessions.TryGetValue(rollId, out session))
                {
                    error = "Loot roll not found";
                    return false;
                }
            }

            lock (session.Sync)
            {
                if (session.Resolved || DateTime.UtcNow >= session.EndsAtUtc)
                {
                    error = "Loot roll has already ended";
                    return false;
                }

                if (!session.Players.TryGetValue(GetCharacterId(player), out LootRollParticipant participant))
                {
                    error = "You are not eligible for this loot roll";
                    return false;
                }

                if (participant.Choice != LootRollChoice.Pending)
                {
                    error = "You have already chosen for this loot roll";
                    return false;
                }

                LootRollChoice desiredChoice;
                bool consumesRollQuota = false;

                if (session.Mode == LootRollMode.NeedGreed)
                {
                    if (string.Equals(choice, "Need", StringComparison.OrdinalIgnoreCase))
                        desiredChoice = LootRollChoice.Need;
                    else if (string.Equals(choice, "Greed", StringComparison.OrdinalIgnoreCase))
                        desiredChoice = LootRollChoice.Greed;
                    else if (string.Equals(choice, "Pass", StringComparison.OrdinalIgnoreCase) || string.Equals(choice, "Close", StringComparison.OrdinalIgnoreCase))
                        desiredChoice = LootRollChoice.Pass;
                    else
                    {
                        error = "Choose Need, Greed, or Pass";
                        return false;
                    }
                }
                else
                {
                    if (string.Equals(choice, "Close", StringComparison.OrdinalIgnoreCase) || string.Equals(choice, "Pass", StringComparison.OrdinalIgnoreCase))
                    {
                        desiredChoice = LootRollChoice.Pass;
                    }
                    else if (string.Equals(choice, "Roll", StringComparison.OrdinalIgnoreCase))
                    {
                        desiredChoice = LootRollChoice.Roll;
                        consumesRollQuota = true;
                    }
                    else
                    {
                        error = "Choose Roll or Close";
                        return false;
                    }
                }

                if (consumesRollQuota)
                {
                    DateTime now = DateTime.UtcNow;
                    if (!TryConsumeRollQuota(player, now, session.Quota, out DateTime cooldownUntil))
                    {
                        error = $"You can roll again in {Math.Ceiling((cooldownUntil - now).TotalSeconds)} seconds";
                        state = BuildPlayerState(session, participant);
                        return false;
                    }

                    participant.CooldownUntilUtc = cooldownUntil;
                }

                participant.Choice = desiredChoice;
                state = BuildPlayerState(session, participant);
            }

            BroadcastUpdate(session);

            // Resolve early once every eligible player has made a choice, instead of waiting for the timer.
            if (AllPlayersChosen(session))
                Resolve(session.RollId);

            return true;
        }

        private static bool AllPlayersChosen(LootRollSession session)
        {
            lock (session.Sync)
            {
                if (session.Resolved)
                    return false;

                foreach (LootRollParticipant participant in session.Players.Values)
                {
                    if (participant.Choice == LootRollChoice.Pending)
                        return false;
                }

                return true;
            }
        }

        public static List<LootRollPlayerState> GetActiveRollsForPlayer(BTPlayer player)
        {
            if (player == null)
                return new List<LootRollPlayerState>();

            string characterId = GetCharacterId(player);
            lock (Sync)
            {
                List<LootRollPlayerState> activeRolls = new();
                foreach (LootRollSession session in Sessions.Values)
                {
                    if (session.Resolved || !session.Players.ContainsKey(characterId))
                    {
                        continue;
                    }

                    lock (session.Sync)
                    {
                        activeRolls.Add(BuildPlayerState(session, session.Players[characterId]));
                    }
                }

                // Dictionary order is not stable once sessions are removed, and positions shift whenever another
                // roll ends, so commands address rolls by their fixed number and the list is shown in that order.
                activeRolls.Sort((a, b) => a.number.CompareTo(b.number));
                return activeRolls;
            }
        }

        // The lowest number no open roll is using. A roll keeps its number until it ends, so "/lootroll roll 3"
        // means the same item the whole time even while other rolls start and finish around it. Caller holds Sync.
        private static int NextFreeRollNumber()
        {
            HashSet<int> used = new();
            foreach (LootRollSession open in Sessions.Values)
                used.Add(open.Number);

            int number = 1;
            while (used.Contains(number))
                number++;

            return number;
        }

        /// <summary>The item an unresolved roll is for, as the roll window shows it; null once it is over.</summary>
        internal static DbInventoryItem FindRollItem(string rollId)
        {
            if (string.IsNullOrEmpty(rollId))
                return null;

            lock (Sync)
                return Sessions.TryGetValue(rollId, out LootRollSession session) && !session.Resolved ? session.WorldItem?.Item : null;
        }

        public static void SetPityBonus(BTPlayer player, int pityBonus)
        {
            SetPityBonus(player, "Admin Test Loot Roll 75", pityBonus);
        }

        public static void SetPityBonus(BTPlayer player, string itemNameOrKey, int pityBonus)
        {
            if (player == null || string.IsNullOrWhiteSpace(itemNameOrKey))
                return;

            PersistPityBonus(player, BuildItemPityKey(itemNameOrKey), pityBonus);
        }

        public static void ResetCooldown(BTPlayer player)
        {
            if (player?.DBCharacter == null)
                return;

            lock (RollQuotaSync)
            {
                player.DBCharacter.BTLootRollCooldownUntil = DateTime.MinValue;
                player.DBCharacter.BTLootRollWindowStartedUtc = DateTime.MinValue;
                player.DBCharacter.BTLootRollWindowRollCount = 0;
                GameServer.Database.SaveObject(player.DBCharacter);
            }
        }

        private static async Task ResolveAfterDelay(string rollId, int delaySeconds)
        {
            await Task.Delay(TimeSpan.FromSeconds(delaySeconds));

            // This task is started fire-and-forget, so without this the failure would be an unobserved task
            // exception and disappear silently. Resolve grounds the contested item before it rethrows.
            try
            {
                Resolve(rollId);
            }
            catch (Exception e)
            {
                log.Error($"Failed to resolve loot roll {rollId}.", e);
            }
        }

        private static void Resolve(string rollId)
        {
            LootRollSession session;
            lock (Sync)
            {
                if (!Sessions.TryGetValue(rollId, out session))
                    return;
            }

            List<LootRollParticipant> rollers;
            bool forcedAllPass;
            int departedCount;
            lock (session.Sync)
            {
                if (session.Resolved)
                    return;

                session.Resolved = true;
                rollers = GatherRollers(session, out forcedAllPass, out departedCount);
            }

            // Everyone who could have been handed the item has left the game, so there is nobody to roll. Put
            // the held item back on the ground rather than looping forever looking for a winner.
            if (rollers.Count == 0)
            {
                ResolveWithNoEligibleRollers(session);
                return;
            }

            List<LootRollRound> rounds = new();
            List<LootRollParticipant> tied = rollers;
            LootRollParticipant winner = null;

            while (winner == null)
            {
                LootRollRound round = new() { Round = rounds.Count + 1 };
                int best = int.MinValue;
                foreach (LootRollParticipant participant in tied)
                {
                    int raw = Util.Random(1, 1000);
                    int bonus = participant.PityBonus * PityBonusPerPoint;
                    int total = raw + bonus;
                    round.Results.Add(new LootRollResult
                    {
                        CharacterId = participant.CharacterId,
                        Name = participant.Name,
                        Choice = participant.Choice.ToString(),
                        RawRoll = raw,
                        PityBonus = participant.PityBonus,
                        Bonus = bonus,
                        Total = total,
                    });
                    best = Math.Max(best, total);
                }

                tied = new List<LootRollParticipant>();
                foreach (LootRollResult result in round.Results)
                {
                    if (result.Total == best && session.Players.TryGetValue(result.CharacterId, out LootRollParticipant participant))
                    {
                        tied.Add(participant);
                    }
                }

                rounds.Add(round);
                if (tied.Count == 1)
                    winner = tied[0];
            }

            // The item is held out of the world for the whole roll, so this session is the only thing that can
            // still hand it out. Award it first, ahead of the pity bookkeeping and the messaging that follow,
            // and ground it in the finally if it never reached the winner - otherwise a throw anywhere below
            // (PersistPityBonus hits the database) would strand the drop with no way for anyone to recover it.
            bool delivered = false;

            try
            {
                delivered = GiveItemToWinner(winner.Player, session.WorldItem?.Item);

                if (delivered)
                {
                    // The item was held out of the world for the roll, so this is normally a no-op. It stays as a
                    // guard against ever handing out an item that is also still lying on the ground.
                    session.WorldItem?.RemoveFromWorld();
                    InventoryLogging.LogInventoryAction("(loot roll)", winner.Player, eInventoryActionType.Loot, session.WorldItem.Item.Template, session.WorldItem.Item.IsStackable ? session.WorldItem.Item.Count : 1);
                    if (!string.IsNullOrEmpty(session.WorldItem.Item.Creator) && !session.WorldItem.Item.IsCrafted)
                        winner.Player.OnDoAction(EPlayerAction.LootItem, new LootItemEventArgs(session.WorldItem.Item));
                }

                // Pity is only tracked and adjusted in Raid mode. NeedGreed rolls never read or write pity.
                if (session.Mode == LootRollMode.Raid)
                {
                    foreach (LootRollParticipant participant in rollers)
                    {
                        if (participant == winner)
                        {
                            PersistPityBonus(participant.Player, session.ItemPityKey, 0);
                            participant.PityBonus = 0;
                        }
                        else
                        {
                            participant.PityBonus += 1;
                            PersistPityBonus(participant.Player, session.ItemPityKey, participant.PityBonus);
                        }
                    }
                }

                session.WinnerName = winner.Name;
                session.Rounds = rounds;
                string winText;

                if (delivered)
                    winText = $"{winner.Name} won {session.ItemName}.";
                else if (!CanReceiveItem(winner.Player))
                    winText = $"{winner.Name} won {session.ItemName}, but left the game. The item was dropped on the ground.";
                else
                    winText = $"{winner.Name} won {session.ItemName}, but their backpack was full. The item was dropped on the ground.";

                // NeedGreed: when everyone passed, we still force a greed roll so the item isn't lost. Say so.
                if (forcedAllPass && session.Mode == LootRollMode.NeedGreed)
                    winText = $"All players passed, a greed roll was made and {winText}";

                // Players who left are dropped from the roll entirely, so say why the roll had fewer entrants
                // than the group saw the window open for.
                if (departedCount > 0)
                    winText = $"{winText} {departedCount} player(s) left before the roll finished and were skipped.";

                session.ResultText = winText;

                BroadcastUpdate(session);
                SendResultMessages(session);
                RecordLootRollOutcome(session, delivered);
            }
            finally
            {
                // Cleanup must still run if recovering the held item fails. Otherwise
                // the static session table retains the item and every participant.
                try
                {
                    if (!delivered)
                        GroundUndeliveredItem(session, winner.Player);
                }
                finally
                {
                    Cleanup(session, removeWorldItem: delivered);
                }
            }
        }

        // Determines who actually rolls when a session resolves.
        // NeedGreed: Need choices win outright; if there are none, Greed choices roll; a Pass never rolls.
        // Raid: only Roll choices roll.
        // In either mode, if nobody would roll (everyone passed), every participant is forced to roll so the item is awarded rather than dropped.
        // Players who left the game before the roll finished are dropped from every pool and counted in
        // 'departedCount' - they can no longer be handed the item, so letting one win would strand the drop.
        // That can leave no rollers at all, which the caller handles by grounding the item.
        private static List<LootRollParticipant> GatherRollers(LootRollSession session, out bool forcedAllPass, out int departedCount)
        {
            List<LootRollParticipant> allParticipants = new(session.Players.Count);
            List<LootRollParticipant> needRollers = new();
            List<LootRollParticipant> greedRollers = new();
            List<LootRollParticipant> raidRollers = new();
            departedCount = 0;

            foreach (LootRollParticipant participant in session.Players.Values)
            {
                if (!CanReceiveItem(participant.Player))
                {
                    departedCount++;
                    continue;
                }

                allParticipants.Add(participant);
                switch (participant.Choice)
                {
                    case LootRollChoice.Need:
                        needRollers.Add(participant);
                        break;
                    case LootRollChoice.Greed:
                        greedRollers.Add(participant);
                        break;
                    case LootRollChoice.Roll:
                        raidRollers.Add(participant);
                        break;
                }
            }

            List<LootRollParticipant> rollers = session.Mode == LootRollMode.NeedGreed
                ? (needRollers.Count > 0 ? needRollers : greedRollers)
                : raidRollers;

            forcedAllPass = rollers.Count == 0;
            return forcedAllPass ? allParticipants : rollers;
        }

        // A participant can only be handed the item while they are still in the world. A player who quit keeps a
        // live GamePlayer with a live inventory in memory, and that inventory accepts the item and then never
        // persists it - so the drop silently disappears. Treat anyone not active as gone.
        private static bool CanReceiveItem(BTPlayer player)
        {
            return player is { ObjectState: eObjectState.Active };
        }

        // Ends a roll nobody is left to take part in: the held item goes back on the ground where it dropped.
        private static void ResolveWithNoEligibleRollers(LootRollSession session)
        {
            session.ResultText = $"Everyone eligible for {session.ItemName} left before the roll finished. The item was dropped on the ground.";

            try
            {
                GroundUndeliveredItem(session, winner: null);
                BroadcastUpdate(session);
                SendResultMessages(session);
                RecordLootRollOutcome(session, delivered: false);
            }
            finally
            {
                Cleanup(session, removeWorldItem: false);
            }
        }

        // Puts a rolled item that was not delivered into the world so the loot isn't lost. It is grounded at the
        // winner's feet rather than the mob spot the roll started at, which the group may have already left. When
        // the winner is gone too it falls back to someone still in the world, so the item lands somewhere a
        // player can actually reach it.
        private static void GroundUndeliveredItem(LootRollSession session, BTPlayer winner)
        {
            WorldInventoryItem worldItem = session.WorldItem;

            if (worldItem?.Item == null || worldItem.ObjectState is eObjectState.Active)
                return;

            GameLiving dropAt = CanReceiveItem(winner) ? winner : null;

            if (dropAt == null)
            {
                foreach (LootRollParticipant participant in session.Players.Values)
                {
                    if (CanReceiveItem(participant.Player))
                    {
                        dropAt = participant.Player;
                        break;
                    }
                }
            }

            if (dropAt?.CurrentRegion != null)
            {
                worldItem.X = dropAt.X;
                worldItem.Y = dropAt.Y;
                worldItem.Z = dropAt.Z;
                worldItem.Heading = dropAt.Heading;
                worldItem.CurrentRegion = dropAt.CurrentRegion;
            }

            worldItem.AddToWorld();
        }

        private static bool GiveItemToWinner(BTPlayer winner, DbInventoryItem item)
        {
            // Guards the window between the roller pool being gathered and the item being handed over. Without
            // this a winner who quit in that window would "receive" the item into an inventory that is never
            // saved, and the caller would see a successful delivery and never ground it.
            if (item == null || !CanReceiveItem(winner))
                return false;

            if (item.IsStackable)
                return winner.Inventory.AddTemplate(item, item.Count, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

            return winner.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item);
        }

        private static void BroadcastOpen(LootRollSession session)
        {
            foreach (LootRollParticipant participant in session.Players.Values)
                participant.Player.WebSocket?.OpenWindow("LootRoll", BuildWindowState(session, participant));
        }

        private static void BroadcastUpdate(LootRollSession session)
        {
            foreach (LootRollParticipant participant in session.Players.Values)
                SendUpdate(participant.Player, BuildWindowState(session, participant));
        }

        private static void SendUpdate(BTPlayer player, LootRollWindowState state)
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrWhiteSpace(token))
                return;

            string message = JsonConvert.SerializeObject(new
            {
                Type = BTWebSocketMessageType.LootRollUpdate,
                Data = state
            });
            _ = BlackthornWebSocket.SendToLauncherAsync(token, message);
        }

        private static LootRollWindowState BuildWindowState(LootRollSession session, LootRollParticipant participant)
        {
            return new LootRollWindowState
            {
                rolls = GetActiveRollsForPlayer(participant.Player),
                rollQuota = session.Quota.MaxRolls,
                rollsRemaining = GetRollsRemaining(participant.Player, session.Quota),
                isLeader = IsSettingsLeader(participant.Player),
                isInBG = IsInBattleGroup(participant.Player),
                settings = BuildSettings(participant.Player),
            };
        }

        /// <summary>
        /// Opens the loot roll window on the player's launcher client even when they have no active rolls,
        /// mirroring <see cref="BroadcastOpen"/> for a single player. Backs the /lootroll window command.
        /// </summary>
        public static void OpenWindowForPlayer(BTPlayer player)
        {
            player?.WebSocket?.OpenWindow("LootRoll", BuildWindowStateForPlayer(player));
        }

        /// <summary>
        /// Window state for a player outside any specific roll, using their group/battlegroup's current
        /// quota settings. Used by the REST route that polls for active rolls.
        /// </summary>
        public static LootRollWindowState BuildWindowStateForPlayer(BTPlayer player)
        {
            RollQuotaSettings quota = new(GetEffectiveTimerSeconds(player), GetEffectiveMaxRolls(player));

            return new LootRollWindowState
            {
                rolls = GetActiveRollsForPlayer(player),
                rollQuota = quota.MaxRolls,
                rollsRemaining = GetRollsRemaining(player, quota),
                isLeader = IsSettingsLeader(player),
                isInBG = IsInBattleGroup(player),
                settings = BuildSettings(player),
            };
        }

        // Rolls left in the character's current quota window. A window that never started, or has already
        // lapsed, means the full quota is available again.
        private static int GetRollsRemaining(BTPlayer player, RollQuotaSettings quota)
        {
            if (player?.DBCharacter == null)
                return quota.MaxRolls;

            lock (RollQuotaSync)
            {
                DateTime windowStarted = NormalizeUtc(player.DBCharacter.BTLootRollWindowStartedUtc);
                if (windowStarted == DateTime.MinValue || windowStarted.AddSeconds(quota.WindowSeconds) <= DateTime.UtcNow)
                    return quota.MaxRolls;

                int rollCount = Math.Max(0, player.DBCharacter.BTLootRollWindowRollCount);
                return Math.Max(0, quota.MaxRolls - rollCount);
            }
        }

        private static LootRollPlayerState BuildPlayerState(LootRollSession session, LootRollParticipant participant)
        {
            return new LootRollPlayerState
            {
                rollId = session.RollId,
                number = session.Number,
                item = new DOL.GS.API.AppInventoryItem(session.WorldItem.Item),
                itemName = session.ItemName,
                sourceName = session.SourceName,
                mode = session.Mode.ToString(),
                endsAtUtc = session.EndsAtUtc,
                serverNowUtc = DateTime.UtcNow,
                cooldownUntilUtc = GetCooldownUntil(participant.Player, session.Quota),
                pityBonus = participant.PityBonus,
                choice = participant.Choice.ToString(),
                resolved = session.Resolved,
                winnerName = session.WinnerName,
                resultText = session.ResultText,
                rounds = session.Rounds,
            };
        }

        private static void Cleanup(LootRollSession session, bool removeWorldItem)
        {
            lock (Sync)
            {
                Sessions.Remove(session.RollId);
                WorldItemSessionIds.Remove(session.WorldItemId);
            }
        }

        private static void SendResultMessages(LootRollSession session)
        {
            List<string> lines = new() { session.ResultText };
            foreach (LootRollRound round in session.Rounds)
            {
                string prefix = round.Round == 1 ? "Rolls" : $"Tie reroll {round.Round - 1}";
                lines.Add($"{prefix}: {FormatRollResults(round.Results, session.Mode)}");
            }

            foreach (string line in lines)
                SendGroupMessageToParticipants(session.Players.Values, line);
        }

        private static string FormatRollResults(List<LootRollResult> results, LootRollMode mode)
        {
            if (results == null || results.Count == 0)
            {
                return string.Empty;
            }

            StringBuilder builder = new();
            for (int i = 0; i < results.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }

                LootRollResult result = results[i];
                if (mode == LootRollMode.NeedGreed)
                {
                    // "PlayerName (Need/Greed) Number" - no pity breakdown. Anything that isn't Need
                    // (an explicit Greed, or a forced roll after everyone passed) reads as a greed roll.
                    string choiceLabel = string.Equals(result.Choice, nameof(LootRollChoice.Need), StringComparison.OrdinalIgnoreCase)
                        ? "Need"
                        : "Greed";
                    builder.Append(result.Name);
                    builder.Append(" (");
                    builder.Append(choiceLabel);
                    builder.Append(") ");
                    builder.Append(result.Total);
                }
                else
                {
                    builder.Append(result.Name);
                    builder.Append(' ');
                    builder.Append(result.Total);
                    builder.Append(" (");
                    builder.Append(result.RawRoll);
                    builder.Append('+');
                    builder.Append(result.Bonus);
                    builder.Append(')');
                }
            }

            return builder.ToString();
        }

        private static void RecordLootRollOutcome(LootRollSession session, bool delivered)
        {
            if (session == null)
                return;

            List<object> participants = new();
            foreach (LootRollParticipant participant in session.Players.Values)
            {
                participants.Add(new
                {
                    participant.CharacterId,
                    participant.Name,
                    choice = participant.Choice.ToString(),
                    participant.PityBonus
                });
            }

            var details = new
            {
                rollId = session.RollId,
                worldItemId = session.WorldItemId,
                sourceName = session.SourceName,
                itemName = session.ItemName,
                item = AuditLogService.SnapshotItem(session.WorldItem?.Item),
                delivered,
                winnerName = session.WinnerName,
                resultText = session.ResultText,
                participants,
                rounds = session.Rounds
            };

            HashSet<BTPlayer> seenPlayers = new();
            foreach (LootRollParticipant participant in session.Players.Values)
            {
                BTPlayer player = participant.Player;
                if (player != null && seenPlayers.Add(player))
                {
                    AuditLogService.Record(player, AuditLogService.LootRollResolved, details);
                }
            }
        }

        private static void SendGroupMessage(IEnumerable<BTPlayer> players, string message)
        {
            HashSet<BTPlayer> seenPlayers = new();
            foreach (BTPlayer player in players)
            {
                if (player?.Out != null && seenPlayers.Add(player))
                {
                    player.Out.SendMessage(message, eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                }
            }
        }

        private static void SendGroupMessageToParticipants(IEnumerable<LootRollParticipant> participants, string message)
        {
            HashSet<BTPlayer> seenPlayers = new();
            foreach (LootRollParticipant participant in participants)
            {
                BTPlayer player = participant.Player;
                if (player?.Out != null && seenPlayers.Add(player))
                {
                    player.Out.SendMessage(message, eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                }
            }
        }

        private static double GetUtility(DbInventoryItem item)
        {
            if (item == null)
                return 0;

            if (item.Utility > 0)
                return item.Utility;

            return new GameInventoryItem(item).GetTotalUtility();
        }

        private static DateTime GetCooldownUntil(BTPlayer player, RollQuotaSettings quota)
        {
            if (player?.DBCharacter == null)
                return DateTime.MinValue;

            DateTime windowStarted = NormalizeUtc(player.DBCharacter.BTLootRollWindowStartedUtc);
            int rollCount = Math.Max(0, player.DBCharacter.BTLootRollWindowRollCount);
            if (windowStarted == DateTime.MinValue || rollCount < quota.MaxRolls)
                return DateTime.MinValue;

            DateTime cooldownUntil = windowStarted.AddSeconds(quota.WindowSeconds);
            return cooldownUntil > DateTime.UtcNow ? cooldownUntil : DateTime.MinValue;
        }

        private static Dictionary<string, int> LoadPityBonuses(IEnumerable<BTPlayer> players, string itemPityKey)
        {
            List<string> characterIds = new();
            HashSet<string> seenCharacterIds = new(StringComparer.OrdinalIgnoreCase);
            if (players != null)
            {
                foreach (BTPlayer player in players)
                {
                    string characterId = GetCharacterId(player);
                    if (!string.IsNullOrWhiteSpace(characterId) && seenCharacterIds.Add(characterId))
                    {
                        characterIds.Add(characterId);
                    }
                }
            }

            if (characterIds.Count == 0 || string.IsNullOrWhiteSpace(itemPityKey))
                return new Dictionary<string, int>();

            IList<DbCharacterXLootRollPity> pities = GameServer.Database.SelectObjects<DbCharacterXLootRollPity>(
                DB.Column("ItemPityKey").IsEqualTo(itemPityKey)
                    .And(DB.Column("CharacterID").IsIn(characterIds)));

            Dictionary<string, int> pityBonuses = new(StringComparer.OrdinalIgnoreCase);
            foreach (DbCharacterXLootRollPity pity in pities)
            {
                if (pity != null && !string.IsNullOrWhiteSpace(pity.CharacterID) && !pityBonuses.ContainsKey(pity.CharacterID))
                {
                    pityBonuses[pity.CharacterID] = Math.Max(0, pity.PityBonus);
                }
            }

            return pityBonuses;
        }

        private static void PersistPityBonus(BTPlayer player, string itemPityKey, int pityBonus)
        {
            if (player?.DBCharacter == null || string.IsNullOrWhiteSpace(itemPityKey))
                return;

            string characterId = GetCharacterId(player);
            DbCharacterXLootRollPity pity = GameServer.Database.SelectObject<DbCharacterXLootRollPity>(
                DB.Column("CharacterID").IsEqualTo(characterId)
                    .And(DB.Column("ItemPityKey").IsEqualTo(itemPityKey)));

            if (pity == null)
            {
                pity = new DbCharacterXLootRollPity
                {
                    CharacterID = characterId,
                    ItemPityKey = itemPityKey,
                };
                GameServer.Database.AddObject(pity);
            }

            pity.PityBonus = Math.Max(0, pityBonus);
            pity.LastUpdatedUtc = DateTime.UtcNow;
            GameServer.Database.SaveObject(pity);
        }

        private static bool TryConsumeRollQuota(BTPlayer player, DateTime nowUtc, RollQuotaSettings quota, out DateTime cooldownUntilUtc)
        {
            cooldownUntilUtc = DateTime.MinValue;
            if (player?.DBCharacter == null)
                return true;

            lock (RollQuotaSync)
            {
                DateTime windowStarted = NormalizeUtc(player.DBCharacter.BTLootRollWindowStartedUtc);
                int rollCount = Math.Max(0, player.DBCharacter.BTLootRollWindowRollCount);
                DateTime windowExpires = windowStarted == DateTime.MinValue
                    ? DateTime.MinValue
                    : windowStarted.AddSeconds(quota.WindowSeconds);

                if (windowStarted == DateTime.MinValue || windowExpires <= nowUtc)
                {
                    windowStarted = nowUtc;
                    rollCount = 0;
                    windowExpires = nowUtc.AddSeconds(quota.WindowSeconds);
                }

                if (rollCount >= quota.MaxRolls)
                {
                    cooldownUntilUtc = windowExpires;
                    player.DBCharacter.BTLootRollCooldownUntil = cooldownUntilUtc;
                    GameServer.Database.SaveObject(player.DBCharacter);
                    return false;
                }

                rollCount++;
                cooldownUntilUtc = rollCount >= quota.MaxRolls ? windowExpires : DateTime.MinValue;
                player.DBCharacter.BTLootRollWindowStartedUtc = windowStarted;
                player.DBCharacter.BTLootRollWindowRollCount = rollCount;
                player.DBCharacter.BTLootRollCooldownUntil = cooldownUntilUtc;
                GameServer.Database.SaveObject(player.DBCharacter);
                return true;
            }
        }

        private static DateTime NormalizeUtc(DateTime value)
        {
            if (value == DateTime.MinValue)
                return DateTime.MinValue;

            return value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }

        private static string GetWorldItemId(WorldInventoryItem item)
        {
            return item.InternalID ?? item.Item?.ObjectId ?? item.Item?.Id_nb ?? Guid.NewGuid().ToString("N");
        }

        private static string GetItemPityKey(DbInventoryItem item)
        {
            string name = item?.Name;
            if (!string.IsNullOrWhiteSpace(name))
                return BuildItemPityKey(name);

            string id = item?.Id_nb;
            if (!string.IsNullOrWhiteSpace(id))
                return BuildItemPityKey(id);

            return string.Empty;
        }

        private static string BuildItemPityKey(string itemNameOrKey)
        {
            return itemNameOrKey.Trim().ToLowerInvariant();
        }

        private static string GetCharacterId(BTPlayer player)
        {
            return player?.DBCharacter?.ObjectId ?? player?.Name ?? string.Empty;
        }

        private sealed class LootRollSession
        {
            public readonly object Sync = new();

            public LootRollSession(string rollId, string worldItemId, WorldInventoryItem worldItem, string sourceName, List<BTPlayer> players, LootRollMode mode, int decisionSeconds, int maxRolls)
            {
                RollId = rollId;
                WorldItemId = worldItemId;
                WorldItem = worldItem;
                SourceName = sourceName;
                Mode = mode;
                DecisionSeconds = decisionSeconds;
                // The quota window tracks this roll's decision timer, so /lootroll timer moves it too.
                Quota = new RollQuotaSettings(decisionSeconds, maxRolls);
                EndsAtUtc = DateTime.UtcNow.AddSeconds(decisionSeconds);
                ItemName = worldItem.Item.GetName(1, true);
                // NeedGreed never uses pity, so skip the pity key (and the pity load query) entirely.
                ItemPityKey = mode == LootRollMode.Raid ? GetItemPityKey(worldItem.Item) : string.Empty;
                Dictionary<string, int> pityBonuses = LoadPityBonuses(players, ItemPityKey);
                Players = new Dictionary<string, LootRollParticipant>(StringComparer.OrdinalIgnoreCase);
                foreach (BTPlayer player in players)
                {
                    string characterId = GetCharacterId(player);
                    if (!string.IsNullOrWhiteSpace(characterId) && !Players.ContainsKey(characterId))
                    {
                        Players[characterId] = new LootRollParticipant(player, pityBonuses, Quota);
                    }
                }
            }

            public string RollId { get; }

            // Fixed for the roll's lifetime; what /lootroll list shows and /lootroll roll # takes.
            public int Number { get; set; }
            public string WorldItemId { get; }
            public LootRollMode Mode { get; }
            public int DecisionSeconds { get; }
            public RollQuotaSettings Quota { get; }
            public string ItemPityKey { get; }
            public WorldInventoryItem WorldItem { get; }
            public string SourceName { get; }
            public string ItemName { get; }
            public DateTime EndsAtUtc { get; }
            public Dictionary<string, LootRollParticipant> Players { get; }
            public bool Resolved { get; set; }
            public string WinnerName { get; set; }
            public string ResultText { get; set; }
            public List<LootRollRound> Rounds { get; set; } = new();
        }

        private sealed class LootRollParticipant
        {
            public LootRollParticipant(BTPlayer player, Dictionary<string, int> pityBonuses, RollQuotaSettings quota)
            {
                Player = player;
                CharacterId = GetCharacterId(player);
                Name = player.Name;
                PityBonus = pityBonuses.TryGetValue(CharacterId, out int pityBonus) ? Math.Max(0, pityBonus) : 0;
                CooldownUntilUtc = GetCooldownUntil(player, quota);
            }

            public BTPlayer Player { get; }
            public string CharacterId { get; }
            public string Name { get; }
            public int PityBonus { get; set; }
            public DateTime CooldownUntilUtc { get; set; }
            public LootRollChoice Choice { get; set; } = LootRollChoice.Pending;
        }

        private enum LootRollChoice
        {
            Pending,
            Roll,
            Need,
            Greed,
            Pass
        }
    }

    public enum LootRollMode
    {
        Raid,
        NeedGreed,
        // Disables loot rolling entirely. Drops follow the normal rules instead: a battlegroup
        // treasurer if one is set, otherwise regular autosplit.
        Treasurer
    }

    // Current loot roll settings delivered on the window state so the BTUI settings window can seed itself.
    public sealed class LootRollSettings
    {
        public string mode { get; set; }
        public int timer { get; set; }
        public int maxRolls { get; set; }

        // The raw minimum-mob-level override for the scope, or null when it follows the mode default. The
        // mode defaults are sent alongside so the client resolves the effective level itself:
        // effective = levelOverride ?? (mode == NeedGreed ? needGreedDefaultLevel : raidDefaultLevel).
        public int? levelOverride { get; set; }
        public int raidDefaultLevel { get; set; }
        public int needGreedDefaultLevel { get; set; }

        // Minimum item utility a Raid drop must have before it is rolled for (NeedGreed ignores it), with the
        // server default alongside so the client can show/reset it.
        public int minUtility { get; set; }
        public int minUtilityDefault { get; set; }

        // True while the leader has paused Raid loot rolls, with the number of drops currently held for release.
        // POST /loot-roll/settings with isPaused, or POST /loot-roll/pause, to change it (Raid mode, leader only).
        public bool isPaused { get; set; }
        public int pausedCount { get; set; }
    }

    public sealed class LootRollWindowState
    {
        public List<LootRollPlayerState> rolls { get; set; } = new();

        // Raid roll quota for the viewing player, for a "rollsRemaining / rollQuota" readout.
        // Only Raid rolls consume the quota; Need/Greed/Pass never do.
        public int rollsRemaining { get; set; }
        public int rollQuota { get; set; }

        // True when the viewing player leads the group/battlegroup that owns these settings, so the client
        // can decide whether to let them edit. The server re-verifies leadership on any change.
        public bool isLeader { get; set; }

        // True when the viewing player is in a battlegroup, which owns loot roll settings over any group.
        public bool isInBG { get; set; }
        public LootRollSettings settings { get; set; }
    }

    public sealed class LootRollPlayerState
    {
        public string rollId { get; set; }

        // The roll's fixed number for the /lootroll commands (stays the same until the roll ends).
        public int number { get; set; }
        public DOL.GS.API.AppInventoryItem item { get; set; }
        public string itemName { get; set; }
        public string sourceName { get; set; }
        public string mode { get; set; }
        public DateTime endsAtUtc { get; set; }
        public DateTime serverNowUtc { get; set; }
        public DateTime cooldownUntilUtc { get; set; }
        public int pityBonus { get; set; }
        public string choice { get; set; }
        public bool resolved { get; set; }
        public string winnerName { get; set; }
        public string resultText { get; set; }
        public List<LootRollRound> rounds { get; set; } = new();
    }

    public sealed class LootRollRound
    {
        public int Round { get; set; }
        public List<LootRollResult> Results { get; set; } = new();
    }

    // A Raid drop held on a group/battlegroup while its loot rolls are paused. Captures the fully-resolved roll
    // arguments at drop time so resuming replays the exact roll that would have started. Lives only as long as
    // the owning scope; guarded by GroupLootRollService's paused lock.
    public sealed class PausedLootRoll
    {
        public WorldInventoryItem WorldItem { get; set; }
        public List<GamePlayer> EligiblePlayers { get; set; }
        public string SourceName { get; set; }
        public int TimerSeconds { get; set; }
        public int MaxRolls { get; set; }
        public int MinUtility { get; set; }
    }

    public sealed class LootRollResult
    {
        public string CharacterId { get; set; }
        public string Name { get; set; }
        public string Choice { get; set; }
        public int RawRoll { get; set; }
        public int PityBonus { get; set; }
        public int Bonus { get; set; }
        public int Total { get; set; }
    }
}
