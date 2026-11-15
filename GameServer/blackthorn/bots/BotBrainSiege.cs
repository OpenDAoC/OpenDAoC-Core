using System.Linq;
using System.Numerics;
using DOL.Database;
using DOL.GS.Commands;
using DOL.GS.Keeps;

namespace DOL.GS.Bots
{
    /// <summary>Siege objective jobs (see <see cref="BotSiegeObjective"/>): build and run a ram, gather and
    /// bring supplies, salvage, repair and deliver. Every step and failure goes to /autobot objective news siege.</summary>
    public sealed partial class BotBrain
    {
        internal SiegeJobKind SiegeJob { get; private set; }
        internal GameObject SiegeJobTarget { get; private set; }
        private long _siegeNoteAt;
        private long _nextRamMove;
        private GameLiving _repairing;
        private int _repairingHealth;
        private bool _toldWoodworking;

        /// <summary>Set by the planner on the bot service thread. Always true, so the planner can or its results.</summary>
        internal bool SetSiegeJob(SiegeJobKind kind, GameObject target)
        {
            if (SiegeJob != kind || SiegeJobTarget != target)
            {
                SiegeJob = kind;
                SiegeJobTarget = target;
            }
            return kind != SiegeJobKind.None;
        }

        /// <summary>One line for the siege news: what this bot with a job is really doing.</summary>
        internal string SiegeJobReport() => $"{_bot.Name} {SiegeJob} {SiegeJobTarget?.Name}"
            + (SiegeJobTarget is DOL.GS.Keeps.GameKeepDoor d ? $" #{d.DoorId}" : string.Empty)
            + (SiegeJobTarget is GameObject at ? $" at {at.X},{at.Y},{at.Z}" : string.Empty)
            + $" ({(SiegeJobTarget is GameObject t && t.CurrentRegion == _bot.CurrentRegion ? (int) _bot.GetDistanceTo(t) : -1)} away, bot at {_bot.X},{_bot.Y},{_bot.Z}): {_lastDecision}; {LastTactic}; path {LastPathInfo}; stop {_lastMovementStop}";

        private bool HasSiegeJob => _realmObjective is { Siege: true } && SiegeJob != SiegeJobKind.None;

        /// <summary>Carries out this bot's siege job; false when it has none (or it just ended).</summary>
        private bool ThinkSiegeJob(AutoBotObjective objective, long elapsed, long now)
        {
            // A ram is let go as soon as its operator does anything else.
            if (SiegeJob != SiegeJobKind.Ram && _bot.SiegeWeapon is GameSiegeWeapon held)
                held.ReleaseControl();
            if (!HasSiegeJob || SiegeJobTarget is not GameObject target)
                return false;
            if (target.ObjectState != GameObject.eObjectState.Active || target.CurrentRegion != _bot.CurrentRegion)
            {
                SetSiegeJob(SiegeJobKind.None, null);
                return false;
            }
            StandUp();
            if (StuckOnSiegeJob(objective, target, now))
                return false;
            return SiegeJob switch
            {
                SiegeJobKind.Build => target is GameSiegeBuildSite site ? Contribute(objective, site, elapsed) : PlaceRam(objective, target as GameKeepDoor, elapsed),
                SiegeJobKind.Supply => Contribute(objective, (GameSiegeBuildSite) target, elapsed),
                SiegeJobKind.Ram => RunRam(objective, (GameSiegeRam) target, elapsed, now),
                SiegeJobKind.Crew => Board(objective, (GameSiegeRam) target, elapsed),
                SiegeJobKind.Gather => Gather(objective, (GameSupplyPile) target, elapsed),
                SiegeJobKind.Salvage => Salvage(objective, target, elapsed, now),
                SiegeJobKind.Repair => Repair(objective, (GameLiving) target, elapsed, now),
                SiegeJobKind.Deliver => Deliver(objective, (GameKeepGuard) target, elapsed),
                _ => false
            };
        }

        private GameObject _jobTarget;
        private int _jobBest;
        private long _jobProgressAt, _jobSeenAt;
        /// <summary>Until then the planner gives this bot no siege job.</summary>
        internal long SiegeJobBlockedUntil { get; private set; }

