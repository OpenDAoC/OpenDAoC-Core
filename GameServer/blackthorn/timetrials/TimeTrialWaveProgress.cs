namespace DOL.GS
{
    /// <summary>Only the trial service mutates wave progress. No world or database access.</summary>
    public sealed class TimeTrialWaveProgress
    {
        public int CurrentWave { get; private set; }
        public int CompletedWaves { get; private set; }
        public int RemainingMobs { get; private set; }
        public long NextWaveTick { get; private set; }
        public bool Ready { get; private set; }

        public void Prepare(long now, TimeTrialRules rules)
        {
            if (Ready) return;
            Ready = true;
            NextWaveTick = now + rules.WavePreparationSeconds * 1000L;
        }

        public bool CanStartWave(long now, TimeTrialRules rules) => Ready && RemainingMobs == 0
            && CurrentWave < rules.WaveCount && now >= NextWaveTick;

        public bool TryStartWave(long now, TimeTrialRules rules)
        {
            if (!CanStartWave(now, rules)) return false;
            CurrentWave++;
            RemainingMobs = rules.GetWaveMobCount(CurrentWave);
            return true;
        }

        // Caller has already checked that this is a unique death from the current wave.
        public bool RecordKill(long now, TimeTrialRules rules)
        {
            if (RemainingMobs <= 0) return false;
            RemainingMobs--;
            if (RemainingMobs != 0) return false;
            CompletedWaves++;
            NextWaveTick = now + rules.WaveBreakSeconds * 1000L;
            return true;
        }
    }
}
