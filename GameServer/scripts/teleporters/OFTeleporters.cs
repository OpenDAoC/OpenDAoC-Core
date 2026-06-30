using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Housing;
using DOL.GS.Movement;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Scripts
{
    public class OFAssistant : GameNPC
    {
        private const short AssistantWalkSpeed = NpcMovementComponent.DEFAULT_WALK_SPEED;
        private const int PositionArrivalRadius = 25;
        private const int ReturnArrivalAdvanceMilliseconds = 3000;
        private const int ReturnTimingSafetyBufferMilliseconds = 1000;
        private const int CeremonyVisualSpellId = 4310;
        private static Spell _ceremonyVisualSpell;

        private sealed class AssistantRouteConfig
        {
            // Must match the TriggerName configured on the shared hallway path point.
            public string BreakTriggerName { get; init; }
            public GameLocation StandLocation { get; init; }
        }

        private sealed class RealmAssistantPathConfig
        {
            public string ForwardPathID { get; init; }
            public string ReversePathID { get; init; }
            public string ReturnToSpawnTriggerName { get; init; }
            public AssistantRouteConfig[] Assistants { get; init; } = Array.Empty<AssistantRouteConfig>();
        }

        private static readonly Dictionary<eRealm, RealmAssistantPathConfig> RealmPathConfigs = new()
        {
            [eRealm.Albion] = new RealmAssistantPathConfig
            {
                ForwardPathID = "ofassistantalbionforwardplaceholder",
                ReversePathID = "ofassistantalbionreverseplaceholder",
                ReturnToSpawnTriggerName = "ofassistant_platform_return",
                Assistants = Array.Empty<AssistantRouteConfig>()
            },
            [eRealm.Midgard] = new RealmAssistantPathConfig
            {
                ForwardPathID = "ofassistantmidgardforwardplaceholder",
                ReversePathID = "ofassistantmidgardreverseplaceholder",
                ReturnToSpawnTriggerName = "ofassistant_platform_return",
                Assistants = Array.Empty<AssistantRouteConfig>()
            },
            [eRealm.Hibernia] = new RealmAssistantPathConfig
            {
                ForwardPathID = "DLPorterWalkUp",
                ReversePathID = "DLPorterWalkDown",
                ReturnToSpawnTriggerName = "ofassistant_platform_return",
                Assistants = new[]
                {
                    // First Room
                    // right back
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_hib_first_room_break",
                         StandLocation = new GameLocation("ofassistant_hib_first_room_right_back", 241, 334604, 421593, 5696, 1102)
                    },
                    // left
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_hib_first_room_break",
                         StandLocation = new GameLocation("ofassistant_hib_first_room_left", 241, 334338, 421462, 5696, 3683)
                    },
                    // right front
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_hib_first_room_break",
                         StandLocation = new GameLocation("ofassistant_hib_first_room_right_front", 241, 334427, 421744, 5696, 2136)
                    },


                    // Second Room
                    // right back
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_hib_second_room_break",
                         StandLocation = new GameLocation("ofassistant_hib_second_room_right_back", 241, 335261, 421031, 5696, 1067)
                    },
                    // left
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_hib_second_room_break",
                         StandLocation = new GameLocation("ofassistant_hib_second_room_left", 241, 335009, 420906, 5696, 3644)
                    },
                    // right front
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_hib_second_room_break",
                         StandLocation = new GameLocation("ofassistant_hib_second_room_right_front", 241, 335100, 421179, 5696, 2158)
                    }
                }
            }
        };

        private enum AssistantPathState
        {
            Idle,
            WalkingAway,
            WaitingForCeremony,
            WalkingToStandPoint,
            WalkingToReversePathStart,
            WalkingToRejoinPathPoint,
            WalkingBack,
            ReturningToSpawn
        }

        private AssistantPathState _pathState = AssistantPathState.Idle;
        private RealmAssistantPathConfig _resolvedRealmPathConfig;
        private AssistantRouteConfig _resolvedRouteConfig;
        private bool _routeConfigResolved;
        private PathPoint _resolvedRejoinPathPoint;
        private bool _rejoinPathPointResolved;
        private PathPoint _resolvedReturnToSpawnPathPoint;
        private bool _returnToSpawnPathPointResolved;
        private PathPoint _pendingRejoinPathPoint;
        private bool _pendingBreakOffAtPathPoint;
        private bool _pendingReturnToSpawnAtPathPoint;
        private long _nextCeremonyEffectTick;
        private ECSGameTimer _returnToCeremonyTimer;
        private long _outboundWalkStartTick;
        private int _observedOutboundWalkMilliseconds;

        public override bool AddToWorld()
        {
            if (Brain is not AssistantTeleporterBrain)
                SetOwnBrain(new AssistantTeleporterBrain());

            if (!base.AddToWorld())
                return false;

            // Use the assistant's actual placed world position as its home point for later return logic.
            SpawnPoint = new Point3D(X, Y, Z);
            SpawnHeading = Heading;

            Level = 100;
            Flags |= eFlags.PEACE;

            if (Realm == eRealm.None)
                Realm = eRealm.Albion;

            switch (Realm)
            {
                case eRealm.Albion:
                    Name = "Master Elementalist";
                    Model = 61;
                    LoadEquipmentTemplateFromDatabase("MasterElementalist");
                    break;
                case eRealm.Hibernia:
                    Name = "Seoltoir";
                    Model = 304;
                    LoadEquipmentTemplateFromDatabase("seoltoir");
                    break;
                case eRealm.Midgard:
                    Name = "Gothi of Odin";
                    Model = 153;
                    LoadEquipmentTemplateFromDatabase("seoltoir");
                    break;
            }

            BroadcastLivingEquipmentUpdate();

            return true;
        }

        public override bool RemoveFromWorld()
        {
            _pendingBreakOffAtPathPoint = false;
            _pendingReturnToSpawnAtPathPoint = false;
            StopReturnToCeremonyTimer();
            ClearPathing();
            StopMoving();
            return base.RemoveFromWorld();
        }

        public void CastEffect()
        { 
            Spell spell = GetCeremonyVisualSpell();
            // Send the casting animation to all players within visibility range
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                player.Out.SendSpellCastAnimation(this, CeremonyVisualSpellId, 40);
            }

            new ECSGameTimer(this, SendDelayedCeremonyEffectAnimationCallback, 4000);
        }

        private static Spell GetCeremonyVisualSpell()
        {
            _ceremonyVisualSpell ??= SkillBase.GetSpellByID(CeremonyVisualSpellId);
            return _ceremonyVisualSpell;
        }

        private int SendDelayedCeremonyEffectAnimationCallback(ECSGameTimer timer)
        {
            Spell spell = GetCeremonyVisualSpell();
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                player.Out.SendSpellEffectAnimation(this, this, spell.ClientEffect, 0, false, 1);
            }

            return 0;
        }

        public void EnsureReadyForCeremony()
        {
            if (SpawnPoint == null)
                return;

            if (_pathState == AssistantPathState.Idle && IsAtConfiguredPosition(SpawnPoint, PositionArrivalRadius))
                return;

            StopReturnToCeremonyTimer();
            _pendingBreakOffAtPathPoint = false;
            _pendingReturnToSpawnAtPathPoint = false;
            _pendingRejoinPathPoint = null;
            ClearPathing();
            StopMoving();
            MoveTo(CurrentRegionID, SpawnPoint.X, SpawnPoint.Y, SpawnPoint.Z, SpawnHeading);
            _pathState = AssistantPathState.Idle;
        }

        public void StartIdleWalkPath(long nextCeremonyStartTick)
        {
            _nextCeremonyEffectTick = nextCeremonyStartTick;
            _pendingBreakOffAtPathPoint = false;
            _pendingReturnToSpawnAtPathPoint = false;
            StopReturnToCeremonyTimer();
            _outboundWalkStartTick = GameLoop.GameLoopTime;
            StartPath(GetForwardPathID(), AssistantPathState.WalkingAway);
        }

        public void StartCeremonyReturnPath()
        {
            AssistantRouteConfig routeConfig = GetRouteConfig();
            _pendingRejoinPathPoint = GetRejoinPathPoint(routeConfig);

            if (_pendingRejoinPathPoint != null && !IsWithinRadius(_pendingRejoinPathPoint, PositionArrivalRadius))
            {
                ClearPathing();
                WalkTo(_pendingRejoinPathPoint, AssistantWalkSpeed);
                _pathState = AssistantPathState.WalkingToReversePathStart;
                return;
            }

            StartReversePathFromPendingRejoinPoint();
        }

        public void ThinkPathing()
        {
            if (_pendingBreakOffAtPathPoint)
            {
                _pendingBreakOffAtPathPoint = false;
                StartWalkingToStandPoint();
                return;
            }

            if (_pendingReturnToSpawnAtPathPoint)
            {
                _pendingReturnToSpawnAtPathPoint = false;
                StartReturnToSpawn();
                return;
            }

            switch (_pathState)
            {
                case AssistantPathState.WalkingAway:
                    if (!IsMovingOnPath && !IsMoving)
                    {
                        ClearPathing();
                        FinishWaitingAtPathEnd();
                    }
                    break;
                case AssistantPathState.WalkingToStandPoint:
                    if (!IsMoving && IsAtConfiguredPosition(GetRouteConfig()?.StandLocation, PositionArrivalRadius))
                    {
                        FinishWaitingAtStandPoint();
                    }
                    break;
                case AssistantPathState.WalkingToReversePathStart:
                    if (!IsMoving && (_pendingRejoinPathPoint == null || IsWithinRadius(_pendingRejoinPathPoint, PositionArrivalRadius)))
                        StartReversePathFromPendingRejoinPoint();
                    break;
                case AssistantPathState.WalkingToRejoinPathPoint:
                    if (!IsMoving && (_pendingRejoinPathPoint == null || IsWithinRadius(_pendingRejoinPathPoint, PositionArrivalRadius)))
                    {
                        CurrentPathPoint = _pendingRejoinPathPoint;
                        _pendingRejoinPathPoint = null;
                        MoveOnPath(AssistantWalkSpeed);
                        _pathState = AssistantPathState.WalkingBack;
                    }
                    break;
                case AssistantPathState.WalkingBack:
                    if (!IsMovingOnPath && !IsMoving)
                    {
                        StartReturnToSpawn();
                    }
                    break;
                case AssistantPathState.ReturningToSpawn:
                    if (!IsMoving && IsAtConfiguredPosition(SpawnPoint, PositionArrivalRadius))
                        FinishAtSpawn();
                    break;
            }
        }

        public bool HandlePathPointReached(PathPoint pathPoint)
        {
            if (pathPoint == null)
                return false;

            if (_pathState == AssistantPathState.WalkingAway)
            {
                AssistantRouteConfig routeConfig = GetRouteConfig();
                if (routeConfig == null || string.IsNullOrEmpty(routeConfig.BreakTriggerName) || routeConfig.StandLocation == null)
                    return false;

                if (!string.Equals(pathPoint.TriggerName, routeConfig.BreakTriggerName, StringComparison.Ordinal))
                    return false;

                _pendingBreakOffAtPathPoint = true;
                return true;
            }

            if (_pathState == AssistantPathState.WalkingBack)
            {
                string returnToSpawnTriggerName = GetReturnToSpawnTriggerName();
                if (string.IsNullOrEmpty(returnToSpawnTriggerName) || !string.Equals(pathPoint.TriggerName, returnToSpawnTriggerName, StringComparison.Ordinal))
                    return false;

                _pendingReturnToSpawnAtPathPoint = true;
                return true;
            }

            return false;
        }

        private void StartPath(string pathID, AssistantPathState newState)
        {
            if (ObjectState != eObjectState.Active || string.IsNullOrEmpty(pathID))
                return;

            StopMoving();
            PathID = pathID;
            CurrentPathPoint = null;
            _pathState = newState;
            MoveOnPath(AssistantWalkSpeed);
        }

        private void StartReversePathFromPendingRejoinPoint()
        {
            string reversePathID = GetReversePathID();
            if (string.IsNullOrEmpty(reversePathID))
                return;

            ClearPathing();
            PathID = reversePathID;

            if (_pendingRejoinPathPoint == null)
            {
                _pathState = AssistantPathState.WalkingBack;
                MoveOnPath(AssistantWalkSpeed);
                return;
            }

            if (IsWithinRadius(_pendingRejoinPathPoint, PositionArrivalRadius))
            {
                CurrentPathPoint = _pendingRejoinPathPoint;
                _pendingRejoinPathPoint = null;
                _pathState = AssistantPathState.WalkingBack;
                MoveOnPath(AssistantWalkSpeed);
                return;
            }

            WalkTo(_pendingRejoinPathPoint, AssistantWalkSpeed);
            _pathState = AssistantPathState.WalkingToRejoinPathPoint;
        }

        private void ClearPathing()
        {
            StopMovingOnPath();
            CurrentPathPoint = null;
            PathID = null;
        }

        private void FinishAtSpawn()
        {
            ClearPathing();
            StopMoving();
            TurnTo(SpawnHeading);
            _pathState = AssistantPathState.Idle;
        }

        private void StartWalkingToStandPoint()
        {
            AssistantRouteConfig routeConfig = GetRouteConfig();
            if (routeConfig?.StandLocation == null)
                return;

            ClearPathing();
            WalkTo(routeConfig.StandLocation, AssistantWalkSpeed);
            _pathState = AssistantPathState.WalkingToStandPoint;
        }

        private void StartReturnToSpawn()
        {
            ClearPathing();
            _pathState = AssistantPathState.ReturningToSpawn;
            ReturnToSpawnPoint(AssistantWalkSpeed);
        }

        private void FinishWaitingAtPathEnd()
        {
            StopMoving();
            CaptureObservedOutboundWalkTime();
            ScheduleReturnToCeremony();
            _pathState = AssistantPathState.WaitingForCeremony;
        }

        private void FinishWaitingAtStandPoint()
        {
            StopMoving();
            AssistantRouteConfig routeConfig = GetRouteConfig();
            if (routeConfig?.StandLocation != null)
                Heading = routeConfig.StandLocation.Heading;
            CaptureObservedOutboundWalkTime();
            ScheduleReturnToCeremony();
            _pathState = AssistantPathState.WaitingForCeremony;
        }

        private void ScheduleReturnToCeremony()
        {
            if (_nextCeremonyEffectTick <= 0)
                return;

            int leadTimeMilliseconds = GetReturnLeadTimeMilliseconds();
            long deadlineTick = _nextCeremonyEffectTick - ReturnArrivalAdvanceMilliseconds;
            long delayUntilReturn = deadlineTick - leadTimeMilliseconds - GameLoop.GameLoopTime;
            int safeDelayUntilReturn = delayUntilReturn <= 0
                ? 0
                : delayUntilReturn >= int.MaxValue
                    ? int.MaxValue
                    : (int)delayUntilReturn;

            StopReturnToCeremonyTimer();
            _returnToCeremonyTimer = new ECSGameTimer(this, ReturnToCeremonyTimerCallback, safeDelayUntilReturn);
        }

        private int ReturnToCeremonyTimerCallback(ECSGameTimer timer)
        {
            _returnToCeremonyTimer = null;
            StartCeremonyReturnPath();
            return 0;
        }

        private void StopReturnToCeremonyTimer()
        {
            if (_returnToCeremonyTimer == null)
                return;

            _returnToCeremonyTimer.Stop();
            _returnToCeremonyTimer = null;
        }

        private int GetReturnLeadTimeMilliseconds()
        {
            AssistantRouteConfig routeConfig = GetRouteConfig();
            PathPoint rejoinPathPoint = GetRejoinPathPoint(routeConfig);
            if (routeConfig?.StandLocation == null || rejoinPathPoint == null)
            {
                return GetObservedReturnLeadTimeMilliseconds();
            }

            long totalMilliseconds = GetTravelTimeMilliseconds(routeConfig.StandLocation, rejoinPathPoint, AssistantWalkSpeed);
            PathPoint returnToSpawnPathPoint = GetReturnToSpawnPathPoint();

            if (returnToSpawnPathPoint != null)
            {
                totalMilliseconds += GetPathTravelTimeMilliseconds(rejoinPathPoint, returnToSpawnPathPoint);
                totalMilliseconds += GetTravelTimeMilliseconds(returnToSpawnPathPoint, SpawnPoint, AssistantWalkSpeed);
            }
            else
            {
                totalMilliseconds += GetBestReturnPathTravelTimeMilliseconds(rejoinPathPoint, SpawnPoint);
            }

            totalMilliseconds += ReturnTimingSafetyBufferMilliseconds;
            int estimatedReturnLeadTimeMilliseconds = totalMilliseconds >= int.MaxValue
                ? int.MaxValue
                : (int)Math.Max(ReturnTimingSafetyBufferMilliseconds, totalMilliseconds);

            return Math.Max(estimatedReturnLeadTimeMilliseconds, GetObservedReturnLeadTimeMilliseconds());
        }

        private void CaptureObservedOutboundWalkTime()
        {
            if (_outboundWalkStartTick <= 0)
                return;

            long observedMilliseconds = GameLoop.GameLoopTime - _outboundWalkStartTick;
            _outboundWalkStartTick = 0;

            if (observedMilliseconds <= 0)
                return;

            if (observedMilliseconds >= int.MaxValue)
            {
                _observedOutboundWalkMilliseconds = int.MaxValue;
                return;
            }

            _observedOutboundWalkMilliseconds = Math.Max(_observedOutboundWalkMilliseconds, (int)observedMilliseconds);
        }

        private int GetObservedReturnLeadTimeMilliseconds()
        {
            if (_observedOutboundWalkMilliseconds <= 0)
                return ReturnTimingSafetyBufferMilliseconds;

            if (_observedOutboundWalkMilliseconds >= int.MaxValue - ReturnTimingSafetyBufferMilliseconds)
                return int.MaxValue;

            return _observedOutboundWalkMilliseconds + ReturnTimingSafetyBufferMilliseconds;
        }

        private bool IsAtConfiguredPosition(Point3D point, int radius)
        {
            return point != null && IsWithinRadius(point, radius);
        }

        private PathPoint GetRejoinPathPoint(AssistantRouteConfig routeConfig)
        {
            if (_rejoinPathPointResolved)
                return _resolvedRejoinPathPoint;

            RealmAssistantPathConfig realmPathConfig = GetRealmPathConfig();
            if (routeConfig == null || realmPathConfig == null || string.IsNullOrEmpty(realmPathConfig.ReversePathID))
                return null;

            _rejoinPathPointResolved = true;
            _resolvedRejoinPathPoint = FindPathPointByTrigger(realmPathConfig.ReversePathID, routeConfig.BreakTriggerName);
            return _resolvedRejoinPathPoint;
        }

        private PathPoint GetReturnToSpawnPathPoint()
        {
            if (_returnToSpawnPathPointResolved)
                return _resolvedReturnToSpawnPathPoint;

            RealmAssistantPathConfig realmPathConfig = GetRealmPathConfig();
            if (realmPathConfig == null || string.IsNullOrEmpty(realmPathConfig.ReversePathID) || string.IsNullOrEmpty(realmPathConfig.ReturnToSpawnTriggerName))
                return null;

            _returnToSpawnPathPointResolved = true;
            _resolvedReturnToSpawnPathPoint = FindPathPointByTrigger(realmPathConfig.ReversePathID, realmPathConfig.ReturnToSpawnTriggerName);
            return _resolvedReturnToSpawnPathPoint;
        }

        private PathPoint FindPathPointByTrigger(string pathID, string triggerName)
        {
            if (string.IsNullOrEmpty(pathID) || string.IsNullOrEmpty(triggerName))
                return null;

            PathPoint pathPoint = MovementMgr.LoadPath(pathID);
            while (pathPoint != null)
            {
                if (string.Equals(pathPoint.TriggerName, triggerName, StringComparison.Ordinal))
                    return pathPoint;

                pathPoint = pathPoint.Next;
            }

            return null;
        }

        private static long GetBestReturnPathTravelTimeMilliseconds(PathPoint rejoinPathPoint, Point3D spawnPoint)
        {
            if (rejoinPathPoint == null)
                return 0;

            bool usePrevious = ShouldReturnViaPrevious(rejoinPathPoint, spawnPoint);
            PathPoint terminalPathPoint = GetTerminalPathPoint(rejoinPathPoint, usePrevious);
            long totalMilliseconds = GetDirectionalPathTravelTimeMilliseconds(rejoinPathPoint, usePrevious);

            if (terminalPathPoint != null)
                totalMilliseconds += GetTravelTimeMilliseconds(terminalPathPoint, spawnPoint, AssistantWalkSpeed);

            return totalMilliseconds;
        }

        private static long GetPathTravelTimeMilliseconds(PathPoint startPathPoint, PathPoint targetPathPoint)
        {
            if (startPathPoint == null || targetPathPoint == null)
                return 0;

            long previousMilliseconds = GetDirectionalPathTravelTimeMilliseconds(startPathPoint, targetPathPoint, usePrevious: true);
            long nextMilliseconds = GetDirectionalPathTravelTimeMilliseconds(startPathPoint, targetPathPoint, usePrevious: false);

            if (previousMilliseconds < 0)
                return Math.Max(0, nextMilliseconds);

            if (nextMilliseconds < 0)
                return previousMilliseconds;

            return Math.Min(previousMilliseconds, nextMilliseconds);
        }

        private static bool ShouldReturnViaPrevious(PathPoint rejoinPathPoint, Point3D spawnPoint)
        {
            PathPoint previousEndPoint = GetTerminalPathPoint(rejoinPathPoint, usePrevious: true);
            PathPoint nextEndPoint = GetTerminalPathPoint(rejoinPathPoint, usePrevious: false);

            if (previousEndPoint == null)
                return false;

            if (nextEndPoint == null)
                return true;

            long previousDistanceSquared = GetDistanceSquared(previousEndPoint, spawnPoint);
            long nextDistanceSquared = GetDistanceSquared(nextEndPoint, spawnPoint);
            return previousDistanceSquared <= nextDistanceSquared;
        }

        private static PathPoint GetTerminalPathPoint(PathPoint startPathPoint, bool usePrevious)
        {
            PathPoint currentPathPoint = startPathPoint;
            while (currentPathPoint != null)
            {
                PathPoint nextPathPoint = usePrevious ? currentPathPoint.Prev : currentPathPoint.Next;
                if (nextPathPoint == null)
                    return currentPathPoint;

                currentPathPoint = nextPathPoint;
            }

            return null;
        }

        private static long GetDirectionalPathTravelTimeMilliseconds(PathPoint startPathPoint, bool usePrevious)
        {
            long totalMilliseconds = 0;
            PathPoint currentPathPoint = startPathPoint;

            while (currentPathPoint != null)
            {
                PathPoint nextPathPoint = usePrevious ? currentPathPoint.Prev : currentPathPoint.Next;
                if (nextPathPoint == null)
                    break;

                short segmentSpeed = GetPathSpeed(nextPathPoint.MaxSpeed);
                totalMilliseconds += GetTravelTimeMilliseconds(currentPathPoint, nextPathPoint, segmentSpeed);
                currentPathPoint = nextPathPoint;
            }

            return totalMilliseconds;
        }

        private static long GetDirectionalPathTravelTimeMilliseconds(PathPoint startPathPoint, PathPoint targetPathPoint, bool usePrevious)
        {
            long totalMilliseconds = 0;
            PathPoint currentPathPoint = startPathPoint;

            while (currentPathPoint != null && !ReferenceEquals(currentPathPoint, targetPathPoint))
            {
                PathPoint nextPathPoint = usePrevious ? currentPathPoint.Prev : currentPathPoint.Next;
                if (nextPathPoint == null)
                    return -1;

                short segmentSpeed = GetPathSpeed(nextPathPoint.MaxSpeed);
                totalMilliseconds += GetTravelTimeMilliseconds(currentPathPoint, nextPathPoint, segmentSpeed);
                currentPathPoint = nextPathPoint;
            }

            return currentPathPoint == null ? -1 : totalMilliseconds;
        }

        private static long GetDistanceSquared(Point3D fromPoint, Point3D toPoint)
        {
            if (fromPoint == null || toPoint == null)
                return long.MaxValue;

            long dx = toPoint.X - fromPoint.X;
            long dy = toPoint.Y - fromPoint.Y;
            long dz = toPoint.Z - fromPoint.Z;
            return dx * dx + dy * dy + dz * dz;
        }

        private static short GetPathSpeed(short pathPointSpeed)
        {
            if (pathPointSpeed <= 0)
                return AssistantWalkSpeed;

            return Math.Min(AssistantWalkSpeed, pathPointSpeed);
        }

        private static long GetTravelTimeMilliseconds(Point3D fromPoint, Point3D toPoint, short speed)
        {
            if (fromPoint == null || toPoint == null || speed <= 0)
                return 0;

            long dx = toPoint.X - fromPoint.X;
            long dy = toPoint.Y - fromPoint.Y;
            long dz = toPoint.Z - fromPoint.Z;
            double distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            return distance <= 0 ? 0 : (long)Math.Ceiling(distance * 1000d / speed);
        }

        private AssistantRouteConfig GetRouteConfig()
        {
            if (_routeConfigResolved)
                return _resolvedRouteConfig;

            _routeConfigResolved = true;

            RealmAssistantPathConfig realmPathConfig = GetRealmPathConfig();
            if (realmPathConfig == null || realmPathConfig.Assistants.Length == 0)
                return null;

            int assistantIndex = 0;
            foreach (GameNPC npc in GetNPCsInRadius(5000))
            {
                if (npc is OFAssistant assistant
                    && assistant.Realm == Realm
                    && assistant.CurrentRegionID == CurrentRegionID)
                {
                    if (CompareAssistantOrder(assistant, this) < 0)
                        assistantIndex++;
                }
            }

            if (assistantIndex < 0 || assistantIndex >= realmPathConfig.Assistants.Length)
                return null;

            _resolvedRouteConfig = realmPathConfig.Assistants[assistantIndex];
            return _resolvedRouteConfig;
        }

        private RealmAssistantPathConfig GetRealmPathConfig()
        {
            if (_resolvedRealmPathConfig != null)
                return _resolvedRealmPathConfig;

            RealmPathConfigs.TryGetValue(Realm, out _resolvedRealmPathConfig);
            return _resolvedRealmPathConfig;
        }

        private string GetForwardPathID()
        {
            return GetRealmPathConfig()?.ForwardPathID;
        }

        private string GetReversePathID()
        {
            return GetRealmPathConfig()?.ReversePathID;
        }

        private string GetReturnToSpawnTriggerName()
        {
            return GetRealmPathConfig()?.ReturnToSpawnTriggerName;
        }

        private static int CompareAssistantOrder(OFAssistant left, OFAssistant right)
        {
            int compare = ComparePoints(left.SpawnPoint, right.SpawnPoint);
            if (compare != 0)
                return compare;

            return left.ObjectID.CompareTo(right.ObjectID);
        }

        private static int ComparePoints(Point3D left, Point3D right)
        {
            int compare = left.X.CompareTo(right.X);
            if (compare != 0)
                return compare;

            compare = left.Y.CompareTo(right.Y);
            if (compare != 0)
                return compare;

            return left.Z.CompareTo(right.Z);
        }
    }

    public class OFTeleporter : GameNPC
    {
        private const int InitialCeremonyDelayMilliseconds = 20000;
        private const int CeremonyEffectToCastDelayMilliseconds = 6000;
        private const int CastToTeleportDelayMilliseconds = 5250;
        private const int SecondaryEffectOffsetMilliseconds = 40000;
        private const int CeremonyVisualSpellId = 4310;

        private int ReportInterval = ServerProperties.Properties.OF_REPORT_INTERVAL;

        private const string HadrianID = "hadrian_necklace";
        private const string EmainID = "emain_necklace";
        private const string OdinID = "odin_necklace";
        private const string VindsaulID = "vindsaul_necklace";
        private const string CainID = "druimcain_necklace";
        private const string SnowdoniaID = "snowdonia_necklace";
        private const string HomeID = "home_necklace";
        private const string HomeRealmID = "home_realm_necklace";
        private const string CityID = "city_necklace";
        private const string KeepID = "keep_necklace";
        private const string AlbionHousingEntID = "housing_entrance_necklace";
        private const string HiberniaHousingEntID = "housing_entrance_necklace";
        private const string MidgardHousingEntID = "housing_entrance_necklace";
        private const string GuildHouseID = "guild_house_necklace";
        private const string HearthBindID = "hearth_bind_necklace";
        private const string PersonalHouseID = "personal_house_necklace";
        private const string BattlegroundsID = "battlegrounds_necklace";
        private const string DarknessFallsID = "df_necklace";
        private const string DarknessSealsPortID = "darkness_seals_port";
        private static readonly int[] AlbionKeepIds = { 55, 56, 51 };
        private static readonly int[] MidgardKeepIds = { 81, 80, 79 };
        private static readonly int[] HiberniaKeepIds = { 105, 106, 103 };

        private IList<OFAssistant> _assistants;
        private IList<OFAssistant> Assistants
        {
            get
            {
                if (_assistants == null)
                {
                    _assistants = new List<OFAssistant>();
                    foreach (GameNPC assistant in GetNPCsInRadius(5000))
                    {
                        if (assistant is OFAssistant ofAssistant
                            && ofAssistant.Realm == Realm
                            && ofAssistant.CurrentRegionID == CurrentRegionID)
                        {
                            _assistants.Add(ofAssistant);
                        }
                    }
                }
                return _assistants;
            }
        }

        private static Spell PORT_SPELL;
        private static Spell SECOND_PORT_SPELL;
        private static Spell _ceremonyVisualSpell;
        private ECSGameTimer _primaryEffectTimer;
        private ECSGameTimer castTimer;
        private ECSGameTimer _primaryTeleportTimer;
        private ECSGameTimer _secondaryEffectTimer;
        private ECSGameTimer followupTimer;
        private ECSGameTimer _secondaryTeleportTimer;
        private ECSGameTimer _assistantStartWalkTimer;
        private long _nextPrimaryEffectTick;
        private long _nextSecondaryEffectTick;

        public void CastEffect()
        {
            Spell spell = GetCeremonyVisualSpell();
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                player.Out.SendSpellCastAnimation(this, CeremonyVisualSpellId, 40);
            }

            new ECSGameTimer(this, SendDelayedCeremonyEffectAnimationCallback, 4000);
        }

        private static Spell GetCeremonyVisualSpell()
        {
            _ceremonyVisualSpell ??= SkillBase.GetSpellByID(CeremonyVisualSpellId);
            return _ceremonyVisualSpell;
        }

        private int SendDelayedCeremonyEffectAnimationCallback(ECSGameTimer timer)
        {
            Spell spell = GetCeremonyVisualSpell();
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                player.Out.SendSpellEffectAnimation(this, this, spell.ClientEffect, 0, false, 1);
            }

            return 0;
        }

        private int SendDelayedPortSpellEffectAnimationCallback(ECSGameTimer timer)
        {
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                player.Out.SendSpellEffectAnimation(this, this, PORT_SPELL.ClientEffect, 0, false, 1);
            }

            return 0;
        }

        private int SendDelayedSecondPortSpellEffectAnimationCallback(ECSGameTimer timer)
        {
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                player.Out.SendSpellEffectAnimation(this, this, SECOND_PORT_SPELL.ClientEffect, 0, false, 1);
            }

            return 0;
        }

        public void StartTeleporting()
        {
            long currentTime = GameLoop.GameLoopTime;

            if (HasPendingCeremony(currentTime))
                return;

            ScheduleCeremonyCycle(currentTime + InitialCeremonyDelayMilliseconds);
        }

        public void ForceStartCeremonyCycle()
        {
            ScheduleCeremonyCycle(GameLoop.GameLoopTime + InitialCeremonyDelayMilliseconds);
        }

        public string GetCeremonyDebugInfo()
        {
            long currentTime = GameLoop.GameLoopTime;
            return $"primaryEffect={_nextPrimaryEffectTick} primaryCast={castTimer?.NextTick ?? 0} secondaryEffect={_nextSecondaryEffectTick} secondaryCast={followupTimer?.NextTick ?? 0} " +
                   $"timeToPrimary={(_nextPrimaryEffectTick > 0 ? _nextPrimaryEffectTick - currentTime : 0)} timeToSecondary={(_nextSecondaryEffectTick > 0 ? _nextSecondaryEffectTick - currentTime : 0)} intervalMs={(long)ReportInterval * 1000}";
        }

        private bool HasPendingCeremony(long currentTime)
        {
            return _primaryEffectTimer != null
                || castTimer != null
                || _primaryTeleportTimer != null
                || _secondaryEffectTimer != null
                || followupTimer != null
                || _secondaryTeleportTimer != null
                || _nextPrimaryEffectTick > currentTime
                || _nextSecondaryEffectTick > currentTime;
        }

        private void ScheduleCeremonyCycle(long primaryEffectTick)
        {
            StopCeremonyTimers();

            long currentTime = GameLoop.GameLoopTime;
            long primaryCastTick = primaryEffectTick + CeremonyEffectToCastDelayMilliseconds;
            long secondaryEffectTick = primaryEffectTick + SecondaryEffectOffsetMilliseconds;
            long secondaryCastTick = secondaryEffectTick + CeremonyEffectToCastDelayMilliseconds;

            _nextPrimaryEffectTick = primaryEffectTick;
            _nextSecondaryEffectTick = secondaryEffectTick;

            _primaryEffectTimer = new ECSGameTimer(this, SynchronizedEffectCallback, GetSafeDelayMilliseconds(primaryEffectTick - currentTime));
            castTimer = new ECSGameTimer(this, CastTimerCallback, GetSafeDelayMilliseconds(primaryCastTick - currentTime));
            _secondaryEffectTimer = new ECSGameTimer(this, SecondarySynchronizedEffectCallback, GetSafeDelayMilliseconds(secondaryEffectTick - currentTime));
            followupTimer = new ECSGameTimer(this, CastTimerCallback, GetSafeDelayMilliseconds(secondaryCastTick - currentTime));
        }

        private static int GetSafeDelayMilliseconds(long delayMilliseconds)
        {
            if (delayMilliseconds <= 0)
                return 0;

            return delayMilliseconds >= int.MaxValue ? int.MaxValue : (int)delayMilliseconds;
        }

        private int CastTimerCallback(ECSGameTimer selfRegenerationTimer)
        {
            OFTeleporter ofTel = this;

            if (selfRegenerationTimer == castTimer)
            {
                ofTel.CastSpell(PORT_SPELL, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), false);
                new ECSGameTimer(this, SendDelayedPortSpellEffectAnimationCallback, 5000);

                castTimer = null;
                _primaryTeleportTimer = new ECSGameTimer(this, (timer) =>
                {
                    _primaryTeleportTimer = null;
                    NecklaceTeleport(false);
                    return 0;
                }, CastToTeleportDelayMilliseconds);
            }
            else if (selfRegenerationTimer == followupTimer)
            {
                ofTel.CastSpell(SECOND_PORT_SPELL, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), false);
                new ECSGameTimer(this, SendDelayedSecondPortSpellEffectAnimationCallback, 5000);

                followupTimer = null;
                _secondaryTeleportTimer = new ECSGameTimer(this, (timer) =>
                {
                    _secondaryTeleportTimer = null;
                    NecklaceTeleport(true);
                    return 0;
                }, CastToTeleportDelayMilliseconds);
            }

            return 0;
        }

        private int SynchronizedEffectCallback(ECSGameTimer timer)
        {
            _primaryEffectTimer = null;

            foreach (OFAssistant assi in Assistants)
            {
                assi.CastEffect();
            }
            CastEffect();
            return 0;
        }

        private int SecondarySynchronizedEffectCallback(ECSGameTimer timer)
        {
            _secondaryEffectTimer = null;

            foreach (OFAssistant assi in Assistants)
            {
                assi.CastEffect();
            }
            CastEffect();
            return 0;
        }

        private void StopCeremonyTimers()
        {
            _primaryEffectTimer?.Stop();
            _primaryEffectTimer = null;

            castTimer?.Stop();
            castTimer = null;

            _primaryTeleportTimer?.Stop();
            _primaryTeleportTimer = null;

            _secondaryEffectTimer?.Stop();
            _secondaryEffectTimer = null;

            followupTimer?.Stop();
            followupTimer = null;

            _secondaryTeleportTimer?.Stop();
            _secondaryTeleportTimer = null;

            _assistantStartWalkTimer?.Stop();
            _assistantStartWalkTimer = null;
        }

        private void NecklaceTeleport(bool secondaryCeremony)
        {
            foreach (GamePlayer player in GetPlayersInRadius(400)) // 400 = same size of platform, when npc in middle
            {
                GameLocation PortLocation = null;
                DbInventoryItem medallion = player.Inventory.GetItem(eInventorySlot.Mythical);


                switch (player.Realm)
                {
                    case eRealm.Albion:
                        if (medallion != null)
                        {
                            switch (medallion.Id_nb)
                            {
                                case OdinID:
                                    PortLocation = new GameLocation("Odin Alb", (int)ERegion.MidgardMainland, 596364, 631509, 5971);
                                    break;
                                case EmainID:
                                    PortLocation = new GameLocation("Emain Alb", (int)ERegion.HiberniaMainland, 475835, 343661, 4080);
                                    break;
                                case SnowdoniaID:
                                    PortLocation = new GameLocation("Snowdonia Alb", (int)ERegion.AlbionMainland, 527608, 358918, 3083);
                                    break;
                                case HomeRealmID:
                                    if (player.CurrentRegionID == (int)ERegion.AlbionMainland && (FrontierPortalService.AlbPrimaryActive || FrontierPortalService.AlbSecondaryActive))
                                        PortLocation = FrontierPortalService.AlbPrimaryActive ? FrontierPortalService.AlbPrimaryLocation : FrontierPortalService.AlbSecondaryLocation;
                                    else
                                        PortLocation = new GameLocation("Home Realm Alb", (int)ERegion.AlbionMainland, 604013, 353126, 5080, 2746);
                                    break;
                                case HomeID:
                                    PortLocation = new GameLocation("Home Alb", (int)ERegion.AlbionMainland, 584285, 477200, 2600);
                                    break;
                                case CityID:
                                    PortLocation = new GameLocation("City Alb", 10, 36226, 29820, 7971);
                                    break;
                                case KeepID:
                                    if (!IsAllowedToKeepJump(player))
                                    {
                                        break;
                                    }
                                    PortLocation = new GameLocation("Caer Berkstead", (int)ERegion.AlbionMainland, 584271, 390681, 5848, 2160);
                                    break;
                                case BattlegroundsID:
                                    // Get battleground info from database to check restrictions
                                    DbBattleground battleground = GameServer.KeepManager.GetBattleground(299); // Thidranki BT
                                    if (player.Client.Account.PrivLevel > 1)
                                    {
                                        // Staff members bypass all restrictions
                                        PortLocation = new GameLocation("Old Thidranki Alb", 238, 554222, 635086, 5466, 2069);
                                    }
                                    else if (battleground != null)
                                    {
                                        // Check level and realm rank restrictions from battleground table
                                        if (player.Level >= battleground.MinLevel && player.Level <= battleground.MaxLevel &&
                                            player.RealmLevel <= battleground.MaxRealmLevel)
                                        {
                                            PortLocation = new GameLocation("Old Thidranki Alb", 238, 554222, 635086, 5466, 2069);
                                        }
                                        else
                                        {
                                            player.Out.SendMessage("You don't meet the requirements to enter this battleground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                        }
                                    }
                                    else
                                    {
                                        // Battleground not found in database - send error message
                                        player.Out.SendMessage("BG NOT FOUND: You cannot port to battleground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    }
                                    break;
                                case DarknessFallsID:
                                case DarknessSealsPortID:
                                    PortLocation = new GameLocation("DF Alb", 249, 31670, 27908, 22893);
                                    break;
                                case AlbionHousingEntID:
                                    PortLocation = new GameLocation("Housing Entrance Alb", 2, 584736, 561341, 3576, 2268);
                                    break;
                                case PersonalHouseID:
                                    House house = HouseMgr.GetHouseByPlayer(player);
                                    if (house == null)
                                    {
                                        goto case AlbionHousingEntID; // Fall through, port to housing entrance.
                                    }
                                    PortLocation = house.OutdoorJumpPoint;
                                    break;
                                case GuildHouseID:
                                    House guildHouse = HouseMgr.GetGuildHouseByPlayer(player);
                                    if (guildHouse == null)
                                    {
                                        goto case AlbionHousingEntID; // Fall through, port to housing entrance.
                                    }
                                    PortLocation = guildHouse.OutdoorJumpPoint;
                                    break;
                                case HearthBindID:
                                    if (!(player.BindHouseRegion > 0))
                                    {
                                        SayTo(player, "Sorry, you haven't set any house bind point yet.");
                                        goto case AlbionHousingEntID;
                                    }

                                    // Check if the house at the player's house bind location still exists
                                    var houses = HouseMgr.GetHousesCloseToSpot(
                                        (ushort) player.BindHouseRegion,
                                        player.BindHouseXpos, player.BindHouseYpos, 700);
                                    if (houses.Count == 0)
                                    {
                                        SayTo(player, "I'm afraid I can't teleport you to your hearth since the house at your house bind location has been torn down.");
                                        goto case AlbionHousingEntID;
                                    }

                                    // Check if the house at the player's house bind location contains a bind stone
                                    House targetHouse = houses[0];
                                    var hookpointItems = targetHouse.HousePointItems;
                                    Boolean hasBindstone = false;

                                    foreach (KeyValuePair<uint, DbHouseHookPointItem> targetHouseItem in hookpointItems)
                                    {
                                        if (((GameObject)targetHouseItem.Value.GameObject).GetName(0, false).ToLower().EndsWith("bindstone"))
                                        {
                                            hasBindstone = true;
                                            break;
                                        }
                                    }

                                    if (!hasBindstone)
                                    {
                                        SayTo(player, "I'm sorry to tell that the bindstone of your current house bind location has been removed, so I'm not able to teleport you there.");
                                        goto case AlbionHousingEntID;
                                    }

                                    if (!targetHouse.CanBindInHouse(player))
                                    {
                                        SayTo(player, "You're no longer allowed to bind at the house bindstone you've previously chosen, hence I'm not allowed to teleport you there.");
                                        goto case AlbionHousingEntID;
                                    }

                                    PortLocation = targetHouse.OutdoorJumpPoint;
                                    break;
                            }
                        }
                        break;
                    case eRealm.Midgard:
                        if (medallion != null)
                        {
                            switch (medallion.Id_nb)
                            {
                                case HadrianID:
                                    PortLocation = new GameLocation("Hadrian Mid", (int)ERegion.AlbionMainland, 655200, 293217, 4879);
                                    break;
                                case EmainID:
                                    PortLocation = new GameLocation("Emain Mid", (int)ERegion.HiberniaMainland, 474107, 295199, 3871);
                                    break;
                                case VindsaulID:
                                    PortLocation = new GameLocation("Vindsaul Faste Mid", (int)ERegion.MidgardMainland, 704916, 738544, 5704);
                                    break;
                                case HomeRealmID:
                                    if (player.CurrentRegionID == (int)ERegion.MidgardMainland && (FrontierPortalService.MidPrimaryActive || FrontierPortalService.MidSecondaryActive))
                                        PortLocation = FrontierPortalService.MidPrimaryActive ? FrontierPortalService.MidPrimaryLocation : FrontierPortalService.MidSecondaryLocation;
                                    else
                                        PortLocation = new GameLocation("Home Realm Mid", (int)ERegion.MidgardMainland, 654627, 623113, 7759, 1386);
                                    break;
                                case HomeID:
                                    PortLocation = new GameLocation("Home Mid", (int)ERegion.MidgardMainland, 766811, 669605, 5736);
                                    break;
                                case CityID:
                                    PortLocation = new GameLocation("City Mid", 101, 31746, 27429, 8792);
                                    break;
                                case KeepID:
                                    if (!IsAllowedToKeepJump(player))
                                    {
                                        break;
                                    }
                                    PortLocation = new GameLocation("Glenlock Faste", (int)ERegion.MidgardMainland, 707024, 657565, 5184, 2050);
                                    break;
                                case BattlegroundsID:
                                    // Get battleground info from database to check restrictions
                                    DbBattleground battleground = GameServer.KeepManager.GetBattleground(299); // Thidranki BT
                                    if (player.Client.Account.PrivLevel > 1)
                                    {
                                        // Staff members bypass all restrictions
                                        PortLocation = new GameLocation("Old Thidranki Mid", 238, 570761, 605899, 5760, 649);
                                    }
                                    else if (battleground != null)
                                    {
                                        // Check level and realm rank restrictions from battleground table
                                        if (player.Level >= battleground.MinLevel && player.Level <= battleground.MaxLevel && player.RealmLevel <= battleground.MaxRealmLevel)
                                        {
                                            PortLocation = new GameLocation("Old Thidranki Mid", 238, 570761, 605899, 5760, 649);
                                        }
                                        else
                                        {
                                            player.Out.SendMessage("You don't meet the requirements to enter this battleground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                        }
                                    }
                                    else
                                    {
                                        // Battleground not found in database - send error message
                                        player.Out.SendMessage("BG NOT FOUND: You cannot port to battleground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    }
                                    break;
                                case DarknessFallsID:
                                case DarknessSealsPortID:
                                    PortLocation = new GameLocation("DF Mid", 249, 18584, 18887, 22892);
                                    break;
                                case MidgardHousingEntID:
                                    PortLocation = new GameLocation("Housing Entrance Mid", 102, 526776, 561737, 3634, 3971);
                                    break;
                                case PersonalHouseID:
                                    House house = HouseMgr.GetHouseByPlayer(player);
                                    if (house == null)
                                    {
                                        goto case MidgardHousingEntID; // Fall through, port to housing entrance.
                                    }
                                    PortLocation = house.OutdoorJumpPoint;
                                    break;
                                case GuildHouseID:
                                    House guildHouse = HouseMgr.GetGuildHouseByPlayer(player);
                                    if (guildHouse == null)
                                    {
                                        goto case MidgardHousingEntID; // Fall through, port to housing entrance.
                                    }
                                    PortLocation = guildHouse.OutdoorJumpPoint;
                                    break;
                                case HearthBindID:
                                    if (!(player.BindHouseRegion > 0))
                                    {
                                        SayTo(player, "Sorry, you haven't set any house bind point yet.");
                                        goto case MidgardHousingEntID;
                                    }

                                    // Check if the house at the player's house bind location still exists
                                    var houses = HouseMgr.GetHousesCloseToSpot(
                                        (ushort) player.BindHouseRegion,
                                        player.BindHouseXpos, player.BindHouseYpos, 700);
                                    if (houses.Count == 0)
                                    {
                                        SayTo(player, "I'm afraid I can't teleport you to your hearth since the house at your house bind location has been torn down.");
                                        goto case MidgardHousingEntID;
                                    }

                                    // Check if the house at the player's house bind location contains a bind stone
                                    House targetHouse = houses[0];
                                    var hookpointItems = targetHouse.HousePointItems;
                                    Boolean hasBindstone = false;

                                    foreach (KeyValuePair<uint, DbHouseHookPointItem> targetHouseItem in hookpointItems)
                                    {
                                        if (((GameObject)targetHouseItem.Value.GameObject).GetName(0, false).ToLower().EndsWith("bindstone"))
                                        {
                                            hasBindstone = true;
                                            break;
                                        }
                                    }

                                    if (!hasBindstone)
                                    {
                                        SayTo(player, "I'm sorry to tell that the bindstone of your current house bind location has been removed, so I'm not able to teleport you there.");
                                        goto case MidgardHousingEntID;
                                    }

                                    if (!targetHouse.CanBindInHouse(player))
                                    {
                                        SayTo(player, "You're no longer allowed to bind at the house bindstone you've previously chosen, hence I'm not allowed to teleport you there.");
                                        goto case MidgardHousingEntID;
                                    }

                                    PortLocation = targetHouse.OutdoorJumpPoint;
                                    break;
                            }
                        }
                        break;
                    case eRealm.Hibernia:
                        if (medallion != null)
                        {
                            switch (medallion.Id_nb)
                            {
                                case OdinID:
                                    PortLocation = new GameLocation("Odin Hib", (int)ERegion.MidgardMainland, 596055, 581400, 6031);
                                    break;
                                case HadrianID:
                                    PortLocation = new GameLocation("Hadrian Hib", (int)ERegion.AlbionMainland, 605743, 293676, 4839);
                                    break;
                                case CainID:
                                    PortLocation = new GameLocation("Druim Cain Hib", (int)ERegion.HiberniaMainland, 421788, 486493, 1824);
                                    break;
                                case HomeRealmID:
                                    if (player.CurrentRegionID == (int)ERegion.HiberniaMainland && (FrontierPortalService.HibPrimaryActive || FrontierPortalService.HibSecondaryActive))
                                        PortLocation = FrontierPortalService.HibPrimaryActive ? FrontierPortalService.HibPrimaryLocation : FrontierPortalService.HibSecondaryLocation;
                                    else
                                        PortLocation = new GameLocation("Home Realm Hib", (int)ERegion.HiberniaMainland, 426159, 341332, 2406, 2509);
                                    break;
                                case HomeID:
                                    PortLocation = new GameLocation("Home Hib", (int)ERegion.HiberniaMainland, 334386, 420071, 5184);
                                    break;
                                case CityID:
                                    PortLocation = new GameLocation("City Hib", 201, 34140, 32058, 8047);
                                    break;
                                case KeepID:
                                    if (!IsAllowedToKeepJump(player))
                                    {
                                        break;
                                    }
                                    PortLocation = new GameLocation("Dun nGed", (int)ERegion.HiberniaMainland, 397316, 399496, 4328, 3030);
                                    break;
                                case BattlegroundsID:
                                    // Get battleground info from database to check restrictions
                                    DbBattleground battleground = GameServer.KeepManager.GetBattleground(299); // Thidranki BT
                                    if (player.Client.Account.PrivLevel > 1)
                                    {
                                        // Staff members bypass all restrictions
                                        PortLocation = new GameLocation("Old Thidranki Hib", 238, 533604, 599349, 5808, 3530);
                                    }
                                    else if (battleground != null)
                                    {
                                        // Check level and realm rank restrictions from battleground table
                                        if (player.Level >= battleground.MinLevel && player.Level <= battleground.MaxLevel &&
                                            player.RealmLevel <= battleground.MaxRealmLevel)
                                        {
                                            PortLocation = new GameLocation("Old Thidranki Hib", 238, 533604, 599349, 5808, 3530);
                                        }
                                        else
                                        {
                                            player.Out.SendMessage("You don't meet the requirements to enter this battleground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                        }
                                    }
                                    else
                                    {
                                        // Battleground not found in database - send error message
                                        player.Out.SendMessage("BG NOT FOUND: You cannot port to battleground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    }
                                    break;
                                case DarknessFallsID:
                                case DarknessSealsPortID:
                                    PortLocation = new GameLocation("DF Hib", 249, 46385, 40298, 21357);
                                    break;
                                case HiberniaHousingEntID:
                                    PortLocation = new GameLocation("Housing Entrance Hib", 202, 555117, 526463, 3012, 1045);
                                    break;
                                case PersonalHouseID:
                                    House house = HouseMgr.GetHouseByPlayer(player);
                                    if (house == null)
                                    {
                                        goto case HiberniaHousingEntID; // Fall through, port to housing entrance.
                                    }
                                    PortLocation = house.OutdoorJumpPoint;
                                    break;
                                case GuildHouseID:
                                    House guildHouse = HouseMgr.GetGuildHouseByPlayer(player);
                                    if (guildHouse == null)
                                    {
                                        goto case HiberniaHousingEntID; // Fall through, port to housing entrance.
                                    }
                                    PortLocation = guildHouse.OutdoorJumpPoint;
                                    break;
                                case HearthBindID:
                                    if (!(player.BindHouseRegion > 0))
                                    {
                                        SayTo(player, "Sorry, you haven't set any house bind point yet.");
                                        goto case HiberniaHousingEntID;
                                    }

                                    // Check if the house at the player's house bind location still exists
                                    var houses = HouseMgr.GetHousesCloseToSpot(
                                        (ushort) player.BindHouseRegion,
                                        player.BindHouseXpos, player.BindHouseYpos, 700);
                                    if (houses.Count == 0)
                                    {
                                        SayTo(player, "I'm afraid I can't teleport you to your hearth since the house at your house bind location has been torn down.");
                                        goto case HiberniaHousingEntID;
                                    }

                                    // Check if the house at the player's house bind location contains a bind stone
                                    House targetHouse = houses[0];
                                    var hookpointItems = targetHouse.HousePointItems;
                                    Boolean hasBindstone = false;

                                    foreach (KeyValuePair<uint, DbHouseHookPointItem> targetHouseItem in hookpointItems)
                                    {
                                        if (((GameObject)targetHouseItem.Value.GameObject).GetName(0, false).ToLower().EndsWith("bindstone"))
                                        {
                                            hasBindstone = true;
                                            break;
                                        }
                                    }

                                    if (!hasBindstone)
                                    {
                                        SayTo(player, "I'm sorry to tell that the bindstone of your current house bind location has been removed, so I'm not able to teleport you there.");
                                        goto case HiberniaHousingEntID;
                                    }

                                    if (!targetHouse.CanBindInHouse(player))
                                    {
                                        SayTo(player, "You're no longer allowed to bind at the house bindstone you've previously chosen, hence I'm not allowed to teleport you there.");
                                        goto case HiberniaHousingEntID;
                                    }

                                    PortLocation = targetHouse.OutdoorJumpPoint;
                                    break;
                            }
                        }
                        break;
                }

                if (PortLocation != null)
                {
                    if (Properties.REALM_SWITCHING_ENABLED)
                    {
                        // Get the target zone
                        Zone targetZone = WorldMgr.GetRegion(PortLocation.RegionID)?.GetZone(PortLocation.X, PortLocation.Y);

                        // Check if target is RvR zone and player cannot access it
                        if (targetZone != null && targetZone.IsRvR && !RealmSwitchingTimer.CanAccessRvR(player))
                        {
                            double timeLeft = RealmSwitchingTimer.GetTimeLeftOnTimer(player);
                            string message = string.Format(Properties.REALM_SWITCH_RVR_DENIED_MESSAGE, Math.Ceiling(timeLeft));

                            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            player.Out.SendMessage("You cannot enter this RvR zone due to realm switching restrictions.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);


                            if (Properties.LOG_REALM_SWITCHING)
                            {
                                log.Info($"Player {player.Name} denied access to RvR zone via zonepoint due to realm switching timer");
                            }

                            // Skip only this player so one blocked account doesn't cancel the whole pad teleport.
                            continue;
                        }
                    }

                    player.Inventory.RemoveItem(medallion);
                    player.MoveTo(PortLocation);
                }
            }

            if (!secondaryCeremony)
                return;

            long nextCeremonyEffectTick = GameLoop.GameLoopTime + (long)ReportInterval * 1000;

            ScheduleCeremonyCycle(nextCeremonyEffectTick);
            _assistantStartWalkTimer?.Stop();
            _assistantStartWalkTimer = new ECSGameTimer(this, timer =>
            {
                _assistantStartWalkTimer = null;

                foreach (OFAssistant assistant in Assistants)
                {
                    assistant.StartIdleWalkPath(nextCeremonyEffectTick);
                }

                return 0;
            }, 1000);
        }

        public override bool AddToWorld()
        {
            if (Brain is not MainTeleporterBrain)
                SetOwnBrain(new MainTeleporterBrain());

            if (!base.AddToWorld())
                return false;

            if (PORT_SPELL == null)
            {
                PORT_SPELL = new Spell(new DbSpell
                {
                    ClientEffect = 4369,
                    CastTime = 5,
                    Icon = 4369,
                    Duration = 0,
                    Target = eSpellTarget.SELF.ToString(),
                    Type = eSpellType.SpecArmorFactorBuff.ToString(),
                    Name = "TELEPORTER_EFFECT",
                    RecastDelay = 0 
                }, 0);
            }
            
            if (SECOND_PORT_SPELL == null)
            {
                SECOND_PORT_SPELL = new Spell(new DbSpell
                {
                    ClientEffect = 4369,
                    CastTime = 5,
                    Icon = 4369,
                    Duration = 0,
                    Target = eSpellTarget.SELF.ToString(),
                    Type = eSpellType.SpecArmorFactorBuff.ToString(),
                    Name = "TELEPORTER_EFFECT",
                    RecastDelay = 0
                }, 0);
            }

            if (Realm == eRealm.None)
                Realm = eRealm.Albion;

            Level = 100;

            switch (Realm)
            {
                case eRealm.Albion:
                    Name = "Master Visur";
                    Model = 63;
                    LoadEquipmentTemplateFromDatabase("visur");
                    break;
                case eRealm.Hibernia:
                    Name = "Glasny";
                    Model = 342;
                    SetEquipmentTemplateForHibernia();
                    break;
                case eRealm.Midgard:
                    Name = "Stor Gothi Annark";
                    Model = 153;
                    SetEquipmentTemplateForMidgard();
                    break;
            }

            BroadcastLivingEquipmentUpdate();

            return true;
        }

        public override bool RemoveFromWorld()
        {
            StopCeremonyTimers();
            _nextPrimaryEffectTick = 0;
            _nextSecondaryEffectTick = 0;

            _assistants = null;

            return base.RemoveFromWorld();
        }

        private void SetEquipmentTemplateForHibernia()
        {
            GameNpcInventoryTemplate template = new GameNpcInventoryTemplate();
            template.AddNPCEquipment(eInventorySlot.TorsoArmor, 66, 7);
            template.AddNPCEquipment(eInventorySlot.HandsArmor, 381);
            template.AddNPCEquipment(eInventorySlot.FeetArmor, 402);
            Inventory = template.CloseTemplate();
        }

        private void SetEquipmentTemplateForMidgard()
        {
            GameNpcInventoryTemplate template = new GameNpcInventoryTemplate();
            template.AddNPCEquipment(eInventorySlot.Cloak, 57, 26);
            template.AddNPCEquipment(eInventorySlot.TorsoArmor, 245, 26);
            template.AddNPCEquipment(eInventorySlot.LegsArmor, 246, 26);
            template.AddNPCEquipment(eInventorySlot.HandsArmor, 248, 26);
            template.AddNPCEquipment(eInventorySlot.FeetArmor, 249, 26);
            Inventory = template.CloseTemplate();
        }

        private bool IsAllowedToKeepJump(GamePlayer player)
        {
            int[] keepIds = player.Realm switch
            {
                eRealm.Albion => AlbionKeepIds,
                eRealm.Midgard => MidgardKeepIds,
                eRealm.Hibernia => HiberniaKeepIds,
                _ => null
            };

            if (keepIds == null)
                return false;

            foreach (int keepId in keepIds)
            {
                var keep = GameServer.KeepManager.GetKeepByID(keepId);
                if (keep == null || keep.Realm != player.Realm || keep.InCombat)
                    return false;
            }

            return true;
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player) || GameRelic.IsPlayerCarryingRelic(player) || player == null || (player.Realm != this.Realm && player.Client.Account.PrivLevel == 1))
                return false;

            TurnTo(player, 600);
            StartTeleporting();

            long currentTime = GameLoop.GameLoopTime;
            long timeToPortSpell = _nextPrimaryEffectTick - currentTime;
            long timeToSecondPortSpell = _nextSecondaryEffectTick - currentTime;
            
            const long beforeWindow = 12000; // 11 seconds before in milliseconds
            const long afterWindow = 9000;  // 9 seconds after in milliseconds

            if (timeToPortSpell <= afterWindow && timeToPortSpell >= -beforeWindow)
            {
                return false;
            }

            if (timeToSecondPortSpell <= afterWindow && timeToSecondPortSpell >= -beforeWindow)
            {
                return false;
            }

            bool primaryUpcoming = timeToPortSpell > afterWindow;
            bool secondaryUpcoming = timeToSecondPortSpell > afterWindow;

            long nextEventDelay;
            bool useSecondaryMessage;

            if (primaryUpcoming && secondaryUpcoming)
            {
                useSecondaryMessage = timeToSecondPortSpell < timeToPortSpell;
                nextEventDelay = useSecondaryMessage ? timeToSecondPortSpell : timeToPortSpell;
            }
            else if (secondaryUpcoming)
            {
                useSecondaryMessage = true;
                nextEventDelay = timeToSecondPortSpell;
            }
            else
            {
                useSecondaryMessage = false;
                nextEventDelay = Math.Max(0, timeToPortSpell);
            }

            long minutesToNextEvent = (nextEventDelay / 1000) / 60;
            long secondsToNextEvent = (nextEventDelay / 1000) % 60;

            string nextSpellMessage;
            if (useSecondaryMessage)
            {
                nextSpellMessage = $"Hello Adventurer, our secondary portal ceremony starts in {(minutesToNextEvent > 0 ? $"{minutesToNextEvent} minutes " : "")}{secondsToNextEvent} seconds.";
            }
            else
            {
                nextSpellMessage = $"Hello Adventurer, our next portal ceremony starts in {(minutesToNextEvent > 0 ? $"{minutesToNextEvent} minutes " : "")}{secondsToNextEvent} seconds.";
            }
            
            string reinforcementText = "";
                
            switch (player.Realm)
            {
                case eRealm.Albion:
                    reinforcementText = FrontierPortalService.AlbPrimaryActive
                        ? "Hadrian's Wall (Primary)"
                        : FrontierPortalService.AlbSecondaryActive
                            ? "Pennine Mountains (Secondary)"
                            : "Unavailable";
                    break;
                case eRealm.Midgard:
                    reinforcementText = FrontierPortalService.MidPrimaryActive
                        ? "Odin's Gate (Primary)"
                        : FrontierPortalService.MidSecondaryActive
                            ? "Jamtland Mountains (Secondary)"
                            : "Unavailable";
                    break;
                case eRealm.Hibernia:
                    reinforcementText = FrontierPortalService.HibPrimaryActive
                        ? "Emain Macha (Primary)"
                        : FrontierPortalService.HibSecondaryActive
                            ? "Breifine (Secondary)"
                            : "Unavailable";
                    break;
            }
            
            // Display message in the player's combat log
            player.Out.SendMessage(nextSpellMessage, eChatType.CT_System, eChatLoc.CL_ChatWindow);
            player.Out.SendMessage($"Our current home reinforcement location is: {reinforcementText}", eChatType.CT_System, eChatLoc.CL_ChatWindow);
            return true;
        }
    }
    public class MainTeleporterBrain : StandardMobBrain
    {
        public override void Think()
        {
            OFTeleporter teleporter = Body as OFTeleporter;
            if (teleporter == null)
                return;

            if (teleporter.IsCasting)
                return;

            foreach (var effect in teleporter.EffectList)
            {
                if (effect.Name == "TELEPORTER_EFFECT")
                    return;
            }

            teleporter.StartTeleporting();
        }
    }

    public class AssistantTeleporterBrain : StandardMobBrain
    {
        public override bool OnPathPointReached(PathPoint pathPoint)
        {
            return Body is OFAssistant assistant && assistant.HandlePathPointReached(pathPoint);
        }

        public override void Think()
        {
            if (Body is OFAssistant assistant)
            {
                assistant.ThinkPathing();
            }
        }
    }
}
