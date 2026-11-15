using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// The cached realm standing of one account. Holds the loaded rows so a save is a write of what
    /// is already in memory, and holds a precomputed bonus lookup per realm so the hot path costs a
    /// field read and an array index.
    /// </summary>
    public sealed class RealmStandingState
    {
        /// <summary>Realms are 1-3, so index 0 is unused and every array is sized for direct indexing.</summary>
        public const int RealmSlots = 4;

        private static readonly EStandingBonus[] NoChoices = new EStandingBonus[RealmStandingCatalog.MaxRank + 1];

        private readonly DBRealmStanding[] _rows = new DBRealmStanding[RealmSlots];
        private readonly EStandingBonus[][] _choiceByRealm = new EStandingBonus[RealmSlots][];
        private readonly Dictionary<int, DBRealmStandingChoice> _choiceRows = new();
        private readonly DBRealmStandingDaily[] _todayRows = new DBRealmStandingDaily[RealmSlots];
        private readonly StandingBonusTable[] _bonusByRealm = new StandingBonusTable[RealmSlots];
        private HashSet<string> _contacts;
        private HashSet<string> _milestones;

        internal RealmStandingState(string accountName)
        {
            AccountName = accountName;
            SyncRoot = new object();
        }

        /// <summary>Guards every mutation. Hot path readers take the published array reference instead.</summary>
        internal object SyncRoot { get; }

        /// <summary>
        /// When this account was last handed out by the cache. The idle sweep reads it under the
        /// state lock so a state a caller is about to mutate is never dropped out from under it.
        /// </summary>
        internal DateTime LastTouchedUtc { get; set; }

        /// <summary>
        /// Set when the account is not allowed to take part at all, which today means it is below
        /// the staff priv level while the staff only switch is on. A blocked state carries no rows
        /// and is never handed out; it is cached only so the priv level is read once per account
        /// rather than once per award.
        /// </summary>
        internal bool IsBlocked { get; set; }

        public string AccountName { get; }

        internal DBRealmStandingAccount Account { get; set; }

        public int SwornRealm => Account?.SwornRealm ?? 0;

        /// <summary>
        /// Flexible standing: ranks arrive on their own and only the automatic bonuses are held.
        /// An account sworn to a realm is never flexible, which the oath path keeps true.
        /// </summary>
        public bool IsFlexible => Account?.StandingMode == (byte)EStandingMode.Flexible && SwornRealm == 0;

        public EStandingMode Mode => RealmStandingPolicy.GetMode(SwornRealm, Account?.StandingMode == (byte)EStandingMode.Flexible);

        /// <summary>When the standing settles, gating the next mode change and the next oath.</summary>
        public DateTime CanChangeModeAt => Account?.CanChangeModeAt ?? DateTime.MinValue;

        public int OverflowPoints => Account?.OverflowPoints ?? 0;

        public int OverflowRealm => Account?.OverflowRealm ?? 0;

        public int PendingPoints => Account?.PendingPoints ?? 0;

        public int EarnDayStreak => Account?.EarnDayStreak ?? 0;

        public DateTime CanSwearAgainAt => Account?.CanSwearAgainAt ?? DateTime.MinValue;

        public bool IsSwornTo(eRealm realm)
        {
            return SwornRealm != 0 && SwornRealm == (int)realm;
        }

        public static bool IsPlayableRealm(int realm)
        {
            return realm > 0 && realm < RealmSlots;
        }

        public int GetRank(int realm)
        {
            return IsPlayableRealm(realm) ? _rows[realm]?.Rank ?? 0 : 0;
        }

        public int GetStandingPoints(int realm)
        {
            return IsPlayableRealm(realm) ? _rows[realm]?.StandingPoints ?? 0 : 0;
        }

        public bool HasPendingDecision(int realm)
        {
            return IsPlayableRealm(realm) && (_rows[realm]?.PendingDecision ?? false);
        }

        /// <summary>Whether a change of this rank's bonus has been bought and not yet spent.</summary>
        public bool HasChangeCredit(int realm, int rank)
        {
            return TryGetChoiceRow(realm, rank, out DBRealmStandingChoice row) && row.ChangeCredit;
        }

        /// <summary>The chosen bonus at one rank, or None when the rank is unchosen or has no choice.</summary>
        public EStandingBonus GetChoice(int realm, int rank)
        {
            if (!IsPlayableRealm(realm) || rank < 1 || rank > RealmStandingCatalog.MaxRank)
                return EStandingBonus.None;

            EStandingBonus[] choices = _choiceByRealm[realm];
            return choices == null ? EStandingBonus.None : choices[rank];
        }

        /// <summary>
        /// The resolved bonuses for one realm. The table is replaced rather than mutated on a
        /// rebuild, so a reader always sees a consistent set of magnitudes and tiers.
        /// </summary>
        public StandingBonusTable GetBonusTable(int realm)
        {
            return IsPlayableRealm(realm) ? _bonusByRealm[realm] : null;
        }

        internal DBRealmStanding GetRow(int realm)
        {
            return IsPlayableRealm(realm) ? _rows[realm] : null;
        }

        internal void SetRow(int realm, DBRealmStanding row)
        {
            if (IsPlayableRealm(realm))
                _rows[realm] = row;
        }

        internal DBRealmStandingDaily GetTodayRow(int realm)
        {
            return IsPlayableRealm(realm) ? _todayRows[realm] : null;
        }

        internal void SetTodayRow(int realm, DBRealmStandingDaily row)
        {
            if (IsPlayableRealm(realm))
                _todayRows[realm] = row;
        }

        internal IReadOnlyCollection<DBRealmStandingChoice> ChoiceRows => _choiceRows.Values;

        internal static int GetChoiceKey(int realm, int rank)
        {
            return (realm * 16) + rank;
        }

        internal bool TryGetChoiceRow(int realm, int rank, out DBRealmStandingChoice row)
        {
            return _choiceRows.TryGetValue(GetChoiceKey(realm, rank), out row);
        }

        internal void SetChoiceRow(DBRealmStandingChoice row)
        {
            _choiceRows[GetChoiceKey(row.Realm, row.Rank)] = row;
            SetChoiceValue(row.Realm, row.Rank, (EStandingBonus)row.BonusId);
        }

        internal void RemoveChoiceRow(int realm, int rank)
        {
            _choiceRows.Remove(GetChoiceKey(realm, rank));
            SetChoiceValue(realm, rank, EStandingBonus.None);
        }

        private void SetChoiceValue(int realm, int rank, EStandingBonus bonus)
        {
            if (!IsPlayableRealm(realm) || rank < 1 || rank > RealmStandingCatalog.MaxRank)
                return;

            EStandingBonus[] choices = _choiceByRealm[realm];

            if (choices == null)
            {
                choices = new EStandingBonus[RealmStandingCatalog.MaxRank + 1];
                _choiceByRealm[realm] = choices;
            }

            choices[rank] = bonus;
        }

        /// <summary>
        /// Recomputes and republishes the bonus lookup for one realm.
        ///
        /// Flexible standing is resolved by withholding the choices rather than by deleting them:
        /// the rows stay where they are, so returning to neutral hands the player back the exact
        /// bonuses they had picked.
        /// </summary>
        internal void RebuildBonuses(int realm)
        {
            if (!IsPlayableRealm(realm))
                return;

            EStandingBonus[] choices = IsFlexible ? NoChoices : _choiceByRealm[realm] ?? NoChoices;

            _bonusByRealm[realm] = RealmStandingBonusMgr.BuildBonusTable(
                rank: GetRank(realm),
                choiceByRank: choices,
                isSworn: IsSwornTo((eRealm)realm));
        }

        internal void RebuildAllBonuses()
        {
            for (int realm = 1; realm < RealmSlots; realm++)
                RebuildBonuses(realm);
        }

        internal HashSet<string> Contacts => _contacts ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal void SetContacts(HashSet<string> contacts)
        {
            _contacts = contacts;
        }

        /// <summary>The keys of every one time source this account has already been paid for.</summary>
        internal HashSet<string> Milestones => _milestones ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal void SetMilestones(HashSet<string> milestones)
        {
            _milestones = milestones;
        }
    }
}