        /// <summary>A bot that gets no closer to its job's target in 30 s (a carrier on the wrong side of a closed
        /// gate, a builder cut off) drops the job and takes none for a minute, so someone else gets it.</summary>
        private bool StuckOnSiegeJob(AutoBotObjective objective, GameObject target, long now)
        {
            // Gathering has its own check (it leaves the pile, not the job); a ram is driven, not walked to.
            if (SiegeJob is SiegeJobKind.Gather or SiegeJobKind.Ram)
                return false;
            int distance = (int) _bot.GetDistanceTo(target);
            if (_jobTarget != target || distance < _jobBest - 50 || distance <= 450 || now - _jobSeenAt > 5000)
            {
                _jobTarget = target;
                _jobBest = distance;
                _jobProgressAt = now;
            }
            _jobSeenAt = now;
            if (now - _jobProgressAt <= 30_000)
                return false;
            Trouble(objective, $"cannot get to the {target.Name} for its {SiegeJob} job ({distance} away); leaving it to others");
            SiegeJobBlockedUntil = now + 60_000;
            _jobTarget = null;
            SetSiegeJob(SiegeJobKind.None, null);
            StopMoving();
            return true;
        }

        private bool Approach(GameObject target, int range, long elapsed)
        {
            if (_bot.IsWithinRadius(target, range))
            {
                StopMoving();
                return true;
            }
            if (_bot.attackComponent.AttackState)
                _bot.attackComponent.StopAttack();
            WalkTo(new Vector3(target.X, target.Y, target.Z), System.Math.Max(40, range - 60), elapsed);
            return false;
        }

        private string HeardLast() => _bot.Out is DummyPacketLib packets ? packets.RecentMessages().LastOrDefault() ?? string.Empty : string.Empty;

        private void News(AutoBotObjective objective, string text) => AutoBotObjectiveNews.Add(objective, $"{_bot.Name}: {text}");

        /// <summary>News about something that went wrong, at most every 30 s per bot.</summary>
        private void Trouble(AutoBotObjective objective, string text)
        {
            long now = GameLoop.GameLoopTime;
            if (now < _siegeNoteAt)
                return;
            _siegeNoteAt = now + 30_000;
            News(objective, text);
        }

