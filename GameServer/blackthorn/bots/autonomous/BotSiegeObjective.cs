using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.GS.Keeps;

namespace DOL.GS.Bots
{
    /// <summary>What a bot on a siege objective is doing apart from fighting.</summary>
    internal enum SiegeJobKind { None, Build, Ram, Crew, Gather, Supply, Salvage, Repair, Deliver }

    /// <summary>
    /// The shared state of one siege objective. The planner writes it on the bot service thread; bot brains
    /// running in parallel read it and record what they built, so the object fields are volatile.
    /// </summary>
    internal sealed class BotSiegeState
    {
        internal const int MaxBuildAttempts = 3;
        /// <summary>Bots leave the gates to the ram this long after the attack starts while no ram is up yet.</summary>
        internal const long WaitForRamMilliseconds = 5 * 60_000;
        /// <summary>A ram that has not hit anything for this long no longer holds the bots off the gates.</summary>
        internal const long RamIdleMilliseconds = 90_000;

        internal volatile BotPlayer Builder;
        internal volatile GameSiegeBuildSite Site;
        internal volatile GameSiegeRam Ram;
        internal volatile GameKeepDoor RamDoor;
        internal int BuildAttempts;
        /// <summary>A failed placement is retried this much later, not on the very next think.</summary>
        internal long NextBuildAttemptAt;
        internal const long BuildRetryMilliseconds = 20_000;
        /// <summary>Riders aboard the ram when the news last said so.</summary>
        internal int AnnouncedCrew;
        internal long NextCrewNewsAt;

        /// <summary>The ram for a keep of this level: a ram alone hits for 300 whatever its size, and only a crew
        /// makes it hit hard (<see cref="RamCrewBalance"/>), so bigger keeps get the ram with more seats.</summary>
        internal static byte RamLevelFor(AbstractGameKeep keep) => keep.Level switch
        {
            >= 7 => 3,
            >= 5 => 2,
            >= 3 => 1,
            _ => 0
        };
        internal bool? GatesHeld;
        /// <summary>Where bots with nothing to do wait while the gates are left to the ram: outside the ram's
        /// gate, on the rally side. Null while the bots may hit the gates themselves.</summary>
        internal volatile System.Runtime.CompilerServices.StrongBox<Vector3> WaitPoint;
        internal GameKeepDoor WaitDoor;
        internal long SiteSince;
        internal long RamSince;
        internal long LastRamHit;
        internal int RamShots;
        internal volatile GameLiving[] EnemySiege = Array.Empty<GameLiving>();
        internal volatile GameObject SalvageTarget;
        internal long SalvageRequestedAt;
        internal long IdleSince;
        internal long NextJobReportAt;
        internal int Gathered, Contributed, Delivered, Repairs, Salvaged, Destroyed;

        // Planner-only bookkeeping (service thread).
        internal readonly HashSet<GameSupplyPile> KnownPiles = new();
        /// <summary>Who fetches each pile: kept from second to second, or the nearest free bot changed every
        /// time the bots moved and gatherers turned back halfway.</summary>
        internal readonly Dictionary<GameSupplyPile, BotPlayer> Gatherers = new();
        internal readonly Dictionary<GameLiving, int> KnownEnemy = new();
        internal readonly Dictionary<GameObject, long> SkipUntil = new();
        internal GameSiegeBuildSite AnnouncedSite;
        internal GameSiegeRam AnnouncedRam;

        internal GameLiving EnemySiegeNear(BotPlayer bot)
        {
            GameLiving best = null;
            long distance = 2500L * 2500L;
            foreach (GameLiving engine in EnemySiege)
            {
                if (!engine.IsAlive || engine.ObjectState != GameObject.eObjectState.Active || engine.CurrentRegion != bot.CurrentRegion
                    || !GameServer.ServerRules.IsAllowedToAttack(bot, engine, true))
                    continue;
                long x = (long) engine.X - bot.X, y = (long) engine.Y - bot.Y;
                long d = x * x + y * y;
                if (d < distance) { best = engine; distance = d; }
            }
            return best;
        }

