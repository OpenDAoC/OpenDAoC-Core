using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading;
using Blackthorn.GS;
using DOL.Database;
using DOL.Events;
using DOL.GS.Quests;
using DOL.GS.Commands;

namespace DOL.GS.Bots
{
    public sealed partial class BotParty
    {
        private const long QuestStallMilliseconds = 3 * 60_000;
        private const long QuestRetryMilliseconds = 10 * 60_000;
        private const long DeferredQuestPruneIntervalMilliseconds = 60_000;
        private readonly Dictionary<int, long> _deferredQuests = new();
        private long _nextDeferredQuestPrune;
        private readonly HashSet<BotPlayer> _questParticipants = new();
        private const long QuestAcceptGiveUpMilliseconds = 45_000;
        private BotPlayer _acceptingMember;
        private long _acceptingSince;
        private int _questId;
        private RewardQuestTemplate _questTemplate;
        private long _nextQuestSearch;
        private long _questProgressAt;
        private long _nextQuestAction;
        private int _questProgress;
        private GameNPC _questTarget;
        private GameNPC _questInteractionNpc;
        private BotPlayer _questInteractionMember;
        private DQRQuestGoal _questCombatGoal;
        private PlayerRewardQuestProgress _questCombatProgress;
        private GameNPC _areaQuestStarter;
        private string _questStatus = "looking for quests";
        private long _nextQuestUpdate;
        private readonly BotHuntingExperience _huntingExperience = new();
        private long _pendingHuntingExperience;
        private readonly HashSet<int> _consideredQuestIds = new();
        private readonly HashSet<int> _estimatedAlternativeGroups = new();
        private double _questXpPerMinute;
        private double _huntingXpPerMinute;
        internal bool MeasuringHunting => !Paused && (Planner.Activity == BotActivity.Hunting
            || (Planner.Activity == BotActivity.Resting && Planner.ResumeAfterRest == BotActivity.Hunting));
        internal void RecordHuntingExperience(long experience) => Interlocked.Add(ref _pendingHuntingExperience, experience);
        private sealed record TemplateIndex(IReadOnlyList<RewardQuestTemplate> Source, Dictionary<int, RewardQuestTemplate> ById);
        private static TemplateIndex _questTemplates;
        private static readonly object TemplateLock = new();

        private static RewardQuestTemplate FindTemplate(int id)
        {
            IReadOnlyList<RewardQuestTemplate> source = GameObject.DataQuestCache;
            TemplateIndex index = Volatile.Read(ref _questTemplates);
            if (index == null || !ReferenceEquals(index.Source, source))
            {
                lock (TemplateLock)
                {
                    index = _questTemplates;
                    if (index == null || !ReferenceEquals(index.Source, source))
                    {
                        Dictionary<int, RewardQuestTemplate> byId = new(source.Count);
                        foreach (RewardQuestTemplate template in source) byId[template.ID] = template;
                        index = new(source, byId);
                        Volatile.Write(ref _questTemplates, index);
                    }
                }
            }
            return index.ById.GetValueOrDefault(id);
        }

        /// <summary>May be turned off by a GM for a hunting-only comparison run.</summary>
        public bool QuestsEnabled { get; set; } = true;

        internal bool CanQuest => ServerProperties.Properties.AUTOBOT_QUESTS_ENABLED && QuestsEnabled;

        public string QuestInfo => !ServerProperties.Properties.AUTOBOT_QUESTS_ENABLED ? "questing disabled globally"
            : _questId == 0 ? _questStatus
            : $"{_questTemplate.Name} ({_questId}): {_questStatus}; estimated {_questXpPerMinute:0} XP/min vs hunting {_huntingXpPerMinute:0}";

