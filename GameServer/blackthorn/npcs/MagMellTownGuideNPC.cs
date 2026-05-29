using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

namespace Blackthorn.GS
{
    /// <summary>
    /// Roaming town guide for Mag Mell. Scans nearby NPCs on first tick,
    /// builds waypoints by type, then walks between them using random route schemas.
    /// Spawn with: /mob create Blackthorn.GS.MagMellTownGuideNPC
    /// </summary>
    public class MagMellTownGuideNPC : GameNPC
    {
        // movement / timing
        private const short WALK_SPEED         = 150;
        private const int   ARRIVAL_DISTANCE   = 80;
        private const int   SCAN_RADIUS        = 3000;
        private const int   THINK_INTERVAL_MS  = 500;
        private const int   MIN_PAUSE_MS       = 15_000;
        private const int   MAX_PAUSE_MS       = 25_000;
        private const int   MAX_PAUSE_TOTAL_MS = 30_000;
        private const int   INTERACT_RANGE     = 350;
        private const int   WHISPER_RANGE      = 1500;  // range for private tips (gear check, trainer hints)
        private const int   DOOR_OPEN_RANGE    = 200;
        private const int   PLAYER_GREET_COOLDOWN_MS = 60_000;
        private const int   WARES_REFRESH_MS   = 5 * 60 * 1000;

        // state
        private ECSGameTimer       _thinkTimer;
        private ECSGameTimer       _waresRefreshTimer;
        private List<TownWaypoint> _waypoints    = new();
        private int                _currentIndex = 0;
        private long               _pauseUntil   = 0;
        private bool               _isPaused     = false;
        private bool               _isWalkingToWaypoint = false; // prevents re-issuing PathTo mid-walk
        private bool               _justStartedWalking  = false; // skips arrived-check on the tick PathTo is issued
        private long               _walkStartTick       = 0;
        private Vector3            _lastCheckedPos;
        private long               _stuckCheckTick      = 0;
        private int                _stuckRetryCount     = 0;
        private const int          STUCK_CHECK_MS       = 3_000;
        private const int          STUCK_SKIP_THRESHOLD = 3;     // skip waypoint after this many stuck retries
        private RouteSchema        _activeSchema;
        private int[]              _routeOrder   = Array.Empty<int>();
        private int                _routeStep    = 0;
        private bool               _initialScanDone = false;     // scan happens on first tick, not AddToWorld
        private readonly Random    _rng          = new();

        // static RNG for waypoint factory methods called at load time
        private static readonly Random _staticRng = new();

        // tracks next allowed greet tick per player name
        private readonly Dictionary<string, long> _greetedPlayers = new();

        private static readonly DOL.Logging.Logger log =
            DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        // ─── public API ─────────────────────────────────────────────────────────

        /// <summary>Waypoints to visit. Set before AddToWorld or let BuildDefaultWaypoints fill it.</summary>
        public List<TownWaypoint> Waypoints
        {
            get => _waypoints;
            set => _waypoints = value ?? new List<TownWaypoint>();
        }

        // ─── lifecycle ──────────────────────────────────────────────────────────

        public MagMellTownGuideNPC() : base() { }

        public override bool AddToWorld()
        {
            Flags |= eFlags.PEACE;

            // custom brain skips the default return-to-spawn logic
            if (Brain is not TownGuideBrain)
                SetOwnBrain(new TownGuideBrain());

            if (!base.AddToWorld())
                return false;

            // scan is deferred to the first tick so all zone NPCs are already loaded
            StartThinkTimer();
            StartWaresRefreshTimer();
            return true;
        }

        public override bool RemoveFromWorld()
        {
            StopThinkTimer();
            _waresRefreshTimer?.Stop();
            _waresRefreshTimer = null;
            return base.RemoveFromWorld();
        }

        // ─── interaction ────────────────────────────────────────────────────────

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            TurnTo(player, 5000);
            string msg = GetCurrentWaypointInteractText(player);
            if (!string.IsNullOrEmpty(msg))
                SayTo(player, eChatLoc.CL_ChatWindow, msg);
            return true;
        }

        public override eQuestIndicator GetQuestIndicator(GamePlayer player) =>
            eQuestIndicator.None;

        // ─── brain tick ─────────────────────────────────────────────────────────

        private void StartThinkTimer()
        {
            StopThinkTimer();
            _thinkTimer = new ECSGameTimer(this, ThinkCallback, THINK_INTERVAL_MS);
        }

        private void StopThinkTimer()
        {
            _thinkTimer?.Stop();
            _thinkTimer = null;
        }

        private void StartWaresRefreshTimer()
        {
            _waresRefreshTimer?.Stop();
            _waresRefreshTimer = new ECSGameTimer(this, WaresRefreshCallback, WARES_REFRESH_MS);
        }

        private int WaresRefreshCallback(ECSGameTimer timer)
        {
            try
            {
                if (ObjectState != eObjectState.Active)
                    return WARES_REFRESH_MS;

                int updated = 0;
                foreach (TownWaypoint wp in _waypoints)
                {
                    if (!wp.IsMerchantWaypoint) continue;

                        // find the live merchant near this waypoint by name
                        GameMerchant merchant = GetNPCsInRadius(ARRIVAL_DISTANCE * 2)
                        .OfType<GameMerchant>()
                        .FirstOrDefault(n => n.Name == wp.NpcName);

                    if (merchant?.TradeItems == null) continue;

                    MerchantWareSummary summary = AnalyseMerchantWares(merchant);
                    wp.Label        = $"{summary.SpecialtyLabel} Merchant \u2013 {merchant.Name}";
                    wp.ArrivalShout = BuildMerchantArrivalShout(merchant.Name, summary);
                    wp.InteractText = BuildMerchantInteractText(merchant.Name, summary);
                    updated++;
                }

                if (updated > 0)
                    log.Debug($"[MagMellTownGuideNPC] Refreshed wares for {updated} merchant waypoint(s).");
            }
            catch (Exception ex)
            {
                log.Error($"[MagMellTownGuideNPC] WaresRefreshCallback error: {ex.Message}", ex);
            }

            return WARES_REFRESH_MS;
        }