        /// <summary>Whether bots should leave closed gates to the ram for now.</summary>
        internal bool HoldGates(AutoBotObjective objective, long now)
        {
            // The gates are what opens a siege (and its supply piles): hit them until it is open.
            if (SiegeAwardService.GetSiege(objective.Keep.KeepID) == null)
                return false;
            GameSiegeRam ram = Ram;
            if (ram != null && ram.IsAlive && ram.ObjectState == GameObject.eObjectState.Active)
                return now - Math.Max(LastRamHit, RamSince) < RamIdleMilliseconds;
            if (Site is { ObjectState: GameObject.eObjectState.Active })
                return now - SiteSince < WaitForRamMilliseconds;
            return BuildAttempts < MaxBuildAttempts && now - objective.AttackStartedAt < WaitForRamMilliseconds;
        }
    }

    /// <summary>
    /// Siege objective mode: a keep raid that also exercises everything warfare supplies are for, so a test
    /// server shows them working without players (PR #1221). Runs on the bot service thread once a second
    /// from <see cref="AutoBotObjectives.Tick"/> and hands each participant a <see cref="SiegeJobKind"/>;
    /// the bots carry the jobs out in <see cref="BotBrain"/> (BotBrainSiege.cs).
    ///
    /// While attacking: one builder places a mini ram blueprint at the outer gate, gatherers fetch the supply
    /// piles that spawn around the siege and bring them to the build site, the builder runs the finished ram
    /// against the gates, and everyone destroys enemy siege near the keep. Bots leave the gates to the ram
    /// for a while and fight the guards outside meanwhile.
    /// Once the keep is taken (Holding): the ram is salvaged by another bot (the builder approves through the
    /// dialog), salvage and wreck piles are gathered, damaged doors and walls repaired with supplies, and the
    /// rest delivered to the keep's guards. Then the objective completes and the realm moves on to the
    /// nearest enemy keep in the region. Everything lands in /autobot objective news siege.
    /// </summary>
    internal static class BotSiegeObjective
    {
        private const long HoldMinimumMilliseconds = 60_000;
        private const long HoldIdleMilliseconds = 45_000;
        private const long HoldMaximumMilliseconds = 12 * 60_000;
        private const int MaxGatherers = 3;
        private const int SkipMilliseconds = 120_000;
        private static bool _subscribed;
        private static readonly List<GameNPC> _scan = new();

        internal static void Started(AutoBotObjective objective)
        {
            if (_subscribed)
                return;
            _subscribed = true;
            SiegeAwardService.SiegeStarted += OnSiegeStarted;
            SiegeAwardService.SiegeEnded += OnSiegeEnded;
        }

        internal static string Status(AutoBotObjective objective)
        {
            BotSiegeState s = objective.SiegeState;
            SiegeAwardService.ActiveSiege siege = SiegeAwardService.GetSiege(objective.Keep.KeepID);
            string ram = s.Ram is { IsAlive: true } r ? $"ram up ({s.RamShots} swings, crew {r.CurrentRiders.Length}/{r.MAX_PASSENGERS})" : s.Site is { } site ? $"ram site {site.ResourcesContributed}/{site.ResourcesRequired}" : $"no ram ({s.BuildAttempts}/{BotSiegeState.MaxBuildAttempts} tries)";
            return $"Siege {(siege != null ? "open" : "not open")}; {ram}; piles {SiegeSupplyPileService.CountPiles(objective.Keep.KeepID)}; "
                + $"gathered {s.Gathered}, built {s.Contributed}, delivered {s.Delivered}, repairs {s.Repairs}, salvaged {s.Salvaged}, destroyed {s.Destroyed}.";
        }