        private void UpdateQuests(long now)
        {
            if (Paused || now < _nextQuestUpdate) return;
            _nextQuestUpdate = now + 1000;
            if (now >= _nextDeferredQuestPrune)
            {
                _nextDeferredQuestPrune = now + DeferredQuestPruneIntervalMilliseconds;
                List<int> expired = null;
                foreach (KeyValuePair<int, long> entry in _deferredQuests)
                {
                    if (entry.Value > now)
                        continue;
                    expired ??= new List<int>();
                    expired.Add(entry.Key);
                }
                if (expired != null)
                    foreach (int questId in expired)
                        _deferredQuests.Remove(questId);
            }
            if (!CanQuest)
            {
                if (_questId != 0) DeferQuest(now, "questing disabled");
                return;
            }
            foreach (BotPlayer member in _members)
                member.QuestClient.Tick(member, now, _questId != 0);

            if (_questId != 0)
            {
                int progress = 17;
                foreach (BotPlayer member in _members)
                {
                    PlayerRewardQuestProgress quest = FindQuest(member, _questId);
                    if (quest != null)
                    {
                        _questParticipants.Add(member);
                        progress = unchecked(progress * 31 + 1);
                        foreach (DQRQuestGoal goal in quest.Goals)
                            progress = unchecked(progress * 31 + goal.Current);
                    }
                    else progress = unchecked(progress * 31 + (_questParticipants.Contains(member) ? 2 : 0));
                }
                if (progress != _questProgress)
                {
                    _questProgress = progress;
                    _questProgressAt = now;
                }
                // Rest, combat, death and town visits are legitimate interruptions, not stalled steps.
                if (Planner.Activity != BotActivity.Questing || AnyFighting) _questProgressAt = now;
                if (now - _questProgressAt > QuestStallMilliseconds)
                    DeferQuest(now, "no quest progress for three minutes; trying another activity");
                return;
            }

            if (now < _nextQuestSearch || AnyFighting || Leader == null
                || Planner.Activity is not (BotActivity.Idle or BotActivity.ChoosingSpot or BotActivity.Hunting or BotActivity.Wandering))
                return;
            _nextQuestSearch = now + 15_000;
            foreach (BotPlayer member in _members)
                if (!member.QuestClient.Ready) return;

            BTUIQuest best = null;
            RewardQuestTemplate bestTemplate = null;
            double bestRate = -1;
            _huntingXpPerMinute = EstimateHuntingExperience(now);
            _consideredQuestIds.Clear();
            // Saved quests and new offers compete on the same remaining XP/time estimate.
            foreach (BotPlayer member in _members)
                ConsiderQuests(member.QuestClient.Journal, true, now, ref best, ref bestTemplate, ref bestRate);
            ConsiderQuests(Leader.QuestClient.Catalog, false, now, ref best, ref bestTemplate, ref bestRate);
            if (best == null)
            {
                _questStatus = "no reachable supported quest in the catalog";
                return;
            }
            if (!BotQuestExperience.PreferQuest(bestRate, _huntingXpPerMinute))
            {
                _questStatus = $"hunting looks better: {_huntingXpPerMinute:0} XP/min vs best quest {bestRate:0}";
                return;
            }

            _questId = best.ID;
            _questXpPerMinute = bestRate;
            _questTemplate = bestTemplate;
            _acceptingMember = null;
            _questParticipants.Clear();
            foreach (BotPlayer member in _members)
                if (FindQuest(member, _questId) != null || member.HasFinishedRewardQuestAtLimit(bestTemplate, bestTemplate.MaxQuestCount))
                    _questParticipants.Add(member);
            _questProgressAt = now;
            _questProgress = 0;
            _questStatus = "visiting the quest giver";
            ResetTurnInDiagnostics();
            ResetTravel();
        }

        private void ConsiderQuests(IReadOnlyList<BTUIQuest> quests, bool owned, long now,
            ref BTUIQuest best, ref RewardQuestTemplate bestTemplate, ref double bestRate)
        {
            foreach (BTUIQuest candidate in quests)
            {
                if (candidate.IsFinished || candidate.IsLocked || candidate.IsTimeTrial || !_consideredQuestIds.Add(candidate.ID)
                    || candidate.Markers == null
                    || (_deferredQuests.TryGetValue(candidate.ID, out long retry) && now < retry)) continue;
                RewardQuestTemplate template = FindTemplate(candidate.ID);
                if (template == null || template.Givers.Count == 0 || template.Goals.Count == 0) continue;
                bool supported = true;
                foreach (DQRQuestGoal goal in template.Goals)
                    if (goal.Type is not (DQRQuestGoal.GoalType.Kill or DQRQuestGoal.GoalType.KillNamed
                        or DQRQuestGoal.GoalType.Interact or DQRQuestGoal.GoalType.InteractWhisper
                        or DQRQuestGoal.GoalType.InteractDeliver or DQRQuestGoal.GoalType.InteractFinish
                        or DQRQuestGoal.GoalType.Search)) { supported = false; break; }
                if (!supported || !PartyCanTakeQuest(candidate.ID, template)) continue;
                int recommended = candidate.RecommendedLevel > 0 ? candidate.RecommendedLevel : candidate.MinLevel;
                if (recommended > Level + (_members.Length == 1 ? 1 : 3)) continue;
                if (!TryEstimateQuestExperience(candidate, template, owned, out double rate) || rate <= bestRate) continue;
                bestRate = rate;
                best = candidate;
                bestTemplate = template;
            }
        }