        private int ThinkCallback(ECSGameTimer timer)
        {
            try
            {
                if (!IsAlive || ObjectState != eObjectState.Active)
                    return THINK_INTERVAL_MS;

                // first tick: scan nearby NPCs and pick a route
                if (!_initialScanDone)
                {
                    _initialScanDone = true;
                    if (_waypoints.Count == 0)
                        _waypoints = BuildDefaultWaypoints();
                    if (_waypoints.Count > 0)
                        PickNewSchema();
                    return THINK_INTERVAL_MS;
                }

                if (_waypoints.Count == 0)
                    return THINK_INTERVAL_MS;

                // Clamp index defensively
                if (_currentIndex < 0 || _currentIndex >= _waypoints.Count)
                    _currentIndex = 0;

                GreetNearbyPlayers();

                if (_isPaused)
                {
                    if (GameLoop.GameLoopTime >= _pauseUntil)
                    {
                        _isPaused = false;
                        AdvanceRoute();
                    }
                    else if (_rng.Next(0, 12) == 0)
                    {
                        PlayIdleEmote();
                    }
                }
                else
                {
                    TownWaypoint current = _waypoints[_currentIndex];
                    bool arrived = GetDistanceTo(new Point3D(
                        (int)current.Position.X,
                        (int)current.Position.Y,
                        (int)current.Position.Z)) <= ARRIVAL_DISTANCE;

                    if (arrived && !_justStartedWalking)
                    {
                        _isWalkingToWaypoint = false;
                        _stuckRetryCount     = 0;
                        OnArrived();
                    }
                    else if (!_isWalkingToWaypoint)
                    {
                        WalkToCurrentWaypoint();
                    }
                    else
                    {
                        // open doors while walking (no navmesh in this zone, so we do it manually)
                        OpenDoorsNearby();

                        // stuck detection: sample position every STUCK_CHECK_MS, retry or skip
                        long now = GameLoop.GameLoopTime;
                        if (now >= _stuckCheckTick + STUCK_CHECK_MS)
                        {
                            Vector3 currentPos = new Vector3(X, Y, Z);
                            bool movedSinceLastCheck = (currentPos - _lastCheckedPos).LengthSquared() > 100f;

                            if (!movedSinceLastCheck)
                            {
                                _stuckRetryCount++;
                                log.Debug($"[MagMellTownGuideNPC] Stuck at waypoint {_currentIndex} (retry {_stuckRetryCount}/{STUCK_SKIP_THRESHOLD})");

                                if (_stuckRetryCount >= STUCK_SKIP_THRESHOLD)
                                {
                                    // too stuck, skip to next waypoint
                                    log.Warn($"[MagMellTownGuideNPC] Skipping unreachable waypoint {_currentIndex} ({_waypoints[_currentIndex].Label})");
                                    _isWalkingToWaypoint = false;
                                    _stuckRetryCount     = 0;
                                    AdvanceRoute();
                                }
                                else
                                {
                                    // retry PathTo
                                    _isWalkingToWaypoint = false;
                                    WalkToCurrentWaypoint();
                                }
                            }

                            _lastCheckedPos  = currentPos;
                            _stuckCheckTick  = now;
                        }
                    }

                    _justStartedWalking = false;
                }
            }
            catch (Exception ex)
            {
                log.Error($"[MagMellTownGuideNPC] ThinkCallback error: {ex.Message}", ex);
            }

            return THINK_INTERVAL_MS;
        }

        // ─── movement helpers ───────────────────────────────────────────────────

        private void WalkToCurrentWaypoint()
        {
            if (_waypoints.Count == 0) return;
            if (_currentIndex < 0 || _currentIndex >= _waypoints.Count) _currentIndex = 0;
            TownWaypoint wp = _waypoints[_currentIndex];
            _isWalkingToWaypoint = true;
            _justStartedWalking  = true;
            _walkStartTick       = GameLoop.GameLoopTime;
            _stuckCheckTick      = GameLoop.GameLoopTime;
            _lastCheckedPos      = new Vector3(X, Y, Z);
            PathTo(wp.Position, WALK_SPEED);
        }

        private void OnArrived()
        {
            if (_waypoints.Count == 0) return;
            if (_currentIndex < 0 || _currentIndex >= _waypoints.Count) _currentIndex = 0;

            _isWalkingToWaypoint = false;
            StopMoving();
            TownWaypoint wp = _waypoints[_currentIndex];

            TurnToNearestKnownNPC(wp);

            // broadcast arrival shout to players in normal hearing range
            if (!string.IsNullOrEmpty(wp.ArrivalShout))
            {
                foreach (GamePlayer p in GetPlayersInRadius(INTERACT_RANGE))
                {
                    string shout = BuildArrivalShoutForPlayer(wp, p);
                    if (!string.IsNullOrEmpty(shout))
                        SayTo(p, eChatLoc.CL_ChatWindow, shout);
                }
            }

            // private gear tips to players in wider range (only they see this)
            foreach (GamePlayer p in GetPlayersInRadius(WHISPER_RANGE))
                CheckAndTipGear(p);

            int pause = _rng.Next(MIN_PAUSE_MS, MAX_PAUSE_MS + 1);
            if (wp.IsImportant) pause += _rng.Next(3_000, 8_000);
            pause = Math.Min(pause, MAX_PAUSE_TOTAL_MS);

            _pauseUntil = GameLoop.GameLoopTime + pause;
            _isPaused   = true;
        }

