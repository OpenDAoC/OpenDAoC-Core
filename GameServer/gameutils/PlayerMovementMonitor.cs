using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using DOL.Logging;
using DOL.Timing;

namespace DOL.GS
{
    public class PlayerMovementMonitor
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private readonly GamePlayer _player;                   // Player being monitored for movement and speed hacks.

        // Stuck/safe position snapshot fields.
        private PositionSample _safePosition;                  // The last validated safe position.
        private PositionSample _candidateSafePosition;         // The position currently being tested.
        private long _nextSafePosCheckTime;                    // Timestamp for the next safe position check.

        // Speed hack fields.
        private PositionSample _previous;                      // Previous position sample recorded.
        private PositionSample _current;                       // Current position sample being recorded.
        private PositionSample _teleport;                      // Position sample to use to teleport the player back to if a speed hack is detected.
        private readonly Queue<long> _violationTimestamps;     // Queue of timestamps for recent violations.
        private int _teleportCount;                            // Counter for consecutive teleports due to speed hacks.
        private long _pausedUntil;                             // Time until which recording is paused after a teleport.
        private long _accumulatedPauseTime;                    // Accumulated time for which recording is paused, used to increase violation validity duration after a teleport.
        private long _lastSpeedDecreaseTime;                   // Time when the last speed decrease was recorded, used to handle latency issues.
        private short _previousMaxSpeed;                       // Previous maximum speed of the player, used to determine if speed has decreased.
        private short _cachedMaxSpeed;                         // Cached max speed to avoid recalculating it too often.
        private long _cachedMaxSpeedTime;                      // Time when max speed was calculated.

        // Stuck/safe position snapshot configuration.
        public static int SafePositionUpdateInterval { get; set; } = 1500;  // How often a new safe spot check occurs.
        public static int SafePositionMinDistance { get; set; } = 125;      // Player must move this far from the previous safe spot for a new one to be set.

        // Speed hack configuration.
        public static int ViolationThreshold { get; set; } = 6;             // Number of consecutive speed hack detections before action is taken.
        public static int ViolationValidityDuration { get; set; } = 1500;   // Duration in milliseconds for which violations are considered valid (must be at least ViolationThreshold * ~210).
        public static int TeleportThreshold { get; set; } = 5;              // Number of consecutive teleports before kicking.
        public static double MaxSpeedToleranceFactor { get; set; } = 1.15;  // Factor to allow for some tolerance in speed checks (measurement errors, lag, etc.).
        public static int LatencyBuffer { get; set; } = 750;                // Buffer time to account for latency when checking speed changes.

        public PlayerMovementMonitor(GamePlayer player)
        {
            _player = player ?? throw new ArgumentNullException(nameof(player));
            _violationTimestamps = new();
        }

        public void RecordPosition(Vector3 position)
        {
            // Fake players (bots) are moved by the server and never validated: recording their every
            // step cost real time with thousands of them.
            if (_player is Commands.FakePlayer)
                return;

            long timestamp = MonotonicTime.NowMs;

            if (_pausedUntil > timestamp)
                return;

            short currentMaxSpeed = GetCachedPlayerMaxSpeed();

            // Detect speed decrease.
            if (_current.MaxSpeed > 0 && currentMaxSpeed < _current.MaxSpeed)
            {
                _lastSpeedDecreaseTime = timestamp;
                _previousMaxSpeed = _current.MaxSpeed;
            }

            PositionSample sample = new(position, GameLoop.GameLoopTime, timestamp, currentMaxSpeed);

            // Check if more than one position sample is being recorded in the same game loop tick.
            if (_current.GameLoopTime == GameLoop.GameLoopTime)
                _current = sample;
            else
            {
                _previous = _current;
                _current = sample;
            }

            // Update safe position.
            // Note: Currently affected by _pausedUntil. Not sure if that's a problem.
            if (timestamp > _nextSafePosCheckTime)
                UpdateSafePosition(sample, timestamp);
        }

