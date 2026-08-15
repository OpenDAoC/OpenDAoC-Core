using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using DOL.GS.ServerProperties;

namespace Blackthorn.GS
{
    /// <summary>
    /// Owns the daily rotation of the curated level 50 realm quests.
    ///
    /// A quest joins the pool by setting RewardQuest.Category to the value of the
    /// daily_quest_rotation_category server property and RewardQuest.Realm to its realm.
    /// Exactly one pool quest per realm is offerable at a time. The offered quest changes at
    /// daily_quest_rotation_hour, resolved against the fixed daily_quest_rotation_utc_offset_hours
    /// offset, and is never the quest that was offered in the previous window.
    ///
    /// Rotating a quest out only removes it from the offer path. Players holding it keep it and can
    /// still finish it, because turn-in works off accepted player progress rather than qualification.
    /// </summary>
    public static class DailyQuestRotationManager
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private const int RealmSlotCount = 4;

        /// <summary>
        /// Immutable snapshot of the current rotation, republished whole on every roll so the
        /// offer-time read path needs no locking.
        /// </summary>
        private sealed class RotationSnapshot
        {
            internal RotationSnapshot(int[] activeQuestIdByRealm, DateTime rotationStartUtc, int rotationDay)
            {
                ActiveQuestIdByRealm = activeQuestIdByRealm;
                RotationStartUtc = rotationStartUtc;
                RotationDay = rotationDay;
            }

            internal int[] ActiveQuestIdByRealm { get; }
            internal DateTime RotationStartUtc { get; }
            internal int RotationDay { get; }
        }

        private static RotationSnapshot _snapshot = new RotationSnapshot(new int[RealmSlotCount], DateTime.MinValue, 0);
        private static readonly Lock _rollLock = new();
        private static int _isRolling;

        #region Window math

        /// <summary>
        /// Resolves the rotation window containing <paramref name="utcNow"/>.
        /// Pure, so the boundary behaviour can be unit tested without a server.
        /// </summary>
        /// <param name="utcNow">Current UTC time.</param>
        /// <param name="rotationHour">Local hour of day the rotation happens, 0-23.</param>
        /// <param name="utcOffsetHours">Fixed offset from UTC that defines "local".</param>
        /// <returns>The UTC start of the window, and its yyyyMMdd local day key.</returns>
        public static (DateTime RotationStartUtc, int RotationDay) GetRotationWindow(DateTime utcNow, int rotationHour, int utcOffsetHours)
        {
            if (rotationHour < 0 || rotationHour > 23)
                rotationHour = 20;

            DateTime localNow = utcNow.AddHours(utcOffsetHours);
            DateTime localBoundary = localNow.Date.AddHours(rotationHour);

            if (localNow < localBoundary)
                localBoundary = localBoundary.AddDays(-1);

            int rotationDay = (localBoundary.Year * 10000) + (localBoundary.Month * 100) + localBoundary.Day;
            return (localBoundary.AddHours(-utcOffsetHours), rotationDay);
        }

        private static (DateTime RotationStartUtc, int RotationDay) GetCurrentRotationWindow()
        {
            return GetRotationWindow(
                utcNow: DateTime.UtcNow,
                rotationHour: Properties.DAILY_QUEST_ROTATION_HOUR,
                utcOffsetHours: Properties.DAILY_QUEST_ROTATION_UTC_OFFSET_HOURS);
        }

        #endregion Window math

        #region Selection

        /// <summary>
        /// Picks the next quest from the pool, avoiding <paramref name="excludedQuestId"/>.
        /// Falls back to the excluded quest only when the pool offers no alternative.
        /// Pure apart from <paramref name="randomBelow"/>, so selection can be unit tested.
        /// </summary>
        /// <param name="candidateQuestIds">The realm's pool, in any order.</param>
        /// <param name="excludedQuestId">The previous window's quest. 0 excludes nothing.</param>
        /// <param name="randomBelow">Returns a value in [0, n) for the given n.</param>
        public static int PickNextQuestId(IReadOnlyList<int> candidateQuestIds, int excludedQuestId, Func<int, int> randomBelow)
        {
            if (candidateQuestIds == null || candidateQuestIds.Count == 0)
                return 0;

            int eligibleCount = 0;

            for (int index = 0; index < candidateQuestIds.Count; index++)
            {
                if (candidateQuestIds[index] != excludedQuestId)
                    eligibleCount++;
            }

            if (eligibleCount == 0)
                return candidateQuestIds[0];

            int chosenOffset = randomBelow(eligibleCount);

            if (chosenOffset < 0)
                chosenOffset = 0;
            else if (chosenOffset >= eligibleCount)
                chosenOffset = eligibleCount - 1;

            for (int index = 0; index < candidateQuestIds.Count; index++)
            {
                int questId = candidateQuestIds[index];

                if (questId == excludedQuestId)
                    continue;

                if (chosenOffset == 0)
                    return questId;

                chosenOffset--;
            }

            return candidateQuestIds[0];
        }

