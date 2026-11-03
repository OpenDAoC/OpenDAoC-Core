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
    /// A quest joins a pool by setting RewardQuest.Category to one of the values listed in the
    /// daily_quest_rotation_categories server property, and RewardQuest.Realm to its realm.
    /// Each category rotates independently, so one quest per realm per category is offerable at a
    /// time. The offered quest changes at daily_quest_rotation_hour, resolved against the fixed
    /// daily_quest_rotation_utc_offset_hours offset, and is never the quest offered in the previous
    /// window.
    ///
    /// Completing any quest from a category consumes that category for the rest of the window, so a
    /// player gets one quest per category per rotation. Other categories stay available.
    ///
    /// Rotating a quest out only removes it from the offer path. Players holding it keep it and can
    /// still finish it, because turn-in works off accepted player progress rather than qualification.
    /// </summary>
    public static class DailyQuestRotationManager
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private const int RealmSlotCount = 4;

        #region Categories

        /// <summary>
        /// Parsed form of daily_quest_rotation_categories, rebuilt whenever the raw property changes.
        /// </summary>
        private sealed class CategorySet
        {
            internal CategorySet(string rawProperty, string[] categories)
            {
                RawProperty = rawProperty;
                Categories = categories;

                IndexByName = new Dictionary<string, int>(categories.Length, StringComparer.OrdinalIgnoreCase);

                for (int index = 0; index < categories.Length; index++)
                    IndexByName[categories[index]] = index;
            }

            internal string RawProperty { get; }
            internal string[] Categories { get; }
            internal Dictionary<string, int> IndexByName { get; }
        }

        private static CategorySet _categorySet = new CategorySet(string.Empty, Array.Empty<string>());

        private static CategorySet GetCategorySet()
        {
            string rawProperty = Properties.DAILY_QUEST_ROTATION_CATEGORIES ?? string.Empty;
            CategorySet current = Volatile.Read(ref _categorySet);

            if (string.Equals(current.RawProperty, rawProperty, StringComparison.Ordinal))
                return current;

            List<string> categories = new();
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

            foreach (string part in rawProperty.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (seen.Add(part))
                    categories.Add(part);
            }

            CategorySet parsed = new CategorySet(rawProperty, categories.ToArray());
            Volatile.Write(ref _categorySet, parsed);
            return parsed;
        }

        /// <summary>
        /// The configured rotation categories, in property order.
        /// </summary>
        public static IReadOnlyList<string> GetCategories()
        {
            return GetCategorySet().Categories;
        }

        /// <summary>
        /// True when the given RewardQuest.Category names one of the rotation pools.
        /// </summary>
        public static bool IsRotationCategory(string category)
        {
            return !string.IsNullOrEmpty(category) && GetCategorySet().IndexByName.ContainsKey(category);
        }

        private static int ResolveCategoryIndex(string category)
        {
            if (string.IsNullOrEmpty(category))
                return -1;

            return GetCategorySet().IndexByName.TryGetValue(category, out int index) ? index : -1;
        }

        #endregion Categories

        #region Snapshot

        /// <summary>
        /// Immutable snapshot of the current rotation, republished whole on every roll so the
        /// offer-time read path needs no locking. Active quest ids are stored flat, indexed by
        /// (categoryIndex * RealmSlotCount) + realmIndex.
        /// </summary>
        private sealed class RotationSnapshot
        {
            internal RotationSnapshot(string[] categories, int[] activeQuestIds, DateTime rotationStartUtc, int rotationDay)
            {
                Categories = categories;
                ActiveQuestIds = activeQuestIds;
                RotationStartUtc = rotationStartUtc;
                RotationDay = rotationDay;
            }

            internal string[] Categories { get; }
            internal int[] ActiveQuestIds { get; }
            internal DateTime RotationStartUtc { get; }
            internal int RotationDay { get; }

            internal int GetActiveQuestId(int categoryIndex, int realmIndex)
            {
                if (categoryIndex < 0 || categoryIndex >= Categories.Length)
                    return 0;

                if (realmIndex < 0 || realmIndex >= RealmSlotCount)
                    return 0;

                return ActiveQuestIds[(categoryIndex * RealmSlotCount) + realmIndex];
            }

            /// <summary>
            /// Looks up by category name rather than index, so a snapshot built before the category
            /// list was reordered or extended still carries its values forward correctly.
            /// </summary>
            internal int GetActiveQuestIdByName(string category, int realmIndex)
            {
                for (int categoryIndex = 0; categoryIndex < Categories.Length; categoryIndex++)
                {
                    if (string.Equals(Categories[categoryIndex], category, StringComparison.OrdinalIgnoreCase))
                        return GetActiveQuestId(categoryIndex, realmIndex);
                }

                return 0;
            }
        }

        private static RotationSnapshot _snapshot = new RotationSnapshot(Array.Empty<string>(), Array.Empty<int>(), DateTime.MinValue, 0);
        private static readonly Lock _rollLock = new();
        private static int _isRolling;

        #endregion Snapshot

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
        /// <param name="candidateQuestIds">The pool for one realm and category, in any order.</param>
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
        /// All pool quests for a realm and category, ordered by ID so the candidate list is stable
        /// across restarts.
        /// </summary>
        public static List<int> GetPoolQuestIds(eRealm realm, string category)
        {
            List<int> questIds = new();

            if (string.IsNullOrEmpty(category))
                return questIds;

            IReadOnlyList<RewardQuestTemplate> templates = GameObject.DataQuestCache;

            for (int index = 0; index < templates.Count; index++)
            {
                RewardQuestTemplate template = templates[index];

                if (template is not { IsDailyRotationQuest: true })
                    continue;

                if (!string.Equals(template.Category, category, StringComparison.OrdinalIgnoreCase))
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
        /// Whether a template is the quest this realm's rotation currently offers, ignoring anything
        /// about a particular player. Non-rotation quests always pass. Used where there is no player
        /// to test against, such as the realm-wide launcher catalogue.
        /// </summary>
        internal static bool IsActiveForRealm(RewardQuestTemplate template, eRealm realm)
        {
            if (template is not { IsDailyRotationQuest: true })
                return true;

            if (!Properties.DAILY_QUEST_ROTATION_ENABLED)
                return false;

            int categoryIndex = ResolveCategoryIndex(template.Category);

            if (categoryIndex < 0)
                return false;

            return Volatile.Read(ref _snapshot).GetActiveQuestId(categoryIndex, (int)realm) == template.ID;
        }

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

            int categoryIndex = ResolveCategoryIndex(template.Category);

            if (categoryIndex < 0)
                return false;

            RotationSnapshot snapshot = Volatile.Read(ref _snapshot);

            if (snapshot.GetActiveQuestId(categoryIndex, (int)player.Realm) != template.ID)
                return false;

            // A category holds one quest at a time. Someone still carrying an earlier window's quest
            // keeps it, and only sees the newly rotated-in one after dropping it.
            if (player.IsDoingDailyRotationQuest(template.Category))
                return false;

            // One completion per category per window, or two for a player holding Double Dailies.
            // Turning in any quest from this category during the current window spends one of them,
            // including a quest carried over from an earlier window. Other categories are unaffected,
            // and the allowance is restored at the next rotation.
            return player.GetDailyRotationCompletionCount(template.Category, snapshot.RotationStartUtc)
                < DoubleDailiesPolicy.GetCompletionsPerWindow(player);
        }

        /// <summary>
        /// Completions of this category the player has left this window. 0 when the category is
        /// spent, which is also what a player of no realm or a category outside the rotation gets.
        /// </summary>
        internal static int GetRemainingCompletions(GamePlayer player, string category)
        {
            if (player == null || !IsRotationCategory(category))
                return 0;

            int spent = player.GetDailyRotationCompletionCount(category, GetCurrentWindowStartUtc());
            int allowed = DoubleDailiesPolicy.GetCompletionsPerWindow(player);
            return allowed > spent ? allowed - spent : 0;
        }

        /// <summary>
        /// UTC start of the window a completion happening now belongs to. This is the published
        /// snapshot's window rather than the clock's, so that recording a completion and gating the
        /// next offer cannot disagree in the minute between a boundary and the roll that follows it.
        /// Before the first roll of a server's life there is no snapshot, so the clock answers.
        /// </summary>
        public static DateTime GetCurrentWindowStartUtc()
        {
            DateTime snapshotStartUtc = Volatile.Read(ref _snapshot).RotationStartUtc;

            if (snapshotStartUtc > DateTime.MinValue)
                return snapshotStartUtc;

            return GetCurrentRotationWindow().RotationStartUtc;
        }

        /// <summary>
        /// Notes a completion of a daily rotation quest on the row that persists it, so the category
        /// allowance survives a relog.
        /// </summary>
        public static void RecordCompletion(DbCharacterXRewardQuest charQuest)
        {
            RecordCompletion(charQuest, GetCurrentWindowStartUtc());
        }

        /// <summary>
        /// Notes a completion against a given window. A completion in a window the row does not
        /// already count for starts the count again rather than adding to a stale one. Pure, so the
        /// bookkeeping can be unit tested without a clock.
        /// </summary>
        public static void RecordCompletion(DbCharacterXRewardQuest charQuest, DateTime windowStartUtc)
        {
            if (charQuest == null)
                return;

            if (charQuest.DailyWindowStartUtc == windowStartUtc)
                charQuest.DailyWindowCount++;
            else
            {
                charQuest.DailyWindowStartUtc = windowStartUtc;
                charQuest.DailyWindowCount = 1;
            }
        }

        /// <summary>
        /// How much of a category's allowance one quest row has spent in the window starting at
        /// <paramref name="windowStartUtc"/>. A row carrying an older window has been superseded, and
        /// one with no window count at all falls back to its completion instant, so a quest finished
        /// before the counter existed still spends its allowance.
        /// </summary>
        public static int GetWindowCompletions(DbCharacterXRewardQuest charQuest, DateTime windowStartUtc)
        {
            if (charQuest == null)
                return 0;

            if (charQuest.DailyWindowCount > 0)
                return charQuest.DailyWindowStartUtc >= windowStartUtc ? charQuest.DailyWindowCount : 0;

            return charQuest.LastCompletedUtc >= windowStartUtc ? 1 : 0;
        }

        #endregion Offer gate

        #region Rotation

        /// <summary>
        /// Rolls any realm and category whose persisted rotation day is not the current one.
        /// Safe to call every tick.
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
                    Roll(rotationStartUtc, rotationDay, forcedRealm: eRealm.None, forcedCategory: null, forcedQuestId: 0, force: false);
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
        /// Forces a roll now, for GM testing. Pass a category to limit the roll to it, and a quest id
        /// to pin a specific quest instead of rolling.
        /// </summary>
        public static void ForceRoll(eRealm realm, string category = null, int questId = 0)
        {
            (DateTime rotationStartUtc, int rotationDay) = GetCurrentRotationWindow();

            lock (_rollLock)
            {
                Roll(rotationStartUtc, rotationDay, forcedRealm: realm, forcedCategory: category, forcedQuestId: questId, force: true);
            }
        }

        private static void Roll(DateTime rotationStartUtc, int rotationDay, eRealm forcedRealm, string forcedCategory, int forcedQuestId, bool force)
        {
            CategorySet categorySet = GetCategorySet();
            string[] categories = categorySet.Categories;

            if (categories.Length == 0)
                return;

            RotationSnapshot current = Volatile.Read(ref _snapshot);
            int[] activeQuestIds = new int[categories.Length * RealmSlotCount];

            // Carry forward anything the previous snapshot already knows, so a partial forced roll
            // does not blank the categories and realms it skips.
            for (int categoryIndex = 0; categoryIndex < categories.Length; categoryIndex++)
            {
                for (int realmIndex = 0; realmIndex < RealmSlotCount; realmIndex++)
                {
                    int carried = current.GetActiveQuestIdByName(categories[categoryIndex], realmIndex);
                    activeQuestIds[(categoryIndex * RealmSlotCount) + realmIndex] = carried;
                }
            }

            List<RewardQuestTemplate> templatesToRefresh = null;
            bool changed = false;

            for (int categoryIndex = 0; categoryIndex < categories.Length; categoryIndex++)
            {
                string category = categories[categoryIndex];

                if (force && !string.IsNullOrEmpty(forcedCategory) && !string.Equals(forcedCategory, category, StringComparison.OrdinalIgnoreCase))
                    continue;

                for (int realmIndex = (int)eRealm.Albion; realmIndex <= (int)eRealm.Hibernia; realmIndex++)
                {
                    eRealm realm = (eRealm)realmIndex;

                    if (force && forcedRealm != eRealm.None && forcedRealm != realm)
                        continue;

                    DBDailyQuestRotation row = LoadOrCreateRow(realm, category);
                    int slot = (categoryIndex * RealmSlotCount) + realmIndex;

                    if (!force && row.RotationDay == rotationDay)
                    {
                        // Already rolled for this window. Republish in case this is the first tick
                        // after a restart.
                        activeQuestIds[slot] = row.QuestID;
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
                        List<int> pool = GetPoolQuestIds(realm, category);

                        if (pool.Count == 0)
                        {
                            log.Warn($"Daily quest rotation: no quests with Category '{category}' found for {realm}");
                            incomingQuestId = 0;
                        }
                        else
                        {
                            if (pool.Count == 1)
                                log.Warn($"Daily quest rotation: {realm}/{category} pool has a single quest ({pool[0]}), so it repeats until more are authored");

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

                    activeQuestIds[slot] = incomingQuestId;
                    changed = true;

                    log.Info($"Daily quest rotation: {realm}/{category} day {rotationDay} quest {outgoingQuestId} -> {incomingQuestId} (window start {rotationStartUtc:u})");
                }
            }

            // The category array instance is stable until the property changes, so a reference
            // comparison catches renames and reorders that leave the count unchanged.
            bool snapshotIsStale = current.RotationDay != rotationDay
                || current.RotationStartUtc != rotationStartUtc
                || !ReferenceEquals(current.Categories, categories);

            if (!changed && !snapshotIsStale)
                return;

            Volatile.Write(ref _snapshot, new RotationSnapshot(categories, activeQuestIds, rotationStartUtc, rotationDay));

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

        private static DBDailyQuestRotation LoadOrCreateRow(eRealm realm, string category)
        {
            DBDailyQuestRotation row = DOLDB<DBDailyQuestRotation>.SelectObject(
                DB.Column(nameof(DBDailyQuestRotation.Realm)).IsEqualTo((byte)realm)
                    .And(DB.Column(nameof(DBDailyQuestRotation.Category)).IsEqualTo(category)));

            if (row == null)
            {
                row = new DBDailyQuestRotation
                {
                    Realm = (byte)realm,
                    Category = category,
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
        /// Current rotation state for a realm and category, for GM inspection.
        /// </summary>
        public static (int QuestID, int PreviousQuestID, int RotationDay, DateTime RotationStartUtc) GetRotationState(eRealm realm, string category)
        {
            DBDailyQuestRotation row = LoadOrCreateRow(realm, category);
            return (row.QuestID, row.PreviousQuestID, row.RotationDay, row.RotationStartUtc);
        }

        #endregion Persistence
    }
}