        private bool PlaceRam(AutoBotObjective objective, GameKeepDoor door, long elapsed)
        {
            if (door == null || !door.IsAlive || door.State == eDoorState.Open)
                return false;
            // The navmesh can lead to an inner door behind the main gate: the closed gate this bot is stopped
            // at is the one in the way, so that is where the ram goes.
            if (!_bot.IsWithinRadius(door, 300)
                && objective.ClosedGateBeside(_bot, 450) is GameKeepDoor inWay && inWay != door)
            {
                News(objective, $"the way to {door.Name} #{door.DoorId} is shut by {inWay.Name} #{inWay.DoorId}: the ram goes there");
                door = inWay;
                objective.SiegeState.RamDoor = inWay;
            }
            LastTactic = $"siege: taking a ram blueprint to {door.Name}";
            if (!Approach(door, 300, elapsed))
                return true;

            BotSiegeState state = objective.SiegeState;
            System.Threading.Interlocked.Increment(ref state.BuildAttempts);
            state.NextBuildAttemptAt = GameLoop.GameLoopTime + BotSiegeState.BuildRetryMilliseconds;
            GameSiegeBlueprint blueprint = GameSiegeBlueprint.Create(eObjectType.SiegeRam, BotSiegeState.RamLevelFor(objective.Keep));
            if (blueprint == null || !_bot.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, blueprint))
            {
                News(objective, $"could not get a {blueprint?.Name ?? "ram blueprint"} into its pack (try {state.BuildAttempts}/{BotSiegeState.MaxBuildAttempts})");
                SetSiegeJob(SiegeJobKind.None, null);
                return false;
            }
            // Players' areas are refreshed by their position packets, which bots never send; the blueprint
            // checks them for the enemy keep area.
            _bot.CheckAreas(_bot.CurrentZone);
            blueprint.Use(_bot);
            GameSiegeBuildSite site = null;
            foreach (GameNPC npc in _bot.GetNPCsInRadius(800))
                if (npc is GameSiegeBuildSite placed && placed.PlacedById == _bot.ObjectId && placed.ObjectState == GameObject.eObjectState.Active)
                    site = placed;
            bool used = !_bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).Contains(blueprint);
            if (site == null && used)
            {
                // Placed, but a new site is not in the area search until the next game loop tick: the planner's
                // scan picks it up as our site.
                state.SiteSince = GameLoop.GameLoopTime;
                News(objective, $"placed a ram build site at {door.Name}: {HeardLast()}");
                SetSiegeJob(SiegeJobKind.None, null);
                return true;
            }
            if (site == null)
            {
                _bot.Inventory.RemoveItem(blueprint);
                News(objective, $"failed to place a {blueprint.Name} at {door.Name} (try {state.BuildAttempts}/{BotSiegeState.MaxBuildAttempts}): {HeardLast()}");
                SetSiegeJob(SiegeJobKind.None, null);
                return false;
            }
            state.Site = site;
            state.SiteSince = GameLoop.GameLoopTime;
            News(objective, $"placed a {site.Name} at {door.Name} ({site.ResourcesRequired} supplies needed)");
            return true;
        }

        private bool Contribute(AutoBotObjective objective, GameSiegeBuildSite site, long elapsed)
        {
            if (site.ResourcesContributed >= site.ResourcesRequired)
                return false;
            int carried = SupplyStore.CountCarried(_bot);
            if (carried <= 0)
            {
                // The builder waits by its site for the gatherers.
                LastTactic = $"siege: waiting by the {site.Name} for supplies ({site.ResourcesContributed}/{site.ResourcesRequired})";
                Approach(site, 400, elapsed);
                return true;
            }
            LastTactic = $"siege: bringing {carried} supplies to the {site.Name}";
            if (!Approach(site, 200, elapsed))
                return true;
            int before, after;
            lock (site)
            {
                before = site.ResourcesContributed;
                site.Interact(_bot);
                after = site.ResourcesContributed;
            }
            if (after <= before)
            {
                Trouble(objective, $"could not add supplies to the {site.Name}: {HeardLast()}");
                return true;
            }
            System.Threading.Interlocked.Add(ref objective.SiegeState.Contributed, after - before);
            bool built = site.ObjectState != GameObject.eObjectState.Active;
            News(objective, $"put {after - before} supplies into the {site.Name} ({after}/{site.ResourcesRequired})" + (built ? " and finished it" : string.Empty));
            if (built)
                foreach (GameNPC npc in _bot.GetNPCsInRadius(800))
                    if (npc is GameSiegeRam ram && ram.PlacedById == site.PlacedById)
                    {
                        objective.SiegeState.Ram = ram;
                        objective.SiegeState.RamSince = GameLoop.GameLoopTime;
                        objective.SiegeState.Site = null;
                    }
            return true;
        }

        /// <summary>Gets on the ram as crew. Players cannot board a ram from the client here, so a bot mounts it
        /// directly (forced: the mount rules are for horses, and a crew is in combat). Once aboard the
        /// brain only follows the ram (BotBrain riding), and gets off when the planner takes the job away.</summary>
        private bool Board(AutoBotObjective objective, GameSiegeRam ram, long elapsed)
        {
            if (!ram.IsAlive)
                return false;
            if (_bot.Steed == ram)
                return true;
            LastTactic = $"siege: boarding the {ram.Name}";
            if (!Approach(ram, 150, elapsed))
                return true;
            if (_bot.attackComponent.AttackState)
                _bot.attackComponent.StopAttack();
            if (_bot.IsCasting)
                return true;
            if (_bot.IsRiding)
                _bot.DismountSteed(true);
            bool boarded;
            // Bots of other parties think on other workers and may take the same seat.
            lock (ram)
                boarded = ram.GetFreeArrayLocation() >= 0 && _bot.MountSteed(ram, true) && _bot.Steed == ram;
            if (!boarded)
                Trouble(objective, $"found no free seat on the {ram.Name}");
            return true;
        }

        /// <summary>A bot riding a ram whose crew job is over gets off.</summary>
        private void LeaveRamIfDone()
        {
            if (_bot.Steed is GameSiegeRam ram && (SiegeJob != SiegeJobKind.Crew || SiegeJobTarget != ram || !ram.IsAlive))
                _bot.DismountSteed(true);
        }

        private bool RunRam(AutoBotObjective objective, GameSiegeRam ram, long elapsed, long now)
        {
            if (!ram.IsAlive)
                return false;
            BotSiegeState state = objective.SiegeState;
            Vector3 ramAt = new(ram.X, ram.Y, ram.Z);
            GameKeepDoor door = ram.TargetObject is GameKeepDoor aimed && aimed.IsAlive && aimed.State != eDoorState.Open ? aimed : objective.NearestClosedGate(_bot, ramAt);
            if (door == null)
            {
                if (ram.Owner == _bot)
                {
                    ram.ReleaseControl();
                    News(objective, $"no closed gate left for the {ram.Name}; let it go after {state.RamShots} swings");
                }
                return false;
            }
            LastTactic = $"siege: running the {ram.Name} against {door.Name}";
            if (!Approach(ram, 200, elapsed))
                return true;
            if (_bot.attackComponent.AttackState)
                _bot.attackComponent.StopAttack();
            if (_bot.IsCasting)
                return true;
            if (ram.Owner != _bot)
            {
                ram.TakeControl(_bot);
                if (ram.Owner != _bot)
                {
                    Trouble(objective, $"could not take control of the {ram.Name}: {HeardLast()}");
                    return true;
                }
                News(objective, $"took control of the {ram.Name}");
            }
            _bot.TargetObject = door;
            if (!ram.IsWithinRadius(door, ram.attackComponent.AttackRange))
            {
                if (!ram.IsMoving && now >= _nextRamMove)
                {
                    _nextRamMove = now + 8000;
                    ram.Move();
                    News(objective, $"driving the {ram.Name} to {door.Name} ({(int) ram.GetDistanceTo(door)} away)");
                }
                return true;
            }
            if (ram.IsMoving || ram.SiegeWeaponTimer?.IsAlive == true)
                return true;
            if (ram.CurrentState == GameSiegeWeapon.eState.Ready && ram.TargetObject == door)
            {
                int health = door.HealthPercent;
                ram.Fire();
                state.LastRamHit = now;
                int shots = System.Threading.Interlocked.Increment(ref state.RamShots);
                if (shots == 1 || shots % 5 == 0)
                    News(objective, $"{ram.Name} swing {shots} at {door.Name} ({health}% health)");
            }
            else if ((ram.CurrentState & GameSiegeWeapon.eState.Aimed) == 0 || ram.TargetObject != door)
                ram.Aim();
            else
                ram.Arm(false);
            return true;
        }

        /// <summary>Supplies carried when this bot started its current pile gather; -1 while none is pending.</summary>
        private int _gatherCarriedBefore = -1;
        private GameSupplyPile _gatherPile;
        private int _gatherBest;
        private long _gatherProgressAt;
        private long _gatherSeenAt;

        private bool Gather(AutoBotObjective objective, GameSupplyPile pile, long elapsed)
        {
            // A gather takes 1 s per supply (at most 10 each time): stand still with the pick-up animation.
            if (GameSupplyPile.IsGathering(_bot))
            {
                LastTactic = $"siege: gathering from the {pile.Name}";
                return true;
            }
            if (_gatherCarriedBefore >= 0)
            {
                int carried = SupplyStore.CountCarried(_bot);
                int got = carried - _gatherCarriedBefore;
                _gatherCarriedBefore = -1;
                // An interrupted gather (the bot healed someone, was moved) gives nothing: just go again.
                if (got <= 0)
                    Trouble(objective, $"gathered nothing from the {pile.Name}, trying again: {HeardLast()}");
                else
                {
                    System.Threading.Interlocked.Add(ref objective.SiegeState.Gathered, got);
                    News(objective, $"picked up {got} {(pile.Fresh ? "battlefield supplies" : "supplies")} ({pile.Supplies} left in the pile, carrying {carried})");
                }
            }
            if (pile.Supplies <= 0)
                return false;
            LastTactic = $"siege: fetching the {pile.Name}";
            // A pile on ground the navmesh cannot reach (a cliff top) held its gatherer at the end of a partial
            // path for good: no closer in 30 s and it is given up.
            long now = GameLoop.GameLoopTime;
            int distance = (int) _bot.GetDistanceTo(pile);
            if (_gatherPile != pile || distance < _gatherBest - 50 || distance <= 150 || now - _gatherSeenAt > 5000)
            {
                _gatherPile = pile;
                _gatherBest = distance;
                _gatherProgressAt = now;
            }
            _gatherSeenAt = now;
            if (now - _gatherProgressAt > 30_000)
            {
                Trouble(objective, $"cannot reach the {pile.Name} ({distance} away); leaving it");
                BotSiegeObjective.Skip(objective, pile);
                _gatherPile = null;
                return false;
            }
            if (!Approach(pile, 100, elapsed))
                return true;
            int before = SupplyStore.CountCarried(_bot);
            pile.Interact(_bot);
            if (!GameSupplyPile.IsGathering(_bot))
            {
                Trouble(objective, $"could not take from the {pile.Name}: {HeardLast()}");
                BotSiegeObjective.Skip(objective, pile);
                return false;
            }
            _gatherCarriedBefore = before;
            return true;
        }

        private bool Salvage(AutoBotObjective objective, GameObject siege, long elapsed, long now)
        {
            BotSiegeState state = objective.SiegeState;
            LastTactic = $"siege: salvaging the {siege.Name}";
            // Salvage takes 5 s within range, so stay put once asked.
            if (!Approach(siege, 300, elapsed) || state.SalvageTarget == siege)
                return true;
            ISupplyInvested invested = (ISupplyInvested) siege;
            _bot.TargetObject = siege;
            state.SalvageTarget = siege;
            state.SalvageRequestedAt = now;
            SiegeRecoveryService.RequestSalvage(_bot, siege);
            News(objective, $"asked to salvage the {siege.Name} placed by {invested.PlacedByName} (expects {SiegeRecoveryService.GetSalvageReturn(invested.SuppliesInvested)} of {invested.SuppliesInvested} supplies): {HeardLast()}");
            return true;
        }

        private bool Repair(AutoBotObjective objective, GameLiving part, long elapsed, long now)
        {
            if (_repairing == part)
            {
                int health = part.HealthPercent;
                if (health != _repairingHealth)
                {
                    System.Threading.Interlocked.Increment(ref objective.SiegeState.Repairs);
                    News(objective, $"repaired {part.Name}: {_repairingHealth}% -> {health}% ({SupplyStore.CountCarried(_bot)} supplies left)");
                }
                else
                    Trouble(objective, $"repair of {part.Name} did nothing: {HeardLast()}");
                _repairing = null;
            }
            if (!part.IsAlive || part.HealthPercent >= 100)
                return false;
            if (_bot.GetCraftingSkillValue(eCraftingSkill.WoodWorking) < 1)
            {
                _bot.AddCraftingSkill(eCraftingSkill.WoodWorking, 1);
                if (!_toldWoodworking)
                {
                    _toldWoodworking = true;
                    News(objective, "learned woodworking 1 to repair (bots have no crafting skills)");
                }
            }
            LastTactic = $"siege: repairing {part.Name} ({part.HealthPercent}%)";
            if (!Approach(part, 250, elapsed) || _bot.IsMoving)
                return true;
            _bot.TargetObject = part;
            RepairCommandHandler repair = new();
            if (!repair.PreFireChecks(_bot, part))
            {
                Trouble(objective, $"cannot repair {part.Name} ({part.HealthPercent}%): {HeardLast()}");
                BotSiegeObjective.Skip(objective, part);
                return false;
            }
            _repairing = part;
            _repairingHealth = part.HealthPercent;
            repair.StartRepair(_bot, part);
            return true;
        }

        private bool Deliver(AutoBotObjective objective, GameKeepGuard guard, long elapsed)
        {
            if (!guard.IsAlive || guard.Realm != _bot.Realm)
                return false;
            LastTactic = $"siege: delivering supplies to {guard.Name}";
            if (!Approach(guard, 150, elapsed))
                return true;
            int delivered = 0, fresh = 0;
            foreach (DbInventoryItem item in _bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).ToList())
            {
                if (!SupplyStore.IsSupply(item))
                    continue;
                int count = System.Math.Max(1, item.Count), before = SupplyStore.CountCarried(_bot);
                bool isFresh = SupplyStore.IsFresh(item);
                if (!guard.ReceiveItem(_bot, item))
                    break;
                int handed = before - SupplyStore.CountCarried(_bot);
                delivered += handed;
                if (isFresh)
                    fresh += handed;
            }
            if (delivered <= 0)
            {
                Trouble(objective, $"{guard.Name} would not take supplies: {HeardLast()}");
                BotSiegeObjective.Skip(objective, guard);
                return false;
            }
            System.Threading.Interlocked.Add(ref objective.SiegeState.Delivered, delivered);
            AbstractGameKeep keep = guard.Component?.Keep;
            News(objective, $"delivered {delivered} supplies to {guard.Name} ({fresh} battlefield, credited as contribution); "
                + $"{keep?.Name} now holds {SupplyStore.GetKeepTotal(keep)}/{SupplyStore.GetKeepCapacity()}");
            return true;
        }
    }
}
