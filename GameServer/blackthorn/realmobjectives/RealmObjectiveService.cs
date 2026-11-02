using System;
using System.Collections.Generic;
using System.Threading;
using Blackthorn.GS;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;

namespace DOL.GS
{
    /// <summary>
    /// Realm objectives: a realm wide goal any of the realm's players may work towards, chosen by
    /// the holders of a realm standing bonus. Each realm runs at most one objective per category.
    ///
    /// While one runs, holders vote for the next, and nobody but the voter sees a vote. When it is
    /// won or its time runs out, the most voted objective still possible starts straight away and
    /// every vote is cleared. With nothing voted the slot stays empty until a holder starts one.
    ///
    /// An account is paid once per objective, on the first of its characters to take part. The
    /// character that called for or voted for it earns a sponsor's share even without taking part.
    /// A reward for a character not in the world waits in <see cref="DBRealmObjectiveReward"/> until
    /// it next enters.
    ///
    /// The running objectives, their participants and the votes are held in memory and written
    /// through, so a restart picks them up where they were.
    /// </summary>
    public static class RealmObjectiveService
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>Short enough that a dungeon's grace period ends on time and a held player is caught promptly.</summary>
        private const int TickIntervalMilliseconds = 10 * 1000;

        private static readonly Lock _lock = new();
        private static readonly Dictionary<(eRealm realm, ERealmObjectiveCategory category), ActiveObjective> _active = new();

        /// <summary>
        /// Running objectives per category, indexed by category, so the kill hook can leave without
        /// taking the lock while nothing of its category runs. Written under the lock.
        /// </summary>
        private static readonly int[] _activeCounts = new int[(int) ERealmObjectiveCategory.PvE + 1];
        private static readonly Dictionary<(eRealm realm, ERealmObjectiveCategory category), Dictionary<string, DBRealmObjectiveVote>> _votes = new();
        private static readonly HashSet<string> _charactersOwed = new(StringComparer.Ordinal);
        private static readonly Dictionary<ERealmObjectiveCategory, RealmObjectiveItemPool> _resolvedItemPools = new();
        private static ECSGameTimer _timer;

        /// <summary>An objective a realm is pursuing right now.</summary>
        public sealed class ActiveObjective
        {
            internal ActiveObjective(DBRealmObjective row, IRealmObjectiveDefinition definition, RealmObjectiveCategorySettings settings)
            {
                Row = row;
                Definition = definition;
                Settings = settings;
            }

            public DBRealmObjective Row { get; }
            public IRealmObjectiveDefinition Definition { get; }
            public RealmObjectiveCategorySettings Settings { get; }
            public eRealm Realm => (eRealm) Row.Realm;
            public ERealmObjectiveCategory Category => (ERealmObjectiveCategory) Row.Category;

            /// <summary>Keyed by normalized account name.</summary>
            internal Dictionary<string, DBRealmObjectiveParticipant> Participants { get; } = new(StringComparer.Ordinal);

            internal bool Ended { get; set; }
        }

        private readonly record struct Payment(GamePlayer Player, RealmObjectiveReward Reward, string ObjectiveName, string ItemTemplateId);

        /// <summary>Whether any realm runs an objective of the category. Lock free.</summary>
        public static bool HasActive(ERealmObjectiveCategory category)
        {
            return Volatile.Read(ref _activeCounts[(int) category]) > 0;
        }

        /// <summary>Called under the lock.</summary>
        private static void SetActive(ActiveObjective active)
        {
            (eRealm, ERealmObjectiveCategory) key = (active.Realm, active.Category);

            if (!_active.ContainsKey(key))
                Volatile.Write(ref _activeCounts[(int) active.Category], _activeCounts[(int) active.Category] + 1);

            _active[key] = active;
        }

        /// <summary>Called under the lock.</summary>
        private static void RemoveActive(ActiveObjective active)
        {
            if (_active.Remove((active.Realm, active.Category)))
                Volatile.Write(ref _activeCounts[(int) active.Category], _activeCounts[(int) active.Category] - 1);
        }

        public static IRealmObjectiveCatalog GetCatalog(ERealmObjectiveCategory category)
        {
            return category switch
            {
                ERealmObjectiveCategory.RvR => RvrObjectiveCatalog.Instance,
                ERealmObjectiveCategory.PvE => PveObjectiveCatalog.Instance,
                _ => null
            };
        }

        #region Startup

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            try
            {
                Load();
            }
            catch (Exception exception)
            {
                if (log.IsErrorEnabled)
                    log.Error("Could not load realm objectives.", exception);
            }