        private double EstimateHuntingExperience(long now)
        {
            double measured = _huntingExperience.PerMemberPerMinute(now, _members.Length);
            if (!double.IsNaN(measured)) return measured;
            int mobLevel = Spot?.AverageLevel ?? Level;
            // A conservative initial pace until this party has hunted for thirty seconds.
            return ExpectedKillExperience(mobLevel) * (_members.Length >= 3 ? 4 : 2);
        }

        private double ExpectedKillExperience(int mobLevel)
        {
            int capPercent = ServerProperties.Properties.XP_CAP_PERCENT;
            double cap = GameServer.ServerRules.GetExperienceForLiving(Level)
                * (capPercent > 0 ? capPercent : 125) / 100.0;
            return Math.Min(cap, GameServer.ServerRules.GetExperienceForLiving(Math.Max(1, mobLevel))) / Math.Max(1, _members.Length);
        }

        private bool TryEstimateQuestExperience(BTUIQuest candidate, RewardQuestTemplate template, bool owned, out double rate)
        {
            rate = 0;
            Vector3 position = new(Leader.X, Leader.Y, Leader.Z);
            double travel = 0, work = 0, combatXp = 0, rewards = 0;
            int recipients = 0;
            foreach (BotPlayer member in _members)
            {
                if (FindQuest(member, candidate.ID) == null && member.HasFinishedRewardQuestAtLimit(template, template.MaxQuestCount)) continue;
                BTUIQuest view = FindView(member.QuestClient.Journal, candidate.ID) ?? FindView(member.QuestClient.Catalog, candidate.ID);
                rewards += view?.ExperienceReward ?? template.EffectiveRewardXP(member);
                recipients++;
            }
            if (recipients == 0) return false;
            rewards /= _members.Length;
            if (!owned)
            {
                BTUIMapMarker giver = NearestMarker(candidate, Leader, EMapMarkerType.QuestAccept.GetStringValue());
                if (!TryQuestPoint(giver, out WorldPoint start)) return false;
                double distance = Vector2.Distance(new(position.X, position.Y), new(start.Position.X, start.Position.Y));
                if (distance > (Level < 15 ? 20_000 : 60_000)) return false;
                travel += distance;
                position = start.Position;
                work += recipients * 2 + 10;
            }
            _estimatedAlternativeGroups.Clear();
            foreach (DQRQuestGoal goal in template.Goals)
            {
                if (goal.Type == DQRQuestGoal.GoalType.InteractFinish) continue;
                int remaining = 0, operations = 0;
                foreach (BotPlayer member in _members)
                {
                    PlayerRewardQuestProgress progress = FindQuest(member, candidate.ID);
                    if (progress == null && member.HasFinishedRewardQuestAtLimit(template, template.MaxQuestCount)) continue;
                    int needed = goal.Target;
                    if (progress != null)
                        foreach (DQRQuestGoal current in progress.Goals)
                            if (current.ID == goal.ID)
                            {
                                needed = progress.IsGoalSatisfied(current) ? 0 : Math.Max(0, current.Target - current.Current);
                                break;
                            }
                    remaining = Math.Max(remaining, needed);
                    operations += needed;
                }
                if (remaining == 0 || (goal.GoalGroup != 0 && !_estimatedAlternativeGroups.Add(goal.GoalGroup))) continue;
                BTUIMapMarker nearest = null;
                WorldPoint destination = default;
                double closest = double.MaxValue;
                foreach (BTUIMapMarker marker in goal.MapMarkers)
                {
                    if (!TryQuestPoint(marker, out WorldPoint point) || point.Region != Leader.CurrentRegionID) continue;
                    double distance = Vector2.Distance(new(position.X, position.Y), new(point.Position.X, point.Position.Y));
                    if (distance >= closest) continue;
                    closest = distance;
                    nearest = marker;
                    destination = point;
                }
                if (nearest == null) return false;
                travel += closest;
                position = destination.Position;
                work += 10; // Journal refresh between stages.
                if (goal.Type is DQRQuestGoal.GoalType.Kill or DQRQuestGoal.GoalType.KillNamed)
                {
                    int mobLevel = NpcMgr.GetNPCByInternalID(nearest.objectId)?.Level ?? Level;
                    double killXp = ExpectedKillExperience(mobLevel);
                    combatXp += remaining * killXp;
                    double seconds = _huntingXpPerMinute > 0 ? killXp * 60 / _huntingXpPerMinute : 20;
                    work += remaining * Math.Max(5, seconds);
                }
                else work += operations * 2 + (goal.Type == DQRQuestGoal.GoalType.Search ? 5 : 0);
            }
            if (template.FinishType != (int)eQuestFinishType.Button)
            {
                double closest = double.MaxValue;
                if (template.FinisherInternalIDs != null)
                    foreach (string id in template.FinisherInternalIDs)
                    {
                        GameNPC npc = NpcMgr.GetNPCByInternalID(id);
                        if (npc?.CurrentRegionID != Leader.CurrentRegionID) continue;
                        closest = Math.Min(closest, Vector2.Distance(new(position.X, position.Y), new(npc.X, npc.Y)));
                    }
                if (closest == double.MaxValue)
                    foreach (GameObject giver in template.Givers)
                        if (giver?.CurrentRegionID == Leader.CurrentRegionID)
                            closest = Math.Min(closest, Vector2.Distance(new(position.X, position.Y), new(giver.X, giver.Y)));
                if (closest == double.MaxValue) return false;
                travel += closest;
            }
            work += recipients * 2;
            rate = BotQuestExperience.PerMinute(rewards, combatXp, work, travel, Leader.MaxSpeed);
            return true;
        }