        internal static void Update(AutoBotObjective objective, List<BotPlayer> participants, long now)
        {
            BotSiegeState s = objective.SiegeState;
            AbstractGameKeep keep = objective.Keep;
            Scan(objective, s, participants, now);

            foreach (BotPlayer bot in participants)
                bot.Brain.SetSiegeJob(SiegeJobKind.None, null);
            if (objective.Phase is not (BotObjectivePhase.Attacking or BotObjectivePhase.Holding))
                return;

            List<BotPlayer> able = participants.Where(bot => bot.IsAlive && bot.ObjectState == GameObject.eObjectState.Active
                && bot.CurrentRegionID == keep.Region && bot.JoinedOwner && now >= bot.Brain.SiegeJobBlockedUntil).ToList();
            if (able.Count == 0)
                return;
            if (s.Builder == null || !able.Contains(s.Builder))
            {
                s.Builder = able.FirstOrDefault(bot => bot.Role != BotRole.Healer) ?? able[0];
                AutoBotObjectiveNews.Add(objective, $"{keep.Name}: {s.Builder.Name} ({s.Builder.CharacterClass.Name}) is the ram builder; {able.Count} bots in the region");
            }
            if (objective.Phase == BotObjectivePhase.Attacking)
            {
                bool holding = s.HoldGates(objective, now);
                if (s.GatesHeld != holding)
                {
                    s.GatesHeld = holding;
                    AutoBotObjectiveNews.Add(objective, holding ? $"{keep.Name}: siege open, leaving the gates to the ram and fighting the guards"
                        : $"{keep.Name}: bots hit the gates themselves ({(SiegeAwardService.GetSiege(keep.KeepID) == null ? "siege not open yet" : Status(objective))})");
                }
                if (!holding)
                {
                    s.WaitPoint = null;
                    s.WaitDoor = null;
                }
                else if ((s.RamDoor is { IsAlive: true } rammed && rammed.State != eDoorState.Open ? rammed : objective.RamGate(s.Builder)) is GameKeepDoor gate
                    && gate != s.WaitDoor)
                {
                    s.WaitDoor = gate;
                    s.WaitPoint = new(WaitSpot(gate, keep, objective.Rally.Position));
                }
            }
            BotPlayer builder = s.Builder;
            bool assigned = false;
            HashSet<BotPlayer> busy = new() { builder };
            List<GameSupplyPile> piles = PilesNear(keep, s);

            if (objective.Phase == BotObjectivePhase.Attacking)
            {
                GameSiegeRam ram = Live(s.Ram);
                GameSiegeBuildSite site = Live(s.Site);
                if (ram != null)
                {
                    assigned |= builder.Brain.SetSiegeJob(SiegeJobKind.Ram, ram);
                    assigned |= Crew(objective, s, ram, able, busy, now);
                }
                else if (site != null)
                    assigned |= builder.Brain.SetSiegeJob(SiegeJobKind.Build, site);
                else if (s.BuildAttempts < BotSiegeState.MaxBuildAttempts && now >= s.NextBuildAttemptAt)
                {
                    // A gate the builder found blocking its way stays the ram's gate until it opens or breaks.
                    GameKeepDoor door = s.RamDoor is { IsAlive: true } known && known.State != eDoorState.Open
                        ? known : objective.RamGate(builder);
                    if (door == null && s.RamDoor != null)
                        AutoBotObjectiveNews.Add(objective, $"{keep.Name}: no closed gate left for a ram");
                    s.RamDoor = door;
                    if (door != null)
                        assigned |= builder.Brain.SetSiegeJob(SiegeJobKind.Build, door);
                }

                // Carried supplies go to an unfinished build site first.
                if (site != null && site.ResourcesContributed < site.ResourcesRequired)
                    foreach (BotPlayer bot in able)
                        if (!busy.Contains(bot) && SupplyStore.CountCarried(bot) > 0 && bot.Brain.SetSiegeJob(SiegeJobKind.Supply, site))
                        {
                            busy.Add(bot);
                            assigned = true;
                        }
            }
            else
            {
                // Holding a taken keep: take our own siege apart. Someone other than the builder asks, so the
                // builder's approval dialog is exercised too.
                GameObject ours = (GameObject) Live(s.Ram) ?? Live(s.Site);
                if (ours != null && ours is ISupplyInvested { RecoveryPaid: false } && !Skipped(s, ours, now))
                {
                    BotPlayer salvager = able.FirstOrDefault(bot => bot != builder) ?? builder;
                    if (salvager.Brain.SetSiegeJob(SiegeJobKind.Salvage, ours))
                    {
                        busy.Add(salvager);
                        assigned = true;
                    }
                }

                List<GameLiving> damaged = keep.InCombat ? new List<GameLiving>() : Damaged(keep).Where(part => !Skipped(s, part, now)).ToList();
                GameKeepGuard[] guards = keep.Guards.Values.Where(guard => guard.IsAlive && guard.Realm == objective.Realm
                    && guard.ObjectState == GameObject.eObjectState.Active).ToArray();
                foreach (BotPlayer bot in able)
                {
                    if (busy.Contains(bot) && bot != builder || SupplyStore.CountCarried(bot) <= 0)
                        continue;
                    if (damaged.Count > 0)
                    {
                        GameLiving part = damaged.OrderBy(p => bot.GetDistanceTo(p)).First();
                        damaged.Remove(part);
                        assigned |= bot.Brain.SetSiegeJob(SiegeJobKind.Repair, part);
                    }
                    else if (guards.Length > 0)
                        assigned |= bot.Brain.SetSiegeJob(SiegeJobKind.Deliver, guards.OrderBy(guard => bot.GetDistanceTo(guard)).First());
                    else
                        continue;
                    busy.Add(bot);
                }
            }

            // Gather whatever piles are around: siege piles while attacking, salvage and wreck piles too once held.
            int gatherers = 0;
            foreach (GameSupplyPile pile in piles.Where(pile => !Skipped(s, pile, now)).OrderBy(pile => pile.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z))))
            {
                if (gatherers >= MaxGatherers)
                    break;
                BotPlayer gatherer = s.Gatherers.TryGetValue(pile, out BotPlayer kept) && able.Contains(kept) && !busy.Contains(kept)
                    && SupplyStore.CountCarried(kept) < 100 ? kept
                    : able.Where(bot => !busy.Contains(bot) && SupplyStore.CountCarried(bot) < 100)
                        .OrderBy(bot => bot.GetDistanceTo(pile)).FirstOrDefault();
                s.Gatherers[pile] = gatherer;
                if (gatherer == null)
                    break;
                busy.Add(gatherer);
                gatherers++;
                assigned |= gatherer.Brain.SetSiegeJob(SiegeJobKind.Gather, pile);
            }