        private void AdvanceRoute()
        {
            if (_waypoints.Count == 0) return;

            _isWalkingToWaypoint = false;
            _stuckRetryCount     = 0;
            _routeStep++;

            if (_routeOrder.Length == 0 || _routeStep >= _routeOrder.Length)
            {
                PickNewSchema();
                return;
            }

            int next = _routeOrder[_routeStep];
            if (next < 0 || next >= _waypoints.Count)
            {
                // route index out of range, rebuild
                PickNewSchema();
                return;
            }

            _currentIndex = next;
            WalkToCurrentWaypoint();
        }

        // ─── route schemas ──────────────────────────────────────────────────────

        /// <summary>Route patterns picked randomly each full loop.</summary>
        private enum RouteSchema
        {
            Sequential,       // 0,1,2,3...
            Reverse,          // ...3,2,1,0
            RandomShuffle,    // random order
            SkipEveryOther,   // evens first, then odds
            StartFromRandom,  // random start index, then in order
            TwoPointShuttle,  // bounce between two random waypoints
        }

        private void PickNewSchema()
        {
            int count = _waypoints.Count;
            if (count == 0) return;

            RouteSchema[] schemas = (RouteSchema[])Enum.GetValues(typeof(RouteSchema));
            _activeSchema = schemas[_rng.Next(schemas.Length)];

            _routeOrder = BuildRouteOrder(_activeSchema, count);
            _routeStep  = 0;

            if (_routeOrder.Length == 0) return;

            int first = _routeOrder[0];
            if (first < 0 || first >= count) first = 0;
            _currentIndex = first;
            WalkToCurrentWaypoint();
        }

        private int[] BuildRouteOrder(RouteSchema schema, int count)
        {
            int[] indices = Enumerable.Range(0, count).ToArray();

            switch (schema)
            {
                case RouteSchema.Sequential:
                    return indices;

                case RouteSchema.Reverse:
                    Array.Reverse(indices);
                    return indices;

                case RouteSchema.RandomShuffle:
                    Shuffle(indices);
                    return indices;

                case RouteSchema.SkipEveryOther:
                {
                    var evens = indices.Where(i => i % 2 == 0).ToList();
                    var odds  = indices.Where(i => i % 2 != 0).ToList();
                    evens.AddRange(odds);
                    return evens.ToArray();
                }

                case RouteSchema.StartFromRandom:
                {
                    int start  = _rng.Next(count);
                    var result = new int[count];
                    for (int i = 0; i < count; i++)
                        result[i] = (start + i) % count;
                    return result;
                }

                case RouteSchema.TwoPointShuttle:
                {
                    int a = _rng.Next(count);
                    int b;
                    do { b = _rng.Next(count); } while (b == a && count > 1);
                    // bounce 6 times
                    var route = new List<int>();
                    for (int i = 0; i < 6; i++)
                        route.Add(i % 2 == 0 ? a : b);
                    return route.ToArray();
                }

                default:
                    return indices;
            }
        }

        private void Shuffle(int[] array)
        {
            for (int i = array.Length - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                (array[i], array[j]) = (array[j], array[i]);
            }
        }

        // ─── ambient behaviour ──────────────────────────────────────────────────

        private void GreetNearbyPlayers()
        {
            long now = GameLoop.GameLoopTime;

            // audible greet in normal range
            foreach (GamePlayer player in GetPlayersInRadius(INTERACT_RANGE))
            {
                if (_greetedPlayers.TryGetValue(player.Name, out long nextGreet) && now < nextGreet)
                    continue;

                _greetedPlayers[player.Name] = now + PLAYER_GREET_COOLDOWN_MS;
                SayTo(player, eChatLoc.CL_ChatWindow, GetPassByGreeting(player));
            }

            // private trainer hint to players in wider range
            foreach (GamePlayer player in GetPlayersInRadius(WHISPER_RANGE))
            {
                // only whisper if they are not already in normal greet range
                if (GetDistanceTo(player) <= INTERACT_RANGE) continue;
                if (_greetedPlayers.TryGetValue(player.Name, out long nextGreet) && now < nextGreet)
                    continue;

                _greetedPlayers[player.Name] = now + PLAYER_GREET_COOLDOWN_MS;

                // find a trainer for this player's class
                TownWaypoint trainerWp = _waypoints.FirstOrDefault(w =>
                    w.TrainerNpc != null && w.TrainerNpc.CanTrain(player));
                if (trainerWp != null)
                    Whisper(player, $"Psst {player.Name}, {trainerWp.NpcName} nearby can train your class!");
                else
                    Whisper(player, $"Hey {player.Name}, I am the town guide! Come closer if you want a tour.");
            }

            // prune old entries occasionally
            if (_rng.Next(0, 100) == 0)
            {
                var stale = _greetedPlayers.Where(kv => now >= kv.Value).Select(kv => kv.Key).ToList();
                foreach (var key in stale)
                    _greetedPlayers.Remove(key);
            }
        }

        private void PlayIdleEmote()
        {
            // sometimes say a lore line, otherwise just look around
            if (_rng.Next(0, 3) == 0)
                ShareIdleLore();
            else
                Heading = (ushort)((Heading + _rng.Next(-64, 65) + 4096) % 4096);
        }

        private void ShareIdleLore()
        {
            var nearby = GetPlayersInRadius(INTERACT_RANGE);
            if (nearby.Count == 0) return;

            string[] loreLines =
            {
                "Did you know Mag Mell means Plain of Joy in the old tongue?",
                "King Lamfhota keeps outriders on every road, so Mag Mell is one of the safest towns in Hibernia.",
                "Hibernia is the oldest realm, and our ancestors came from the Otherworld before the age of men.",
                "On quiet nights you can sometimes see the Otherworld's light through the mist on the hills.",
                "Mag Mell was built on an ancient Sidhe crossroads, and the land itself remembers that it was once sacred.",
                "Lamfhota once said: a town that cares for its healers and trainers has everything it needs.",
                "The druids bless the wells and stables here twice a year, and after they leave everything smells like oak and rain.",
                "If you ever meet King Lamfhota, bow your head first, because he remembers those who show respect.",
                "Celts, Firbolgs and Sylvans all pass through Mag Mell, and Lamfhota made sure everyone feels welcome.",
                "The road to the frontier starts right here, so make sure you are ready before you go!",
            };

            string line = loreLines[_rng.Next(loreLines.Length)];
            foreach (GamePlayer p in nearby)
                SayTo(p, eChatLoc.CL_ChatWindow, line);
        }

