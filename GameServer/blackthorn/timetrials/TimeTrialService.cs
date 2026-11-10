using System;
using Blackthorn.GS;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Services;
using DOL.AI.Brain;

namespace DOL.GS
{
    public sealed class TimeTrialService : GameServiceBase
    {
        public const int JournalQuestId = 9999991;

        /// <summary>The journal quest's description: what this kind of trial is, not its progress.</summary>
        public static string DescribeForJournal(string objectiveType) => objectiveType switch
        {
            "wave_survival" => "Hold your ground against escalating waves of enemies. Each wave is stronger than the last; "
                + "clear as many as you can before time runs out or your group falls. Waves cleared earn your medal "
                + "and place on the leaderboard. Use /timetrial leave to return.",
            "kill_count" => "A timed hunt: defeat as many monsters as you can before the time limit runs out. "
                + "Your kill count earns your medal and place on the leaderboard. Use /timetrial leave to return.",
            _ => "A race to clear this dungeon. The clock started when you entered: slay every monster as fast as you can "
                + "to earn a medal and a place on the leaderboard. If the last few can't be found, your group leader can "
                + "use /timetrial finish to end early with a time penalty for each one left. Use /timetrial leave to return."
        };

        /// <summary>The journal step's progress line, updated after every objective kill.</summary>
        public static string DescribeJournalProgress(string objectiveType, int killed, int total, int wavesCompleted, int waveCount) => objectiveType switch
        {
            "wave_survival" => $"Clear the waves: {wavesCompleted}/{waveCount} complete.",
            "kill_count" => $"Defeat as many monsters as you can before time expires: {killed} slain.",
            _ => $"Slay every monster: {killed} slain, {Math.Max(0, total - killed)} remaining."
        };
        private const string DefaultDefinitionId = "midgard_nisses_lair_clear";
        private const string ObjectiveKillAllMobs = "kill_all_mobs";
        private const string StatusRunning = "Running";
        private const string StatusCompleted = "Completed";
        private const string StatusAbandoned = "Abandoned";
        private const string StatusDisqualified = "Disqualified";
        private const int MaintenanceInterval = 1000;
        // Group members enter through a Shrouded Isles portal; a trial nobody enters in time is cancelled.
        public const long PortalEntryMilliseconds = 10 * 60 * 1000;
        public const long StragglerGraceMilliseconds = 2 * 60 * 1000;
        // "Great Slash" in client spells.csv: a physical slash hit (target effect 474), played on each cleaved mob.
        private const ushort MeleeCleaveEffectId = 5693;
        public const string LeaveHint = "Type /timetrial leave to return to where you started the trial.";
        public const string PortalHint = "Run into the Time Trials Portal to enter your Time Trial.";
        private readonly List<TimeTrialRunState> _runSnapshot = new();

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static TimeTrialService Instance { get; } = new();

        private readonly object _sync = new();
        private readonly Dictionary<string, TimeTrialDefinition> _definitions = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<ushort, TimeTrialRunState> _activeRunsByRegion = new();
        private readonly Dictionary<string, TimeTrialRunState> _activeRunsByPlayerId = new(StringComparer.OrdinalIgnoreCase);
        private bool _definitionsLoaded;
        // Open Time Trials windows poll the leaderboard; serve them one query per
        // trial for a few seconds. Completing a run clears it at once.
        private const long LeaderboardCacheMilliseconds = 10000;
        private const int MaxLeaderboardCacheEntries = 256;
        private readonly ConcurrentDictionary<string, (long ExpiresAt, IReadOnlyList<TimeTrialLeaderboardEntry> Entries)> _leaderboardCache = new(StringComparer.OrdinalIgnoreCase);
        private long _nextMaintenanceTick;

        private TimeTrialService()
        {
        }

        public bool TryGetJournalProgress(GamePlayer player, out TimeTrialJournalProgress progress)
        {
            progress = default;
            if (player?.CurrentRegion is not TimeTrialInstance instance)
                return false;

            TimeTrialRunState run = instance.Run;
            if (run == null || run.Status != StatusRunning || !run.ReturnLocations.ContainsKey(player.ObjectId))
                return false;

            progress = new TimeTrialJournalProgress(
                run.Definition.DisplayName, run.Definition.ObjectiveType,
                run.DbRun.KilledMobs, run.DbRun.TotalMobs,
                run.DbRun.WavesCompleted, run.Definition.Rules.WaveCount);
            return true;
        }

        public override void Tick()
        {
            ProcessPostedActions();
            PushKilledDots();

            if (GameLoop.GameLoopTime < _nextMaintenanceTick)
                return;

            _nextMaintenanceTick = GameLoop.GameLoopTime + MaintenanceInterval;
            MaintainActiveRuns();
        }

        internal bool HasEnabledDefinitions()
        {
            EnsureDefinitionsLoaded();
            lock (_sync)
                return _definitions.Count > 0;
        }