        public void ValidateMovement()
        {
            // Fake players (bots) are moved by the server, not a client; catching up and getting unstuck
            // would read as speed hacks and teleport them back.
            if (_player is Commands.FakePlayer)
                return;

            double timeDiff = _current.Timestamp - _previous.Timestamp;

            // Skip if timestamps are invalid (should not happen).
            if (timeDiff <= 0)
                return;

            // We don't know when the position update was actually received, only when it was processed by the game loop.
            // We account for processing delay uncertainty by adding a small buffer to the time difference, equal to one game loop tick.
            timeDiff += GameLoop.TickDuration;

            bool distancedViolationDetected = false;
            float squaredDistance = (_current.Position.AsVector2() - _previous.Position.AsVector2()).LengthSquared();
            double allowedMaxSpeed = CalculateAllowedMaxSpeed(_current) * MaxSpeedToleranceFactor;
            double allowedMaxDistance = allowedMaxSpeed * timeDiff / 1000.0;
            double allowedMaxDistanceSquared = allowedMaxDistance * allowedMaxDistance;

            if (squaredDistance > allowedMaxDistanceSquared)
                distancedViolationDetected = true;

            if (distancedViolationDetected)
            {
                int validViolationCount = GetAndUpdateValidViolationCount(_current.Timestamp);

                if (validViolationCount == 0)
                {
                    _accumulatedPauseTime = 0;
                    _teleportCount = 0;
                    _teleport = default;
                }

                _violationTimestamps.Enqueue(_current.Timestamp);
                validViolationCount++;

                // Set the teleport position on the first speed violation.
                if (_teleport.Timestamp == 0)
                {
                    if (_previous.Timestamp > 0)
                        _teleport = _previous;
                    else if (_current.Timestamp > 0)
                        _teleport = _current;
                    else
                    {
                        if (log.IsErrorEnabled)
                            log.Error($"Speed hack detected but no previous position available for player {_player.Name}. Cannot teleport back.");

                        return;
                    }
                }

                if (validViolationCount >= ViolationThreshold)
                {
                    if (!_player.IsAllowedToFly && (ePrivLevel) _player.Client.Account.PrivLevel <= ePrivLevel.Player)
                    {
                        double actualDistance = Math.Sqrt(squaredDistance);
                        double actualSpeed = actualDistance * 1000.0 / timeDiff;
                        HandleSpeedHack(actualDistance, allowedMaxDistance, actualSpeed, allowedMaxSpeed);
                    }
                }
            }
        }

        public void Pause()
        {
            _previous = default;
            _current = default;
            _safePosition = default;
            _candidateSafePosition = default;
            _nextSafePosCheckTime = 0;

            long now = MonotonicTime.NowMs;
            long previousPauseUntil = Math.Max(_pausedUntil, now);
            _pausedUntil = now + LatencyBuffer;
            _accumulatedPauseTime += _pausedUntil - previousPauseUntil;
        }

        public bool TryGetSafePosition(out Vector3 safePosition)
        {
            if (_safePosition.Timestamp == 0)
            {
                safePosition = Vector3.Zero;
                return false;
            }

            safePosition = _safePosition.Position;
            return true;
        }

        private double CalculateAllowedMaxSpeed(PositionSample current)
        {
            double newerSpeed = current.MaxSpeed;

            // If within latency buffer after a speed decrease, allow previous max speed.
            if (_lastSpeedDecreaseTime > 0 && (current.Timestamp - _lastSpeedDecreaseTime) <= LatencyBuffer)
                return Math.Max(_previousMaxSpeed, newerSpeed);

            return newerSpeed;
        }

        private int GetAndUpdateValidViolationCount(long currentTimestamp)
        {
            // Is the violation older than the allowed window?
            while (_violationTimestamps.Count > 0 && currentTimestamp - _violationTimestamps.Peek() > ViolationValidityDuration + _accumulatedPauseTime)
                _violationTimestamps.Dequeue();

            return _violationTimestamps.Count;
        }

