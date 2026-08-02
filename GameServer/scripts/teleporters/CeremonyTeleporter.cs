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
    // Platform teleporter logic
    // Coordinates are based of old models
    // Made for Blackthorn DAoC
    public class OFCeremonyAssistant : GameNPC
    {
        public override bool IsVisibleToPlayers => true;

        private const short AssistantWalkSpeed = NpcMovementComponent.DEFAULT_WALK_SPEED;
        private const int AssistantFormationSpacingUnits = 125;
        private const ushort DoorOpenRange = 220;
        private const int DoorOpenFrontArcDegrees = 140;
        private const int SpawnArrivalRadius = 3;
        private const int ReturnArrivalAdvanceMilliseconds = 3000;
        private const int ReturnTimingSafetyBufferMilliseconds = 1000;
        private const int AssistantReverseCoordinationBufferMilliseconds = 3000;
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
            public string ReverseFormationTriggerName { get; init; }
            public string ReturnToSpawnTriggerName { get; init; }
            public AssistantRouteConfig[] Assistants { get; init; } = Array.Empty<AssistantRouteConfig>();
        }

        private static readonly Dictionary<eRealm, RealmAssistantPathConfig> RealmPathConfigs = new()
        {
            [eRealm.Albion] = new RealmAssistantPathConfig
            {
                ForwardPathID = "CastlePorterWalkUp",
                ReversePathID = "CastlePorterWalkDown",
                ReverseFormationTriggerName = "ofassistant_alb_first_room_break",
                ReturnToSpawnTriggerName = "ofassistant_platform_return",
                Assistants = new[]
                {
                    // First Room
                    // left back
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_alb_first_room_break",
                         StandLocation = new GameLocation("ofassistant_alb_first_room_right_back", 239, 585679, 478344, 3368, 1539)
                    },
                    // right back
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_alb_first_room_break",
                         StandLocation = new GameLocation("ofassistant_alb_first_room_left", 239, 585482, 478349, 3368, 2547)
                    },
                    // window
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_alb_first_room_break",
                         StandLocation = new GameLocation("ofassistant_alb_first_room_right_front", 239, 585488, 478038, 3368, 9)
                    },


                    // Second Room
                    // left back
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_alb_second_room_break",
                         StandLocation = new GameLocation("ofassistant_alb_second_room_right_back", 239, 584697, 478353, 3368, 1530)
                    },
                    // right back
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_alb_second_room_break",
                         StandLocation = new GameLocation("ofassistant_alb_second_room_left", 239, 584487, 478351, 3368, 2525)
                    },
                    // window
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_alb_second_room_break",
                         StandLocation = new GameLocation("ofassistant_alb_second_room_right_front", 239, 584684, 478033, 3368, 4086)
                    }
                }
            },
            [eRealm.Midgard] = new RealmAssistantPathConfig
            {
                ForwardPathID = "SvasudPorterWalkUp",
                ReversePathID = "SvasudPorterWalkDown",
                ReverseFormationTriggerName = "ofassistant_mid_first_room_break",
                ReturnToSpawnTriggerName = "ofassistant_platform_return",
                Assistants = new[]
                {
                    // First Room
                    // right left
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_mid_first_room_break",
                         StandLocation = new GameLocation("ofassistant_mid_first_room_right_back", 240, 765435, 670625, 6568, 1768)
                    },
                    // right right
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_mid_first_room_break",
                         StandLocation = new GameLocation("ofassistant_mid_first_room_left", 240, 765189, 670540, 6568, 2701)
                    },
                    // left
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_mid_first_room_break",
                         StandLocation = new GameLocation("ofassistant_mid_first_room_right_front", 240, 765411, 670307, 6568, 184)
                    },


                    // Second Room
                    // right left
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_mid_second_room_break",
                         StandLocation = new GameLocation("ofassistant_mid_second_room_right_back", 240, 766407, 670950, 6568, 1835)
                    },
                    // right right
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_mid_second_room_break",
                         StandLocation = new GameLocation("ofassistant_mid_second_room_left", 240, 766154, 670875, 6568, 2735)
                    },
                    // left
                    new AssistantRouteConfig
                     {
                         BreakTriggerName = "ofassistant_mid_second_room_break",
                         StandLocation = new GameLocation("ofassistant_mid_second_room_right_front", 240, 766378, 670641, 6568, 199)
                    }
                }
            },
            [eRealm.Hibernia] = new RealmAssistantPathConfig
            {
                ForwardPathID = "DLPorterWalkUp",
                ReversePathID = "DLPorterWalkDown",
                ReverseFormationTriggerName = "ofassistant_hib_first_room_break",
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
            WaitingToJoinForwardPath,
            WalkingToForwardPathEntry,
            WalkingAway,
            WaitingForCeremony,
            WalkingToStandPoint,
            WalkingToReversePathStart,
            WaitingToJoinReversePath,
            WalkingToRejoinPathPoint,
            WalkingBack,
            ReturningToSpawn
        }

        private AssistantPathState _pathState = AssistantPathState.Idle;
        private RealmAssistantPathConfig _resolvedRealmPathConfig;
        private AssistantRouteConfig _resolvedRouteConfig;
        private bool _routeConfigResolved;
        private OFCeremonyTeleporter _resolvedTeleporter;
        private PathPoint _resolvedForwardPathStartPoint;
        private bool _forwardPathStartPointResolved;
        private PathPoint _resolvedReverseFormationPathPoint;
        private bool _reverseFormationPathPointResolved;
        private PathPoint _resolvedReturnToSpawnPathPoint;
        private bool _returnToSpawnPathPointResolved;
        private Point3D _pendingReverseStagingPoint;
        private PathPoint _pendingRejoinPathPoint;
        private bool _pendingBreakOffAtPathPoint;
        private bool _pendingReturnToSpawnAtPathPoint;
        private long _nextCeremonyEffectTick;
        private ECSGameTimer _returnToCeremonyTimer;
        private ECSGameTimer _forwardPathJoinTimer;
        private ECSGameTimer _reversePathJoinTimer;
        private long _outboundWalkStartTick;
        private int _observedOutboundWalkMilliseconds;

        public override bool AddToWorld()
        {
            if (Brain is not AssistantCeremonyTeleporterBrain)
                SetOwnBrain(new AssistantCeremonyTeleporterBrain());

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
            _pendingReverseStagingPoint = null;
            _pendingRejoinPathPoint = null;
            StopForwardPathJoinTimer();
            StopReversePathJoinTimer();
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

            if (_pathState == AssistantPathState.Idle && IsAtConfiguredPosition(SpawnPoint, 25))
                return;

            StopReturnToCeremonyTimer();
            StopForwardPathJoinTimer();
            StopReversePathJoinTimer();
            _pendingBreakOffAtPathPoint = false;
            _pendingReturnToSpawnAtPathPoint = false;
            _pendingReverseStagingPoint = null;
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
            _pendingReverseStagingPoint = null;
            _pendingRejoinPathPoint = null;
            StopForwardPathJoinTimer();
            StopReversePathJoinTimer();
            StopReturnToCeremonyTimer();
            _outboundWalkStartTick = GameLoop.GameLoopTime;
            StartForwardPathInFormation();
        }

        public void StartCeremonyReturnPath()
        {
            PathPoint reverseFormationPathPoint = GetReverseFormationPathPoint();
            _pendingRejoinPathPoint = reverseFormationPathPoint;
            _pendingReverseStagingPoint = GetReverseFormationStagingPoint(reverseFormationPathPoint);

            if (_pendingReverseStagingPoint != null && !IsAtConfiguredPosition(_pendingReverseStagingPoint, 25))
            {
                ClearPathing();
                MoveToTarget(_pendingReverseStagingPoint, AssistantWalkSpeed);
                _pathState = AssistantPathState.WalkingToReversePathStart;
                return;
            }

            HoldUntilReverseFormationSlot();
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
                case AssistantPathState.WaitingToJoinForwardPath:
                    if (_forwardPathJoinTimer == null)
                        StartWalkingToForwardPathEntry();
                    break;
                case AssistantPathState.WalkingToForwardPathEntry:
                    if (IsWithinRadius(GetForwardPathStartPoint(), 10))
                        ContinueForwardPathFromStartPoint();
                    break;
                case AssistantPathState.WalkingAway:
                    if (!IsMovingOnPath && !IsMoving)
                    {
                        ClearPathing();
                        FinishWaitingAtPathEnd();
                    }
                    break;
                case AssistantPathState.WalkingToStandPoint:
                    if (!IsMoving && IsAtConfiguredPosition(GetRouteConfig()?.StandLocation, 25))
                    {
                        FinishWaitingAtStandPoint();
                    }
                    break;
                case AssistantPathState.WalkingToReversePathStart:
                    if (!IsMoving && IsAtConfiguredPosition(_pendingReverseStagingPoint, 25))
                        HoldUntilReverseFormationSlot();
                    break;
                case AssistantPathState.WaitingToJoinReversePath:
                    if (_reversePathJoinTimer == null)
                        HoldUntilReverseFormationSlot();
                    break;
                case AssistantPathState.WalkingToRejoinPathPoint:
                    if (_pendingRejoinPathPoint == null || IsWithinRadius(_pendingRejoinPathPoint, 10))
                    {
                        CurrentPathPoint = _pendingRejoinPathPoint;
                        _pendingReverseStagingPoint = null;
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
                    if (!IsMoving && IsAtConfiguredPosition(SpawnPoint, SpawnArrivalRadius))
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

                _pendingBreakOffAtPathPoint = false;
                StartWalkingToStandPoint();
                return true;
            }

            if (_pathState == AssistantPathState.WalkingBack)
            {
                string returnToSpawnTriggerName = GetReturnToSpawnTriggerName();
                if (string.IsNullOrEmpty(returnToSpawnTriggerName) || !string.Equals(pathPoint.TriggerName, returnToSpawnTriggerName, StringComparison.Ordinal))
                    return false;

                _pendingReturnToSpawnAtPathPoint = false;
                StartReturnToSpawn();
                return true;
            }

            return false;
        }

        public void TryOpenDoorsNearby()
        {
            foreach (GameDoorBase door in GetDoorsInRadius(DoorOpenRange))
            {
                if (door.State == eDoorState.Closed
                    && door.CanBeOpenedViaInteraction
                    && IsObjectInFront(door, DoorOpenFrontArcDegrees, 0))
                    door.Open(this);
            }
        }

        public bool ShouldTryOpenDoors()
        {
            return _pathState is AssistantPathState.WalkingToForwardPathEntry
                or AssistantPathState.WalkingAway
                or AssistantPathState.WalkingToStandPoint
                or AssistantPathState.WalkingToReversePathStart
                or AssistantPathState.WalkingToRejoinPathPoint
                or AssistantPathState.WalkingBack
                or AssistantPathState.ReturningToSpawn
                || IsMoving
                || IsMovingOnPath;
        }

        public bool HandleWalkArrival()
        {
            switch (_pathState)
            {
                case AssistantPathState.WalkingToForwardPathEntry:
                    if (IsWithinRadius(GetForwardPathStartPoint(), 10))
                    {
                        ContinueForwardPathFromStartPoint();
                        return true;
                    }

                    break;
                case AssistantPathState.WalkingToStandPoint:
                    if (IsAtConfiguredPosition(GetRouteConfig()?.StandLocation, 25))
                    {
                        FinishWaitingAtStandPoint();
                        return true;
                    }

                    break;
                case AssistantPathState.WalkingToReversePathStart:
                    if (IsAtConfiguredPosition(_pendingReverseStagingPoint, 25))
                    {
                        HoldUntilReverseFormationSlot();
                        return true;
                    }

                    break;
                case AssistantPathState.WalkingToRejoinPathPoint:
                    if (_pendingRejoinPathPoint == null || IsWithinRadius(_pendingRejoinPathPoint, 10))
                    {
                        CurrentPathPoint = _pendingRejoinPathPoint;
                        _pendingReverseStagingPoint = null;
                        _pendingRejoinPathPoint = null;
                        MoveOnPath(AssistantWalkSpeed);
                        _pathState = AssistantPathState.WalkingBack;
                        return true;
                    }

                    break;
                case AssistantPathState.ReturningToSpawn:
                    if (IsAtConfiguredPosition(SpawnPoint, SpawnArrivalRadius))
                    {
                        FinishAtSpawn();
                        return true;
                    }

                    break;
            }

            return false;
        }

        public bool IsReadyForReverseFormation()
        {
            if (_pathState != AssistantPathState.WaitingToJoinReversePath)
                return false;

            return IsAtConfiguredPosition(_pendingReverseStagingPoint, 25);
        }

        public int GetCoordinatedReturnLeadTimeMilliseconds(int coordinatedSetupLeadTimeMilliseconds)
        {
            int postSetupLeadTimeMilliseconds = GetPostSetupReturnLeadTimeMilliseconds();
            if (coordinatedSetupLeadTimeMilliseconds >= int.MaxValue - postSetupLeadTimeMilliseconds)
                return int.MaxValue;

            int coordinatedLeadTimeMilliseconds = coordinatedSetupLeadTimeMilliseconds + postSetupLeadTimeMilliseconds;
            int setupDelayMilliseconds = GetReverseFormationSetupDelayMilliseconds(coordinatedSetupLeadTimeMilliseconds);
            int observedOutboundLeadTimeMilliseconds = GetObservedOutboundLeadTimeMilliseconds();
            if (setupDelayMilliseconds >= int.MaxValue - observedOutboundLeadTimeMilliseconds)
                return int.MaxValue;

            int delayedObservedOutboundLeadTimeMilliseconds = setupDelayMilliseconds + observedOutboundLeadTimeMilliseconds;
            return Math.Max(coordinatedLeadTimeMilliseconds, delayedObservedOutboundLeadTimeMilliseconds);
        }

        public int GetReverseFormationSetupLeadTimeMilliseconds()
        {
            AssistantRouteConfig routeConfig = GetRouteConfig();
            PathPoint reverseFormationPathPoint = GetReverseFormationPathPoint();
            if (routeConfig?.StandLocation == null || reverseFormationPathPoint == null)
                return 0;

            Point3D reverseFormationStagingPoint = GetReverseFormationStagingPoint(reverseFormationPathPoint) ?? reverseFormationPathPoint;
            Point3D currentPoint = new Point3D(X, Y, Z);
            long setupMilliseconds = GetTravelTimeMilliseconds(currentPoint, reverseFormationStagingPoint, AssistantWalkSpeed);
            return setupMilliseconds >= int.MaxValue ? int.MaxValue : (int)Math.Max(0, setupMilliseconds);
        }

        private int GetReverseFormationSetupDelayMilliseconds(int coordinatedSetupLeadTimeMilliseconds)
        {
            int assistantSetupLeadTimeMilliseconds = GetReverseFormationSetupLeadTimeMilliseconds();
            return Math.Max(0, coordinatedSetupLeadTimeMilliseconds - assistantSetupLeadTimeMilliseconds);
        }

        public void BeginCoordinatedReturn()
        {
            StopReturnToCeremonyTimer();
            StartCeremonyReturnPath();
        }

        public bool IsReadyAtSpawnForCeremony()
        {
            return _pathState == AssistantPathState.Idle && IsAtConfiguredPosition(SpawnPoint, SpawnArrivalRadius);
        }

        public bool IsWaitingAtCeremonyPosition()
        {
            return _pathState == AssistantPathState.WaitingForCeremony;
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

        private void StartForwardPathInFormation()
        {
            string forwardPathID = GetForwardPathID();
            if (ObjectState != eObjectState.Active || string.IsNullOrEmpty(forwardPathID))
                return;

            PathPoint forwardPathStartPoint = GetForwardPathStartPoint();
            if (forwardPathStartPoint == null)
            {
                StartPath(forwardPathID, AssistantPathState.WalkingAway);
                return;
            }

            StopMoving();
            CurrentPathPoint = null;
            PathID = forwardPathID;
            HoldUntilForwardFormationSlot();
        }

        private void HoldUntilForwardFormationSlot()
        {
            StopMoving();
            StopForwardPathJoinTimer();

            if (!TryGetForwardPathEntryStartTick(GetForwardPathStartPoint(), out long joinTick))
            {
                _pathState = AssistantPathState.WaitingToJoinForwardPath;
                _forwardPathJoinTimer = new ECSGameTimer(this, ForwardPathJoinTimerCallback, 200);
                return;
            }

            long delayMilliseconds = joinTick - GameLoop.GameLoopTime;
            if (delayMilliseconds <= 0)
            {
                StartWalkingToForwardPathEntry();
                return;
            }

            int safeDelay = delayMilliseconds >= int.MaxValue ? int.MaxValue : (int)delayMilliseconds;
            _pathState = AssistantPathState.WaitingToJoinForwardPath;
            _forwardPathJoinTimer = new ECSGameTimer(this, ForwardPathJoinTimerCallback, safeDelay);
        }

        private void ContinueForwardPathFromStartPoint()
        {
            string forwardPathID = GetForwardPathID();
            PathPoint forwardPathStartPoint = GetForwardPathStartPoint();
            if (string.IsNullOrEmpty(forwardPathID) || forwardPathStartPoint == null)
                return;

            StopForwardPathJoinTimer();
            PathID = forwardPathID;
            CurrentPathPoint = forwardPathStartPoint;
            _pathState = AssistantPathState.WalkingAway;
            MoveOnPath(AssistantWalkSpeed);
        }

        private int ForwardPathJoinTimerCallback(ECSGameTimer timer)
        {
            _forwardPathJoinTimer = null;
            StartWalkingToForwardPathEntry();
            return 0;
        }

        private void StartWalkingToForwardPathEntry()
        {
            PathPoint forwardPathStartPoint = GetForwardPathStartPoint();
            if (forwardPathStartPoint == null)
                return;

            StopForwardPathJoinTimer();
            StopMoving();
            MoveToTarget(forwardPathStartPoint, AssistantWalkSpeed);
            _pathState = AssistantPathState.WalkingToForwardPathEntry;
        }

        private void HoldUntilReverseFormationSlot()
        {
            StopMoving();
            StopReversePathJoinTimer();
            _pathState = AssistantPathState.WaitingToJoinReversePath;
        }

        public void StartReversePathAtTick(long startTick)
        {
            StopReversePathJoinTimer();

            long delayMilliseconds = startTick - GameLoop.GameLoopTime;
            if (delayMilliseconds <= 0)
            {
                StartReversePathFromPendingRejoinPoint();
                return;
            }

            int safeDelay = delayMilliseconds >= int.MaxValue ? int.MaxValue : (int)delayMilliseconds;
            _pathState = AssistantPathState.WaitingToJoinReversePath;
            _reversePathJoinTimer = new ECSGameTimer(this, ReversePathJoinTimerCallback, safeDelay);
        }

        private int ReversePathJoinTimerCallback(ECSGameTimer timer)
        {
            _reversePathJoinTimer = null;
            StartReversePathFromPendingRejoinPoint();
            return 0;
        }

        private void StartReversePathFromPendingRejoinPoint()
        {
            string reversePathID = GetReversePathID();
            if (string.IsNullOrEmpty(reversePathID))
                return;

            StopReversePathJoinTimer();
            ClearPathing();
            PathID = reversePathID;

            if (_pendingRejoinPathPoint == null)
            {
                _pendingReverseStagingPoint = null;
                _pathState = AssistantPathState.WalkingBack;
                MoveOnPath(AssistantWalkSpeed);
                return;
            }

            if (IsWithinRadius(_pendingRejoinPathPoint, 10))
            {
                CurrentPathPoint = _pendingRejoinPathPoint;
                _pendingReverseStagingPoint = null;
                _pendingRejoinPathPoint = null;
                _pathState = AssistantPathState.WalkingBack;
                MoveOnPath(AssistantWalkSpeed);
                return;
            }

            MoveToTarget(_pendingRejoinPathPoint, AssistantWalkSpeed);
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
            MoveToTarget(routeConfig.StandLocation, AssistantWalkSpeed);
            _pathState = AssistantPathState.WalkingToStandPoint;
        }

        private void StartReturnToSpawn()
        {
            ClearPathing();
            _pathState = AssistantPathState.ReturningToSpawn;

            if (SpawnPoint == null)
                return;

            MoveToTarget(SpawnPoint, AssistantWalkSpeed);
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
                TurnTo(routeConfig.StandLocation.Heading);
            CaptureObservedOutboundWalkTime();
            ScheduleReturnToCeremony();
            _pathState = AssistantPathState.WaitingForCeremony;
        }

        private void ScheduleReturnToCeremony()
        {
            StopReturnToCeremonyTimer();
        }

        private int DelayedReturnToCeremonyTimerCallback(ECSGameTimer timer)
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

        private void StopForwardPathJoinTimer()
        {
            if (_forwardPathJoinTimer == null)
                return;

            _forwardPathJoinTimer.Stop();
            _forwardPathJoinTimer = null;
        }

        private void StopReversePathJoinTimer()
        {
            if (_reversePathJoinTimer == null)
                return;

            _reversePathJoinTimer.Stop();
            _reversePathJoinTimer = null;
        }

        private int GetPostSetupReturnLeadTimeMilliseconds()
        {
            PathPoint reverseFormationPathPoint = GetReverseFormationPathPoint();
            if (reverseFormationPathPoint == null || SpawnPoint == null)
                return ReturnTimingSafetyBufferMilliseconds;

            double stagingDistance = GetReverseFormationStagingDistance(reverseFormationPathPoint);
            long totalMilliseconds = stagingDistance <= 0
                ? 0
                : (long)Math.Ceiling(stagingDistance * 1000d / AssistantWalkSpeed);

            PathPoint returnToSpawnPathPoint = GetReturnToSpawnPathPoint();
            if (returnToSpawnPathPoint != null)
            {
                totalMilliseconds += GetPathTravelTimeMilliseconds(reverseFormationPathPoint, returnToSpawnPathPoint);
                totalMilliseconds += GetTravelTimeMilliseconds(returnToSpawnPathPoint, SpawnPoint, AssistantWalkSpeed);
            }
            else
            {
                totalMilliseconds += GetBestReturnPathTravelTimeMilliseconds(reverseFormationPathPoint, SpawnPoint);
            }

            // Assistants incur extra reverse-formation latency from think/timer polling and
            // indoor pathfinding on the off-path legs; budget it explicitly so they are in
            // position before the ceremony rather than trailing the teleporter.
            totalMilliseconds += AssistantReverseCoordinationBufferMilliseconds;
            totalMilliseconds += ReturnTimingSafetyBufferMilliseconds;

            return totalMilliseconds >= int.MaxValue
                ? int.MaxValue
                : (int)Math.Max(ReturnTimingSafetyBufferMilliseconds, totalMilliseconds);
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

        private int GetObservedOutboundLeadTimeMilliseconds()
        {
            if (_observedOutboundWalkMilliseconds <= 0)
                return ReturnTimingSafetyBufferMilliseconds;

            if (_observedOutboundWalkMilliseconds >= int.MaxValue - ReturnTimingSafetyBufferMilliseconds)
                return int.MaxValue;

            return _observedOutboundWalkMilliseconds + ReturnTimingSafetyBufferMilliseconds;
        }

        private void MoveToTarget(Point3D target, short speed)
        {
            if (target == null)
                return;

            if (CurrentZone?.IsPathfindingEnabled == true)
                PathTo(target, speed);
            else
                WalkTo(target, speed);
        }

        private bool IsAtConfiguredPosition(Point3D point, int radius)
        {
            return point != null && IsWithinRadius(point, radius);
        }

        private PathPoint GetForwardPathStartPoint()
        {
            if (_forwardPathStartPointResolved)
                return _resolvedForwardPathStartPoint;

            string forwardPathID = GetForwardPathID();
            if (string.IsNullOrEmpty(forwardPathID))
                return null;

            _forwardPathStartPointResolved = true;
            _resolvedForwardPathStartPoint = MovementMgr.LoadPath(forwardPathID);
            NormalizePathWaitTimes(_resolvedForwardPathStartPoint);
            return _resolvedForwardPathStartPoint;
        }

        private PathPoint GetReverseFormationPathPoint()
        {
            if (_reverseFormationPathPointResolved)
                return _resolvedReverseFormationPathPoint;

            RealmAssistantPathConfig realmPathConfig = GetRealmPathConfig();
            if (realmPathConfig == null || string.IsNullOrEmpty(realmPathConfig.ReversePathID) || string.IsNullOrEmpty(realmPathConfig.ReverseFormationTriggerName))
                return null;

            _reverseFormationPathPointResolved = true;
            _resolvedReverseFormationPathPoint = FindPathPointByTrigger(realmPathConfig.ReversePathID, realmPathConfig.ReverseFormationTriggerName);
            return _resolvedReverseFormationPathPoint;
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

        private Point3D GetReverseFormationStagingPoint(PathPoint reverseFormationPathPoint)
        {
            if (reverseFormationPathPoint == null)
                return null;

            int assistantOrder = GetReverseFormationOrder(reverseFormationPathPoint);
            double slotDistance = (assistantOrder + 1) * AssistantFormationSpacingUnits;
            bool returnViaPrevious = ShouldReturnViaPrevious(reverseFormationPathPoint, SpawnPoint);
            bool stageViaPrevious = !returnViaPrevious;

            return GetPointAtPathDistance(reverseFormationPathPoint, stageViaPrevious, slotDistance) ?? reverseFormationPathPoint;
        }

        private double GetReverseFormationStagingDistance(PathPoint reverseFormationPathPoint)
        {
            if (reverseFormationPathPoint == null)
                return 0;

            int assistantOrder = GetReverseFormationOrder(reverseFormationPathPoint);
            double slotDistance = (assistantOrder + 1) * AssistantFormationSpacingUnits;
            bool returnViaPrevious = ShouldReturnViaPrevious(reverseFormationPathPoint, SpawnPoint);
            bool stageViaPrevious = !returnViaPrevious;

            return GetActualPathDistance(reverseFormationPathPoint, stageViaPrevious, slotDistance);
        }

        private bool TryGetForwardFormationAnchorTick(Point3D forwardPathStartPoint, out long joinTick)
        {
            joinTick = GameLoop.GameLoopTime;
            if (forwardPathStartPoint == null || SpawnPoint == null || _outboundWalkStartTick <= 0)
                return false;

            OFCeremonyTeleporter teleporter = GetTeleporter();
            if (teleporter == null || teleporter.SpawnPoint == null)
                return false;

            long leaderStartTick = 0;
            long predictedLeaderStartTick = 0;
            leaderStartTick = teleporter.GetForwardFormationLeadTick();
            if (leaderStartTick <= 0)
            {
                double leaderDistance = GetDistance(teleporter.SpawnPoint, forwardPathStartPoint);
                if (leaderDistance > 0)
                    predictedLeaderStartTick = _outboundWalkStartTick + (long)Math.Ceiling(leaderDistance * 1000d / AssistantWalkSpeed);
            }

            joinTick = leaderStartTick > 0 ? leaderStartTick : predictedLeaderStartTick;
            return joinTick > 0;
        }

        private bool TryGetForwardPathEntryStartTick(PathPoint forwardPathStartPoint, out long startTick)
        {
            startTick = GameLoop.GameLoopTime;
            if (forwardPathStartPoint == null || SpawnPoint == null)
                return false;

            PathPoint actualForwardPathStartPoint = GetForwardPathStartPoint();
            if (actualForwardPathStartPoint == null)
                return false;

            if (!TryGetForwardFormationAnchorTick(actualForwardPathStartPoint, out long leaderStartTick))
                return false;

            int assistantOrder = GetForwardFormationOrder(actualForwardPathStartPoint);
            long travelMilliseconds = GetTravelTimeMilliseconds(SpawnPoint, forwardPathStartPoint, AssistantWalkSpeed);
            long slotOffsetMilliseconds = (long)Math.Ceiling((assistantOrder + 1) * AssistantFormationSpacingUnits * 1000d / AssistantWalkSpeed);
            startTick = leaderStartTick + slotOffsetMilliseconds - travelMilliseconds;
            return true;
        }

        private int GetForwardFormationOrder(Point3D forwardPathStartPoint)
        {
            if (forwardPathStartPoint == null || SpawnPoint == null)
                return 0;

            int assistantOrder = 0;
            double mySpawnDistance = GetDistance(SpawnPoint, forwardPathStartPoint);
            if (mySpawnDistance <= 0)
                return 0;

            List<OFCeremonyAssistant> assistants = GetTeleporter()?.GetAssistantsForFormation();
            if (assistants == null)
                return 0;

            foreach (OFCeremonyAssistant assistant in assistants)
            {
                if (assistant == null || assistant.SpawnPoint == null)
                    continue;

                double assistantSpawnDistance = GetDistance(assistant.SpawnPoint, forwardPathStartPoint);
                int distanceCompare = assistantSpawnDistance.CompareTo(mySpawnDistance);
                if (distanceCompare < 0 || (distanceCompare == 0 && CompareAssistantOrder(assistant, this) < 0))
                    assistantOrder++;
            }

            return assistantOrder;
        }

        private int GetReverseFormationOrder(PathPoint rejoinPathPoint)
        {
            AssistantRouteConfig routeConfig = GetRouteConfig();
            if (rejoinPathPoint == null || routeConfig?.StandLocation == null)
                return 0;

            int assistantOrder = 0;
            double myStandDistance = GetDistance(routeConfig.StandLocation, rejoinPathPoint);
            if (myStandDistance <= 0)
                return 0;

            List<OFCeremonyAssistant> assistants = GetTeleporter()?.GetAssistantsForFormation();
            if (assistants == null)
                return 0;

            foreach (OFCeremonyAssistant assistant in assistants)
            {
                if (assistant == null)
                    continue;

                AssistantRouteConfig assistantRouteConfig = assistant.GetRouteConfig();
                if (assistantRouteConfig?.StandLocation == null)
                    continue;

                double assistantStandDistance = GetDistance(assistantRouteConfig.StandLocation, rejoinPathPoint);
                int distanceCompare = assistantStandDistance.CompareTo(myStandDistance);
                if (distanceCompare < 0 || (distanceCompare == 0 && CompareAssistantOrder(assistant, this) < 0))
                    assistantOrder++;
            }

            return assistantOrder;
        }

        private PathPoint FindPathPointByTrigger(string pathID, string triggerName)
        {
            if (string.IsNullOrEmpty(pathID) || string.IsNullOrEmpty(triggerName))
                return null;

            PathPoint pathPoint = MovementMgr.LoadPath(pathID);
            NormalizePathWaitTimes(pathPoint);
            while (pathPoint != null)
            {
                if (string.Equals(pathPoint.TriggerName, triggerName, StringComparison.Ordinal))
                    return pathPoint;

                pathPoint = pathPoint.Next;
            }

            return null;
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

        private static Point3D GetPointAtPathDistance(PathPoint startPathPoint, bool usePrevious, double distance)
        {
            if (startPathPoint == null)
                return null;

            if (distance <= 0)
                return new Point3D(startPathPoint.X, startPathPoint.Y, startPathPoint.Z);

            double remainingDistance = distance;
            PathPoint currentPathPoint = startPathPoint;

            while (currentPathPoint != null)
            {
                PathPoint nextPathPoint = usePrevious ? currentPathPoint.Prev : currentPathPoint.Next;
                if (nextPathPoint == null)
                    return new Point3D(currentPathPoint.X, currentPathPoint.Y, currentPathPoint.Z);

                double segmentDistance = GetDistance(currentPathPoint, nextPathPoint);
                if (segmentDistance <= 0)
                {
                    currentPathPoint = nextPathPoint;
                    continue;
                }

                if (segmentDistance >= remainingDistance)
                    return InterpolatePoint(currentPathPoint, nextPathPoint, remainingDistance / segmentDistance);

                remainingDistance -= segmentDistance;
                currentPathPoint = nextPathPoint;
            }

            return new Point3D(startPathPoint.X, startPathPoint.Y, startPathPoint.Z);
        }

        private static double GetActualPathDistance(PathPoint startPathPoint, bool usePrevious, double distance)
        {
            if (startPathPoint == null || distance <= 0)
                return 0;

            double remainingDistance = distance;
            double actualDistance = 0;
            PathPoint currentPathPoint = startPathPoint;

            while (currentPathPoint != null)
            {
                PathPoint nextPathPoint = usePrevious ? currentPathPoint.Prev : currentPathPoint.Next;
                if (nextPathPoint == null)
                    return actualDistance;

                double segmentDistance = GetDistance(currentPathPoint, nextPathPoint);
                if (segmentDistance <= 0)
                {
                    currentPathPoint = nextPathPoint;
                    continue;
                }

                if (segmentDistance >= remainingDistance)
                    return actualDistance + remainingDistance;

                remainingDistance -= segmentDistance;
                actualDistance += segmentDistance;
                currentPathPoint = nextPathPoint;
            }

            return actualDistance;
        }

        private static Point3D InterpolatePoint(Point3D fromPoint, Point3D toPoint, double ratio)
        {
            if (fromPoint == null || toPoint == null)
                return null;

            if (ratio <= 0)
                return new Point3D(fromPoint.X, fromPoint.Y, fromPoint.Z);

            if (ratio >= 1)
                return new Point3D(toPoint.X, toPoint.Y, toPoint.Z);

            int x = (int)Math.Round(fromPoint.X + (toPoint.X - fromPoint.X) * ratio);
            int y = (int)Math.Round(fromPoint.Y + (toPoint.Y - fromPoint.Y) * ratio);
            int z = (int)Math.Round(fromPoint.Z + (toPoint.Z - fromPoint.Z) * ratio);
            return new Point3D(x, y, z);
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

        private static double GetDistance(Point3D fromPoint, Point3D toPoint)
        {
            if (fromPoint == null || toPoint == null)
                return 0;

            long dx = toPoint.X - fromPoint.X;
            long dy = toPoint.Y - fromPoint.Y;
            long dz = toPoint.Z - fromPoint.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static short GetPathSpeed(short pathPointSpeed)
        {
            if (pathPointSpeed <= 0)
                return AssistantWalkSpeed;

            return Math.Min(AssistantWalkSpeed, pathPointSpeed);
        }

        private static void NormalizePathWaitTimes(PathPoint startPathPoint)
        {
            for (PathPoint pathPoint = startPathPoint; pathPoint != null; pathPoint = pathPoint.Next)
            {
                if (pathPoint.WaitTime != 0)
                    pathPoint.WaitTime = 0;
            }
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

            OFCeremonyTeleporter teleporter = GetTeleporter();
            int assistantIndex = teleporter?.GetAssistantSpawnIndex(this) ?? -1;

            if (assistantIndex < 0 || assistantIndex >= realmPathConfig.Assistants.Length)
                return null;

            _resolvedRouteConfig = realmPathConfig.Assistants[assistantIndex];
            return _resolvedRouteConfig;
        }

        internal static int GetConfiguredAssistantCount(eRealm realm)
        {
            return RealmPathConfigs.TryGetValue(realm, out RealmAssistantPathConfig realmPathConfig)
                ? realmPathConfig.Assistants.Length
                : 0;
        }

        private OFCeremonyTeleporter GetTeleporter()
        {
            if (_resolvedTeleporter != null
                && _resolvedTeleporter.ObjectState == eObjectState.Active
                && _resolvedTeleporter.Realm == Realm
                && _resolvedTeleporter.CurrentRegionID == CurrentRegionID)
            {
                return _resolvedTeleporter;
            }

            _resolvedTeleporter = null;
            foreach (GameNPC npc in GetNPCsInRadius(5000))
            {
                if (npc is OFCeremonyTeleporter teleporter
                    && teleporter.Realm == Realm
                    && teleporter.CurrentRegionID == CurrentRegionID
                    && teleporter.ObjectState == eObjectState.Active)
                {
                    _resolvedTeleporter = teleporter;
                    break;
                }
            }

            return _resolvedTeleporter;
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

        private static int CompareAssistantOrder(OFCeremonyAssistant left, OFCeremonyAssistant right)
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

    public class OFCeremonyTeleporter : GameNPC
    {
        public override bool IsVisibleToPlayers => true;

        private const int InitialCeremonyDelayMilliseconds = 20000;
        private const int CeremonyEffectToCastDelayMilliseconds = 6000;
        private const int CastToTeleportDelayMilliseconds = 5250;
        private const int SecondaryEffectOffsetMilliseconds = 40000;
        private const int CeremonyVisualSpellId = 4310;
        private const short TeleporterWalkSpeed = NpcMovementComponent.DEFAULT_WALK_SPEED;
        private const ushort DoorOpenRange = 220;
        private const int DoorOpenFrontArcDegrees = 140;
        private const int SpawnArrivalRadius = 3;
        // Arrive this much earlier than the first ceremony cast begins.
        private const int ReturnArrivalAdvanceMilliseconds = 3000;
        private const int ReturnTimingSafetyBufferMilliseconds = 1000;

        private int ReportInterval = ServerProperties.Properties.OF_REPORT_INTERVAL;

        private sealed class LeaderRouteConfig
        {
            public string ForwardPathID { get; init; }
            public string ReversePathID { get; init; }
            public string ReturnToSpawnTriggerName { get; init; }
            public string BreakTriggerName { get; init; }
            public GameLocation StandLocation { get; init; }
        }

        private static readonly Dictionary<eRealm, LeaderRouteConfig> LeaderRoutes = new()
        {
            [eRealm.Albion] = new LeaderRouteConfig
            {
                ForwardPathID = "CastlePorterWalkUp",
                ReversePathID = "CastlePorterWalkDown",
                ReturnToSpawnTriggerName = "ofassistant_platform_return",
                BreakTriggerName = "ofassistant_alb_middle_room_break",
                StandLocation = new GameLocation("ofteleporter_alb_leader", 239, 585088, 478263, 3368, 2047)
            },
            [eRealm.Midgard] = new LeaderRouteConfig
            {
                ForwardPathID = "SvasudPorterWalkUp",
                ReversePathID = "SvasudPorterWalkDown",
                ReturnToSpawnTriggerName = "ofassistant_platform_return",
                BreakTriggerName = "ofassistant_mid_middle_room_break",
                StandLocation = new GameLocation("ofteleporter_mid_leader", 240, 765848, 670606, 6568, 2236)
            },
            [eRealm.Hibernia] = new LeaderRouteConfig
            {
                ForwardPathID = "DLPorterWalkUp",
                ReversePathID = "DLPorterWalkDown",
                ReturnToSpawnTriggerName = "ofassistant_platform_return",
                BreakTriggerName = "ofassistant_hib_middle_room_break",
                StandLocation = new GameLocation("ofteleporter_hib_leader", 241, 334840, 421381, 5696, 1598)
            }
        };

        private enum TeleporterPathState
        {
            Idle,
            WalkingToForwardPathStart,
            WalkingAway,
            WalkingToStandPoint,
            WaitingForCeremony,
            WalkingToReversePathStart,
            WaitingForReverseFormation,
            WalkingBack,
            ReturningToSpawn
        }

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
        private static readonly GameLocation AlbionOdinLocation = new("Odin Alb", (int)ERegion.MidgardMainland, 596364, 631509, 5971);
        private static readonly GameLocation AlbionEmainLocation = new("Emain Alb", (int)ERegion.HiberniaMainland, 475835, 343661, 4080);
        private static readonly GameLocation AlbionSnowdoniaLocation = new("Snowdonia Alb", (int)ERegion.AlbionMainland, 527608, 358918, 8320);
        private static readonly GameLocation AlbionHomeRealmFallbackLocation = new("Home Realm Alb", (int)ERegion.AlbionMainland, 604013, 353126, 5080, 2746);
        private static readonly GameLocation AlbionHomeLocation = new("Home Alb", (int)ERegion.AlbionMainland, 584285, 477200, 2600);
        private static readonly GameLocation AlbionCityLocation = new("City Alb", 10, 36226, 29820, 7971);
        private static readonly GameLocation AlbionKeepLocation = new("Caer Berkstead", (int)ERegion.AlbionMainland, 584271, 390681, 5848, 2160);
        private static readonly GameLocation AlbionBattlegroundLocation = new("Old Thidranki Alb", 238, 554222, 635086, 5466, 2069);
        private static readonly GameLocation AlbionDarknessFallsLocation = new("DF Alb", 249, 31670, 27908, 22893);
        private static readonly GameLocation AlbionHousingEntranceLocation = new("Housing Entrance Alb", 2, 584736, 561341, 3576, 2268);
        private static readonly GameLocation MidgardHadrianLocation = new("Hadrian Mid", (int)ERegion.AlbionMainland, 655200, 293217, 4879);
        private static readonly GameLocation MidgardEmainLocation = new("Emain Mid", (int)ERegion.HiberniaMainland, 474107, 295199, 3871);
        private static readonly GameLocation MidgardVindsaulLocation = new("Vindsaul Faste Mid", (int)ERegion.MidgardMainland, 704916, 738544, 5704);
        private static readonly GameLocation MidgardHomeRealmFallbackLocation = new("Home Realm Mid", (int)ERegion.MidgardMainland, 654627, 623113, 7759, 1386);
        private static readonly GameLocation MidgardHomeLocation = new("Home Mid", (int)ERegion.MidgardMainland, 766811, 669605, 5736);
        private static readonly GameLocation MidgardCityLocation = new("City Mid", 101, 31746, 27429, 8792);
        private static readonly GameLocation MidgardKeepLocation = new("Glenlock Faste", (int)ERegion.MidgardMainland, 707024, 657565, 5184, 2050);
        private static readonly GameLocation MidgardBattlegroundLocation = new("Old Thidranki Mid", 238, 570761, 605899, 5760, 649);
        private static readonly GameLocation MidgardDarknessFallsLocation = new("DF Mid", 249, 18584, 18887, 22892);
        private static readonly GameLocation MidgardHousingEntranceLocation = new("Housing Entrance Mid", 102, 526776, 561737, 3634, 3971);
        private static readonly GameLocation HiberniaOdinLocation = new("Odin Hib", (int)ERegion.MidgardMainland, 596055, 581400, 6031);
        private static readonly GameLocation HiberniaHadrianLocation = new("Hadrian Hib", (int)ERegion.AlbionMainland, 605743, 293676, 4839);
        private static readonly GameLocation HiberniaCainLocation = new("Druim Cain Hib", (int)ERegion.HiberniaMainland, 421788, 486493, 1824);
        private static readonly GameLocation HiberniaHomeRealmFallbackLocation = new("Home Realm Hib", (int)ERegion.HiberniaMainland, 426159, 341332, 2406, 2509);
        private static readonly GameLocation HiberniaHomeLocation = new("Home Hib", (int)ERegion.HiberniaMainland, 334386, 420071, 5184);
        private static readonly GameLocation HiberniaCityLocation = new("City Hib", 201, 34140, 32058, 8047);
        private static readonly GameLocation HiberniaKeepLocation = new("Dun nGed", (int)ERegion.HiberniaMainland, 397316, 399496, 4328, 3030);
        private static readonly GameLocation HiberniaBattlegroundLocation = new("Old Thidranki Hib", 238, 533604, 599349, 5808, 3530);
        private static readonly GameLocation HiberniaDarknessFallsLocation = new("DF Hib", 249, 46385, 40298, 21357);
        private static readonly GameLocation HiberniaHousingEntranceLocation = new("Housing Entrance Hib", 202, 555117, 526463, 3012, 1045);

        private List<OFCeremonyAssistant> _assistants;
        private List<OFCeremonyAssistant> Assistants
        {
            get
            {
                if (_assistants == null || !IsAssistantCacheValid())
                    RebuildAssistantCache();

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
        private long _nextPrimaryEffectTick;
        private long _nextSecondaryEffectTick;
        private TeleporterPathState _pathState = TeleporterPathState.Idle;
        private LeaderRouteConfig _resolvedLeaderRoute;
        private PathPoint _resolvedForwardPathStartPoint;
        private bool _forwardPathStartPointResolved;
        private PathPoint _resolvedReverseFormationPathPoint;
        private bool _reverseFormationPathPointResolved;
        private PathPoint _pendingRejoinPathPoint;
        private bool _pendingBreakOffAtPathPoint;
        private bool _pendingReturnToSpawnAtPathPoint;
        private ECSGameTimer _returnToCeremonyTimer;
        private long _outboundWalkStartTick;
        private long _formationWalkStartTick;
        private long _plannedReverseFormationStartTick;
        private long _returnWalkStartTick;
        private int _observedOutboundWalkMilliseconds;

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

        public void StartIdleWalkPath(long nextCeremonyStartTick)
        {
            LeaderRouteConfig routeConfig = GetLeaderRoute();
            if (routeConfig == null || string.IsNullOrEmpty(routeConfig.ForwardPathID))
                return;

            StopReturnToCeremonyTimer();
            InvalidateAssistantCache();
            _pendingBreakOffAtPathPoint = false;
            _pendingReturnToSpawnAtPathPoint = false;
            _pendingRejoinPathPoint = null;
            _nextPrimaryEffectTick = nextCeremonyStartTick;
            _outboundWalkStartTick = GameLoop.GameLoopTime;
            _formationWalkStartTick = _outboundWalkStartTick;
            _plannedReverseFormationStartTick = 0;
            _returnWalkStartTick = 0;
            StartForwardPathAsLeader();
        }

        public void EnsureReadyForCeremony()
        {
            if (SpawnPoint == null)
                return;

            if (_pathState == TeleporterPathState.Idle && IsAtConfiguredPosition(SpawnPoint, 25))
                return;

            StopReturnToCeremonyTimer();
            _pendingBreakOffAtPathPoint = false;
            _pendingReturnToSpawnAtPathPoint = false;
            _pendingRejoinPathPoint = null;
            _outboundWalkStartTick = 0;
            _formationWalkStartTick = 0;
            _plannedReverseFormationStartTick = 0;
            _returnWalkStartTick = 0;
            ClearPathing();
            StopMoving();
            MoveTo(CurrentRegionID, SpawnPoint.X, SpawnPoint.Y, SpawnPoint.Z, SpawnHeading);
            _pathState = TeleporterPathState.Idle;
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
                case TeleporterPathState.WalkingToForwardPathStart:
                    if (!IsMoving && IsWithinRadius(GetForwardPathStartPoint(), 10))
                    {
                        ContinueForwardPathAsLeader();
                    }
                    break;
                case TeleporterPathState.WalkingAway:
                    if (!IsMovingOnPath && !IsMoving)
                    {
                        StopMoving();
                        CaptureObservedOutboundWalkTime();
                        _pathState = TeleporterPathState.WaitingForCeremony;
                    }
                    break;
                case TeleporterPathState.WalkingToStandPoint:
                    if (!IsMoving && IsAtConfiguredPosition(GetLeaderRoute()?.StandLocation, 25))
                    {
                        FinishWaitingAtStandPoint();
                    }
                    break;
                case TeleporterPathState.WaitingForCeremony:
                    if (_returnToCeremonyTimer == null && IsFormationWaitingForCeremony())
                        ScheduleReturnToCeremony();
                    break;
                case TeleporterPathState.WalkingToReversePathStart:
                    if (!IsMoving && (_pendingRejoinPathPoint == null || IsWithinRadius(_pendingRejoinPathPoint, 10)))
                    {
                        _pathState = TeleporterPathState.WaitingForReverseFormation;
                    }
                    break;
                case TeleporterPathState.WaitingForReverseFormation:
                    if (_plannedReverseFormationStartTick <= 0 && AreAssistantsReadyForReverseFormation())
                    {
                        _plannedReverseFormationStartTick = GameLoop.GameLoopTime;

                        foreach (OFCeremonyAssistant assistant in Assistants)
                        {
                            if (assistant == null || assistant.ObjectState != eObjectState.Active)
                                continue;

                            assistant.StartReversePathAtTick(_plannedReverseFormationStartTick);
                        }

                        HoldUntilReverseFormationStart();
                    }
                    else if (_plannedReverseFormationStartTick > 0 && GameLoop.GameLoopTime >= _plannedReverseFormationStartTick)
                    {
                        StartReversePathFromPendingRejoinPoint();
                    }
                    break;
                case TeleporterPathState.WalkingBack:
                    if (!IsMovingOnPath && !IsMoving)
                    {
                        StartReturnToSpawn();
                    }
                    break;
                case TeleporterPathState.ReturningToSpawn:
                    if (!IsMovingOnPath && !IsMoving)
                    {
                        if (IsAtConfiguredPosition(SpawnPoint, SpawnArrivalRadius))
                            FinishAtSpawn();
                    }
                    else if (!IsMoving && IsAtConfiguredPosition(SpawnPoint, SpawnArrivalRadius))
                        FinishAtSpawn();
                    break;
            }
        }

        public bool HandlePathPointReached(PathPoint pathPoint)
        {
            if (pathPoint == null)
                return false;

            if (_pathState == TeleporterPathState.WalkingAway)
            {
                LeaderRouteConfig routeConfig = GetLeaderRoute();
                if (routeConfig == null || string.IsNullOrEmpty(routeConfig.BreakTriggerName) || routeConfig.StandLocation == null)
                    return false;

                if (!string.Equals(pathPoint.TriggerName, routeConfig.BreakTriggerName, StringComparison.Ordinal))
                    return false;

                _pendingBreakOffAtPathPoint = false;
                StartWalkingToStandPoint();
                return true;
            }

            if (_pathState == TeleporterPathState.WalkingBack)
            {
                string returnToSpawnTriggerName = GetReturnToSpawnTriggerName();
                if (string.IsNullOrEmpty(returnToSpawnTriggerName) || !string.Equals(pathPoint.TriggerName, returnToSpawnTriggerName, StringComparison.Ordinal))
                    return false;

                _pendingReturnToSpawnAtPathPoint = false;
                StartReturnToSpawn();
                return true;
            }

            return false;
        }

        public void TryOpenDoorsNearby()
        {
            foreach (GameDoorBase door in GetDoorsInRadius(DoorOpenRange))
            {
                if (door.State == eDoorState.Closed
                    && door.CanBeOpenedViaInteraction
                    && IsObjectInFront(door, DoorOpenFrontArcDegrees, 0))
                    door.Open(this);
            }
        }

        public bool ShouldTryOpenDoors()
        {
            return _pathState is TeleporterPathState.WalkingToForwardPathStart
                or TeleporterPathState.WalkingAway
                or TeleporterPathState.WalkingToStandPoint
                or TeleporterPathState.WalkingToReversePathStart
                or TeleporterPathState.WaitingForReverseFormation
                or TeleporterPathState.WalkingBack
                or TeleporterPathState.ReturningToSpawn
                || IsMoving
                || IsMovingOnPath;
        }

        public void StartCeremonyReturnPath()
        {
            _pendingRejoinPathPoint = GetReverseFormationPathPoint();

            if (_pendingRejoinPathPoint != null && !IsWithinRadius(_pendingRejoinPathPoint, 25))
            {
                ClearPathing();
                MoveToTarget(_pendingRejoinPathPoint, TeleporterWalkSpeed);
                _pathState = TeleporterPathState.WalkingToReversePathStart;
                return;
            }

            HoldUntilReverseFormationStart();
        }

        public void BeginCoordinatedReturn()
        {
            StopReturnToCeremonyTimer();
            StartCeremonyReturnPath();
        }

        public long GetForwardFormationLeadTick()
        {
            return _pathState == TeleporterPathState.WalkingAway
                && _outboundWalkStartTick > 0
                ? _outboundWalkStartTick
                : 0;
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

        private void MoveToTarget(Point3D target, short speed)
        {
            if (target == null)
                return;

            //if (CurrentZone?.IsPathfindingEnabled == true)
            //    PathTo(target, speed);
            //else
                WalkTo(target, speed);
        }

        private void StartWalkingToStandPoint()
        {
            LeaderRouteConfig routeConfig = GetLeaderRoute();
            if (routeConfig?.StandLocation == null)
                return;

            ClearPathing();
            MoveToTarget(routeConfig.StandLocation, TeleporterWalkSpeed);
            _pathState = TeleporterPathState.WalkingToStandPoint;
        }

        private void StartForwardPathAsLeader()
        {
            string forwardPathID = GetLeaderRoute()?.ForwardPathID;
            if (ObjectState != eObjectState.Active || string.IsNullOrEmpty(forwardPathID))
                return;

            PathPoint forwardPathStartPoint = GetForwardPathStartPoint();
            if (forwardPathStartPoint == null)
            {
                StopMoving();
                PathID = forwardPathID;
                CurrentPathPoint = null;
                _pathState = TeleporterPathState.WalkingAway;
                MoveOnPath(TeleporterWalkSpeed);
                return;
            }

            StopMoving();
            CurrentPathPoint = null;
            PathID = forwardPathID;

            if (IsWithinRadius(forwardPathStartPoint, 10))
            {
                ContinueForwardPathAsLeader();
                return;
            }

            MoveToTarget(forwardPathStartPoint, TeleporterWalkSpeed);
            _pathState = TeleporterPathState.WalkingToForwardPathStart;
        }

        private void ContinueForwardPathAsLeader()
        {
            string forwardPathID = GetLeaderRoute()?.ForwardPathID;
            PathPoint forwardPathStartPoint = GetForwardPathStartPoint();
            if (string.IsNullOrEmpty(forwardPathID))
                return;

            StopMoving();
            PathID = forwardPathID;
            CurrentPathPoint = forwardPathStartPoint;
            _pathState = TeleporterPathState.WalkingAway;
            MoveOnPath(TeleporterWalkSpeed);
        }

        private void FinishWaitingAtStandPoint()
        {
            StopMoving();
            LeaderRouteConfig routeConfig = GetLeaderRoute();
            if (routeConfig?.StandLocation != null)
                TurnTo(routeConfig.StandLocation.Heading);
            CaptureObservedOutboundWalkTime();
            _pathState = TeleporterPathState.WaitingForCeremony;
        }

        private void StartReturnToSpawn()
        {
            ClearPathing();
            _returnWalkStartTick = 0;
            _pathState = TeleporterPathState.ReturningToSpawn;

            if (SpawnPoint == null)
                return;

            MoveToTarget(SpawnPoint, TeleporterWalkSpeed);
        }

        private void StartReversePathFromPendingRejoinPoint()
        {
            string reversePathID = GetReversePathID();
            if (string.IsNullOrEmpty(reversePathID))
            {
                StartReturnToSpawn();
                return;
            }

            ClearPathing();
            PathID = reversePathID;

            if (_pendingRejoinPathPoint != null)
                CurrentPathPoint = _pendingRejoinPathPoint;

            _pendingRejoinPathPoint = null;
            _returnWalkStartTick = GameLoop.GameLoopTime;
            _pathState = TeleporterPathState.WalkingBack;
            MoveOnPath(TeleporterWalkSpeed);
        }

        private void FinishAtSpawn()
        {
            ClearPathing();
            StopMoving();
            _plannedReverseFormationStartTick = 0;
            _returnWalkStartTick = 0;
            TurnTo(SpawnHeading);
            _pathState = TeleporterPathState.Idle;
        }

        private void ScheduleReturnToCeremony()
        {
            if (_nextPrimaryEffectTick <= 0)
                return;

            int leadTimeMilliseconds = GetFormationAssemblyLeadTimeMilliseconds();
            long primaryCastTick = _nextPrimaryEffectTick + CeremonyEffectToCastDelayMilliseconds;
            long deadlineTick = primaryCastTick - ReturnTimingSafetyBufferMilliseconds - ReturnArrivalAdvanceMilliseconds;
            long delayUntilReturn = deadlineTick - leadTimeMilliseconds - GameLoop.GameLoopTime;
            int safeDelayUntilReturn = delayUntilReturn <= 0 ? 0 : delayUntilReturn >= int.MaxValue ? int.MaxValue : (int)delayUntilReturn;

            StopReturnToCeremonyTimer();
            _returnToCeremonyTimer = new ECSGameTimer(this, ReturnToCeremonyTimerCallback, safeDelayUntilReturn);
        }

        private int ReturnToCeremonyTimerCallback(ECSGameTimer timer)
        {
            _returnToCeremonyTimer = null;
            _plannedReverseFormationStartTick = 0;

            foreach (OFCeremonyAssistant assistant in Assistants)
            {
                if (assistant == null || assistant.ObjectState != eObjectState.Active)
                    continue;

                assistant.BeginCoordinatedReturn();
            }

            BeginCoordinatedReturn();

            return 0;
        }

        private int DelayedReturnToCeremonyStartCallback(ECSGameTimer timer)
        {
            _returnToCeremonyTimer = null;
            StartCeremonyReturnPath();
            return 0;
        }

        private int DelayedReverseFormationStartCallback(ECSGameTimer timer)
        {
            _returnToCeremonyTimer = null;
            StartReversePathFromPendingRejoinPoint();
            return 0;
        }

        private int GetFormationAssemblyLeadTimeMilliseconds()
        {
            if (_formationWalkStartTick <= 0)
                return GetCoordinatedReturnLeadTimeMilliseconds();

            long measuredMilliseconds = GameLoop.GameLoopTime - _formationWalkStartTick;
            if (measuredMilliseconds <= 0)
                return GetCoordinatedReturnLeadTimeMilliseconds();

            if (measuredMilliseconds >= int.MaxValue)
                return int.MaxValue;

            // Use the full observed setup time for the complete formation, but never
            // underestimate compared to the fallback travel calculation.
            int measuredLeadTimeMilliseconds = (int)measuredMilliseconds;
            return Math.Max(measuredLeadTimeMilliseconds, GetCoordinatedReturnLeadTimeMilliseconds());
        }

        public int GetCoordinatedReturnLeadTimeMilliseconds()
        {
            int coordinatedSetupLeadTimeMilliseconds = GetReverseFormationSetupLeadTimeMilliseconds();

            foreach (OFCeremonyAssistant assistant in Assistants)
            {
                if (assistant == null || assistant.ObjectState != eObjectState.Active)
                    continue;

                int assistantSetupLeadTimeMilliseconds = assistant.GetReverseFormationSetupLeadTimeMilliseconds();
                if (assistantSetupLeadTimeMilliseconds > coordinatedSetupLeadTimeMilliseconds)
                    coordinatedSetupLeadTimeMilliseconds = assistantSetupLeadTimeMilliseconds;
            }

            int leadTimeMilliseconds = GetObservedOutboundLeadTimeMilliseconds();

            foreach (OFCeremonyAssistant assistant in Assistants)
            {
                if (assistant == null || assistant.ObjectState != eObjectState.Active)
                    continue;

                int assistantLeadTimeMilliseconds = assistant.GetCoordinatedReturnLeadTimeMilliseconds(coordinatedSetupLeadTimeMilliseconds);
                if (assistantLeadTimeMilliseconds > leadTimeMilliseconds)
                    leadTimeMilliseconds = assistantLeadTimeMilliseconds;
            }

            return leadTimeMilliseconds;
        }
        private int GetReverseFormationSetupLeadTimeMilliseconds()
        {
            LeaderRouteConfig routeConfig = GetLeaderRoute();
            PathPoint reverseFormationPathPoint = GetReverseFormationPathPoint();
            if (routeConfig?.StandLocation == null || reverseFormationPathPoint == null)
                return 0;

            Point3D currentPoint = new Point3D(X, Y, Z);
            long setupMilliseconds = GetTravelTimeMilliseconds(currentPoint, reverseFormationPathPoint, TeleporterWalkSpeed);
            return setupMilliseconds >= int.MaxValue ? int.MaxValue : (int)Math.Max(0, setupMilliseconds);
        }
        private void StopReturnToCeremonyTimer()
        {
            if (_returnToCeremonyTimer == null)
                return;

            _returnToCeremonyTimer.Stop();
            _returnToCeremonyTimer = null;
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

        private int GetObservedOutboundLeadTimeMilliseconds()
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

        private PathPoint GetForwardPathStartPoint()
        {
            if (_forwardPathStartPointResolved)
                return _resolvedForwardPathStartPoint;

            string forwardPathID = GetLeaderRoute()?.ForwardPathID;
            if (string.IsNullOrEmpty(forwardPathID))
                return null;

            _forwardPathStartPointResolved = true;
            _resolvedForwardPathStartPoint = MovementMgr.LoadPath(forwardPathID);
            NormalizePathWaitTimes(_resolvedForwardPathStartPoint);
            return _resolvedForwardPathStartPoint;
        }

        private void ClearPathing()
        {
            StopMovingOnPath();
            CurrentPathPoint = null;
            PathID = null;
        }

        private PathPoint GetReverseFormationPathPoint()
        {
            if (_reverseFormationPathPointResolved)
                return _resolvedReverseFormationPathPoint;

            LeaderRouteConfig routeConfig = GetLeaderRoute();
            if (routeConfig == null || string.IsNullOrEmpty(routeConfig.ReversePathID))
                return null;

            string formationTriggerName = Realm switch
            {
                eRealm.Albion => "ofassistant_alb_first_room_break",
                eRealm.Midgard => "ofassistant_mid_first_room_break",
                eRealm.Hibernia => "ofassistant_hib_first_room_break",
                _ => null
            };

            if (string.IsNullOrEmpty(formationTriggerName))
                return null;

            _reverseFormationPathPointResolved = true;
            _resolvedReverseFormationPathPoint = FindPathPointByTrigger(routeConfig.ReversePathID, formationTriggerName);
            return _resolvedReverseFormationPathPoint;
        }

        private bool AreAssistantsReadyForReverseFormation()
        {
            if (_pendingRejoinPathPoint == null && GetReverseFormationPathPoint() == null)
                return true;

            foreach (OFCeremonyAssistant assistant in Assistants)
            {
                if (assistant == null || assistant.ObjectState != eObjectState.Active)
                    continue;

                if (!assistant.IsReadyForReverseFormation())
                    return false;
            }

            return true;
        }

        private void HoldUntilReverseFormationStart()
        {
            StopReturnToCeremonyTimer();

            if (_plannedReverseFormationStartTick > 0)
            {
                long delayMilliseconds = _plannedReverseFormationStartTick - GameLoop.GameLoopTime;
                if (delayMilliseconds <= 0)
                {
                    StartReversePathFromPendingRejoinPoint();
                    return;
                }

                int safeDelayMilliseconds = delayMilliseconds >= int.MaxValue ? int.MaxValue : (int)delayMilliseconds;
                _pathState = TeleporterPathState.WaitingForReverseFormation;
                _returnToCeremonyTimer = new ECSGameTimer(this, DelayedReverseFormationStartCallback, safeDelayMilliseconds);
                return;
            }

            _pathState = TeleporterPathState.WaitingForReverseFormation;
        }

        private bool IsFormationWaitingForCeremony()
        {
            if (_pathState != TeleporterPathState.WaitingForCeremony)
                return false;

            foreach (OFCeremonyAssistant assistant in Assistants)
            {
                if (assistant == null || assistant.ObjectState != eObjectState.Active)
                    continue;

                if (!assistant.IsWaitingAtCeremonyPosition())
                    return false;
            }

            return true;
        }

        private static PathPoint FindPathPointByTrigger(string pathID, string triggerName)
        {
            if (string.IsNullOrEmpty(pathID) || string.IsNullOrEmpty(triggerName))
                return null;

            PathPoint startPathPoint = MovementMgr.LoadPath(pathID);
            NormalizePathWaitTimes(startPathPoint);

            for (PathPoint point = startPathPoint; point != null; point = point.Next)
            {
                if (string.Equals(point.TriggerName, triggerName, StringComparison.Ordinal))
                    return point;
            }

            return null;
        }

        private LeaderRouteConfig GetLeaderRoute()
        {
            if (_resolvedLeaderRoute != null)
                return _resolvedLeaderRoute;

            LeaderRoutes.TryGetValue(Realm, out _resolvedLeaderRoute);
            return _resolvedLeaderRoute;
        }

        private static void NormalizePathWaitTimes(PathPoint startPathPoint)
        {
            for (PathPoint pathPoint = startPathPoint; pathPoint != null; pathPoint = pathPoint.Next)
            {
                if (pathPoint.WaitTime != 0)
                    pathPoint.WaitTime = 0;
            }
        }

        private string GetReversePathID()
        {
            return GetLeaderRoute()?.ReversePathID;
        }

        private string GetReturnToSpawnTriggerName()
        {
            return GetLeaderRoute()?.ReturnToSpawnTriggerName;
        }

        public void StartTeleporting()
        {
            long currentTime = GameLoop.GameLoopTime;

            if (HasPendingCeremony(currentTime))
                return;

            if (!CanStartCeremonyCycle())
                return;

            ScheduleCeremonyCycle(currentTime + InitialCeremonyDelayMilliseconds);
        }

        public void ForceStartCeremonyCycle()
        {
            InvalidateAssistantCache();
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

        private bool CanStartCeremonyCycle()
        {
            if (SpawnPoint == null || _pathState != TeleporterPathState.Idle || !IsAtConfiguredPosition(SpawnPoint, SpawnArrivalRadius))
                return false;

            foreach (OFCeremonyAssistant assistant in Assistants)
            {
                if (assistant == null || assistant.ObjectState != eObjectState.Active)
                    continue;

                if (!assistant.IsReadyAtSpawnForCeremony())
                    return false;
            }

            return true;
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
            OFCeremonyTeleporter ofTel = this;

            if (selfRegenerationTimer == castTimer)
            {
                ofTel.CastSpell(PORT_SPELL, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), false);
                new ECSGameTimer(this, SendDelayedPortSpellEffectAnimationCallback, 5000);

                castTimer = null;
                _primaryTeleportTimer = new ECSGameTimer(this, PrimaryTeleportTimerCallback, CastToTeleportDelayMilliseconds);
            }
            else if (selfRegenerationTimer == followupTimer)
            {
                ofTel.CastSpell(SECOND_PORT_SPELL, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), false);
                new ECSGameTimer(this, SendDelayedSecondPortSpellEffectAnimationCallback, 5000);

                followupTimer = null;
                _secondaryTeleportTimer = new ECSGameTimer(this, SecondaryTeleportTimerCallback, CastToTeleportDelayMilliseconds);
            }

            return 0;
        }

        private int PrimaryTeleportTimerCallback(ECSGameTimer timer)
        {
            _primaryTeleportTimer = null;
            NecklaceTeleport(false);
            return 0;
        }

        private int SecondaryTeleportTimerCallback(ECSGameTimer timer)
        {
            _secondaryTeleportTimer = null;
            NecklaceTeleport(true);
            return 0;
        }

        private int SynchronizedEffectCallback(ECSGameTimer timer)
        {
            _primaryEffectTimer = null;

            EnsureFormationReadyForCeremony();

            foreach (OFCeremonyAssistant assi in Assistants)
            {
                assi.CastEffect();
            }
            CastEffect();
            return 0;
        }

        private int SecondarySynchronizedEffectCallback(ECSGameTimer timer)
        {
            _secondaryEffectTimer = null;

            EnsureFormationReadyForCeremony();

            foreach (OFCeremonyAssistant assi in Assistants)
            {
                assi.CastEffect();
            }
            CastEffect();
            return 0;
        }

        private void EnsureFormationReadyForCeremony()
        {
            EnsureReadyForCeremony();

            foreach (OFCeremonyAssistant assistant in Assistants)
            {
                if (assistant == null || assistant.ObjectState != eObjectState.Active)
                    continue;

                assistant.EnsureReadyForCeremony();
            }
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
                                    PortLocation = AlbionOdinLocation;
                                    break;
                                case EmainID:
                                    PortLocation = AlbionEmainLocation;
                                    break;
                                case SnowdoniaID:
                                    DbTeleport snowdoniaPort = WorldMgr.GetTeleportLocation(eRealm.Albion, ":Snowdonia Fortress");
                                    PortLocation = snowdoniaPort != null
                                        ? new GameLocation("Snowdonia Alb", (ushort) snowdoniaPort.RegionID, snowdoniaPort.X, snowdoniaPort.Y, snowdoniaPort.Z, (ushort) snowdoniaPort.Heading)
                                        : AlbionSnowdoniaLocation;
                                    break;
                                case HomeRealmID:
                                    if (player.CurrentRegionID == (int)ERegion.AlbionMainland && (FrontierPortalService.AlbPrimaryActive || FrontierPortalService.AlbSecondaryActive))
                                        PortLocation = FrontierPortalService.AlbPrimaryActive ? FrontierPortalService.AlbPrimaryLocation : FrontierPortalService.AlbSecondaryLocation;
                                    else
                                        PortLocation = AlbionHomeRealmFallbackLocation;
                                    break;
                                case HomeID:
                                    PortLocation = AlbionHomeLocation;
                                    break;
                                case CityID:
                                    PortLocation = AlbionCityLocation;
                                    break;
                                case KeepID:
                                    if (!IsAllowedToKeepJump(player))
                                    {
                                        break;
                                    }
                                    PortLocation = AlbionKeepLocation;
                                    break;
                                case BattlegroundsID:
                                    // Get battleground info from database to check restrictions
                                    DbBattleground battleground = GameServer.KeepManager.GetBattleground(299); // Thidranki BT
                                    if (player.Client.Account.PrivLevel > 1)
                                    {
                                        // Staff members bypass all restrictions
                                        PortLocation = AlbionBattlegroundLocation;
                                    }
                                    else if (battleground != null)
                                    {
                                        // Check level and realm rank restrictions from battleground table
                                        if (player.Level >= battleground.MinLevel && player.Level <= battleground.MaxLevel &&
                                            player.RealmLevel <= battleground.MaxRealmLevel)
                                        {
                                            PortLocation = AlbionBattlegroundLocation;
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
                                    PortLocation = AlbionDarknessFallsLocation;
                                    break;
                                case AlbionHousingEntID:
                                    PortLocation = AlbionHousingEntranceLocation;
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
                                    PortLocation = MidgardHadrianLocation;
                                    break;
                                case EmainID:
                                    PortLocation = MidgardEmainLocation;
                                    break;
                                case VindsaulID:
                                    PortLocation = MidgardVindsaulLocation;
                                    break;
                                case HomeRealmID:
                                    if (player.CurrentRegionID == (int)ERegion.MidgardMainland && (FrontierPortalService.MidPrimaryActive || FrontierPortalService.MidSecondaryActive))
                                        PortLocation = FrontierPortalService.MidPrimaryActive ? FrontierPortalService.MidPrimaryLocation : FrontierPortalService.MidSecondaryLocation;
                                    else
                                        PortLocation = MidgardHomeRealmFallbackLocation;
                                    break;
                                case HomeID:
                                    PortLocation = MidgardHomeLocation;
                                    break;
                                case CityID:
                                    PortLocation = MidgardCityLocation;
                                    break;
                                case KeepID:
                                    if (!IsAllowedToKeepJump(player))
                                    {
                                        break;
                                    }
                                    PortLocation = MidgardKeepLocation;
                                    break;
                                case BattlegroundsID:
                                    // Get battleground info from database to check restrictions
                                    DbBattleground battleground = GameServer.KeepManager.GetBattleground(299); // Thidranki BT
                                    if (player.Client.Account.PrivLevel > 1)
                                    {
                                        // Staff members bypass all restrictions
                                        PortLocation = MidgardBattlegroundLocation;
                                    }
                                    else if (battleground != null)
                                    {
                                        // Check level and realm rank restrictions from battleground table
                                        if (player.Level >= battleground.MinLevel && player.Level <= battleground.MaxLevel && player.RealmLevel <= battleground.MaxRealmLevel)
                                        {
                                            PortLocation = MidgardBattlegroundLocation;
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
                                    PortLocation = MidgardDarknessFallsLocation;
                                    break;
                                case MidgardHousingEntID:
                                    PortLocation = MidgardHousingEntranceLocation;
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
                                    PortLocation = HiberniaOdinLocation;
                                    break;
                                case HadrianID:
                                    PortLocation = HiberniaHadrianLocation;
                                    break;
                                case CainID:
                                    PortLocation = HiberniaCainLocation;
                                    break;
                                case HomeRealmID:
                                    if (player.CurrentRegionID == (int)ERegion.HiberniaMainland && (FrontierPortalService.HibPrimaryActive || FrontierPortalService.HibSecondaryActive))
                                        PortLocation = FrontierPortalService.HibPrimaryActive ? FrontierPortalService.HibPrimaryLocation : FrontierPortalService.HibSecondaryLocation;
                                    else
                                        PortLocation = HiberniaHomeRealmFallbackLocation;
                                    break;
                                case HomeID:
                                    PortLocation = HiberniaHomeLocation;
                                    break;
                                case CityID:
                                    PortLocation = HiberniaCityLocation;
                                    break;
                                case KeepID:
                                    if (!IsAllowedToKeepJump(player))
                                    {
                                        break;
                                    }
                                    PortLocation = HiberniaKeepLocation;
                                    break;
                                case BattlegroundsID:
                                    // Get battleground info from database to check restrictions
                                    DbBattleground battleground = GameServer.KeepManager.GetBattleground(299); // Thidranki BT
                                    if (player.Client.Account.PrivLevel > 1)
                                    {
                                        // Staff members bypass all restrictions
                                        PortLocation = HiberniaBattlegroundLocation;
                                    }
                                    else if (battleground != null)
                                    {
                                        // Check level and realm rank restrictions from battleground table
                                        if (player.Level >= battleground.MinLevel && player.Level <= battleground.MaxLevel &&
                                            player.RealmLevel <= battleground.MaxRealmLevel)
                                        {
                                            PortLocation = HiberniaBattlegroundLocation;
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
                                    PortLocation = HiberniaDarknessFallsLocation;
                                    break;
                                case HiberniaHousingEntID:
                                    PortLocation = HiberniaHousingEntranceLocation;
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
            StartIdleWalkPath(nextCeremonyEffectTick);
            foreach (OFCeremonyAssistant assistant in Assistants)
            {
                assistant.StartIdleWalkPath(nextCeremonyEffectTick);
            }
        }

        private static int CompareAssistantSpawnOrder(OFCeremonyAssistant left, OFCeremonyAssistant right)
        {
            int compare = ComparePoints(left?.SpawnPoint, right?.SpawnPoint);
            if (compare != 0)
                return compare;

            if (left == null || right == null)
                return ReferenceEquals(left, right) ? 0 : left == null ? -1 : 1;

            return left.ObjectID.CompareTo(right.ObjectID);
        }

        private static int ComparePoints(Point3D left, Point3D right)
        {
            if (left == null || right == null)
                return ReferenceEquals(left, right) ? 0 : left == null ? -1 : 1;

            int compare = left.X.CompareTo(right.X);
            if (compare != 0)
                return compare;

            compare = left.Y.CompareTo(right.Y);
            if (compare != 0)
                return compare;

            return left.Z.CompareTo(right.Z);
        }

        public override bool AddToWorld()
        {
            if (Brain is not MainCeremonyTeleporterBrain)
                SetOwnBrain(new MainCeremonyTeleporterBrain());

            if (!base.AddToWorld())
                return false;

            SpawnPoint = new Point3D(X, Y, Z);
            SpawnHeading = Heading;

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
            StopReturnToCeremonyTimer();
            StopMovingOnPath();
            StopMoving();
            _nextPrimaryEffectTick = 0;
            _nextSecondaryEffectTick = 0;
            _resolvedReverseFormationPathPoint = null;
            _reverseFormationPathPointResolved = false;
            InvalidateAssistantCache();

            return base.RemoveFromWorld();
        }

        internal List<OFCeremonyAssistant> GetAssistantsForFormation()
        {
            return Assistants;
        }

        internal int GetAssistantSpawnIndex(OFCeremonyAssistant assistant)
        {
            List<OFCeremonyAssistant> assistants = Assistants;
            if (assistant == null || assistants == null)
                return -1;

            for (int i = 0; i < assistants.Count; i++)
            {
                if (ReferenceEquals(assistants[i], assistant))
                    return i;
            }

            return -1;
        }

        private void InvalidateAssistantCache()
        {
            _assistants = null;
        }

        private bool IsAssistantCacheValid()
        {
            if (_assistants == null)
                return false;

            for (int i = 0; i < _assistants.Count; i++)
            {
                OFCeremonyAssistant assistant = _assistants[i];
                if (assistant == null
                    || assistant.ObjectState != eObjectState.Active
                    || assistant.Realm != Realm
                    || assistant.CurrentRegionID != CurrentRegionID)
                {
                    return false;
                }
            }

            return true;
        }

        private void RebuildAssistantCache()
        {
            int expectedCount = OFCeremonyAssistant.GetConfiguredAssistantCount(Realm);
            int capacity = expectedCount > 0 ? expectedCount : 8;
            List<OFCeremonyAssistant> assistants = new List<OFCeremonyAssistant>(capacity);

            foreach (GameNPC npc in GetNPCsInRadius(5000))
            {
                if (npc is OFCeremonyAssistant assistant
                    && assistant.ObjectState == eObjectState.Active
                    && assistant.Realm == Realm
                    && assistant.CurrentRegionID == CurrentRegionID)
                {
                    assistants.Add(assistant);
                }
            }

            assistants.Sort(CompareAssistantSpawnOrder);
            _assistants = assistants;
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
            if (player == null || GameRelic.IsPlayerCarryingRelic(player) || (player.Realm != this.Realm && player.Client.Account.PrivLevel == 1))
                return false;

            bool preserveMovementHeading = ShouldPreserveMovementHeading();
            if (player.Client.Account.PrivLevel == 1 && !IsWithinRadius(player, InteractDistance))
                return false;

            if (!preserveMovementHeading)
            {
                if (!base.Interact(player))
                    return false;

                TurnTo(player, 600);
            }

            long currentTime = GameLoop.GameLoopTime;
            long timeToPortSpell = _nextPrimaryEffectTick - currentTime;
            long timeToSecondPortSpell = _nextSecondaryEffectTick - currentTime;
            
            const long beforeWindow = 12000; // 11 seconds before in milliseconds
            const long afterWindow = 9000;  // 9 seconds after in milliseconds

            bool primaryInProgressWindow = timeToPortSpell <= afterWindow && timeToPortSpell >= -beforeWindow;
            bool secondaryInProgressWindow = timeToSecondPortSpell <= afterWindow && timeToSecondPortSpell >= -beforeWindow;

            string nextSpellMessage;
            if (primaryInProgressWindow || secondaryInProgressWindow)
            {
                nextSpellMessage = secondaryInProgressWindow
                    ? "Hello Adventurer, our secondary portal ceremony is currently underway."
                    : "Hello Adventurer, our portal ceremony is currently underway.";
            }
            else
            {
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

                nextSpellMessage = useSecondaryMessage
                    ? $"Hello Adventurer, our secondary portal ceremony starts in {(minutesToNextEvent > 0 ? $"{minutesToNextEvent} minutes " : "")}{secondsToNextEvent} seconds."
                    : $"Hello Adventurer, our next portal ceremony starts in {(minutesToNextEvent > 0 ? $"{minutesToNextEvent} minutes " : "")}{secondsToNextEvent} seconds.";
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

        private bool ShouldPreserveMovementHeading()
        {
            return _pathState is TeleporterPathState.WalkingToForwardPathStart
                or TeleporterPathState.WalkingAway
                or TeleporterPathState.WalkingToStandPoint
                or TeleporterPathState.WalkingToReversePathStart
                or TeleporterPathState.WaitingForReverseFormation
                or TeleporterPathState.WalkingBack
                or TeleporterPathState.ReturningToSpawn
                || IsMoving
                || IsMovingOnPath;
        }
    }
    public class MainCeremonyTeleporterBrain : StandardMobBrain
    {
        public MainCeremonyTeleporterBrain()
        {
            ThinkInterval = 500;
        }

        public override bool OnPathPointReached(PathPoint pathPoint)
        {
            return Body is OFCeremonyTeleporter teleporter && teleporter.HandlePathPointReached(pathPoint);
        }

        public override void Think()
        {
            OFCeremonyTeleporter teleporter = Body as OFCeremonyTeleporter;
            if (teleporter == null)
                return;

            teleporter.ThinkPathing();

            if (teleporter.ShouldTryOpenDoors())
                teleporter.TryOpenDoorsNearby();

            if (teleporter.IsCasting)
                return;

            teleporter.StartTeleporting();
        }
    }

    public class AssistantCeremonyTeleporterBrain : StandardMobBrain
    {
        public AssistantCeremonyTeleporterBrain()
        {
            ThinkInterval = 500;
        }

        public override bool OnPathPointReached(PathPoint pathPoint)
        {
            return Body is OFCeremonyAssistant assistant && assistant.HandlePathPointReached(pathPoint);
        }

        public override void Think()
        {
            if (Body is OFCeremonyAssistant assistant)
            {
                assistant.ThinkPathing();

                if (assistant.ShouldTryOpenDoors())
                    assistant.TryOpenDoorsNearby();
            }
        }
    }
}
