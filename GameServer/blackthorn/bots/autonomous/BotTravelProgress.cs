using System.Numerics;

namespace DOL.GS.Bots
{
    internal sealed class BotTravelProgress
    {
        private const int SampleMilliseconds = 10_000;
        private const int InterruptionMilliseconds = 2000;
        private const int MinimumMovement = 150;
        private const int StationarySamplesBeforeRecall = 6;
        private Vector3 _samplePosition;
        private long _nextSample;
        private long _lastWalk;
        private int _stationarySamples;
        private bool _started;

        internal void Reset() => _started = false;

        internal bool Observe(Vector3 position, long now)
        {
            if (!_started || now < _lastWalk || now - _lastWalk > InterruptionMilliseconds)
            {
                _started = true;
                _samplePosition = position;
                _nextSample = now + SampleMilliseconds;
                _stationarySamples = 0;
            }
            _lastWalk = now;
            if (now < _nextSample) return false;
            float dx = position.X - _samplePosition.X;
            float dy = position.Y - _samplePosition.Y;
            _stationarySamples = dx * dx + dy * dy >= MinimumMovement * MinimumMovement ? 0 : _stationarySamples + 1;
            _samplePosition = position;
            _nextSample = now + SampleMilliseconds;
            return _stationarySamples >= StationarySamplesBeforeRecall;
        }
    }
}