        private bool PartyCanTakeQuest(int id, RewardQuestTemplate template)
        {
            foreach (BotPlayer member in _members)
            {
                if (FindQuest(member, id) != null || member.HasFinishedRewardQuestAtLimit(template, template.MaxQuestCount)) continue;
                if (FindView(member.QuestClient.Catalog, id) == null) return false;
                // The catalog lists offers by level band; the giver's own check can still refuse.
                bool qualifies = false;
                foreach (var giver in template.Givers)
                    if (template.CheckQuestQualification(giver, member)) { qualifies = true; break; }
                if (!qualifies) return false;
            }
            return true;
        }

        internal static PlayerRewardQuestProgress FindQuest(BotPlayer member, int id)
        {
            foreach (PlayerRewardQuestProgress progress in member.CurrentRewardQuestProgress)
                if (progress.ID == id) return progress;
            return null;
        }

        private static BTUIQuest FindView(IReadOnlyList<BTUIQuest> quests, int id)
        {
            foreach (BTUIQuest quest in quests)
                if (quest.ID == id && !quest.IsFinished) return quest;
            return null;
        }

        internal static bool TryQuestPoint(BTUIMapMarker marker, out WorldPoint point)
        {
            point = default;
            Zone zone = marker?.zoneId is ushort id ? WorldMgr.GetZone(id) : null;
            if (zone?.ZoneRegion == null || zone.ZoneRegion.IsInstance) return false;
            point = new WorldPoint(zone.ZoneRegion.ID, new Vector3(marker.x + zone.XOffset, marker.y + zone.YOffset, marker.z), marker.name);
            return true;
        }

        private void DeferQuest(long now, string reason)
        {
            _questInteractionNpc = null;
            _questInteractionMember = null;
            if (_questId != 0) _deferredQuests[_questId] = now + QuestRetryMilliseconds;
            _questId = 0;
            _questTarget = null;
            _questCombatGoal = null;
            _questCombatProgress = null;
            _acceptingMember = null;
            _questParticipants.Clear();
            _questStatus = reason;
            _nextQuestSearch = now + 15_000;
            ResetTravel();
        }