            _timer ??= new ECSGameTimer(null, Tick, TickIntervalMilliseconds);
        }

        private static void Load()
        {
            List<ActiveObjective> orphaned = null;

            lock (_lock)
            {
                foreach (DBRealmObjective row in DOLDB<DBRealmObjective>.SelectObjects(
                    DB.Column(nameof(DBRealmObjective.Status)).IsEqualTo((byte) ERealmObjectiveStatus.Active)))
                {
                    ERealmObjectiveCategory category = (ERealmObjectiveCategory) row.Category;
                    RealmObjectiveCategorySettings settings = RealmObjectivePolicy.GetSettings(category);
                    IRealmObjectiveCatalog catalog = GetCatalog(category);
                    RealmObjectiveOption option = new((ERealmObjectiveKind) row.Kind, row.TargetId);

                    if (catalog != null && catalog.Definitions.Count == 0)
                    {
                        // The world gave the catalog nothing to build from, so nothing can be judged
                        // missing. The row is left running in the database for the next start.
                        if (log.IsWarnEnabled)
                            log.Warn($"Realm objective {row.Id} was not loaded: the {category} objective catalog is empty.");

                        continue;
                    }

                    if (settings == null || catalog == null || !catalog.TryGetDefinition(option, out IRealmObjectiveDefinition definition))
                    {
                        // The objective no longer exists, such as a keep taken out of the world. It
                        // is closed as expired so the realm is free to choose again.
                        row.Status = (byte) ERealmObjectiveStatus.Expired;
                        row.EndedAt = DateTime.UtcNow;
                        row.Dirty = true;
                        GameServer.Database.SaveObject(row);
                        continue;
                    }

                    ActiveObjective active = new(row, definition, settings);

                    foreach (DBRealmObjectiveParticipant participant in DOLDB<DBRealmObjectiveParticipant>.SelectObjects(
                        DB.Column(nameof(DBRealmObjectiveParticipant.ObjectiveId)).IsEqualTo(row.Id)))
                    {
                        active.Participants[participant.AccountName] = participant;
                    }

                    if (_active.TryGetValue((active.Realm, category), out ActiveObjective duplicate))
                    {
                        // Never expected. The later one wins and the earlier is closed.
                        (orphaned ??= new List<ActiveObjective>()).Add(duplicate);
                    }

                    SetActive(active);
                }

                foreach (DBRealmObjectiveVote vote in GameServer.Database.SelectAllObjects<DBRealmObjectiveVote>())
                    GetVotes(realm: (eRealm) vote.Realm, category: (ERealmObjectiveCategory) vote.Category)[vote.AccountName] = vote;

                foreach (DBRealmObjectiveReward reward in GameServer.Database.SelectAllObjects<DBRealmObjectiveReward>())
                    _charactersOwed.Add(reward.CharacterId);

                if (orphaned != null)
                {
                    for (int index = 0; index < orphaned.Count; index++)
                    {
                        ActiveObjective duplicate = orphaned[index];
                        duplicate.Ended = true;
                        duplicate.Row.Status = (byte) ERealmObjectiveStatus.Expired;
                        duplicate.Row.EndedAt = DateTime.UtcNow;
                        duplicate.Row.Dirty = true;
                        GameServer.Database.SaveObject(duplicate.Row);
                    }
                }
            }
        }

        private static int Tick(ECSGameTimer timer)
        {
            List<(ActiveObjective active, ERealmObjectiveStatus status)> ending = null;
            DateTime now = DateTime.UtcNow;

            lock (_lock)
            {
                foreach (ActiveObjective active in _active.Values)
                {
                    if (active.Row.EndsAt > now)
                        continue;

                    // An objective settled at expiry is won by whoever qualified along the way, so
                    // running out of time is how it completes, provided anyone did.
                    ERealmObjectiveStatus status = active.Definition.Settlement is ERealmObjectiveSettlement.AtExpiry && HasQualifier(active)
                        ? ERealmObjectiveStatus.Completed
                        : ERealmObjectiveStatus.Expired;

                    (ending ??= new List<(ActiveObjective, ERealmObjectiveStatus)>()).Add((active, status));
                }
            }

            if (ending != null)
            {
                for (int index = 0; index < ending.Count; index++)
                    End(active: ending[index].active, status: ending[index].status);
            }

            ObjectiveDownlevel.Sweep();
            return TickIntervalMilliseconds;
        }

        /// <summary>Called under the lock.</summary>
        private static bool HasQualifier(ActiveObjective active)
        {
            foreach (DBRealmObjectiveParticipant participant in active.Participants.Values)
            {
                if (active.Definition.IsQualified(participant))
                    return true;
            }

            return false;
        }

        #endregion

        #region Progress

        public static bool TryGetActive(eRealm realm, ERealmObjectiveCategory category, out ActiveObjective active)
        {
            lock (_lock)
            {
                return _active.TryGetValue((realm, category), out active);
            }
        }

        /// <summary>
        /// Credits the players with taking part. Only the first character of each account counts,
        /// and only players of the objective's realm. For an RvR objective, a player whose account
        /// fought for another realm within <see cref="RvrObjectiveRealmLockout.Window"/> is passed
        /// over and told when they can take part again.
        /// </summary>
        public static void Credit(ActiveObjective active, IEnumerable<GamePlayer> players)
        {
            List<GamePlayer> newlyCredited = null;
            List<(GamePlayer player, string message)> lockedOut = null;
            DateTime now = DateTime.UtcNow;
            bool rvr = active.Category is ERealmObjectiveCategory.RvR;

            lock (_lock)
            {
                if (active.Ended)
                    return;

                foreach (GamePlayer player in players)
                {
                    if (rvr
                        && player is BTPlayer btPlayer
                        && player.Realm == active.Realm
                        && RvrObjectiveRealmLockout.IsLockedOut(btPlayer, active.Realm, out eRealm lockingRealm, out TimeSpan remaining))
                    {
                        (lockedOut ??= new List<(GamePlayer, string)>()).Add((player,
                            $"Your account fought for {GlobalConstants.RealmToName(lockingRealm)} too recently to help {GlobalConstants.RealmToName(active.Realm)}'s objective, {active.Definition.Name}. "
                            + $"You can take part again in {RvrObjectiveRealmLockout.DescribeRemaining(remaining)}."));
                        continue;
                    }

                    if (StakeContributor(active, player, now, out bool newlyContributing) != null
                        && newlyContributing
                        && active.Definition.ParticipationMessage != null)
                    {
                        (newlyCredited ??= new List<GamePlayer>()).Add(player);
                    }
                }
            }

            SendToEach(newlyCredited, active.Definition.ParticipationMessage);

            if (lockedOut != null)
            {
                for (int index = 0; index < lockedOut.Count; index++)
                    lockedOut[index].player.Out.SendMessage(lockedOut[index].message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Records that <paramref name="players"/>, all of the objective's realm, shared in killing
        /// one of its targets. An objective settled at expiry marks the target against each account,
        /// which qualifies once it has them all. Any other marks it against the realm, which wins
        /// once it has them all, and credits every account that shared in any.
        /// </summary>
        public static void RecordTargetKill(ActiveObjective active, int targetIndex, string targetName, IEnumerable<GamePlayer> players)
        {
            long bit = 1L << targetIndex;
            int targetCount = active.Definition.TargetNames.Count;
            DateTime now = DateTime.UtcNow;
            List<(GamePlayer player, string message)> messages = null;
            List<GamePlayer> newlyCredited = null;
            bool won = false;
            int realmKilled = 0;

            lock (_lock)
            {
                if (active.Ended)
                    return;

                bool perAccount = active.Definition.Settlement is ERealmObjectiveSettlement.AtExpiry;

                // A raid kill touches every participant; write them as one batch rather than a
                // transaction each. Still inside the lock, so no other kill can interleave.
                PendingParticipantWrites writes = new();

                foreach (GamePlayer player in players)
                {
                    DBRealmObjectiveParticipant participant = StakeContributor(active, player, now, out bool newlyContributing, writes);

                    if (participant == null)
                        continue;

                    if (!perAccount)
                    {
                        if (newlyContributing && active.Definition.ParticipationMessage != null)
                            (newlyCredited ??= new List<GamePlayer>()).Add(player);

                        continue;
                    }

                    if ((participant.ProgressMask & bit) != 0)
                        continue;

                    participant.ProgressMask |= bit;
                    participant.Dirty = true;
                    writes.Save(participant);

                    int killed = RealmObjectivePolicy.CountMask(participant.ProgressMask);
                    string message = killed >= targetCount
                        ? $"You have shared in every kill {active.Definition.Name} asks for. You will be rewarded when the objective ends."
                        : $"{active.Definition.Name}: you have shared in killing {killed} of {targetCount}.";

                    (messages ??= new List<(GamePlayer, string)>()).Add((player, message));
                }

                writes.Flush();

                if (!perAccount && (active.Row.ProgressMask & bit) == 0)
                {
                    active.Row.ProgressMask |= bit;
                    active.Row.Dirty = true;
                    GameServer.Database.SaveObject(active.Row);

                    realmKilled = RealmObjectivePolicy.CountMask(active.Row.ProgressMask);
                    won = realmKilled >= targetCount;
                }
            }

            if (messages != null)
            {
                for (int index = 0; index < messages.Count; index++)
                    messages[index].player.Out.SendMessage(messages[index].message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            SendToEach(newlyCredited, active.Definition.ParticipationMessage);

            if (realmKilled > 0 && !won)
                AnnounceToRealm(active.Realm, $"{targetName} has fallen to {GlobalConstants.RealmToName(active.Realm)} for its objective, {active.Definition.Name}: {realmKilled} of {targetCount} slain.");

            if (won)
                Complete(active);
        }

        /// <summary>
        /// The account's stake, created or updated so that it names the player's character as the
        /// one that contributed, unless another of the account's characters already has. Null for a
        /// player who cannot hold a stake. Called under the lock.
        /// </summary>
        /// <summary>Participant rows collected under the lock and written together.</summary>
        private sealed class PendingParticipantWrites
        {
            private List<DataObject> _adds;
            private List<DataObject> _saves;

            public void Add(DBRealmObjectiveParticipant row) => (_adds ??= new List<DataObject>()).Add(row);

            public void Save(DBRealmObjectiveParticipant row)
            {
                // A row added in this batch is inserted with its final values.
                if (_adds != null && _adds.Contains(row))
                    return;

                _saves ??= new List<DataObject>();
                if (!_saves.Contains(row))
                    _saves.Add(row);
            }

            public void Flush()
            {
                if (_adds != null)
                    GameServer.Database.AddObject(_adds);

                if (_saves != null)
                    GameServer.Database.SaveObject(_saves);
            }
        }

        private static DBRealmObjectiveParticipant StakeContributor(ActiveObjective active, GamePlayer player, DateTime now, out bool newlyContributing, PendingParticipantWrites writes = null)
        {
            newlyContributing = false;

            if (player == null || player.Realm != active.Realm)
                return null;

            string accountName = RealmStandingService.NormalizeAccountName(player.Client?.Account?.Name);
            string characterId = player.DBCharacter?.ObjectId;

            if (accountName.Length == 0 || string.IsNullOrEmpty(characterId))
                return null;

            if (active.Participants.TryGetValue(accountName, out DBRealmObjectiveParticipant participant))
            {
                if (participant.ContributorCharacterId != null)
                    return participant;

                participant.ContributorCharacterId = characterId;
                participant.ContributedAt = now;
                participant.Dirty = true;

                if (writes != null)
                    writes.Save(participant);
                else
                    GameServer.Database.SaveObject(participant);
            }
            else
            {
                participant = new DBRealmObjectiveParticipant
                {
                    ObjectiveId = active.Row.Id,
                    AccountName = accountName,
                    ContributorCharacterId = characterId,
                    ContributedAt = now
                };

                if (writes != null)
                    writes.Add(participant);
                else
                    GameServer.Database.AddObject(participant);

                active.Participants[accountName] = participant;
            }

            newlyContributing = true;
            return participant;
        }

        private static void SendToEach(List<GamePlayer> players, string message)
        {
            if (players == null || message == null)
                return;

            for (int index = 0; index < players.Count; index++)
                players[index].Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        public static void Complete(ActiveObjective active)
        {
            End(active: active, status: ERealmObjectiveStatus.Completed);
        }

        /// <summary>
        /// Staff override: ends the realm's running objective now, either as won, which pays
        /// everyone with a stake in it, or as expired, which pays nobody. The vote is promoted
        /// exactly as it would be at a natural end.
        /// </summary>
        public static RealmStandingResult AdminEnd(eRealm realm, ERealmObjectiveCategory category, bool complete)
        {
            if (!TryGetActive(realm: realm, category: category, active: out ActiveObjective active))
                return RealmStandingResult.Fail($"{GlobalConstants.RealmToName(realm)} has no {category} objective running.");

            End(active: active, status: complete ? ERealmObjectiveStatus.Completed : ERealmObjectiveStatus.Expired);

            string outcome = complete ? "completed" : "expired";
            string next = TryGetActive(realm: realm, category: category, active: out ActiveObjective promoted)
                ? $" The vote promoted {promoted.Definition.Name}."
                : " Nothing was voted to follow it.";

            return RealmStandingResult.Ok($"{GlobalConstants.RealmToName(realm)}'s {category} objective, {active.Definition.Name}, was {outcome}.{next}");
        }

        private static void End(ActiveObjective active, ERealmObjectiveStatus status)
        {
            List<Payment> payments = null;
            ActiveObjective promoted;

            lock (_lock)
            {
                if (active.Ended)
                    return;

                active.Ended = true;
                RemoveActive(active);

                active.Row.Status = (byte) status;
                active.Row.EndedAt = DateTime.UtcNow;
                active.Row.Dirty = true;
                GameServer.Database.SaveObject(active.Row);

                if (status is ERealmObjectiveStatus.Completed)
                    payments = SettleRewards(active);

                promoted = PromoteNext(realm: active.Realm, category: active.Category);
            }

            ObjectiveDownlevel.OnObjectiveEnded(active);

            string realmName = GlobalConstants.RealmToName(active.Realm);

            AnnounceToRealm(active.Realm, status is ERealmObjectiveStatus.Completed
                ? $"{realmName} has won its objective: {active.Definition.Name}! Everyone who played a part is rewarded."
                : $"Time has run out on {realmName}'s objective: {active.Definition.Name}.");

            if (payments != null)
            {
                for (int index = 0; index < payments.Count; index++)
                {
                    Payment payment = payments[index];
                    Pay(player: payment.Player, reward: payment.Reward, objectiveName: payment.ObjectiveName, itemTemplateId: payment.ItemTemplateId);
                }
            }

            if (promoted != null)
                AnnounceStarted(promoted);
            else
                AnnounceToRealm(active.Realm, $"{realmName} has no objective. Any who hold the {RealmStandingCatalog.GetBonusName(active.Settings.Bonus)} standing bonus may now choose the next one.");
        }

        /// <summary>
        /// Works out every account's reward. Characters in the world are returned to be paid at
        /// once, and the rest are written down to collect on entering. Called under the lock.
        /// </summary>
        private static List<Payment> SettleRewards(ActiveObjective active)
        {
            if (active.Participants.Count == 0)
                return null;

            Dictionary<string, GamePlayer> online = new(StringComparer.Ordinal);

            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                string characterId = player.DBCharacter?.ObjectId;

                if (characterId != null)
                    online[characterId] = player;
            }

            List<Payment> payments = new();
            DateTime now = DateTime.UtcNow;

            // Read once as the objective settles, so a reward written down for a character to
            // collect later pays exactly what it would have paid in person.
            double relicFactor = RelicMgr.GetStandingFactor(active.Realm);

            foreach (DBRealmObjectiveParticipant participant in active.Participants.Values)
            {
                // A clear asks for the whole roster, so an account that shared in only part of it
                // is paid as a sponsor if it sponsored, and not at all otherwise.
                bool participated = active.Definition.IsQualified(participant);
                bool sponsored = participant.SponsorCharacterId != null;
                bool swornToRealm = RealmStandingService.GetState(participant.AccountName)?.IsSwornTo(active.Realm) == true;
                bool sworn = participated && swornToRealm;

                RealmObjectiveReward reward = RealmObjectivePolicy.CalculateReward(
                    settings: active.Settings,
                    valueFraction: active.Definition.ValueFraction,
                    participated: participated,
                    sponsored: sponsored,
                    sworn: sworn,
                    relicFactor: relicFactor);

                if (reward.IsEmpty)
                    continue;

                string characterId = participated ? participant.ContributorCharacterId : participant.SponsorCharacterId;
                string itemTemplateId = RollItem(settings: active.Settings, realm: active.Realm, chance: reward.ItemChance, sworn: swornToRealm);

                if (online.TryGetValue(characterId, out GamePlayer player) && IsInWorld(player))
                {
                    payments.Add(new Payment(player, reward, active.Definition.Name, itemTemplateId));
                    continue;
                }

                GameServer.Database.AddObject(new DBRealmObjectiveReward
                {
                    CharacterId = characterId,
                    ObjectiveId = active.Row.Id,
                    ObjectiveName = active.Definition.Name,
                    RealmPoints = reward.RealmPoints,
                    BountyPoints = reward.BountyPoints,
                    Money = reward.Money,
                    ExperienceBubbles = reward.ExperienceBubbles,
                    ItemTemplateId = itemTemplateId,
                    CreatedAt = now
                });

                _charactersOwed.Add(characterId);
            }

            return payments;
        }

        /// <summary>
        /// The item a reward carries, rolled once when it is settled so a reward waiting for its
        /// character pays the same item it would have paid at once. First whether it carries one at
        /// all, on the reward's item chance, then which, from the realm's pool. Null when it carries
        /// none. Called under the lock.
        /// </summary>
        private static string RollItem(RealmObjectiveCategorySettings settings, eRealm realm, double chance, bool sworn)
        {
            if (settings.RewardItems == null || chance <= 0.0 || Util.RandomDouble() >= chance)
                return null;

            return GetResolvedPool(settings).Pick(realm: realm, sworn: sworn, rarityRoll: Util.RandomDouble(), pickRoll: Util.RandomDouble());
        }

        /// <summary>
        /// The category's item pool with every item the database lacks taken out, worked out on first
        /// use, once the item cache is loaded. Called under the lock.
        ///
        /// It is worked out once for the life of the server: an item template added or corrected
        /// afterwards, even through StartDbCache.AddOrUpdateItemTemplates, only joins the pool after
        /// a restart. Were every item missing at that first use, the pool would stay empty and a
        /// reward that wins its item roll would carry none until then.
        /// </summary>
        private static RealmObjectiveItemPool GetResolvedPool(RealmObjectiveCategorySettings settings)
        {
            if (_resolvedItemPools.TryGetValue(settings.Category, out RealmObjectiveItemPool pool))
                return pool;

            pool = settings.RewardItems.Resolve(
                exists: static id => StartDbCache.GetItemTemplate(id) != null,
                onMissing: id =>
                {
                    if (log.IsWarnEnabled)
                        log.Warn($"Realm objective reward item {id} is not in the database and is left out of the {settings.Category} reward pool.");
                });

            _resolvedItemPools[settings.Category] = pool;
            return pool;
        }

        /// <summary>
        /// Starts whatever the vote promotes and clears the votes either way. Null when nothing
        /// voted for is possible. Called under the lock.
        /// </summary>
        private static ActiveObjective PromoteNext(eRealm realm, ERealmObjectiveCategory category)
        {
            Dictionary<string, DBRealmObjectiveVote> votes = GetVotes(realm, category);
            IRealmObjectiveCatalog catalog = GetCatalog(category);
            RealmObjectiveCategorySettings settings = RealmObjectivePolicy.GetSettings(category);

            if (votes.Count == 0 || catalog == null || settings == null)
            {
                ClearVotes(votes);
                return null;
            }

            List<(RealmObjectiveOption option, DateTime votedAt)> cast = new(votes.Count);

            foreach (DBRealmObjectiveVote vote in votes.Values)
                cast.Add((new RealmObjectiveOption((ERealmObjectiveKind) vote.Kind, vote.TargetId), vote.VotedAt));

            RealmObjectiveOption? pick = RealmObjectivePolicy.PickPromotion(
                tallies: RealmObjectivePolicy.Tally(cast),
                isPossible: option => catalog.TryGetDefinition(option, out IRealmObjectiveDefinition candidate)
                    && candidate.IsAvailableTo(realm)
                    && candidate.IsPossible(realm));

            if (pick is not RealmObjectiveOption chosen || !catalog.TryGetDefinition(chosen, out IRealmObjectiveDefinition definition))
            {
                ClearVotes(votes);
                return null;
            }

            List<(string accountName, string characterId)> sponsors = new();

            foreach (DBRealmObjectiveVote vote in votes.Values)
            {
                if (vote.Kind == (int) chosen.Kind && vote.TargetId == chosen.TargetId)
                    sponsors.Add((vote.AccountName, vote.CharacterId));
            }

            return Activate(realm: realm, settings: settings, definition: definition, startedByAccount: null, sponsors: sponsors);
        }

        /// <summary>Starts an objective and clears the votes, which belong to the one before. Called under the lock.</summary>
        private static ActiveObjective Activate(
            eRealm realm,
            RealmObjectiveCategorySettings settings,
            IRealmObjectiveDefinition definition,
            string startedByAccount,
            IReadOnlyList<(string accountName, string characterId)> sponsors)
        {
            DateTime now = DateTime.UtcNow;

            DBRealmObjective row = new()
            {
                Realm = (byte) realm,
                Category = (byte) settings.Category,
                Kind = (int) definition.Option.Kind,
                TargetId = definition.Option.TargetId,
                Status = (byte) ERealmObjectiveStatus.Active,
                StartedAt = now,
                EndsAt = now + settings.Duration,
                StartedByAccount = startedByAccount
            };

            GameServer.Database.AddObject(row);

            ActiveObjective active = new(row, definition, settings);

            for (int index = 0; index < sponsors.Count; index++)
            {
                DBRealmObjectiveParticipant participant = new()
                {
                    ObjectiveId = row.Id,
                    AccountName = sponsors[index].accountName,
                    SponsorCharacterId = sponsors[index].characterId
                };

                GameServer.Database.AddObject(participant);
                active.Participants[participant.AccountName] = participant;
            }

            SetActive(active);
            ClearVotes(GetVotes(realm, settings.Category));
            return active;
        }

        #endregion

        #region Choosing

        /// <summary>Starts an objective on an empty slot. Only a holder of the category's bonus may.</summary>
        public static RealmStandingResult TryStart(GamePlayer player, ERealmObjectiveCategory category, string optionKey)
        {
            if (!TryResolveChooser(player, category, optionKey, out RealmObjectiveCategorySettings settings, out IRealmObjectiveDefinition definition, out string accountName, out string characterId, out string error))
                return RealmStandingResult.Fail(error);

            ActiveObjective started;

            lock (_lock)
            {
                if (_active.TryGetValue((player.Realm, category), out ActiveObjective running))
                    return RealmStandingResult.Fail($"Your realm is already pursuing {running.Definition.Name}. Vote for what should follow it instead.");

                if (!definition.IsPossible(player.Realm))
                    return RealmStandingResult.Fail($"Your realm already has what {definition.Name} asks for. Choose another objective.");

                started = Activate(
                    realm: player.Realm,
                    settings: settings,
                    definition: definition,
                    startedByAccount: accountName,
                    sponsors: new[] { (accountName, characterId) });
            }

            AnnounceStarted(started);
            return RealmStandingResult.Ok($"You have called your realm to {definition.Name}.");
        }

        /// <summary>
        /// Casts or changes the account's vote for what follows the running objective. Only a
        /// holder of the category's bonus may, and only while an objective is running.
        /// </summary>
        public static RealmStandingResult TryVote(GamePlayer player, ERealmObjectiveCategory category, string optionKey)
        {
            if (!TryResolveChooser(player, category, optionKey, out _, out IRealmObjectiveDefinition definition, out string accountName, out string characterId, out string error))
                return RealmStandingResult.Fail(error);

            lock (_lock)
            {
                if (!_active.ContainsKey((player.Realm, category)))
                    return RealmStandingResult.Fail("Your realm has no objective running. Start one instead of voting.");

                Dictionary<string, DBRealmObjectiveVote> votes = GetVotes(player.Realm, category);

                if (votes.TryGetValue(accountName, out DBRealmObjectiveVote vote))
                {
                    vote.Kind = (int) definition.Option.Kind;
                    vote.TargetId = definition.Option.TargetId;
                    vote.CharacterId = characterId;
                    vote.VotedAt = DateTime.UtcNow;
                    vote.Dirty = true;
                    GameServer.Database.SaveObject(vote);
                }
                else
                {
                    vote = new DBRealmObjectiveVote
                    {
                        AccountName = accountName,
                        Realm = (byte) player.Realm,
                        Category = (byte) category,
                        Kind = (int) definition.Option.Kind,
                        TargetId = definition.Option.TargetId,
                        CharacterId = characterId,
                        VotedAt = DateTime.UtcNow
                    };

                    GameServer.Database.AddObject(vote);
                    votes[accountName] = vote;
                }
            }

            return RealmStandingResult.Ok($"Your vote is cast for {definition.Name}.");
        }

        private static bool TryResolveChooser(
            GamePlayer player,
            ERealmObjectiveCategory category,
            string optionKey,
            out RealmObjectiveCategorySettings settings,
            out IRealmObjectiveDefinition definition,
            out string accountName,
            out string characterId,
            out string error)
        {
            settings = RealmObjectivePolicy.GetSettings(category);
            definition = null;
            accountName = RealmStandingService.NormalizeAccountName(player?.Client?.Account?.Name);
            characterId = player?.DBCharacter?.ObjectId;
            error = null;

            IRealmObjectiveCatalog catalog = GetCatalog(category);

            if (settings == null || catalog == null)
            {
                error = "Those objectives are not available yet.";
                return false;
            }

            if (accountName.Length == 0 || string.IsNullOrEmpty(characterId))
            {
                error = "Log in to a character to choose your realm's objective.";
                return false;
            }

            if (!RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: settings.Bonus, value: out _))
            {
                error = $"Only those who hold the {RealmStandingCatalog.GetBonusName(settings.Bonus)} standing bonus may choose your realm's objective.";
                return false;
            }

            if (!RealmObjectiveOption.TryParse(optionKey, out RealmObjectiveOption option)
                || !catalog.TryGetDefinition(option, out definition)
                || !definition.IsAvailableTo(player.Realm))
            {
                error = "That is not an objective your realm can choose.";
                return false;
            }

            return true;
        }

        /// <summary>Called under the lock.</summary>
        private static Dictionary<string, DBRealmObjectiveVote> GetVotes(eRealm realm, ERealmObjectiveCategory category)
        {
            if (!_votes.TryGetValue((realm, category), out Dictionary<string, DBRealmObjectiveVote> votes))
            {
                votes = new Dictionary<string, DBRealmObjectiveVote>(StringComparer.Ordinal);
                _votes[(realm, category)] = votes;
            }

            return votes;
        }

        /// <summary>Called under the lock.</summary>
        private static void ClearVotes(Dictionary<string, DBRealmObjectiveVote> votes)
        {
            if (votes.Count == 0)
                return;

            GameServer.Database.DeleteObject(new List<DataObject>(votes.Values));
            votes.Clear();
        }

        #endregion

        #region Status

        /// <summary>What the launcher shows one player of their realm's objectives in a category.</summary>
        public static RealmObjectiveStatusDto BuildStatus(GamePlayer player, ERealmObjectiveCategory category)
        {
            RealmObjectiveCategorySettings settings = RealmObjectivePolicy.GetSettings(category);
            IRealmObjectiveCatalog catalog = GetCatalog(category);

            RealmObjectiveStatusDto status = new()
            {
                category = category.ToString(),
                available = settings != null && catalog != null,
                realm = (int) (player?.Realm ?? eRealm.None)
            };

            if (!status.available || player == null)
                return status;

            eRealm realm = player.Realm;
            string accountName = RealmStandingService.NormalizeAccountName(player.Client?.Account?.Name);

            status.bonusName = RealmStandingCatalog.GetBonusName(settings.Bonus);
            status.canChoose = RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: settings.Bonus, value: out _);
            status.durationHours = settings.Duration.TotalHours;
            status.fullReward = new RealmObjectiveRewardDto
            {
                realmPoints = settings.RealmPoints,
                bountyPoints = settings.BountyPoints,
                money = settings.Money,
                experienceBubbles = settings.ExperienceBubbles,
                itemChance = settings.RewardItems != null ? 1.0 : 0.0
            };
            status.swornMultiplier = RealmObjectivePolicy.SwornMultiplier;
            status.sponsorMultiplier = RealmObjectivePolicy.SponsorMultiplier;
            status.absentSponsorShare = RealmObjectivePolicy.AbsentSponsorShare;

            IReadOnlyList<IRealmObjectiveDefinition> definitions = catalog.Definitions;
            status.options = new List<RealmObjectiveOptionDto>(definitions.Count);

            for (int index = 0; index < definitions.Count; index++)
            {
                if (definitions[index].IsAvailableTo(realm))
                    status.options.Add(Describe(definitions[index], realm));
            }

            lock (_lock)
            {
                if (_active.TryGetValue((realm, category), out ActiveObjective active))
                {
                    active.Participants.TryGetValue(accountName, out DBRealmObjectiveParticipant participant);
                    DateTime now = DateTime.UtcNow;

                    status.active = new RealmObjectiveActiveDto
                    {
                        objective = Describe(active.Definition, realm),
                        startedAt = active.Row.StartedAt,
                        endsAt = active.Row.EndsAt,
                        secondsLeft = Math.Max(0L, (long) (active.Row.EndsAt - now).TotalSeconds),
                        participating = participant?.ContributorCharacterId != null,
                        qualified = participant != null && active.Definition.IsQualified(participant),
                        sponsoring = participant?.SponsorCharacterId != null,
                        targets = DescribeTargets(active, participant)
                    };

                    if (active.Definition is PveObjective { DownlevelLevel: > 0 })
                    {
                        DateTime enforcedAt = ObjectiveDownlevel.GetEnforcedAt(active);
                        status.active.downlevelAt = enforcedAt;
                        status.active.downlevelSecondsLeft = Math.Max(0L, (long) (enforcedAt - now).TotalSeconds);
                    }
                }

                if (accountName.Length > 0 && GetVotes(realm, category).TryGetValue(accountName, out DBRealmObjectiveVote vote))
                    status.myVote = new RealmObjectiveOption((ERealmObjectiveKind) vote.Kind, vote.TargetId).Key;
            }

            return status;
        }

        private static RealmObjectiveOptionDto Describe(IRealmObjectiveDefinition definition, eRealm realm)
        {
            return new RealmObjectiveOptionDto
            {
                key = definition.Option.Key,
                kind = definition.Option.Kind.ToString(),
                name = definition.Name,
                description = definition.Description,
                valueFraction = definition.ValueFraction,
                possible = definition.IsPossible(realm),
                settlesAtExpiry = definition.Settlement is ERealmObjectiveSettlement.AtExpiry,
                downlevelLevel = definition is PveObjective pve ? pve.DownlevelLevel : 0
            };
        }

        /// <summary>
        /// Each target and whether it is done: by the account for an objective it must clear itself,
        /// by the realm for one the realm wins together. Null for an objective with no targets.
        /// Called under the lock.
        /// </summary>
        private static List<RealmObjectiveTargetDto> DescribeTargets(ActiveObjective active, DBRealmObjectiveParticipant participant)
        {
            IReadOnlyList<string> names = active.Definition.TargetNames;

            if (names.Count == 0)
                return null;

            long mask = active.Definition.Settlement is ERealmObjectiveSettlement.AtExpiry
                ? participant?.ProgressMask ?? 0
                : active.Row.ProgressMask;

            List<RealmObjectiveTargetDto> targets = new(names.Count);

            for (int index = 0; index < names.Count; index++)
                targets.Add(new RealmObjectiveTargetDto { name = names[index], done = (mask & (1L << index)) != 0 });

            return targets;
        }

        #endregion

        #region Paying

        /// <summary>
        /// Pays a character every objective reward that waited for them. Called as they enter the
        /// world and as they arrive in a new region, and costs a set lookup when nothing is owed.
        /// </summary>
        public static void PayPending(GamePlayer player)
        {
            string characterId = player?.DBCharacter?.ObjectId;

            if (characterId == null)
                return;

            lock (_lock)
            {
                if (!_charactersOwed.Remove(characterId))
                    return;
            }

            List<DBRealmObjectiveReward> rewards = DOLDB<DBRealmObjectiveReward>.SelectObjects(
                DB.Column(nameof(DBRealmObjectiveReward.CharacterId)).IsEqualTo(characterId));

            if (rewards.Count == 0)
                return;

            if (!GameServer.Database.DeleteObject(new List<DataObject>(rewards)))
            {
                // Left in place to try again next time rather than risk paying it twice.
                lock (_lock)
                {
                    _charactersOwed.Add(characterId);
                }

                if (log.IsErrorEnabled)
                    log.Error($"Could not clear the realm objective rewards owed to character {characterId}.");

                return;
            }

            for (int index = 0; index < rewards.Count; index++)
            {
                DBRealmObjectiveReward row = rewards[index];
                Pay(
                    player: player,
                    reward: new RealmObjectiveReward(row.RealmPoints, row.BountyPoints, row.Money, row.ExperienceBubbles),
                    objectiveName: row.ObjectiveName,
                    itemTemplateId: row.ItemTemplateId);
            }
        }

        private static void Pay(GamePlayer player, RealmObjectiveReward reward, string objectiveName, string itemTemplateId)
        {
            player.Out.SendMessage($"You are rewarded for your part in your realm's objective, {objectiveName}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            // Paid flat: the reward is set by the objective, so no rate, zone, relic or rested bonus
            // touches it and realm point sharing never takes a cut of it.
            lock (player.AwardLock)
            {
                if (reward.RealmPoints > 0)
                    player.GainRealmPoints(amount: reward.RealmPoints, modify: false, sendMessage: true, notify: true, options: ERealmPointGainOptions.Flat);

                if (reward.BountyPoints > 0)
                    player.GainBountyPoints(amount: reward.BountyPoints, modify: false, sendMessage: true, notify: true);

                long experience = RealmObjectivePolicy.GetExperience(
                    bubbles: reward.ExperienceBubbles,
                    oneBubble: RestedExperienceTutorialQuest.CalculateOneBubbleReward(player));

                if (experience > 0)
                    player.GainExperience(xpSource: eXPSource.Quest, exp: experience, allowMultiply: false);
            }

            if (reward.Money > 0)
                player.AddMoney(source: EMoneySource.RealmObjective, money: reward.Money, messageFormat: "You receive {0} for your realm's objective.");

            if (itemTemplateId != null)
                GiveItem(player, itemTemplateId);
        }

        /// <summary>
        /// Gives the reward item wherever there is room: the backpack, then the character's vault,
        /// then the account vault, and failing all three at the player's feet.
        /// </summary>
        private static void GiveItem(GamePlayer player, string itemTemplateId)
        {
            DbItemTemplate template = StartDbCache.GetItemTemplate(itemTemplateId);

            if (template == null)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Realm objective reward item {itemTemplateId} does not exist, so {player.Name} was not given it.");

                return;
            }

            DbInventoryItem item = GameInventoryItem.Create(template);
            string where;

            if (TryAddToInventory(player, item, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                where = "your backpack";
            else if (TryAddToInventory(player, item, eInventorySlot.FirstVault, eInventorySlot.LastVault))
                where = "your vault";
            else if (AccountVaultDelivery.TryDeliverOnline(player, item))
                where = "your account vault";
            else
            {
                player.CreateItemOnTheGround(item);
                where = "the ground at your feet, as you have no room for it";
            }

            InventoryLogging.LogInventoryAction("(RealmObjective)", player, eInventoryActionType.Quest, template);
            player.Out.SendMessage($"Your reward, {template.Name}, has been placed in {where}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static bool TryAddToInventory(GamePlayer player, DbInventoryItem item, eInventorySlot first, eInventorySlot last)
        {
            eInventorySlot slot = player.Inventory.FindFirstEmptySlot(first, last);
            return slot != eInventorySlot.Invalid && player.Inventory.AddItem(slot, item);
        }

        private static bool IsInWorld(GamePlayer player)
        {
            return player.ObjectState is GameObject.eObjectState.Active && player.Client?.IsPlaying == true;
        }

        #endregion

        #region Announcements

        private static void AnnounceStarted(ActiveObjective active)
        {
            string realmName = GlobalConstants.RealmToName(active.Realm);
            string headline = $"{realmName} takes up a new objective: {active.Definition.Name}! It lasts for {active.Settings.Duration.TotalHours:0.#} hours.";

            foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRealm(active.Realm))
            {
                player.Out.SendMessage(headline, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage(active.Definition.Description, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                DOL.GS.Keeps.PlayerMgr.PlayRealmHorn(player, active.Realm);
            }
        }

        /// <summary>
        /// Reminds a player who has just come in from character select of every objective their
        /// realm is pursuing, in the help channel. Not sent on a zone change.
        /// </summary>
        public static void SendRunningObjectives(GamePlayer player)
        {
            if (player == null || !RealmStandingService.IsAllowedForPrivLevel((int) (player.Client?.Account?.PrivLevel ?? 0)))
                return;

            string accountName = RealmStandingService.NormalizeAccountName(player.Client?.Account?.Name);
            List<string> lines = null;
            DateTime now = DateTime.UtcNow;

            lock (_lock)
            {
                foreach (ERealmObjectiveCategory category in new[] { ERealmObjectiveCategory.RvR, ERealmObjectiveCategory.PvE })
                {
                    if (!_active.TryGetValue((player.Realm, category), out ActiveObjective active))
                        continue;

                    TimeSpan left = active.Row.EndsAt - now;
                    string line = $"[{category} Objective] {GlobalConstants.RealmToName(active.Realm)} is pursuing {active.Definition.Name}, with {RvrObjectiveRealmLockout.DescribeRemaining(left > TimeSpan.Zero ? left : TimeSpan.Zero)} left.";

                    if (active.Definition.Settlement is ERealmObjectiveSettlement.AtExpiry
                        && active.Participants.TryGetValue(accountName, out DBRealmObjectiveParticipant participant))
                    {
                        line += $" You have shared in {RealmObjectivePolicy.CountMask(participant.ProgressMask)} of {active.Definition.TargetNames.Count} kills.";
                    }

                    (lines ??= new List<string>(2)).Add(line);
                }
            }

            if (lines == null)
                return;

            for (int index = 0; index < lines.Count; index++)
                ChatUtil.SendHelpMessage(player, lines[index]);

            ChatUtil.SendHelpMessage(player, "See the Objectives tab of the Realm Standing window (/standing) for details.");
        }

        private static void AnnounceToRealm(eRealm realm, string message)
        {
            foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRealm(realm))
                player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        #endregion
    }

    public sealed class RealmObjectiveStatusDto
    {
        public string category { get; set; }
        public bool available { get; set; }
        public int realm { get; set; }
        public string bonusName { get; set; }
        public bool canChoose { get; set; }
        public double durationHours { get; set; }
        public RealmObjectiveRewardDto fullReward { get; set; }
        public double swornMultiplier { get; set; }
        public double sponsorMultiplier { get; set; }
        public double absentSponsorShare { get; set; }
        public RealmObjectiveActiveDto active { get; set; }
        public string myVote { get; set; }
        public List<RealmObjectiveOptionDto> options { get; set; }
    }

    public sealed class RealmObjectiveActiveDto
    {
        public RealmObjectiveOptionDto objective { get; set; }
        public DateTime startedAt { get; set; }
        public DateTime endsAt { get; set; }
        public long secondsLeft { get; set; }

        /// <summary>A character of the account has contributed at all.</summary>
        public bool participating { get; set; }

        /// <summary>The account has done enough to be paid as a participant.</summary>
        public bool qualified { get; set; }

        public bool sponsoring { get; set; }

        /// <summary>The objective's targets and which are done, or null for one without targets.</summary>
        public List<RealmObjectiveTargetDto> targets { get; set; }

        /// <summary>When the dungeon starts holding players at its level, for a downlevel objective.</summary>
        public DateTime? downlevelAt { get; set; }
        public long? downlevelSecondsLeft { get; set; }
    }

    public sealed class RealmObjectiveTargetDto
    {
        public string name { get; set; }
        public bool done { get; set; }
    }

    public sealed class RealmObjectiveOptionDto
    {
        public string key { get; set; }
        public string kind { get; set; }
        public string name { get; set; }
        public string description { get; set; }
        public double valueFraction { get; set; }
        public bool possible { get; set; }

        /// <summary>Pays out when the time runs out rather than the moment it is won.</summary>
        public bool settlesAtExpiry { get; set; }

        /// <summary>The level the dungeon holds players at, or 0 when it holds nobody.</summary>
        public int downlevelLevel { get; set; }
    }

    public sealed class RealmObjectiveRewardDto
    {
        public long realmPoints { get; set; }
        public long bountyPoints { get; set; }
        public long money { get; set; }
        public double experienceBubbles { get; set; }

        /// <summary>The chance of a reward item at full value, 0 when the category pays none.</summary>
        public double itemChance { get; set; }
    }
}