        /// <summary>Picks a random string from the given options.</summary>
        private static string PickRandom(params string[] options) => options[_staticRng.Next(options.Length)];

        private void TurnToNearestKnownNPC(TownWaypoint wp)
        {
            if (string.IsNullOrEmpty(wp.NpcName)) return;
            GameNPC target = GetNPCsInRadius(300)
                .Cast<GameNPC>()
                .FirstOrDefault(n => n != this &&
                    n.Name.Equals(wp.NpcName, StringComparison.OrdinalIgnoreCase));
            if (target != null)
                TurnTo(target, 3000);
        }

        // opens closed unlocked doors nearby while walking, workaround for zones without a navmesh
        private void OpenDoorsNearby()
        {
            foreach (GameDoorBase door in GetDoorsInRadius((ushort)DOOR_OPEN_RANGE))
            {
                if (door.State == eDoorState.Closed && door.CanBeOpenedViaInteraction)
                    door.Open(this);
            }
        }

        // for trainer waypoints, only announce if the trainer can train the player's class
        private static string BuildArrivalShoutForPlayer(TownWaypoint wp, GamePlayer player)
        {
            if (wp.TrainerNpc != null)
            {
                if (!wp.TrainerNpc.CanTrain(player))
                    return string.Empty;
                return $"{wp.NpcName} is your trainer! They can teach you new skills and help you advance your abilities.";
            }
            return wp.ArrivalShout;
        }

        // sends a message only visible to this player (no broadcast)
        private static void Whisper(GamePlayer player, string text)
        {
            player.Out.SendMessage(text, eChatType.CT_Say, eChatLoc.CL_ChatWindow);
        }

        // checks the player's equipped gear; if anything is grey, looks for a merchant
        // waypoint that sells the matching type and sends a private tip
        private void CheckAndTipGear(GamePlayer player)
        {
            // slots we care about: weapons and armour
            eInventorySlot[] slots =
            {
                eInventorySlot.RightHandWeapon, eInventorySlot.LeftHandWeapon,
                eInventorySlot.TwoHandWeapon,   eInventorySlot.DistanceWeapon,
                eInventorySlot.HeadArmor,       eInventorySlot.TorsoArmor,
                eInventorySlot.LegsArmor,       eInventorySlot.ArmsArmor,
                eInventorySlot.HandsArmor,       eInventorySlot.FeetArmor,
            };

            bool hasGreyWeapon = false;
            bool hasGreyArmour = false;

            foreach (eInventorySlot slot in slots)
            {
                DbInventoryItem item = player.Inventory.GetItem(slot);
                if (item == null) continue;

                ConColor con = ItemConColorGrid.GetItemConColor(player.Level, item.Level);
                if (con != ConColor.GREY) continue;

                bool isWeapon = (eObjectType)item.Object_Type >= eObjectType._FirstWeapon
                             && (eObjectType)item.Object_Type <= eObjectType._LastWeapon;
                bool isArmour = (eObjectType)item.Object_Type >= eObjectType._FirstArmor
                             && (eObjectType)item.Object_Type <= eObjectType._LastArmor;

                if (isWeapon) hasGreyWeapon = true;
                if (isArmour) hasGreyArmour = true;
            }

            if (!hasGreyWeapon && !hasGreyArmour) return;

            // find relevant merchant waypoints
            TownWaypoint weaponMerchant = hasGreyWeapon
                ? _waypoints.FirstOrDefault(w => w.IsMerchantWaypoint
                    && (w.Label.StartsWith("Weapon", StringComparison.OrdinalIgnoreCase)
                     || w.Label.StartsWith("Arms", StringComparison.OrdinalIgnoreCase)))
                : null;

            TownWaypoint armourMerchant = hasGreyArmour
                ? _waypoints.FirstOrDefault(w => w.IsMerchantWaypoint
                    && (w.Label.StartsWith("Armor", StringComparison.OrdinalIgnoreCase)
                     || w.Label.StartsWith("Arms", StringComparison.OrdinalIgnoreCase)))
                : null;

            if (hasGreyWeapon)
            {
                string merchant = weaponMerchant != null ? $" {weaponMerchant.NpcName} has better ones!" : string.Empty;
                Whisper(player, $"Psst {player.Name}, your weapon is getting a bit old.{merchant}");
            }

            if (hasGreyArmour)
            {
                string merchant = armourMerchant != null ? $" {armourMerchant.NpcName} sells better armour!" : string.Empty;
                Whisper(player, $"Psst {player.Name}, some of your armour is outdated.{merchant}");
            }
        }

        // ─── dialogue ───────────────────────────────────────────────────────────

        private string GetPassByGreeting(GamePlayer player)
        {
            string[] lines =
            {
                $"Hey {player.Name}, welcome to Mag Mell! Need a quick tour?",
                $"Psst, {player.Name}, you look new here. I will show you the important spots!",
                $"Mag Mell is King Lamfhota's town, very safe and very lovely!",
                $"The road to the frontier starts here in Mag Mell, so make sure you are ready!",
                $"Hello {player.Name}! The healers here are the best in all of Hibernia.",
                $"Mag Mell means Plain of Joy in the old tongue. Fitting, is it not?",
                $"Need supplies? I know just who to talk to around here, {player.Name}!",
                $"Careful past town, {player.Name}, but here in Mag Mell, Lamfhota keeps us all safe.",
            };
            return lines[_rng.Next(lines.Length)];
        }