        private bool DoQuest(BotBrain brain, BotPlayer leader, long elapsed, long now)
        {
            _questInteractionNpc = null;
            _questInteractionMember = null;
            if (!CanQuest || _questId == 0) return false;
            if (UnderAttack(leader)) { brain.Halt(); return true; }

            // Get every eligible player onto the quest before starting combat. Followers walk with
            // the leader; only those actually within interaction distance can accept or talk.
            foreach (BotPlayer member in _members)
            {
                if (_questParticipants.Contains(member)) continue;
                if (FindQuest(member, _questId) != null) { _questParticipants.Add(member); continue; }
                BTUIQuest offer = FindView(member.QuestClient.Catalog, _questId);
                BTUIMapMarker marker = NearestMarker(offer, leader, EMapMarkerType.QuestAccept.GetStringValue());
                if (marker == null) { _questStatus = "waiting for the quest catalog"; return false; }
                // Area quests have no giver: killing one of their targets grants them, and only to
                // players who earned credit. Hunt until someone has it; the rest join from later kills.
                if (offer.IsAreaQuest && TryQuestPoint(marker, out WorldPoint area))
                {
                    if (_members.Any(other => FindQuest(other, _questId) != null)) continue;
                    return HuntAreaQuestStarter(brain, leader, area, elapsed, now);
                }
                // One member who cannot reach or accept the offer must not hold the whole party
                // at the giver: after a while they sit this quest out and the rest carry on.
                if (_acceptingMember != member) { _acceptingMember = member; _acceptingSince = now; }
                else if (now - _acceptingSince > QuestAcceptGiveUpMilliseconds)
                {
                    _questParticipants.Add(member);
                    _acceptingMember = null;
                    _questStatus = $"{member.Name} could not accept; continuing without them";
                    continue;
                }
                return VisitQuestNpc(brain, leader, member, marker, elapsed, now, accepting: true, quest: null);
            }

            // Keep the group on its earliest unfinished stage. In particular, everyone must have
            // answered the preceding dialogue before the leader kills a non-shared objective.
            int earliestGoalIndex = int.MaxValue;
            foreach (BotPlayer member in _members)
            {
                PlayerRewardQuestProgress progress = FindQuest(member, _questId);
                if (progress == null || progress.CheckGoalsCompleted()) continue;
                BTUIQuest view = FindView(member.QuestClient.Journal, _questId);
                if (view == null) return false;
                foreach (DQRQuestGoal goal in progress.Goals)
                    if (!progress.IsGoalSatisfied(goal) && view.ActiveStepIds != null && view.ActiveStepIds.Contains(goal.ID))
                        earliestGoalIndex = Math.Min(earliestGoalIndex, goal.GoalIndex);
            }

            bool active = false;
            foreach (BotPlayer member in _members)
            {
                PlayerRewardQuestProgress quest = FindQuest(member, _questId);
                if (quest == null) continue;
                active = true;
                BTUIQuest journal = FindView(member.QuestClient.Journal, _questId);
                if (journal == null) continue; // Wait for the HTTP journal after accepting.
                if (quest.CheckGoalsCompleted())
                {
                    if (earliestGoalIndex != int.MaxValue) continue;
                    _questStatus = $"{member.Name} turning in the quest";
                    if (quest.FinishType == (int)eQuestFinishType.Button)
                    {
                        if (now >= _nextQuestAction && member.QuestClient.Finish(_questId, ChooseRewards(quest), now))
                        {
                            _nextQuestAction = now + 10_000;
                            NoteTurnInButton(member, now);
                        }
                        return false;
                    }
                    BTUIMapMarker finish = NearestMarker(journal, leader, EMapMarkerType.QuestFinish.GetStringValue());
                    if (finish != null) return VisitQuestNpc(brain, leader, member, finish, elapsed, now, false, quest);
                    _questStatus = "waiting for a turn-in marker";
                    continue;
                }
                // The API identifies active steps, including parallel/alternative objectives. Check
                // live completion too so a stale HTTP response cannot cause extra quest pulls.
                foreach (DQRQuestGoal goal in quest.Goals)
                {
                    if (goal.GoalIndex != earliestGoalIndex || quest.IsGoalSatisfied(goal)
                        || journal.ActiveStepIds == null || !journal.ActiveStepIds.Contains(goal.ID)) continue;
                    BTUIMapMarker marker = NearestMarker(journal, leader, EMapMarkerType.QuestStepGoal.GetStringValue(), goal.ID);
                    if (marker == null) { _questStatus = "waiting for an objective marker"; continue; }
                    if (goal.Type is DQRQuestGoal.GoalType.Kill or DQRQuestGoal.GoalType.KillNamed)
                        return HuntQuestTarget(brain, leader, quest, goal, marker, elapsed);
                    if (goal.Type == DQRQuestGoal.GoalType.Search)
                    {
                        _questStatus = "travelling to the quest area";
                        if (TryQuestPoint(marker, out WorldPoint point))
                        {
                            bool arrived = false;
                            bool moving = Travel(brain, leader, point, 75, elapsed, ref arrived);
                            if (arrived && member.IsWithinRadius(leader, 200) && now >= _nextQuestAction)
                            {
                                _nextQuestAction = now + 10_000;
                                new QuestSearchCommandHandler().OnCommand(member.Client, new[] { "/search" });
                            }
                            return moving;
                        }
                    }
                    else return VisitQuestNpc(brain, leader, member, marker, elapsed, now, false, quest, goal);
                }
            }
            if (!active)
            {
                string completed = _questTemplate.Name;
                bool finished = true;
                foreach (BotPlayer member in _members)
                    if (!member.HasFinishedRewardQuestAtLimit(_questTemplate, _questTemplate.MaxQuestCount)) { finished = false; break; }
                DeferQuest(now, finished ? $"completed {completed}" : $"{completed} is no longer active");
            }
            return false;
        }

