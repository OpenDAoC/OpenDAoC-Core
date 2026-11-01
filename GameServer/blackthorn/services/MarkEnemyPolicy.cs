using System;
using System.Collections.Generic;
using System.Threading;
using Blackthorn.GS;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// The <see cref="EStandingBonus.MarkEnemy"/> realm standing bonus, driven by /mark.
    ///
    /// A holder targets an enemy player whose group is larger than their own and reports it. Their
    /// realm mates in that zone read where it was sighted, and the whole realm sees the sighting on
    /// the map, gathered by exploration polygon, until it expires. Each realm keeps its own mark on
    /// a group: an Albion mark and a Hibernia mark on the same Midgard group never touch.
    ///
    /// The mark settles the first time a member of the group dies to a kill that pays anyone realm
    /// points. If any of those earners fought for the marking realm, everyone that realm has on the
    /// mark is paid; either way the mark is spent. A kill that pays nobody, such as a player killed
    /// again too soon, leaves every mark standing.
    ///
    /// Marks live only in memory. They are short lived by design and a restart clearing them costs
    /// nothing worth persisting.
    /// </summary>
    public static class MarkEnemyPolicy
    {
        /// <summary>Realm points paid to each marker when their realm thins the marked group, before relics.</summary>
        public const int RealmPointReward = 25;

        /// <summary>The reward as the realm's relics scale it, rounded down.</summary>
        public static long GetRealmPointReward(double relicFactor)
        {
            return RelicBonusPolicy.ScaleReward(amount: RealmPointReward, factor: relicFactor);
        }

        /// <summary>How often expired marks are cleared off the map.</summary>
        private const int SweepIntervalMilliseconds = 30 * 1000;

        /// <summary>
        /// Zone units between the symbols two enemy realms leave in the same polygon, so both stay
        /// readable instead of stacking on the polygon's centre.
        /// </summary>
        private const int EnemyRealmSymbolSpacing = 1500;

        private const string MapMarkerName = "Enemy groups sighted";

        /// <summary>One slot per realm value, so a realm indexes its own mark directly.</summary>
        private const int RealmSlots = (int) eRealm._LastPlayerRealm + 1;

        private static readonly Lock _lock = new();
        private static readonly Dictionary<Group, RealmMark[]> _marksByGroup = new();
        private static ECSGameTimer _sweepTimer;

        // Scratch collections for the sweep, used only under the lock.
        private static readonly HashSet<MarkLocation> _sweptLocations = new();
        private static readonly List<Group> _sweptGroups = new();

        public static int DurationMinutes => Math.Max(1, Properties.MARK_ENEMY_DURATION_MINUTES);

        public static int RemarkCooldownSeconds => Math.Max(0, Properties.MARK_ENEMY_REMARK_COOLDOWN_SECONDS);

        /// <summary>What becomes of one realm's mark when a member of the marked group dies.</summary>
        public enum ESettlement
        {
            /// <summary>Nobody earned anything from the death, so the mark stands.</summary>
            Keep,
            /// <summary>The marking realm earned from the death: the markers are paid and the mark is spent.</summary>
            Pay,
            /// <summary>Only another realm earned from the death: the mark is spent unpaid.</summary>
            Lose
        }

        private sealed class RealmMark
        {
            public RealmMark(eRealm markingRealm, eRealm enemyRealm)
            {
                MarkingRealm = markingRealm;
                EnemyRealm = enemyRealm;
            }

            public eRealm MarkingRealm { get; }
            public eRealm EnemyRealm { get; }
            public MarkLocation Location { get; set; }
            public int GroupSize { get; set; }
            public long LastMarkedAt { get; set; }
            public long ExpiresAt { get; set; }
            public List<GamePlayer> Markers { get; } = new(2);

            public bool HasMarker(GamePlayer player)
            {
                for (int index = 0; index < Markers.Count; index++)
                {
                    if (string.Equals(Markers[index].InternalID, player.InternalID, StringComparison.Ordinal))
                        return true;
                }

                return false;
            }
        }

        /// <summary>Where a realm's symbol for one enemy realm sits: a polygon of a zone.</summary>
        private readonly record struct MarkLocation(
            eRealm MarkingRealm,
            eRealm EnemyRealm,
            ushort ZoneId,
            string PolygonId,
            string PolygonName,
            int CenterX,
            int CenterY);

        public static bool HasBonus(GamePlayer player)
        {
            return player != null && RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.MarkEnemy, value: out _);
        }

        /// <summary>
        /// A mark is only allowed on a group strictly larger than the marker's own, so a solo enemy
        /// can never be marked.
        /// </summary>
        public static bool IsLargerGroup(int markerGroupSize, int targetGroupSize)
        {
            return targetGroupSize > Math.Max(1, markerGroupSize);
        }

        public static bool IsOnCooldown(long lastMarkedAt, long now, int cooldownSeconds)
        {
            return lastMarkedAt > 0 && now - lastMarkedAt < cooldownSeconds * 1000L;
        }

        public static int GetRealmBit(eRealm realm)
        {
            return 1 << (int) realm;
        }

        /// <summary>
        /// Settles one realm's mark against the realms that earned realm points from a death,
        /// given as a mask of <see cref="GetRealmBit"/> values.
        /// </summary>
        public static ESettlement Settle(int earningRealms, eRealm markingRealm)
        {
            if (earningRealms == 0)
                return ESettlement.Keep;

            return (earningRealms & GetRealmBit(markingRealm)) != 0 ? ESettlement.Pay : ESettlement.Lose;
        }

        public static string BuildSightingMessage(eRealm enemyRealm, int groupSize, string markerName, string polygonName)
        {
            string realmName = GlobalConstants.RealmToName(enemyRealm);
            string article = realmName.Length > 0 && "AEIOU".IndexOf(char.ToUpperInvariant(realmName[0])) >= 0 ? "An" : "A";
            return $"{article} {realmName} enemy group of {groupSize} has been sighted by {markerName} in {polygonName}";
        }

        /// <summary>
        /// Marks the group of the player's target, or says why not. The message is always meant
        /// for the player; a successful mark also tells the realm and updates its map.
        /// </summary>
        public static bool TryMark(GamePlayer player, out string message)
        {
            if (!HasBonus(player))
            {
                message = "You lack the standing to call out the enemy's movements.";
                return false;
            }

            if (!player.IsAlive)
            {
                message = "You cannot mark an enemy while dead.";
                return false;
            }

            if (player.TargetObject is not GamePlayer target || target.Realm == eRealm.None || target.Realm == player.Realm)
            {
                message = "You must target a player of an enemy realm to mark them.";
                return false;
            }

            if (!target.IsAlive || target.ObjectState is not GameObject.eObjectState.Active)
            {
                message = $"{target.Name} is in no state to be marked.";
                return false;
            }

            Group targetGroup = target.Group;
            int targetGroupSize = targetGroup?.MemberCount ?? 1;
            int playerGroupSize = player is BTPlayer btPlayer ? GroupSizeCache.GetEffectiveSize(btPlayer) : player.Group?.MemberCount ?? 1;

            if (targetGroup == null || !IsLargerGroup(markerGroupSize: playerGroupSize, targetGroupSize: targetGroupSize))
            {
                message = $"{target.Name}'s group is no larger than yours. Only a larger enemy group is worth marking.";
                return false;
            }

            if (IsAnyInCombat(player))
            {
                message = "You cannot mark an enemy while you or your group are in combat.";
                return false;
            }

            if (IsAnyInCombat(target))
            {
                message = $"{target.Name}'s group is already fighting. You can only mark a group that is not in combat.";
                return false;
            }

            Zone zone = target.CurrentZone;
            ExplorationPolygonDefinition polygon = zone == null ? null : GetExplorationPolygons.FindPolygon(zone.ID, target.X - zone.XOffset, target.Y - zone.YOffset);

            if (polygon == null)
            {
                message = "You cannot pinpoint their position here.";
                return false;
            }

            MarkLocation location = new(player.Realm, target.Realm, zone.ID, polygon.NpcId, polygon.Name, polygon.CenterX, polygon.CenterY);
            List<BTUIMapMarker> mapUpdates = new(2);
            long now = GameLoop.GameLoopTime;

            lock (_lock)
            {
                if (!_marksByGroup.TryGetValue(targetGroup, out RealmMark[] marks))
                {
                    marks = new RealmMark[RealmSlots];
                    _marksByGroup[targetGroup] = marks;
                }

                RealmMark mark = marks[(int) player.Realm];

                if (mark != null)
                {
                    if (mark.HasMarker(player))
                    {
                        message = $"You have already marked {target.Name}'s group.";
                        return false;
                    }

                    if (IsOnCooldown(lastMarkedAt: mark.LastMarkedAt, now: now, cooldownSeconds: RemarkCooldownSeconds))
                    {
                        long secondsLeft = (mark.LastMarkedAt + RemarkCooldownSeconds * 1000L - now + 999) / 1000;
                        message = $"{target.Name}'s group was marked moments ago. It can be marked again in {secondsLeft} seconds.";
                        return false;
                    }
                }
                else
                {
                    mark = new RealmMark(player.Realm, target.Realm);
                    marks[(int) player.Realm] = mark;
                }

                MarkLocation previousLocation = mark.Location;
                bool moved = mark.Markers.Count > 0 && previousLocation != location;

                mark.Location = location;
                mark.GroupSize = targetGroupSize;
                mark.LastMarkedAt = now;
                mark.ExpiresAt = now + DurationMinutes * 60000L;
                mark.Markers.Add(player);

                mapUpdates.Add(BuildMapMarker(location));

                if (moved)
                    mapUpdates.Add(BuildMapMarker(previousLocation));

                EnsureSweepTimer();
            }

            AnnounceSighting(player, zone, BuildSightingMessage(enemyRealm: target.Realm, groupSize: targetGroupSize, markerName: player.Name, polygonName: polygon.Name));
            BTUIMapMarkerService.SendRealmMapMarkerUpdate(player.Realm, mapUpdates);

            message = null;
            return true;
        }

        /// <summary>
        /// Settles every mark on the dead player's group. <paramref name="earningRealms"/> is a mask
        /// of <see cref="GetRealmBit"/> values for the realms whose players earned realm points
        /// from the death.
        /// </summary>
        public static void OnPlayerKilled(GamePlayer killedPlayer, int earningRealms)
        {
            if (earningRealms == 0 || killedPlayer?.Group is not Group group)
                return;

            List<GamePlayer> payees = null;
            List<(eRealm realm, BTUIMapMarker marker)> mapUpdates = null;

            lock (_lock)
            {
                if (!_marksByGroup.TryGetValue(group, out RealmMark[] marks))
                    return;

                for (int index = 0; index < marks.Length; index++)
                {
                    RealmMark mark = marks[index];

                    if (mark == null)
                        continue;

                    ESettlement settlement = Settle(earningRealms, mark.MarkingRealm);

                    if (settlement is ESettlement.Keep)
                        continue;

                    if (settlement is ESettlement.Pay)
                    {
                        payees ??= new List<GamePlayer>(mark.Markers.Count);
                        payees.AddRange(mark.Markers);
                    }

                    marks[index] = null;
                    mapUpdates ??= new List<(eRealm, BTUIMapMarker)>(2);
                    mapUpdates.Add((mark.MarkingRealm, BuildMapMarker(mark.Location)));
                }

                if (IsEmpty(marks))
                    _marksByGroup.Remove(group);
            }

            if (payees != null)
            {
                string enemyRealmName = GlobalConstants.RealmToName(killedPlayer.Realm);

                for (int index = 0; index < payees.Count; index++)
                    Pay(payees[index], enemyRealmName);
            }

            SendMapUpdates(mapUpdates);
        }

        /// <summary>
        /// Removes one player from marks before the player is deleted. Marks are deliberately kept
        /// for live players until expiry, but a disconnected bot must not be retained by a mark's
        /// marker list for the rest of the mark lifetime.
        /// </summary>
        internal static void RemovePlayer(GamePlayer player)
        {
            if (player == null)
                return;

            HashSet<MarkLocation> changedLocations = null;
            List<(eRealm realm, BTUIMapMarker marker)> mapUpdates = null;

            lock (_lock)
            {
                foreach (KeyValuePair<Group, RealmMark[]> entry in _marksByGroup)
                {
                    RealmMark[] marks = entry.Value;

                    for (int index = 0; index < marks.Length; index++)
                    {
                        RealmMark mark = marks[index];

                        if (mark == null)
                            continue;

                        bool removed = false;
                        for (int markerIndex = mark.Markers.Count - 1; markerIndex >= 0; markerIndex--)
                        {
                            if (!ReferenceEquals(mark.Markers[markerIndex], player))
                                continue;

                            mark.Markers.RemoveAt(markerIndex);
                            removed = true;
                        }

                        if (!removed)
                            continue;

                        (changedLocations ??= new HashSet<MarkLocation>()).Add(mark.Location);
                        if (mark.Markers.Count == 0)
                            marks[index] = null;
                    }
                }

                List<Group> emptyGroups = null;
                foreach (KeyValuePair<Group, RealmMark[]> entry in _marksByGroup)
                {
                    if (IsEmpty(entry.Value))
                        (emptyGroups ??= new List<Group>()).Add(entry.Key);
                }

                if (emptyGroups != null)
                {
                    for (int index = 0; index < emptyGroups.Count; index++)
                        _marksByGroup.Remove(emptyGroups[index]);
                }

                if (changedLocations != null)
                {
                    mapUpdates = new List<(eRealm realm, BTUIMapMarker marker)>(changedLocations.Count);
                    foreach (MarkLocation location in changedLocations)
                        mapUpdates.Add((location.MarkingRealm, BuildMapMarker(location)));
                }
            }

            // Send outside the state lock so a slow map fan-out never blocks marking or expiry.
            SendMapUpdates(mapUpdates);
        }

        /// <summary>Adds every symbol the realm's marks put on the map, for a full map refresh.</summary>
        public static void AddMapMarkers(eRealm realm, List<BTUIMapMarker> target)
        {
            lock (_lock)
            {
                if (_marksByGroup.Count == 0)
                    return;

                HashSet<MarkLocation> locations = null;

                foreach (RealmMark[] marks in _marksByGroup.Values)
                {
                    RealmMark mark = marks[(int) realm];

                    if (mark != null && (locations ??= new HashSet<MarkLocation>()).Add(mark.Location))
                        target.Add(BuildMapMarker(mark.Location));
                }
            }
        }

        private static void Pay(GamePlayer player, string enemyRealmName)
        {
            if (player.ObjectState is not GameObject.eObjectState.Active || player.Client?.IsPlaying != true)
                return;

            player.Out.SendMessage($"The {enemyRealmName} group you marked has been bloodied by your realm.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            // Paid flat: the reward is a fixed bounty for the sighting, not a kill, so no kill
            // multiplier touches it and realm point sharing never takes a cut of it.
            lock (player.AwardLock)
            {
                player.GainRealmPoints(amount: GetRealmPointReward(relicFactor: RelicMgr.GetStandingFactor(player.Realm)), modify: false, sendMessage: true, notify: true, options: ERealmPointGainOptions.Flat);
            }
        }

        private static void AnnounceSighting(GamePlayer player, Zone zone, string message)
        {
            bool playerTold = false;

            foreach (GamePlayer recipient in ClientService.Instance.GetPlayersOfZone(zone))
            {
                if (recipient.Realm != player.Realm)
                    continue;

                recipient.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);

                if (recipient == player)
                    playerTold = true;
            }

            if (!playerTold)
                player.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);
        }

        private static bool IsAnyInCombat(GamePlayer player)
        {
            Group group = player.Group;

            if (group == null)
                return player.InCombat;

            List<GamePlayer> members = group.GetPlayersInTheGroup();

            for (int index = 0; index < members.Count; index++)
            {
                if (members[index].InCombat)
                    return true;
            }

            return false;
        }

        private static bool IsEmpty(RealmMark[] marks)
        {
            for (int index = 0; index < marks.Length; index++)
            {
                if (marks[index] != null)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// The realm's symbol for one enemy realm in one polygon, listing every group marked there
        /// largest first, or a removal once no group is left there. Called under the lock.
        /// </summary>
        private static BTUIMapMarker BuildMapMarker(MarkLocation location)
        {
            List<int> groupSizes = null;

            foreach (RealmMark[] marks in _marksByGroup.Values)
            {
                RealmMark mark = marks[(int) location.MarkingRealm];

                if (mark != null && mark.Location == location)
                    (groupSizes ??= new List<int>(4)).Add(mark.GroupSize);
            }

            groupSizes?.Sort(static (left, right) => right.CompareTo(left));

            return new BTUIMapMarker
            {
                id = $"enemy_mark_{(int) location.MarkingRealm}_{location.ZoneId}_{location.PolygonId}_{(int) location.EnemyRealm}",
                name = MapMarkerName,
                type = EMapMarkerType.EnemyMark.GetStringValue(),
                x = location.CenterX + ((int) location.EnemyRealm - (int) eRealm.Midgard) * EnemyRealmSymbolSpacing,
                y = location.CenterY,
                zoneId = location.ZoneId,
                objectId = location.PolygonId,
                metadata = new EnemyMarkMapMarkerMetadata
                {
                    enemyRealm = (int) location.EnemyRealm,
                    polygonName = location.PolygonName,
                    groupSizes = groupSizes?.ToArray() ?? Array.Empty<int>(),
                    remove = groupSizes == null
                }
            };
        }

        private static void SendMapUpdates(List<(eRealm realm, BTUIMapMarker marker)> mapUpdates)
        {
            if (mapUpdates == null)
                return;

            for (int index = 0; index < mapUpdates.Count; index++)
                BTUIMapMarkerService.SendRealmMapMarkerUpdate(mapUpdates[index].realm, new List<BTUIMapMarker> { mapUpdates[index].marker });
        }

        /// <summary>Called under the lock.</summary>
        private static void EnsureSweepTimer()
        {
            _sweepTimer ??= new ECSGameTimer(null, Sweep, SweepIntervalMilliseconds);
        }

        private static int Sweep(ECSGameTimer timer)
        {
            List<(eRealm realm, BTUIMapMarker marker)> mapUpdates = null;
            long now = GameLoop.GameLoopTime;
            int nextInterval;

            lock (_lock)
            {
                foreach (KeyValuePair<Group, RealmMark[]> entry in _marksByGroup)
                {
                    RealmMark[] marks = entry.Value;

                    for (int index = 0; index < marks.Length; index++)
                    {
                        RealmMark mark = marks[index];

                        if (mark == null || mark.ExpiresAt > now)
                            continue;

                        marks[index] = null;
                        _sweptLocations.Add(mark.Location);
                    }

                    if (IsEmpty(marks))
                        _sweptGroups.Add(entry.Key);
                }

                for (int index = 0; index < _sweptGroups.Count; index++)
                    _marksByGroup.Remove(_sweptGroups[index]);

                _sweptGroups.Clear();

                if (_sweptLocations.Count > 0)
                {
                    mapUpdates = new List<(eRealm, BTUIMapMarker)>(_sweptLocations.Count);

                    // Built once every expired mark is gone, so a polygon that lost several at once
                    // is sent a single final state.
                    foreach (MarkLocation location in _sweptLocations)
                        mapUpdates.Add((location.MarkingRealm, BuildMapMarker(location)));

                    _sweptLocations.Clear();
                }

                if (_marksByGroup.Count == 0)
                {
                    _sweepTimer = null;
                    nextInterval = 0;
                }
                else
                    nextInterval = SweepIntervalMilliseconds;
            }

            SendMapUpdates(mapUpdates);
            return nextInterval;
        }
    }

    internal sealed class EnemyMarkMapMarkerMetadata
    {
        public int enemyRealm { get; set; }
        public string polygonName { get; set; }
        public int[] groupSizes { get; set; }
        public bool remove { get; set; }
    }
}