        private string GetCurrentWaypointInteractText(GamePlayer player)
        {
            if (_waypoints.Count == 0)
                return "Hi there! I'm just exploring Mag Mell!";

            TownWaypoint wp = _waypoints[_currentIndex];

            if (wp.TrainerNpc != null)
            {
                if (wp.TrainerNpc.CanTrain(player))
                {
                    SayTo(player, eChatLoc.CL_ChatWindow, $"{wp.NpcName} can train your class!");
                    if (!string.IsNullOrEmpty(wp.WorldbuildingLore))
                        SayTo(player, eChatLoc.CL_ChatWindow, wp.WorldbuildingLore);
                    return string.Empty;
                }
                return $"{wp.NpcName} is a trainer, but not for your class.";
            }

            if (!string.IsNullOrEmpty(wp.InteractText))
            {
                SayTo(player, eChatLoc.CL_ChatWindow, wp.InteractText);
                if (!string.IsNullOrEmpty(wp.WorldbuildingLore))
                    SayTo(player, eChatLoc.CL_ChatWindow, wp.WorldbuildingLore);
                return string.Empty;
            }
            return $"We're near {wp.Label} right now!";
        }

        // ─── NPC type priority for route ordering ───────────────────────────────
        // higher = visited earlier in sequential routes
        private static readonly Dictionary<Type, int> NPC_TYPE_PRIORITY = new()
        {
            { typeof(GameHealer),       100 },
            { typeof(GameStableMaster), 90  },
            { typeof(Enchanter),        85  },
            { typeof(Recharger),        80  },
            { typeof(Blacksmith),       75  },
            { typeof(GameMerchant),     70  },
            { typeof(GameTrainer),      60  },
        };

        // ─── dynamic waypoint discovery ─────────────────────────────────────────

        /// <summary>
        /// Scans NPCs within <see cref="SCAN_RADIUS"/> units, groups by type,
        /// and returns one waypoint per category ordered by priority.
        /// </summary>
        protected virtual List<TownWaypoint> BuildDefaultWaypoints()
        {
            var waypoints = new List<TownWaypoint>();

            var groups = GetNPCsInRadius(SCAN_RADIUS)
                .Cast<GameNPC>()
                .Where(n => n != this && n.IsAlive)
                .GroupBy(n => ResolveNpcCategory(n))
                .Where(g => g.Key != null)
                .OrderByDescending(g => NPC_TYPE_PRIORITY.GetValueOrDefault(g.Key!, 0));

            foreach (var group in groups)
            {
                // one representative per category
                GameNPC representative = group.First();
                TownWaypoint wp = CreateWaypointForNpc(representative, group.Key!, new Vector3(X, Y, Z));
                waypoints.Add(wp);

                log.Debug($"[MagMellTownGuideNPC] Waypoint added: {wp.Label} ({group.Key!.Name}) at {representative.X},{representative.Y},{representative.Z}");
            }

            if (waypoints.Count == 0)
                log.Warn($"[MagMellTownGuideNPC] No town NPCs found within {SCAN_RADIUS} units of {Name} at {X},{Y},{Z}.");

            return waypoints;
        }

        /// <summary>Returns the category type for an NPC, or null if it should be ignored.</summary>
        private static Type? ResolveNpcCategory(GameNPC npc)
        {
            // Check in priority order so subclasses are matched correctly.
            if (npc is GameHealer)       return typeof(GameHealer);
            if (npc is GameStableMaster) return typeof(GameStableMaster);
            if (npc is Enchanter)        return typeof(Enchanter);
            if (npc is Recharger)        return typeof(Recharger);
            if (npc is Blacksmith)      return typeof(Blacksmith);
            if (npc is GameMerchant)     return typeof(GameMerchant);
            if (npc is GameTrainer)      return typeof(GameTrainer);
            return null;
        }