        private static BTUIMapMarker NearestMarker(BTUIQuest quest, BotPlayer leader, string type, int stepId = 0)
        {
            BTUIMapMarker best = null;
            float closest = float.MaxValue;
            if (quest?.Markers == null) return null;
            foreach (BTUIMapMarker marker in quest.Markers)
            {
                if (marker == null || marker.type != type || (stepId != 0 && marker.questStepId != stepId)
                    || !TryQuestPoint(marker, out WorldPoint point) || point.Region != leader.CurrentRegionID) continue;
                GameNPC npc = NpcMgr.GetNPCByInternalID(marker.objectId);
                // Dead kill markers remain on the heatmap: choose a live spawn when possible.
                if ((!string.IsNullOrEmpty(marker.objectId) && npc == null) || (npc != null && !npc.IsAlive)) continue;
                float distance = Vector2.DistanceSquared(new(leader.X, leader.Y), new(point.Position.X, point.Position.Y));
                if (distance < closest) { closest = distance; best = marker; }
            }
            return best;
        }

        private bool HuntQuestTarget(BotBrain brain, BotPlayer leader, PlayerRewardQuestProgress quest,
            DQRQuestGoal goal, BTUIMapMarker marker, long elapsed)
        {
            GameNPC npc = NpcMgr.GetNPCByInternalID(marker.objectId);
            _questStatus = $"hunting {marker.name}";
            _questTarget = null;
            if (npc == null || !npc.IsAlive)
            {
                if (!TryQuestPoint(marker, out WorldPoint point)) return false;
                bool arrived = false;
                return Travel(brain, leader, point, 300, elapsed, ref arrived);
            }
            if (!CanHuntQuestNpc(leader, npc)) return false;
            if (!leader.IsWithinRadius(npc, 1800))
            {
                bool arrived = false;
                return Travel(brain, leader, new WorldPoint(npc.CurrentRegionID, new(npc.X, npc.Y, npc.Z)), 1200, elapsed, ref arrived);
            }
            foreach (BotPlayer member in _members)
                if (!IsReadyToFight(member) || !member.IsWithinRadius(leader, GatherRadius)) return false;
            _questCombatGoal = goal;
            _questCombatProgress = quest;
            _areaQuestStarter = quest == null ? npc : null;
            _questTarget = npc;
            return false;
        }

        private bool CanHuntQuestNpc(BotPlayer leader, GameNPC npc)
        {
            return npc is not GameTrainingDummy && npc.Realm == eRealm.None
                && (npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) == 0
                && npc.Level <= Level + (_members.Length == 1 ? 1 : 3)
                && GameServer.ServerRules.IsAllowedToAttack(leader, npc, true);
        }