        /// <summary>
        /// All pool quests for a realm, ordered by ID so the candidate list is stable across restarts.
        /// </summary>
        public static List<int> GetPoolQuestIds(eRealm realm)
        {
            List<int> questIds = new();
            IReadOnlyList<RewardQuestTemplate> templates = GameObject.DataQuestCache;

            for (int index = 0; index < templates.Count; index++)
            {
                RewardQuestTemplate template = templates[index];

                if (template is not { IsDailyRotationQuest: true })
                    continue;

                if (!template.IsAllowedForRealm(realm))
                    continue;

                questIds.Add(template.ID);
            }

            questIds.Sort();
            return questIds;
        }

        #endregion Selection

        #region Offer gate

        /// <summary>
        /// Offer-time gate. Runs for every quest template on every NPC whose indicator is evaluated,
        /// so the non-daily path must stay a single field read.
        /// </summary>
        internal static bool IsOfferable(RewardQuestTemplate template, GamePlayer player)
        {
            if (template is not { IsDailyRotationQuest: true })
                return true;

            if (player == null)
                return false;

            if (!Properties.DAILY_QUEST_ROTATION_ENABLED)
                return false;

            RotationSnapshot snapshot = Volatile.Read(ref _snapshot);
            int realmIndex = (int)player.Realm;

            if (realmIndex < 0 || realmIndex >= RealmSlotCount)
                return false;

            if (snapshot.ActiveQuestIdByRealm[realmIndex] != template.ID)
                return false;

            // Completed during the current window means it is done for today, but it becomes
            // available again the next time the rotation lands on it.
            return player.GetLastRewardQuestCompletionUtc(template) < snapshot.RotationStartUtc;
        }

        #endregion Offer gate

        #region Rotation

        /// <summary>
        /// Rolls any realm whose persisted rotation day is not the current one. Safe to call every tick.
        /// </summary>
        public static void EnsureCurrent()
        {
            if (!Properties.DAILY_QUEST_ROTATION_ENABLED)
                return;

            if (!GameObject.IsDataQuestCacheInitialized)
                return;

            if (Interlocked.CompareExchange(ref _isRolling, 1, 0) != 0)
                return;

            try
            {
                (DateTime rotationStartUtc, int rotationDay) = GetCurrentRotationWindow();

                lock (_rollLock)
                {
                    RollRealms(rotationStartUtc, rotationDay, forcedRealm: eRealm.None, forcedQuestId: 0, force: false);
                }
            }
            catch (Exception exception)
            {
                log.Error("DailyQuestRotationManager.EnsureCurrent failed", exception);
            }
            finally
            {
                Volatile.Write(ref _isRolling, 0);
            }
        }

        /// <summary>
        /// Forces a roll now, for GM testing. Pass a quest id to pin a specific quest instead of rolling.
        /// </summary>
        public static void ForceRoll(eRealm realm, int questId = 0)
        {
            (DateTime rotationStartUtc, int rotationDay) = GetCurrentRotationWindow();

            lock (_rollLock)
            {
                RollRealms(rotationStartUtc, rotationDay, forcedRealm: realm, forcedQuestId: questId, force: true);
            }
        }