        private static TownWaypoint CreateWaypointForNpc(GameNPC npc, Type category, Vector3 guidePos)
        {
            // stop 90 units in front of the target NPC (on the side facing the guide's spawn)
            Vector3 npcPos    = new Vector3(npc.X, npc.Y, npc.Z);
            Vector3 dir       = guidePos - npcPos;
            float   len       = dir.Length();
            Vector3 stopPos   = len > 0.1f
                ? npcPos + Vector3.Normalize(dir) * 60f
                : npcPos;   // fallback: same spot if guide spawned on top of NPC

            return category.Name switch
            {
                nameof(GameHealer) => new TownWaypoint
                {
                    Label           = $"Healer, {npc.Name}",
                    NpcName         = npc.Name,
                    Position        = stopPos,
                    IsImportant     = true,
                    ArrivalShout    = $"Here is {npc.Name}, they will patch you up, no questions asked!",
                    InteractText    = $"{npc.Name} has tended the wounded of Mag Mell for as long as anyone can remember.",
                    WorldbuildingLore = PickRandom(
                        "Lamfhota's law: no one dies in Mag Mell from a wound that could be mended.",
                        $"{npc.Name} once fixed my scraped knee before I could even cry. Save the tears for the frontier, they said.",
                        "The healers here never ask your allegiance. That is the old law of Mag Mell.",
                        "Danu is said to bless every healer born in Hibernia with warmth in their hands.",
                        $"Even soldiers from rival realms have been healed by {npc.Name}. That says everything."
                    ),
                },
                nameof(GameStableMaster) => new TownWaypoint
                {
                    Label           = $"Stablemaster, {npc.Name}",
                    NpcName         = npc.Name,
                    Position        = stopPos,
                    IsImportant     = true,
                    ArrivalShout    = $"That is {npc.Name}, grab a horse here and you will reach any town before nightfall!",
                    InteractText    = $"{npc.Name} knows every road in Hibernia and keeps the finest mounts in Mag Mell.",
                    WorldbuildingLore = PickRandom(
                        $"King Lamfhota gifted the first breeding pair to {npc.Name}'s stable when Mag Mell was founded.",
                        "Not a single horse has been lost on the stable routes in seven years, because outriders watch every road.",
                        $"Even King Lamfhota uses {npc.Name}'s stable when he rides to inspect the frontier.",
                        $"{npc.Name} always says: trust the horse, it knows the road better than you do."
                    ),
                },
                nameof(Enchanter) => new TownWaypoint
                {
                    Label           = $"Enchanter, {npc.Name}",
                    NpcName         = npc.Name,
                    Position        = stopPos,
                    IsImportant     = false,
                    ArrivalShout    = $"That is {npc.Name}, hand them your gear and they will weave real Otherworld magic into it!",
                    InteractText    = $"{npc.Name} imbues equipment with enchantments drawn from the Otherworld.",
                    WorldbuildingLore = PickRandom(
                        $"{npc.Name} always says: rushing magic is how you lose a finger.",
                        $"They say {npc.Name} trained under the Arch-Enchanter of Tir na nOg before settling here.",
                        $"King Lamfhota's own sword was enchanted right here by {npc.Name}."
                    ),
                },
                nameof(Recharger) => new TownWaypoint
                {
                    Label           = $"Recharger, {npc.Name}",
                    NpcName         = npc.Name,
                    Position        = stopPos,
                    IsImportant     = false,
                    ArrivalShout    = $"Weapon run dry? {npc.Name} can recharge it, and the prices are very fair!",
                    InteractText    = $"{npc.Name} restores charges to weapons and armor. Hand them the item and they will do the rest.",
                    WorldbuildingLore = PickRandom(
                        $"{npc.Name} learned from a wandering Sidhe smith who passed through Mag Mell years ago.",
                        $"{npc.Name} always says: I am not cheap, I am cheaper than dying.",
                        "King Lamfhota said: a warrior without charges is a warrior half-armed."
                    ),
                },
                nameof(Blacksmith) => new TownWaypoint
                {
                    Label           = $"Smith, {npc.Name}",
                    NpcName         = npc.Name,
                    Position        = stopPos,
                    IsImportant     = false,
                    ArrivalShout    = $"That is {npc.Name}, the smith! Bring your broken gear and they will fix it up.",
                    InteractText    = $"{npc.Name} can repair damaged weapons and armour.",
                    WorldbuildingLore = PickRandom(
                        $"{npc.Name} learned the craft from their father, who learned it from theirs. The forge here never goes cold.",
                        $"They say {npc.Name} can tell by the sound of a strike whether metal is good or bad.",
                        "Lamfhota once said a smith is worth ten soldiers, because they keep the ten soldiers fighting."
                    ),
                },
                nameof(GameMerchant) => BuildMerchantWaypoint((GameMerchant)npc, stopPos),
                nameof(GameTrainer) => new TownWaypoint
                {
                    Label           = $"Trainer, {npc.Name}",
                    NpcName         = npc.Name,
                    Position        = stopPos,
                    IsImportant     = true,
                    TrainerNpc      = (GameTrainer)npc,
                    ArrivalShout    = $"That is {npc.Name}, a trainer who has shaped many heroes that passed through Mag Mell!",
                    InteractText    = $"{npc.Name} can help you grow stronger, whatever your path.",
                    WorldbuildingLore = PickRandom(
                        $"Lamfhota invited {npc.Name} personally. He says a town without trainers just sends people to die.",
                        $"{npc.Name} always says: sweat here so you do not bleed out there.",
                        $"Even one session with {npc.Name} can unlock skills that take years to find on your own."
                    ),
                },
                _ => new TownWaypoint
                {
                    Label    = npc.Name,
                    NpcName  = npc.Name,
                    Position        = stopPos,
                },
            };
        }

        // ─── merchant wares analysis ─────────────────────────────────────────────

        private static TownWaypoint BuildMerchantWaypoint(GameMerchant merchant, Vector3 stopPos)
        {
            MerchantWareSummary summary = AnalyseMerchantWares(merchant);

            string label        = $"{summary.SpecialtyLabel} Merchant, {merchant.Name}";
            string arrivalShout = BuildMerchantArrivalShout(merchant.Name, summary);
            string interactText = BuildMerchantInteractText(merchant.Name, summary);

            return new TownWaypoint
            {
                Label        = label,
                NpcName      = merchant.Name,
                Position     = stopPos,
                IsImportant  = true,
                IsMerchantWaypoint = true,
                ArrivalShout = arrivalShout,
                InteractText = interactText,
                WorldbuildingLore = PickRandom(
                    $"{merchant.Name} has supplied adventurers here for years, every coin goes back into stocking the shelves.",
                    $"They say {merchant.Name} once turned down a fortune from an Albion spy who wanted to buy out the entire stock.",
                    $"King Lamfhota himself stocks the frontier garrisons from merchants like {merchant.Name}.",
                    $"{merchant.Name} travels twice a year to restock, the roads are long, but the prices stay fair."
                ),
            };
        }