        private bool HuntAreaQuestStarter(BotBrain brain, BotPlayer leader, WorldPoint area, long elapsed, long now)
        {
            BTUIMapMarker best = null;
            float closest = float.MaxValue;
            foreach (DQRQuestGoal goal in _questTemplate.Goals)
            {
                if (goal.Type is not (DQRQuestGoal.GoalType.Kill or DQRQuestGoal.GoalType.KillNamed) || goal.MapMarkers == null) continue;
                foreach (BTUIMapMarker marker in goal.MapMarkers)
                {
                    GameNPC npc = string.IsNullOrEmpty(marker?.objectId) ? null : NpcMgr.GetNPCByInternalID(marker.objectId);
                    if (npc is not { IsAlive: true } || npc.CurrentRegionID != leader.CurrentRegionID
                        || !npc.QuestTemplatesTargetingNpc.Contains(_questTemplate)
                        || !CanHuntQuestNpc(leader, npc)
                        || !_members.Any(member => _questTemplate.CheckQuestQualification(npc, member))) continue;
                    float distance = Vector2.DistanceSquared(new(leader.X, leader.Y), new(npc.X, npc.Y));
                    if (distance < closest) { closest = distance; best = marker; }
                }
            }
            if (best != null)
                return HuntQuestTarget(brain, leader, null, null, best, elapsed);

            // Nothing killable is known yet: look at the area, then move on instead of waiting there.
            _questStatus = "entering the quest area";
            _questTarget = null;
            bool arrived = false;
            bool moving = Travel(brain, leader, area, 100, elapsed, ref arrived);
            if (arrived) DeferQuest(now, "no target in the quest area can start this quest");
            return moving;
        }

        internal GameNPC QuestTarget(BotPlayer bot)
        {
            if (!CanQuest || Paused || bot != Leader || Planner.Activity != BotActivity.Questing
                || _questTarget is not { IsAlive: true, ObjectState: GameObject.eObjectState.Active }
                || _questTarget.CurrentRegion != bot.CurrentRegion
                || (_questTarget != _areaQuestStarter
                    && (_questCombatProgress == null || _questCombatProgress.IsGoalSatisfied(_questCombatGoal)))) return null;
            return _questTarget;
        }