        private void HandleSpeedHack(double actualDistance, double allowedMaxDistance, double actualSpeed, double allowedMaxSpeed)
        {
            // Make sure we have a valid previous position, otherwise this is a false positive.
            if (_previous.Timestamp == 0)
                return;

            // Off by default: lagging players got pulled back over and over, which felt like the server was broken.
            // Detections are still written to the cheat log so GMs can look into real speed hacks.
            if (!ServerProperties.Properties.SPEEDHACK_TELEPORT)
            {
                string logOnlyMsg = BuildSpeedHackMessage("log only", actualDistance, allowedMaxDistance, actualSpeed, allowedMaxSpeed, _teleportCount);
                GameServer.Instance.LogCheatAction(logOnlyMsg);

                // Start counting again so a sustained hack logs once per ViolationThreshold violations, not every packet.
                _violationTimestamps.Clear();
                _teleport = default;

                if (log.IsInfoEnabled)
                    log.Info(logOnlyMsg);

                return;
            }

            string action = _teleportCount >= TeleportThreshold ? "kick" : "teleport";
            string msg = BuildSpeedHackMessage(action, actualDistance, allowedMaxDistance, actualSpeed, allowedMaxSpeed, _teleportCount);
            GameServer.Instance.LogCheatAction(msg);

            // If we've teleported too many times consecutively, kick the player.
            if (_teleportCount >= TeleportThreshold)
            {
                _player.Out.SendPlayerQuit(true);
                _player.Client.Disconnect();
            }
            else
            {
                _previous = _current;
                _current = _teleport;
                Vector3 position = _teleport.Position;
                _player.MoveTo(_player.CurrentRegionID, (int) position.X, (int) position.Y, (int) position.Z, _player.Heading); // Will call `OnTeleport`.
                _teleportCount++;
            }

            if (log.IsInfoEnabled)
                log.Info(msg);
        }

        private string BuildSpeedHackMessage(string action, double actualDistance, double allowedMaxDistance, double actualSpeed, double allowedMaxSpeed, int teleportCount)
        {
            return $"Speed hack ({action}): " +
                   $"CharName={_player.Name} " +
                   $"Account={_player.Client?.Account?.Name} " +
                   $"IP={_player.Client?.TcpEndpointAddress} " +
                   $"Distance={actualDistance:0.##} " +
                   $"AllowedDistance={allowedMaxDistance:0.##} " +
                   $"Speed={actualSpeed:0.##} " +
                   $"AllowedSpeed={allowedMaxSpeed:0.##} " +
                   $"TeleportCount={teleportCount}";
        }

        private short GetCachedPlayerMaxSpeed()
        {
            long now = GameLoop.GameLoopTime;

            if (_cachedMaxSpeedTime != now)
            {
                _cachedMaxSpeed = _player.Steed?.MaxSpeed ?? _player.MaxSpeed;
                _cachedMaxSpeedTime = now;
            }

            return _cachedMaxSpeed;
        }

        private void UpdateSafePosition(PositionSample currentSample, long now)
        {
            _nextSafePosCheckTime = now + SafePositionUpdateInterval;

            // If we have no history yet.
            if (_safePosition.Timestamp == 0)
            {
                _safePosition = currentSample;
                _candidateSafePosition = currentSample;
                return;
            }

            float squaredDistance = (currentSample.Position.AsVector2() - _candidateSafePosition.Position.AsVector2()).LengthSquared();

            if (squaredDistance > SafePositionMinDistance * SafePositionMinDistance)
            {
                _safePosition = _candidateSafePosition;
                _candidateSafePosition = currentSample;
            }
        }

        private readonly record struct PositionSample(Vector3 Position, long GameLoopTime, long Timestamp, short MaxSpeed);
    }
}