        /// <summary>
        /// Reads the merchant's TradeItems list and summarises what category / sub-types they sell.
        /// </summary>
        private static MerchantWareSummary AnalyseMerchantWares(GameMerchant merchant)
        {
            var summary = new MerchantWareSummary();

            if (merchant.TradeItems == null)
                return summary;

            List<DbItemTemplate> items = merchant.TradeItems.GetAllItems();
            if (items == null || items.Count == 0)
                return summary;

            // Count items per eObjectType
            var typeCounts = items
                .GroupBy(i => (eObjectType)i.Object_Type)
                .ToDictionary(g => g.Key, g => g.Count());

            // ── shields ──────────────────────────────────────────────────────────
            if (typeCounts.ContainsKey(eObjectType.Shield))
            {
                var shieldSizes = items
                    .Where(i => (eObjectType)i.Object_Type == eObjectType.Shield)
                    .Select(i => i.Type_Damage)
                    .Distinct()
                    .OrderBy(s => s)
                    .ToList();
                summary.ShieldSizes = shieldSizes;
            }

            // ── weapons ──────────────────────────────────────────────────────────
            var weaponTypes = typeCounts.Keys
                .Where(t => t >= eObjectType._FirstWeapon && t <= eObjectType._LastWeapon)
                .ToList();
            summary.WeaponTypes = weaponTypes;

            // ── armour ───────────────────────────────────────────────────────────
            var armourTypes = typeCounts.Keys
                .Where(t => t >= eObjectType._FirstArmor && t <= eObjectType._LastArmor)
                .ToList();
            summary.ArmourTypes = armourTypes;

            // ── misc ─────────────────────────────────────────────────────────────
            if (typeCounts.ContainsKey(eObjectType.Magical))   summary.HasJewellery = true;
            if (typeCounts.ContainsKey(eObjectType.Arrow)
             || typeCounts.ContainsKey(eObjectType.Bolt))       summary.HasAmmo      = true;
            if (typeCounts.ContainsKey(eObjectType.Poison))     summary.HasPoisons   = true;
            if (typeCounts.ContainsKey(eObjectType.Instrument)) summary.HasInstruments = true;
            if (typeCounts.ContainsKey(eObjectType.AlchemyTincture)
             || typeCounts.ContainsKey(eObjectType.SpellcraftGem)
             || items.Any(i => i.Object_Type == (int)eObjectType.GenericItem
                            && (i.Name.IndexOf("bar", StringComparison.OrdinalIgnoreCase) >= 0
                             || i.Name.IndexOf("leather", StringComparison.OrdinalIgnoreCase) >= 0
                             || i.Name.IndexOf("cloth", StringComparison.OrdinalIgnoreCase) >= 0
                             || i.Name.IndexOf("wood", StringComparison.OrdinalIgnoreCase) >= 0
                             || i.Name.IndexOf("ore", StringComparison.OrdinalIgnoreCase) >= 0)))
                summary.HasCraftingMaterials = true;

            // Derive a specialty label (most prominent category)
            summary.SpecialtyLabel = DeriveSpecialtyLabel(summary, typeCounts);

            return summary;
        }

        private static string DeriveSpecialtyLabel(MerchantWareSummary s, Dictionary<eObjectType, int> counts)
        {
            // Pick the category with the most items
            if (s.ShieldSizes.Count > 0 && s.WeaponTypes.Count == 0 && s.ArmourTypes.Count == 0)
                return "Shield";
            if (s.ArmourTypes.Count > 0 && s.WeaponTypes.Count == 0)
                return "Armor";
            if (s.WeaponTypes.Count > 0 && s.ArmourTypes.Count == 0 && s.ShieldSizes.Count == 0)
                return "Weapon";
            if (s.WeaponTypes.Count > 0 || s.ArmourTypes.Count > 0 || s.ShieldSizes.Count > 0)
                return "Arms & Armor";
            if (s.HasJewellery)
                return "Jewellery";
            if (s.HasAmmo)
                return "Fletcher";
            if (s.HasPoisons)
                return "Poison";
            if (s.HasInstruments)
                return "Instrument";
            if (s.HasCraftingMaterials)
                return "Crafting Supplies";
            return "General";
        }

        private static string BuildMerchantArrivalShout(string name, MerchantWareSummary s)
        {
            if (s.ShieldSizes.Count > 0 && s.WeaponTypes.Count == 0)
            {
                string sizes = FormatShieldSizes(s.ShieldSizes);
                return $"Here's {name}! They sell {sizes} shields, {name} always says a good shield is worth two swords!";
            }
            if (s.WeaponTypes.Count > 0 && s.ArmourTypes.Count == 0)
            {
                string weapons = FormatWeaponTypes(s.WeaponTypes);
                return $"Here's {name}! They carry {weapons}, handpicked from the finest smiths in Hibernia!";
            }
            if (s.ArmourTypes.Count > 0 && s.WeaponTypes.Count == 0)
            {
                string armour = FormatArmourTypes(s.ArmourTypes);
                return $"Here's {name}, the armor merchant! {armour} armor that can take a beating and keep you standing!";
            }
            if (s.WeaponTypes.Count > 0 || s.ArmourTypes.Count > 0 || s.ShieldSizes.Count > 0)
                return $"Here's {name}! Weapons, shields and armor, {name} stocks everything a warrior could need before heading to the frontier!";
            if (s.HasJewellery)
                return $"Here's {name}, the jeweller! Magical trinkets and enchanted accessories, {name} sources them from across the Otherworld!";
            if (s.HasAmmo)
                return $"Here's {name}, the fletcher! Arrows and bolts, perfectly balanced. Scouts and hunters swear by {name}'s stock!";
            if (s.HasPoisons)
                return $"Here's {name}! They sell poisons, very useful for scouts and rogues. {name} keeps the recipes locked up tight!";
            if (s.HasCraftingMaterials)
                return $"Here's {name}, the crafting supplier! Cloth, leather, metal, wood, and ore. {name} has everything you need to make your own gear!";
            return $"Here's {name}! They have a wide range of supplies, worth a look before you head out!";
        }

        private static string BuildMerchantInteractText(string name, MerchantWareSummary s)
        {
            var sb = new StringBuilder();
            sb.Append($"{name} stocks");

            var parts = new List<string>();

            if (s.ShieldSizes.Count > 0)
                parts.Add($"{FormatShieldSizes(s.ShieldSizes)} shields");

            if (s.WeaponTypes.Count > 0)
                parts.Add(FormatWeaponTypes(s.WeaponTypes));

            if (s.ArmourTypes.Count > 0)
                parts.Add($"{FormatArmourTypes(s.ArmourTypes)} armor");

            if (s.HasJewellery)   parts.Add("magical jewellery");
            if (s.HasAmmo)        parts.Add("arrows and bolts");
            if (s.HasPoisons)     parts.Add("poisons");
            if (s.HasInstruments) parts.Add("instruments");
            if (s.HasCraftingMaterials) parts.Add("crafting materials");

            if (parts.Count == 0)
            {
                sb.Append(" a variety of goods.");
            }
            else
            {
                sb.Append(' ');
                sb.Append(string.Join(", ", parts.Take(parts.Count - 1)));
                if (parts.Count > 1) sb.Append(" and ");
                sb.Append(parts.Last());
                sb.Append('.');
            }

            return sb.ToString();
        }