        private bool VisitQuestNpc(BotBrain brain, BotPlayer leader, BotPlayer member, BTUIMapMarker marker,
            long elapsed, long now, bool accepting, PlayerRewardQuestProgress quest, DQRQuestGoal goal = null)
        {
            GameNPC npc = NpcMgr.GetNPCByInternalID(marker.objectId);
            bool turningIn = !accepting && goal == null;
            if (npc == null || !npc.IsAlive)
            {
                _questStatus = "quest NPC unavailable";
                if (turningIn) _turnInStep = "finisher NPC missing or dead";
                return false;
            }
            bool arrived = false;
            if (turningIn) _turnInStep = "leader walking to finisher";
            if (!leader.IsWithinRadius(npc, 150))
                return Travel(brain, leader, new WorldPoint(npc.CurrentRegionID, new(npc.X, npc.Y, npc.Z)), 100, elapsed, ref arrived);
            brain.Halt();
            _questInteractionNpc = npc;
            _questInteractionMember = member;
            if (turningIn)
                _turnInStep = !member.IsAlive ? "member dead" : !member.IsWithinRadius(npc, 150) ? "member walking to finisher" : "waiting to retry";
            if (!member.IsAlive || !member.IsWithinRadius(npc, 150) || now < _nextQuestAction) return true;
            _nextQuestAction = now + 2000;
            member.TargetObject = npc;
            member.Sit(false);
            member.TempProperties.RemoveProperty(PlayerRewardQuestProgress.QUEST_ID_PROPERTY_KEY);
            npc.Interact(member);
            if (accepting)
            {
                // A click can offer several quests. Select only this API-advertised, qualified
                // offer, then send the same event as the client's accept-dialog response.
                if (_questTemplate.Givers.Contains(npc) && _questTemplate.CheckQuestQualification(npc, member))
                {
                    member.Out.SendQuestOfferWindow(npc, member, _questTemplate);
                    member.Notify(GamePlayerEvent.AcceptQuest, member, new QuestEventArgs(npc, member, 1));
                    if (FindQuest(member, _questId) != null) _questParticipants.Add(member);
                }
                else
                {
                    // This giver refuses the member outright; waiting cannot change that.
                    _questParticipants.Add(member);
                    _acceptingMember = null;
                    _questStatus = $"{member.Name} does not qualify; continuing without them";
                }
                return true;
            }
            if (goal?.Type == DQRQuestGoal.GoalType.InteractWhisper)
            {
                string phrase = DialoguePhrase(member, goal);
                if (!string.IsNullOrEmpty(phrase)) member.Whisper(npc, phrase);
                else _questStatus = "no visible dialogue choice; waiting";
            }
            else if (goal?.Type == DQRQuestGoal.GoalType.InteractDeliver && goal.QuestItem != null)
            {
                foreach (DbInventoryItem item in member.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    if (item.Id_nb != goal.QuestItem.Id_nb || !member.IsWithinRadius(npc, WorldMgr.GIVE_ITEM_DISTANCE)) continue;
                    if (item.Count == 1)
                        member.Notify(GamePlayerEvent.GiveItem, member, new GiveItemEventArgs(member, npc, item));
                    if (item.OwnerID != null) npc.ReceiveItem(member, item);
                    break;
                }
            }
            else if (goal == null && quest != null && quest.CheckGoalsCompleted()
                && (quest.FinisherInternalIDs.Contains(npc.InternalID) || quest.CanFinishQuestAtNPC(npc, member)))
            {
                // Use the ordinary reward dialog event so its validation and reward transaction run.
                member.Out.SendQuestRewardWindow(npc, member, quest);
                int count = Math.Min(quest.NumOptionalRewardsChoice, quest.OptionalRewards.Count);
                int[] choices = new int[8];
                for (int i = 0; i < Math.Min(count, choices.Length); i++) choices[i] = i;
                member.Notify(GamePlayerEvent.QuestRewardChosen, member,
                    new QuestRewardChosenEventArgs((ushort)npc.ObjectID, 1, (byte)Math.Min(count, choices.Length), choices));
                NoteTurnInAttempt(member, npc.Name, now);
            }
            else if (turningIn && quest != null)
                NoteTurnInRefused(member, npc.Name, now);
            return true;
        }

        /// <summary>The next member must reach the NPC itself, rather than stop in follow formation.</summary>
        internal bool QuestInteractionMovement(BotPlayer member, BotBrain brain, long elapsed)
        {
            GameNPC npc = _questInteractionNpc;
            if (!CanQuest || Paused || _questId == 0 || Planner.Activity != BotActivity.Questing
                || member != _questInteractionMember || !member.IsAlive
                || npc is not { IsAlive: true, ObjectState: GameObject.eObjectState.Active }
                || npc.CurrentRegion != member.CurrentRegion || Leader == null || !Leader.IsWithinRadius(npc, 150))
                return false;

            if (!member.IsWithinRadius(npc, 150))
            {
                member.Sit(false);
                brain.WalkTo(new Vector3(npc.X, npc.Y, npc.Z), 100, elapsed);
            }
            else brain.Halt();
            return true;
        }

        private static readonly Regex DialogueChoice = new(@"\[([^\[\]]+)\]", RegexOptions.Compiled);

        internal static string DialoguePhrase(BotPlayer member, DQRQuestGoal goal)
        {
            // Read choices the player can actually see, never execute or reverse engineer predicates.
            Match match = DialogueChoice.Match(goal.BaseDescription ?? goal.Description ?? string.Empty);
            if (match.Success) return match.Groups[1].Value;
            if (member.Out is DummyPacketLib packets)
            {
                string[] messages = packets.RecentMessages();
                for (int i = messages.Length - 1; i >= 0; i--)
                {
                    match = DialogueChoice.Match(messages[i]);
                    if (match.Success) return match.Groups[1].Value;
                }
            }
            return null;
        }

        private static List<string> ChooseRewards(PlayerRewardQuestProgress quest)
        {
            List<string> rewards = new();
            for (int i = 0; i < Math.Min(quest.NumOptionalRewardsChoice, quest.OptionalRewards.Count); i++)
                rewards.Add(quest.OptionalRewards[i].Id_nb);
            return rewards;
        }
    }
}
