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
    /// Roaming town guide for Cotswold. Scans nearby NPCs on first tick,
    /// builds waypoints by type, then walks between them using random route schemas.
    /// Spawn with: /mob create Blackthorn.GS.CotswoldTownGuideNPC
    /// </summary>
    public class CotswoldTownGuideNPC : GameNPC
    {
        // movement / timing
        private const short WALK_SPEED         = 150;
        private const int   ARRIVAL_DISTANCE   = 80;
        private const int   SCAN_RADIUS        = 5000;
        private const int   THINK_INTERVAL_MS  = 500;
        private const int   MIN_PAUSE_MS       = 20_000;
        private const int   MAX_PAUSE_MS       = 30_000;
        private const int   MAX_PAUSE_TOTAL_MS = 35_000;
        private const int   INTERACT_RANGE          = 350;
        private const int   FOLLOW_RANGE            = 750;  // INTERACT_RANGE + 400, players actively following
        private const int   DOOR_OPEN_RANGE         = 200;
        private const int   WARES_REFRESH_MS        = 5 * 60 * 1000;
        private const long  INTERACT_REMEMBER_MS    = 30 * 60 * 1000L; // remember interacted players for 30 min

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

        // tracks players who have interacted with the guide (name → expiry tick)
        private readonly Dictionary<string, long> _interactedPlayers = new();

        // static RNG for waypoint factory methods called at load time
        private static readonly Random _staticRng = new();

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

        public CotswoldTownGuideNPC() : base() { }

        public override bool AddToWorld()
        {
            Flags |= eFlags.PEACE;

            // custom brain skips the default return-to-spawn logic
            if (Brain is not CotswoldTownGuideBrain)
                SetOwnBrain(new CotswoldTownGuideBrain());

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

            // remember this player so we can send private arrival messages
            _interactedPlayers[player.Name] = GameLoop.GameLoopTime + INTERACT_REMEMBER_MS;

            var sb = new StringBuilder();

            // location info
            string locationInfo = GetCurrentWaypointInteractText(player);
            if (!string.IsNullOrEmpty(locationInfo))
                sb.AppendLine(locationInfo);

            // unspent spec points → motivation for advanced players only
            // base class players already receive their hint from GetCurrentWaypointInteractText
            bool playerIsAdvanced = player.CharacterClass.HasAdvancedFromBaseClass();
            int freeSpecPoints = player.SkillSpecialtyPoints;
            if (playerIsAdvanced && freeSpecPoints > 0)
            {
                sb.AppendLine();
                sb.AppendLine(PickRandom(
                    "Keep training and growing stronger. Your realm needs you at the frontiers.",
                    "Every skill you master brings you one step closer to being a true defender of Albion.",
                    "The frontier is waiting for "+player.CharacterClass.Name+"s like you. Train well and make Albion proud.",
                    "Cotswold is just the beginning. Train hard and one day the frontier will know your name.",
                    "Skill points do not spend themselves. Find a trainer and put them to use before you head out."
                ));
            }

            // gear tip
            string? gearTip = BuildGearTip(player);
            if (!string.IsNullOrEmpty(gearTip))
            {
                sb.AppendLine();
                sb.AppendLine(gearTip);
            }

            string popup = sb.ToString().Trim();
            if (!string.IsNullOrEmpty(popup))
                SayTo(player, eChatLoc.CL_PopupWindow, popup);

            return true;
        }

        public override eQuestIndicator GetQuestIndicator(GamePlayer player) =>
            eQuestIndicator.Lesson;

        private sealed class DyeMerchant { }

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
                    log.Debug($"[CotswoldTownGuideNPC] Refreshed wares for {updated} merchant waypoint(s).");
            }
            catch (Exception ex)
            {
                log.Error($"[CotswoldTownGuideNPC] WaresRefreshCallback error: {ex.Message}", ex);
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
                                log.Debug($"[CotswoldTownGuideNPC] Stuck at waypoint {_currentIndex} (retry {_stuckRetryCount}/{STUCK_SKIP_THRESHOLD})");

                                if (_stuckRetryCount >= STUCK_SKIP_THRESHOLD)
                                {
                                    // too stuck, skip to next waypoint
                                    log.Warn($"[CotswoldTownGuideNPC] Skipping unreachable waypoint {_currentIndex} ({_waypoints[_currentIndex].Label})");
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
                log.Error($"[CotswoldTownGuideNPC] ThinkCallback error: {ex.Message}", ex);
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

            NotifyInteractedPlayers(wp);

            int pause = _rng.Next(MIN_PAUSE_MS, MAX_PAUSE_MS + 1);
            if (wp.IsImportant) pause += _rng.Next(3_000, 8_000);
            pause = Math.Min(pause, MAX_PAUSE_TOTAL_MS);

            _pauseUntil = GameLoop.GameLoopTime + pause;
            _isPaused   = true;
        }

        private static readonly HashSet<eCharacterClass> InstrumentClass = new()
        {
            eCharacterClass.Minstrel
        };

        private bool ShouldSkipWaypoint(TownWaypoint wp)
        {
            if (!wp.Label.StartsWith("Instrument"))
                return false;

            var followers = GetPlayersInRadius(FOLLOW_RANGE)
                .Where(p => _interactedPlayers.ContainsKey(p.Name))
                .ToList();

            if (followers.Count == 0) return false;

            return followers.All(p => !InstrumentClass.Contains((eCharacterClass)p.CharacterClass.ID));
        }
        private void AdvanceRoute()
        {
            if (_waypoints.Count == 0) return;

            _isWalkingToWaypoint = false;
            _stuckRetryCount     = 0;
            _routeStep++;

            if (_routeOrder.Length == 0 || _routeStep >= _routeOrder.Length)
            {
                SendTourCompletedToFollowers();
                PickNewSchema();
                return;
            }

            int next = _routeOrder[_routeStep];
            if (next < 0 || next >= _waypoints.Count)
            {
                SendTourCompletedToFollowers();
                PickNewSchema();
                return;
            }

            _currentIndex = next;

            if (ShouldSkipWaypoint(_waypoints[_currentIndex]))
            {
                AdvanceRoute();
                return;
            }

            WalkToCurrentWaypoint();
        }

        private void SendTourCompletedToFollowers()
        {
            if (_interactedPlayers.Count == 0) return;

            var followers = GetPlayersInRadius(FOLLOW_RANGE)
                .Where(p => _interactedPlayers.ContainsKey(p.Name))
                .ToList();

            if (followers.Count == 0) return;

            string msg = PickRandom(
                "That is the last stop on my route through Cotswold. I hope it was useful. If you need another look around, just talk to me again.",
                "We have made it through the whole town. That is everything worth knowing in Cotswold for now. Feel free to speak with me again whenever you need a hand.",
                "That wraps up the tour. Cotswold is small but it has what you need. If anything was unclear or you want to see something again, I am always walking around.",
                "End of the line for this round. You know where to find the important spots now. Come talk to me again if you need a refresh or head to the next town for more."
            );

            foreach (GamePlayer player in followers)
            {
                player.Out.SendMessage(msg, eChatType.CT_Say, eChatLoc.CL_ChatWindow);
                _interactedPlayers.Remove(player.Name);
            }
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

        private void PlayIdleEmote()
        {
            Heading = (ushort)((Heading + _rng.Next(-64, 65) + 4096) % 4096);
        }

        /// <summary>
        /// Sends a private arrival message to players who interacted with the guide
        /// and are still close enough to be considered following (within FOLLOW_RANGE).
        /// Players who have fallen too far behind are removed from the list.
        /// </summary>
        private void NotifyInteractedPlayers(TownWaypoint wp)
        {
            if (_interactedPlayers.Count == 0) return;

            long now = GameLoop.GameLoopTime;

            // prune expired entries
            var expired = _interactedPlayers
                .Where(kv => now >= kv.Value)
                .Select(kv => kv.Key)
                .ToList();
            foreach (string key in expired)
                _interactedPlayers.Remove(key);

            if (_interactedPlayers.Count == 0) return;

            // collect players in follow range who have interacted
            var followingPlayers = GetPlayersInRadius(FOLLOW_RANGE)
                .Where(p => _interactedPlayers.ContainsKey(p.Name))
                .ToList();

            // remove interacted players who are no longer in follow range
            var notFollowing = _interactedPlayers.Keys
                .Where(name => !followingPlayers.Any(p => p.Name == name))
                .ToList();
            foreach (string name in notFollowing)
                _interactedPlayers.Remove(name);

            if (followingPlayers.Count == 0) return;

            string arrivalMsg = BuildArrivalMessageForWaypoint(wp);
            string? loreLine = _rng.Next(0, 8) == 0 ? PickLoreLine() : null;

            foreach (GamePlayer player in followingPlayers)
            {
                if (!string.IsNullOrEmpty(arrivalMsg))
                    player.Out.SendMessage(arrivalMsg, eChatType.CT_Say, eChatLoc.CL_ChatWindow);

                if (!string.IsNullOrEmpty(loreLine))
                    player.Out.SendMessage(loreLine, eChatType.CT_Say, eChatLoc.CL_PopupWindow);
            }
        }

        private string BuildArrivalMessageForWaypoint(TownWaypoint wp)
        {
            if (wp.TrainerNpc != null)
                return PickRandom(
                    $"We have reached {wp.NpcName}. Talk to them and they will help you grow stronger. Do not wait too long.",
                    $"Here we are at {wp.NpcName}. A good trainer is worth more than any piece of gear. Take your time.",
                    $"This is {wp.NpcName}. If you have skill points to spend, now is the moment to do it."
                );

            if (wp.IsMerchantWaypoint)
                return PickRandom(
                    $"We are at {wp.NpcName} now. Take a look at what they carry, you might find something worth picking up.",
                    $"Here is {wp.NpcName}. Merchants in Cotswold stock decent gear for the price. Worth a browse.",
                    $"{wp.NpcName} is right here. If your equipment is getting old, this is a good place to fix that."
                );

            string npcName = wp.NpcName;
            if (string.IsNullOrEmpty(npcName)) return string.Empty;

            if (wp.Label.StartsWith("Healer"))
                return PickRandom(
                    $"We have reached {npcName}. If you took any damage on the way here, now is the time to get it sorted.",
                    $"This is {npcName}. Healers in Cotswold do not ask questions, they just patch you up and send you on your way."
                );

            if (wp.Label.StartsWith("Stable"))
                return PickRandom(
                    $"Here are the stables. {npcName} can put you on a horse to almost any town in Albion. Beats walking.",
                    $"We are at the stables now. Talk to {npcName} if you need to get somewhere fast. They know every road."
                );

            if (wp.Label.StartsWith("Smith"))
                return PickRandom(
                    $"This is {npcName} the smith. Bring broken gear here and they will have it sorted before you know it.",
                    $"We have arrived at the smithy. {npcName} keeps the forge running all day. Good person to know."
                );

            if (wp.Label.StartsWith("Enchanter"))
                return PickRandom(
                    $"Here is {npcName}. Enchanters do not just make things glow, they pull real power from the Otherworld.",
                    $"We are near {npcName} now. If you want to get more out of your equipment, have a word with them."
                );

            if (wp.Label.StartsWith("Recharger"))
                return PickRandom(
                    $"This is {npcName}. If your weapons have charges, keep them topped up. Running dry at the wrong moment is not fun.",
                    $"We have reached {npcName}. Charged weapons can turn a fight quickly. Worth keeping them ready."
                );

            if (wp.Label.StartsWith("Dyer"))
                return PickRandom(
                    $"Here is {npcName}. Dye merchants can make your gear look however you want. A bit of style never hurt anyone.",
                    $"We are at {npcName} the dyer. If you want to change the look of your armour, they can help."
                );

            return $"We have arrived at {npcName}.";
        }

        private string PickLoreLine() => PickRandom(
            "Cotswold is a village of courage and honor, built upon the traditions of Albion. Welcome to the realm of knights, where heroes are made.",
            "King Constantine has guided Albion through many trials. His wisdom and dedication inspire all who serve the realm.",
            "Camelot, the heart of Albion, stands as a symbol of unity and strength. Its halls have witnessed the rise of countless heroes.",
            "The frontiers of Albion call to those who seek adventure and glory. Train well, and your name may one day be remembered across the realm.",
            "Every skill you master brings you closer to becoming a true defender of Albion. The realm needs brave souls like you.",
            "King Constantine once said that a kingdom is only as strong as the people who protect and serve it. He understood the value of every citizen.",
            "The spirit of Albion lives on through its knights, craftsmen, and adventurers. Let courage and honor guide your path.",
            "If you ever stand before King Constantine, remember your manners. A true knight shows respect before speaking.",
            "Cotswold may be humble, but every great journey begins somewhere. Many heroes have taken their first steps here.",
            "The roads beyond Cotswold lead toward danger and glory. Make sure your training is complete before you venture too far.",
            "The legends of Albion are filled with tales of valor and sacrifice. May your own story become one worth telling."
        );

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

        // ─── dialogue ───────────────────────────────────────────────────────────

        /// <summary>
        /// Returns a gear-upgrade tip for the player if any equipped weapon or armour
        /// is blue con or worse. Returns null when gear is fine.
        /// </summary>
        private string? BuildGearTip(GamePlayer player)
        {
            eInventorySlot[] slots =
            {
                eInventorySlot.RightHandWeapon, eInventorySlot.LeftHandWeapon,
                eInventorySlot.TwoHandWeapon,   eInventorySlot.DistanceWeapon,
                eInventorySlot.HeadArmor,       eInventorySlot.TorsoArmor,
                eInventorySlot.LegsArmor,       eInventorySlot.ArmsArmor,
                eInventorySlot.HandsArmor,      eInventorySlot.FeetArmor,
            };

            bool weakWeapon = false;
            bool weakArmour = false;

            foreach (eInventorySlot slot in slots)
            {
                DbInventoryItem item = player.Inventory.GetItem(slot);
                if (item == null) continue;

                ConColor con = ItemConLevelGrid.GetConColor(ItemConLevelGrid.GetConLevel(player.Level, item.Level));
                if (con > ConColor.Blue) continue;   // yellow or better – fine

                bool isWeapon = (eObjectType)item.Object_Type >= eObjectType._FirstWeapon
                             && (eObjectType)item.Object_Type <= eObjectType._LastWeapon;
                bool isArmour = (eObjectType)item.Object_Type >= eObjectType._FirstArmor
                             && (eObjectType)item.Object_Type <= eObjectType._LastArmor;

                if (isWeapon) weakWeapon = true;
                if (isArmour) weakArmour = true;
            }

            if (!weakWeapon && !weakArmour) return null;

            TownWaypoint? weaponMerchant = weakWeapon
                ? _waypoints.FirstOrDefault(w => w.IsMerchantWaypoint
                    && (w.Label.StartsWith("Weapon", StringComparison.OrdinalIgnoreCase)
                     || w.Label.StartsWith("Arms", StringComparison.OrdinalIgnoreCase)))
                : null;

            TownWaypoint? armourMerchant = weakArmour
                ? _waypoints.FirstOrDefault(w => w.IsMerchantWaypoint
                    && (w.Label.StartsWith("Armor", StringComparison.OrdinalIgnoreCase)
                     || w.Label.StartsWith("Arms", StringComparison.OrdinalIgnoreCase)))
                : null;

            var parts = new List<string>();

            if (weakWeapon)
            {
                string hint = weaponMerchant != null
                    ? $"Your weapon is not doing you any favours. {weaponMerchant.NpcName} carries better ones, worth a look."
                    : "Your weapon is getting old. Keep an eye out for a weapon merchant while you are in town.";
                parts.Add(hint);
            }

            if (weakArmour)
            {
                string hint = armourMerchant != null
                    ? $"Some of your armour is past its best. {armourMerchant.NpcName} has upgrades that would suit you better."
                    : "Some of your armour is outdated. A good merchant in town should be able to sort you out.";
                parts.Add(hint);
            }

            return string.Join("\n", parts);
        }

        private string GetCurrentWaypointInteractText(GamePlayer player)
        {
            if (_waypoints.Count == 0)
                return "I am exploring Cotswold still. Come find me again in a moment and I will show you around.";

            bool isBaseClass = !player.CharacterClass.HasAdvancedFromBaseClass();

            // base class players get the Camelot City hint regardless of where the guide is standing
            if (isBaseClass)
            {
                if (player.Level >= 5)
                    return PickRandom(
                        $"You have reached the level to choose your path, {player.Name}. The advanced trainers are waiting for you in Camelot City. Do not put it off.",
                        $"Your base class has taken you this far, {player.Name}, but the real journey starts when you advance. Head to Camelot City and speak with a master trainer when you are ready.",
                        $"Camelot City is where you need to go next, {player.Name}. The advanced masters there will set you on your true path. You are ready."
                    );
                else
                    return PickRandom(
                        $"Keep at it, {player.Name}. Once you reach level 5 you can choose your advanced class. That is when things get interesting.",
                        $"You are on your way, {player.Name}. A few more levels and the advanced trainers will have something to offer you. Train and stay alive until then.",
                        $"Cotswold is a fine place to grow stronger, {player.Name}. Reach level 5 and your real class awaits you."
                    );
            }

            TownWaypoint wp = _waypoints[_currentIndex];

            // skip trainer text for advanced players who happen to be at a trainer wp
            if (wp.TrainerNpc != null)
            {
                if (wp.Label.StartsWith("Trainer"))
                {
                    GameTrainer match = GetNPCsInRadius(300)
                        .OfType<GameTrainer>()
                        .FirstOrDefault(t => t.CanTrain(player) &&
                                             t.TrainedClass == (eCharacterClass)player.CharacterClass.ID);

                    if (match != null)
                        return PickRandom(
                            $"I am near {wp.NpcName} right now. They can help you put those skill points to work.",
                            $"We are at {wp.NpcName}. Worth talking to them if you have anything left to train."
                        );
                }
            }

            if (!string.IsNullOrEmpty(wp.InteractText))
                return wp.InteractText;

            return $"I am near {wp.Label} right now.";
        }

        // ─── NPC type priority for route ordering ───────────────────────────────
        // higher = visited earlier in sequential routes
        private static readonly Dictionary<Type, int> NPC_TYPE_PRIORITY = new()
        {
            { typeof(GameHealer),       100 },
            { typeof(GameStableMaster), 90  },
            { typeof(GameMerchant),     80  },
            { typeof(Blacksmith),       70  },
            { typeof(DyeMerchant),      66  },
            { typeof(Recharger),        64  },
            { typeof(Enchanter),        62  },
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
            .GroupBy(n =>
            {
                Type? category = ResolveNpcCategory(n);

                // each trainer gets its own waypoint
                if (n is GameTrainer)
                    return $"Trainer:Hub";

                // each merchant specialty gets its own waypoint
                if (n is GameMerchant merchant)
                {
                    MerchantWareSummary summary =
                        AnalyseMerchantWares(merchant);

                    return $"Merchant:{summary.SpecialtyLabel}";
                }

                return category?.FullName;
            })
            .Where(g => g.Key != null)
            .OrderByDescending(g =>
            {
                GameNPC first = g.First();
                Type? type = ResolveNpcCategory(first);

                return type != null
                    ? NPC_TYPE_PRIORITY.GetValueOrDefault(type, 0)
                    : 0;
            });

            foreach (var group in groups)
            {
                GameNPC representative = group.First();
                Type category = ResolveNpcCategory(representative)!;

                TownWaypoint wp =
                    CreateWaypointForNpc(
                        representative,
                        category,
                        new Vector3(X, Y, Z));

                waypoints.Add(wp);

                log.Debug($"[CotswoldTownGuideNPC] Waypoint added: {wp.Label} ({group.Key}) at {representative.X},{representative.Y},{representative.Z}");
            }

            if (waypoints.Count == 0)
                log.Warn($"[CotswoldTownGuideNPC] No town NPCs found within {SCAN_RADIUS} units of {Name} at {X},{Y},{Z}.");

            return waypoints;
        }

        /// <summary>Returns the category type for an NPC, or null if it should be ignored.</summary>
        private static Type? ResolveNpcCategory(GameNPC npc)
        {
            // Check in priority order so subclasses are matched correctly.
            if (npc is GameHealer) return typeof(GameHealer);
            if (npc is GameStableMaster) return typeof(GameStableMaster);
            if (npc is Enchanter) return typeof(Enchanter);
            if (npc is Recharger) return typeof(Recharger);
            if (npc is Blacksmith) return typeof(Blacksmith);
            if (npc is GameMerchant merchant)
            {
                if (IsDyeMerchant(merchant))
                    return typeof(DyeMerchant);

                return typeof(GameMerchant);
            }

            if (npc is GameTrainer) return typeof(GameTrainer);
            return null;
        }

        private static bool IsDyeMerchant(GameMerchant merchant)
        {
            if (merchant.TradeItems == null)
                return false;

            List<DbItemTemplate> items = merchant.TradeItems.GetAllItems();
            if (items == null || items.Count == 0)
                return false;

            return items.Any(i =>
                i.Name.Contains("dye", StringComparison.OrdinalIgnoreCase) ||
                i.Name.Contains("enamel", StringComparison.OrdinalIgnoreCase));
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
                    Label = $"Healer, {npc.Name}",
                    NpcName = npc.Name,
                    Position = stopPos,
                    IsImportant = true,
                    ArrivalShout = $"Here is {npc.Name}, they will mend your wounds and have you ready for the road again!",
                    InteractText = $"{npc.Name} has tended the wounded of Cotswold for as long as anyone can remember.",
                    WorldbuildingLore = PickRandom(
                        "King Constantine's decree: no citizen of Albion should fall when a healer's hand can save them.",
                        $"{npc.Name} once healed a wounded traveler who had nothing to offer but thanks. That is the spirit of Albion.",
                        "The healers of Cotswold serve all who need them. Compassion is one of Albion's oldest virtues.",
                        "The healers of Albion are said to carry the blessing of the divine, bringing hope where there is suffering.",
                        $"Even knights returning from distant battles have sought {npc.Name}'s aid. That speaks for itself."
                    ),
                },
                nameof(DyeMerchant) => new TownWaypoint
                {
                    Label = $"Dyer, {npc.Name}",
                    NpcName = npc.Name,
                    Position = stopPos,
                    IsImportant = false,
                    ArrivalShout = $"That is {npc.Name}, they can give your armor and clothing the colors of your choosing!",
                    InteractText = $"{npc.Name} can dye armor and clothing in a wide range of colors, from humble shades to the proud colors of Albion's knights.",
                    WorldbuildingLore = PickRandom(
                        $"{npc.Name} learned the craft from a travelling artisan who studied the finest dyeing traditions found throughout Albion.",
                        $"{npc.Name} always says: a knight's colors speak of their honor long before their sword is drawn.",
                        "King Constantine once said: a true knight carries their colors with the same pride as their shield and banner.",
                        $"{npc.Name} has prepared the cloaks and armor of many adventurers who began their journey in Cotswold.",
                        "The houses and knights of Albion have long valued their colors, for banners and armor carry the legacy of those who came before."
                    ),
                },
                nameof(GameStableMaster) => new TownWaypoint
                {
                    Label = $"Stablemaster, {npc.Name}",
                    NpcName = npc.Name,
                    Position = stopPos,
                    IsImportant = true,
                    ArrivalShout = $"That is {npc.Name}, the finest mounts in Cotswold can be found here. A good horse can save your life!",
                    InteractText = $"{npc.Name} knows the roads of Albion and keeps reliable mounts ready for every journey.",
                    WorldbuildingLore = PickRandom(
                        $"King Constantine entrusted {npc.Name}'s stable with carrying messages between Albion's settlements.",
                        "The horses of Cotswold have carried knights, merchants, and messengers across Albion for generations.",
                        $"Even royal couriers have relied upon {npc.Name}'s mounts when traveling beyond Camelot's walls.",
                        $"{npc.Name} always says: respect your horse, and your horse will carry you home."
                    ),
                },
                nameof(Enchanter) => new TownWaypoint
                {
                    Label = $"Enchanter, {npc.Name}",
                    NpcName = npc.Name,
                    Position = stopPos,
                    IsImportant = false,
                    ArrivalShout = $"That is {npc.Name}, they can weave powerful magic into your equipment and prepare you for greater challenges!",
                    InteractText = $"{npc.Name} strengthens equipment with magical enchantments drawn from Albion's mystical traditions.",
                    WorldbuildingLore = PickRandom(
                        $"{npc.Name} always says: magic rewards patience, but punishes carelessness.",
                        $"They say {npc.Name} studied the arcane arts under the finest masters within Camelot before coming to Cotswold.",
                        $"One of King Constantine's finest weapons was said to have been enhanced by a master enchanter like {npc.Name}."
                    ),
                },
                nameof(Recharger) => new TownWaypoint
                {
                    Label = $"Recharger, {npc.Name}",
                    NpcName = npc.Name,
                    Position = stopPos,
                    IsImportant = false,
                    ArrivalShout = $"Weapon or armor feeling drained? {npc.Name} can restore its power and keep you ready for battle!",
                    InteractText = $"{npc.Name} restores magical charges to weapons and armor. Bring your equipment and they will handle the rest.",
                    WorldbuildingLore = PickRandom(
                        $"{npc.Name} learned the craft from an ancient scholar who studied the magical traditions of Albion.",
                        $"{npc.Name} always says: a prepared knight lives to fight another day.",
                        "King Constantine once said that a warrior with properly maintained equipment is a warrior prepared for victory."
                    ),
                },
                nameof(Blacksmith) => new TownWaypoint
                {
                    Label = $"Smith, {npc.Name}",
                    NpcName = npc.Name,
                    Position = stopPos,
                    IsImportant = false,
                    ArrivalShout = $"That is {npc.Name}, the smith! Bring damaged weapons and armor here and they will restore them.",
                    InteractText = $"{npc.Name} repairs the weapons and armor that protect the people of Cotswold.",
                    WorldbuildingLore = PickRandom(
                        $"{npc.Name} learned the craft from generations of smiths before them. The forge has never gone cold.",
                        $"They say {npc.Name} can judge the quality of steel from a single strike of the hammer.",
                        "King Constantine knows that every great army depends on skilled smiths keeping its warriors equipped."
                    ),
                },
                nameof(GameMerchant) => BuildMerchantWaypoint((GameMerchant)npc, stopPos),
                nameof(GameTrainer) => new TownWaypoint
                {
                    Label = $"Trainer, {npc.Name}",
                    NpcName = npc.Name,
                    Position = stopPos,
                    IsImportant = true,
                    TrainerNpc = (GameTrainer)npc,
                    ArrivalShout = $"That is {npc.Name}, a trainer who has helped shape many of Albion's finest heroes!",
                    InteractText = $"{npc.Name} can guide your training and help you become stronger on your chosen path.",
                    WorldbuildingLore = PickRandom(
                        $"King Constantine recognized {npc.Name}'s skill and dedication to training Albion's warriors.",
                        $"{npc.Name} always says: train hard here, so you survive when the real battles begin.",
                        $"Many heroes began their journey with lessons from {npc.Name}. Great warriors are built one step at a time."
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
                Label = label,
                NpcName = merchant.Name,
                Position = stopPos,
                IsImportant = true,
                IsMerchantWaypoint = true,
                ArrivalShout = arrivalShout,
                InteractText = interactText,
                WorldbuildingLore = PickRandom(
                    $"{merchant.Name} has supplied adventurers in Cotswold for years; every coin earned goes back into keeping the shelves stocked.",
                    $"They say {merchant.Name} once refused a fortune from a rival kingdom's agent who wanted to buy out the entire stock.",
                    $"King Constantine himself understands the value of merchants like {merchant.Name}, who keep Albion's knights and adventurers equipped.",
                    $"{merchant.Name} travels the roads of Albion regularly to restock; the journeys are long, but the prices remain fair.",
                    $"{merchant.Name} claims to have traded from the farthest reaches of Albion all the way to the markets of Camelot.",
                    $"They say {merchant.Name} can tell an adventurer's needs before they even reach for their coin purse.",
                    $"{merchant.Name} always says: armies may win battles, but merchants make sure they arrive prepared.",
                    $"Merchants such as {merchant.Name} are respected throughout Albion, for even the greatest knight needs proper supplies.",
                    $"{merchant.Name} once endured an entire winter storm while protecting a caravan, and every crate arrived safely at its destination."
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
            if (typeCounts.ContainsKey(eObjectType.GenericItem) && items.Any(i => i.Name.IndexOf("dye", StringComparison.OrdinalIgnoreCase) >= 0 || i.Name.IndexOf("enamel", StringComparison.OrdinalIgnoreCase) >= 0)) summary.HasDyes = true;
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
            if (s.HasDyes)
                return "Dye Merchant";
            if (s.HasCraftingMaterials)
                return "Crafting Supplies";
            return "General";
        }

        private static string BuildMerchantArrivalShout(string name, MerchantWareSummary s)
        {
            if (s.ShieldSizes.Count > 0 && s.WeaponTypes.Count == 0)
            {
                string sizes = FormatShieldSizes(s.ShieldSizes);
                return $"Here's {name}! They sell {sizes} shields, and {name} always says a strong shield is the first thing between a knight and defeat!";
            }
            if (s.WeaponTypes.Count > 0 && s.ArmourTypes.Count == 0)
            {
                string weapons = FormatWeaponTypes(s.WeaponTypes);
                return $"Here's {name}! They carry {weapons}, forged and selected from some of the finest smiths in Albion!";
            }
            if (s.ArmourTypes.Count > 0 && s.WeaponTypes.Count == 0)
            {
                string armour = FormatArmourTypes(s.ArmourTypes);
                return $"Here's {name}, the armor merchant! {armour} armor built to protect knights and adventurers through the toughest battles!";
            }
            if (s.WeaponTypes.Count > 0 || s.ArmourTypes.Count > 0 || s.ShieldSizes.Count > 0)
                return $"Here's {name}! Weapons, shields, and armor. {name} stocks everything a knight or adventurer needs before leaving Cotswold!";
            if (s.HasJewellery)
                return $"Here's {name}, the jeweller! Magical trinkets and enchanted accessories gathered from across Albion's mystical lands!";
            if (s.HasAmmo)
                return $"Here's {name}, the fletcher! Arrows and ammunition crafted for scouts who rely on every shot!";
            if (s.HasPoisons)
                return $"Here's {name}! They sell poisons and useful supplies for those who prefer a quieter approach. {name} keeps the recipes safely guarded!";
            if (s.HasInstruments)
                return $"Here's {name}, the instrument merchant! A wide variety of instruments, {name} can help you make music to lift spirits or inspire courage!";
            if (s.HasDyes)
                return $"Here's {name}, the dye merchant! A wide variety of dyes and enamels, {name} can help you add a splash of color to your gear!";
            if (s.HasCraftingMaterials)
                return $"Here's {name}, the crafting supplier! Cloth, leather, metal, wood, and ore. {name} has the materials needed to create fine Albion equipment!";
            return $"Here's {name}! They carry a wide range of supplies, worth checking before you set out from Cotswold!";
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
            if (s.HasDyes) parts.Add("dyes and enamels");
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
                eObjectType.TwoHandedWeapon  => "two-handed weapons",
                eObjectType.SlashingWeapon            => "slashing weapons",
                eObjectType.CrushingWeapon           => "crushing weapons",
                eObjectType.ThrustWeapon             => "thrust weapons",
                eObjectType.Staff            => "staves",
                eObjectType.Longbow     => "longbows",
                eObjectType.Crossbow    => "crossbows",
                eObjectType.Bolt        => "bolts",
                eObjectType.Arrow       => "arrows",
                eObjectType.PolearmWeapon            => "polearms",
                eObjectType.Flexible => "flexible weapons",
                eObjectType.Instrument => "instruments",
                eObjectType.Shield            => "shields",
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
            public bool               HasDyes              { get; set; }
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
    /// Brain for CotswoldTownGuideNPC. Replaces the IDLE state so the FSM
    /// never issues a return-to-spawn while the guide is roaming.
    /// </summary>
    public class CotswoldTownGuideBrain : DOL.AI.Brain.StandardMobBrain
    {
        public CotswoldTownGuideBrain() : base()
        {
            FSM.Add(new CotswoldTownGuideState_IDLE(this));
        }

        private class CotswoldTownGuideState_IDLE : StandardMobState_IDLE
        {
            public CotswoldTownGuideState_IDLE(CotswoldTownGuideBrain brain) : base(brain) { }

            public override void Think()
            {
                // intentionally empty, the NPC's ECSGameTimer drives all movement
            }
        }
    }
}
