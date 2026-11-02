using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// The downlevel a low level dungeon objective holds its realm to. The objective is announced
    /// with a grace period, so those already inside may finish what they are doing. Once it ends,
    /// everyone of the realm inside the dungeon above its level, or who enters later, or who levels
    /// past it while inside, is held at that level. A held player cannot change their downlevel and
    /// group level sync passes them by. Leaving the dungeon, or the objective ending, lets them go.
    ///
    /// Who is held is kept in memory only. After a restart the next sweep holds everyone again.
    /// </summary>
    public static class ObjectiveDownlevel
    {
        public static readonly TimeSpan DefaultGracePeriod = TimeSpan.FromMinutes(15);

        private static long _gracePeriodTicks = DefaultGracePeriod.Ticks;
        private static long _gracePeriodChangedAtTicks = DateTime.MinValue.Ticks;

        /// <summary>
        /// How long after a dungeon objective starts its downlevel takes hold. Staff may shorten it
        /// for testing; the change lives in memory only, so a restart restores the default.
        /// </summary>
        public static TimeSpan GracePeriod => TimeSpan.FromTicks(Interlocked.Read(ref _gracePeriodTicks));

        /// <summary>
        /// Sets the grace period for every dungeon objective, the running ones included, measured
        /// from when each started.
        /// </summary>
        public static void SetGracePeriod(TimeSpan gracePeriod)
        {
            Interlocked.Exchange(ref _gracePeriodTicks, Math.Max(0L, gracePeriod.Ticks));
            Interlocked.Exchange(ref _gracePeriodChangedAtTicks, DateTime.UtcNow.Ticks);

            // A longer grace period can put a downlevel that has already taken hold back into its
            // grace, and it must be announced again when it takes hold the second time.
            lock (_lock)
            {
                _announcedObjectiveIds.Clear();
            }
        }

        /// <summary>
        /// How long after the grace period ends its announcement may still go out. Past that, the
        /// sweep has plainly missed it, such as across a restart, and saying it late would mislead.
        /// </summary>
        private static readonly TimeSpan AnnouncementWindow = TimeSpan.FromMinutes(1);

        private static readonly eRealm[] PlayerRealms = { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia };

        private static readonly Lock _lock = new();
        private static readonly HashSet<BTPlayer> _held = new();
        private static readonly HashSet<int> _announcedObjectiveIds = new();

        /// <summary>
        /// The level the player should be held at where they stand right now, or 0 when nothing
        /// holds them.
        /// </summary>
        public static byte GetHoldLevel(GamePlayer player)
        {
            if (player == null
                || !RealmObjectiveService.TryGetActive(realm: player.Realm, category: ERealmObjectiveCategory.PvE, active: out RealmObjectiveService.ActiveObjective active)
                || active.Definition is not PveObjective { DownlevelLevel: > 0 } objective
                || player.CurrentRegionID != objective.DungeonRegionId
                || DateTime.UtcNow < GetEnforcedAt(active))
            {
                return 0;
            }

            return objective.DownlevelLevel;
        }

        public static DateTime GetEnforcedAt(RealmObjectiveService.ActiveObjective active)
        {
            return active.Row.StartedAt + GracePeriod;
        }

        /// <summary>
        /// Holds or lets go of the player to match where they are. Called as they enter the world, as
        /// they arrive in a region and as they level, and by the sweep for everything else.
        /// </summary>
        public static void Refresh(BTPlayer player)
        {
            if (player == null || player.ObjectState is not GameObject.eObjectState.Active)
                return;

            byte level = GetHoldLevel(player);

            if (level > 0 && player.Level > level)
                Hold(player, level);
            else if (player.HeldDownLevel > 0)
                Release(player, message: "You are no longer downleveled by your realm's objective.");
        }

        /// <summary>Lets go of everyone the ended objective was holding, rather than waiting on the sweep.</summary>
        public static void OnObjectiveEnded(RealmObjectiveService.ActiveObjective active)
        {
            if (active.Definition is not PveObjective { DownlevelLevel: > 0 })
                return;

            List<BTPlayer> released = null;

            lock (_lock)
            {
                _announcedObjectiveIds.Remove(active.Row.Id);

                foreach (BTPlayer player in _held)
                {
                    if (player.Realm == active.Realm)
                        (released ??= new List<BTPlayer>()).Add(player);
                }
            }

            if (released == null)
                return;

            for (int index = 0; index < released.Count; index++)
                Release(released[index], message: "Your realm's objective has ended. You are no longer downleveled.");
        }

        /// <summary>
        /// Announces the end of each grace period, holds everyone inside who should be, and lets go of
        /// anyone held who should not be. Runs on the objective service's tick.
        /// </summary>
        public static void Sweep()
        {
            DateTime now = DateTime.UtcNow;

            for (int index = 0; index < PlayerRealms.Length; index++)
            {
                eRealm realm = PlayerRealms[index];

                if (!RealmObjectiveService.TryGetActive(realm: realm, category: ERealmObjectiveCategory.PvE, active: out RealmObjectiveService.ActiveObjective active)
                    || active.Definition is not PveObjective { DownlevelLevel: > 0 } objective)
                {
                    continue;
                }

                DateTime enforcedAt = GetEnforcedAt(active);

                if (now < enforcedAt)
                    continue;

                bool announce;

                lock (_lock)
                {
                    // Shortening the grace period can bring the end of one already running into the
                    // past, so the window also opens from the moment it was changed.
                    DateTime changedAt = new(Interlocked.Read(ref _gracePeriodChangedAtTicks), DateTimeKind.Utc);
                    DateTime announceFrom = enforcedAt > changedAt ? enforcedAt : changedAt;
                    announce = _announcedObjectiveIds.Add(active.Row.Id) && now - announceFrom <= AnnouncementWindow;
                }

                if (announce)
                    AnnounceEnforced(realm, objective);

                Region region = WorldMgr.GetRegion(objective.DungeonRegionId);

                if (region == null)
                    continue;

                foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRegion(region))
                {
                    if (player.Realm == realm && player is BTPlayer btPlayer)
                        Refresh(btPlayer);
                }
            }

            List<BTPlayer> stale = null;

            lock (_lock)
            {
                foreach (BTPlayer player in _held)
                {
                    if (player.ObjectState is not GameObject.eObjectState.Active || GetHoldLevel(player) == 0)
                        (stale ??= new List<BTPlayer>()).Add(player);
                }
            }

            if (stale == null)
                return;

            for (int index = 0; index < stale.Count; index++)
            {
                BTPlayer player = stale[index];

                // A player who has left the world keeps whatever downlevel they logged out with, the
                // same as any other downlevel. They are simply no longer held.
                if (player.ObjectState is not GameObject.eObjectState.Active)
                    Forget(player);
                else
                    Release(player, message: "You are no longer downleveled by your realm's objective.");
            }
        }

        private static void Hold(BTPlayer player, byte level)
        {
            if (player.HeldDownLevel == level && player.DownLevelTo == level && player.HasActiveDownLevel)
                return;

            // A dead player keeps any downlevel until they release, so they are held once they are
            // back on their feet rather than mid death.
            if (!player.IsAlive)
                return;

            if (EffectListService.GetEffectOnTarget(player, eEffect.DownLevel) is DownLevelECSEffect effect)
            {
                if (player.DownLevelTo != level)
                {
                    bool falling = level < player.DownLevelTo;

                    if (falling)
                    {
                        GroupLevelSync.ResetDamagedPulls(player);
                        player.CancelBolsterSensitiveBuffs();
                        player.CleanupPreBolsterEffects();

                        if (player.ControlledBrain != null)
                            player.CommandNpcRelease(true);
                    }

                    player.DownLevelTo = level;
                    effect.RecalculateBonuses(resetSpellHighWaterMarks: falling);
                    player.PlayerObjectCache.Clear();
                }
            }
            else
            {
                List<GameNPC> nearbyNpcs = player.GetNPCsInRadius(50000).ToList();
                GroupLevelSync.ResetDamagedPulls(player, nearbyNpcs);

                player.EffectList.CancelAll();

                if (player.ControlledBrain != null)
                    player.CommandNpcRelease(true);

                foreach (GameNPC npc in nearbyNpcs)
                {
                    if (npc.Brain is ControlledMobBrain brain && brain.GetPlayerOwner() == player)
                        npc.Die(npc);
                }

                player.DownLevelTo = level;
                player.StartDownLevelEffect();
            }

            bool newlyHeld = player.HeldDownLevel == 0;
            player.HeldDownLevel = level;

            lock (_lock)
            {
                _held.Add(player);
            }

            if (newlyHeld)
            {
                player.Out.SendMessage($"Realm dungeon objective - Downlevel in effect: level {level}", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage(
                    $"Your realm's objective has downleveled you to level {level} while you remain here. Leave to return to your own level.",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);
            }
        }

        private static void Release(BTPlayer player, string message)
        {
            if (player.HeldDownLevel == 0)
            {
                Forget(player);
                return;
            }

            player.HeldDownLevel = 0;
            Forget(player);

            if (player.Group?.LevelSyncEnabled == true)
            {
                // Hand the player back to the group's sync, which settles them at its own level.
                player.Group.LevelSync.Recompute();
            }
            else
            {
                EffectListService.GetEffectOnTarget(player, eEffect.DownLevel)?.End();
                player.DownLevelTo = 0;
            }

            player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void Forget(BTPlayer player)
        {
            lock (_lock)
            {
                _held.Remove(player);
            }
        }

        /// <summary>
        /// Releases the static tracking reference when a player leaves the server. The player's
        /// persisted/current downlevel is intentionally left unchanged; a later login recalculates
        /// it from the active objective.
        /// </summary>
        internal static void RemovePlayer(BTPlayer player)
        {
            if (player != null)
                Forget(player);
        }

        private static void AnnounceEnforced(eRealm realm, PveObjective objective)
        {
            string message = $"The grace period is over. Anyone of your realm in {objective.DungeonName} above level {objective.DownlevelLevel} is now downleveled to level {objective.DownlevelLevel}.";

            foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRealm(realm))
                player.Out.SendMessage(message, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
        }
    }
}