        // ── formatting helpers ──────────────────────────────────────────────────

        private static string FormatShieldSizes(List<int> sizes)
        {
            var names = sizes.Select(s => s switch
            {
                ShieldLevel.Small  => "small",
                ShieldLevel.Medium => "medium",
                ShieldLevel.Large  => "large",
                _                  => $"size-{s}"
            }).ToList();
            return JoinList(names);
        }

        private static string FormatWeaponTypes(List<eObjectType> types)
        {
            var names = types.Select(t => t switch
            {
                eObjectType.TwoHandedWeapon  => "two-handed swords",
                eObjectType.SlashingWeapon   => "slashing weapons",
                eObjectType.CrushingWeapon   => "crushing weapons",
                eObjectType.ThrustWeapon     => "thrust weapons",
                eObjectType.PolearmWeapon    => "polearms",
                eObjectType.Staff            => "staves",
                eObjectType.Longbow          => "longbows",
                eObjectType.Crossbow         => "crossbows",
                eObjectType.Sword            => "swords",
                eObjectType.Hammer           => "hammers",
                eObjectType.Axe              => "axes",
                eObjectType.Spear            => "spears",
                eObjectType.CompositeBow     => "composite bows",
                eObjectType.LeftAxe          => "left-hand axes",
                eObjectType.Blades           => "blades",
                eObjectType.Blunt            => "blunt weapons",
                eObjectType.Piercing         => "piercing weapons",
                eObjectType.LargeWeapons     => "large weapons",
                eObjectType.CelticSpear      => "Celtic spears",
                eObjectType.RecurveBow       => "recurve bows",
                eObjectType.Scythe           => "scythes",
                eObjectType.HandToHand       => "hand-to-hand weapons",
                eObjectType.FistWraps        => "fist wraps",
                eObjectType.MaulerStaff      => "mauler staves",
                _                            => t.ToString().ToLower()
            }).ToList();
            return JoinList(names);
        }

        private static string FormatArmourTypes(List<eObjectType> types)
        {
            var names = types.Select(t => t switch
            {
                eObjectType.Cloth      => "cloth",
                eObjectType.Leather    => "leather",
                eObjectType.Studded    => "studded leather",
                eObjectType.Chain      => "chain",
                eObjectType.Plate      => "plate",
                eObjectType.Reinforced => "reinforced",
                eObjectType.Scale      => "scale",
                _                      => t.ToString().ToLower()
            }).ToList();
            return JoinList(names);
        }

        private static string JoinList(List<string> items)
        {
            if (items.Count == 0) return string.Empty;
            if (items.Count == 1) return items[0];
            return string.Join(", ", items.Take(items.Count - 1)) + " and " + items.Last();
        }

        /// <summary>Intermediate result of merchant wares analysis.</summary>
        private class MerchantWareSummary        {
            public string             SpecialtyLabel       { get; set; } = "General";
            public List<int>          ShieldSizes          { get; set; } = new();
            public List<eObjectType>  WeaponTypes          { get; set; } = new();
            public List<eObjectType>  ArmourTypes          { get; set; } = new();
            public bool               HasJewellery         { get; set; }
            public bool               HasAmmo              { get; set; }
            public bool               HasPoisons           { get; set; }
            public bool               HasInstruments       { get; set; }
            public bool               HasCraftingMaterials { get; set; }
        }

        // ─── inner types ────────────────────────────────────────────────────────

        /// <summary>A single stop on the guide's route.</summary>
        public class TownWaypoint
        {
            /// <summary>Human-readable label used in dialogue.</summary>
            public string Label { get; set; } = string.Empty;

            /// <summary>Name of the NPC at this stop. Guide faces it on arrival. Must match exactly.</summary>
            public string NpcName { get; set; } = string.Empty;

            /// <summary>World position to walk towards.</summary>
            public Vector3 Position { get; set; }

            /// <summary>Extends the pause time at this stop.</summary>
            public bool IsImportant { get; set; }

            /// <summary>Said to nearby players on arrival.</summary>
            public string ArrivalShout { get; set; } = string.Empty;

            /// <summary>Said when a player directly interacts with the guide at this waypoint.</summary>
            public string InteractText { get; set; } = string.Empty;

            /// <summary>Extra lore line sent after InteractText.</summary>
            public string WorldbuildingLore { get; set; } = string.Empty;

            /// <summary>Marks merchant waypoints whose dialogue is periodically refreshed.</summary>
            public bool IsMerchantWaypoint { get; set; }

            /// <summary>Set for trainer waypoints so CanTrain can be checked per player.</summary>
            public GameTrainer? TrainerNpc { get; set; }
        }
    }

    /// <summary>
    /// Brain for MagMellTownGuideNPC. Replaces the IDLE state so the FSM
    /// never issues a return-to-spawn while the guide is roaming.
    /// </summary>
    public class TownGuideBrain : DOL.AI.Brain.StandardMobBrain
    {
        public TownGuideBrain() : base()
        {
            FSM.Add(new TownGuideState_IDLE(this));
        }

        private class TownGuideState_IDLE : StandardMobState_IDLE
        {
            public TownGuideState_IDLE(TownGuideBrain brain) : base(brain) { }

            public override void Think()
            {
                // intentionally empty, the NPC's ECSGameTimer drives all movement
            }
        }
    }
}