            // Every 20 s: who has a job and what they are actually doing, to see a stuck job from the news.
            if (now >= s.NextJobReportAt)
            {
                s.NextJobReportAt = now + 20_000;
                List<string> jobs = able.Where(bot => bot.Brain.SiegeJob != SiegeJobKind.None).Take(6).Select(bot => bot.Brain.SiegeJobReport()).ToList();
                if (jobs.Count > 0)
                    AutoBotObjectiveNews.Add(objective, $"{keep.Name}: jobs: {string.Join(" | ", jobs)}");
            }

            if (objective.Phase != BotObjectivePhase.Holding)
                return;
            s.IdleSince = assigned || s.SalvageTarget != null ? 0 : s.IdleSince == 0 ? now : s.IdleSince;
            long held = now - objective.HoldingSince;
            if (held >= HoldMaximumMilliseconds || (held >= HoldMinimumMilliseconds && s.IdleSince != 0 && now - s.IdleSince >= HoldIdleMilliseconds))
            {
                objective.Phase = BotObjectivePhase.Complete;
                foreach (BotPlayer bot in participants)
                    bot.Brain.SetSiegeJob(SiegeJobKind.None, null);
                AutoBotObjectiveNews.Add(objective, $"{keep.Name}: held {held / 1000} s; totals gathered {s.Gathered}, built {s.Contributed}, "
                    + $"delivered {s.Delivered}, repairs {s.Repairs}, salvaged {s.Salvaged}, enemy siege destroyed {s.Destroyed}, ram swings {s.RamShots}");
            }
        }

        /// <summary>Fills the ram's seats: riders are what make it hit hard (300 per swing alone, up to 2580 every
        /// 7 s for a full heavy ram). Healers stay off to heal; bots already aboard keep their seat.</summary>
        private static bool Crew(AutoBotObjective objective, BotSiegeState s, GameSiegeRam ram, List<BotPlayer> able, HashSet<BotPlayer> busy, long now)
        {
            int seats = ram.MAX_PASSENGERS;
            bool assigned = false;
            foreach (BotPlayer bot in able.Where(bot => !busy.Contains(bot) && bot.Role != BotRole.Healer)
                .OrderBy(bot => bot.Steed == ram ? 0 : 1).ThenBy(bot => bot.GetDistanceTo(ram)).ToList())
            {
                if (seats-- <= 0)
                    break;
                busy.Add(bot);
                assigned |= bot.Brain.SetSiegeJob(SiegeJobKind.Crew, ram);
            }

            int riders = ram.CurrentRiders.Length;
            if (riders != s.AnnouncedCrew && now >= s.NextCrewNewsAt)
            {
                s.AnnouncedCrew = riders;
                s.NextCrewNewsAt = now + 15_000;
                AutoBotObjectiveNews.Add(objective, $"{objective.Keep.Name}: {riders}/{ram.MAX_PASSENGERS} crew aboard the {ram.Name}: "
                    + $"{RamCrewBalance.GetDamage(ram.Level, riders)} damage every {RamCrewBalance.GetReloadDelay(ram.Level, riders) / 1000.0:0.#} s");
            }
            return assigned;
        }

        /// <summary>The next enemy keep for a looping siege: the nearest one in the region the realm can siege.</summary>
        internal static AutoBotObjective Next(AutoBotObjective done)
        {
            if (!done.Siege)
                return null;
            AbstractGameKeep from = done.Keep;
            AbstractGameKeep next = GameServer.KeepManager.GetKeepsOfRegion(from.Region)
                .Where(keep => keep != from && keep.Realm != done.Realm && !keep.IsPortalKeep && SiegeAwardService.IsSiegeKeep(keep))
                .OrderBy(keep => Distance(keep, from)).FirstOrDefault();
            if (next == null)
            {
                AutoBotObjectiveNews.Add(done, $"no enemy keep left to siege in region {from.Region}; staying at {from.Name}");
                return null;
            }

            // Rally on the way from the keep just taken, short of the new keep's fighting.
            Vector3 target = new(next.X, next.Y, next.Z), origin = new(from.X, from.Y, from.Z);
            float distance = Vector3.Distance(target, origin);
            Vector3 rally = distance <= 1 ? origin : target + (origin - target) / distance * Math.Min(3500, distance * 0.6f);
            Region region = WorldMgr.GetRegion(next.Region);
            Zone zone = region?.GetZone((int) rally.X, (int) rally.Y);
            if (zone != null && zone.IsPathfindingEnabled
                && PathfindingProvider.Instance.GetClosestPoint(zone, rally, 256f, 256f, 2048f, PathfindingProvider.Instance.DefaultFilters) is Vector3 ground)
                rally = ground;
            return new AutoBotObjective(done.Realm, new WorldPoint(next.Region, rally), null, next, siege: true) { Loop = true };
        }

        /// <summary>A navmesh point 700 units out from <paramref name="gate"/>, away from the keep's centre (so
        /// outside the walls), or towards <paramref name="rally"/> if the gate sits on the centre.</summary>
        private static Vector3 WaitSpot(GameKeepDoor gate, AbstractGameKeep keep, Vector3 rally)
        {
            Vector3 door = new(gate.X, gate.Y, gate.Z);
            Vector2 away = new(gate.X - keep.X, gate.Y - keep.Y);
            if (away.LengthSquared() < 100 * 100)
                away = new Vector2(rally.X - door.X, rally.Y - door.Y);
            Vector3 spot = away.LengthSquared() < 1 ? door : door + new Vector3(Vector2.Normalize(away) * 700, 0);
            Zone zone = gate.CurrentRegion?.GetZone((int) spot.X, (int) spot.Y);
            if (zone != null && zone.IsPathfindingEnabled
                && PathfindingProvider.Instance.GetClosestPoint(zone, spot, 256f, 256f, 1024f, PathfindingProvider.Instance.DefaultFilters) is Vector3 ground)
                spot = ground;
            return spot;
        }

        private static float Distance(AbstractGameKeep a, AbstractGameKeep b)
            => Vector2.Distance(new Vector2(a.X, a.Y), new Vector2(b.X, b.Y));

        private static T Live<T>(T obj) where T : GameObject
            => obj != null && obj.ObjectState == GameObject.eObjectState.Active && (obj is not GameLiving living || living.IsAlive) ? obj : null;

        private static bool Skipped(BotSiegeState s, GameObject obj, long now)
            => s.SkipUntil.TryGetValue(obj, out long until) && now < until;

        /// <summary>Lets a bot that failed at something leave it alone for a while.</summary>
        internal static void Skip(AutoBotObjective objective, GameObject obj)
        {
            // Called from bot brains: the planner reads it on the next tick, so take the dictionary lock.
            lock (objective.SiegeState.SkipUntil)
                objective.SiegeState.SkipUntil[obj] = GameLoop.GameLoopTime + SkipMilliseconds;
        }

        private static IEnumerable<GameLiving> Damaged(AbstractGameKeep keep)
        {
            // Broken gates (no health left) are what most needs repairing after a siege.
            foreach (GameKeepDoor door in keep.Doors.Values)
                if (door.IsAttackableDoor && AutoBotObjective.BelongsTo(door, keep) && door.ObjectState == GameObject.eObjectState.Active && door.HealthPercent < 100)
                    yield return door;
            foreach (GameKeepComponent component in keep.KeepComponents)
                if (component.IsAlive && !component.IsRaized && component.HealthPercent < 100)
                    yield return component;
        }

        private static List<GameSupplyPile> PilesNear(AbstractGameKeep keep, BotSiegeState s)
        {
            int radius = ServerProperties.Properties.KEEP_SIEGE_RADIUS;
            // Siege piles are tracked under the keep; salvage and wreck piles under keep id 0.
            return SiegeSupplyPileService.GetPiles(keep.KeepID).Concat(SiegeSupplyPileService.GetPiles(0))
                .Where(pile => pile.Supplies > 0 && pile.ObjectState == GameObject.eObjectState.Active && pile.CurrentRegionID == keep.Region
                    && Vector2.DistanceSquared(new Vector2(pile.X, pile.Y), new Vector2(keep.X, keep.Y)) <= (float) radius * radius)
                .Distinct().ToList();
        }

        /// <summary>Notices piles, our siege and enemy siege appearing and going, for the news and the jobs.</summary>
        private static void Scan(AutoBotObjective objective, BotSiegeState s, List<BotPlayer> participants, long now)
        {
            AbstractGameKeep keep = objective.Keep;
            lock (s.SkipUntil)
                foreach (GameObject stale in s.SkipUntil.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToList())
                    s.SkipUntil.Remove(stale);

            foreach (GameSupplyPile pile in PilesNear(keep, s))
                if (s.KnownPiles.Add(pile))
                    AutoBotObjectiveNews.Add(objective, $"{keep.Name}: a pile of {pile.Supplies} {(pile.Fresh ? "battlefield supplies" : "supplies (salvage/wreck)")} lies {(int) pile.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z))} from the keep");
            s.KnownPiles.RemoveWhere(pile => pile.ObjectState != GameObject.eObjectState.Active || pile.Supplies <= 0);
            foreach (GameSupplyPile gone in s.Gatherers.Keys.Where(pile => !s.KnownPiles.Contains(pile)).ToList())
                s.Gatherers.Remove(gone);

            GameLiving anchor = objective.KeepTargets.FirstOrDefault(target => target.ObjectState == GameObject.eObjectState.Active && target.CurrentRegion != null);
            if (anchor == null)
                return;
            HashSet<string> ours = participants.Select(bot => bot.ObjectId).ToHashSet();
            List<GameLiving> enemy = new();
            _scan.Clear();
            foreach (GameNPC npc in anchor.GetNPCsInRadius((ushort) Math.Min(ushort.MaxValue, ServerProperties.Properties.KEEP_SIEGE_RADIUS)))
                _scan.Add(npc);
            foreach (GameNPC npc in _scan)
            {
                if (npc is not ISupplyInvested invested || !npc.IsAlive || npc.ObjectState != GameObject.eObjectState.Active)
                    continue;
                if (npc.Realm != objective.Realm)
                {
                    enemy.Add(npc);
                    if (!s.KnownEnemy.ContainsKey(npc))
                    {
                        s.KnownEnemy[npc] = invested.SuppliesInvested;
                        AutoBotObjectiveNews.Add(objective, $"{keep.Name}: enemy {npc.Name} ({GlobalConstants.RealmToName(npc.Realm)}, {invested.SuppliesInvested} supplies in it) spotted; attacking it");
                    }
                    continue;
                }
                if (invested.PlacedById == null || !ours.Contains(invested.PlacedById))
                    continue;
                if (npc is GameSiegeRam ram && s.Ram != ram)
                {
                    s.Ram = ram;
                    s.RamSince = now;
                    s.Site = null;
                }
                else if (npc is GameSiegeBuildSite site && s.Site != site && s.Ram == null)
                {
                    s.Site = site;
                    s.SiteSince = now;
                }
            }
            _scan.Clear();
            s.EnemySiege = enemy.ToArray();

            foreach (GameLiving gone in s.KnownEnemy.Keys.Where(engine => !enemy.Contains(engine)).ToList())
            {
                int invested = s.KnownEnemy[gone];
                s.KnownEnemy.Remove(gone);
                bool destroyed = !gone.IsAlive || gone.ObjectState == GameObject.eObjectState.Deleted;
                if (destroyed)
                    s.Destroyed++;
                AutoBotObjectiveNews.Add(objective, destroyed
                    ? $"{keep.Name}: enemy {gone.Name} destroyed; its wreck should spill {SiegeRecoveryService.GetDestroyReturn(invested)} supplies"
                    : $"{keep.Name}: enemy {gone.Name} left the area");
            }

            GameSiegeBuildSite currentSite = Live(s.Site);
            if (currentSite != null && s.AnnouncedSite != currentSite)
            {
                s.AnnouncedSite = currentSite;
                AutoBotObjectiveNews.Add(objective, $"{keep.Name}: {currentSite.PlacedByName} placed a {currentSite.Name} ({currentSite.ResourcesRequired} supplies needed)");
            }
            GameSiegeRam currentRam = Live(s.Ram);
            if (currentRam != null && s.AnnouncedRam != currentRam)
            {
                s.AnnouncedRam = currentRam;
                AutoBotObjectiveNews.Add(objective, $"{keep.Name}: the {currentRam.Name} is built ({currentRam.SuppliesInvested} supplies in it)");
            }

            // Salvage: the target vanishing with its recovery paid means the pile dropped.
            if (s.SalvageTarget is GameObject salvaged)
            {
                if (salvaged.ObjectState != GameObject.eObjectState.Active && salvaged is ISupplyInvested { RecoveryPaid: true } paid)
                {
                    s.Salvaged++;
                    AutoBotObjectiveNews.Add(objective, $"{keep.Name}: {salvaged.Name} salvaged, {SiegeRecoveryService.GetSalvageReturn(paid.SuppliesInvested)} supplies dropped");
                    if (s.Ram == salvaged) s.Ram = null;
                    if (s.Site == salvaged) s.Site = null;
                    s.SalvageTarget = null;
                }
                else if (now - s.SalvageRequestedAt > 45_000)
                {
                    AutoBotObjectiveNews.Add(objective, $"{keep.Name}: salvage of {salvaged.Name} did not happen within 45 s");
                    Skip(objective, salvaged);
                    s.SalvageTarget = null;
                }
            }
            else if (Live(s.Ram) == null && Live(s.Site) == null && objective.Phase == BotObjectivePhase.Attacking && (s.Ram != null || s.Site != null))
            {
                AutoBotObjectiveNews.Add(objective, $"{keep.Name}: our {(s.Ram ?? (GameObject) s.Site).Name} was destroyed");
                s.Ram = null;
                s.Site = null;
            }
        }

        private static void OnSiegeStarted(AbstractGameKeep keep, SiegeAwardService.ActiveSiege siege)
        {
            foreach (AutoBotObjective objective in AutoBotObjectives.Current)
                if (objective is { Siege: true } && objective.Keep == keep)
                    AutoBotObjectiveNews.Add(objective, $"{keep.Name}: siege opened (keep level {siege.StartLevel}, held by {GlobalConstants.RealmToName(siege.StartRealm)}); supply piles start in about 2 min");
        }

        private static void OnSiegeEnded(AbstractGameKeep keep, SiegeAwardService.ActiveSiege siege, eRealm holder)
        {
            AutoBotObjective[] objectives = AutoBotObjectives.Current.Where(objective => objective is { Siege: true } && objective.Keep == keep).ToArray();
            if (objectives.Length == 0)
                return;
            HashSet<string> bots;
            try
            {
                bots = AutoBotManager.AllBots.Select(bot => bot.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
            catch (InvalidOperationException)
            {
                bots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
            Dictionary<eRealm, (int Took, int Qualified, long Supplies)> byRealm = new();
            lock (siege.Participants)
                foreach (SiegeAwardService.Participant participant in siege.Participants.Values)
                {
                    if (!bots.Contains(participant.Name))
                        continue;
                    (int took, int qualified, long supplies) = byRealm.GetValueOrDefault(participant.Realm);
                    byRealm[participant.Realm] = (took + 1, qualified + (participant.Qualifies ? 1 : 0), supplies + participant.Supplies);
                }
            string realms = byRealm.Count == 0 ? "no autobots took part"
                : string.Join(", ", byRealm.Select(pair => $"{GlobalConstants.RealmToName(pair.Key)} {pair.Value.Qualified}/{pair.Value.Took} autobots qualified ({pair.Value.Supplies} supply points)"));
            int rp = SiegeAwardService.BaseRpPerKeepLevel * siege.StartLevel;
            foreach (AutoBotObjective objective in objectives)
                AutoBotObjectiveNews.Add(objective, $"{keep.Name}: siege ended after {(int) (DateTime.UtcNow - siege.StartedAt).TotalMinutes} min, held by {GlobalConstants.RealmToName(holder)}; "
                    + $"{realms}; base award {rp} RP (+{SiegeAwardService.HoldingRealmBonusPercent}% for the holder) in {SiegeAwardService.Installments} installments");
        }
    }
}