        public List<TimeTrialDefinition> GetCurrentTrials(eRealm realm)
        {
            EnsureDefinitionsLoaded();
            DateTime now = DateTime.UtcNow;
            List<TimeTrialDefinition> scheduled = new();
            List<TimeTrialDefinition> fallback = new();
            lock (_sync)
            {
                foreach (TimeTrialDefinition definition in _definitions.Values)
                {
                    if (definition.IsOpenTo(realm) && definition.IsAvailableAt(now))
                    {
                        if (definition.StartsAtUtc != DateTime.MinValue || definition.EndsAtUtc != DateTime.MinValue)
                            scheduled.Add(definition);
                        else
                            fallback.Add(definition);
                    }
                }
            }
            List<TimeTrialDefinition> result = scheduled.Count > 0 ? scheduled : fallback;
            result.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.DefinitionId, right.DefinitionId));
            return result;
        }

        public TimeTrialDefinition GetCurrentTrial(eRealm realm)
        {
            List<TimeTrialDefinition> trials = GetCurrentTrials(realm);
            return trials.Count == 0 ? null : trials[0];
        }

        public bool TryStartSelectedTrial(GamePlayer leader, string definitionId, out string message) =>
            TryStartSelectedTrial(leader, definitionId, null, out message);

        private bool TryStartSelectedTrial(GamePlayer leader, string definitionId, TimeTrialSourceRows sourceRows, out string message)
        {
            if (string.IsNullOrWhiteSpace(definitionId)) return TryStartCurrentTrial(leader, sourceRows, out message);
            if (leader != null)
            {
                TimeTrialDefinition definition = FindCurrentTrial(leader.Realm, definitionId);
                if (definition != null)
                    return TryStartTrial(leader, definition, sourceRows, out message);
            }
            message = "That Time Trial is not currently available to your realm.";
            return false;
        }

        private TimeTrialDefinition FindCurrentTrial(eRealm realm, string definitionId)
        {
            foreach (TimeTrialDefinition definition in GetCurrentTrials(realm))
                if (definition.DefinitionId.Equals(definitionId, StringComparison.OrdinalIgnoreCase))
                    return definition;
            return null;
        }

        /// <summary>
        /// Reads the source region rows of the trial <see cref="TryStartSelectedTrial(GamePlayer, string, out string)"/>
        /// would pick, or returns null when that cannot be resolved here (the start then reads them
        /// itself and reports the error as before).
        /// </summary>
        private TimeTrialSourceRows LoadSourceRows(GamePlayer leader, string definitionId)
        {
            if (leader == null)
                return null;

            TimeTrialDefinition definition = string.IsNullOrWhiteSpace(definitionId)
                ? GetCurrentTrial(leader.Realm)
                : FindCurrentTrial(leader.Realm, definitionId);
            if (definition == null || !ResolveSourceRegionAndZone(definition, out ushort sourceRegionId, out _, out _))
                return null;

            return TimeTrialSourceRows.Load(sourceRegionId);
        }

        /// <summary>
        /// Starts a trial from a non-game-loop thread (the launcher API). Creating the
        /// instance adds NPCs to the world, which only the game loop may do, so the start
        /// runs on this service's tick and the caller awaits the result. The source region's
        /// rows are read first, off the loop, so the tick only has to clone them.
        /// </summary>
        public async Task<(bool Success, string Message)> StartSelectedTrialOnGameLoop(GamePlayer leader, string definitionId)
        {
            TimeTrialSourceRows sourceRows = null;
            try
            {
                sourceRows = await Task.Run(() => LoadSourceRows(leader, definitionId)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // The start then reads the rows on the loop, as it always did.
                if (log.IsWarnEnabled)
                    log.Warn("Could not read Time Trial source rows before the start.", ex);
            }

            // Continuations must not run on the game loop thread that completes the task.
            TaskCompletionSource<(bool, string)> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(static state =>
            {
                try
                {
                    bool success = state.Service.TryStartSelectedTrial(state.Leader, state.DefinitionId, state.SourceRows, out string message);
                    // Started from the guide's window: the guide points the way to the portal.
                    if (success)
                        foreach (GameNPC npc in state.Leader.GetNPCsInRadius(WorldMgr.INTERACT_DISTANCE * 2))
                            if (npc is TimeTrialGuideNPC guide)
                            {
                                guide.SayTo(state.Leader, $"Your trial awaits. {PortalHint}");
                                break;
                            }
                    state.Result.SetResult((success, message));
                }
                catch (Exception ex)
                {
                    state.Result.SetException(ex);
                }
            }, (Service: this, Leader: leader, DefinitionId: definitionId, SourceRows: sourceRows, Result: result));
            return await result.Task.ConfigureAwait(false);
        }

        public bool TryStartCurrentTrial(GamePlayer leader, out string message) =>
            TryStartCurrentTrial(leader, null, out message);

        private bool TryStartCurrentTrial(GamePlayer leader, TimeTrialSourceRows sourceRows, out string message)
        {
            message = string.Empty;

            if (leader == null)
            {
                message = "No player found.";
                return false;
            }

            TimeTrialDefinition definition = GetCurrentTrial(leader.Realm);
            if (definition == null)
            {
                message = "There is no Time Trial available for your realm this week.";
                return false;
            }

            return TryStartTrial(leader, definition, sourceRows, out message);
        }

        public bool TryStartTrial(GamePlayer leader, TimeTrialDefinition definition, out string message) =>
            TryStartTrial(leader, definition, null, out message);

        private bool TryStartTrial(GamePlayer leader, TimeTrialDefinition definition, TimeTrialSourceRows sourceRows, out string message)
        {
            message = string.Empty;

            if (leader == null || definition == null)
            {
                message = "Unable to start the Time Trial.";
                return false;
            }

            if (leader.Group != null && leader.Group.Leader != leader)
            {
                message = "Only the group leader can start a Time Trial.";
                return false;
            }

            if (!definition.IsAvailableAt(DateTime.UtcNow))
            {
                message = "This Time Trial is outside its scheduled availability window.";
                return false;
            }

            if (!definition.Rules.TryValidate(definition.ObjectiveType, out message))
                return false;

            if (!definition.IsOpenTo(leader.Realm))
            {
                message = "This Time Trial is not available to your realm.";
                return false;
            }

            List<GamePlayer> participants = GetEligibleParticipants(leader);
            if (participants.Count < definition.Rules.MinPlayers || participants.Count > definition.Rules.MaxPlayers
                || (leader.Group != null && participants.Count != leader.Group.MemberCount))
            {
                message = $"Bring {definition.Rules.MinPlayers}-{definition.Rules.MaxPlayers} players. Every group member must be alive, connected and nearby.";
                return false;
            }

            if (participants.Count <= 0)
            {
                message = "No eligible participants were found.";
                return false;
            }

            string activeParticipantName;
            lock (_sync)
                activeParticipantName = FindActiveParticipantName(participants);

            if (!string.IsNullOrEmpty(activeParticipantName))
            {
                message = $"{activeParticipantName} is already in a Time Trial.";
                return false;
            }

            foreach (GamePlayer participant in participants)
            {
                if (participant == null || !participant.IsAlive || participant.Client == null || participant.InCombat
                    || participant.Level < definition.Rules.MinLevel)
                {
                    message = $"All participants must be alive, out of combat and at least level {definition.Rules.MinLevel}.";
                    return false;
                }
            }

            if (!ResolveSourceRegionAndZone(definition, out ushort sourceRegionId, out ushort sourceZoneId, out string resolveError))
            {
                message = resolveError;
                return false;
            }

            TimeTrialInstance instance = WorldMgr.CreateInstance(sourceRegionId, typeof(TimeTrialInstance)) as TimeTrialInstance;
            if (instance == null)
            {
                message = "Could not create the Time Trial instance.";
                return false;
            }

            definition.SourceRegionId = sourceRegionId;
            definition.SourceZoneId = sourceZoneId;

            if (!instance.LoadTimeTrial(definition, sourceRows, out string loadError))
            {
                WorldMgr.RemoveInstance(instance);
                message = loadError;
                return false;
            }

            TimeTrialRunState run = CreateRunState(definition, instance, leader, participants);
            instance.Run = run;

            lock (_sync)
            {
                activeParticipantName = FindActiveParticipantName(participants);
                if (string.IsNullOrEmpty(activeParticipantName))
                {
                    _activeRunsByRegion[instance.ID] = run;
                    foreach (GamePlayer participant in participants)
                        _activeRunsByPlayerId[participant.ObjectId] = run;
                }
            }

            if (!string.IsNullOrEmpty(activeParticipantName))
            {
                WorldMgr.RemoveInstance(instance);
                message = $"{activeParticipantName} is already in a Time Trial.";
                return false;
            }

            PersistRunStart(run);

            foreach (GamePlayer participant in participants)
            {
                run.ReturnLocations[participant.ObjectId] = new GameLocation("Time Trial Return", participant.CurrentRegionID, participant.X, participant.Y, participant.Z, participant.Heading);
                run.PendingEntryPlayerIds.Add(participant.ObjectId);
            }
            // Nobody is moved yet: each member runs into a Shrouded Isles portal, which sends
            // them in (see TryEnterThroughPortal). The clock starts when the first one arrives.
            run.AwaitingFirstEntry = true;
            run.PortalDeadlineTick = GameLoop.GameLoopTime + PortalEntryMilliseconds;
            run.StartedTick = GameLoop.GameLoopTime;
            run.Starting = false;
            Broadcast(run, $"Your Time Trial is ready: {definition.DisplayName}. {PortalHint} The clock starts when the first of you arrives; the trial is cancelled if nobody enters within {PortalEntryMilliseconds / 60000} minutes.");
            NotifyJournalRefresh(run);
            message = $"{definition.DisplayName} is ready. {PortalHint}";
            return true;
        }

        /// <summary>
        /// The running trial <paramref name="player"/> is on the roster of but outside, e.g. after
        /// going linkdead or leaving by accident. Nobody else can join a trial once it has started.
        /// Read-only; <see cref="TryReturnToTrial"/> rechecks and acts on the game loop.
        /// </summary>
        public bool TryGetReturnableRun(GamePlayer player, out TimeTrialRunState run, out string reason)
        {
            run = null;
            reason = null;
            if (player == null)
                return false;

            lock (_sync)
                if (!_activeRunsByPlayerId.TryGetValue(player.ObjectId, out run))
                    return false;

            if (run.Status != StatusRunning || run.Collapsed || run.ExitRequested || run.Instance == null || run.Starting)
                reason = "That Time Trial has already ended.";
            else if (player.CurrentRegion == run.Instance)
                reason = "You are already inside the Time Trial.";
            else if (IsAwaitingPortal(run, player))
                reason = PortalHint;
            else if (!player.IsAlive || player.Client == null || player.InCombat)
                reason = "You must be alive and out of combat to return.";
            return reason == null;
        }

        /// <summary>Whether <paramref name="player"/> is on the roster of the running trial in <paramref name="region"/>.</summary>
        public bool IsOnRoster(GamePlayer player, Region region)
        {
            return player != null && IsOnRoster(player.ObjectId, region);
        }

        /// <summary>Whether the character <paramref name="characterId"/> is on the roster of the running trial in <paramref name="region"/>.</summary>
        public bool IsOnRoster(string characterId, Region region)
        {
            TimeTrialRunState run = (region as TimeTrialInstance)?.Run;
            return characterId != null && run != null && run.Status == StatusRunning && !run.Collapsed && !run.ExitRequested
                && run.ReturnLocations.ContainsKey(characterId);
        }

        /// <summary>
        /// The objective monsters still alive in the running trial in <paramref name="region"/>.
        /// Game loop only, like the rest of the run state.
        /// </summary>
        public IEnumerable<GameNPC> GetLivingObjectives(Region region)
        {
            TimeTrialRunState run = (region as TimeTrialInstance)?.Run;
            if (run == null || run.Status != StatusRunning || run.Collapsed)
                yield break;

            foreach (GameNPC mob in run.ObjectiveMobs)
            {
                if (mob != null && mob.IsAlive && mob.ObjectState == GameObject.eObjectState.Active
                    && !run.KilledObjectiveMobs.Contains(mob) && !run.PendingGmKills.Contains(mob))
                    yield return mob;
            }
        }

        /// <summary>True while <paramref name="player"/> has not yet gone in through the portal.</summary>
        public static bool IsAwaitingPortal(TimeTrialRunState run, GamePlayer player)
        {
            lock (run.AuditSync)
                return run.PendingEntryPlayerIds.Contains(player.ObjectId) && player.CurrentRegion != run.Instance;
        }

        /// <summary>
        /// Called when a player runs into a Shrouded Isles portal. If they have a trial waiting for
        /// them, they go into it instead of the Shrouded Isles. Returns whether it took them.
        /// </summary>
        public bool TryEnterThroughPortal(GamePlayer player)
        {
            TimeTrialRunState run;
            lock (_sync)
                if (player == null || !_activeRunsByPlayerId.TryGetValue(player.ObjectId, out run))
                    return false;
            if (run.Status != StatusRunning || run.Collapsed || run.ExitRequested || run.Instance == null || !IsAwaitingPortal(run, player))
                return false;

            if (!player.MoveTo(run.Instance.EntryLocation))
            {
                player.Out.SendMessage("The portal could not take you into your Time Trial.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            // A player's bots come through the portal with them.
            foreach (Bots.BotPlayer bot in Bots.BotManager.GetSummoned(player))
            {
                if (bot.IsAlive && IsAwaitingPortal(run, bot))
                    bot.MoveTo(run.Instance.EntryLocation);
            }
            return true;
        }

        /// <summary>Sends a roster member back into their running trial. Must run on the game loop.</summary>
        public bool TryReturnToTrial(GamePlayer player, out string message)
        {
            if (!TryGetReturnableRun(player, out TimeTrialRunState run, out message))
            {
                message ??= "You have no running Time Trial to return to.";
                return false;
            }

            // A relog creates a new GamePlayer; messages and journal updates must reach it.
            int index = run.Participants.FindIndex(existing => existing?.ObjectId == player.ObjectId);
            if (index >= 0)
                run.Participants[index] = player;
            else
                run.Participants.Add(player);

            lock (run.AuditSync)
                run.PendingEntryPlayerIds.Add(player.ObjectId);
            if (!player.MoveTo(run.Instance.EntryLocation))
            {
                lock (run.AuditSync)
                    run.PendingEntryPlayerIds.Remove(player.ObjectId);
                message = "Could not move you into the Time Trial.";
                return false;
            }

            Broadcast(run, $"{player.Name} has returned to the Time Trial.");
            NotifyJournalRefresh(run);
            message = "Returning you to your Time Trial.";
            return true;
        }

        /// <summary><see cref="TryReturnToTrial"/> from a non-game-loop thread (the launcher API).</summary>
        public Task<(bool Success, string Message)> ReturnToTrialOnGameLoop(GamePlayer player)
        {
            TaskCompletionSource<(bool, string)> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(static state =>
            {
                try
                {
                    bool success = state.Service.TryReturnToTrial(state.Player, out string message);
                    state.Result.SetResult((success, message));
                }
                catch (Exception ex)
                {
                    state.Result.SetException(ex);
                }
            }, (Service: this, Player: player, Result: result));
            return result.Task;
        }

        public bool TryLeaveTrial(GamePlayer player, out string message)
        {
            message = string.Empty;

            if (player == null)
            {
                message = "No player found.";
                return false;
            }

            TimeTrialRunState run;
            lock (_sync)
            {
                if (!_activeRunsByPlayerId.TryGetValue(player.ObjectId, out run))
                    run = null;
            }

            if (run == null)
            {
                message = "You are not in a Time Trial.";
                return false;
            }

            // Once a trial is over there is nothing to protect: each player may go back alone.
            if (run.Status != StatusRunning && player.CurrentRegion == run.Instance
                && run.ReturnLocations.TryGetValue(player.ObjectId, out GameLocation returnLocation))
            {
                player.MoveTo(returnLocation);
                message = "Returning you to where you started the trial.";
                return true;
            }

            if (!HasLeaveAuthority(player, run))
            {
                message = "Only the group leader can end the Time Trial. If ungrouped, only the original trial leader can do so.";
                return false;
            }

            string runId = run.RunId;
            player.Out.SendCustomDialog("Return the trial group? An unfinished run will be abandoned. Completed results are kept.",
                new CustomDialogResponse((confirmedPlayer, response) =>
                {
                    if (response != 0x01)
                        return;

                    Post(state => ProcessLeaderLeave(state.Player, state.RunId), (Player: confirmedPlayer, RunId: runId));
                }));
            message = "Confirm leaving the Time Trial in the dialog.";
            return true;
        }

        public bool TryFinishWithPenalty(GamePlayer player, out string message)
        {
            message = string.Empty;
            if (player == null)
            {
                message = "No player found.";
                return false;
            }

            TimeTrialRunState run;
            lock (_sync)
                _activeRunsByPlayerId.TryGetValue(player.ObjectId, out run);

            if (run == null || player.CurrentRegion != run.Instance)
            {
                message = "You must be inside an active Time Trial to finish with a penalty.";
                return false;
            }

            if (!HasLeaveAuthority(player, run))
            {
                message = "Only the group leader can finish with a penalty. If ungrouped, only the original trial leader can do so.";
                return false;
            }

            if (run.Status != StatusRunning || run.Definition.ObjectiveType != "kill_all_mobs")
            {
                message = "Penalty finishing is only available during a running clear trial.";
                return false;
            }

            string runId = run.RunId;
            Post(state => PrepareFinishWithPenalty(state.Player, state.RunId), (Player: player, RunId: runId));
            message = "Checking the remaining trial targets.";
            return true;
        }

        private void PrepareFinishWithPenalty(GamePlayer player, string runId)
        {
            if (!TryGetActiveRun(player, runId, out TimeTrialRunState run)
                || run.Status != StatusRunning
                || run.Definition.ObjectiveType != "kill_all_mobs"
                || player.CurrentRegion != run.Instance
                || !HasLeaveAuthority(player, run))
            {
                player?.Out.SendMessage("The Time Trial changed before the penalty could be confirmed.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            int remainingMobs = GetRemainingObjectiveCount(run);
            if (remainingMobs <= 0)
            {
                player.Out.SendMessage("All trial targets are already defeated. The normal completion is being recorded.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            long penaltyMilliseconds = GetMissingMobPenaltyMilliseconds(run, remainingMobs);
            string penalty = FormatDuration(TimeSpan.FromMilliseconds(penaltyMilliseconds));
            string perMobPenalty = FormatDuration(TimeSpan.FromSeconds(run.Definition.Rules.MissingMobPenaltySeconds));
            player.Out.SendCustomDialog(
                $"{remainingMobs} objective mob{(remainingMobs == 1 ? "" : "s")} remain. Finishing now forfeits them and adds {perMobPenalty} per mob ({penalty} total) to your recorded time. The adjusted time affects medals and leaderboard ranking. Finish the trial?",
                new CustomDialogResponse((confirmedPlayer, response) =>
                {
                    if (response != 0x01)
                        return;

                    Post(state => ProcessFinishWithPenalty(state.Player, state.RunId, state.RemainingMobs),
                        (Player: confirmedPlayer, RunId: runId, RemainingMobs: remainingMobs));
                }));
        }

        private void ProcessFinishWithPenalty(GamePlayer player, string runId, int confirmedRemainingMobs)
        {
            if (!TryGetActiveRun(player, runId, out TimeTrialRunState run)
                || run.Status != StatusRunning
                || run.Definition.ObjectiveType != "kill_all_mobs"
                || player.CurrentRegion != run.Instance
                || !HasLeaveAuthority(player, run))
            {
                player?.Out.SendMessage("The Time Trial changed before your confirmation was accepted.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            int remainingMobs = GetRemainingObjectiveCount(run);
            if (remainingMobs != confirmedRemainingMobs)
            {
                player.Out.SendMessage(
                    $"The remaining target count changed to {remainingMobs}. Use /timetrial finish to review the updated penalty.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
                return;
            }

            long penaltyMilliseconds = GetMissingMobPenaltyMilliseconds(run, remainingMobs);
            string endReason = $"Finished with {remainingMobs} remaining objective mob{(remainingMobs == 1 ? "" : "s")} forfeited; penalty +{FormatDuration(TimeSpan.FromMilliseconds(penaltyMilliseconds))}.";
            CompleteRun(run, GameLoop.GameLoopTime, endReason, penaltyMilliseconds, remainingMobs);
        }

        private bool TryGetActiveRun(GamePlayer player, string runId, out TimeTrialRunState run)
        {
            run = null;
            if (player == null || string.IsNullOrWhiteSpace(runId))
                return false;

            lock (_sync)
                return _activeRunsByPlayerId.TryGetValue(player.ObjectId, out run)
                    && run.RunId.Equals(runId, StringComparison.OrdinalIgnoreCase);
        }

        private static int GetRemainingObjectiveCount(TimeTrialRunState run)
        {
            return Math.Max(0, run.ObjectiveMobs.Count - run.KilledObjectiveMobs.Count);
        }

        public void QueueGmKill(GamePlayer player)
        {
            if (player == null) return;
            string runId = (player.CurrentRegion as TimeTrialInstance)?.Run?.RunId;
            Post(state => ProcessGmKill(state.Player, state.RunId), (Player: player, RunId: runId));
        }

        public void QueueGmJump(GamePlayer player)
        {
            if (player == null) return;
            string runId = (player.CurrentRegion as TimeTrialInstance)?.Run?.RunId;
            Post(state => ProcessGmJump(state.Player, state.RunId), (Player: player, RunId: runId));
        }

        private bool TryGetGmRun(GamePlayer player, string runId, out TimeTrialRunState run)
        {
            run = null;
            if (player?.Client?.Account == null || player.Client.Account.PrivLevel < (uint)ePrivLevel.GM
                || player.CurrentRegion is not TimeTrialInstance instance)
                return false;

            run = instance.Run;
            return run != null && run.RunId == runId && !run.Collapsed && run.Status == StatusRunning
                && run.ReturnLocations.ContainsKey(player.ObjectId);
        }

        private void ProcessGmKill(GamePlayer player, string runId)
        {
            if (!TryGetGmRun(player, runId, out TimeTrialRunState run))
            {
                player?.Out.SendMessage("You must be inside an active Time Trial as a GM.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            List<GameNPC> alive = new();
            foreach (GameNPC mob in run.Instance.ObjectiveMobs)
                if (mob.ObjectState == GameObject.eObjectState.Active && mob.IsAlive
                    && !run.KilledObjectiveMobs.Contains(mob) && !run.PendingGmKills.Contains(mob))
                    alive.Add(mob);

            if (alive.Count <= 30)
            {
                player.Out.SendMessage($"GM kill requires more than 30 monsters remaining ({alive.Count} available).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            run.GmAssisted = true;
            for (int i = 0; i < 20; i++)
            {
                GameNPC mob = alive[i];
                run.PendingGmKills.Add(mob);
                mob.Die(null);
            }
            player.Out.SendMessage("GM kill triggered for 20 trial monsters. This run will not rank.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void ProcessGmJump(GamePlayer player, string runId)
        {
            if (!TryGetGmRun(player, runId, out TimeTrialRunState run))
            {
                player?.Out.SendMessage("You must be inside an active Time Trial as a GM.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            GameNPC nearest = null;
            long nearestDistanceSquared = long.MaxValue;
            foreach (GameNPC mob in run.Instance.ObjectiveMobs)
            {
                if (mob.ObjectState != GameObject.eObjectState.Active || !mob.IsAlive
                    || run.KilledObjectiveMobs.Contains(mob) || run.PendingGmKills.Contains(mob))
                    continue;

                long dx = (long)mob.X - player.X;
                long dy = (long)mob.Y - player.Y;
                long distanceSquared = dx * dx + dy * dy;
                if (distanceSquared >= nearestDistanceSquared) continue;
                nearest = mob;
                nearestDistanceSquared = distanceSquared;
            }

            if (nearest == null)
                player.Out.SendMessage("No living trial monster remains to jump to.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            else if (!player.MoveTo(run.Instance.ID, nearest.X, nearest.Y, nearest.Z, nearest.Heading))
                player.Out.SendMessage("Could not jump to the trial monster.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            else
            {
                run.GmAssisted = true;
                player.Out.SendMessage($"Jumped to {nearest.Name}. This run will not rank.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private static long GetMissingMobPenaltyMilliseconds(TimeTrialRunState run, int remainingMobs)
        {
            return (long)remainingMobs * run.Definition.Rules.MissingMobPenaltySeconds * 1000L;
        }

        private bool HasLeaveAuthority(GamePlayer player, TimeTrialRunState run)
        {
            if (player == null || run == null || !run.ReturnLocations.ContainsKey(player.ObjectId))
                return false;

            bool originalParticipant = false;
            foreach (DbTimeTrialRunParticipant participant in run.DbParticipants)
                if (participant.CharacterId.Equals(player.ObjectId, StringComparison.OrdinalIgnoreCase))
                {
                    originalParticipant = true;
                    break;
                }

            if (!originalParticipant)
                return false;

            // A grouped request must come from its current leader. Once the original
            // group is disbanded, only the original leader can use the solo fallback.
            return player.Group != null
                ? player.Group.Leader == player
                : player.ObjectId.Equals(run.DbRun.LeaderCharacterId, StringComparison.OrdinalIgnoreCase);
        }

        private void ProcessLeaderLeave(GamePlayer player, string runId)
        {
            if (player == null || string.IsNullOrWhiteSpace(runId))
                return;

            TimeTrialRunState run;
            lock (_sync)
                _activeRunsByPlayerId.TryGetValue(player.ObjectId, out run);

            if (run == null || !run.RunId.Equals(runId, StringComparison.OrdinalIgnoreCase)
                || run.Collapsed || !HasLeaveAuthority(player, run))
            {
                player.Out.SendMessage("The Time Trial changed before your confirmation was accepted.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (run.Status == StatusRunning)
                MarkRunAbandoned(run, $"Group exit requested by {player.Name}.");
            run.ExitRequested = true;
            run.ExitRequestedBy = player.ObjectId;
            bool transferFailed = false;
            foreach (GamePlayer participant in run.Participants)
            {
                if (participant == null || participant.CurrentRegion != run.Instance)
                    continue;

                // A zoning client must finish entering before another MoveTo can succeed.
                lock (run.AuditSync)
                    if (run.PendingEntryPlayerIds.Contains(participant.ObjectId))
                        continue;

                GameLocation returnLocation;
                if (!run.ReturnLocations.TryGetValue(participant.ObjectId, out returnLocation))
                {
                    transferFailed = true;
                    continue;
                }

                if (!participant.MoveTo(returnLocation))
                    transferFailed = true;
            }

            Post(CloseRunIfEmpty, run);
            player.Out.SendMessage(transferFailed
                ? "A return transfer failed. Use /timetrial leave again to retry."
                : "The trial group is returning. Any completed result has been kept.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>The ranked runs. The list is shared between callers and must not be modified.</summary>
        public IReadOnlyList<TimeTrialLeaderboardEntry> GetLeaderboard(string definitionId, int limit = 10)
        {
            EnsureDefinitionsLoaded();

            if (string.IsNullOrWhiteSpace(definitionId))
            {
                TimeTrialDefinition current = GetCurrentTrial(eRealm.Midgard);
                definitionId = current?.DefinitionId ?? DefaultDefinitionId;
            }

            definitionId = definitionId.Trim();
            if (limit <= 0)
                limit = 10;
            else if (limit > 100)
                limit = 100;

            // Do not retain arbitrary user-provided definition ids. Unknown ids still return
            // the same empty database result, but they must not become permanent cache keys.
            bool cacheable = _definitions.ContainsKey(definitionId);
            if (!cacheable)
                return QueryLeaderboard(definitionId, limit);

            string key = $"{definitionId}|{limit}";
            long now = Environment.TickCount64;
            if (_leaderboardCache.TryGetValue(key, out var cached) && cached.ExpiresAt > now)
                return cached.Entries;

            if (cached.Entries != null)
                _leaderboardCache.TryRemove(key, out _);

            List<TimeTrialLeaderboardEntry> entries = QueryLeaderboard(definitionId, limit);
            _leaderboardCache[key] = (now + LeaderboardCacheMilliseconds, entries);
            PruneLeaderboardCache(now);
            return entries;
        }

        private void PruneLeaderboardCache(long now)
        {
            foreach (KeyValuePair<string, (long ExpiresAt, IReadOnlyList<TimeTrialLeaderboardEntry> Entries)> entry in _leaderboardCache)
            {
                if (entry.Value.ExpiresAt <= now)
                    _leaderboardCache.TryRemove(entry.Key, out _);
            }

            // A valid definition/limit combination is normally a very small set. Keep a hard
            // ceiling anyway so a future catalog or client cannot turn this into an unbounded
            // long-lived cache.
            foreach (KeyValuePair<string, (long ExpiresAt, IReadOnlyList<TimeTrialLeaderboardEntry> Entries)> entry in _leaderboardCache)
            {
                if (_leaderboardCache.Count <= MaxLeaderboardCacheEntries)
                    break;

                _leaderboardCache.TryRemove(entry.Key, out _);
            }
        }

        private List<TimeTrialLeaderboardEntry> QueryLeaderboard(string definitionId, int limit)
        {
            EnsureDefinitionsLoaded();

            if (string.IsNullOrWhiteSpace(definitionId))
            {
                TimeTrialDefinition current = GetCurrentTrial(eRealm.Midgard);
                definitionId = current?.DefinitionId ?? DefaultDefinitionId;
            }

            if (limit <= 0)
                limit = 10;

            if (limit > 100)
                limit = 100;

            WhereClause where = DB.Column(nameof(DbTimeTrialRun.DefinitionId)).IsEqualTo(definitionId)
                .And(DB.Column(nameof(DbTimeTrialRun.Status)).IsEqualTo(StatusCompleted));

            bool timed = _definitions.TryGetValue(definitionId, out TimeTrialDefinition leaderboardDefinition)
                && leaderboardDefinition.ObjectiveType == "kill_count";
            bool survival = leaderboardDefinition?.ObjectiveType == "wave_survival";
            if (leaderboardDefinition != null)
                where = where.And(DB.Column(nameof(DbTimeTrialRun.RulesetKey)).IsEqualTo(leaderboardDefinition.RulesetKey));
            where = where.OrderBy(limit,
                (DB.Column(survival ? nameof(DbTimeTrialRun.WavesCompleted) : timed ? nameof(DbTimeTrialRun.KilledMobs) : nameof(DbTimeTrialRun.DurationMilliseconds)), timed || survival),
                (DB.Column(nameof(DbTimeTrialRun.KilledMobs)), true),
                (DB.Column(nameof(DbTimeTrialRun.DurationMilliseconds)), false),
                (DB.Column(nameof(DbTimeTrialRun.CompletedAt)), false),
                (DB.Column(nameof(DbTimeTrialRun.RunId)), false));
            List<DbTimeTrialRun> runs = GameServer.Database.SelectObjects<DbTimeTrialRun>(where);

            List<TimeTrialLeaderboardEntry> entries = runs
                .Select((run, index) => new TimeTrialLeaderboardEntry
                {
                    Rank = index + 1,
                    RunId = run.RunId,
                    DefinitionId = run.DefinitionId,
                    DisplayName = run.DisplayName,
                    LeaderName = run.LeaderName,
                    GroupSize = run.GroupSize,
                    BotCount = run.BotCount,
                    KilledMobs = run.KilledMobs,
                    WavesCompleted = run.WavesCompleted,
                    ObjectiveType = string.IsNullOrEmpty(run.ObjectiveType) ? leaderboardDefinition?.ObjectiveType : run.ObjectiveType,
                    EndReason = run.EndReason,
                    ForfeitedMobs = run.ForfeitedMobs,
                    PenaltyMilliseconds = run.PenaltyMilliseconds,
                    DurationMilliseconds = run.DurationMilliseconds,
                    Duration = FormatDuration(TimeSpan.FromMilliseconds(run.DurationMilliseconds)),
                    CompletedAt = run.CompletedAt
                }).ToList();

            if (entries.Count > 0)
            {
                List<string> runIds = entries.Select(entry => entry.RunId).ToList();
                List<DbTimeTrialRunParticipant> participants = GameServer.Database.SelectObjects<DbTimeTrialRunParticipant>(
                    DB.Column(nameof(DbTimeTrialRunParticipant.RunId)).IsIn(runIds));
                Dictionary<string, List<string>> namesByRun = new(StringComparer.OrdinalIgnoreCase);
                foreach (DbTimeTrialRunParticipant participant in participants)
                {
                    if (!namesByRun.TryGetValue(participant.RunId, out List<string> names))
                    {
                        names = new List<string>();
                        namesByRun[participant.RunId] = names;
                    }
                    names.Add(participant.CharacterName);
                }
                foreach (TimeTrialLeaderboardEntry entry in entries)
                    if (namesByRun.TryGetValue(entry.RunId, out List<string> names))
                    {
                        names.Sort(StringComparer.OrdinalIgnoreCase);
                        entry.ParticipantNames = names;
                    }
            }

            return entries;
        }

        public void OnPlayerEnteredInstance(TimeTrialInstance instance, GamePlayer player)
        {
            if (instance?.Run == null || player == null)
                return;

            TimeTrialRunState run = instance.Run;
            if (!run.ReturnLocations.ContainsKey(player.ObjectId))
            {
                player.MoveToBind();
                return;
            }

            lock (_sync)
                _activeRunsByPlayerId[player.ObjectId] = run;

            if (run.AwaitingFirstEntry)
            {
                run.AwaitingFirstEntry = false;
                run.StartedTick = GameLoop.GameLoopTime;
                // Stragglers get a short grace period, so they cannot hold up the first wave for long.
                run.PortalDeadlineTick = Math.Min(run.PortalDeadlineTick, GameLoop.GameLoopTime + StragglerGraceMilliseconds);
                Broadcast(run, $"{player.Name} has entered the Time Trial. The clock is running!");
            }

            // Logging back in after going linkdead creates a new GamePlayer for the same character.
            int index = run.Participants.FindIndex(existing => existing?.ObjectId == player.ObjectId);
            if (index >= 0 && run.Participants[index] != player)
                run.Participants[index] = player;

            lock (run.AuditSync)
            {
                run.PendingEntryPlayerIds.Remove(player.ObjectId);
                if (!run.Collapsed && run.EnteredAuditPlayerIds.Add(player.ObjectId))
                    RecordTrialAudit(run, player, AuditLogService.TimeTrialEntered, "instance_entered");
            }

            if (run.ExitRequested && run.ReturnLocations.TryGetValue(player.ObjectId, out GameLocation returnLocation))
            {
                // Wait until AddToWorld and its enter callback have finished before moving again.
                Post(state =>
                {
                    if (!state.Run.Collapsed && state.Player.CurrentRegion == state.Run.Instance)
                        state.Player.MoveTo(state.Location);
                    CloseRunIfEmpty(state.Run);
                }, (Run: run, Player: player, Location: returnLocation));
            }
        }

        public void OnPlayerLeftInstance(TimeTrialInstance instance, GamePlayer player)
        {
            if (instance?.Run == null || player == null)
                return;

            TimeTrialRunState run = instance.Run;
            RecordLeaveAudit(run, player, run.ExitRequested ? "group_exit" : "instance_left");
            // MoveTo has not changed CurrentRegion yet. Never collapse from inside its callback.
            Post(CloseRunIfEmpty, run);
            Post(state => (state as BTPlayer)?.WebSocket?.SendRefetchQuests(), player);
        }

        private void CloseRunIfEmpty(TimeTrialRunState run)
        {
            if (run.Starting || run.Collapsed || run.Instance == null || run.Instance.HasPlayersInside)
                return;

            // Members still on their way through the portal keep a running trial open.
            lock (run.AuditSync)
                if (run.PendingEntryPlayerIds.Count > 0 && run.Status == StatusRunning && !run.ExitRequested)
                    return;

            if (run.Status == StatusRunning)
                MarkRunAbandoned(run, "All participants left the instance.");
            WorldMgr.RemoveInstance(run.Instance);
        }

        public void OnInstanceCollapsed(TimeTrialInstance instance)
        {
            if (instance?.Run == null)
                return;

            instance.Run.Collapsed = true;
            if (instance.Run.Status == StatusRunning)
                MarkRunAbandoned(instance.Run, "The instance closed before completion.");
            foreach (GamePlayer participant in instance.Run.Participants)
                RecordLeaveAudit(instance.Run, participant, "instance_collapsed");
            CleanupRun(instance.Run);
        }

        private static void RecordLeaveAudit(TimeTrialRunState run, GamePlayer player, string reason)
        {
            if (run == null || player == null)
                return;

            lock (run.AuditSync)
            {
                run.PendingEntryPlayerIds.Remove(player.ObjectId);
                if (run.EnteredAuditPlayerIds.Remove(player.ObjectId))
                    RecordTrialAudit(run, player, AuditLogService.TimeTrialLeft, reason);
            }
        }

        private static void RecordTrialAudit(TimeTrialRunState run, GamePlayer player, string type, string reason)
        {
            AuditLogService.Record(player, type, new
            {
                runId = run.RunId, definitionId = run.Definition.DefinitionId,
                leaderCharacterId = run.DbRun.LeaderCharacterId, leaderName = run.DbRun.LeaderName,
                characterId = player.ObjectId, characterName = player.Name, groupSize = run.DbRun.GroupSize,
                instanceRegionId = run.DbRun.InstanceRegionId, status = run.Status,
                objectiveType = run.Definition.ObjectiveType, wavesCompleted = run.DbRun.WavesCompleted,
                killedMobs = run.DbRun.KilledMobs,
                durationMilliseconds = run.Status == StatusCompleted ? run.DbRun.DurationMilliseconds : Math.Max(0, GameLoop.GameLoopTime - run.StartedTick),
                reason, requestedByCharacterId = run.ExitRequestedBy
            });
        }

        public void OnObjectiveMobDying(TimeTrialInstance instance, GameNPC mob)
        {
            // Death callbacks can originate in parallel combat work. Serialize score mutation
            // on this service, preserving the event time rather than queue-processing time.
            Post(state => ProcessObjectiveMobDying(state.Instance, state.Mob, state.Tick),
                (Instance: instance, Mob: mob, Tick: GameLoop.GameLoopTime));
        }

        private void ProcessObjectiveMobDying(TimeTrialInstance instance, GameNPC mob, long eventTick)
        {
            if (instance?.Run == null || mob == null)
                return;

            TimeTrialRunState run = instance.Run;
            if (run.Status != StatusRunning || !run.ObjectiveMobs.Contains(mob))
                return;

            if (HasTimeExpired(run, eventTick))
            {
                FinishAtTimeLimit(run);
                return;
            }

            run.PendingGmKills.Remove(mob);
            if (!run.KilledObjectiveMobs.Add(mob))
                return;

            run.DbRun.KilledMobs++;
            // Persist the final score once, rather than blocking combat on a write for every kill.
            if (run.Definition.Rules.DeathExplosionDamage > 0)
            {
                foreach (GamePlayer participant in run.Participants)
                {
                    if (participant.CurrentRegion == instance && participant.IsAlive
                        && participant.IsWithinRadius(mob, run.Definition.Rules.DeathExplosionRadius))
                        participant.TakeDamage(mob, eDamageType.Body, run.Definition.Rules.DeathExplosionDamage, 0);
                }
            }

            if (run.Definition.ObjectiveType == ObjectiveKillAllMobs)
                Broadcast(run, $"Time Trial: {run.DbRun.KilledMobs} slain, {GetRemainingObjectiveCount(run)} remaining.");
            else if (run.Definition.ObjectiveType != "wave_survival" && run.DbRun.KilledMobs % 10 == 0)
                Broadcast(run, $"Time Trial: {run.DbRun.KilledMobs}/{run.ObjectiveMobs.Count} monsters defeated.");

            if (run.Definition.ObjectiveType == "kill_all_mobs" && run.KilledObjectiveMobs.Count >= run.ObjectiveMobs.Count)
                CompleteRun(run, eventTick);
            else if (run.Definition.ObjectiveType == "wave_survival" && run.Waves.RecordKill(eventTick, run.Definition.Rules))
            {
                run.DbRun.WavesCompleted = run.Waves.CompletedWaves;
                if (run.Waves.CompletedWaves == run.Definition.Rules.WaveCount)
                    CompleteRun(run, eventTick, "All waves cleared.");
                else
                    Broadcast(run, $"Wave {run.Waves.CurrentWave}/{run.Definition.Rules.WaveCount} cleared. {run.Definition.Rules.WaveBreakSeconds}s to recover.");
            }
            if (run.Status == StatusRunning)
            {
                NotifyJournalProgress(run);
                // Members' maps lose this dot at the end of the tick (see PushKilledDots).
                run.MapMarkersDirty = true;
            }
        }

        public void ApplyMeleeCleave(AttackData primaryAttack)
        {
            if (primaryAttack == null
                || primaryAttack.Attacker is not GameLiving attacker
                || primaryAttack.Target is not GameNPC primaryTarget
                || !primaryAttack.IsMeleeAttack
                || primaryAttack.AttackResult is not eAttackResult.HitUnstyled and not eAttackResult.HitStyle
                || primaryAttack.Damage + primaryAttack.CriticalDamage <= 0)
            {
                return;
            }

            // Players cleave, and so do their pets: a pet's hits count for its owner.
            GamePlayer owner = attacker as GamePlayer
                ?? ((attacker as GameNPC)?.Brain as IControlledBrain)?.GetPlayerOwner();
            if (owner == null)
                return;

            // Ordinary melee hits never acquire the trial service's global lock.
            TimeTrialRunState run = (attacker.CurrentRegion as TimeTrialInstance)?.Run;

            if (run == null
                || run.Status != StatusRunning
                || !run.ReturnLocations.ContainsKey(owner.ObjectId)
                || run.Definition.MeleeCleaveRadius <= 0
                || !run.ObjectiveMobs.Contains(primaryTarget))
            {
                return;
            }

            foreach (GameNPC cleaveTarget in attacker.GetNPCsInRadius(run.Definition.MeleeCleaveRadius))
            {
                if (cleaveTarget == null
                    || cleaveTarget == primaryTarget
                    || !cleaveTarget.IsAlive
                    || cleaveTarget.CurrentRegionID != primaryTarget.CurrentRegionID
                    || !run.ObjectiveMobs.Contains(cleaveTarget))
                {
                    continue;
                }

                AttackData cleaveAttack = new()
                {
                    Attacker = primaryAttack.Attacker,
                    Target = cleaveTarget,
                    OriginalTarget = primaryTarget,
                    DamageType = primaryAttack.DamageType,
                    AttackType = primaryAttack.AttackType,
                    AttackResult = primaryAttack.AttackResult,
                    Damage = primaryAttack.Damage,
                    BaseDamage = primaryAttack.BaseDamage,
                    StyleDamage = primaryAttack.StyleDamage,
                    BaseDamageCap = primaryAttack.BaseDamageCap,
                    CriticalDamage = primaryAttack.CriticalDamage,
                    CriticalChance = primaryAttack.CriticalChance,
                    Weapon = primaryAttack.Weapon,
                    Interval = primaryAttack.Interval,
                    Style = primaryAttack.Style,
                    StyleEffects = primaryAttack.StyleEffects,
                    CausesCombat = true,
                    ArmorHitLocation = primaryAttack.ArmorHitLocation,
                    Modifier = primaryAttack.Modifier,
                    AnimationId = primaryAttack.AnimationId
                };

                // Each secondary mob flinches and shows a slash, so it is clear what the cleave caught.
                foreach (GamePlayer viewer in cleaveTarget.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    viewer.Out.SendCombatAnimation(null, cleaveTarget, 0, 0, 0, 0, 0x0A, cleaveTarget.HealthPercent);
                    viewer.Out.SendSpellEffectAnimation(attacker, cleaveTarget, MeleeCleaveEffectId, 0, false, 1);
                }

                cleaveTarget.OnAttackedByEnemy(cleaveAttack);
                primaryAttack.Attacker.DealDamage(cleaveAttack);
                SendMeleeCleaveHitMessage(owner, attacker, cleaveAttack);
            }
        }

        private static void SendMeleeCleaveHitMessage(GamePlayer attacker, GameLiving striker, AttackData cleaveAttack)
        {
            if (attacker?.Out == null || cleaveAttack?.Target == null)
                return;

            // A pet's cleave is reported to its owner by the pet's name.
            if (striker != attacker)
            {
                attacker.Out.SendMessage(
                    $"Your {striker.Name}'s cleave hits {cleaveAttack.Target.GetName(0, false)} for {cleaveAttack.Damage + cleaveAttack.CriticalDamage} damage!",
                    eChatType.CT_YouHit,
                    eChatLoc.CL_SystemWindow);
                return;
            }

            string weaponName = cleaveAttack.Weapon == null
                ? "your weapon"
                : $"your {GlobalConstants.NameToShortName(cleaveAttack.Weapon.Name)}";
            string modMessage = cleaveAttack.Modifier == 0 ? string.Empty : $" ({(cleaveAttack.Modifier > 0 ? "+" : string.Empty)}{cleaveAttack.Modifier})";

            attacker.Out.SendMessage(
                $"Your cleave hits {cleaveAttack.Target.GetName(0, false)} with {weaponName} for {cleaveAttack.Damage}{modMessage} damage!",
                eChatType.CT_YouHit,
                eChatLoc.CL_SystemWindow);

            if (cleaveAttack.CriticalDamage > 0)
            {
                attacker.Out.SendMessage(
                    $"Your cleave critically hits {cleaveAttack.Target.GetName(0, false)} for an additional {cleaveAttack.CriticalDamage} damage! ({cleaveAttack.CriticalChance}%)",
                    eChatType.CT_YouHit,
                    eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>Marks which of <paramref name="players"/> are in a run, under one lock.</summary>
        public void GetInTrial(IReadOnlyList<GamePlayer> players, Span<bool> inTrial)
        {
            lock (_sync)
                for (int i = 0; i < players.Count; i++)
                    inTrial[i] = players[i] != null && _activeRunsByPlayerId.ContainsKey(players[i].ObjectId);
        }

        private string FindActiveParticipantName(IEnumerable<GamePlayer> participants)
        {
            foreach (GamePlayer participant in participants)
            {
                if (participant != null && _activeRunsByPlayerId.ContainsKey(participant.ObjectId))
                    return participant.Name;
            }

            return null;
        }

        private void EnsureDefinitionsLoaded()
        {
            if (_definitionsLoaded)
                return;

            lock (_sync)
            {
                if (_definitionsLoaded)
                    return;

                EnsureDefaultDefinitionExists();
                if (HoldTheCampEnabled)
                    EnsureHoldTheCampDefinitionsExist();
                AbandonStaleRuns();

                List<DbTimeTrialDefinition> dbDefinitions = GameServer.Database.SelectObjects<DbTimeTrialDefinition>(
                    DB.Column(nameof(DbTimeTrialDefinition.Enabled)).IsEqualTo(true));

                _definitions.Clear();
                foreach (DbTimeTrialDefinition dbDefinition in dbDefinitions)
                {
                    if (!HoldTheCampEnabled && HoldTheCampDefinitionIds.Contains(dbDefinition.DefinitionId))
                        continue;
                    TimeTrialDefinition definition = TimeTrialDefinition.FromDatabase(dbDefinition);
                    _definitions[definition.DefinitionId] = definition;
                }

                _definitionsLoaded = true;
            }
        }

        private static void EnsureDefaultDefinitionExists()
        {
            DbTimeTrialDefinition existing = GameServer.Database.SelectObject<DbTimeTrialDefinition>(
                DB.Column(nameof(DbTimeTrialDefinition.DefinitionId)).IsEqualTo(DefaultDefinitionId));

            if (existing != null)
                return;

            GameServer.Database.AddObject(new DbTimeTrialDefinition
            {
                DefinitionId = DefaultDefinitionId,
                WeekKey = string.Empty,
                DisplayName = "Clear nisse's Lair",
                Realm = (int)eRealm.None, // open to every realm
                SourceRegionId = 0,
                SourceZoneId = 129,
                ObjectiveType = ObjectiveKillAllMobs,
                DownlevelTo = 0,
                MeleeCleaveRadius = 300,
                RulesetKey = "nisse_lair_melee_cleave_300_mob_plus_38_half_named_max_5",
                RulesetJson = "{\"minPlayers\":1,\"maxPlayers\":5,\"mobLevelBonus\":38,\"mobKeepPercent\":50,\"entryPosition\":{\"x\":34693,\"y\":33173,\"z\":16447,\"heading\":1039},\"mechanics\":[{\"type\":\"melee_cleave\",\"radius\":300}]}",
                Enabled = true,
                CreatedAt = DateTime.UtcNow
            });
        }

        // Hold the Camp: a 1-2 player wave defence against one realm's raiders. Positions
        // are real spawn points of the wave monster (from the mob table), about 2000 units
        // apart on level ground; the player faces the enemy approach.
        // Hold the Camp (the wave-survival trials) is off until it has been playtested. While off it
        // is neither seeded nor loaded, so servers that already have its rows stop offering it too.
        // Set to true to bring it back; nothing else needs undoing.
        private const bool HoldTheCampEnabled = false;
        private static readonly HashSet<string> HoldTheCampDefinitionIds = new(StringComparer.OrdinalIgnoreCase)
        {
            "albion_hold_the_camp", "midgard_hold_the_camp", "hibernia_hold_the_camp"
        };

        private static void EnsureHoldTheCampDefinitionsExist()
        {
            SeedHoldTheCamp("albion_hold_the_camp", "Hold the Camp: Hadrian's Wall", eRealm.Albion, 239, 15, "pictish warrior",
                new TimeTrialPosition { X = 658634, Y = 305529, Z = 4255, Heading = 3846 },
                new TimeTrialPosition { X = 659383, Y = 307385, Z = 4251, Heading = 1950 });
            SeedHoldTheCamp("midgard_hold_the_camp", "Hold the Camp: Malmohus", eRealm.Midgard, 240, 116, "drakulv axehand",
                new TimeTrialPosition { X = 717844, Y = 992392, Z = 2824, Heading = 2163 },
                new TimeTrialPosition { X = 718194, Y = 990424, Z = 2824, Heading = 3098 });
            SeedHoldTheCamp("hibernia_hold_the_camp", "Hold the Camp: Breifine", eRealm.Hibernia, 241, 212, "fomorian gehk",
                new TimeTrialPosition { X = 438001, Y = 408605, Z = 4472, Heading = 33 },
                new TimeTrialPosition { X = 437882, Y = 410935, Z = 4462, Heading = 308 });
        }

        private static void SeedHoldTheCamp(string definitionId, string displayName, eRealm realm, int regionId, int zoneId,
            string monster, TimeTrialPosition entry, TimeTrialPosition spawn)
        {
            if (GameServer.Database.SelectObject<DbTimeTrialDefinition>(
                DB.Column(nameof(DbTimeTrialDefinition.DefinitionId)).IsEqualTo(definitionId)) != null)
                return;

            GameServer.Database.AddObject(new DbTimeTrialDefinition
            {
                DefinitionId = definitionId,
                WeekKey = string.Empty,
                DisplayName = displayName,
                Realm = (int)realm,
                SourceRegionId = regionId,
                SourceZoneId = zoneId,
                ObjectiveType = "wave_survival",
                RulesetKey = $"{definitionId}_v1",
                RulesetJson = HoldTheCampRules(monster, entry, spawn),
                Enabled = true,
                CreatedAt = DateTime.UtcNow
            });
        }

        // 15 waves of two raiders, one level stronger each wave (46 up to 60), with a short
        // breather between waves: about 15 minutes for a group that clears every wave.
        public static string HoldTheCampRules(string monster, TimeTrialPosition entry, TimeTrialPosition spawn) =>
            Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                minPlayers = 1,
                maxPlayers = 2,
                minLevel = 45,
                mobLevel = 46,
                objectiveNameContains = monster,
                timeLimitSeconds = 1200,
                waveCount = 15,
                waveInitialMobs = 2,
                waveMobsAdded = 0,
                waveLevelIncrease = 1,
                wavePreparationSeconds = 30,
                waveBreakSeconds = 15,
                waveEntry = new { x = entry.X, y = entry.Y, z = entry.Z, heading = entry.Heading },
                waveSpawn = new { x = spawn.X, y = spawn.Y, z = spawn.Z, heading = spawn.Heading },
                gold = 15,
                silver = 11,
                bronze = 7
            });

        private static void AbandonStaleRuns()
        {
            List<DbTimeTrialRun> staleRuns = GameServer.Database.SelectObjects<DbTimeTrialRun>(
                DB.Column(nameof(DbTimeTrialRun.Status)).IsEqualTo(StatusRunning));

            if (staleRuns.Count <= 0)
                return;

            foreach (DbTimeTrialRun staleRun in staleRuns)
            {
                staleRun.Status = StatusAbandoned;
                staleRun.DisqualifiedReason = "Server restarted before completion.";
            }

            GameServer.Database.SaveObject(staleRuns);
        }

        private static bool ResolveSourceRegionAndZone(TimeTrialDefinition definition, out ushort sourceRegionId, out ushort sourceZoneId, out string error)
        {
            sourceRegionId = 0;
            sourceZoneId = (ushort)Math.Max(0, definition.SourceZoneId);
            error = string.Empty;

            if (definition.SourceRegionId > 0)
            {
                sourceRegionId = (ushort)definition.SourceRegionId;
                if (WorldMgr.GetRegion(sourceRegionId) == null)
                {
                    error = $"Source region {sourceRegionId} was not found.";
                    return false;
                }

                if (sourceZoneId == 0 && WorldMgr.ZonesData.TryGetValue(sourceRegionId, out List<ZoneData> regionZones) && regionZones.Count > 0)
                    sourceZoneId = regionZones[0].ZoneID;

                return true;
            }

            ushort targetZoneId = sourceZoneId;
            foreach (KeyValuePair<ushort, List<ZoneData>> pair in WorldMgr.ZonesData)
            {
                ZoneData zoneData = pair.Value.FirstOrDefault(zone => zone.ZoneID == targetZoneId);
                if (zoneData == null)
                    continue;

                sourceRegionId = zoneData.RegionID;
                sourceZoneId = zoneData.ZoneID;
                return true;
            }

            ushort regionCandidate = sourceZoneId;
            if (WorldMgr.GetRegion(regionCandidate) != null)
            {
                sourceRegionId = regionCandidate;
                if (WorldMgr.ZonesData.TryGetValue(sourceRegionId, out List<ZoneData> regionZones) && regionZones.Count > 0)
                    sourceZoneId = regionZones[0].ZoneID;
                else
                    sourceZoneId = 0;

                return true;
            }

            error = $"Could not resolve source zone {definition.SourceZoneId}.";
            return false;
        }

        private static List<GamePlayer> GetEligibleParticipants(GamePlayer leader)
        {
            if (leader.Group == null)
                return new List<GamePlayer> { leader };

            return leader.Group.GetPlayersInTheGroup()
                .Where(player => player != null
                    && player.Client != null
                    && player.Realm == leader.Realm
                    && player.CurrentRegionID == leader.CurrentRegionID
                    && player.IsAlive
                    && player.IsWithinRadius(leader, WorldMgr.MAX_EXPFORKILL_DISTANCE))
                .Distinct()
                .ToList();
        }

        private static TimeTrialRunState CreateRunState(TimeTrialDefinition definition, TimeTrialInstance instance, GamePlayer leader, List<GamePlayer> participants)
        {
            DateTime now = DateTime.UtcNow;
            string runId = Guid.NewGuid().ToString("N");
            DbTimeTrialRun dbRun = new()
            {
                RunId = runId,
                DefinitionId = definition.DefinitionId,
                WeekKey = string.Empty,
                RulesetKey = definition.RulesetKey,
                DisplayName = definition.DisplayName,
                ObjectiveType = definition.ObjectiveType,
                Realm = (int)leader.Realm,
                LeaderCharacterId = leader.ObjectId,
                LeaderName = leader.Name,
                GroupSize = participants.Count,
                BotCount = participants.Count(participant => participant is Bots.BotPlayer),
                InstanceRegionId = instance.ID,
                StartedAt = now,
                CompletedAt = DateTime.MinValue,
                DurationMilliseconds = 0,
                Status = StatusRunning,
                TotalMobs = instance.ObjectiveMobs.Count,
                KilledMobs = 0,
                DisqualifiedReason = string.Empty
            };

            List<DbTimeTrialRunParticipant> dbParticipants = participants.Select(participant => new DbTimeTrialRunParticipant
            {
                ParticipantId = $"{runId}:{participant.ObjectId}",
                RunId = runId,
                CharacterId = participant.ObjectId,
                CharacterName = participant.Name,
                ClassId = participant.CharacterClass?.ID ?? 0,
                Level = participant.Level,
                Realm = (int)participant.Realm,
                JoinedAt = now,
                Completed = false
            }).ToList();

            return new TimeTrialRunState
            {
                RunId = runId,
                Definition = definition,
                Instance = instance,
                Status = StatusRunning,
                StartedAt = now,
                StartedTick = GameLoop.GameLoopTime,
                Starting = true,
                DbRun = dbRun,
                DbParticipants = dbParticipants,
                Participants = participants.ToList(),
                ObjectiveMobs = new HashSet<GameNPC>(instance.ObjectiveMobs),
                KilledObjectiveMobs = new HashSet<GameNPC>()
            };
        }

        private static void PersistRunStart(TimeTrialRunState run)
        {
            // The run id is made here, so nothing on the loop needs these rows to exist yet.
            // Every later save of them waits for the inserts first (WaitForRunStartPersisted).
            DbTimeTrialRun dbRun = run.DbRun;
            DbTimeTrialRunParticipant[] participants = run.DbParticipants.ToArray();
            run.StartPersisted = Task.Run(() =>
            {
                try
                {
                    GameServer.Database.AddObject(dbRun);
                    GameServer.Database.AddObject(participants);
                }
                catch (Exception ex)
                {
                    if (log.IsErrorEnabled)
                        log.Error($"Could not save the start of Time Trial run {dbRun.RunId}.", ex);
                }
            });
        }

        // Called before a run's rows are changed for saving: an insert finishing after the
        // change would mark them clean, and the save would then skip them.
        private static void WaitForRunStartPersisted(TimeTrialRunState run)
        {
            Task started = run.StartPersisted;
            if (started != null && !started.IsCompleted)
                started.Wait();
        }

        private void CompleteRun(
            TimeTrialRunState run,
            long? completedTick = null,
            string endReason = "Objective completed.",
            long penaltyMilliseconds = 0,
            int forfeitedMobs = 0)
        {
            if (run.Status != StatusRunning)
                return;

            WaitForRunStartPersisted(run);
            DateTime completedAt = DateTime.UtcNow;
            TimeSpan duration = TimeSpan.FromMilliseconds(Math.Max(0, (completedTick ?? GameLoop.GameLoopTime) - run.StartedTick));
            if (run.Definition.ObjectiveType == "kill_count")
                duration = TimeSpan.FromSeconds(run.Definition.Rules.TimeLimitSeconds);
            penaltyMilliseconds = Math.Max(0, penaltyMilliseconds);
            duration += TimeSpan.FromMilliseconds(penaltyMilliseconds);
            run.Status = StatusCompleted;
            run.ObjectiveMapMarkers = Array.Empty<BTUIMapMarker>();
            run.DbRun.Status = run.GmAssisted ? StatusDisqualified : StatusCompleted;
            if (run.GmAssisted)
                run.DbRun.DisqualifiedReason = "GM-assisted Time Trial.";
            run.DbRun.CompletedAt = completedAt;
            run.DbRun.DurationMilliseconds = (long)duration.TotalMilliseconds;
            run.DbRun.EndReason = endReason;
            run.DbRun.PenaltyMilliseconds = penaltyMilliseconds;
            run.DbRun.ForfeitedMobs = Math.Max(0, forfeitedMobs);
            if (run.Definition.ObjectiveType != "wave_survival")
                run.DbRun.KilledMobs = run.KilledObjectiveMobs.Count;
            GameServer.Database.SaveObject(run.DbRun);

            foreach (DbTimeTrialRunParticipant participant in run.DbParticipants)
                participant.Completed = run.Participants.Exists(player => player.ObjectId == participant.CharacterId && player.CurrentRegion == run.Instance);

            GameServer.Database.SaveObject(run.DbParticipants);
            _leaderboardCache.Clear();

            Broadcast(run, $"Time Trial complete: {run.Definition.DisplayName} in {FormatDuration(duration)}. {endReason} {run.DbRun.KilledMobs} kills."
                + (run.Definition.ObjectiveType == "wave_survival" ? $" {run.DbRun.WavesCompleted} waves cleared." : string.Empty)
                + (run.GmAssisted ? " GM-assisted: no medal or leaderboard rank."
                    : $" Medal: {run.Definition.Rules.GetMedal(run.Definition.ObjectiveType, (long)duration.TotalMilliseconds, run.DbRun.KilledMobs, run.DbRun.WavesCompleted)}."));
            Broadcast(run, LeaveHint);
            NotifyJournalRefresh(run);
            if (run.Definition.ObjectiveType == "wave_survival")
                run.Instance?.ClearWave();
            run.Instance?.BeginDelayCloseCountdown(2);
        }

        private static void MarkRunAbandoned(TimeTrialRunState run, string reason)
        {
            if (run.Status != StatusRunning)
                return;

            WaitForRunStartPersisted(run);
            run.ObjectiveMapMarkers = Array.Empty<BTUIMapMarker>();

            run.Status = StatusAbandoned;
            run.DbRun.Status = StatusAbandoned;
            run.DbRun.DisqualifiedReason = reason ?? string.Empty;
            if (run.Definition.ObjectiveType != "wave_survival")
                run.DbRun.KilledMobs = run.KilledObjectiveMobs.Count;
            run.DbRun.EndReason = reason ?? string.Empty;
            if (run.Definition.ObjectiveType == "wave_survival")
                run.Instance?.ClearWave();
            GameServer.Database.SaveObject(run.DbRun);
            NotifyJournalRefresh(run);
        }

        private void CleanupRun(TimeTrialRunState run)
        {
            if (run == null)
                return;

            if (run.Status == StatusRunning)
                MarkRunAbandoned(run, "The instance closed before completion.");

            TimeTrialInstance instance = run.Instance;

            lock (_sync)
            {
                _activeRunsByRegion.Remove((ushort)run.DbRun.InstanceRegionId);
                foreach (GamePlayer participant in run.Participants)
                {
                    if (participant != null && _activeRunsByPlayerId.TryGetValue(participant.ObjectId, out TimeTrialRunState active) && active == run)
                        _activeRunsByPlayerId.Remove(participant.ObjectId);
                }

                // No caller may enter or act on this run after its instance has collapsed.
                // Detaching here releases the instance -> run -> player graph immediately.
                if (instance?.Run == run)
                    instance.Run = null;
            }

            lock (run.AuditSync)
            {
                run.PendingEntryPlayerIds.Clear();
                run.EnteredAuditPlayerIds.Clear();
            }

            run.Participants.Clear();
            run.Participants.TrimExcess();
            run.DbParticipants.Clear();
            run.DbParticipants.TrimExcess();
            run.ReturnLocations.Clear();
            run.ObjectiveMobs.Clear();
            run.KilledObjectiveMobs.Clear();
            run.PendingGmKills.Clear();
            run.ObjectiveMapMarkers = Array.Empty<BTUIMapMarker>();
            run.Instance = null;
            run.StartPersisted = null;
        }

        private void MaintainActiveRuns()
        {
            _runSnapshot.Clear();
            lock (_sync)
            {
                foreach (TimeTrialRunState active in _activeRunsByRegion.Values)
                    _runSnapshot.Add(active);
            }

            foreach (TimeTrialRunState run in _runSnapshot)
            {
                if (run.Starting)
                    continue;
                PruneDisconnectedEntrants(run);
                CloseRunIfEmpty(run);
                if (run.Collapsed)
                    continue;
                if (run.Status != StatusRunning)
                    continue;
                if (ExpirePortalEntry(run) || run.AwaitingFirstEntry)
                    continue;
                if (HasTimeExpired(run))
                {
                    FinishAtTimeLimit(run);
                    continue;
                }

                if (run.Definition.ObjectiveType == "wave_survival")
                    AdvanceWaves(run);
                RefreshObjectiveMapMarkers(run);
            }
        }

        // Players' map updates run on parallel client threads and only read this array,
        // so they never walk the objective sets that kills change on this service's tick.
        // Once per tick, however many monsters died in it (a cleave can kill several at once):
        // rebuild the dots of trials with kills and push them to members inside with the map open.
        private void PushKilledDots()
        {
            _runSnapshot.Clear();
            lock (_sync)
                foreach (TimeTrialRunState active in _activeRunsByRegion.Values)
                    if (active.MapMarkersDirty)
                        _runSnapshot.Add(active);

            foreach (TimeTrialRunState run in _runSnapshot)
            {
                run.MapMarkersDirty = false;
                if (run.Status != StatusRunning)
                    continue;
                RefreshObjectiveMapMarkers(run);
                foreach (GamePlayer participant in run.Participants)
                    if (participant is BTPlayer btPlayer && participant.CurrentRegion == run.Instance)
                        btPlayer.UpdateMapMarkers();
            }
        }

        private static void RefreshObjectiveMapMarkers(TimeTrialRunState run)
        {
            // Only a real client's map reads these dots. Bot groups run trials constantly, and a fresh set
            // of markers every second and every kill for nobody to read was the top source of garbage
            // on the game loop in a gc-verbose trace. A player joining gets them at the next maintenance.
            if (!HasRealParticipant(run))
            {
                run.ObjectiveMapMarkers = Array.Empty<BTUIMapMarker>();
                return;
            }

            List<BTUIMapMarker> markers = new(run.ObjectiveMobs.Count);
            foreach (GameNPC mob in run.ObjectiveMobs)
            {
                if (mob == null || !mob.IsAlive || mob.ObjectState != GameObject.eObjectState.Active
                    || run.KilledObjectiveMobs.Contains(mob))
                    continue;
                Zone zone = mob.CurrentZone;
                if (zone == null)
                    continue;
                markers.Add(new BTUIMapMarker
                {
                    id = $"trial_mob_{mob.ObjectID}",
                    type = EMapMarkerType.TrialMob.GetStringValue(),
                    x = mob.X - zone.XOffset,
                    y = mob.Y - zone.YOffset,
                    z = mob.Z,
                    zoneId = zone.ZoneSkinID
                });
            }
            run.ObjectiveMapMarkers = markers.ToArray();
        }

        private static bool HasRealParticipant(TimeTrialRunState run)
        {
            lock (run.AuditSync)
            {
                foreach (GamePlayer participant in run.Participants)
                    if (participant != null && participant is not Commands.FakePlayer)
                        return true;
            }
            return false;
        }

        // Members who have not come through the portal by the deadline are left behind, so waves
        // can begin; if nobody came at all, the trial is cancelled. Returns whether it was cancelled.
        private bool ExpirePortalEntry(TimeTrialRunState run)
        {
            if (run.PortalDeadlineTick == 0 || GameLoop.GameLoopTime < run.PortalDeadlineTick)
                return false;
            run.PortalDeadlineTick = 0;
            lock (run.AuditSync)
                run.PendingEntryPlayerIds.Clear();
            if (!run.AwaitingFirstEntry)
                return false;

            Broadcast(run, "Your Time Trial was cancelled: nobody entered the portal in time.");
            MarkRunAbandoned(run, "Nobody entered through the portal in time.");
            CloseRunIfEmpty(run);
            return true;
        }

        private static void PruneDisconnectedEntrants(TimeTrialRunState run)
        {
            lock (run.AuditSync)
            {
                foreach (GamePlayer participant in run.Participants)
                {
                    if (participant == null || !run.PendingEntryPlayerIds.Contains(participant.ObjectId))
                        continue;
                    GameClient client = participant.Client;
                    if (participant.ObjectState == GameObject.eObjectState.Deleted || client == null
                        || client.ClientState == GameClient.eClientState.Disconnected
                        || client.ClientState == GameClient.eClientState.NotConnected
                        || client.ClientState == GameClient.eClientState.CharScreen)
                        run.PendingEntryPlayerIds.Remove(participant.ObjectId);
                }
            }
        }

        private void AdvanceWaves(TimeTrialRunState run)
        {
            lock (run.AuditSync)
                if (run.PendingEntryPlayerIds.Count > 0)
                    return;

            GamePlayer target = null;
            foreach (GamePlayer participant in run.Participants)
            {
                if (participant.CurrentRegion == run.Instance && participant.IsAlive
                    && participant.ObjectState == GameObject.eObjectState.Active)
                {
                    target = participant;
                    break;
                }
            }
            if (target == null)
            {
                CompleteRun(run, null, "Group defeated.");
                return;
            }

            long now = GameLoop.GameLoopTime;
            if (!run.Waves.Ready)
            {
                run.Waves.Prepare(now, run.Definition.Rules);
                Broadcast(run, $"Prepare for wave 1 in {run.Definition.Rules.WavePreparationSeconds} seconds.");
            }
            if (!run.Waves.TryStartWave(now, run.Definition.Rules))
                return;

            try
            {
                if (!run.Instance.SpawnWave(run.Waves.CurrentWave))
                    throw new InvalidOperationException("Could not spawn a complete wave.");
                run.ObjectiveMobs.Clear();
                run.KilledObjectiveMobs.Clear();
                run.PendingGmKills.Clear();
                foreach (GameNPC mob in run.Instance.ObjectiveMobs)
                {
                    run.ObjectiveMobs.Add(mob);
                    if (mob.Brain is StandardMobBrain brain)
                        brain.AddToAggroList(target, 1);
                }
                run.DbRun.TotalMobs += run.Instance.ObjectiveMobs.Count;
                Broadcast(run, $"Wave {run.Waves.CurrentWave}/{run.Definition.Rules.WaveCount}: {run.Waves.RemainingMobs} enemies incoming!");
            }
            catch (Exception ex)
            {
                log.Error($"Time Trial {run.RunId} failed to spawn a wave.", ex);
                MarkRunAbandoned(run, "Wave spawning failed.");
                Broadcast(run, "The wave could not start. The trial has ended; use /timetrial leave to return.");
            }
        }

        private static bool HasTimeExpired(TimeTrialRunState run, long? eventTick = null)
        {
            long limit = run.Definition.Rules.TimeLimitSeconds * 1000L;
            long elapsed = Math.Max(0, (eventTick ?? GameLoop.GameLoopTime) - run.StartedTick);
            return limit > 0 && (run.Definition.ObjectiveType != "kill_all_mobs" ? elapsed >= limit : elapsed > limit);
        }

        private void FinishAtTimeLimit(TimeTrialRunState run)
        {
            if (run.Definition.ObjectiveType == "kill_count" || run.Definition.ObjectiveType == "wave_survival")
                CompleteRun(run, run.StartedTick + run.Definition.Rules.TimeLimitSeconds * 1000L, "Time limit reached.");
            else if (run.Status == StatusRunning)
            {
                MarkRunAbandoned(run, "Time limit reached.");
                Broadcast(run, $"Time Trial ended: time limit reached. {LeaveHint}");
                run.Instance?.BeginDelayCloseCountdown(2);
            }
        }

        private static void Broadcast(TimeTrialRunState run, string message)
        {
            foreach (GamePlayer participant in run.Participants)
                participant?.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void NotifyJournalRefresh(TimeTrialRunState run)
        {
            foreach (GamePlayer participant in run.Participants)
                (participant as BTPlayer)?.WebSocket?.SendRefetchQuests();
        }

        private static void NotifyJournalProgress(TimeTrialRunState run)
        {
            foreach (GamePlayer participant in run.Participants)
                if (participant is BTPlayer btPlayer && participant.CurrentRegion == run.Instance)
                    btPlayer.WebSocket?.SendTimeTrialQuestProgress(run.DbRun.KilledMobs,
                        run.DbRun.TotalMobs, run.DbRun.WavesCompleted, run.Definition.Rules.WaveCount,
                        run.Definition.ObjectiveType);
        }

        public static string FormatDuration(TimeSpan duration)
        {
            if (duration.TotalHours >= 1)
                return $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}.{duration.Milliseconds:000}";

            return $"{duration.Minutes:00}:{duration.Seconds:00}.{duration.Milliseconds:000}";
        }
    }

    public sealed class TimeTrialDefinition
    {
        public string DefinitionId { get; set; }
        public string WeekKey { get; set; }
        public DateTime StartsAtUtc { get; set; }
        public DateTime EndsAtUtc { get; set; }
        public string DisplayName { get; set; }
        /// <summary>The realm this trial is for; <see cref="eRealm.None"/> opens it to every realm.</summary>
        public eRealm Realm { get; set; }

        public bool IsOpenTo(eRealm realm) => Realm == eRealm.None || Realm == realm;
        public int SourceRegionId { get; set; }
        public int SourceZoneId { get; set; }
        public string ObjectiveType { get; set; }
        public int MeleeCleaveRadius { get; set; }
        public string RulesetKey { get; set; }
        public string RulesetJson { get; set; }
        public bool Enabled { get; set; }
        public TimeTrialRules Rules { get; set; } = new();

        public bool IsAvailableAt(DateTime utcNow)
        {
            // Legacy weekly definitions must be migrated to explicit dates before activation.
            if (!Enabled || !string.IsNullOrWhiteSpace(WeekKey)
                || (StartsAtUtc != DateTime.MinValue && EndsAtUtc != DateTime.MinValue && EndsAtUtc <= StartsAtUtc))
                return false;

            return (StartsAtUtc == DateTime.MinValue || utcNow >= StartsAtUtc)
                && (EndsAtUtc == DateTime.MinValue || utcNow < EndsAtUtc);
        }

        public static TimeTrialDefinition FromDatabase(DbTimeTrialDefinition dbDefinition)
        {
            TimeTrialRules rules = TimeTrialRules.Parse(dbDefinition.RulesetJson);
            // Existing installations already have this seed row; enforce its group size
            // without rewriting a live definition during startup.
            bool isNisse = string.Equals(dbDefinition.DefinitionId, "midgard_nisses_lair_clear", StringComparison.OrdinalIgnoreCase);
            string rulesetKey = dbDefinition.RulesetKey ?? string.Empty;
            if (isNisse)
            {
                rules.MinPlayers = 1;
                rules.MaxPlayers = 5;
                rules.MobLevelBonus = 38;
                // Half the ordinary monsters; every named one stays.
                rules.MobKeepPercent = 50;
                // The normal dungeon entrance (production zonepoint 40) also applies to older seed rows.
                rules.EntryPosition = new TimeTrialPosition { X = 34693, Y = 33173, Z = 16447, Heading = 1039 };
                // New key: runs with half the monsters at +38 are ranked apart from earlier runs.
                rulesetKey = "nisse_lair_melee_cleave_300_mob_plus_38_half_named_max_5";
            }
            // Existing Nisse rows were seeded as Midgard-only; the trial is open to every realm.
            eRealm realm = isNisse ? eRealm.None : (eRealm)dbDefinition.Realm;
            return new TimeTrialDefinition
            {
                DefinitionId = dbDefinition.DefinitionId,
                WeekKey = dbDefinition.WeekKey ?? string.Empty,
                StartsAtUtc = ReadScheduleBound(dbDefinition.StartsAtUtc),
                EndsAtUtc = ReadScheduleBound(dbDefinition.EndsAtUtc),
                DisplayName = dbDefinition.DisplayName,
                Realm = realm,
                SourceRegionId = dbDefinition.SourceRegionId,
                SourceZoneId = dbDefinition.SourceZoneId,
                ObjectiveType = dbDefinition.ObjectiveType,
                MeleeCleaveRadius = dbDefinition.MeleeCleaveRadius,
                RulesetKey = rulesetKey,
                RulesetJson = dbDefinition.RulesetJson,
                Enabled = dbDefinition.Enabled,
                Rules = rules
            };
        }

        private static DateTime ReadScheduleBound(DateTime value)
        {
            return value == DateTime.MinValue || value == DbTimeTrialDefinition.UnboundedScheduleValue
                ? DateTime.MinValue
                : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }
    }

    public sealed class TimeTrialRunState
    {
        public string RunId { get; set; }
        public TimeTrialDefinition Definition { get; set; }
        public TimeTrialInstance Instance { get; set; }
        public string Status { get; set; }
        public DateTime StartedAt { get; set; }
        public long StartedTick { get; set; }
        public DbTimeTrialRun DbRun { get; set; }
        public List<DbTimeTrialRunParticipant> DbParticipants { get; set; } = new();
        /// <summary>The background insert of the run's start rows; see PersistRunStart.</summary>
        internal Task StartPersisted { get; set; }
        public List<GamePlayer> Participants { get; set; } = new();
        public bool ExitRequested { get; set; }
        public bool Starting { get; set; }
        public string ExitRequestedBy { get; set; }
        public bool Collapsed { get; set; }
        public object AuditSync { get; } = new();
        public HashSet<string> PendingEntryPlayerIds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> EnteredAuditPlayerIds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, GameLocation> ReturnLocations { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<GameNPC> ObjectiveMobs { get; set; } = new();
        public HashSet<GameNPC> KilledObjectiveMobs { get; set; } = new();
        public HashSet<GameNPC> PendingGmKills { get; } = new();
        public bool GmAssisted { get; set; }
        /// <summary>Red map dots for the living objective monsters, rebuilt each second by the service.</summary>
        public BTUIMapMarker[] ObjectiveMapMarkers { get; set; } = Array.Empty<BTUIMapMarker>();
        /// <summary>An objective monster died this tick; its dot is pushed off members' maps at the tick's end.</summary>
        public bool MapMarkersDirty { get; set; }
        /// <summary>Prepared but nobody has come through the portal yet; the clock is not running.</summary>
        public bool AwaitingFirstEntry { get; set; }
        /// <summary>Game loop time after which members who have not entered are left behind.</summary>
        public long PortalDeadlineTick { get; set; }
        public TimeTrialWaveProgress Waves { get; } = new();
    }

    public sealed class TimeTrialLeaderboardEntry
    {
        public int Rank { get; set; }
        public string RunId { get; set; }
        public string DefinitionId { get; set; }
        public string DisplayName { get; set; }
        public string LeaderName { get; set; }
        public int GroupSize { get; set; }
        /// <summary>How many of <see cref="GroupSize"/> were companion bots; bot-assisted runs are tagged on the board.</summary>
        public int BotCount { get; set; }
        public int KilledMobs { get; set; }
        public long DurationMilliseconds { get; set; }
        public string Duration { get; set; }
        public DateTime CompletedAt { get; set; }
        public List<string> ParticipantNames { get; set; } = new();
        public string ObjectiveType { get; set; }
        public int WavesCompleted { get; set; }
        public string EndReason { get; set; }
        public int ForfeitedMobs { get; set; }
        public long PenaltyMilliseconds { get; set; }
    }

    public readonly record struct TimeTrialJournalProgress(
        string DisplayName, string ObjectiveType, int KilledMobs, int TotalMobs,
        int WavesCompleted, int WaveCount);
}