        private static void RollRealms(DateTime rotationStartUtc, int rotationDay, eRealm forcedRealm, int forcedQuestId, bool force)
        {
            RotationSnapshot current = Volatile.Read(ref _snapshot);
            int[] activeQuestIds = new int[RealmSlotCount];
            Array.Copy(current.ActiveQuestIdByRealm, activeQuestIds, RealmSlotCount);

            List<RewardQuestTemplate> templatesToRefresh = null;
            bool changed = false;

            for (int realmIndex = (int)eRealm.Albion; realmIndex <= (int)eRealm.Hibernia; realmIndex++)
            {
                eRealm realm = (eRealm)realmIndex;

                if (force && forcedRealm != eRealm.None && forcedRealm != realm)
                {
                    continue;
                }

                DBDailyQuestRotation row = LoadOrCreateRow(realm);

                if (!force && row.RotationDay == rotationDay)
                {
                    // Already rolled for this window. Re-publish in case this is the first tick after a restart.
                    activeQuestIds[realmIndex] = row.QuestID;
                    continue;
                }

                int outgoingQuestId = row.QuestID;
                int incomingQuestId;

                if (force && forcedQuestId > 0)
                {
                    incomingQuestId = forcedQuestId;
                }
                else
                {
                    List<int> pool = GetPoolQuestIds(realm);

                    if (pool.Count == 0)
                    {
                        log.Warn($"Daily quest rotation: no quests with Category '{Properties.DAILY_QUEST_ROTATION_CATEGORY}' found for {realm}");
                        incomingQuestId = 0;
                    }
                    else
                    {
                        if (pool.Count == 1)
                            log.Warn($"Daily quest rotation: {realm} pool has a single quest ({pool[0]}), so it repeats until more are authored");

                        incomingQuestId = PickNextQuestId(pool, outgoingQuestId, static count => Util.Random(0, count - 1));
                    }
                }

                if (incomingQuestId != outgoingQuestId)
                {
                    row.PreviousQuestID = outgoingQuestId;
                    AddTemplateToRefresh(ref templatesToRefresh, outgoingQuestId);
                    AddTemplateToRefresh(ref templatesToRefresh, incomingQuestId);
                }

                row.QuestID = incomingQuestId;
                row.RotationDay = rotationDay;
                row.RotationStartUtc = rotationStartUtc;
                SaveRow(row);

                activeQuestIds[realmIndex] = incomingQuestId;
                changed = true;

                log.Info($"Daily quest rotation: {realm} day {rotationDay} quest {outgoingQuestId} -> {incomingQuestId} (window start {rotationStartUtc:u})");
            }

            if (!changed && current.RotationDay == rotationDay && current.RotationStartUtc == rotationStartUtc)
                return;

            Volatile.Write(ref _snapshot, new RotationSnapshot(activeQuestIds, rotationStartUtc, rotationDay));

            if (!changed)
                return;

            GetQuests.InvalidateAvailableQuestCatalog();
            RefreshGiverIndicators(templatesToRefresh);
        }

        private static void AddTemplateToRefresh(ref List<RewardQuestTemplate> templatesToRefresh, int questId)
        {
            if (questId <= 0)
                return;

            RewardQuestTemplate template = FindTemplate(questId);

            if (template == null)
                return;

            templatesToRefresh ??= new List<RewardQuestTemplate>(2);
            templatesToRefresh.Add(template);
        }

        private static RewardQuestTemplate FindTemplate(int questId)
        {
            IReadOnlyList<RewardQuestTemplate> templates = GameObject.DataQuestCache;

            for (int index = 0; index < templates.Count; index++)
            {
                RewardQuestTemplate template = templates[index];

                if (template != null && template.ID == questId)
                    return template;
            }

            return null;
        }

        /// <summary>
        /// Repaints the quest indicator on the handful of givers whose offer state just changed,
        /// for the players who can currently see them.
        /// </summary>
        private static void RefreshGiverIndicators(IReadOnlyList<RewardQuestTemplate> templates)
        {
            if (templates == null)
                return;

            for (int templateIndex = 0; templateIndex < templates.Count; templateIndex++)
            {
                List<GameObject> givers = templates[templateIndex]?.Givers;

                if (givers == null)
                    continue;

                for (int giverIndex = 0; giverIndex < givers.Count; giverIndex++)
                {
                    if (givers[giverIndex] is not GameNPC npc || npc.ObjectState != GameObject.eObjectState.Active)
                        continue;

                    foreach (GamePlayer player in npc.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    {
                        player.Out.SendNPCsQuestEffect(npc, npc.GetQuestIndicator(player));
                    }
                }
            }
        }

        #endregion Rotation

        #region Persistence

        private static DBDailyQuestRotation LoadOrCreateRow(eRealm realm)
        {
            DBDailyQuestRotation row = DOLDB<DBDailyQuestRotation>.SelectObject(
                DB.Column(nameof(DBDailyQuestRotation.Realm)).IsEqualTo((byte)realm));

            if (row == null)
            {
                row = new DBDailyQuestRotation
                {
                    Realm = (byte)realm,
                    QuestID = 0,
                    PreviousQuestID = 0,
                    RotationDay = 0,
                    RotationStartUtc = DateTime.MinValue
                };
            }

            return row;
        }

        private static void SaveRow(DBDailyQuestRotation row)
        {
            if (row.IsPersisted)
                GameServer.Database.SaveObject(row);
            else
                GameServer.Database.AddObject(row);
        }

        /// <summary>
        /// Current rotation state for a realm, for GM inspection.
        /// </summary>
        public static (int QuestID, int PreviousQuestID, int RotationDay, DateTime RotationStartUtc) GetRotationState(eRealm realm)
        {
            DBDailyQuestRotation row = LoadOrCreateRow(realm);
            return (row.QuestID, row.PreviousQuestID, row.RotationDay, row.RotationStartUtc);
        }

        #endregion Persistence
    }
}
