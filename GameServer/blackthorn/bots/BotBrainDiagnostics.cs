using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS.Bots
{
    public sealed partial class BotBrain
    {
        // Only literals are assigned during gameplay; diagnostic text is formatted on request.
        private string _lastDecision = "not thought yet";
        private string _lastMovementStop = "no movement stop recorded";
        private bool _progressObserved;
        private Vector3 _progressPosition;
        private long _lastMovementProgressAt;
        private bool _hasMoveRequest;
        private long _lastMoveAttemptAt;
        private string _lastLoggedTickError = string.Empty;
        private long _lastTickErrorLoggedAt;
        private int _suppressedTickErrors;

        private const long TickErrorLogIntervalMilliseconds = 60_000;

        internal bool ShouldLogTickError(string error, long now, out int suppressed)
        {
            bool changed = !string.Equals(_lastLoggedTickError, error, StringComparison.Ordinal);
            if (changed || now - _lastTickErrorLoggedAt >= TickErrorLogIntervalMilliseconds)
            {
                suppressed = _suppressedTickErrors;
                _suppressedTickErrors = 0;
                _lastLoggedTickError = error;
                _lastTickErrorLoggedAt = now;
                return true;
            }

            _suppressedTickErrors++;
            suppressed = 0;
            return false;
        }

        private void RecordMovementProgress(long now)
        {
            Vector3 here = new(_bot.X, _bot.Y, _bot.Z);
            if (!_progressObserved || Vector3.DistanceSquared(here, _progressPosition) >= 50 * 50)
            {
                _progressObserved = true;
                _progressPosition = here;
                _lastMovementProgressAt = now;
            }
        }

        internal void AppendLeaderDiagnostics(List<string> lines, long now)
        {
            lines.Add($"Leader {_bot.Name}: {_lastDecision}; {(_moving ? "moving" : "stopped")}, speed {_bot.CurrentSpeed}; last stop: {_lastMovementStop}");
            if (_hasMoveRequest)
                lines.Add($"Leader goal {Fmt(_moveGoal)}; attempt age {Math.Max(0, now - _lastMoveAttemptAt)}ms; path: {LastPathInfo}");
        }

        internal void AppendDiagnostics(List<string> lines, long now)
        {
            Vector3 here = new(_bot.X, _bot.Y, _bot.Z);
            lines.Add($"{_bot.Name}: {_bot.Role}, level {_bot.Level}, {_bot.ObjectState}, region {_bot.CurrentRegionID}, zone {_bot.CurrentZone?.ID}");
            lines.Add($"Position {Fmt(here)}; alive {_bot.IsAlive}; health {_bot.HealthPercent}%, power {_bot.ManaPercent}%, endurance {_bot.EndurancePercent}%");
            lines.Add($"Last brain decision: {_lastDecision}; think age {Math.Max(0, now - _lastTick)}ms; next in {Math.Max(0, _nextThink - now)}ms");
            lines.Add($"Flags: stance {_bot.Stance}, sitting {_bot.IsSitting}, casting {_bot.IsCasting}, stunned {_bot.IsStunned}, mezzed {_bot.IsMezzed}, speed limited to 1 {_speed <= 1}, combat {_bot.InCombat}");
            lines.Add($"Movement: {(_moving ? "active" : "stopped")}; speed {_bot.CurrentSpeed}, cached speed {_speed}; last stop: {_lastMovementStop}");
            if (_hasMoveRequest)
                lines.Add($"Last requested goal {Fmt(_moveGoal)}; XY distance {Vector2.Distance(new(here.X, here.Y), new(_moveGoal.X, _moveGoal.Y)):0}; Z difference {_moveGoal.Z - here.Z:0}; stop radius {_moveStop}; attempt age {Math.Max(0, now - _lastMoveAttemptAt)}ms");
            else
                lines.Add("No movement requested yet.");
            lines.Add($"Path: {_path.Count} waypoints, {_links.Count} ladders/links; replot pending {_replotting}; result ready {_replotted != null}");
            if (_climb is OffMeshLink climb)
                lines.Add($"Climbing {(climb.IsLadder ? "a ladder" : "an off-mesh link")} {Fmt(climb.From)} -> {Fmt(climb.To)}");
            if (_path.Count > 0)
                lines.Add($"Next waypoint {Fmt(_path[0])}; distance {Vector3.Distance(here, _path[0]):0}");
            lines.Add($"Last path result: {LastPathInfo}");
            if (_pathNote == null && _pathResult.Status == PathfindingStatus.PartialPathFound)
                lines.Add("WARNING: partial path was returned by the last request. Repeated short partial paths can leave a bot at an obstacle.");
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            lines.Add($"Navigation: provider available {pathing.IsAvailable}; current zone has mesh {(_bot.CurrentZone != null && pathing.HasNavmesh(_bot.CurrentZone))}");
            if (_progressObserved)
                lines.Add($"Time without 50 units of movement: {Math.Max(0, now - _lastMovementProgressAt) / 1000.0:0.0}s (includes intentional waits)");
            if (_moving)
                lines.Add($"Stuck check: moved {Vector3.Distance(here, _stuckCheckPosition):0} units in {Math.Max(0, now - _stuckCheckTime)}ms (threshold 50 units / {StuckMilliseconds}ms)");
            lines.Add($"Recorded stuck events: {StuckCount}");
            if (_anchor != null)
                lines.Add($"Anchor: {_anchor.Name}, region {_anchor.CurrentRegionID}, distance {(_anchor.CurrentRegionID == _bot.CurrentRegionID ? Vector3.Distance(here, new(_anchor.X, _anchor.Y, _anchor.Z)).ToString("0") : "different region")}");
            if (_target != null)
                lines.Add($"Combat target: {_target.Name}, alive {_target.IsAlive}, region {_target.CurrentRegionID}, position ({_target.X},{_target.Y},{_target.Z})");
            lines.Add($"Last tactic: {LastTactic}; heal: {LastHealInfo}");
            lines.Add($"Last said: {LastSaid}");
            if (!string.IsNullOrEmpty(LastError))
                lines.Add($"Last error: {LastError}");
        }
    }
}
